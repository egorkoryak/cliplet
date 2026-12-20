using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;
using System.Windows.Interop;
using Microsoft.Win32;

namespace Cliplet;

sealed partial class PanelWindow : Window
{
    const int PageSize=12;
    readonly Controller owner;
    readonly DispatcherTimer release=new(){Interval=TimeSpan.FromSeconds(5)};
    readonly StackPanel tabs=new(){Orientation=Orientation.Horizontal};
    readonly ListBox list=new(){BorderThickness=new(0),Background=Brushes.Transparent,HorizontalContentAlignment=HorizontalAlignment.Stretch};
    readonly List<long> chosen=[];
    readonly TextBlock empty=new(){Text="История пуста",HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    readonly Border shell=new(){BorderThickness=new(1),CornerRadius=new(14),Padding=new(8)};
    readonly Grid body=new();
    readonly Button apply=new(){Visibility=Visibility.Collapsed};
    readonly DispatcherTimer hover=new(){Interval=TimeSpan.FromMilliseconds(350)};
    readonly Popup preview=new(){AllowsTransparency=true,StaysOpen=true,Placement=PlacementMode.Right,HorizontalOffset=12};
    ListBoxItem? pointed;
    Brush muted=Brushes.Gray,accent=Brushes.Blue,tint=Brushes.LightBlue,surface=Brushes.White;
    int group;
    bool more,loading,menuOpen;
    public Target? Destination;
    public PanelWindow(Controller controller)
    {
        owner=controller;
        layout=controller.Options.Layout;
        release.Tick+=(_,_)=>{
            release.Stop();
            if(!IsVisible && !menuOpen) Close();
        };
        Closed+=(_,_)=>{release.Stop(); StopPreview();};
        WindowStyle=WindowStyle.None;
        AllowsTransparency=true;
        Background=Brushes.Transparent;
        ResizeMode=ResizeMode.NoResize;
        Topmost=true;
        ShowInTaskbar=false;
        FontFamily=new("Segoe UI");
        SizeToContent=SizeToContent.Height;
        BuildPanel();
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(list,ScrollBarVisibility.Auto);
        list.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((_,e)=>{
            if(e.VerticalChange!=0) StopPreview();
            if(IsVisible && more && e.VerticalOffset+e.ViewportHeight>=e.ExtentHeight-3) LoadMore();
        }));
        list.PreviewMouseWheel+=(_,_)=>StopPreview();
        hover.Tick+=(_,_)=>{hover.Stop(); if(pointed?.IsMouseOver==true)
        {
            if(WithDetail) list.SelectedItem=pointed;
            else owner.Guard(()=>Preview((Summary)pointed.Tag));
        }};
        PreviewKeyDown+=Keys;
        Deactivated+=(_,_)=>{if(!menuOpen && IsVisible) Dismiss();};
        SourceInitialized+=(_,_)=>Decorate(this,Dark);
    }
    static bool Dark=>Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1) is 0;
    static Brush Paint(string hex)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    static readonly ControlTemplate ButtonSkin=(ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Button">
          <Border Name="area" CornerRadius="6" Background="{TemplateBinding Background}" Padding="{TemplateBinding Padding}">
            <ContentPresenter VerticalAlignment="Center" HorizontalAlignment="Center"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="area" Property="Background" Value="#248397AD"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);
    static readonly ControlTemplate RowSkin=(ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="ListBoxItem">
          <Border Name="back" Margin="0,1" CornerRadius="7" Background="{TemplateBinding Background}" Padding="{TemplateBinding Padding}">
            <Grid>
              <Border Name="marker" Width="3" Height="16" CornerRadius="2" Margin="-9,0,0,0" HorizontalAlignment="Left" Background="{DynamicResource Marker}" Visibility="Collapsed"/>
              <ContentPresenter/>
            </Grid>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="back" Property="Background" Value="#208598AD"/></Trigger>
            <Trigger Property="IsSelected" Value="True">
              <Setter TargetName="back" Property="Background" Value="{DynamicResource Highlight}"/>
              <Setter TargetName="marker" Property="Visibility" Value="Visible"/>
              <Setter Property="Foreground" Value="{DynamicResource SelectedInk}"/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);
    Button ActionButton(string label,string hint,Action click)
    {
        var b=new Button{Template=ButtonSkin,Content=label,FontFamily=new("Segoe MDL2 Assets"),FontSize=13,Height=32,MinWidth=32,ToolTip=hint,
            Background=Brushes.Transparent,Foreground=Foreground,BorderThickness=new(0),Focusable=false};
        b.Click+=(_,_)=>owner.Guard(click);
        return b;
    }
    internal void RenderTest(string file,int selected=0)
    {
        var handle=new WindowInteropHelper(this).EnsureHandle();
        if(handle==0) throw new InvalidOperationException("Не создано окно");
        StylePanel();
        Reload();
        list.SelectedIndex=selected;
        stage.Measure(new Size(Width,1000));
        stage.Arrange(new Rect(0,0,Width,stage.DesiredSize.Height));
        stage.UpdateLayout();
        Dispatcher.Invoke(()=>{},DispatcherPriority.ContextIdle);
        stage.UpdateLayout();
        var bitmap=new RenderTargetBitmap((int)stage.ActualWidth,(int)stage.ActualHeight,96,96,PixelFormats.Pbgra32);
        bitmap.Render(stage);
        File.WriteAllBytes(file,Cliplet.Content.Encode(bitmap));
    }
    public void Open(Target target)
    {
        release.Stop();
        Destination=target;
        group=0;
        StylePanel();

        Reload();
        var area=Forms.Screen.FromPoint(target.Point).WorkingArea;
        var handle=new WindowInteropHelper(this).EnsureHandle();
        Decorate(this,Dark);
        Left=area.Left; Top=area.Top;
        Show();
        Activate();
        UpdateLayout();
        Place();
        if(SystemParameters.ClientAreaAnimation) BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(125)));
        list.Focus();
    }
    void Place()
    {
        if(Destination is not Target target) return;
        var handle=new WindowInteropHelper(this).Handle;
        var area=Forms.Screen.FromPoint(target.Point).WorkingArea;
        var scale=VisualTreeHelper.GetDpi(this);
        double x=Math.Clamp(target.Point.X,area.Left,Math.Max(area.Left,area.Right-ActualWidth*scale.DpiScaleX));
        double y=target.Point.Y+8-ShadowSpace*scale.DpiScaleY;
        if(y+ActualHeight*scale.DpiScaleY>area.Bottom) y=target.Point.Y-ActualHeight*scale.DpiScaleY-8;
        SetWindowPos(handle,0,(int)x,(int)Math.Max(area.Top,y),0,0,5);
    }
    [DllImport("user32")] static extern bool SetWindowPos(nint h,nint after,int x,int y,int w,int height,uint flags);
    public void Dismiss()
    {
        StopPreview();
        more=false;
        Hide();
        release.Start();
        ClearDetail();
        list.Items.Clear();
        chosen.Clear();
    }
    public void Reload()
    {
        StopPreview();
        more=false;
        ClearDetail();
        list.Items.Clear();
        chosen.Clear();
        UpdateSelection();
        foreach(Button tab in tabs.Children)
        {
            bool active=tabs.Children.IndexOf(tab)==group;
            tab.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
            tab.Foreground=active?(Rail?Brushes.White:Foreground):muted;
            tab.Background=active?(Rail?accent:WithDetail?tint:card):Brushes.Transparent;
            tab.BorderBrush=accent;
            tab.BorderThickness=new(0,0,0,active?2:0);
        }
        LoadMore();
        int n=list.Items.Count;
        LayoutRows(n);
        empty.Text=owner.Options.Paused?"Запись приостановлена":group==0?"Здесь появятся скопированные материалы":"В этой категории пока пусто";
        empty.Visibility=n==0?Visibility.Visible:Visibility.Collapsed;
        if(n>0) { list.SelectedIndex=0; list.ScrollIntoView(list.Items[0]); }
    }
    void LoadMore()
    {
        if(loading) return;
        loading=true;
        try
        {
            var page=owner.Archive.Page(group,list.Items.Count,PageSize);
            more=page.Count==PageSize;
            foreach(var info in page) list.Items.Add(Row(info));
        }
        finally { loading=false; }
    }
    ListBoxItem Row(Summary item)
    {
        var row=new ListBoxItem{Template=RowSkin,Tag=item,Height=Pitch,Padding=new(9,0,5,0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var dock=new DockPanel{LastChildFill=true,Background=Brushes.Transparent};
        row.Content=dock;
        var pin=ActionButton(item.Pin?"\uE77A":"\uE718",item.Pin?"Открепить":"Закрепить",()=>{owner.Archive.Pin(item.Id);Reload();});
        pin.MinWidth=25;
        pin.Height=25;
        pin.Foreground=item.Pin?accent:muted;
        pin.Opacity=item.Pin?1:0;
        DockPanel.SetDock(pin,Dock.Right);
        dock.Children.Add(pin);
        var time=new TextBlock{Text=When(item.Time),Foreground=muted,FontSize=11,Margin=new(8,0,0,0),VerticalAlignment=VerticalAlignment.Center};
        if(WithDetail) time.Visibility=Visibility.Collapsed;
        row.Selected+=(_,_)=>{
            if(Rail) { time.Foreground=Brushes.White; pin.Foreground=Brushes.White; }
        };
        row.Unselected+=(_,_)=>{
            time.Foreground=muted;
            pin.Foreground=item.Pin?accent:muted;
        };
        DockPanel.SetDock(time,Dock.Right);
        dock.Children.Add(time);
        var icon=new Border{Width=20,Height=20,Margin=new(0,0,9,0),CornerRadius=new(5),Background=Brushes.Transparent};
        string glyph=item.Kind switch {"Ссылка"=>"\uE71B","Код"=>"\uE943","Почта"=>"\uE715","Телефон"=>"\uE717","Путь" or "Файл"=>"\uE8B7",_=>"\uE8A5"};
        if(item.Group==2)
        {
            var thumbnail=new Image{Stretch=Stretch.UniformToFill,Clip=new RectangleGeometry(new Rect(0,0,20,20),4,4)};
            void LoadThumbnail()
            {
                if(thumbnail.Source==null && owner.Archive.Thumbnail(item.Id) is byte[] bytes)
                    thumbnail.Source=Cliplet.Content.Decode(bytes);
            }
            if(list.Items.Count<7) owner.Guard(LoadThumbnail);
            thumbnail.Loaded+=(_,_)=>owner.Guard(LoadThumbnail);
            thumbnail.Unloaded+=(_,_)=>thumbnail.Source=null;
            icon.Child=thumbnail;
        }
        else if(Cliplet.Content.Swatch(item.Label) is Color swatch) icon.Child=new Border{Width=15,Height=15,CornerRadius=new(4),Background=new SolidColorBrush(swatch)};
        else icon.Child=new TextBlock{Text=item.Kind=="Текст"?"T":item.Kind=="Код"?"<>":glyph,FontWeight=FontWeights.Medium,FontFamily=new(item.Kind is "Текст" or "Код"?"Segoe UI":"Segoe MDL2 Assets"),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        dock.Children.Add(icon);
        dock.Children.Add(new TextBlock{Text=item.Label,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center});
        row.MouseEnter+=(_,_)=>{pin.Opacity=1; StopPreview(); pointed=row; hover.Start();};
        row.MouseLeave+=(_,_)=>{if(!item.Pin) pin.Opacity=0; StopPreview();};
        row.PreviewMouseRightButtonUp+=(_,e)=>{e.Handled=true;StopPreview();ShowMenu(owner.Menu(item));};
        row.PreviewMouseLeftButtonDown+=(_,e)=>{
            if(pin.IsMouseOver) return;
            e.Handled=true;
            list.SelectedItem=row;
            if(Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                if(!chosen.Remove(item.Id)) chosen.Add(item.Id);
                row.Background=chosen.Contains(item.Id)?tint:Brushes.Transparent;
                UpdateSelection();
            }
            else owner.Transfer([item.Id],false,Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        };
        return row;
    }
    void ShowMenu(ContextMenu menu)
    {
        menuOpen=true;
        menu.Closed+=(_,_)=>{menuOpen=false; if(!IsActive) Dismiss();};
        menu.IsOpen=true;
    }
    public void RefreshTimes()
    {
        foreach(ListBoxItem row in list.Items)
        {
            var item=(Summary)row.Tag;
            if(!item.Pin && owner.Options.Hours>0 && Archive.Now-item.Time>=owner.Options.Hours*3600000L)
            {
                Reload();
                return;
            }
            ((TextBlock)((DockPanel)row.Content).Children[1]).Text=When(item.Time);
            if(WithDetail && shownId==item.Id)
            {
                UpdateDetailTime(item);
            }
        }
    }
    public static string When(long stamp)
    {
        var dt=DateTimeOffset.FromUnixTimeMilliseconds(stamp).LocalDateTime;
        var age=DateTime.Now-dt;
        if(age.TotalMinutes<1) return "Сейчас";
        if(age.TotalHours<1) return $"{(int)age.TotalMinutes} мин назад";
        if(dt.Date==DateTime.Today) return dt.ToString("HH:mm");
        return dt.Date==DateTime.Today.AddDays(-1)?"Вчера, "+dt.ToString("HH:mm"):dt.ToString("dd.MM.yyyy HH:mm");
    }
    void UpdateSelection()
    {
        apply.Visibility=chosen.Count==0?Visibility.Collapsed:Visibility.Visible;
        apply.Content=$"Вставить выбранные ({chosen.Count})   ↵";
    }
    void StopPreview()
    {
        pointed=null;
        hover.Stop();
        preview.IsOpen=false;
        preview.Child=null;
    }
    void Preview(Summary item)
    {
        var content=owner.Archive.Get(item.Id);
        var stack=new StackPanel{MaxWidth=320,MaxHeight=345};
        stack.Children.Add(new TextBlock{Text=item.Kind,FontSize=12,Foreground=muted,Margin=new(0,0,0,8)});
        if(content.Image!=null) stack.Children.Add(new Image{Source=Cliplet.Content.Decode(content.Image,480),MaxHeight=300});
        else
        {
            string s=content.Text;
            if(content.Files!=null)
            {
                s=string.Join("\n",content.Files.Take(8));
                if(content.Files.Length==1 && File.Exists(s)) s+=$"\n{new FileInfo(s).Length:N0} байт";
            }
            if(Cliplet.Content.Swatch(s.Trim()) is Color c) stack.Children.Add(new Border{Height=90,Width=200,Background=new SolidColorBrush(c)});
            stack.Children.Add(new TextBlock{Text=s[..Math.Min(s.Length,1800)],TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis,MaxHeight=290,Foreground=Foreground,FontFamily=item.Kind=="Код"?new FontFamily("Consolas"):FontFamily});
        }
        preview.PlacementTarget=this;
        preview.Child=new Border{Background=surface,BorderBrush=shell.BorderBrush,BorderThickness=new(1),CornerRadius=new(10),Padding=new(14),Child=stack};
        preview.IsOpen=true;
    }
    void Submit(bool copy=false)
    {
        if(list.SelectedItem is ListBoxItem row)
            owner.Transfer(chosen.Count>0?[..chosen]:[((Summary)row.Tag).Id],copy,Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
    }
    void Keys(object sender,KeyEventArgs e)
    {
        StopPreview();
        e.Handled=true;
        if(e.Key==Key.Escape) Dismiss();
        else if(e.Key==Key.Enter) Submit();
        else if(e.Key==Key.C && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) Submit(true);
        else if(e.Key==Key.Delete && list.SelectedItem is ListBoxItem row) owner.Remove((Summary)row.Tag,false);
        else if(e.Key>=Key.D1 && e.Key<=Key.D9 && e.Key-Key.D1<list.Items.Count)
            owner.Transfer([((Summary)((ListBoxItem)list.Items[e.Key-Key.D1]).Tag).Id],false,false);
        else
        {
            if(e.Key is Key.Up or Key.Down)
                for(int i=0;i<Math.Min(9,list.Items.Count);i++)
                {
                    var number=(TextBlock)((DockPanel)((ListBoxItem)list.Items[i]).Content).Children[1];
                    number.Visibility=Visibility.Visible;
                    number.Text=$"  {i+1}  ";
                }
            e.Handled=false;
        }
    }
}
