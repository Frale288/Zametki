using Windows.Security.Credentials.UI;
using Windows.Media.Ocr;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Microsoft.Data.Sqlite;

namespace Zametki;

internal sealed class ClipService:IDisposable
{
    internal readonly MainWindow Main;
    internal readonly ClipStore Store;
    internal readonly string Root;
    readonly string file;
    readonly IntPtr host;
    readonly bool test=Environment.GetEnvironmentVariable("ZAMETKI_TEST_HOME")!=null;
    internal ClipWindow? Window;
    internal ClipPrefs P=new();
    readonly DispatcherTimer timer=new();
    readonly object gate=new();
    Task tail=Task.CompletedTask;
    volatile bool disposed;
    bool listening,broken,busy;
    uint observed;
    int epoch;
    internal bool Locked;
    internal string Error="";
    internal Func<Fragment?,bool,uint>? TestOutput=null;
    internal ClipNative.IOutput? TestClipboard=null;
    internal Func<ClipNative.Target,uint,Task<bool>>? TestPaste=null;
    CancellationTokenSource? pendingWrite;
    internal void CancelWrite()=>pendingWrite?.Cancel();
    internal ClipService(MainWindow main,IntPtr h,string home)
    {
        Main=main;host=h;Root=Path.Combine(home,"Clipboard");file=Path.Combine(Root,"preferences.bin");Store=new(Root);
        try{if(File.Exists(file))P=JsonSerializer.Deserialize<ClipPrefs>(ClipSecret.Load(file),ClipPrefs.Json)??throw new InvalidDataException();}
        catch{broken=true;Error="Настройки буфера недоступны. Войдите в исходную учётную запись Windows.";}
        Locked=P.Hello;
        timer.Tick+=(_,_)=>Wake();
    }
    internal Task<T> Run<T>(Func<ClipStore,T> operation,CancellationToken cancel=default)
    {
        lock(gate){
            var result=tail.ContinueWith(_=>{
                cancel.ThrowIfCancellationRequested();Store.Open();return operation(Store);
            },CancellationToken.None,TaskContinuationOptions.None,TaskScheduler.Default);
            tail=result.ContinueWith(_=>{},CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);return result;
        }
    }
    internal Task Work(Action<ClipStore> action)=>Run(d=>{action(d);return true;});
    internal void Start()
    {
        Listen();
        SystemEvents.PowerModeChanged+=Power;
        if(!broken&&(P.Asked||File.Exists(Store.FileName)))Wake();
        PrepareShell();
    }
    internal void PrepareShell()
    {
        if(broken||!P.Asked||!P.Enabled||P.Private||P.Hello)return;
        _=Main.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>{
            if(disposed||Window!=null)return;
            try{Window=new(this);}catch(Exception e){Fail(e);}
        });
    }
    void Power(object sender,PowerModeChangedEventArgs e){if(e.Mode==PowerModes.Resume)Main.Dispatcher.BeginInvoke(Wake);}
    void Listen()
    {
        bool on=P.Recording(Fragment.Now)&&!broken&&!test&&!disposed;
        if(on==listening)return;
        epoch++;
        if(on){
            observed=ClipNative.GetClipboardSequenceNumber();
            listening=ClipNative.AddClipboardFormatListener(host);
            if(!listening){P.Enabled=false;Error="Windows не разрешила наблюдение за буфером. Попробуйте снова.";}
        }else{ClipNative.RemoveClipboardFormatListener(host);listening=false;}
    }
    internal void Save()
    {
        if(P.Private||Locked)CancelWrite();
        if(broken)return;
        try{ClipSecret.Save(file,JsonSerializer.SerializeToUtf8Bytes(P,ClipPrefs.Json));}
        catch{Error="Не удалось сохранить параметры буфера. Проверьте свободное место и доступ к папке.";P.Enabled=false;Main.Notify(Error);}
        Listen();
    }
    internal void Toggle(bool button)
    {
        if(broken){Main.Notify(Error);return;}
        Window??=new(this);
        if(!button&&Window.IsActive&&Window.IsVisible&&Window.WindowState!=WindowState.Minimized){Window.Leave(true);return;}
        Window.Reveal(button);
    }
#if QA
    bool isolated;
    internal void IsolatedCapture(){observed=ClipNative.GetClipboardSequenceNumber();isolated=listening=ClipNative.AddClipboardFormatListener(host);}
#else
    const bool isolated=false;
