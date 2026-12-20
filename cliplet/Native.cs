using System.Windows.Interop;

namespace Cliplet;
static class Native
{
    internal const int HotkeyId=4132;
    [DllImport("user32")] internal static extern bool AddClipboardFormatListener(nint h);
    [DllImport("user32")] internal static extern bool RemoveClipboardFormatListener(nint h);
    [DllImport("user32")] internal static extern uint GetClipboardSequenceNumber();
    [DllImport("user32")] internal static extern bool RegisterHotKey(nint h,int id,int mods,int key);
    [DllImport("user32")] internal static extern bool UnregisterHotKey(nint h,int id);
    [DllImport("user32")] internal static extern nint GetForegroundWindow();
    [DllImport("user32")] internal static extern bool SetForegroundWindow(nint h);
    [DllImport("user32")] static extern bool GetGUIThreadInfo(uint thread,ref Gui info);
    [DllImport("user32")] static extern bool ClientToScreen(nint window,ref System.Drawing.Point p);
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] static extern uint SendInput(uint count,Input[] inputs,int size);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint window,out uint process);
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint window,int attr,ref int value,int size);
    [StructLayout(LayoutKind.Sequential)] struct Gui
    {
        public int size,flags;
        public nint active,focus,capture,menu,move,caret;
        public int left,top,right,bottom;
    }
    [StructLayout(LayoutKind.Sequential)] struct Input
    {
        public uint type;
        public MouseOrKey data;
    }
    [StructLayout(LayoutKind.Explicit)] struct MouseOrKey
    {
        [FieldOffset(0)] public ushort key;
        [FieldOffset(4)] public uint flags;
        [FieldOffset(16)] public nint extra;
        [FieldOffset(24)] public nint padding;
    }
    static Gui Active()
    {
        Gui g=new(){size=Marshal.SizeOf<Gui>()};
        GetGUIThreadInfo(0,ref g);
        return g;
    }
    internal record Target(nint Window,nint Field,uint Process,System.Drawing.Point Point);
    internal static Target Remember()
    {
        var g=Active();
        nint window=GetForegroundWindow();
        GetWindowThreadProcessId(window,out uint process);
        var p=new System.Drawing.Point(g.left,g.bottom);
        if(g.caret==0 || !ClientToScreen(g.caret,ref p)) p=Forms.Cursor.Position;
        return new(window,g.focus,process,p);
    }
    internal static async System.Threading.Tasks.Task<bool> Paste(Target target,nint popup,uint sequence)
    {
        if(target.Window==0 || target.Process==Environment.ProcessId) return false;
        var current=GetForegroundWindow();
        if(current!=0 && current!=popup && current!=target.Window) return false;
        if(current!=target.Window) SetForegroundWindow(target.Window);
        for(int i=0;i<60;i++)
        {
            await System.Threading.Tasks.Task.Delay(16);
            if(GetClipboardSequenceNumber()!=sequence) return false;
            var active=Remember();
            if(active.Window!=target.Window || active.Process!=target.Process) return false;
            if(target.Field!=0 && target.Field!=active.Field) return false;
            if(new[]{16,17,18,91,92,86}.Any(k=>GetAsyncKeyState(k)<0)) continue;
            static Input KeyEvent(ushort key,bool up=false) => new(){type=1,data=new(){key=key,flags=up?2u:0}};
            if(GetClipboardSequenceNumber()!=sequence) return false;
            return SendInput(4,[KeyEvent(17),KeyEvent(86),KeyEvent(86,true),KeyEvent(17,true)],Marshal.SizeOf<Input>())==4;
        }
        return false;
    }
    internal static void Decorate(Window window,bool dark)
    {
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)) return;
        var h=new WindowInteropHelper(window).Handle;
        int round=2,theme=dark?1:0;
        DwmSetWindowAttribute(h,33,ref round,4);
        DwmSetWindowAttribute(h,20,ref theme,4);
        if(OperatingSystem.IsWindowsVersionAtLeast(10,0,22621))
        {
            int backdrop=3;
            DwmSetWindowAttribute(h,38,ref backdrop,4);
        }
    }
}
