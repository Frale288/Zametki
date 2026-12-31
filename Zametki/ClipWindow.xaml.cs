using System.Collections.ObjectModel;
using System.Windows.Documents;
using System.Windows.Automation;
namespace Zametki;

internal partial class ClipWindow:Window
{
    readonly ClipService service;
    MainWindow Notes=>service.Main;
    internal ClipPrefs P=>service.P;
    internal string section="История";
    ClipView View=>P.View(section);
    IntPtr handle;
    ClipNative.Target target=ClipNative.Target.Save(0);
    IInputElement? origin;
    double editorOffset;
    int selectionStart,selectionLength;
    internal void RestoreInput()
    {
        if(!Notes.IsActive||origin==null)return;
        Keyboard.Focus(origin);
        if(origin is TextBox box && box.SelectionStart==selectionStart&&box.SelectionLength==selectionLength)
            box.ScrollToVerticalOffset(editorOffset);
    }
    bool exiting,large,motion,loading,fetching,hasMore,restoring,busy;
    string layer="";
    Func<bool>? leaveCheck;
    Action? back;
    long[] queue=Array.Empty<long>();
    internal ObservableCollection<Fragment> items=new();
    ClipView? loadedView;
    Fragment? Current=>List.SelectedItem as Fragment;
    CancellationTokenSource? searchToken;
    long version;
    bool all;
    bool draggingScroll,reloadAfterDrag;
    Dictionary<string,BitmapSource> thumbs=new();
    Queue<string> thumbOrder=new();
    readonly Dictionary<string,Button> typeButtons=new();
    readonly Dictionary<string,Button> routes=new();
    readonly DispatcherTimer expires=new();
    internal string KeyName(string id)=>Notes.BoardHint(id);
    internal ClipWindow(ClipService s)
    {
        service=s;InitializeComponent();
        handle=new WindowInteropHelper(this).EnsureHandle();
        IsVisibleChanged+=(_,_)=>{if(!IsVisible)service.CancelWrite();Notes.UpdateOutsideInput();};
        Closing+=(_,e)=>{if(!exiting){e.Cancel=true;Leave(true);}};
        PreviewKeyDown+=KeyDownHandler;
        SizeChanged+=(_,_)=>Layout();
        FirstSplit.DragCompleted+=(_,_)=>{P.Side=Side.ActualWidth;P.Middle=Middle.ActualWidth;};
        LastSplit.DragCompleted+=(_,_)=>P.Middle=Middle.ActualWidth;
        List.ItemTemplate=new DataTemplate(){VisualTree=new FrameworkElementFactory(typeof(ClipRow))};
        List.ItemsSource=items;
        List.SelectionChanged+=(_,e)=>{
            if(restoring)return;
            all=false;ShowSelection(e);UpdateKeys();RenderDetails();
        };
        List.PreviewMouseRightButtonDown+=(_,e)=>{
            if(Row(e.OriginalSource) is {} row){if(!row.IsSelected)List.SelectedItem=row.DataContext;e.Handled=true;Actions(row);}
        };
        List.MouseDoubleClick+=(_,e)=>{if(Row(e.OriginalSource)!=null&&e.ChangedButton==MouseButton.Left)Execute("cbPaste");};
        List.AddHandler(Thumb.DragStartedEvent,new DragStartedEventHandler((_,_)=>draggingScroll=true),true);
        List.AddHandler(Thumb.DragCompletedEvent,new DragCompletedEventHandler((_,_)=>{
            draggingScroll=false;
            if(reloadAfterDrag){reloadAfterDrag=false;Reload(true);}
            else if(Scroller(List) is {} scroll&&scroll.ScrollableHeight-scroll.VerticalOffset<=12)More();
        }),true);
        List.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((_,e)=>{
            UpdateTop(e.VerticalOffset);
            if(e.VerticalChange>0&&e.ExtentHeight-e.VerticalOffset-e.ViewportHeight<=12)More();
        }));
        DragOrder();
        Search.TextChanged+=(_,_)=>{
            Prompt.Visibility=ClearQuery.Visibility=Hidden;
            if(Search.Text=="")Prompt.Visibility=Visible;else ClearQuery.Visibility=Visible;
            if(!restoring)Reload();
        };
        foreach(string name in new[]{"Все","Текст","Фото","Ссылки","Код","Файлы"}){
            var b=ButtonOf(name,()=>{View.Kind=name;Reload();Search.Focus();});b.Padding=new(1,4,1,4);b.FontSize=13;
            typeButtons[name]=b; Types.Children.Add(b);
        }
        foreach(var (glyph,name,cmd) in new[]{("\uE8C8","Копировать","cbCopy"),("\uE718","Закрепить","cbPin"),("\uE734","Избранное","star"),("\uE70F","Изменить","cbEdit"),("\uE74D","Удалить","cbDelete")}){
            var b=Icon(glyph,name,()=>Execute(cmd));b.Tag=cmd;Tools.Children.Add(b);
        }
        Tools.Children.Insert(0,ButtonOf("Вставить",()=>Execute("cbPaste"),true));
        expires.Tick+=(_,_)=>{expires.Stop();Purge();Reload();service.Wake();};
        Theme();
    }
    ListBoxItem? Row(object o)=>ItemsControl.ContainerFromElement(List,o as DependencyObject) as ListBoxItem;
    internal void Theme()
    {
        bool high=SystemParameters.HighContrast;
        bool dark=P.Theme=="Как в заметках"?Notes.AppDark:P.Theme=="Тёмная";
        MainWindow.Palette(Resources,dark,high);
        if(!high){
            void ColorOf(string name,string d,string l){var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark?d:l));brush.Freeze();Resources[name]=brush;}
            ColorOf("Accent","#82D1FF","#006498");ColorOf("Action","#92D6FF","#00689F");
            ColorOf("Active","#223F58","#D7EFFF");ColorOf("HitFill","#A5DDFF","#A3DBFC");
            ColorOf("FocusLine","#6A7DCBFA","#814589BE");ColorOf("ListBy","#FB171C23","#FCF7FAFD");
            ColorOf("Paper","#1C222B","#FCFDFF");ColorOf("Shell","#151D28","#EDF6FF");
            ColorOf("Composer","#DE202C39","#F0FFFFFF");
        }
        motion=!high&&P.Motion&&SystemParameters.ClientAreaAnimation;
        bool glass=!high&&P.Glass&&OperatingSystem.IsWindowsVersionAtLeast(10,0,22621)&&
            (int?)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","EnableTransparency",1)!=0;
        int a=dark?1:0,round=2,mat=glass?3:1;
        Native.DwmSetWindowAttribute(handle,20,ref a,4);Native.DwmSetWindowAttribute(handle,33,ref round,4);
        if(Native.DwmSetWindowAttribute(handle,38,ref mat,4)!=0)glass=false;
        System.Windows.Shell.WindowChrome.GetWindowChrome(this).GlassFrameThickness=glass?new Thickness(-1):new Thickness(0);
        Background=glass?Brushes.Transparent:(Brush)FindResource("Shell");
        var tint=((SolidColorBrush)FindResource("Shell")).Clone();tint.Opacity=glass?.84:1;ShellGrid.Background=tint;
        Topmost=P.Top;
        Keep.SetResourceReference(BackgroundProperty,P.Top?"Active":"TransparentFill");
        Keep.SetResourceReference(ForegroundProperty,P.Top?"Accent":"ChromeInk");
        UpdateKeys();
    }
    internal void UpdateKeys()
    {
        string Tip(string name,string id)=>KeyName(id)==""?name:name+" · "+KeyName(id);
        string ActionHint(string id,string name)=>KeyName(id)==""?"":KeyName(id)+"   "+name;
        Gear.ToolTip=Tip("Настройки буфера","cbSettings");
        ToTop.ToolTip=Tip("В начало списка","cbTop");
        Wide.ToolTip=P.Expanded?"Компактный режим":"Расширенный режим";Wide.Content=P.Expanded?"\uE73F":"\uE740";
        bool active=P.Recording(Fragment.Now);
        RecordText.Text=P.Private?"Приватно":!P.Enabled?"Отключено":active?"Запись":P.Pause==long.MaxValue?"Пауза":"До "+Fragment.Date(P.Pause).ToString("HH:mm");
        PauseGlyph.Text=active?"\uE769":"\uE768";
        Dot.Fill=active?Brushes.MediumAquamarine:P.Enabled?Brushes.Goldenrod:(Brush)FindResource("Mute");
        HintBar.Text=layer!=""?ActionHint("cbBack","Назад"):all?"Выбраны все результаты":List.SelectedItems.Count>1?"Выбрано   "+List.SelectedItems.Count:
            string.Join("      ",new[]{ActionHint("cbPaste","Вставить"),ActionHint("cbPlain",ActualWidth<540?"Текст":"Без оформления")}.Where(s=>s!=""));
        MoreButton.Visibility=layer==""?Visible:Collapsed;
        UpdateTop(Scroller(List)?.VerticalOffset??0);
        QueueButton.Visibility=layer==""&&queue.Length>0?Visible:Collapsed;QueueButton.Content="Очередь · "+queue.Length;
        Caption.Text=layer=="settings"?"Настройки буфера":section=="История"||large||layer!=""?"Буфер обмена":section.TrimStart('@');
    }
    void Layout()
    {
        if(!IsInitialized||Middle==null)return;
        large=P.Expanded&&ActualWidth>=806;
        bool nav=large&&ActualWidth>=1000;
        FirstSplit.Visibility=nav?Visible:Collapsed;LastSplit.Visibility=Inspector.Visibility=large?Visible:Collapsed;
        Side.MinWidth=nav?155:0;Side.MaxWidth=nav?245:0;Side.Width=new(nav?Math.Clamp(P.Side,155,245):0);
        Right.MinWidth=large?293:0;Right.Width=large?new(1,GridUnitType.Star):new(0);
        Middle.MinWidth=large?394:0;Middle.MaxWidth=large?Math.Max(394,ActualWidth-Side.Width.Value-306):double.PositiveInfinity;
        Middle.Width=large?new(Math.Clamp(P.Middle,394,Middle.MaxWidth)):new(1,GridUnitType.Star);
        UpdateKeys();if(large&&IsVisible&&layer=="")RenderDetails();
    }
    void Place()
    {
        var screen=Forms.Screen.FromHandle(target.Valid()?target.Window:handle);
        var a=screen.WorkingArea;var pt=Forms.Cursor.Position;
        double scale=VisualTreeHelper.GetDpi(this).DpiScaleX;
        if(Native.GetDpiForMonitor(Native.MonitorFromPoint(new(a.X+a.Width/2,a.Y+a.Height/2),2),0,out uint dpi,out _)==0)scale=dpi/96d;
        bool settings=layer=="settings";
        int w=Math.Min(a.Width,(int)(scale*(settings?885:P.Expanded?P.WideW:P.SmallW)));
        int h=Math.Min(a.Height,(int)(scale*(settings?704:P.Expanded?P.WideH:P.SmallH)));
        int x=P.Cursor&&a.Contains(pt)?pt.X+10:a.Left+(a.Width-w)/2,y=P.Cursor&&a.Contains(pt)?pt.Y+12:a.Top+(a.Height-h)/2;
        Native.SetWindowPos(handle,0,Math.Clamp(x,a.Left,a.Right-w),Math.Clamp(y,a.Top,a.Bottom-h),w,h,0x14);
    }
    void RememberSize()
    {
        if(!IsVisible||layer!=""||WindowState!=WindowState.Normal)return;
        if(P.Expanded){P.WideW=ActualWidth;P.WideH=ActualHeight;}else{P.SmallW=ActualWidth;P.SmallH=ActualHeight;}
    }
    internal long Invocation {get;private set;}
    internal void Reveal(bool button)
    {
        service.CancelWrite();
        Invocation++;
        var w=button?new WindowInteropHelper(Notes).Handle:Native.GetForegroundWindow();
        if(w==0)w=Native.GetActiveWindow();
        if(w!=handle){
            target=ClipNative.Target.Save(w);
            origin=w==new WindowInteropHelper(Notes).Handle?FocusManager.GetFocusedElement(Notes):null;
            if(origin is TextBox box){editorOffset=box.VerticalOffset;selectionStart=box.SelectionStart;selectionLength=box.SelectionLength;}
        }
        if(IsVisible){WindowState=WindowState.Normal;Activate();Native.SetForegroundWindow(handle);if(layer=="")Search.Focus();return;}
        if(suspended){ResumeFromTray();return;}
        restoring=true;
        section=P.Remember?P.LastSection:"История";Search.Text=P.Remember?P.LastQuery:"";Search.CaretIndex=Search.Text.Length;
        restoring=false;if(routes.Count==0||P.Albums.Any(n=>!routes.ContainsKey("@"+n)))BuildNav();Place();Show();Place();Activate();Native.SetForegroundWindow(handle);
        if(!P.Asked||P.Private||service.Locked)Gate();
        else{Search.Focus();Keyboard.Focus(Search);Reload();}
        if(service.Error!="")Message(service.Error);
        Appear();
    }
    internal bool Leave(bool restore)
    {
        if(reviewing)return false;
        if(!IsVisible)return true;
        if(suspended&&service.Locked){Invocation++;Hide();return true;}
        if(leaveCheck!=null&&!leaveCheck())return false;
        Invocation++;RememberSize();Notes.EndCapture();leaveCheck=null;back=null;suspended=false;
        transformBody=null;copyBatch=null;suspendedFocus=null;
        P.LastSection=P.Remember?section:"История";P.LastQuery=P.Remember?Search.Text:"";
        Hide();service.Locked=P.Hello;
        Recording.IsEnabled=Wide.IsEnabled=Gear.IsEnabled=true;Overlay.Child=null;Overlay.Visibility=Collapsed;Body.Visibility=Visible;layer="";
        Purge();restoring=true;Search.Clear();Search.ClearUndoStack();restoring=false;
        Notice.Visibility=Collapsed;service.Save();
        if(restore){target.Return();RestoreInput();}
        return true;
    }
    internal void Shutdown()
    {
        if(IsVisible){
            RememberSize();
            P.LastSection=P.Remember?section:"История";
            P.LastQuery=P.Remember?Search.Text:"";
            service.Save();
        }
        searchToken?.Cancel();expires.Stop();exiting=true;Close();
    }
    internal void Purge()
    {
        pendingCommand=null;pendingSelection=0;
        expires.Stop();searchToken?.Cancel();version++;restoring=true;all=false;items.Clear();restoring=false;
        draggingScroll=reloadAfterDrag=hasMore=false;
        Details.Children.Clear();thumbs.Clear();thumbOrder.Clear();fetching=false;loading=false;
        if(layer is "preview" or "edit" or "queue"){leaveCheck=null;back=null;ClearLayer();}
    }
    void BuildNav()
    {
        Navigation.Children.Clear();routes.Clear();
        void Add(string id,string icon){
            var b=ButtonOf(id.TrimStart('@'),()=>Go(id));b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var row=new DockPanel();row.Children.Add(Text(icon,15,"Accent",true));row.Children.Add(new TextBlock{Text=id.TrimStart('@'),Margin=new(12,0,0,0),TextTrimming=TextTrimming.CharacterEllipsis});
            b.Content=row;b.Margin=new(0,1,0,1);b.Padding=new(10,8,7,8);routes[id]=b;Navigation.Children.Add(b);
        }
        Add("История","\uE81C");Add("Закреплённые","\uE718");Add("Избранное","\uE734");
        Navigation.Children.Add(Heading("Типы данных"));
        foreach(var t in Fragment.Types)Add(t,Glyph(t));
        var b=ButtonOf("Коллекции    ＋",()=>Collections(false));b.HorizontalContentAlignment=HorizontalAlignment.Left;b.Margin=new(0,12,0,4);b.SetResourceReference(ForegroundProperty,"Accent");Navigation.Children.Add(b);
        foreach(var n in P.Albums)Add("@"+n,"\uE8B7");
        Add("Корзина","\uE74D");
    }
    void Go(string id){section=id;restoring=true;Search.Text="";restoring=false;Reload();Search.Focus();}
    void Highlights()
    {
        foreach(var (k,b) in typeButtons.Concat(routes)){
            bool on=typeButtons.ContainsValue(b)?k==View.Kind:k==section;
            b.SetResourceReference(BackgroundProperty,on?"Active":"TransparentFill");b.SetResourceReference(ForegroundProperty,on?"Accent":"Mute");
            b.FontWeight=on?FontWeights.SemiBold:FontWeights.Normal;
        }
        var v=View;
        string criteria=string.Join("  ·  ",new[]{v.Days>0?v.Days+" дн.":"",v.Tag,v.Source,v.Favorite?"Избранное":"",v.Min>0?"от "+Fragment.Size(v.Min):"",v.Max>0?"до "+Fragment.Size(v.Max):"",typeButtons.ContainsKey(v.Kind)?"":v.Kind}.Where(x=>x!=""));
        ClearFilters.Visibility=criteria!=""?Visible:Collapsed;FilterText.Text="Сбросить   ×     "+criteria;ClearFilters.ToolTip=criteria;
        SortButton.ToolTip=v.Sort+(v.Reverse?" ↓":" ↑");Prompt.Text=section=="История"?"Поиск в истории…":"Поиск · "+section.TrimStart('@');
        UpdateKeys();
    }

    string? pendingCommand;
    int pendingSelection;
    internal void Reload(bool preserve=false)
    {
        if(!IsVisible||layer!=""||P.Private||service.Locked)return;
        if(preserve&&draggingScroll){reloadAfterDrag=true;return;}
        if(loadedView!=View)preserve=false;
        Highlights();pendingCommand=null;pendingSelection=0;loading=true;fetching=false;hasMore=false;
        searchToken?.Cancel();searchToken=new();version++;
        if(!preserve){restoring=true;items.Clear();restoring=false;all=false;Details.Children.Clear();Empty.Visibility=Collapsed;}
        LoadPage(0,preserve);
    }
    void More(){if(!fetching&&hasMore&&!draggingScroll&&IsVisible&&layer=="")LoadPage(items.Count,true);}
    async void LoadPage(int offset,bool preserve)
    {
        fetching=true;var token=searchToken!.Token;var q=Search.Text;var v=View with {};var where=section;
        try{
            int limit=offset>0?80:Math.Max(preserve?items.Count:0,Math.Max(32,(int)(List.ActualHeight/26)+6));
            var page=await service.Run(d=>d.Search(q,where,v,offset,limit,token),token);
            if(token.IsCancellationRequested)return;
            if(draggingScroll&&preserve){
                fetching=loading=false;
                if(offset==0)reloadAfterDrag=true;
                return;
            }
            var ids=preserve&&offset==0&&!all?List.SelectedItems.Cast<Fragment>().Select(c=>c.Id).ToHashSet():new();
            var scroll=Scroller(List);
            int position=preserve?(int)(scroll?.VerticalOffset??0):0;
            // Logical offsets count rows, so changes in row height do not move the viewport.
            long anchor=position>0&&position<items.Count?items[position].Id:0;
            restoring=true;
            var more=page.Count==limit;
            var now=Fragment.Now;
            page.RemoveAll(c=>c.Due>0&&c.Due<=now);
            for(int i=0;i<page.Count;i++){
                page[i].Position=offset+i+1;
                if(page[i].Id==anchor)position=offset+i;
            }
            if(offset==0){
                // Replacing a long result in one pass avoids a WPF notification per old row.
                loadedView=v;
                items=new(page);List.ItemsSource=items;
                if(ids.Count>0)foreach(var c in items.Where(c=>ids.Contains(c.Id)))List.SelectedItems.Add(c);
                if(items.Count>0&&List.SelectedItems.Count==0)List.SelectedIndex=Math.Min(pendingSelection,items.Count-1);
            }else foreach(var c in page)items.Add(c);
            if(all)List.SelectAll();
            // WPF can pin a viewer at its former end when the next page arrives.
            // Reapply the first visible index instead of following the growing extent.
            scroll?.ScrollToVerticalOffset(position);
            if(offset==0&&pendingSelection!=0){
                pendingSelection=0;
                if(Current!=null)List.ScrollIntoView(Current);
            }
            restoring=false;hasMore=more;loading=false;fetching=false;
            Empty.Visibility=items.Count==0?Visible:Collapsed;
            bool filtered=q!=""||View.Extra||View.Kind!="Все";
            EmptySymbol.Text=filtered?"\uE721":P.Recording(Fragment.Now)?"\uE77F":"\uE769";
            EmptyTitle.Text=filtered?"Совпадений нет":P.Private?"Приватный режим":!P.Enabled?"Запись выключена":!P.Recording(Fragment.Now)?"История на паузе":"Здесь пока пусто";
            EmptyHelp.Text=filtered?"Измените запрос или сбросьте фильтры.":!P.Recording(Fragment.Now)?"Управляйте записью в верхней части окна.":section=="История"?"Скопируйте текст, ссылку или изображение. Новые фрагменты появятся здесь.":"В этом разделе ещё нет фрагментов.";
            var due=items.Where(c=>c.Due>0).Select(c=>c.Due).DefaultIfEmpty().Min();
            expires.Stop();if(due>0){expires.Interval=TimeSpan.FromMilliseconds(Math.Clamp(due-Fragment.Now,1,86400000));expires.Start();}
            if(offset==0){UpdateKeys();RenderDetails();}
            if(pendingCommand!=null){var action=pendingCommand;pendingCommand=null;Execute(action);}
        }catch(Exception e){if(!token.IsCancellationRequested){restoring=loading=fetching=false;service.Fail(e);}}
    }
    internal static ScrollViewer? Scroller(DependencyObject o)
    {
        if(o is ScrollViewer s)return s;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(o);i++)if(Scroller(VisualTreeHelper.GetChild(o,i)) is {} result)return result;
        return null;
    }
    void UpdateTop(double offset)=>ToTop.Visibility=layer==""&&offset>0?Visible:Collapsed;
    void ToStart()
    {
        if(pendingCommand==null)pendingSelection=0;
        if(items.Count>0)List.SelectedIndex=0;
        Scroller(List)?.ScrollToTop();
        Search.Focus();
    }
    internal static IEnumerable<T> Descendants<T>(DependencyObject o) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(o);i++){
            var child=VisualTreeHelper.GetChild(o,i);
            if(child is T t)yield return t;else foreach(var x in Descendants<T>(child))yield return x;
        }
    }
    internal string Group(Fragment c)
    {
        if(View.Sort!="Копирование")return "";
        int index=c.Position-1;
        if(c.Pin)return index==0?"Закреплённые":"";
        var day=Fragment.Date(c.Rank).Date;
        if(index>0&&index<items.Count&&!items[index-1].Pin&&Fragment.Date(items[index-1].Rank).Date==day)return "";
        return day==DateTime.Today?"Сегодня":day==DateTime.Today.AddDays(-1)?"Вчера":day.ToString("d MMMM yyyy");
    }
    internal async void LoadThumbnail(Image img,Fragment c)
    {
        if(c.Asset=="")return;
        img.Tag=c.Id;var gen=version;
        if(!thumbs.TryGetValue(c.Asset,out var bitmap)){
            try{
                bitmap=await service.Run(d=>d.Photo(c.Asset) is {} bytes?ClipNative.Decode(bytes,112):null);
                if(gen!=version||bitmap==null||!IsVisible||c.Due!=0&&c.Due<=Fragment.Now)return;
                if(thumbs.TryAdd(c.Asset,bitmap))thumbOrder.Enqueue(c.Asset);
                while(thumbs.Count>60)thumbs.Remove(thumbOrder.Dequeue());
            }catch{return;}
        }
        if(img.Tag is long id&&id==c.Id)img.Source=bitmap;
    }
    void KeyDownHandler(object sender,KeyEventArgs e)
    {
        if(Notes.Capturing)return;
        if(suspended&&service.Locked){e.Handled=true;return;}
        HandleBoardChord(e,Chords.Read(e));
    }
    void HandleBoardChord(KeyEventArgs e,string chord)
    {
        var id=MainWindow.BoardKeys.Keys.FirstOrDefault(x=>x!="clipboard"&&Notes.BoardKey(x)==chord);
        if(id=="cbBack"){
            e.Handled=true;if(e.IsRepeat)return;
            if(layer==""||layer=="gate")Leave(true);else Back();
            return;
        }
        if(HandleCopyKey(e,chord,id))return;
        if(layer!=""){
            if(layer=="preview"&&id is "cbPaste" or "cbPlain" or "cbCopy"&&Keyboard.FocusedElement is not (Button or TextBox)){
                e.Handled=true;if(!e.IsRepeat)Execute(id);return;
            }
            if(layer=="preview"&&id=="cbPreview"&&Keyboard.FocusedElement is not TextBox){e.Handled=true;Back();}
            return;
        }
        if(chord is "Ctrl+A" or "Ctrl+Home"&&id==null&&List.IsKeyboardFocusWithin){e.Handled=true;return;}
        if(Keyboard.Modifiers==ModifierKeys.None && e.Key is Key.Up or Key.Down && Search.IsKeyboardFocusWithin){
            e.Handled=true;
            int step=e.Key==Key.Up?-1:1;
            // Preserve navigation ahead of a queued copy or paste, even before
            // the first query finishes. Later keys must not change its target.
            if(loading&&pendingCommand!=null)return;
            if(items.Count==0){
                if(loading)pendingSelection=Math.Max(0,pendingSelection+step);
                return;
            }
            int next=List.SelectedIndex+step;
            // Before the first layout there is no visible range to snap to.
            if(Scroller(List) is {ViewportHeight:>=1} viewer){
                int top=(int)viewer.VerticalOffset,bottom=top+(int)viewer.ViewportHeight-1;
                if(List.SelectedIndex<top||List.SelectedIndex>bottom)next=e.Key==Key.Up?bottom:top;
            }
            List.SelectedIndex=Math.Clamp(next,0,items.Count-1);List.ScrollIntoView(Current);
            if(List.SelectedIndex>=items.Count-3)More();return;
        }
        if(Keyboard.FocusedElement is TextBox && (Keyboard.FocusedElement!=Search||chord is "Space" or "Delete" or "Ctrl+A" or "Ctrl+C" or "Ctrl+V" or "Ctrl+X" or "Ctrl+Z" or "Ctrl+Y"||!chord.Contains('+')&&e.Key!=Key.Enter&&e.Key is not (>=Key.F1 and <=Key.F24)))return;
        if(Keyboard.FocusedElement is Button&&e.Key is Key.Enter or Key.Space)return;
        if(id==null)return;
        e.Handled=true;if(e.IsRepeat)return;
        if(loading&&id is "cbPaste" or "cbPlain" or "cbCopy"){pendingCommand=id;return;}
        Execute(id);
    }
    void Animate(Animatable t,DependencyProperty prop,double start,double end,int ms,bool moving=false)
    {
        double value=(double)t.GetValue(prop);
        t.BeginAnimation(prop,null);t.SetValue(prop,end);
        if(!motion||!IsVisible)return;
        t.BeginAnimation(prop,new DoubleAnimation(Math.Abs(value-end)>.001?value:start,end,TimeSpan.FromMilliseconds(ms)){EasingFunction=moving?MainWindow.Move:MainWindow.Out,FillBehavior=FillBehavior.Stop},HandoffBehavior.SnapshotAndReplace);
    }
    void Appear()
    {
        var t=(ScaleTransform)Rim.RenderTransform;if(t.IsFrozen)Rim.RenderTransform=t=new();
        Animate(t,ScaleTransform.ScaleXProperty,.97,1,160);Animate(t,ScaleTransform.ScaleYProperty,.97,1,160);
    }
    void ShowSelection(SelectionChangedEventArgs e)
    {
        if(!motion||e.AddedItems.Count!=1||e.RemovedItems.Count!=1)return;
        if(List.ItemContainerGenerator.ContainerFromItem(e.AddedItems[0]) is ListBoxItem next&&List.ItemContainerGenerator.ContainerFromItem(e.RemovedItems[0]) is ListBoxItem old&&next.Template.FindName("marker",next) is Border marker){
            double y=old.TranslatePoint(new Point(),next).Y;
            if(old.Template.FindName("marker",old) is Border{RenderTransform:TranslateTransform m})y+=m.Y;
            var t=new TranslateTransform();marker.RenderTransform=t;Animate(t,TranslateTransform.YProperty,Math.Clamp(y,-105,105),0,100,true);
        }
    }
    internal static string Glyph(string kind)=>kind switch{"Фото"=>"\uEB9F","Ссылки"=>"\uE71B","Код"=>"\uE943","Цвет"=>"\uE790","Файлы"=>"\uE8B7","Таблицы"=>"\uE80A","Шаблоны"=>"\uE8A5",_=>"\uE8C4"};
    internal static TextBlock Text(string text,double size=14,string tone="Ink",bool icon=false)
    {
        var t=new TextBlock{Text=text,FontSize=size,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
        t.SetResourceReference(ForegroundProperty,tone);if(icon)t.SetResourceReference(FontFamilyProperty,"Icons");return t;
    }
    internal static TextBlock Heading(string title){var t=Text(title,13,"Mute");t.Margin=new(9,17,0,6);t.FontWeight=FontWeights.SemiBold;return t;}
    internal Button ButtonOf(string caption,Action action,bool primary=false)
    {
        var b=new Button{Content=caption};
        if(primary)b.SetResourceReference(StyleProperty,"Primary");
        b.Click+=(_,_)=>action();return b;
    }
    internal new Button Icon(string glyph,string name,Action action){
        var b=ButtonOf(glyph,action);b.ToolTip=name;b.SetResourceReference(StyleProperty,"Icon");return b;
    }
    internal void Message(string s){Notice.Visibility=s==""?Collapsed:Visible;NoticeText.Text=s;}
    void Layer(string name,FrameworkElement child,Action? previous=null)
    {
        RememberSize();layer=name;transformBody=null;copyBatch=null;
        Recording.IsEnabled=Wide.IsEnabled=name=="";
        Gear.IsEnabled=name!="gate";back=previous;leaveCheck=null;Body.Visibility=Hidden;
        Overlay.Child=child;Overlay.Visibility=Visible;UpdateKeys();
        if(name=="settings")Place();
        if(name=="preview"||name=="settings"){
            var t=Overlay.RenderTransform as TranslateTransform;
            if(t==null||t.IsFrozen)Overlay.RenderTransform=t=new TranslateTransform();
            Animate(t,TranslateTransform.XProperty,14,0,200);
        }
    }
    void ClearLayer()
    {
        transformBody=null;copyBatch=null;
        Recording.IsEnabled=Wide.IsEnabled=Gear.IsEnabled=true;bool resized=layer=="settings";Notes.EndCapture();layer="";back=null;leaveCheck=null;
        Overlay.Child=null;Overlay.Visibility=Collapsed;Body.Visibility=Visible;if(resized)Place();
        BuildNav();UpdateKeys();Search.Focus();
    }
    void Back()
    {
        if(reviewing)return;
        if(leaveCheck!=null&&!leaveCheck())return;
        if(back!=null){var b=back;back=null;leaveCheck=null;b();return;}
        ClearLayer();if(P.Private||service.Locked||!P.Asked)Gate();else Reload(true);
    }
    void Gate()
    {
        Purge();
        var panel=new StackPanel{MaxWidth=402,Margin=new(22,16,22,16),VerticalAlignment=VerticalAlignment.Center};
        bool privacy=P.Private,locked=service.Locked;
        panel.Children.Add(Text(locked?"\uE72E":"\uE77F",34,"Accent",true));
        var title=Text(locked?"История заблокирована":privacy?"Приватный режим":"Запоминать скопированное?",21);
        title.Margin=new(0,14,0,8);title.FontWeight=FontWeights.SemiBold;panel.Children.Add(title);
        panel.Children.Add(Text(locked?"Подтвердите личность в Windows Hello.":privacy?"Запись приостановлена. Пропущенные фрагменты не попадут в историю.":"Новые копирования будут храниться на этом компьютере в зашифрованной истории без ограничения срока. Для файлов сохраняются только пути. Пароль без специальной метки может попасть в историю.",14,"Mute"));
        var row=new WrapPanel{Margin=new(0,21,0,0)};panel.Children.Add(row);
        var yes=ButtonOf(locked?"Разблокировать":privacy?"Выйти из приватного режима":"Включить историю",async ()=>{
            if(locked&&!await DeviceFeatures.Verify(handle)){Message("Не удалось подтвердить личность в Windows Hello.");return;}
            if(!IsVisible)return;
            if(locked)service.Locked=false;else if(privacy)P.Private=false;else{P.Enabled=P.Asked=true;}
            service.Save();ClearLayer();if(P.Private)Gate();else{Reload();service.Wake();}
        },true);row.Children.Add(yes);
        if(!locked&&!privacy)row.Children.Add(ButtonOf("Пока не включать",()=>{P.Asked=true;P.Enabled=false;service.Save();ClearLayer();Reload();}));
        Layer("gate",panel);yes.Focus();
    }
}
