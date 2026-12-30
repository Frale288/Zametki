namespace Zametki;

internal partial class ClipWindow
{
    internal TextBox? EditBox=>transformBody;
    internal string PanelName=>layer;
    internal void CommandForTest(string chord,Key key){
        var args=new KeyEventArgs(Keyboard.PrimaryDevice,HwndSource.FromHwnd(handle)!,Environment.TickCount,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};
        HandleBoardChord(args,chord);
    }
    internal void CloseForTest()=>Back();
    internal void SelectForTest(long id){List.UnselectAll();List.SelectedItem=items.Single(x=>x.Id==id);List.ScrollIntoView(List.SelectedItem);}
}
public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)]struct TransferData{public IntPtr Kind;public int Bytes;public IntPtr Data;}
    [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW")]
    static extern IntPtr SendToProbe(IntPtr editor,uint msg,IntPtr w,ref TransferData l,uint flags,uint timeout,out IntPtr result);
    static bool ProbeAccept(IntPtr window,byte[] value,int kind)
    {
        var pin=GCHandle.Alloc(value,GCHandleType.Pinned);
        try{
            var data=new TransferData{Kind=kind,Bytes=value.Length,Data=pin.AddrOfPinnedObject()};
            return SendToProbe(window,0x4A,0,ref data,2,1800,out var result)!=0&&result==1;
        }finally{pin.Free();}
    }
    static void Fire(Button b)=>b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    static Button Named(DependencyObject root,string caption)=>ClipWindow.Descendants<Button>(root).First(b=>b.IsVisible&&b.Content as string==caption);
    async Task WaitUntil(Func<bool> check,string reason)
    {
        for(int i=0;i<320&&!check();i++)await Task.Delay(12);
        if(!check())throw new Exception(reason);
    }
    async Task TrayChecks(string arg)
    {
        var s=clips!;
        if(arg=="--clip-tray-resume"){
            Expect(!s.P.HideAfterCopy&&s.P.Hide,"copy off and paste on restored across restart");
            Expect(pref.HideNotesOutside&&!pref.HideClipboardOutside,"outside choices restored separately");
            return;
        }
        if(arg=="--clip-tray-upgrade"){
            Expect(Keys("global")=="Ctrl+Shift+F9"&&Keys("clipboard")=="Ctrl+Alt+Shift+F8","1.1.0 custom keys preserved");
            Expect(!pref.HideNotesOutside&&!pref.HideClipboardOutside&&s.P.HideAfterCopy&&s.P.Enabled,"1.1.0 preferences without new flags migrated");
            Expect(await s.Run(d=>d.Search("постоянная","История",new()).Count)>0&&db.Index.All().Any(),"encrypted clipboard and notes intact");
            return;
        }
        string path(string file)=>Path.Combine(db.Home,file);
        await WaitUntil(()=>File.Exists(path("peer")),"editor missing");
        var peer=File.ReadAllText(path("peer")).Split(' ').Select(z=>(IntPtr)long.Parse(z)).ToArray();
        var saved=ClipNative.Target.Save(peer[0]);Native.GetWindowThreadProcessId(peer[1],out uint pid);
        Expect(saved.Valid()&&pid==saved.Pid&&Process.GetProcessById((int)pid).ProcessName=="OutsideProbe","isolated editor process verified");
        Native.GetWindowRect(peer[1],out var r);
        static uint PointOf(int x,int y)=>(uint)(ushort)x|((uint)(ushort)y<<16);
        uint outside=PointOf(r.Left+12,r.Top+16);
        var hit=WindowFromPoint(new(r.Left+12,r.Top+16));
        Log($"monitors={Forms.Screen.AllScreens.Length} peer={Forms.Screen.FromHandle(peer[0]).DeviceName} primary={Forms.Screen.FromHandle(peer[0]).Primary} x={r.Left} y={r.Top}");
        Expect(hit!=0&&Native.GetWindowThreadProcessId(hit,out var hitPid)>0&&pid==hitPid,"WindowFromPoint resolves external editor");
        Expect(!pref.HideNotesOutside&&!pref.HideClipboardOutside&&s.P.HideAfterCopy&&s.P.Hide,"clean defaults");
        await Frame();
        string output=Environment.GetEnvironmentVariable("ZAMETKI_SCREENS")!;
        Directory.CreateDirectory(output);
        async Task Shot(string file,FrameworkElement el){
            await Task.Delay(280);await Frame();
            var pic=new RenderTargetBitmap((int)el.ActualWidth,(int)el.ActualHeight,96,96,PixelFormats.Pbgra32);
            pic.Render(el);File.WriteAllBytes(Path.Combine(output,file+".png"),Png(pic));
        }
        Exception? problem=null;
        _=Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,async ()=>{
            var dialog=OwnedWindows.OfType<Window>().First(w=>w.Title=="Настройки");
            try{
                var root=(FrameworkElement)VisualTreeHelper.GetChild(dialog,0);
                Fire(Named(root,"Поведение окон"));await Frame();
                var boxes=ClipWindow.Descendants<CheckBox>(root).Where(b=>b.IsVisible&&b.Content as string=="Скрывать в трей при клике вне приложения").ToList();
                Expect(boxes.Count==2&&boxes.All(b=>b.IsChecked==false),"two independent settings off");
                boxes[0].IsChecked=boxes[1].IsChecked=true;
                await Shot("windows",root);
                Fire(Named(root,"Применить"));
            }catch(Exception e){problem=e;dialog.Close();}
        });
        Settings();if(problem!=null)throw problem;
        Expect(pref.HideNotesOutside&&pref.HideClipboardOutside&&observingMouse,"settings apply and Raw Input registration");
        var img=SamplePic();
        var samples=new[]{new Fragment{Text="Маршрут № 23",Html=Encoding.UTF8.GetBytes("<b>Маршрут № 23</b>"),Rtf=Encoding.ASCII.GetBytes(@"{\rtf1 sample}")},
            new(){Text="Снимок",Image=img,Ocr="Надпись"},new(){Text="https://example.org/trail"},new(){Text="const x = 2;"},new(){Paths=new[]{@"C:\тест\запись.txt"}},new(){Kind="Шаблоны",Text="Шаблон сообщения"}};
        s.P.Asked=true;
        await s.Work(d=>{foreach(var c in samples)d.Add(c,s.P,false);});
        Fire(ClipsButton);var w=s.Window!;await WaitBoard(w);await Frame();
        w.OpenOptions("Основные");await Shot("history",w.ShellGrid);
        var afterCopy=ClipWindow.Descendants<CheckBox>(w.Overlay).Single(x=>x.Content is TextBlock t&&t.Text.Contains("из истории"));
        Expect(afterCopy.IsChecked==true,"history control on by default");
        afterCopy.IsChecked=false;Fire(Named(w.Overlay,"Применить"));await WaitBoard(w);
        Expect(!s.P.HideAfterCopy&&s.P.Hide,"copy toggle applied without changing paste");
        w.Leave(false);
        int writesOut=0,pastes=0,clicks=0;
        bool fail=false,plain=false;
        var formats=new Dictionary<uint,byte[]>();string last="";
        s.TestOutput=(c,asText)=>{
            if(fail)return 0;
            last=c?.Plain??"";plain=asText;formats.Clear();
            if(c!=null)ClipNative.EmitFormats(c,asText,!asText&&c.Image!=null?ClipNative.ToDib(c.Image):null,(key,val)=>formats.Add(key,val));
            return (uint)++writesOut;
        };
        s.TestPaste=(origin,seq)=>{if(origin==saved&&seq==writesOut)pastes++;return Task.FromResult(origin==saved);};
        void Flags(bool notes,bool clip,bool copy){
            pref.HideNotesOutside=notes;pref.HideClipboardOutside=clip;s.P.HideAfterCopy=copy;UpdateOutsideInput();
        }
        async Task Open(long? id=null){
            if(w.IsVisible)w.Leave(false);
            s.Toggle(false);w.SetPeer(peer[0]);await WaitBoard(w);await Frame();
            if(w.PanelName=="")w.SelectForTest(id??samples[0].Id);
        }
        async Task Outside(){
            DispatchMouse(1,outside);
            SendMessageTimeout(peer[1],0x201,1,0x0010000c,2,1000,out _);
            SendMessageTimeout(peer[1],0x202,0,0x0010000c,2,1000,out _);
            clicks++;await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            await writes.Drain();await Task.Delay(55);
            if(File.ReadAllText(path("clicks"))!=clicks.ToString())throw new Exception("editor click count");
        }
        async Task Copy(Action action){
            var initial=writesOut;action();await WaitUntil(()=>writesOut==initial+1,"copy command did not run");
            await Task.Delay(90);if(writesOut!=initial+1||pastes!=0)throw new Exception("copy side effect");
        }
        Hide();var both=new[]{false,true};
        foreach(bool click in both)foreach(bool copy in both){
            Flags(false,click,copy);s.P.Expanded=click;s.P.Top=true;w.Theme();
            await Open();int n=writesOut;
            await Outside();
            Expect(w.IsVisible!=click&&n==writesOut&&pastes==0&&!IsVisible,$"outside={click} copy={copy} external click");
            await Open();
            await Copy(()=>w.CommandForTest("Ctrl+Enter",Key.Enter));
            Expect(w.IsVisible!=copy&&!IsVisible&&last==samples[0].Text&&formats.Count==3,$"outside={click} copy={copy} explicit rich copy");
        }
        Expect(ProbeAccept(peer[0],formats[13],13),"text consumed by external editor after hide via private transport");
        await Open();await Copy(()=>Fire(ClipWindow.Descendants<Button>(w.Tools).Single(x=>x.Tag as string=="cbCopy")));
        Expect(!w.IsVisible&&last==samples[0].Text,"repeat same record using toolbar");
        await Open(samples[1].Id);w.List.Focus();await Copy(()=>w.CommandForTest("Ctrl+C",Key.C));
        Expect(!w.IsVisible&&formats.ContainsKey(8)&&formats.Values.Any(x=>x.SequenceEqual(img))&&ProbeAccept(peer[0],img,8),"image Ctrl+C native PNG and DIB bytes, PNG decoded by editor after hide");
        await Open(samples[1].Id);await Copy(()=>w.TestAction("copyOcr"));
        Expect(!w.IsVisible&&plain&&last=="Надпись","OCR copy");
        await Open();w.TestAction("cbPreview");await WaitUntil(()=>w.PanelName=="preview","preview");
        await Copy(()=>Fire(Named(w.Overlay,"Копировать")));Expect(!w.IsVisible,"preview button");
        await Open();Expect(w.PanelName=="preview","preview retained after copy");
        var selected=ClipWindow.Descendants<TextBox>(w.Overlay).First(x=>x.IsReadOnly);selected.Focus();selected.Select(0,7);
        await Copy(()=>ApplicationCommands.Copy.Execute(null,selected));Expect(!w.IsVisible&&last=="Маршрут","WPF selection copy");
        await Open();w.CloseForTest();await WaitBoard(w);
        await Open();w.TestAction("modify");await WaitUntil(()=>w.PanelName=="edit","edit");
        w.EditBox!.Text="Преобразовано";await Copy(()=>Fire(Named(w.Overlay,"Копировать")));
        Expect(last=="Преобразовано"&&!w.IsVisible,"transformed text copy");
        await Open();Expect(w.EditBox?.Text=="Преобразовано","unsaved edit survives");w.EditBox!.Text=samples[0].Text;w.CloseForTest();
        foreach(var x in samples.Skip(2)){
            await Open(x.Id);await Copy(()=>w.TestAction("cbCopy"));
            Expect(!w.IsVisible&&last==x.Text&&(x.Paths==null||formats.ContainsKey(15)),"copy "+x.Kind);
        }
        await Open();w.List.SelectedItems.Add(w.items.Single(x=>x.Id==samples[2].Id));
        await Copy(()=>w.TestAction("cbCopy"));
        Expect(!w.IsVisible&&last.Contains("Маршрут")&&last.Contains("https://"),"copy multiple");
        await Open();fail=true;w.TestAction("cbCopy");await Task.Delay(160);
        Expect(w.IsVisible&&w.Notice.IsVisible,"failure remains open with reason");fail=false;
        w.Search.Text="Маршрут";w.Search.SelectAll();w.Search.Focus();await WaitBoard(w);
        var skip=writesOut;w.CommandForTest("Ctrl+C",Key.C);await Frame();
        Expect(w.IsVisible&&writesOut==skip,"search selection excluded from history commands");
        w.Search.Clear();w.Leave(false);
        await MoreTrayChecks(w,samples,Flags,Open,Outside,Copy,()=>pastes,()=>writesOut,()=>plain,Shot);
        File.WriteAllText(path("done"),"ok");
    }
}