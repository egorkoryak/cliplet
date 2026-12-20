namespace Cliplet;

sealed class Preferences : Window
{
    readonly StackPanel form=new(){Margin=new(22,16,22,18)};
    readonly Options settings;
    static readonly int[] Durations=[1,6,12,24,72,168,720,0,-1];
    static string Shortcut(Options value) =>
        ((ModifierKeys)value.Modifiers).ToString().Replace(", "," + ")+" + "+KeyInterop.KeyFromVirtualKey(value.KeyCode);
    public Preferences(Controller owner)
    {
        settings=owner.Options with {};
        Title="Настройки Cliplet";
        Width=430;
        SizeToContent=SizeToContent.Height;
        ResizeMode=ResizeMode.NoResize;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        FontFamily=new("Segoe UI");
        FontSize=14;
        Content=form;
        var startup=new CheckBox{Content="Запускать вместе с Windows",IsChecked=settings.Startup};
        form.Children.Add(startup);
        LabelFor("Вид панели");
        var layout=new ComboBox{Padding=new(6),DisplayMemberPath="Value",SelectedValuePath="Key",
            ItemsSource=new Dictionary<PanelLayout,string>
            {
                [PanelLayout.Preview]="С просмотром",
                [PanelLayout.Frost]="Матовое стекло",
                [PanelLayout.Rail]="Боковая лента"
            },
            SelectedValue=settings.Layout};
        var description=new TextBlock{FontSize=12,Foreground=SystemColors.GrayTextBrush,Margin=new(1,4,0,0)};
        void DescribeLayout()
        {
            description.Text=layout.SelectedValue switch
            {
                PanelLayout.Frost=>"Категории вверху, предпросмотр при наведении.",
                PanelLayout.Rail=>"Значки категорий слева, компактные строки.",
                _=>"Предпросмотр справа, категории внизу."
            };
        }
        layout.SelectionChanged+=(_,_)=>DescribeLayout();
        DescribeLayout();
        form.Children.Add(layout);
        form.Children.Add(description);
        LabelFor("Сочетание клавиш • нажмите для изменения");
        var key=new TextBox{IsReadOnly=true,Text=Shortcut(settings),Padding=new(6)};
        key.PreviewKeyDown+=(_,e)=>{
            var actual=e.Key==Key.System?e.SystemKey:e.Key;
            if(actual==Key.Tab) return;
            e.Handled=true;
            if(Keyboard.Modifiers==0 || actual is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;
            settings.KeyCode=KeyInterop.VirtualKeyFromKey(actual);
            settings.Modifiers=(int)Keyboard.Modifiers;
            key.Text=Shortcut(settings);
        };
        form.Children.Add(key);
        LabelFor("Срок хранения");
        var duration=new ComboBox{ItemsSource=new[]{"1 час","6 часов","12 часов","24 часа","3 дня","7 дней","30 дней","Бессрочно","Другой срок в часах"},Padding=new(6)};
        var hours=new TextBox{Text=settings.Hours.ToString(),Padding=new(6)};
        duration.SelectionChanged+=(_,_)=>hours.Visibility=duration.SelectedIndex==8?Visibility.Visible:Visibility.Collapsed;
        int idx=Array.IndexOf(Durations,settings.Hours);
        duration.SelectedIndex=idx<0?8:idx;
        form.Children.Add(duration);
        form.Children.Add(hours);
        LabelFor($"Лимит в ГБ   •   занято {owner.Archive.Used/1048576d:N2} МБ");
        var limit=new TextBox{Text=settings.Gigabytes.ToString(),Padding=new(6)};
        form.Children.Add(limit);
        LabelFor("Папка зашифрованной истории");
        var path=new TextBox{Text=settings.Folder,IsReadOnly=true,Padding=new(6)};
        form.Children.Add(path);
        var folder=new Button{Content="Выбрать папку…",Padding=new(9,4,9,4),Margin=new(0,6,0,8),HorizontalAlignment=HorizontalAlignment.Left};
        folder.Click+=(_,_)=>{
            using var dialog=new Forms.FolderBrowserDialog{SelectedPath=path.Text};
            if(dialog.ShowDialog()==Forms.DialogResult.OK) path.Text=dialog.SelectedPath;
        };
        form.Children.Add(folder);
        var status=new TextBlock{Foreground=Brushes.Firebrick,TextWrapping=TextWrapping.Wrap};
        form.Children.Add(status);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,10,0,0)};
        form.Children.Add(buttons);
        var cancel=new Button{Content="Отмена",IsCancel=true,Padding=new(16,6,16,6)};
        var save=new Button{Content="Сохранить",IsDefault=true,Margin=new(8,0,0,0),Padding=new(16,6,16,6)};
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        save.Click+=(_,_)=>{
            int h=Durations[duration.SelectedIndex];
            if(h<0 && (!int.TryParse(hours.Text,out h) || h<1 || h>876000)) {status.Text="Укажите срок от 1 до 876000 часов.";return;}
            if(!int.TryParse(limit.Text,out int gb) || gb<1) {status.Text="Укажите целое число ГБ от 1.";return;}
            settings.Layout=layout.SelectedValue is PanelLayout value?value:PanelLayout.Preview;
            settings.Hours=h;
            settings.Gigabytes=gb;
            settings.Folder=path.Text;
            settings.Startup=startup.IsChecked==true;
            if((h!=0 && (owner.Options.Hours==0 || h<owner.Options.Hours) || gb<owner.Options.Gigabytes)
               && MessageBox.Show(this,"Применить новые ограничения и удалить лишние незакреплённые записи?","Cliplet",MessageBoxButton.YesNo)!=MessageBoxResult.Yes) return;
            try {owner.Configure(settings); Close();}
            catch(IOException ex) {status.Text=ex.Message;}
            catch(Exception) {status.Text="Не удалось сохранить настройки. Проверьте доступ к папке.";}
        };
    }
    void LabelFor(string title)=>form.Children.Add(new TextBlock{Text=title,Margin=new(0,14,0,5)});
}