#endif
    internal void Changed()
    {
        if(!listening||test&&!isolated||!P.Recording(Fragment.Now))return;
        var seq=ClipNative.GetClipboardSequenceNumber();if(seq==observed)return;observed=seq;
        var prefs=P.ClonePrefs();int stamp=epoch;
        Capture(()=>ClipNative.Read(seq,prefs),prefs,stamp);
    }
    Task readTail=Task.CompletedTask;
    async void Capture(Func<Fragment?> read,ClipPrefs prefs,int stamp)
    {
        try{
            var next=readTail.ContinueWith(_=>stamp==epoch&&!disposed?read():null,TaskScheduler.Default);readTail=next.ContinueWith(_=>{},CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
            var c=await next;
            if(c==null||disposed||epoch!=stamp||!P.Recording(Fragment.Now))return;
            await Record(c,prefs);
        }catch(Exception e){Fail(e);}
    }
    internal async Task<long> Record(Fragment c,ClipPrefs p)
    {
        if(disposed||!p.Recording(Fragment.Now)||p.Excluded(c.Source))return 0;
        var id=await Run(d=>d.Add(c,p));
        if(id!=0&&!disposed){
            if(Store.LastClean.Blocked)Error="Достигнут предел. Остались только защищённые записи.";
            if(Store.LastClean.Count>0)Window?.Purge();
            Window?.Reload(true);
            Schedule(await Run(d=>d.Next()));
        }
        return id;
    }
    internal void Fail(Exception e)
    {
        if(e is SqliteException{SqliteErrorCode:13 or 10 or 8}||e is IOException io&&(io.HResult&65535)==112){
            P.Enabled=false;Listen();Error="Запись остановлена. Проверьте свободное место и права доступа. История сохранена.";Main.Notify(Error);
        }else Error=e is System.Security.Cryptography.CryptographicException?"Ключ истории недоступен для этой учётной записи.":"Операция не выполнена. Проверьте доступ к буферу, базе или файлу.";
        Window?.Message(Error);
    }
    internal async Task<bool> Send(Fragment? c,ClipTransfer command,ClipNative.Target target)
    {
        bool plain=command is ClipTransfer.CopyText or ClipTransfer.PasteText;
        if(command!=ClipTransfer.Clear&&(c==null||c.Plain==""&&c.Image==null&&c.Paths==null&&c.Html==null&&c.Rtf==null)){
            Window?.Message("Нет содержимого. Выберите запись или выделите текст.");return false;
        }
        if(P.Private||Locked||disposed||pendingWrite!=null)return false;
        if(c is {Due:>0}&&c.Due<=Fragment.Now){Window?.Message("Срок хранения уже истёк.");return false;}
        if(plain&&c?.Plain==""){Window?.Message("Нет текста. Для снимка сначала выполните распознавание.");return false;}
        var incarnation=Window?.Invocation;
        bool paste=command is ClipTransfer.Paste or ClipTransfer.PasteText;
        using var write=new CancellationTokenSource();
        pendingWrite=write;
        uint seq;
        try{
            if(test&&TestOutput!=null)seq=TestOutput(c,plain);
            else{
                var output=test?TestClipboard??throw new InvalidOperationException("Missing test clipboard"):ClipNative.Windows;
                seq=await ClipNative.WriteAsync(output,host,c,plain,paste,write.Token);
                if(paste&&seq!=output.Sequence)throw new ClipNative.WriteFailure(ClipNative.ChangedMessage);
            }
            if(write.IsCancellationRequested)return false;
            if(seq==0)throw new ClipNative.WriteFailure("Не удалось записать данные в буфер. Повторите копирование.");
        }catch(Exception)when(write.IsCancellationRequested){return false;}
        catch(ClipNative.WriteFailure e){Window?.Message(e.Message);return false;}
        catch(OutOfMemoryException){Window?.Message("Недостаточно памяти. Выберите меньше фрагментов.");return false;}
        catch{Window?.Message("Не удалось подготовить фрагмент. Проверьте его содержимое и повторите попытку.");return false;}
        finally{pendingWrite=null;}
        if(c==null)return true;
        if(command is ClipTransfer.Copy or ClipTransfer.CopyText){
            if(Window is {IsVisible:true} board && incarnation==board.Invocation && !Locked && !P.Private){
                if(P.HideAfterCopy){Main.HideForHistoryCopy();board.SuspendToTray();}
                else board.Message("");
            }
            return true;
        }
        if(!test&&(Window==null||!Window.IsVisible||incarnation!=Window.Invocation||!Window.IsActive||Locked||P.Private)){
            Main.Notify("Фрагмент скопирован. Окно изменилось, вставьте его вручную.");
            return false;
        }
        if(c.Due>0&&c.Due<=Fragment.Now){Window?.Message("Срок хранения уже истёк. Автовставка отменена.");return false;}
        if(P.Hide)Window?.Leave(false);
        if(!test&&target.Pid==Environment.ProcessId&&target.Return())Window?.RestoreInput();
        var ok=test?TestPaste!=null&&await TestPaste(target,seq):await target.Paste(seq);
        if(!ok){
            var note=!test&&ClipNative.GetClipboardSequenceNumber()!=seq?ClipNative.ChangedMessage:
                "Не удалось вернуть поле ввода. Фрагмент скопирован. Вставьте его вручную с Ctrl + V.";
            Main.Notify(note);Window?.Message(note);return false;
        }
        if(Window is {IsVisible:true} current&&incarnation==current.Invocation)current.Message("");
        if(c.Id>0)await Work(d=>d.Use(c.Id));
        return true;
    }
    internal string BackupFolder=>P.Folder==""?Path.Combine(Root,"Backups"):P.Folder;
    void Schedule(long due)
    {
        if(disposed)return;
        timer.Stop();
        long now=Fragment.Now;
        long at=new[]{due,P.Pause==long.MaxValue?0:P.Pause,P.Backups?P.BackupAt+(long)P.Hours*3600000:0}.Where(t=>t>0).DefaultIfEmpty(0).Min();
        if(at==0)return;
        timer.Interval=TimeSpan.FromMilliseconds(Math.Clamp(at-now,200,86400000));timer.Start();
    }
    internal async void Wake()
    {
        if(disposed||busy||broken)return;
        timer.Stop();busy=true;
        try{
            if(P.Pause>0&&P.Pause<=Fragment.Now){P.Pause=0;Save();}
            Listen();
            var prefs=P.ClonePrefs();
            bool backup=prefs.Backups&&Fragment.Now-prefs.BackupAt>=(long)prefs.Hours*3600000;
            var folder=BackupFolder;
            var result=await Run(d=>{
                var clean=d.Clean(prefs.Policy);
                if(backup)d.Backup(folder,prefs,prefs.KeepDays);
                return (clean,due:d.Next());
            });
            if(disposed)return;
            if(backup){P.BackupAt=Fragment.Now;Save();}
            if(result.clean.Blocked)Error="Предел превышен. Удалять можно только защищённые записи.";
            if(result.clean.Count>0)Window?.Purge();
            Window?.Reload(true);Schedule(result.due);
        }catch(Exception e){Fail(e);timer.Interval=TimeSpan.FromMinutes(10);if(!disposed)timer.Start();}
        finally{busy=false;}
    }
    public void Dispose()
    {
        disposed=true;CancelWrite();timer.Stop();SystemEvents.PowerModeChanged-=Power;Listen();Window?.Shutdown();
        lock(gate){try{tail.GetAwaiter().GetResult();}catch{}Store.Dispose();}
    }
}
internal static class DeviceFeatures
{
    public static async Task<bool> CanVerify()
    {
        try{return OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)&&await UserConsentVerifier.CheckAvailabilityAsync()==UserConsentVerifierAvailability.Available;}
        catch{return false;}
    }
    public static async Task<bool> Verify(IntPtr h)
    {
        if(!await CanVerify())return false;
        try{return await Windows.Security.Credentials.UI.UserConsentVerifierInterop.RequestVerificationForWindowAsync(h,"Открыть историю буфера обмена")==UserConsentVerificationResult.Verified;}
        catch{return false;}
    }
    public static async Task<string?> Ocr(byte[] png)
    {
        using var stream=new InMemoryRandomAccessStream();
        using(var writer=new DataWriter(stream)){writer.WriteBytes(png);await writer.StoreAsync();writer.DetachStream();}
        stream.Seek(0);var decoder=await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
        using var bmp=await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied);
        var langs=OcrEngine.AvailableRecognizerLanguages.OrderByDescending(x=>x.LanguageTag.StartsWith("ru")).ToList();
        string? best=null;
        foreach(var lang in langs.Where(l=>l.LanguageTag.StartsWith("ru")||l.LanguageTag.StartsWith("en")).DefaultIfEmpty(langs.FirstOrDefault())){
            if(lang==null)continue;var engine=OcrEngine.TryCreateFromLanguage(lang);if(engine==null)continue;
            var result=await engine.RecognizeAsync(bmp);
            var text=string.Join("\r\n",result.Lines.Select(x=>x.Text));
            if(best==null||text.Count(char.IsLetter)>best.Count(char.IsLetter))best=text;
        }
        return best;
    }
}
