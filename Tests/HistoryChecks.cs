namespace Zametki;

internal partial class ClipWindow
{
    internal Func<string,bool,bool>? TestConfirm;
    internal bool Reviewing=>reviewing;
    internal void OpenTestRule()=>RuleEditor(new(){Skip=true},-1);
}

public partial class MainWindow
{
    async Task HistoryShot(string name,FrameworkElement root)
    {
        if(Environment.GetEnvironmentVariable("ZAMETKI_SCREENS") is not {} folder)return;
        Directory.CreateDirectory(folder);
        await Task.Delay(240);await Frame();
        var image=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,PixelFormats.Pbgra32);
        image.Render(root);
        File.WriteAllBytes(Path.Combine(folder,name+".png"),Png(image));
    }

    async Task HistoryChecks(string arg)
    {
        var s=clips!;
        if(arg=="--clip-history-resume"){
            Expect(Keys("search")==""&&Keys("cbBack")==""&&Keys("cbPin")==""&&hotId!=0&&clipId!=0,"disabled shortcuts and both globals after restart");
            Expect(s.P.Policy.Default==new Lease(7)&&await s.Run(d=>d.Search("защищено","История",new()).Count)==1,"seven-day policy and protected history after restart");
            return;
        }
        if(hotId==0||clipId==0)
            Expect(AssignKeys(new(){{"global","Ctrl+Alt+Shift+F19"},{"clipboard","Ctrl+Alt+Shift+F20"}})=="","register alternative test shortcuts when defaults are busy");
        Hide();
        s.P.Asked=s.P.Enabled=true;s.P.Motion=false;s.P.Glass=false;
        var sample=SamplePic();
        await s.Work(d=>d.Seed(10000,false,sample));
        using var readGate=new ManualResetEventSlim(false);
        var held=s.Work(_=>{if(!readGate.Wait(TimeSpan.FromSeconds(8)))throw new TimeoutException("initial history query");});
        long earlyCopy=0;
        var hideAfterCopy=s.P.HideAfterCopy;
        s.P.HideAfterCopy=false;
        s.TestOutput=(c,_)=>{earlyCopy=c!.Id;return 1;};
        s.Toggle(false);var w=s.Window!;
        try{
            Expect(w.items.Count==0&&!w.LoadedList,"first page is still loading");
            w.TestKey(Key.Down);w.CommandForTest("Ctrl+Enter",Key.Enter);
        }finally{readGate.Set();}
        await held;
        async Task Ready(){
            await Frame();await WaitBoard(w);await Frame();
            await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        }
        await Ready();
        await WaitUntil(()=>earlyCopy!=0,"copy command during initial query");
        Expect(w.List.SelectedIndex==1&&earlyCopy==w.items[1].Id,"Down and Copy before first page arrives send the second result");
        readGate.Reset();earlyCopy=0;
        var heldSearch=s.Work(_=>{if(!readGate.Wait(TimeSpan.FromSeconds(8)))throw new TimeoutException("history filter query");});
        try{
            w.Search.Text="маршрут";w.TestKey(Key.Down);w.CommandForTest("Ctrl+Enter",Key.Enter);
            w.Search.Text="экспедиция";
        }finally{readGate.Set();}
        await heldSearch;await Ready();
        Expect(earlyCopy==0&&w.List.SelectedIndex==0,"a new search discards queued navigation and copy");
        readGate.Reset();
        var heldReset=s.Work(_=>{if(!readGate.Wait(TimeSpan.FromSeconds(8)))throw new TimeoutException("reset history query");});
        try{
            w.Search.Clear();w.TestKey(Key.Up);w.TestKey(Key.Down);w.TestKey(Key.Down);w.TestKey(Key.Up);
            w.CommandForTest("Ctrl+Enter",Key.Enter);w.TestKey(Key.Down);
        }finally{readGate.Set();}
        await heldReset;await Ready();await WaitUntil(()=>earlyCopy!=0,"copy during search reset");
        Expect(w.List.SelectedIndex==1&&earlyCopy==w.items[1].Id,"queued arrows respect the top and stop changing the target after copy");
        w.CommandForTest("Ctrl+Home",Key.Home);await Ready();
        s.P.HideAfterCopy=hideAfterCopy;
        s.TestOutput=null;
        var scroll=ClipWindow.Scroller(w.List)!;
        var rail=ClipWindow.Descendants<ScrollBar>(scroll).Single(x=>x.Orientation==Orientation.Vertical);
        var thumb=ClipWindow.Descendants<Thumb>(rail).Single();
        void CheckRows(string tag){
            var rows=ClipWindow.Descendants<ClipRow>(w.List).Where(row=>row.IsVisible&&row.DataContext is Fragment)
                .OrderBy(row=>row.TranslatePoint(new(),w.List).Y).ToArray();
            Expect(rows.Length>=2&&rows.All(row=>{
                var c=(Fragment)row.DataContext;
                return c.Position==w.items.IndexOf(c)+1&&ClipWindow.Descendants<TextBlock>(row).Any(t=>t.Text==c.Position.ToString());
            }),"rendered positions "+tag);
        }
        CheckRows("initial");
        for(int i=0;i<16;i++){
            var count=w.items.Count;
            double last=scroll.ScrollableHeight;
            scroll.ScrollToBottom();await Ready();
            Expect(w.items.Count==count+80&&Math.Abs(scroll.VerticalOffset-last)<=1,"one page without jumping "+i);
        }
        CheckRows("after recycling");
        await HistoryShot("long-list",w.ShellGrid);
        Expect(thumb.ActualWidth>=18&&thumb.ActualHeight>=50&&w.ToTop.IsVisible,"usable thumb and return button");
        var extent=w.items.Count;
        thumb.RaiseEvent(new DragStartedEventArgs(0,0){RoutedEvent=Thumb.DragStartedEvent});
        scroll.ScrollToBottom();await Ready();
        Expect(w.items.Count==extent,"dragging does not change the range under the pointer");
        thumb.RaiseEvent(new DragCompletedEventArgs(0,0,false){RoutedEvent=Thumb.DragCompletedEvent});
        await Ready();
        Expect(w.items.Count==extent+80,"release loads next page once");
        scroll.ScrollToVerticalOffset(750);await Ready();
        var first=w.items[(int)scroll.VerticalOffset].Id;
        await s.Record(new(){Text="Недавний фрагмент"},s.P);await Ready();
        Expect(w.items[(int)scroll.VerticalOffset].Id==first,"new data keeps same anchor");
        CheckRows("after refresh");
        s.P.Hide=false;
        long pasted=0;
        s.TestOutput=(c,_)=>{pasted=c!.Id;return 123;};
        s.TestPaste=(_,_)=>Task.FromResult(true);
        w.CommandForTest("Ctrl+D2",Key.D2);
        await WaitUntil(()=>pasted!=0,"numeric shortcut did not run");
        Expect(pasted==w.items[1].Id,"number points to result even after scrolling");
        Fire(w.ToTop);await Ready();
        Expect(scroll.VerticalOffset==0&&!w.ToTop.IsVisible&&w.List.SelectedIndex==0,"top button resets viewport and selection");
        s.P.HideAfterCopy=false;pasted=0;
        w.TestKey(Key.Down);w.CommandForTest("Ctrl+Enter",Key.Enter);
        await WaitUntil(()=>pasted!=0,"copy after arrow in long list");
        Expect(pasted==w.items[1].Id&&w.List.SelectedIndex==1&&w.IsVisible,"Down then Ctrl+Enter copies the second result after returning to the top");
        s.P.HideAfterCopy=hideAfterCopy;
        scroll.ScrollToVerticalOffset(530);await Ready();
        w.CommandForTest("Ctrl+Home",Key.Home);await Ready();
        Expect(scroll.VerticalOffset==0&&w.List.SelectedIndex==0,"keyboard jump to top");
        scroll.ScrollToVerticalOffset(350);await Ready();
        w.Search.Text="00004321";await Ready();
        Expect(w.items.Count==1&&w.items[0].Position==1&&scroll.VerticalOffset==0,"new query starts from one");
        w.Search.Clear();await Ready();
        await HistoryShot("history-top",w.ShellGrid);
        w.P.Theme="Светлая";w.P.Lines=5;w.P.Thumb=70;w.P.Gap=14;w.Theme();
        w.Width=490;w.Height=395;w.Reload();await Ready();
        scroll.ScrollToBottom();await Ready();
        Expect(thumb.ActualHeight>=50&&scroll.VerticalOffset>0&&scroll.VerticalOffset<32,"large rows in minimum window maintain position");
        CheckRows("dense light theme");await HistoryShot("small-list",w.ShellGrid);
        w.P.Theme="Тёмная";w.P.Lines=1;w.P.Thumb=34;w.P.Gap=7;w.Theme();
        w.Width=562;w.Height=610;w.Reload();await Ready();
        await CheckHistorySettings(w);
        await CheckRetention(w);
        w.Leave(false);
        await CheckLocalKeys(w);
    }

    async Task CheckHistorySettings(ClipWindow w)
    {
        w.OpenOptions("Резервные копии");await Frame();
        var toggle=ClipWindow.Descendants<CheckBox>(w.Overlay).Single();
        var fields=ClipWindow.Descendants<TextBox>(w.Overlay).Where(b=>b.IsReadOnly||int.TryParse(b.Text,out _)).ToArray();
        var folder=Named(w.Overlay,"Выбрать папку…");
        Expect(fields.Length==3&&fields.All(b=>!b.IsEnabled)&&!folder.IsEnabled&&((Panel)folder.Parent).Opacity<.6,"inactive backup inputs dimmed together");
        Expect(Named(w.Overlay,"Создать копию").IsEnabled&&Named(w.Overlay,"Восстановить…").IsEnabled,"manual backup and restore independent");
        await HistoryShot("backups-off",w.ShellGrid);
        toggle.IsChecked=true;
        Expect(fields.All(b=>b.IsEnabled)&&folder.IsEnabled&&((Panel)folder.Parent).Opacity==1,"backup fields enabled immediately");
        fields.Single(b=>b.Text=="24").Text="invalid";
        toggle.IsChecked=false;
        Fire(Named(w.Overlay,"Применить"));await WaitBoard(w);
        Expect(w.PanelName==""&&!w.P.Backups&&w.P.Hours==24,"disabled fields skipped during validation");
        w.OpenOptions("Автоматизация");w.OpenTestRule();await Frame();
        var skip=ClipWindow.Descendants<CheckBox>(w.Overlay).Single();
        var term=ClipWindow.Descendants<ComboBox>(w.Overlay).Single(box=>box.SelectedItem as string=="Наследовать");
        Expect(!term.IsEnabled,"skipped entries have no rule actions");
        skip.IsChecked=false;Expect(term.IsEnabled,"rule actions enabled");
        w.CloseForTest();w.CloseForTest();await WaitBoard(w);
    }

    async Task CheckRetention(ClipWindow w)
    {
        var s=clips!;
        const long day=86400000L;
        var now=Fragment.Now;
        var old=new Fragment{Text="старая запись"};
        var fresh=new Fragment{Text="свежая запись"};
        var pin=new Fragment{Text="защищено",Pin=true};
        var repeated=new Fragment{Text="повтор"};
        var seven=new ClipPolicy{Default=new(7)};
        await s.Work(d=>{
            var fast=d.Policy(seven,true);
            Expect(fast.Reviewed==10001&&fast.Count==0,"entire large database checked, not just loaded page");
            d.Clear();
            d.Clock=()=>now-21*day;
            foreach(var c in new Fragment[]{old,pin,repeated,new(){Text="корзина",Trash=true},
                new(){Text="личный",Own=new()},new(){Text="правило",Auto=new(30)},new(){Text="коллекция",Groups=["Проект"]}})
                d.Add(c,s.P,false);
            d.Clock=()=>now-7*day;
            d.Add(new(){Text="ровно неделя"},s.P);
            d.Clock=()=>now;
            d.Add(fresh,s.P);d.Add(new(){Text=repeated.Text},s.P);
            var preview=d.Policy(seven,true);
            Expect(preview.Reviewed==9&&preview.Count==3&&preview.Protected==3&&preview.Bytes>0&&preview.NextDue==now+7*day,"7 days includes exact boundary and trash, respects own, rule, album, pin and re-copy");
            Expect(d.Get(old.Id)!=null&&d.Get(old.Id)!.Due==0,"preview leaves contents and previous policy untouched");
            Expect(d.Policy(seven,true,true,s.P.Policy).Count==0,"new items only does not retroactively expire old history");
            var limit=d.Policy(seven with{Count=4},true);
            Expect(limit.Count==5&&limit.Protected==3&&d.Scalar("SELECT count(*) FROM item")==9,"mixed age and count forecast rolls back");
            Expect(d.Change([fresh.Id],s.P.Policy,x=>x.Own=new(7),forecast:true).Count==0,"one fresh item does not change old history");
            var changed=d.Change([old.Id],s.P.Policy,x=>x.Own=new(7),forecast:true);
            Expect(changed.Count==1&&d.Get(old.Id)!=null,"personal expiry counts only selected old item");
            d.Clock=()=>now+8*day;
            try{d.Policy(seven,false,approved:preview);throw new Exception("stale approval accepted");}
            catch(ChangedHistoryException){Expect(d.Scalar("SELECT count(*) FROM item")==9&&d.Get(old.Id)?.Due==0,"time advanced during confirmation rolls back transaction");}
            d.Clock=()=>now;
        });
        w.Reload();await WaitBoard(w);await Frame();
        var prompts=new List<(string message,bool final)>();bool acceptFirst=true,acceptFinal=false;
        w.TestConfirm=(message,final)=>{prompts.Add((message,final));return final?acceptFinal:acceptFirst;};
        async Task Apply(string button){
            prompts.Clear();Fire(Named(w.Overlay,button));
            await WaitUntil(()=>!w.Reviewing&&prompts.Count>0,"review did not finish: "+button+" "+w.NoticeText.Text);
            await WaitBoard(w);await Frame();
        }
        w.SelectForTest(old.Id);w.TestAction("term");await Frame();
        Fire(Named(w.Overlay,"7 дн."));await HistoryShot("personal",w.ShellGrid);
        acceptFirst=false;await Apply("Сохранить");
        Expect(prompts.Count==1&&!prompts[0].final&&w.PanelName=="term","cancel first confirmation");
        acceptFirst=true;await Apply("Сохранить");
        Expect(prompts.Count==2&&prompts[1].final&&await s.Run(d=>d.Get(old.Id)?.Own==null),"cancel second personal confirmation preserves item");
        w.CloseForTest();await WaitBoard(w);await Frame();
        w.SelectForTest(fresh.Id);w.TestAction("term");await Frame();
        Fire(Named(w.Overlay,"7 дн."));acceptFirst=false;await Apply("Сохранить");
        Expect(prompts.Count==1&&prompts[0].message.Contains("Только эта запись")&&prompts[0].message.Contains("ничего не удалится"),"one-item scope explained on fresh item");
        Fire(Named(w.Overlay,"Настроить срок для всей истории…"));await Frame();
        await HistoryShot("whole-history",w.ShellGrid);
        acceptFirst=true;
        await Apply("Рассчитать и применить");
        Expect(prompts.Count==2&&prompts[0].message.Contains("7 дней")&&prompts[1].message.Contains("— 3")&&s.P.Policy.Default.Value==0&&await s.Run(d=>d.Get(old.Id)!=null),"whole-history preview carries 7 days, cancel leaves old policy");
        acceptFinal=true;
        w.TestConfirm=(message,final)=>{
            prompts.Add((message,final));
            if(final)s.Run(d=>{d.Use(fresh.Id);return true;}).GetAwaiter().GetResult();
            return true;
        };
        await Apply("Рассчитать и применить");
        Expect(w.PanelName=="settings"&&w.NoticeText.Text.Contains("Повторите расчёт")&&await s.Run(d=>d.Get(old.Id)!=null),"intervening change invalidates both confirmations");
        w.TestConfirm=(message,final)=>{prompts.Add((message,final));return final?acceptFinal:acceptFirst;};
        await Apply("Рассчитать и применить");
        Expect(prompts.Count==2&&w.PanelName==""&&s.P.Policy.Default.Value==7&&await s.Run(d=>d.Get(old.Id)==null&&d.Get(repeated.Id)!=null&&d.Scalar("SELECT count(*) FROM item")==6),"only approved three records deleted");
        acceptFinal=false;prompts.Clear();
        w.SelectForTest(pin.Id);w.TestAction("cbPin");
        await WaitUntil(()=>!w.Reviewing&&prompts.Count==2,"removing protection lacks second confirmation");
        Expect(await s.Run(d=>d.Get(pin.Id)?.Pin==true),"cancel unpin preserves expired protected item");
        w.OpenOptions("История");await Frame();prompts.Clear();
        Fire(Named(w.Overlay,"Удалить всю историю…"));
        await WaitUntil(()=>prompts.Count==2,"clear-history second confirmation missing");
        Expect(prompts[1].final&&await s.Run(d=>d.Scalar("SELECT count(*) FROM item")==6),"cancel clearing history keeps protected and ordinary entries");
        w.CloseForTest();await WaitBoard(w);
        await s.Work(d=>d.Clock=()=>Fragment.Now);
        w.TestConfirm=null;
    }

    async Task CheckLocalKeys(ClipWindow w)
    {
        var s=clips!;
        Exception? problem=null;
        Summon(false);
        _=Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,async ()=>{
            var dialog=OwnedWindows.OfType<Window>().First(win=>win.Title=="Настройки");
            try{
                var root=(FrameworkElement)VisualTreeHelper.GetChild(dialog,0);
                Fire(Named(root,"Запуск и данные"));await Frame();
                var auto=ClipWindow.Descendants<CheckBox>(root).Single(b=>b.Content as string=="Резервная копия каждый день");
                auto.IsChecked=false;
                Expect(!Named(root,"Папка копий…").IsEnabled&&Named(root,"Создать копию").IsEnabled,"notes backup dependencies");
                Fire(Named(root,"Горячие клавиши"));await Frame();
                var search=ClipWindow.Descendants<Button>(root).First(b=>b.Tag as string=="Ctrl+K");
                Fire(Named((Panel)search.Parent,"Убрать"));
                await Frame();
                Expect((string)search.Tag==""&&Keys("search")=="Ctrl+K"&&!Named((Panel)search.Parent,"Убрать").IsEnabled,"remove is staged and becomes unavailable");
                await HistoryShot("note-keys",root);
                Fire(Named(root,"Применить"));
            }catch(Exception ex){problem=ex;dialog.Close();}
        });
        Settings();if(problem!=null)throw problem;
        Expect(Keys("search")==""&&!SearchHint.IsVisible&&SearchButton.ToolTip as string=="Поиск и команды","removed note shortcut hidden from tooltips");
        Expect(AssignKeys(new(){{"global",""}})!=""&&AssignKeys(new(){{"clipboard",""}})!=""&&hotId>0&&clipId>0,"global keys cannot be cleared");
        var local=AllKeys.Keys.Where(id=>id is not ("global" or "clipboard")).ToDictionary(id=>id,id=>"");
        Expect(AssignKeys(local)==""&&local.Keys.All(id=>Keys(id)=="")&&hotId>0&&clipId>0,"all local keys removable together");
        Quick.Focus();
        Quick.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,HwndSource.FromHwnd(hwnd)!,Environment.TickCount,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent});
        Expect(IsVisible&&Status.Text=="","disabled notes Escape no longer handled");
        Expect(AssignKeys(new(){{"formatB","F7"}})=="","can reassign formatting");
        Quick.Text="тест";Quick.SelectAll();
        Quick.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,HwndSource.FromHwnd(hwnd)!,Environment.TickCount,Key.F7){RoutedEvent=Keyboard.PreviewKeyDownEvent});
        Expect(Quick.Text=="**тест**","reassigned format shortcut works");
        Quick.Clear();
        Hide();s.Toggle(false);await WaitBoard(w);await Frame();
        int copies=0;s.TestOutput=(_,_)=>{copies++;return 2;};
        w.TestKey(Key.Escape);w.CommandForTest("Ctrl+Enter",Key.Enter);w.CommandForTest("Ctrl+C",Key.C);
        w.CommandForTest("Ctrl+D1",Key.D1);w.TestKey(Key.Enter);await Frame();
        Expect(w.IsVisible&&copies==0&&w.HintBar.Text=="","no fallback for disabled Esc, copy, number, paste");
        w.OpenOptions("Горячие клавиши");await Frame();
        await HistoryShot("board-keys",w.ShellGrid);
        var rows=ClipWindow.Descendants<Button>(w.Overlay).Where(b=>b.Content as string=="Не назначено").ToArray();
        Expect(rows.Length==BoardKeys.Count-1,"only global clipboard shortcut has no remove option");
        Fire(Named((Panel)rows[0].Parent,"Сбросить"));Fire(Named(w.Overlay,"Применить"));await WaitBoard(w);
        Expect(Keys("cbPaste")=="Enter"&&Keys("cbBack")==""&&Keys("cbPin")=="","reset restores just one default");
        w.Leave(false);
    }
}
