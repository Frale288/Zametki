namespace Zametki;

internal partial class ClipStore
{
    internal void Seed(int n,bool mix,byte[] image)
    {
        if(Scalar("SELECT count(*) FROM item")==n)return;
        long start=Fragment.Now-n*1000L;
        var seed=new Fragment{Text="Снимок",Image=image};seed.Prepare();
        if(mix){
            Exec("CREATE TEMP TABLE picks(n INTEGER PRIMARY KEY,asset TEXT,sz INTEGER)");
            for(int j=0;j<128;j++){
                var pic=new Fragment{Image=MainWindow.SamplePic(j)};pic.Prepare();
                Exec("INSERT OR IGNORE INTO image VALUES(@p0,@p1);INSERT INTO picks VALUES(@p2,@p0,length(@p1))",pic.Asset,pic.Image,j);
            }
        }else Exec("CREATE TEMP TABLE picks(n INTEGER PRIMARY KEY,asset TEXT,sz INTEGER)");
        for(int i=(int)Scalar("SELECT count(*) FROM item");i<n;i+=10000){
            Exec("""
             WITH RECURSIVE seq(k) AS (SELECT @p0+1 UNION ALL SELECT k+1 FROM seq WHERE k<@p1),
             data AS (SELECT k,case when @p3=1 and k%10=0 then 1 else 0 end pic, 'Экспедиция — маршрут '||printf('%08d',k)||' · отчёт отдела '||(k%97)||'  '||case when k%19871=0 then 'привет лаванда' else 'рабочая запись' end body from seq)
             INSERT INTO item(id,kind,txt,title,source,tags,comment,ocr,asset,hash,paths,groupset,own,auto,born,last,rank,used,copies,uses,bytes,pin,star,trash,guard,due,reason,frozen,manual,label,idx)
             SELECT k,case when pic then 'Фото' else 'Текст' end,body,'','notepad','поездка','','',case when pic then (select asset from picks where n=k/10%128) else '' end,'synthetic'||k,'null','[]','null','null',
                @p2+k*1000,@p2+k*1000,@p2+k*1000,0,1,0,length(cast(body as blob))+case when pic then (select sz from picks where n=k/10%128) else 0 end,0,0,0,0,0,'Бессрочно',0,k,body,replace(replace(body,'Э','э'),'ё','е')||' поездка notepad' FROM data;
             """,i,Math.Min(i+10000,n),start,mix?1:0);
        }
        Exec("PRAGMA wal_checkpoint(TRUNCATE)");
    }
}
internal partial class ClipWindow
{
    internal bool LoadedList=>!loading&&!fetching;
    internal void OpenOptions(string p)=>Settings(p);
    internal void NavigateForTest(string section)=>Go(section);
    internal void TestWide(){Wide.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));}
}
public partial class MainWindow
{
    internal static byte[] SamplePic(int variation=0)
    {
        var vis=new DrawingVisual();
        using(var dc=vis.RenderOpen()){
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(50,87,135),Color.FromRgb(251,187,154),90),null,new Rect(0,0,640,390));
            dc.DrawEllipse(Brushes.PapayaWhip,null,new Point(445-variation*2,143-variation*.48),53,53);
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(90,115,157)),null,Geometry.Parse("M0,240 L180,108 L330,205 L369,174 L500,245 L640,150 L640,390 L0,390Z"));
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(28,57,100)),null,Geometry.Parse("M0,140 L300,279 L561,195 L640,230 L640,390 L0,390Z"));
            if(variation==-1)dc.DrawText(new FormattedText("ПРИВЕТ  2026",CultureInfo.GetCultureInfo("ru-RU"),FlowDirection.LeftToRight,new Typeface("Segoe UI"),58,Brushes.White,1),new Point(32,12));
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(22,34,62)),null,Geometry.Parse("M0,260 L305,310 L435,262 L640,320 L640,390 L0,390Z"));
        }
        var image=new RenderTargetBitmap(640,390,96,96,PixelFormats.Pbgra32);image.Render(vis);image.Freeze();return Png(image);
    }
    static async Task WaitBoard(ClipWindow w)
    {
        for(int i=0;i<2000&&!w.LoadedList;i++)await Task.Delay(5);
        if(!w.LoadedList)throw new TimeoutException();
    }
    async Task ClipChecks(string arg)
    {
        var s=clips!;var p=s.P;var img=SamplePic();
        if(arg.StartsWith("--clip-tray")){await TrayChecks(arg);return;}
        if(arg.StartsWith("--clip-history")){await HistoryChecks(arg);return;}
        if(arg=="--clip-write"){await ClipWriteChecks();return;}
        if(arg=="--clip-peer"){await PeerCheck();return;}
        if(arg=="--clip-native"){await NativeBoardChecks();return;}
        if(arg=="--clip-collision"||arg=="--clip-tests"||arg=="--clip-upgrade"||arg=="--clip-resume"){await MoreBoardTests(arg);return;}
        Hide();p.Asked=p.Enabled=true;
        if(arg.StartsWith("--clip-bench")){
            s.PrepareShell();
            int n=arg.EndsWith("million")?1_000_000:100_000;bool mix=arg.EndsWith("mixed");
            var seed=Stopwatch.StartNew();
            await s.Work(d=>d.Seed(n,mix,img));
            Expect(await s.Run(d=>d.Scalar("SELECT count(*) FROM item")==n&&d.Search((n-1).ToString("00000000"),"История",new()).Count==1),"size and unique full-text match");
            Log("seed "+n+" time "+seed.Elapsed.TotalSeconds+" bytes "+new FileInfo(s.Store.FileName).Length+" images="+(mix?n/10:0)+" distinct images="+await s.Run(d=>d.Scalar("SELECT count(*) FROM image")));
            await s.Work(d=>{
                var time=Fragment.Now;
                var expected=d.Scalar("SELECT count(*) FROM item WHERE last<=@p0",time-7*86400000L);
                var revision=d.Revision;
                d.Clock=()=>time;
                try{
                    var watch=Stopwatch.StartNew();
                    var forecast=d.Policy(new(){Default=new(7)},true);
                    Log($"7 days: {forecast.Count} of {forecast.Reviewed} in {watch.ElapsedMilliseconds} ms");
                    Expect(forecast.Count==expected&&forecast.Reviewed==n&&d.Revision==revision,"all rows counted, forecast writes nothing");
                }finally{d.Clock=()=>Fragment.Now;}
            });
            var ready=new List<double>();var frame=new List<double>();var full=new List<double>();int focus=0;
            for(int i=0;i<32;i++){
                var sw=Stopwatch.StartNew();s.Toggle(false);var w=s.Window!;var r=sw.Elapsed.TotalMilliseconds;
                if(w.Search.IsKeyboardFocused)focus++;
                await Frame();var f=sw.Elapsed.TotalMilliseconds;
                await WaitBoard(w);await Frame();
                if(i==0)Log($"first ready={r} frame={f} list={sw.Elapsed.TotalMilliseconds}");
                if(i>=2){ready.Add(r);frame.Add(f);full.Add(sw.Elapsed.TotalMilliseconds);}
                if(i<31){w.Leave(false);await Task.Delay(70);}
            }
            Log("focus "+focus+"/32 ready "+Stats(ready)+" frame "+Stats(frame)+" results "+Stats(full));
            var board=s.Window!;
            foreach(var kind in new[]{"exact","layout","broad"}){
                var times=new List<double>();
                for(int i=0;i<32;i++){
                    string q=kind=="exact"?(n-1-i*719).ToString("00000000"):kind=="layout"?(i%2==0?"ghbdtn":"kfdfylf"):(i%2==0?"отчёт":"маршрут");
                    var sw=Stopwatch.StartNew();board.Search.Text=q;await WaitBoard(board);await Frame();
                    if(board.items.Count==0)throw new Exception("missing benchmark results "+kind);
                    if(i>=2)times.Add(sw.Elapsed.TotalMilliseconds);
                }
                Log(kind+" "+Stats(times));
            }
            board.Leave(false);await Task.Delay(2100);var proc=Process.GetCurrentProcess();proc.Refresh();
            var before=proc.TotalProcessorTime;var clock=Stopwatch.StartNew();await Task.Delay(12000);proc.Refresh();
            Log(FormattableString.Invariant($"idle {clock.Elapsed.TotalSeconds:F2}s CPU {(proc.TotalProcessorTime-before).TotalMilliseconds:F2}ms, WS {proc.WorkingSet64/1048576d:F1} MiB private {proc.PrivateMemorySize64/1048576d:F1} MiB"));
            return;
        }
        string output=Environment.GetEnvironmentVariable("ZAMETKI_SCREENS")!;
        Directory.CreateDirectory(output);
        async Task Shot(string name,FrameworkElement visual,double factor=1){
            await Task.Delay(290);await Frame();
            var render=new RenderTargetBitmap((int)(visual.ActualWidth*factor),(int)(visual.ActualHeight*factor),96*factor,96*factor,PixelFormats.Pbgra32);
            render.Render(visual);File.WriteAllBytes(Path.Combine(output,name+".png"),Png(render));
        }
        p.Asked=p.Enabled=false;s.Toggle(false);var ui=s.Window!;
        await Shot("consent",ui.ShellGrid);ui.Leave(false);
        p.Asked=p.Enabled=true;s.Toggle(false);await WaitBoard(ui);await Shot("empty",ui.ShellGrid);
        var snippets=new[]{
            new Fragment{Text="Встреча в пятницу в 10:30, переговорная на третьем этаже",Source="Telegram",Pin=true},
            new Fragment{Text="https://example.org/trails/divnogorsk",Source="Firefox",Pin=true},
            new Fragment{Text="Маршрут вдоль Енисея",Image=img,Source="Ножницы",Star=true,Groups=new(){"Путешествия"}},
            new Fragment{Text="const distance = route.length / 1000;",Source="Visual Studio Code"},
            new Fragment{Text="#509EDB",Source="Figma"},
            new Fragment{Text="Название\tКм\tВремя\r\nДо моста\t4,8\t1 ч 20 мин\r\nДо смотровой\t2,1\t35 мин",Source="Excel"},
            new Fragment{Paths=new[]{@"C:\Проекты\Путеводитель\Эскизы\длинная-"+new string('а',180)+".png"},Source="Проводник"},
            new Fragment{Text="Проверить время последней электрички перед поездкой",Source="Заметки"},
            new Fragment{Text="https://example.org/"+new string('r',300),Source="Firefox"}
        };
        p.Albums.AddRange(new[]{"Путешествия","Дизайн","Работа"});
        long now=Fragment.Now;
        await s.Work(d=>{for(int j=snippets.Length-1;j>=0;j--){d.Clock=()=>now-1000L*60*(j*9+1);d.Add(snippets[j],p);}d.Clock=()=>Fragment.Now;});
        ui.Leave(false);s.Toggle(false);await WaitBoard(ui);ui.List.SelectedIndex=2;
        await Shot("compact",ui.ShellGrid);await Shot("compact150",ui.ShellGrid,1.5);await Shot("compact200",ui.ShellGrid,2);
        ui.Search.Text="маршрут";await WaitBoard(ui);await Shot("search",ui.ShellGrid);
        ui.Search.Text="нетсовпадений";await WaitBoard(ui);await Shot("none",ui.ShellGrid);
        ui.Search.Clear();await WaitBoard(ui);ui.List.SelectedIndex=2;
        p.Theme="Светлая";ui.Theme();await Shot("light",ui.ShellGrid);
        p.Theme="Тёмная";p.Motion=p.Glass=false;p.Pause=long.MaxValue;ui.Theme();await Shot("paused",ui.ShellGrid);
        p.Motion=p.Glass=true;p.Pause=0;ui.Theme();ui.TestWide();await Task.Delay(180);ui.List.SelectedIndex=2;
        await Shot("expanded",ui.ShellGrid);await Shot("expanded150",ui.ShellGrid,1.5);await Shot("expanded200",ui.ShellGrid,2);
        ui.OpenOptions("Автоматизация");await Shot("rules",ui.ShellGrid);
        ui.OpenOptions("Хранение");await Shot("storage",ui.ShellGrid);
        ui.OpenOptions("Горячие клавиши");await Shot("board-keys",ui.ShellGrid);
        ui.Leave(false);p.Expanded=false;p.SmallW=490;p.SmallH=410;s.Toggle(false);await WaitBoard(ui);await Shot("narrow",ui.ShellGrid);
        ui.List.SelectedIndex=2;ui.TestAction("cbPreview");await Task.Delay(150);await Shot("preview",ui.ShellGrid);
        ui.Leave(false);Summon(false);await Shot("notes",Surface);
        _=Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,async ()=>{
            var dialog=OwnedWindows.OfType<Window>().First(w=>w.Title=="Настройки");
            var body=(FrameworkElement)VisualTreeHelper.GetChild(dialog,0);
            ClipWindow.Descendants<Button>(body).First(b=>b.Content as string=="Горячие клавиши").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await Shot("hotkeys",body);dialog.Close();
        });Settings();Log("screens complete");
    }

}
