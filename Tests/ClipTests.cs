namespace Zametki;

internal partial class ClipWindow
{
    internal void TestAction(string cmd)=>Execute(cmd);
    internal void TestQueue(long[] ids){queue=ids;NextInQueue();}
    internal int QueueSize=>queue.Length;
    internal void TestKey(Key k)=>Search.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,HwndSource.FromHwnd(handle)!,Environment.TickCount,k){RoutedEvent=Keyboard.PreviewKeyDownEvent});
}
public partial class MainWindow
{
    [DllImport("user32.dll")]static extern uint MapVirtualKeyEx(uint key,uint mode,IntPtr layout);
    async Task MoreBoardTests(string arg)
    {
        var s=clips!;var p=s.P;var img=SamplePic();
        if(arg=="--clip-collision"){
            Expect(Keys("global")=="Ctrl+Alt+V"&&hotId>0&&clipId==0&&warning!="","preserve existing notes Ctrl+Alt+V and leave clipboard unassigned");
            ClipsButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Expect(s.Window is {IsVisible:true} board&&board.Overlay.IsVisible&&!s.P.Asked&&!File.Exists(s.Store.FileName),"header works without clipboard hotkey");
            s.Window!.Leave(true);
            var prior=hotId;
            Expect(AssignKeys(new(){{"clipboard","Ctrl+Alt+Shift+F8"}})==""&&clipId>0&&prior==hotId&&warning=="","independent conflict repair");
            return;
        }
        if(arg=="--clip-upgrade"){
            Expect(Keys("global")=="Ctrl+Alt+Shift+F9"&&!pref.Motion&&!pref.Glass&&pref.Measure==680,"1.0 preferences and custom key");
            var entries=db.Index.All();Expect(entries.Any(x=>x.Note)&&entries.Any(x=>!x.Note),"1.0 notes and pocket");
            var e=entries.First(x=>Entry.Assets.IsMatch(x.Body));
            Expect(db.Asset(Entry.Assets.Match(e.Body).Groups[2].Value)?.Length>30,"1.0 original attachment");
            Expect(!s.P.Enabled&&!File.Exists(s.Store.FileName),"clipboard disabled after upgrade");
            return;
        }
        if(arg=="--clip-resume"){
            Expect(Keys("global")=="Ctrl+Shift+F9"&&Keys("clipboard")=="Ctrl+Alt+Shift+F8"&&hotId>0&&clipId>0,"two shortcuts restored after restart");
            Expect(p.Enabled&&p.Asked&&p.Albums.Contains("Проверка"),"encrypted preferences restored");
            Expect(await s.Run(d=>d.Search("постоянная","История",new()).Count)==1,"indefinite history survived restart");
            return;
        }
        Expect(!p.Enabled&&s.Window==null,"no manager on startup");
        Expect(await s.Record(new(){Text="not recorded"},p)==0&&!File.Exists(s.Store.FileName),"no data before consent");
        Expect(hotId!=0&&clipId!=0&&hotId!=clipId,"two actual registered commands");
        var pair=new Dictionary<string,string>{{"global","Ctrl+Shift+F9"},{"clipboard","Ctrl+Alt+Shift+F8"}};
        Expect(AssignKeys(pair)==""&&ClipsButton.ToolTip.ToString()!.Contains("F8"),"immediate assignment and tooltip");
        Expect(Chords.Register(hwnd,777,"Ctrl+Alt+N")&&Chords.Register(hwnd,778,"Ctrl+Alt+V"),"both prior chords released");
        Native.UnregisterHotKey(hwnd,777);Native.UnregisterHotKey(hwnd,778);
        var keyA=hotId;var keyB=clipId;
        Expect(AssignKeys(new(){{"clipboard","Ctrl+Shift+F9"}})!=""&&clipId==keyB&&hotId==keyA,"duplicate rejected, existing pair unchanged");
        Expect(AssignKeys(new(){{"clipboard","Ctrl+K"}})!=""&&clipId==keyB,"local collision rejected");
        Expect(Chords.Register(hwnd,779,"Ctrl+Alt+F7"),"reserve competing hotkey");
        Expect(AssignKeys(new(){{"clipboard","Ctrl+Alt+F7"}})!=""&&clipId==keyB&&Preferences.Load(SettingsPath).Keys["clipboard"]==pair["clipboard"],"Windows refusal preserves previous registration and disk");
        Native.UnregisterHotKey(hwnd,779);
        Expect(!Chords.Valid("A",true)&&!Chords.Valid("Ctrl+LeftAlt",true)&&Chords.Valid("Win+Ctrl+D2",true),"letters, modifiers and Win digit validation");
        Expect(Chords.Format(Key.V,ModifierKeys.Alt|ModifierKeys.Control)=="Ctrl+Alt+V"&&KeyInterop.VirtualKeyFromKey(Key.V)==86,"layout independent VK");
        foreach(Forms.InputLanguage lang in Forms.InputLanguage.InstalledInputLanguages){
            if(lang.Culture.TwoLetterISOLanguageName is not ("ru" or "en"))continue;
            Expect(MapVirtualKeyEx(0x2F,1,lang.Handle)==0x56&&MapVirtualKeyEx(0x31,1,lang.Handle)==0x4E,"Windows scan codes V and N in "+lang.Culture.Name);
        }
        byte[] DibConversion(string fn,byte[] buf)=>(byte[])typeof(ClipNative).GetMethod(fn,System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!.Invoke(null,new object[]{buf})!;
        var round=ClipNative.Decode(DibConversion("FromDib",ClipNative.ToDib(img)));
        Expect(round.PixelWidth==640&&round.PixelHeight==390,"native PNG DIB image round trip in memory");
        var keyPanel=new StackPanel();var form=KeyPage(keyPanel,true);var btn=form["clipboard"];
        btn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));Expect(Capturing,"capture enabled");
        btn.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,HwndSource.FromHwnd(hwnd)!,Environment.TickCount,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent});
        Expect(!Capturing&&(string)btn.Tag==pair["clipboard"],"escape cancels capture");
        ((Button)((DockPanel)btn.Parent).Children[0]).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Expect((string)btn.Tag=="Ctrl+Alt+V"&&Keys("clipboard")==pair["clipboard"],"reset staged until save");
        Expect(CommitKeys(form,this)&&hotId==keyA&&clipId!=keyB,"change B independently");
        Expect(AssignKeys(pair)==""&&hotId==keyA,"restore B independently");
        Expect(!Defaults.ContainsKey("clipboard")&&tray.ContextMenuStrip!.Items.Count==5,"no command palette or tray entry");
        p.Enabled=p.Asked=true;
        p.Pause=long.MaxValue;Expect(await s.Record(new(){Text="secret ignored"},p)==0,"pause");
        p.Pause=0;p.Private=true;Expect(await s.Record(new(){Text="secret ignored"},p)==0,"private");
        p.Private=false;p.Exceptions="browser.exe";
        Expect(await s.Record(new(){Text="secret ignored",Source="browser"},p)==0&&p.Excluded("KeePassXC")&&p.Excluded("1Password"),"app exclusions and password managers");
        Expect(ClipNative.Sensitive(n=>n=="CanIncludeInClipboardHistory",_=>new byte[4])&&ClipNative.Sensitive(n=>n=="ExcludeClipboardContentFromMonitorProcessing",_=>null)&&!ClipNative.Sensitive(n=>n=="CanIncludeInClipboardHistory",_=>BitConverter.GetBytes(1)),"native privacy flags");
        Expect(ClipNative.Sensitive(n=>n=="Zametki.History.Paste.1",_=>null)&&!ClipNative.Sensitive(_=>false,_=>null),"own copy marker with no time suppression");
        p.Rules.AddRange(new[]{new ClipRule{Kind="Ссылки",Term=new(2),Tag="тег1",Album="Один"},new(){Tag="тег2",Kind="Ссылки",Album="Два",Term=new(4)},new(){Skip=true,Phrase="secret ignored"}});
        Expect(await s.Record(new(){Text="secret ignored"},p)==0,"skip rule applied before storage");
        var link=new Fragment{Text="https://example.org/"};
        Expect(await s.Record(link,p)>0&&link.Auto?.Value==2&&link.Groups.Count==2&&link.Tags.Contains("тег1")&&link.Tags.Contains("тег2")&&link.Guard,"rules combine, first retention and album protection");
        p.Rules.Clear();p.Exceptions="";
        var d=s.Store;
        long now=Fragment.Now;d.Clock=()=>now;
        var c=new Fragment{Text="привет работа",Source="notepad",Tags="коробка",Comment="комментарий"};
        var id=await s.Record(c,p);now+=60000;
        Expect(await s.Record(new(){Text=c.Text},p)==id&&d.Get(id)?.Copies==2&&d.Get(id)?.Last==now,"exact merge increments external count");
        var rank=now;now+=60000;p.Duplicates="Только счётчик";await s.Record(new(){Text=c.Text},p);
        Expect(d.Get(id)?.Rank==rank&&d.Get(id)?.Last==now,"count only retains position");
        p.Duplicates="Каждая копия";Expect(await s.Record(new(){Text=c.Text},p)!=id,"keep separate");
        p.Duplicates="Поднимать наверх";
        var rich=new Fragment{Text=c.Text,Html=Encoding.UTF8.GetBytes("<b>привет работа</b>"),Rtf=Encoding.ASCII.GetBytes(@"{\rtf1 hello}")};
        var richId=await s.Record(rich,p);
        Expect(richId!=id&&d.Get(richId)?.Html!=null&&d.Get(richId)?.Rtf!=null,"rich text distinct and preserved");
        var rtfSample=Encoding.ASCII.GetBytes(@"{\rtf1\ansi\ansicpg1251 {\fonttbl{\f0 Arial;}}{\b \'cf\'f0\'e8\'e2\'e5\'f2} \u1071?{\object secret}}");
        Expect(ClipRtf.Text(rtfSample,true)=="**Привет** Я","RTF CP1251, Unicode, bold and skipped object");
        var samples=new[]{new Fragment{Image=img,Text="Фото теста",Ocr="надпись",Source="paint"},new(){Image=img,Text="Ещё одно фото"},new(){Paths=new[]{@"C:\Изображения\Тропа.png"}},new(){Text="#58B4CC"},new(){Text="rgb(18, 30, 75)"},new(){Text="var x = 1;"},new(){Text="А\tБ\r\n1\t2"},new(){Kind="Шаблоны",Title="Шаблон",Text="Добрый день"}};
        foreach(var x in samples){now++;d.Add(x,p);}
        Expect(samples.Select(x=>x.Kind).SequenceEqual(new[]{"Фото","Фото","Файлы","Цвет","Цвет","Код","Таблицы","Шаблоны"}),"image file HEX RGB code table template");
        Expect(d.Scalar("SELECT count(*) FROM image")==1,"physical photo deduplication");
        Expect(d.Search("ghbdtn","История",new()).Count==3&&d.Search("Тропа","История",new()).Count==1&&d.Search("надпись","История",new()).Count==1,"layout, path and OCR search");
        Expect(d.Search("secret ignored","История",new()).Count==0&&!File.ReadAllText(LogPath).Contains("secret ignored"),"skipped content absent from search and log");
        Expect(d.Search("","История",new(){Kind="Фото",Days=7,Source="Paint",Min=100,Max=500000}).Count==1,"combined filters");
        Expect(d.Search("","@Один",new()).Count==1,"collection membership");
        d.Album("Один","Коллекция",p.Policy);d.Album("Коллекция","",p.Policy);Expect(d.Get(link.Id)?.Groups.SequenceEqual(new[]{"Два"})==true,"collection rename and remove");
        d.Reorder(samples[^1].Id,link.Id,true);
        Expect(d.Search("","История",new(){Sort="Вручную",Reverse=false})[0].Id==samples[^1].Id,"manual order");
        foreach(var sort in Fragment.Sorts)Expect(d.Search("","История",new(){Sort=sort}).Count>0,"sort "+sort);
        var policy=new ClipPolicy{Default=new(2,"минут")};policy.ByType["Фото"]=new(3,"минут");
        var a=new Fragment{Kind="Фото",Last=now};policy.Resolve(a);
        Expect(a.Due==now+180000,"type policy before global");a.Own=new();policy.Resolve(a);Expect(a.Due==0&&a.Guard,"personal indefinite");
        var expiring=new Fragment{Text="Срок-тест",Own=new(1,"минут"),Trash=true};d.Add(expiring,p);
        var star=new Fragment{Text="Защита",Star=true,Own=new(1,"минут")};d.Add(star,p);
        var backup=d.Backup(Path.Combine(s.Root,"test-backups"),p,0);
        now+=65000;
        Expect(d.Get(expiring.Id)==null&&d.Get(star.Id)!=null,"expired trash invisible and favorite guarded");
        var before=d.Scalar("SELECT count(*) FROM item");
        Expect(d.Policy(new ClipPolicy{Count=2},true).Count>0&&d.Scalar("SELECT count(*) FROM item")==before,"projection rollback");
        d.Clean(p.Policy);Expect(d.Scalar("SELECT count(*) FROM item WHERE id=@p0",expiring.Id)==0,"expired trash physically removed");
        d.Clear();d.Restore(backup,p.Policy);
        Expect(d.Get(expiring.Id)==null&&d.Get(star.Id)!=null&&d.Get(samples[0].Id)?.Image?.SequenceEqual(img)==true,"encrypted backup restore skips expired");
        var header=new byte[16];
        using(var file=new FileStream(d.FileName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))file.ReadExactly(header);
        Expect(!Encoding.UTF8.GetString(header).Contains("SQLite format")&&!Encoding.UTF8.GetString(File.ReadAllBytes(backup)).Contains("привет работа"),"SQLCipher file and backup encrypted");
        var check=d.Policy(new ClipPolicy{Count=1},true);Expect(check.Blocked,"only protected remain warning");
        var shortTerm=new ClipPolicy{Default=new(1,"минут"),Count=1};
        d.Policy(shortTerm,false,true,p.Policy);
        d.Change([id],shortTerm,x=>x.Comment="прежние условия");
        var newP=p.ClonePrefs();newP.Policy=shortTerm;
        var fresh=d.Add(new(){Text="Лимит"},newP);now+=2000;
        var next=d.Add(new(){Text="Следующая"},newP);
        Expect(d.Get(id)?.Due==0&&d.Get(fresh)==null&&d.Get(next)!=null,"only new limit preserves edited older records and drops oldest new");
        d.Policy(p.Policy,false);now+=120000;d.Clean(p.Policy);
        Expect(d.Get(next)!=null,"return to indefinite cancels scheduled expiry");
        d.Change([next],p.Policy,a=>a.Trash=true);d.Change([next],p.Policy,a=>a.Trash=false);
        Expect(d.Get(next)?.Trash==false,"manual trash restore");
        d.Clock=()=>Fragment.Now;
        Expect(db.Index.Search("надпись").Count==0,"notes search isolated");
        await Receive([rich,samples[0],link],null,false,"\n\n");
        var note=db.Index.All().Single();var asset=Entry.Assets.Match(note.Body).Groups[2].Value;
        Expect(note.Body.Contains("**привет работа**")&&note.Body.Contains("https://")&&db.Asset(asset)!.SequenceEqual(img),"multi note transfer formatting and standalone image");
        await Receive([c],note.Id,false,"\n");await Receive([samples[1]],null,true,"\n");
        Expect(db.Index.Get(note.Id)!.Body.EndsWith(c.Text)&&db.Index.All().Any(x=>!x.Note),"append and send to pocket");
        d.Clear();Expect(db.Asset(asset)!.SequenceEqual(img)&&d.Scalar("SELECT count(*) FROM image")==0,"notes survive history cleanup");
        var permanent=new Fragment{Text="Постоянная запись"};var permanentId=await s.Record(permanent,p);
        await s.Record(new(){Text="Вторая запись"},p);
        Quick.Focus();Quick.Text=string.Concat(Enumerable.Repeat("Черновик\r\n",100));await Frame();Quick.Select(233,4);await Frame();Quick.ScrollToVerticalOffset(92);await Frame();double scroll=Quick.VerticalOffset;
        ClipsButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));var win=s.Window!;await WaitBoard(win);
        Expect(win.IsVisible&&win.Search.IsKeyboardFocused&&win.items.Count==2,"notes button focuses separate manager");
        win.TestKey(Key.Down);Expect(win.List.SelectedIndex==1&&win.Search.IsKeyboardFocused,"arrow selects without focus theft");
        long copied=0;bool hideAfter=s.P.HideAfterCopy;
        s.P.HideAfterCopy=false;
        s.TestOutput=(entry,_)=>{copied=entry!.Id;return 99;};
        win.TestAction("cbCopy");await WaitUntil(()=>copied!=0,"copy after first arrow");
        Expect(copied==win.items[1].Id&&win.IsVisible,"immediate Down and Copy send the second fragment");
        s.P.HideAfterCopy=hideAfter;s.TestOutput=null;
        win.TestKey(Key.Escape);await Frame();
        Log($"return {Quick.SelectionStart}+{Quick.SelectionLength} scroll {scroll} -> {Quick.VerticalOffset} focused {Quick.IsKeyboardFocused}");
        Expect(Quick.SelectionStart==233&&Quick.SelectionLength==4&&Math.Abs(scroll-Quick.VerticalOffset)<5&&Quick.IsKeyboardFocused,"Esc preserves notes caret and scroll");
        Hide();bool handled=false;WndProc(hwnd,0x312,clipId,0,ref handled);await WaitBoard(win);
        Expect(win.IsVisible&&!IsVisible&&handled,"standalone hotkey");
        WndProc(hwnd,0x312,clipId,0,ref handled);Expect(!win.IsVisible&&!IsVisible,"repeat hides manager");
        s.Toggle(false);await WaitBoard(win);win.Search.Text="Постоянная";await WaitBoard(win);win.TestWide();await Frame();
        Expect(win.Search.Text=="Постоянная"&&win.List.SelectedIndex==0,"mode switch preserves query and selection");
        bool plain=false;string sent="";int pasted=0;
        s.TestOutput=(x,flag)=>{plain=flag;sent=x!.Text;return 121;};s.TestPaste=(t,seq)=>{pasted++;return Task.FromResult(true);};
        win.TestAction("cbPlain");await Task.Delay(210);
        Expect(plain&&sent==permanent.Text&&pasted==1&&!IsVisible&&d.Get(permanentId)?.Uses==1&&d.Get(permanentId)?.Copies==1,"plain paste, usage independent");
        s.Toggle(false);await WaitBoard(win);win.TestQueue(win.items.Select(x=>x.Id).ToArray());await Task.Delay(170);Expect(win.QueueSize==1&&pasted==2,"queue advances once");
        s.Toggle(false);await WaitBoard(win);win.TestAction("cbNext");await Task.Delay(170);Expect(win.QueueSize==0&&pasted==3,"explicit next");
        p.Hello=true;s.Locked=true;s.Toggle(false);Expect(win.items.Count==0&&win.Overlay.IsVisible,"locked view hides history");win.Leave(false);s.Locked=p.Hello=false;
        Log("Hello available "+await DeviceFeatures.CanVerify());
        try{var text=await Task.Run(()=>DeviceFeatures.Ocr(SamplePic(-1)));Log(text==null?"OCR languages unavailable":text.Contains("2026")?"OCR engine recognized digits 2026":"OCR ran without exact match");}catch{Log("OCR unavailable");}
        s.Fail(new Microsoft.Data.Sqlite.SqliteException("test",13));Expect(!p.Enabled&&d.Get(permanentId)!=null,"simulated SQLite full pauses capture without data loss");
        p.Enabled=true;p.Albums.Add("Проверка");s.Save();Log("clipboard tests complete");
    }
}
