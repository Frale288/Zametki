namespace Zametki;

public partial class MainWindow
{
    [DllImport("user32.dll")]static extern IntPtr GetProcessWindowStation();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool GetUserObjectInformation(IntPtr h,int id,StringBuilder name,int bytes,out int need);
    [DllImport("user32.dll")]static extern IntPtr SendMessageTimeout(IntPtr w,uint msg,IntPtr wp,IntPtr lp,uint flags,int timeout,out IntPtr result);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,EntryPoint="SendMessageTimeoutW")] static extern IntPtr TextToEditor(IntPtr h,uint msg,IntPtr wp,string data,uint flags,int timeout,out IntPtr result);
    async Task PeerCheck()
    {
        Hide();
        string FileOf(string key)=>Path.Combine(db.Home,key);
        async Task AwaitFile(string key){
            for(int i=0;i<180&&!File.Exists(FileOf(key));i++)await Task.Delay(35);
            Expect(File.Exists(FileOf(key)),"peer "+key);
        }
        try{
            await AwaitFile("peer");var peer=File.ReadAllText(FileOf("peer")).Split(' ').Select(n=>(IntPtr)long.Parse(n)).ToArray();
            var saved=ClipNative.Target.Save(peer[0]);Native.GetWindowThreadProcessId(peer[1],out uint pid);
            Expect(saved.Valid()&&pid==saved.Pid&&Process.GetProcessById((int)pid).ProcessName=="ProbeEditor","editor process identity");
            var previousA=hotId;var previousB=clipId;
            Expect(File.Exists(FileOf("occupied"))&&AssignKeys(new(){{"clipboard","Ctrl+Alt+Shift+F11"}})!=""&&clipId==previousB&&hotId==previousA&&previousB>0&&previousA>0,"real second process reserves shortcut, existing registrations retained");
            var s=clips!;s.P.Enabled=s.P.Asked=true;
            File.WriteAllText(FileOf("copy"),"1");await AwaitFile("copied");
            await s.Record(new(){Text="Проверка внешнего редактора",Source="ProbeEditor"},s.P);
            string output="";
            s.TestOutput=(c,plain)=>{output=c!.Text;return 70;};
            s.TestPaste=(target,seq)=>Task.FromResult(target.Window==peer[0]&&target.Valid()&&seq==70&&TextToEditor(peer[1],0xC2,1,output,2,1000,out _)!=0);
            bool handled=false;
            WndProc(hwnd,0x312,clipId,0,ref handled);
            var ui=s.Window!;ui.SetPeer(peer[0]);ui.Search.Text="редактора";await WaitBoard(ui);
            Expect(ui.items.Count==1&&!IsVisible,"standalone editor search");
            ui.EnterForCheck();await AwaitFile("pasted");await Task.Delay(160);
            Expect(!IsVisible&&!ui.IsVisible&&await s.Run(d=>d.Scalar("SELECT copies FROM item WHERE id=1"))==1,"verified external editor text via EM_REPLACESEL, synthetic clipboard");
            File.WriteAllText(FileOf("done"),"ok");
            for(int i=0;i<45&&saved.Valid();i++)await Task.Delay(50);
            Expect(!saved.Valid()&&!saved.Return(),"closed origin rejected");
            Expect(!await s.Send(new(){Text="manual"},ClipTransfer.Paste,saved)&&output=="manual","failed paste kept mock clipboard");
        }finally{File.WriteAllText(FileOf("done"),"ok");}
    }
    async Task NativeBoardChecks()
    {
        var name=new StringBuilder(160);
        string? expected=Environment.GetEnvironmentVariable("ZAMETKI_TEST_STATION");
        if(expected==null||!expected.StartsWith("Service-0x")||!GetUserObjectInformation(GetProcessWindowStation(),2,name,320,out _)||name.ToString()!=expected)throw new InvalidOperationException("unsafe station");
        var s=clips!;
        string PathOf(string n)=>Path.Combine(db.Home,n);
        async Task WaitFile(string n){
            for(int i=0;i<180&&!File.Exists(PathOf(n));i++)await Task.Delay(35);
            Expect(File.Exists(PathOf(n)),"peer "+n);
        }
        try{
            Hide();await WaitFile("peer");var peer=File.ReadAllText(PathOf("peer")).Split(' ').Select(n=>(IntPtr)long.Parse(n)).ToArray();
            Expect(Native.IsWindow(peer[0])&&Native.IsWindow(peer[1]),"private station external editor window");
            Clipboard.SetText("Ignored pre-consent test");s.P.Asked=s.P.Enabled=true;s.IsolatedCapture();
            await Task.Delay(150);
            Expect(await s.Run(d=>d.Scalar("SELECT count(*) FROM item"))==0,"no clipboard backfill");
            File.WriteAllText(PathOf("copy"),"1");
            for(int i=0;i<130&&await s.Run(d=>d.Scalar("SELECT count(*) FROM item"))==0;i++)await Task.Delay(35);
            Expect(await s.Run(d=>d.Scalar("SELECT count(*) FROM item"))==1,"WM_CLIPBOARDUPDATE from editor");
            var item=await s.Run(d=>d.Get(1));
            Expect(item?.Source=="ProbeEditor"&&item.Text=="Проверка внешнего редактора","external text and process");
            s.TestClipboard=ClipNative.Windows;
            s.TestPaste=(target,seq)=>Task.FromResult(target.Window==peer[0]&&target.Valid()&&ClipNative.GetClipboardSequenceNumber()==seq&&SendMessageTimeout(peer[1],0x302,0,0,2,1000,out _)!=0);
            s.Toggle(false);var ui=s.Window!;ui.SetPeer(peer[0]);ui.Search.Text="редактора";await WaitBoard(ui);
            Expect(ui.items.Count==1&&!IsVisible,"standalone external search");
            ui.EnterForCheck();await WaitFile("pasted");await Task.Delay(200);
            Expect(!IsVisible&&!ui.IsVisible&&await s.Run(d=>d.Scalar("SELECT copies FROM item WHERE id=1"))==1,"external paste via targeted WM_PASTE and no own copy");
            File.WriteAllText(PathOf("copy"),"2");await Task.Delay(500);
            Expect(await s.Run(d=>d.Scalar("SELECT copies FROM item WHERE id=1"))==2,"following genuine copy retained");
            var x=new DataObject();x.SetText("excluded");x.SetData("ExcludeClipboardContentFromMonitorProcessing",new MemoryStream(new byte[4]));Clipboard.SetDataObject(x,true);
            await Task.Delay(300);Expect(await s.Run(d=>d.Scalar("SELECT count(*) FROM item"))==1,"native privacy marker");
            s.P.Enabled=false;s.Save();
            var rich=new Fragment{Text="Простой",Html=Encoding.UTF8.GetBytes("<b>abc</b>"),Rtf=Encoding.ASCII.GetBytes(@"{\rtf1 abc}")};
            Task<uint> Copy(Fragment value,bool plain=false)=>ClipNative.WriteAsync(ClipNative.Windows,hwnd,value,plain);
            await Copy(rich);Expect(Clipboard.ContainsText()&&Clipboard.ContainsData(DataFormats.Html)&&Clipboard.ContainsData(DataFormats.Rtf),"native rich formats");
            await Copy(rich,true);Expect(Clipboard.GetText()==rich.Text&&!Clipboard.ContainsData(DataFormats.Html)&&!Clipboard.ContainsData(DataFormats.Rtf),"native plain text");
            await Copy(new(){Image=SamplePic()});Expect(Clipboard.ContainsImage(),"native image");
            await Copy(new(){Paths=new[]{@"C:\Test\Путь.txt"}});Expect(Clipboard.GetFileDropList().Count==1,"native files");
        }finally{File.WriteAllText(PathOf("done"),"ok");}
    }
}
internal partial class ClipWindow
{
    internal void SetPeer(IntPtr h)=>target=ClipNative.Target.Save(h);
    internal void EnterForCheck()=>Search.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,HwndSource.FromHwnd(handle)!,Environment.TickCount,Key.Enter){RoutedEvent=Keyboard.PreviewKeyDownEvent});
}
