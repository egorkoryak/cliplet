using System.Security.Cryptography;
using System.Text.Json;

namespace Cliplet;

enum PanelLayout { Preview, Frost, Rail }

record Options
{
    public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cliplet");
    static string Config => Path.Combine(Root, "settings.json");
    public string Folder { get; set; } = Root;
    public PanelLayout Layout { get; set; } = PanelLayout.Preview;
    public int Hours { get; set; } = 24;
    public int Gigabytes { get; set; } = 1;
    public bool Startup { get; set; } = true;
    public bool Paused { get; set; }
    public int Modifiers { get; set; } = 6;
    public int KeyCode { get; set; } = 86;
    public static Options Load() => File.Exists(Config) ? JsonSerializer.Deserialize<Options>(File.ReadAllBytes(Config))! : new();
    public void Save()
    {
        Directory.CreateDirectory(Root);
        File.WriteAllBytes(Config + ".new", JsonSerializer.SerializeToUtf8Bytes(this));
        File.Move(Config + ".new", Config, true);
    }
}

sealed class Db : IDisposable
{
    const string Lib = "winsqlite3.dll";
    [DllImport(Lib, CharSet=CharSet.Unicode, ExactSpelling=true)] static extern int sqlite3_open16(string file, out nint db);
    [DllImport(Lib, CharSet=CharSet.Unicode, ExactSpelling=true)] static extern int sqlite3_prepare16_v2(nint db, string sql, int length, out nint stmt, nint tail);
    [DllImport(Lib)] static extern int sqlite3_bind_blob(nint stmt, int index, byte[] bytes, int length, nint destructor);
    [DllImport(Lib)] static extern int sqlite3_step(nint stmt);
    [DllImport(Lib)] static extern int sqlite3_finalize(nint stmt);
    [DllImport(Lib)] static extern int sqlite3_close(nint db);
    [DllImport(Lib)] static extern long sqlite3_column_int64(nint stmt, int index);
    [DllImport(Lib)] static extern nint sqlite3_column_blob(nint stmt, int index);
    [DllImport(Lib)] static extern int sqlite3_column_bytes(nint stmt, int index);
    nint handle;
    public Db(string path)
    {
        if (sqlite3_open16(path, out handle) != 0)
        {
            Dispose();
            throw new IOException("Не удалось открыть хранилище.");
        }
    }
    public void Dispose()
    {
        if (handle != 0) sqlite3_close(handle);
        handle = 0;
    }
    public static long Number(nint row, int i=0) => sqlite3_column_int64(row,i);
    public static byte[] Blob(nint row, int i=0)
    {
        var address = sqlite3_column_blob(row,i);
        var bytes = new byte[sqlite3_column_bytes(row,i)];
        if (bytes.Length > 0) Marshal.Copy(address,bytes,0,bytes.Length);
        return bytes;
    }
    public void Run(string sql, Action<nint>? read=null, params byte[][] args)
    {
        if (sqlite3_prepare16_v2(handle,sql,-1,out var stmt,0)!=0) throw new IOException("Ошибка схемы хранилища.");
        try
        {
            for (int i=0;i<args.Length;i++)
                if (sqlite3_bind_blob(stmt,i+1,args[i],args[i].Length,-1)!=0) throw new IOException("Недостаточно памяти.");
            int rc;
            while ((rc=sqlite3_step(stmt))==100) read?.Invoke(stmt);
            if (rc!=101) throw new IOException("Проверьте доступ к папке и свободное место.");
        }
        finally { sqlite3_finalize(stmt); }
    }
    public long Scalar(string sql)
    {
        long value=0;
        Run(sql,row=>value=Number(row));
        return value;
    }
    public void Atomic(Action change)
    {
        Run("BEGIN IMMEDIATE");
        try { change(); Run("COMMIT"); }
        catch { try { Run("ROLLBACK"); } catch (IOException) {} throw; }
    }
}

record Summary(long Id, long Time, bool Pin, int Group, string Kind, string Label, byte[]? Thumb);
sealed class Archive : IDisposable
{
    public const string Filename="Cliplet.v1.sqlite";
    readonly Db db;
    readonly byte[] key;
    public Options Settings;
    public Archive(Options settings)
    {
        Settings=settings;
        Directory.CreateDirectory(settings.Folder);
        db=new Db(Path.Combine(settings.Folder,Filename));
        try
        {
            db.Run("PRAGMA auto_vacuum=FULL");
            db.Run("CREATE TABLE IF NOT EXISTS secret(id INTEGER PRIMARY KEY, material BLOB NOT NULL)");
            db.Run("CREATE TABLE IF NOT EXISTS clips(id INTEGER PRIMARY KEY AUTOINCREMENT, stamp INTEGER, pin INTEGER DEFAULT 0, hidden INTEGER DEFAULT 0, category INTEGER, digest BLOB UNIQUE, preview BLOB, payload BLOB, size INTEGER)");
            db.Run("CREATE INDEX IF NOT EXISTS sort ON clips(hidden,pin DESC,stamp DESC,id DESC)");
            byte[]? material=null;
            db.Run("SELECT material FROM secret WHERE id=1",r=>material=Db.Blob(r));
            if (material==null)
            {
                if (db.Scalar("SELECT COUNT(*) FROM clips")!=0) throw new CryptographicException();
                material=ProtectedData.Protect(RandomNumberGenerator.GetBytes(64),null,DataProtectionScope.CurrentUser);
                db.Run("INSERT INTO secret VALUES(1,?)",null,material);
            }
            key=ProtectedData.Unprotect(material,null,DataProtectionScope.CurrentUser);
            Cleanup();
        }
        catch { db.Dispose(); throw; }
    }
    public void Dispose() { db.Dispose(); CryptographicOperations.ZeroMemory(key); }

