using Microsoft.Win32;
using System.Diagnostics;
using System.Threading;
using System.Windows.Interop;

namespace Cliplet;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if(args.Contains("--self-test")) return Tests.Run();
        using var mutex=new Mutex(true,@"Local\Cliplet-6D544D15",out bool first);
        if(!first) return 0;
        RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        try
        {
            using var controller=new Controller();
            app.DispatcherUnhandledException+=(_,e)=>{e.Handled=true; controller.Warn("Не удалось выполнить действие.");};
            return app.Run();
        }
        catch(Exception ex)
        {
            MessageBox.Show("Не удалось запустить Cliplet. Проверьте доступ к хранилищу и ключу Windows.\n"+ex.GetType().Name,"Cliplet");
            return 1;
        }
    }
}

sealed class Controller : IDisposable
{
    const string StartupPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
    readonly HwndSource source;
    readonly Forms.NotifyIcon tray=new();
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMinutes(1)};
    readonly string temp=Path.Combine(Options.Root,"Transfers");
    PanelWindow? panel;
    bool registered,disposed,transferring;
    bool publishing, capturePending;
    uint ignored;
    int capture;
    public Options Options {get;private set;}
    public Archive Archive {get;private set;}

    public Controller(Options? simulation=null)
    {
        Options=simulation??Options.Load();
        Archive=new Archive(Options);
        source=new HwndSource(new HwndSourceParameters("Cliplet"){WindowStyle=0,Width=0,Height=0});
        if(simulation!=null)
        {
            if(!AddClipboardFormatListener(source.Handle)) throw new IOException("Listener");
            RemoveClipboardFormatListener(source.Handle);
            return;
        }
        source.AddHook(Receive);
        tray.Icon=MakeIcon();
        tray.Visible=true;
        tray.MouseClick+=(_,e)=>Guard(()=>{
            if(e.Button==Forms.MouseButtons.Left) Toggle();
            else if(e.Button==Forms.MouseButtons.Right) Menu().IsOpen=true;
        });
        UpdateTray();
        registered=RegisterHotKey(source.Handle,HotkeyId,Options.Modifiers|0x4000,Options.KeyCode);
        if(!registered) Warn("Комбинация занята. Измените её в настройках через значок в трее.");
        if(!AddClipboardFormatListener(source.Handle)) throw new IOException();
        timer.Tick+=(_,_)=>Guard(()=>{
            Archive.Cleanup();
            Sweep();
            if(panel?.IsVisible==true) panel.RefreshTimes();
        });
        timer.Start();
        Guard(Sweep);
        Guard(()=>Startup(Options.Startup));
    }
    [DllImport("user32")] static extern bool DestroyIcon(nint icon);
    static System.Drawing.Icon MakeIcon()
    {
        using var bmp=new System.Drawing.Bitmap(64,64);
        using var canvas=System.Drawing.Graphics.FromImage(bmp);
        canvas.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var fill=new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(25,107,204));
        using var outline=new System.Drawing.Pen(System.Drawing.Color.White,4);
        canvas.FillEllipse(fill,1,1,62,62);
        canvas.DrawRectangle(outline,17,17,30,35);
        canvas.FillRectangle(System.Drawing.Brushes.White,24,11,16,10);
        canvas.DrawLine(outline,24,31,40,31);
        canvas.DrawLine(outline,24,40,36,40);
        var h=bmp.GetHicon();
        try {return (System.Drawing.Icon)System.Drawing.Icon.FromHandle(h).Clone();}
        finally {DestroyIcon(h);}
    }
    void Sweep()
    {
        if(!Directory.Exists(temp)) return;
        foreach(var file in Directory.EnumerateFiles(temp,"Cliplet-*.png"))
        {
            if(!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file)[8..],"N",out _)) continue;
            if(File.GetLastWriteTimeUtc(file)<DateTime.UtcNow.AddMinutes(-15))
                try { File.Delete(file); } catch(IOException) {}
        }
    }
    static void Startup(bool enabled)
    {
        using var key=Registry.CurrentUser.CreateSubKey(StartupPath);
        if(enabled) key.SetValue("Cliplet","\""+Environment.ProcessPath+"\"");
        else key.DeleteValue("Cliplet",false);
    }
    void UpdateTray() => tray.Text=Options.Paused?"Cliplet • на паузе":"Cliplet • история буфера";
    public void Warn(string message)=>tray.ShowBalloonTip(3500,"Cliplet",message,Forms.ToolTipIcon.Warning);
    public void Guard(Action work)
    {
        try { work(); }
        catch(IOException e) { Warn(e.Message); }
        catch(Exception) { Warn("Не удалось выполнить действие. Проверьте доступ и повторите."); }
    }
    nint Receive(nint h,int msg,nint w,nint l,ref bool handled)
    {
        if(msg==0x312 && w==HotkeyId) {handled=true; Guard(Toggle);}
        if(msg==0x31D && !Options.Paused)
        {
            if(publishing) capturePending=true;
            else QueueCapture();
        }
        return 0;
    }
    void QueueCapture()
    {
        int token=++capture;
        Application.Current.Dispatcher.InvokeAsync(()=>Capture(token),DispatcherPriority.Normal);
    }
    async void Capture(int token)
    {
        for(int i=0;i<5;i++)
        {
            if(disposed || token!=capture || Options.Paused || GetClipboardSequenceNumber()==ignored) return;
            try
            {
                var clip=Content.Read(Clipboard.GetDataObject());
                if(clip!=null && !Options.Paused && token==capture)
                {
                    Archive.Put(clip);
                    if(panel?.IsVisible==true) panel.Reload();
                }
                return;
            }
            catch(COMException) { await System.Threading.Tasks.Task.Delay(30); }
            catch(IOException ex) {Warn(ex.Message);return;}
            catch(Exception) {Warn("Не удалось обработать формат буфера.");return;}
        }
    }
    void Toggle()
    {
        if(panel?.IsVisible==true) {panel.Dismiss();return;}
        if(transferring) return;
        var target=Remember();
        Archive.Cleanup();
        if(panel==null)
        {
            panel=new(this);
            panel.Closed+=(_,_)=>{panel=null; if(!disposed) Archive.ReleaseCache();};
        }
        panel.Open(target);
    }
    public async void Transfer(List<long> ids,bool copy,bool plain)
    {
        if(transferring) return;
        transferring=true;
        try
        {
            var target=panel?.Destination;
            var popup=panel==null?0:new WindowInteropHelper(panel).Handle;
            var data=Content.Compose(ids.Select(Archive.Get).ToList(),plain,temp);
            publishing=true;
            capture++;
            try
            {
                ignored=await ClipboardWriter.Publish(data,()=>copy || panel?.IsVisible==true);
            }
            finally
            {
                publishing=false;
                if(capturePending)
                {
                    capturePending=false;
                    QueueCapture();
                }
            }
            bool pasteRequested=!copy && target!=null && panel?.IsVisible==true;
            panel?.Dismiss();
            if(pasteRequested && !await Paste(target!,popup,ignored))
                Warn(GetClipboardSequenceNumber()==ignored
                    ? "Скопировано. Выберите поле и нажмите Ctrl + V."
                    : "Буфер изменился. Автоматическая вставка отменена.");
        }
        catch(OperationCanceledException) {Warn("Выбор или буфер изменился. Вставка отменена.");}
        catch(COMException) {Warn("Буфер обмена занят. Повторите выбор.");}
        catch(IOException e) {Warn(e.Message);}
        catch(Exception) {Warn("Не удалось скопировать выбранное.");}
        finally {transferring=false;}
    }
    public void Remove(Summary item,bool erase)
    {
        Guard(()=>{
            if((erase || item.Pin) && !Confirm("Удалить выбранную запись из хранилища Cliplet?")) return;
            Archive.Delete(item.Id,erase || item.Group!=2);
            if(panel?.IsVisible==true) panel.Reload();
        });
    }
    static bool Confirm(string message) => MessageBox.Show(message,"Cliplet",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    public ContextMenu Menu(Summary? item=null)
    {
        var menu=new ContextMenu{FontFamily=new("Segoe UI"),FontSize=14};
        void Add(string title,Action click)
        {
            var entry=new MenuItem{Header=title,Padding=new(9,6,9,6)};
            entry.Click+=(_,_)=>Guard(click);
            menu.Items.Add(entry);
        }
        if(item==null)
        {
            Add(Options.Paused?"Возобновить запись":"Приостановить запись",()=>{
                Options.Paused=!Options.Paused;
                capture++;
                Options.Save();
                UpdateTray();
                panel?.Dismiss();
            });
            Add("Настройки",()=>{panel?.Dismiss();new Preferences(this).ShowDialog();});
            Add("Очистить хранилище…",()=>{
                panel?.Dismiss();
                if(!Confirm("Удалить все незакреплённые записи, включая скрытые фотографии?")) return;
                bool all=Archive.Pinned>0 && Confirm("Удалить также закреплённые записи?");
                Archive.Clear(all);
            });
            menu.Items.Add(new Separator());
            Add("Выход",()=>Application.Current.Shutdown());
        }
        else
        {
            Content Get()=>Archive.Get(item.Id);
            Add("Скопировать",()=>Transfer([item.Id],true,false));
            Add(item.Pin?"Открепить":"Закрепить",()=>{Archive.Pin(item.Id);panel?.Reload();});
            if(item.Kind=="Ссылка") Add("Открыть в браузере",()=>{
                string url=Get().Text.Trim();
                if(Content.Web(url)) Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
            });
            if(item.Group==2)
            {
                Add("Открыть фото",()=>{
                    var bmp=Content.Decode(Get().Image!);
                    panel?.Dismiss();
                    new Window{Title="Cliplet",Content=new Image{Source=bmp},Background=Brushes.Black,Width=820,Height=590,WindowStartupLocation=WindowStartupLocation.CenterScreen}.Show();
                });
                Add("Сохранить как…",()=>{
                    var dialog=new SaveFileDialog{Filter="PNG|*.png",FileName="Cliplet.png"};
                    if(dialog.ShowDialog()==true) File.WriteAllBytes(dialog.FileName,Get().Image!);
                });
            }
            if(item.Kind is "Файл" or "Путь")
            {
                string PathOfItem() {
                    var c=Get();
                    string p=c.Files?[0]??c.Text.Trim();
                    if(!File.Exists(p) && !Directory.Exists(p)) throw new IOException("Исходный путь недоступен.");
                    return p;
                }
                Add("Показать в Проводнике",()=>Process.Start("explorer.exe","/select,\""+PathOfItem()+"\""));
                if(new[]{".png",".jpg",".jpeg",".bmp",".gif",".webp"}.Contains(Path.GetExtension(item.Label).ToLowerInvariant()))
                    Add("Открыть фото",()=>{
                        string p=PathOfItem();
                        if(new[]{".png",".jpg",".jpeg",".bmp",".gif",".webp"}.Contains(Path.GetExtension(p).ToLowerInvariant()))
                            Process.Start(new ProcessStartInfo(p){UseShellExecute=true});
                    });
            }
            menu.Items.Add(new Separator());
            Add("Удалить из истории",()=>Remove(item,false));
            if(item.Group==2) Add("Удалить из истории и с диска",()=>Remove(item,true));
        }
        return menu;
    }
    public void Configure(Options next)
    {
        bool change=Options.KeyCode!=next.KeyCode || Options.Modifiers!=next.Modifiers || !registered;
        bool move=!string.Equals(Path.GetFullPath(Options.Folder),Path.GetFullPath(next.Folder),StringComparison.OrdinalIgnoreCase);
        string src=Path.Combine(Options.Folder,Archive.Filename);
        string dest=Path.Combine(next.Folder,Archive.Filename);
        if(move && File.Exists(dest)) throw new IOException("В папке уже есть хранилище. Выберите другую папку.");
        if(next.Gigabytes*1073741824L<Archive.Pinned) throw new IOException("Лимит меньше объёма закреплённых записей.");
        if(change)
        {
            if(registered) UnregisterHotKey(source.Handle,HotkeyId);
            registered=RegisterHotKey(source.Handle,HotkeyId,next.Modifiers|0x4000,next.KeyCode);
            if(!registered)
            {
                registered=RegisterHotKey(source.Handle,HotkeyId,Options.Modifiers|0x4000,Options.KeyCode);
                throw new IOException("Комбинация занята. Выберите другую.");
            }
        }
        Archive? replacement=null;
        try
        {
            if(move)
            {
                Directory.CreateDirectory(next.Folder);
                File.Copy(src,dest,false);
                replacement=new Archive(next);
            }
            Startup(next.Startup);
            next.Save();
        }
        catch
        {
            replacement?.Dispose();
            if(change)
            {
                UnregisterHotKey(source.Handle,HotkeyId);
                registered=RegisterHotKey(source.Handle,HotkeyId,Options.Modifiers|0x4000,Options.KeyCode);
            }
            throw;
        }
        if(Options.Layout!=next.Layout) panel?.Close();
        Options=next;
        if(replacement!=null)
        {
            Archive.Dispose();
            Archive=replacement;
            try {File.Delete(src);} catch(Exception) {Warn("Старая зашифрованная копия осталась в прежней папке.");}
        }
        Archive.Settings=next;
        Archive.Cleanup();
    }
    public void Dispose()
    {
        disposed=true;
        timer.Stop();
        RemoveClipboardFormatListener(source.Handle);
        UnregisterHotKey(source.Handle,HotkeyId);
        source.Dispose();
        tray.Visible=false;
        tray.Icon?.Dispose();
        tray.Dispose();
        Archive.Dispose();
    }
}
