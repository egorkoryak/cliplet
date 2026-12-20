namespace Cliplet;

static class Tests
{
    static int checks;
    static void Check(bool success,string title)
    {
        if(!success) throw new Exception(title);
        checks++;
        Console.WriteLine("OK "+title);
    }
    public static int Run()
    {
        string folder=Path.Combine(Path.GetTempPath(),"ClipletTest-"+Guid.NewGuid().ToString("N"));
        var options=new Options{Folder=folder};
        try
        {
            var sample=new Content("Cliplet-test-932493", "<b>Cliplet-test-932493</b>");
            var photo=new Content(Image:Content.Encode(BitmapSource.Create(2,2,96,96,PixelFormats.Bgra32,null,new byte[16],8)));
            using(var db=new Archive(options))
            {
                db.Put(sample);
                db.Put(sample);
                Check(db.Page(0).Count==1,"dedup");
                var id=db.Page(1).Single().Id;
                db.Pin(id);
                db.Put(photo);
                db.Put(new("https://example.org"));
                Check(db.Page(0).First().Pin && db.Page(3).Count==1,"pinned and category");
                Check(db.Get(id)==sample,"encrypted text + HTML roundtrip");
                long pid=db.Page(2).Single().Id;
                Check(db.Get(pid).Image!.SequenceEqual(photo.Image!),"PNG roundtrip");
                Check(db.Page(2).Single().Thumb==null && db.Thumbnail(pid)?.Length>0,"load photo thumbnail on demand");
                db.Delete(pid);
                Check(db.Page(2).Count==0 && db.Used>db.Pinned,"hidden photo");
                db.Put(photo);
                Check(db.Page(2).Single().Id==pid,"restore");
                db.Put(new(Files:[@"C:\mock\abc.txt"]));
                Check(db.Get(db.Page(4).Single().Id).Files![0]==@"C:\mock\abc.txt","path");
            }
            string file=Path.Combine(folder,Archive.Filename);
            Check(!Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains(sample.Text),"plaintext absent");
            using(var raw=new Db(file)) raw.Run("UPDATE clips SET stamp=0");
            using(var db=new Archive(options))
            {
                Check(db.Page(0).Single().Pin,"expiry on restart");
                db.Clear(false);
                Check(db.Get(db.Page(0).Single().Id)==sample,"preserve pin");
                db.Clear(true);
                Check(db.Used==0,"full cleanup");
                for(int i=0;i<9;i++) db.Put(new("text "+i));
                Check(db.Page(0,4).Count==5,"pagination");
            }
            int attempts=0;
            void Busy() => throw new COMException("busy",unchecked((int)0x800401D0));
            ClipboardWriter.RetryWhenClipboardBusy(()=>{if(++attempts<3) Busy();},()=>true).GetAwaiter().GetResult();
            Check(attempts==3,"clipboard retry");
            attempts=0;
            try
            {
                ClipboardWriter.RetryWhenClipboardBusy(()=>{attempts++; Busy();},()=>attempts==0).GetAwaiter().GetResult();
                throw new Exception("stale write");
            }
            catch(OperationCanceledException) {Check(attempts==1,"cancel stale write");}
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            using(var control=new Controller(options))
            {
                control.Archive.Clear(true);
                var archive=control.Archive;
                foreach(var line in new[]{@"C:\Projects\Cliplet","const theme = 'system'","#5278EE","https://figma.com/design/cliplet"})
                    archive.Put(new(line));
                var samplePath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Web","Wallpaper","Theme1","img1.jpg");
                if(File.Exists(samplePath))
                {
                    var image=Content.Decode(File.ReadAllBytes(samplePath),960);
                    archive.Put(new Content(Image:Content.Encode(image)));
                }
                else archive.Put(photo);
                archive.Put(new("Встречаемся в пятницу в 16:30 у главного входа"));
                archive.Put(new("studio@example.com"));
                archive.Pin(archive.Page(0)[0].Id);
                Check(System.Text.Json.JsonSerializer.Deserialize<Options>("{}")!.Layout==PanelLayout.Preview,"default layout for old settings");
                foreach(var layout in Enum.GetValues<PanelLayout>())
                {
                    options.Layout=layout;
                    var saved=System.Text.Json.JsonSerializer.Serialize(options);
                    Check(System.Text.Json.JsonSerializer.Deserialize<Options>(saved)!.Layout==layout,"saved layout "+layout);
                    var panel=new PanelWindow(control);
                    var snapshot=layout==PanelLayout.Preview?"ClipletPanelTest.png":$"ClipletPanelTest-{layout}.png";
                    panel.RenderTest(Path.Combine(Path.GetTempPath(),snapshot),layout==PanelLayout.Preview?2:1);
                    Check(panel.Width>=395 && ((FrameworkElement)panel.Content).ActualHeight>=250,"layout "+layout);
                    panel.Close();
                }
                Check(control.Menu().Items.Count>=4,"tray menu");
                var prefs=new Preferences(control);
                Check(new System.Windows.Interop.WindowInteropHelper(prefs).EnsureHandle()!=0,"settings window");
                prefs.Close();
            }
            var input=new DataObject();
            input.SetText("sensitive");
            input.SetData("CanIncludeInClipboardHistory",new MemoryStream(new byte[4]));
            Check(Content.Read(input)==null,"privacy marker");
            Check(Content.Read(Content.Compose([sample],true,folder))!.Html=="","plain text");
            Check(Content.Read(Content.Compose([sample,sample],false,folder))!.Text==sample.Text+Environment.NewLine+sample.Text,"multi selection");
            Check(Content.Read(Content.Compose([photo],false,folder))!.Image!=null,"image data object");
            Check(Content.Swatch("rgb(255, 0, 0)")==Colors.Red,"color");
            Console.WriteLine($"Passed {checks} checks");
            return 0;
        }
        catch(Exception ex) {Console.WriteLine(ex.ToString()); return 1;}
        finally
        {
            if(Directory.Exists(folder)) Directory.Delete(folder,true);
        }
    }

}