    byte[] Transform(byte[] input, byte[] digest, byte purpose, bool encrypt)
    {
        var aad=new byte[33];
        digest.CopyTo(aad,0);
        aad[32]=purpose;
        using var aes=new AesGcm(key.AsSpan(0,32),16);
        if (encrypt)
        {
            var output=new byte[input.Length+28];
            RandomNumberGenerator.Fill(output.AsSpan(0,12));
            aes.Encrypt(output.AsSpan(0,12),input,output.AsSpan(28),output.AsSpan(12,16),aad);
            return output;
        }
        var plain=new byte[input.Length-28];
        aes.Decrypt(input.AsSpan(0,12),input.AsSpan(28),input.AsSpan(12,16),plain,aad);
        return plain;
    }
    public void ReleaseCache() => db.Run("PRAGMA shrink_memory");
    public long Used => db.Scalar("SELECT SUM(size) FROM clips");
    public long Limit => Settings.Gigabytes*1073741824L;
    public long Pinned => db.Scalar("SELECT SUM(size) FROM clips WHERE pin=1");
    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public void Cleanup()
    {
        db.Atomic(()=>{
            if (Settings.Hours>0) db.Run($"DELETE FROM clips WHERE pin=0 AND stamp<={Now-Settings.Hours*3600000L}");
            Trim(Used-Limit);
        });
    }
    void Trim(long excess)
    {
        if (excess<=0) return;
        var ids=new List<long>();
        db.Run("SELECT id,size FROM clips WHERE pin=0 ORDER BY stamp,id",r=>{
            if(excess>0) { ids.Add(Db.Number(r)); excess-=Db.Number(r,1); }
        });
        foreach(var id in ids) db.Run($"DELETE FROM clips WHERE id={id}");
    }
    public void Put(Content content)
    {
        var data=content.Pack();
        var digest=HMACSHA256.HashData(key.AsSpan(32),data);
        long existing=0;
        db.Run("SELECT id FROM clips WHERE digest=?",r=>existing=Db.Number(r),digest);
        if(existing!=0)
        {
            db.Run($"UPDATE clips SET stamp={Now},hidden=0 WHERE id={existing}");
            return;
        }
        var summary=content.Describe();
        var preview=Transform(JsonSerializer.SerializeToUtf8Bytes(summary),digest,1,true);
        long size=data.Length+28L+preview.Length;
        if(size>Limit-Pinned) throw new IOException("Недостаточно места. Увеличьте лимит или снимите закрепление.");
        var payload=Transform(data,digest,2,true);
        db.Atomic(()=>{
            Trim(Used+size-Limit);
            db.Run($"INSERT INTO clips(stamp,category,size,digest,preview,payload) VALUES({Now},{summary.Group},{size},?,?,?)",null,digest,preview,payload);
        });
    }
    Summary ReadSummary(nint row)
    {
        var bytes=Transform(Db.Blob(row,4),Db.Blob(row,3),1,false);
        return JsonSerializer.Deserialize<Summary>(bytes)!;
    }
    public byte[]? Thumbnail(long id)
    {
        byte[]? thumbnail=null;
        db.Run($"SELECT id,stamp,pin,digest,preview FROM clips WHERE id={id} AND hidden=0",
            row=>thumbnail=ReadSummary(row).Thumb);
        return thumbnail;
    }
    public List<Summary> Page(int category,int offset=0,int limit=40)
    {
        var list=new List<Summary>();
        var filter=category==0?"":$" AND category={category}";
        db.Run($"SELECT id,stamp,pin,digest,preview FROM clips WHERE hidden=0{filter} ORDER BY pin DESC,stamp DESC,id DESC LIMIT {limit} OFFSET {offset}",r=>{
            list.Add(ReadSummary(r) with {Id=Db.Number(r),Time=Db.Number(r,1),Pin=Db.Number(r,2)!=0,Thumb=null});
        });
        return list;
    }
    public Content Get(long id)
    {
        Content? value=null;
        db.Run($"SELECT digest,payload FROM clips WHERE id={id} AND hidden=0",r=>
            value=Content.Unpack(Transform(Db.Blob(r,1),Db.Blob(r),2,false)));
        return value??throw new IOException("Срок хранения записи истёк.");
    }
    public void Pin(long id) => db.Run($"UPDATE clips SET pin=1-pin WHERE id={id}");
    public void Delete(long id,bool erase=false) =>
        db.Run(erase?$"DELETE FROM clips WHERE id={id}":$"UPDATE clips SET hidden=1,pin=0 WHERE id={id}");
    public void Clear(bool all) => db.Run(all?"DELETE FROM clips":"DELETE FROM clips WHERE pin=0");
}
