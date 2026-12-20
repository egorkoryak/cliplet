using System.Text.RegularExpressions;
using System.Collections.Specialized;

namespace Cliplet;

record Content(string Text="",string Html="",string Rich="",byte[]? Image=null,string[]? Files=null)
{
    public const string Marker="Cliplet.Private.Write";
    public byte[] Pack()
    {
        // Three empty string prefixes, the path count and the image length.
        const int MinimumHeaderSize=3+2*sizeof(int);
        using var buffer=new MemoryStream((Image?.Length??0)+MinimumHeaderSize);
        using var writer=new BinaryWriter(buffer);
        writer.Write(Text);
        writer.Write(Html);
        writer.Write(Rich);
        writer.Write(Files?.Length??0);
        foreach(var file in Files??[]) writer.Write(file);
        writer.Write(Image?.Length??0);
        if(Image!=null) writer.Write(Image);
        return buffer.Length==buffer.Capacity ? buffer.GetBuffer() : buffer.ToArray();
    }
    public static Content Unpack(byte[] bytes)
    {
        using var reader=new BinaryReader(new MemoryStream(bytes));
        string text=reader.ReadString(), html=reader.ReadString(), rich=reader.ReadString();
        int count=reader.ReadInt32();
        var paths=count==0?null:Enumerable.Range(0,count).Select(_=>reader.ReadString()).ToArray();
        int length=reader.ReadInt32();
        return new(text,html,rich,length==0?null:reader.ReadBytes(length),paths);
    }
    static bool Denied(IDataObject data)
    {
        if(data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing",false)) return true;
        const string flag="CanIncludeInClipboardHistory";
        if(!data.GetDataPresent(flag,false)) return false;
        return data.GetData(flag,false) switch {
            MemoryStream m => m.Length<4 || BitConverter.ToInt32(m.ToArray())!=1,
            byte[] b => b.Length<4 || BitConverter.ToInt32(b)!=1,
            int n => n!=1,
            _ => true
        };
    }
    public static Content? Read(IDataObject? data)
    {
        if(data==null || Denied(data) || ClipboardWriter.IsOwn(data)) return null;
        if(data.GetData(DataFormats.FileDrop,false) is string[] files && files.Length>0) return new(Files:files);
        string text=data.GetData(DataFormats.UnicodeText) as string??"";
        if(text.Length>0)
            return new(text,data.GetData(DataFormats.Html,false) as string??"",data.GetData(DataFormats.Rtf,false) as string??"");
        if(data.GetData("PNG",false) is MemoryStream png && png.Length>0)
        {
            var bytes=png.ToArray();
            Decode(bytes,64);
            return new(Image:bytes);
        }
        if(data.GetData(DataFormats.Bitmap) is BitmapSource bmp) return new(Image:Encode(bmp));
        return null;
    }
    public static byte[] Encode(BitmapSource bmp)
    {
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var stream=new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
    public static BitmapImage Decode(byte[] bytes,int width=0)
    {
        using var stream=new MemoryStream(bytes);
        var bmp=new BitmapImage();
        bmp.BeginInit();
        bmp.StreamSource=stream;
        bmp.CacheOption=BitmapCacheOption.OnLoad;
        bmp.DecodePixelWidth=width;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }
    public static bool Web(string s) => Uri.TryCreate(s,UriKind.Absolute,out var uri) && (uri.Scheme=="http"||uri.Scheme=="https") && uri.Host.Length>0;
    public static Color? Swatch(string s)
    {
        if(s.Length>50) return null;
        if(Regex.IsMatch(s,@"^#([a-fA-F0-9]{3}|[a-fA-F0-9]{6}|[a-fA-F0-9]{8})$"))
            return (Color)ColorConverter.ConvertFromString(s);
        var m=Regex.Match(s,@"^rgb\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})\s*\)$",RegexOptions.IgnoreCase);
        if(m.Success && byte.TryParse(m.Groups[1].Value,out var r) && byte.TryParse(m.Groups[2].Value,out var g) && byte.TryParse(m.Groups[3].Value,out var b))
            return Color.FromRgb(r,g,b);
        return null;
    }
    public Summary Describe()
    {
        if(Image!=null)
        {
            var frame=BitmapFrame.Create(new MemoryStream(Image),BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
            var thumb=Decode(Image,Math.Min(72,frame.PixelWidth));
            return new(0,0,false,2,"Фото",$"Изображение   {frame.PixelWidth} × {frame.PixelHeight}",Encode(thumb));
        }
        if(Files!=null)
        {
            var name=Path.GetFileName(Files[0].TrimEnd('\\'));
            return new(0,0,false,4,"Файл",name+(Files.Length>1?$"   +{Files.Length-1}":""),null);
        }
        string s=Text.Trim();
        string kind=Web(s)?"Ссылка":Path.IsPathFullyQualified(s)?"Путь":Swatch(s)!=null?"Цвет":
            Regex.IsMatch(s,@"^[^\s@]+@[^\s@]+\.[^\s@]+$")?"Почта":
            Regex.IsMatch(s,@"^\+?[\d ()-]{7,24}$")?"Телефон":
            Regex.IsMatch(s,@"(=>|[{};]|^\s*(def |class |import |using |const |function |SELECT ))")?"Код":"Текст";
        string label=Regex.Replace(s[..Math.Min(s.Length,300)],@"\s+"," ")+(s.Length>300?"…":"");
        return new(0,0,false,kind is "Ссылка" or "Путь"?3:1,kind,label.Length==0?"Пробелы":label,null);
    }

    public static DataObject Compose(List<Content> items,bool plain,string temp)
    {
        var data=new DataObject();
        if(items.All(c=>c.Text.Length>0))
        {
            data.SetText(string.Join(Environment.NewLine,items.Select(c=>c.Text)));
            var first=items[0];
            if(items.Count==1 && !plain)
            {
                if(first.Html.Length>0) data.SetData(DataFormats.Html,first.Html);
                if(first.Rich.Length>0) data.SetData(DataFormats.Rtf,first.Rich);
            }
        }
        else if(items.Count==1 && items[0].Image is byte[] bytes)
        {
            data.SetData("PNG",new MemoryStream(bytes));
            data.SetImage(Decode(bytes));
        }
        else
        {
            if(items.Any(c=>c.Text.Length>0)) throw new IOException("Вставьте текст и вложения отдельно.");
            var paths=new StringCollection();
            foreach(var item in items)
            {
                if(item.Files!=null)
                {
                    foreach(var path in item.Files)
                    {
                        if(!File.Exists(path) && !Directory.Exists(path)) throw new IOException("Файл или папка недоступны.");
                        paths.Add(path);
                    }
                }
                else if(item.Image!=null)
                {
                    Directory.CreateDirectory(temp);
                    string file=Path.Combine(temp,$"Cliplet-{Guid.NewGuid():N}.png");
                    File.WriteAllBytes(file,item.Image);
                    paths.Add(file);
                }
            }
            data.SetFileDropList(paths);
        }
        return data;
    }
}
