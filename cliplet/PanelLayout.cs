using System.Windows.Media.Effects;
using Microsoft.Win32;

namespace Cliplet;

sealed partial class PanelWindow
{
    readonly PanelLayout layout;
    readonly Grid stage=new();
    readonly Border detail=new(){CornerRadius=new(12),Padding=new(12),Margin=new(8,0,0,0)};
    readonly Border divider=new();
    readonly StackPanel actions=new();
    readonly Border tabSurface=new(){CornerRadius=new(10)};
    bool WithDetail=>layout==PanelLayout.Preview;
    bool Rail=>layout==PanelLayout.Rail;
    int Pitch=>layout switch {PanelLayout.Rail=>34,PanelLayout.Frost=>36,_=>37};
    Brush card=Brushes.White;
    long? shownId;
    const int ShadowSpace=14;

    void BuildPanel()
    {
        FontSize=13;
        UseLayoutRounding=true;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        shell.CornerRadius=new(WithDetail?22:16);
        shell.Margin=new(ShadowSpace);
        shell.Effect=new DropShadowEffect{BlurRadius=15,ShadowDepth=3,Direction=270,Opacity=.20,Color=Colors.Black};
        var dock=new DockPanel();
        shell.Child=dock;
        stage.Children.Add(shell);
        Content=stage;

        var bar=new DockPanel();
        divider.Child=bar;
        DockPanel.SetDock(divider,Rail?Dock.Left:WithDetail?Dock.Bottom:Dock.Top);
        if(Rail)
        {
            divider.BorderThickness=new(0,0,1,0);
            divider.Padding=new(0,0,6,0);
            divider.Margin=new(0,0,5,0);
        }
        else if(WithDetail)
        {
            divider.BorderThickness=new(0,1,0,0);
            divider.Padding=new(0,5,0,0);
            divider.Margin=new(3,6,3,0);
        }
        else divider.Margin=new(1,0,1,7);
        dock.Children.Add(divider);
        actions.Orientation=tabs.Orientation=Rail?Orientation.Vertical:Orientation.Horizontal;
        DockPanel.SetDock(actions,Rail?Dock.Bottom:Dock.Right);
        actions.Children.Add(ActionButton("\uE712","Меню",()=>ShowMenu(owner.Menu())));
        actions.Children.Add(ActionButton("\uE8BB","Закрыть",Dismiss));
        bar.Children.Add(actions);
        tabSurface.HorizontalAlignment=HorizontalAlignment.Left;
        tabSurface.VerticalAlignment=VerticalAlignment.Top;
        tabSurface.Child=tabs;
        if(layout==PanelLayout.Frost) tabSurface.Padding=new(3);
        bar.Children.Add(tabSurface);
        var icons=new[]{"\uE80A","T","\uEB9F","\uE71B"};
        foreach(string title in new[]{"Все","Текст","Фото","Ссылки"})
        {
            int index=tabs.Children.Count;
            var tab=ActionButton(Rail?icons[index]:title,title,()=>{group=index; Reload();});
            if(!Rail || index==1) tab.FontFamily=FontFamily;
            tab.FontSize=Rail?15:12;
            tab.Height=Rail?34:WithDetail?31:26;
            tab.Padding=Rail?new(0):new(11,0,11,0);
            if(Rail) tab.Margin=new(0,0,0,3);
            System.Windows.Automation.AutomationProperties.SetName(tab,title);
            tabs.Children.Add(tab);
        }
        apply.Click+=(_,_)=>Submit();
        DockPanel.SetDock(apply,Dock.Bottom);
        apply.Height=32;
        dock.Children.Add(apply);
        dock.Children.Add(body);
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.Children.Add(list);
        body.Children.Add(empty);
        if(WithDetail)
        {
            body.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(0.73,GridUnitType.Star)});
            Grid.SetColumn(detail,1);
            body.Children.Add(detail);
        }
        list.SelectionChanged+=(_,_)=>{
            if(WithDetail && list.SelectedItem is ListBoxItem row)
                owner.Guard(()=>ShowDetail((Summary)row.Tag));
        };
        SizeChanged+=(_,_)=>{if(IsVisible) Place();};
    }

    void StylePanel()
    {
        bool dark=Dark;
        surface=Paint(dark?"#232731":"#F5F8FD");
        card=Paint(dark?"#343945":"#FFFFFF");
        Foreground=Paint(dark?"#F5F7FE":"#192337");
        muted=Paint(dark?"#BEC8D8":"#556176");
        accent=WithDetail?(dark?Brushes.White:Brushes.Black):Paint("#236AD7");
        tint=WithDetail?Paint(dark?"#32FFFFFF":"#1E000000"):Paint(dark?"#434B8DEA":"#22266FDE");
        var line=Paint(dark?"#32FFFFFF":"#24243759");
        divider.BorderBrush=line;
        shell.BorderBrush=line;
        bool transparent=!SystemParameters.HighContrast &&
            Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","EnableTransparency",1) is 1;
        shell.Background=Rail || !transparent ? surface : new LinearGradientBrush(
            dark?Color.FromArgb(235,37,43,56):Color.FromArgb(225,249,251,255),
            dark?Color.FromArgb(238,30,34,46):Color.FromArgb(228,232,239,253),35);
        detail.Background=card;
        empty.Foreground=muted;
        list.Foreground=Foreground;
        tabSurface.Background=layout==PanelLayout.Frost?line:Brushes.Transparent;
        Resources["Marker"]=Rail?Brushes.Transparent:accent;
        Resources["Highlight"]=Rail?accent:tint;
        Resources["SelectedInk"]=Rail?Brushes.White:Foreground;
        foreach(Button b in actions.Children) b.Foreground=muted;
    }

    void LayoutRows(int count)
    {
        double longest=list.Items.Cast<ListBoxItem>().Take(7).Select(row=>((Summary)row.Tag).Label.Length).DefaultIfEmpty().Max();
        double width=WithDetail?Math.Clamp(430+longest,476,544):Math.Clamp((Rail?376:350)+longest*1.35,Rail?412:395,Rail?470:448);
        if(Destination!=null)
        {
            var area=Forms.Screen.FromPoint(Destination.Point).WorkingArea;
            width=Math.Min(width,area.Width/VisualTreeHelper.GetDpi(this).DpiScaleX-2*ShadowSpace);
        }
        Width=width+2*ShadowSpace;
        body.Height=Math.Max(Rail?217:WithDetail&&count>0?148:66,Math.Min(7,count)*Pitch+3);
        if(WithDetail)
        {
            detail.Visibility=count>0?Visibility.Visible:Visibility.Collapsed;
            Grid.SetColumnSpan(empty,2);
        }
    }

    readonly TextBlock detailTime=new()
    {
        FontSize=11,TextAlignment=TextAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new(0,7,0,0)
    };
    void UpdateDetailTime(Summary item)
    {
        string type=item.Group==2?item.Label.Replace("Изображение","").Trim():item.Kind;
        detailTime.Text=type+"  ·  "+When(item.Time);
    }
    void ClearDetail()
    {
        if(detailTime.Parent is Grid previous) previous.Children.Remove(detailTime);
        detail.Child=null;
        shownId=null;
    }
    void ShowDetail(Summary item)
    {
        if(shownId==item.Id) return;
        ClearDetail();
        var content=owner.Archive.Get(item.Id);
        var grid=new Grid();
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        detailTime.Foreground=muted;
        UpdateDetailTime(item);
        Grid.SetRow(detailTime,1);
        grid.Children.Add(detailTime);
        if(content.Image!=null)
        {
            var picture=new Image{Source=Cliplet.Content.Decode(content.Image,400),Stretch=Stretch.Uniform};
            RenderOptions.SetBitmapScalingMode(picture,BitmapScalingMode.HighQuality);
            grid.VerticalAlignment=VerticalAlignment.Center;
            picture.SizeChanged+=(_,_)=>picture.Clip=new RectangleGeometry(new Rect(picture.RenderSize),8,8);
            grid.Children.Add(picture);
        }
        else
        {
            string value=content.Files==null?content.Text:string.Join(Environment.NewLine,content.Files.Take(8));
            var area=new DockPanel{VerticalAlignment=VerticalAlignment.Center};
            if(Cliplet.Content.Swatch(value.Trim()) is Color swatch)
            {
                var block=new Border{Background=new SolidColorBrush(swatch),Height=66,CornerRadius=new(8),Margin=new(0,0,0,8)};
                DockPanel.SetDock(block,Dock.Top);
                area.Children.Add(block);
            }
            area.Children.Add(new TextBlock{Text=value[..Math.Min(value.Length,1800)],TextWrapping=TextWrapping.Wrap,
                TextTrimming=TextTrimming.CharacterEllipsis,TextAlignment=item.Kind=="Код"?TextAlignment.Left:TextAlignment.Center,
                FontFamily=item.Kind=="Код"?new FontFamily("Consolas"):FontFamily,Foreground=Foreground});
            grid.Children.Add(area);
        }
        detail.Child=grid;
        shownId=item.Id;
    }
}
