namespace Zametki;

public sealed partial class Store
{
    internal void SetReadOnly(bool on)=>Exec(on?"PRAGMA query_only=ON":"PRAGMA query_only=OFF");
}

public partial class MainWindow
{
    string LogPath=>Path.Combine(db.Home,"checks.log");
    void Log(string s)=>File.AppendAllText(LogPath,s+"\r\n");
    void Expect(bool condition,string name)
    {
        if(!condition)throw new Exception(name);
        Log("PASS "+name);
    }
    static string Stats(List<double> v)
    {
        v.Sort();
        return FormattableString.Invariant($"n={v.Count}, median={v[v.Count/2]:0.00}, p95={v[(int)Math.Ceiling(.95*v.Count)-1]:0.00} ms");
    }
    async Task Frame()
    {
        var tcs=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Render(object? s,EventArgs args){CompositionTarget.Rendering-=Render;tcs.TrySetResult();}
        CompositionTarget.Rendering+=Render;
        await tcs.Task.WaitAsync(TimeSpan.FromSeconds(6));
        await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.Loaded);
    }
    public async void Checks(string[] args)
    {
        try{
            if(args.FirstOrDefault()?.StartsWith("--clip")==true){await ClipChecks(args[0]);ExitApp();return;}
            if(args.Contains("--screens")){await Gallery();ExitApp();return;}
            if(args.Contains("--draft-stop")){
                Quick.Text="Восстановить после сбоя";Quick.CaretIndex=5;
                await Task.Delay(350);await writes.Drain();
                Expect(db.Draft?.Caret==5,"draft committed without manual save");
                // Abrupt process exit, bypass Window.Closing, ExitApp and DB disposal.
                Environment.Exit(0);return;
            }
            if(args.Contains("--resume")){
                Expect(Quick.Text=="Восстановить после сбоя"&&Quick.CaretIndex==5&&db.Index.All().Length==0,"crash recovery without duplicates");
                ExitApp();return;
            }
            if(args.Contains("--watch")){
                Log("HOT "+hotId+" screens="+string.Join(",",Forms.Screen.AllScreens.Select(s=>s.DeviceName+" "+s.WorkingArea)));
                Activated+=(_,_)=>Log("ACTIVE "+DateTime.Now.ToString("HH:mm:ss.fff"));
                Deactivated+=(_,_)=>Log("INACTIVE "+DateTime.Now.ToString("HH:mm:ss.fff"));
                return;
            }
            if(!args.Any(a=>a is "--checks" or "--seed" or "--bench" or "--cold"))return;
            await Frame();
            var process=Process.GetCurrentProcess();
            var start=(DateTime.UtcNow-process.StartTime.ToUniversalTime()).TotalMilliseconds;
            Log(FormattableString.Invariant($"cold {start:F2} ms, entries={db.Index.All().Length} focus={Quick.IsKeyboardFocused}"));
            if(args.Contains("--seed")){
                var sw=Stopwatch.StartNew();
                bool only=Environment.GetEnvironmentVariable("ZAMETKI_NOTES_ONLY")=="1";
                var entries=Enumerable.Range(0,10000).Select(i=>new Entry{Note=only||i%2==0,Title=only||i%2==0?"Проект "+i:"",
                    Folder="Папка "+i%19,Tags="этап"+(i%8)+" работа",Body=$"План на пятницу, встреча отдела {i}.\r\nВерсия документа {i%431} на https://example.org/doc/{i}. Подготовить сводку затрат, оценить сроки поставки и проверить макет.\r\n"+
                        (i%1111==0?"привет фиолетовый планетарий ":"")+$"Идентификатор отчета крот{i:00000}"}).ToArray();
                await writes.Enqueue(()=>db.Batch(entries));Log($"Seed ms={sw.ElapsedMilliseconds}");Expect(db.Index.All().Length==10000,"seed");
            }
            if(args.Contains("--checks"))await Scenarios();
            if(args.Contains("--flat")){pref.Motion=pref.Depth=pref.Glass=false;ApplyDesign();}
            if(args.Contains("--bench"))await Bench();
            ExitApp();
        }catch(Exception e){Log("FAIL "+e);File.WriteAllText(Path.Combine(db.Home,"failed.log"),e.ToString());Application.Current.Shutdown(3);}
    }
    async Task Scenarios()
    {
        Expect(hotId!=0,"global hotkey registered");
        foreach(var screen in Forms.Screen.AllScreens){
            foreach(double scale in new[]{1,1.25,1.5,1.75,2}){
                var b=WindowBounds(screen,scale,new Placement("disconnected",-200,50000,660,466),false);
                var b2=WindowBounds(screen,scale,new Placement(screen.DeviceName,-100,5000,1350,700),true);
                Expect(screen.WorkingArea.Contains(b)&&screen.WorkingArea.Contains(b2),"bounds "+screen.DeviceName+" @ "+scale);
            }
        }
        Expect(!Native.RegisterHotKey(hwnd,9,0x4003,78),"conflict detected");
        Expect(tray.Visible&&tray.ContextMenuStrip!.Items.Count==5,"tray commands");
        // Exercise the same WM_HOTKEY dispatch and routed WPF input without
        // injecting keystrokes into the workstation's interactive desktop.
        var other=new Window{Width=280,Height=130,Title="Локальное окно проверки",Content=new TextBox()};
        Hide();other.Show();other.Activate();
        await Task.Delay(70);
        bool messageHandled=false;
        WndProc(hwnd,0x312,(IntPtr)hotId,IntPtr.Zero,ref messageHandled);
        Expect(messageHandled&&Quick.IsKeyboardFocused&&IsVisible,"hotkey handler ready to type");
        TextCompositionManager.StartComposition(new TextComposition(InputManager.Current,Quick,"В"));
        Quick.SelectedText=" пятницу забрать книгу";
        KeyEventArgs Routed(Key key)=>new(Keyboard.PrimaryDevice,HwndSource.FromHwnd(hwnd)!,Environment.TickCount,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};
        Quick.RaiseEvent(Routed(Key.Escape));await writes.Drain();await Task.Delay(100);
        Expect(!IsVisible&&db.Index.All().Count(e=>e.Body=="В пятницу забрать книгу")==1,"first symbol and Esc");
        Expect(other.IsActive&&previous==new WindowInteropHelper(other).Handle,"return focus to previous test window");
        for(int i=0;i<5;i++){
            WndProc(hwnd,0x312,(IntPtr)hotId,IntPtr.Zero,ref messageHandled);
            Expect(IsVisible&&Quick.Text==""&&Quick.IsKeyboardFocused,"rapid reveal "+i);
            WndProc(hwnd,0x312,(IntPtr)hotId,IntPtr.Zero,ref messageHandled);
            await writes.Drain();await Task.Delay(35);
        }
        Expect(!IsVisible&&db.Index.All().Length==1,"repeat hotkey no duplicate");
        other.Close();Summon(false);
        var initial=db.Index.All().Length;
        for(int i=1;i<=5;i++){Quick.Text="Мысль "+i+"\r\nПродолжение";Finish(false);}
        Quick.Text="   ";Finish(false);Finish(false);
        await writes.Drain();
        Expect(Quick.Text==""&&db.Index.All().Length==initial+5,"five quick captures plus empty and repeat");
        Quick.Text="Черновик";Quick.CaretIndex=3;ShowSearch();Query.Text="запрос";HideSearch();await writes.Drain();
        Expect(Quick.Text=="Черновик"&&Quick.CaretIndex==3&&db.Draft?.Caret==3,"search draft cursor");
        SetDraft(new());
        var bitmap=BitmapSource.Create(3,2,96,96,PixelFormats.Bgra32,null,Enumerable.Repeat((byte)245,24).ToArray(),12);bitmap.Freeze();
        var data=new DataObject();data.SetImage(bitmap);
        Paste(Quick,new DataObjectPastingEventArgs(data,false,DataFormats.Bitmap));var imgText=SnapshotDraft().Body;
        Expect(!Quick.Text.Contains("asset:")&&Quick.Text.Contains("Снимок"),"friendly image marker");
        Finish(false);await writes.Drain();
        var id=Entry.Assets.Match(imgText).Groups[2].Value;
        Expect(id.Length==32&&db.Index.All().Any(e=>e.Body==imgText)&&db.Asset(id)?.Length>30,"image-only paste, persisted PNG");
        var imageItem=db.Index.All().First(e=>e.Body==imgText);
        var link=new Entry{Body="https://example.org/ Привет",Created=imageItem.Created-5000};
        var caption=new Entry{Body=imgText+"Подпись",Created=imageItem.Created+5000};
        await writes.Enqueue(()=>db.Batch(new[]{link,caption}));
        await writes.Drain();
        db.SetReadOnly(true);
        try{db.Merge(new[]{link,imageItem,caption});throw new Exception("merge accepted on read-only disk");}
        catch(Microsoft.Data.Sqlite.SqliteException){}finally{db.SetReadOnly(false);}
        Expect(!db.Index.Get(link.Id)!.Archive&&!db.Index.Get(imageItem.Id)!.Archive&&!db.Index.Get(caption.Id)!.Archive,"failed merge preserved sources");
        var merged=await writes.Read(()=>db.Merge(new[]{caption,imageItem,link}));
        Expect(merged.Body.IndexOf("https",StringComparison.Ordinal)<merged.Body.IndexOf("asset:",StringComparison.Ordinal)&&
            Entry.Assets.Matches(merged.Body).Count==2&&db.Index.Get(link.Id)!.Archive&&db.Index.Get(imageItem.Id)!.Archive,"ordered merge incl links, dates and images");
        Expect(db.Index.Search("ghbdtn").Count==1&&db.Index.Search("ghbdtn",archive:true).Count==2,"layout and archived duplicates");
        await writes.Enqueue(()=>db.UndoMerge(merged.Id));
        Expect(db.Index.Get(merged.Id)!.Trash&&!db.Index.Get(link.Id)!.Archive&&db.Asset(id)!=null,"merge undo");
        var longItem=new Entry{Note=true,Body=string.Concat(Enumerable.Repeat("Строка для проверки\r\n",1500))+"планетарий конец",Folder="Наука",Tags="тайна"};
        await writes.Enqueue(()=>db.Save(longItem));
        Expect(db.Index.Search("планетрий").Single().Item==longItem,"single error");
        Expect(db.Index.Search("наука тайна","folder:Наука").Single().Item==longItem,"folder and tag");
        ShowSearch();Query.Text="планетарий";await Task.Delay(320);
        var result=(Row)Results.SelectedItem;
        OpenRow(result);await Frame();await Task.Delay(160);
        Expect(Editor.SelectedText=="планетарий"&&Editor.VerticalOffset>0,"deep match selected and scrolled");
        bool handled=false;CloseLayer(ref handled);Expect(searching&&Query.Text=="планетарий"&&Results.SelectedIndex==0,"return from result");HideSearch();
        await writes.Drain();
        var cursor=Editor.SelectionStart;
        var scrollOffset=Editor.VerticalOffset;
        ChangeMode(false);await Frame();ChangeMode(true);await Frame();await Task.Delay(120);
        Expect(Editor.SelectionStart==cursor&&Math.Abs(Editor.VerticalOffset-scrollOffset)<50,"editor scroll and selection across modes");
        ToggleFocus();Expect(Caption.Visibility==Collapsed&&NavColumn.Width.Value==0,"focus mode");
        ToggleFocus();Expect(Caption.Visibility==Visible,"exit focus");
        Width=540;await Frame();DoAction("middle");
        Expect(CompactList.IsVisible&&CompactRows.Items.Count>0,"narrow library switcher");
        CompactList.Visibility=Collapsed;Width=1170;await Frame();
        ShowSearch();Query.Text="неизвестныйдокумент";await Task.Delay(180);
        Expect(Results.Items.Count==0&&SearchEmpty.IsVisible,"no matches");
        Query.Text="планетарий";Query.Text="привет";await Task.Delay(260);
        Expect(Results.Items.Count==1&&((Row)Results.SelectedItem).Item!.Id==link.Id,"obsolete query canceled");
        HideSearch();await writes.Drain();
        var edited=longItem with{Body="Новая версия"};await writes.Enqueue(()=>db.Save(edited));
        Expect((await writes.Read(()=>db.Versions(edited.Id))).First().Body==longItem.Body,"version history");
        var export=Path.Combine(db.Home,"out.md");Transfer.Export(db,caption,export);
        var imported=Transfer.Import(db,export);
        Expect(File.Exists(Path.Combine(db.Home,"assets",id+".png"))&&Entry.Assets.IsMatch(imported.Body),"markdown round trip");
        var plain=Path.Combine(db.Home,"out.txt");Transfer.Export(db,caption,plain);
        Expect(Transfer.Import(db,plain).Body.Contains("Подпись"),"TXT round trip");
        var backup=db.Snapshot(db.Home,"Full");
        using(var alt=new Store(Path.Combine(db.Home,"restored"))){
            alt.Open();alt.Save(new Entry{Body="Страховочная"});alt.Restore(backup);
            Expect(alt.Asset(id)!.SequenceEqual(db.Asset(id)!)&&alt.Versions(edited.Id).Count>0&&alt.Index.Get(edited.Id)!.Folder=="Наука"
                &&alt.Index.Get(edited.Id)!.Tags=="тайна"&&alt.Index.Get(merged.Id)!.Trash,"backup restore in different profile");
            var safety=Directory.GetFiles(Path.Combine(alt.Home,"Backups")).Single();
            alt.Restore(safety);Expect(alt.Index.All().Single().Body=="Страховочная","safety backup");
        }
        var invalid=Path.Combine(db.Home,"broken.zam");File.WriteAllText(invalid,"incomplete");
        try{db.Restore(invalid);throw new Exception("accepted broken backup");}catch(Microsoft.Data.Sqlite.SqliteException){}
        Expect(db.Index.Get(edited.Id)!=null,"bad backup rejected");
        await writes.Drain();
        db.SetReadOnly(true);
        var test=new Entry{Body="повтор"};
        var pending=writes.Enqueue(()=>db.Save(test));
        await Task.Delay(100);
        Expect(writes.Error!=null&&ErrorPanel.Visibility==Visible&&!pending.IsCompleted&&db.Index.Get(test.Id)==null,"failed write stays pending");
        CheckUnsavedCopy(pending);
        db.SetReadOnly(false);writes.Retry();await pending;Expect(db.Index.Get(test.Id)==test,"retry succeeds once");
        pref.Motion=pref.Glass=pref.Depth=false;ApplyDesign();Expect(!motion&&!glass&&!depth,"effects disabled");
        NewNote();
        Editor.Text="- [ ] Проверка\r\n- [x] Выполнено";
        TogglePreview();await Task.Delay(350);
        var list=Reader.Document?.Blocks.FirstBlock as System.Windows.Documents.List;
        var para=list?.ListItems.FirstListItem?.Blocks.FirstBlock as System.Windows.Documents.Paragraph;
        Expect(para?.Inlines.FirstInline is System.Windows.Documents.InlineUIContainer{Child:CheckBox},"markdown checkbox");
        var check=(CheckBox)((System.Windows.Documents.InlineUIContainer)para!.Inlines.FirstInline!).Child;
        check.IsChecked=true;check.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Expect(Editor.Text.StartsWith("- [x]"),"checkbox write-back");
        TogglePreview();
        await writes.Drain();
        ChangeMode(false);Quick.Text="запись до поиска";Quick.Select(2,4);ShowSearch();Query.Text="запрос";await Task.Delay(150);
        HideSearch();Expect(Quick.SelectionStart==2&&Quick.SelectionLength==4&&Quick.Text=="запись до поиска","draft selection restored");
        Quick.Text="";FlushDraft();await writes.Drain();
        NewNote();Editor.Text="Первая строка\r\nАбзац";FlushEditor();await writes.Drain();var firstNote=edit!;
        Expect(db.Index.Get(firstNote.Id)?.Heading()=="Первая строка","automatic note heading");
        NewNote();Editor.Text="Ещё одна заметка";FlushEditor();await writes.Drain();var secondNote=edit!;
        NewNote();Editor.Text="Третья заметка";FlushEditor();await writes.Drain();
        CycleNotes();var switched=edit!.Id;CycleNotes();
        Expect(switched!=edit.Id&&edit.Note,"recent note cycling");
        await writes.Drain();
        var count=db.Index.All().Length;NewNote();FlushEditor();ChangeMode(false);await writes.Drain();
        Expect(db.Index.All().Length==count,"discard accidental empty note");
        await CheckNoteCopy(imageItem, id);
        Log("All scenarios completed");
    }
    async Task Bench()
    {
        Expect(db.Index.All().Length==10000,"10000 items");
        var noteCount=db.Index.All().Count(it=>it.Note);
        Log($"notes={noteCount} pocket={10000-noteCount}");
        var timings=new List<double>();var ready=new List<double>();int focusCount=0;
        for(int i=0;i<32;i++){
            Hide();await Task.Delay(50);
            var sw=Stopwatch.StartNew();Summon(true);double focus=sw.Elapsed.TotalMilliseconds;
            if(Quick.IsKeyboardFocused)focusCount++;
            await Frame();if(i>=2){timings.Add(sw.Elapsed.TotalMilliseconds);ready.Add(focus);}
            await Task.Delay(170);
        }
        Log("show ready "+Stats(ready)+" focus "+focusCount+"/32");Log("show frame "+Stats(timings));
        ShowSearch();await Task.Delay(300);
        foreach(var (name,strings) in new (string,string[])[]{
            ("exact",new[]{"планетарий","фиолетовый","крот09876","крот04632"}),
            ("layout",new[]{"ghbdtn","gkfytnfhbq"}),
            ("fuzzy",new[]{"планетрий","фиолетвый"}),
            ("broad",new[]{"сводку","затрат"})}){
            var cpu=new List<double>();var ui=new List<double>();var readyTimes=new List<double>();
            for(int i=0;i<32;i++){
                string query=strings[i%strings.Length];
                var sw=Stopwatch.StartNew();var hits=db.Index.Search(query,fuzzy:name=="fuzzy");
                var first=sw.Elapsed.TotalMilliseconds;if(i>=2)cpu.Add(first);
                if(hits.Count==0)throw new Exception(query);
                var tcs=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Task? frame=null;
                void On(string q){if(q==query){frame=Frame();tcs.TrySetResult();}}
                SearchRendered+=On;
                sw.Restart();Query.Text=query;await tcs.Task.WaitAsync(TimeSpan.FromSeconds(8));SearchRendered-=On;
                if(i>=2)readyTimes.Add(sw.Elapsed.TotalMilliseconds);
                await frame!;if(i>=2)ui.Add(sw.Elapsed.TotalMilliseconds);
                await Task.Delay(32);
            }
            Log(name+" engine "+Stats(cpu)+" bind "+Stats(readyTimes)+" frame "+Stats(ui));
        }
        // Measure the last typed character separately from replacing the whole query.
        var keys=new List<double>();
        for(int i=0;i<32;i++){
            string term=new[]{"планетарий","фиолетовый","крот09876","крот04632"}[i%4];
            var prefixReady=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task? frame=null;
            void OnKeyRendered(string q){
                if(q==term[..^1])prefixReady.TrySetResult();
                if(q==term){frame=Frame();done.TrySetResult();}
            }
            SearchRendered+=OnKeyRendered;
            Query.Text=term[..^1];
            Query.CaretIndex=Query.Text.Length;
            await prefixReady.Task.WaitAsync(TimeSpan.FromSeconds(8));
            await Frame();
            var sw=Stopwatch.StartNew();
            TextCompositionManager.StartComposition(new TextComposition(InputManager.Current,Query,term[^1].ToString()));
            await done.Task.WaitAsync(TimeSpan.FromSeconds(8));
            SearchRendered-=OnKeyRendered;
            await frame!;
            if(i>=2)keys.Add(sw.Elapsed.TotalMilliseconds);
            await Task.Delay(32);
        }
        Log("last character frame "+Stats(keys));
        HideSearch();Hide();await Task.Delay(2100);
        var proc=Process.GetCurrentProcess();proc.Refresh();
        var c=proc.TotalProcessorTime;var watch=Stopwatch.StartNew();
        await Task.Delay(12000);
        proc.Refresh();Log(FormattableString.Invariant($"idle {watch.Elapsed.TotalSeconds:F2}s CPU {(proc.TotalProcessorTime-c).TotalMilliseconds:F2}ms, WS {proc.WorkingSet64/1048576d:F1} MiB private {proc.PrivateMemorySize64/1048576d:F1} MiB"));
    }
}
