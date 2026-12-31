namespace Zametki;

internal static partial class ClipNative
{
    // Real movable memory blocks, synthetic owner and locks. Never open the desktop clipboard.
    internal sealed class TestOutput:IOutput
    {
        public uint Sequence {get;private set;}=41;
        public IntPtr Owner {get;private set;}
        internal int WriteLocks,ReadLocks,Reads,Opens,Empties,Closes,RejectAt;
        internal bool ChangeBefore,ChangeAfter,WrongMarker,ChangeAfterRead,RejectEmpty,RejectClose;
        internal Action? OnWriteOpen;
        internal readonly Dictionary<uint,byte[]> Formats=new();
        internal readonly TaskCompletionSource Started=new(TaskCreationOptions.RunContinuationsAsynchronously);
        IntPtr opener;
        bool open;
        public bool Open(IntPtr window)
        {
            if(open)throw new InvalidOperationException();
            Started.TrySetResult();
            if(window==0){if(++Reads<=ReadLocks)return false;}
            else if(++Opens<=WriteLocks)return false;
            if(ChangeBefore&&window!=0)Sequence++;
            if(window!=0)OnWriteOpen?.Invoke();
            open=true;opener=window;return true;
        }
        public bool Empty()
        {
            if(!open||opener==0)throw new InvalidOperationException();
            if(RejectEmpty)return false;
            Empties++;Owner=opener;Formats.Clear();Sequence++;return true;
        }
        public bool Put(uint format,IntPtr data)
        {
            if(!open||opener==0||Owner!=opener)throw new InvalidOperationException();
            if(RejectAt==Formats.Count+1)return false;
            var bytes=new byte[(int)GlobalSize(data)];
            var p=GlobalLock(data);
            if(p==0)throw new InvalidOperationException();
            try{Marshal.Copy(p,bytes,0,bytes.Length);}finally{GlobalUnlock(data);}
            Formats.Add(format,bytes);
            GlobalFree(data);Sequence++;return true;
        }
        public bool Close()
        {
            if(!open)throw new InvalidOperationException();
            open=false;Closes++;
            if(opener!=0&&ChangeAfter||opener==0&&ChangeAfterRead){Owner=0;Sequence++;}
            return !RejectClose;
        }
        public bool HasMarker(uint format,byte[] marker)=>open&&opener==0&&!WrongMarker&&Formats[format].AsSpan().StartsWith(marker);
    }
}

public partial class MainWindow
{
    async Task ClipWriteChecks()
    {
        var s=clips!;s.P.Asked=true;s.P.HideAfterCopy=true;s.P.Hide=false;
        Hide();s.Toggle(false);var w=s.Window!;await WaitBoard(w);
        int pastes=0;uint lastSequence=0;
        s.TestPaste=(_,seq)=>{pastes++;lastSequence=seq;return Task.FromResult(true);};
        var item=new Fragment{Text="Зимний маршрут",Html=Encoding.UTF8.GetBytes("<b>test</b>"),Rtf=Encoding.ASCII.GetBytes(@"{\rtf1 test}")};
        Task<bool> Send(ClipNative.TestOutput output,ClipTransfer command=ClipTransfer.Copy,Fragment? value=null)
        {
            s.TestClipboard=output;
            return s.Send(command==ClipTransfer.Clear?null:value??item,command,ClipNative.Target.Save(0));
        }
        var delayed=new ClipNative.TestOutput{WriteLocks=7,ReadLocks=100};
        Expect(await Send(delayed)&&delayed.Opens==8&&delayed.Empties==1&&delayed.Closes==1&&delayed.Reads==0,
            "copy recovers after prolonged contention without readback");
        Expect(!w.IsVisible&&pastes==0&&delayed.Formats.Count==5&&Encoding.Unicode.GetString(delayed.Formats[13]).TrimEnd('\0')==item.Text,
            "successful copy hides history and transfers markers and rich formats once");
        s.Toggle(false);await WaitBoard(w);
        var locked=new ClipNative.TestOutput{WriteLocks=100};
        Expect(!await Send(locked)&&locked.Opens>1&&locked.Empties==0&&locked.Closes==0&&w.IsVisible&&w.NoticeText.Text.Contains("занят"),
            "persistent lock preserves previous content and reports busy");
        var changed=new ClipNative.TestOutput{WriteLocks=1,ChangeBefore=true};
        Expect(!await Send(changed)&&changed.Empties==0&&changed.Closes==1&&w.NoticeText.Text==ClipNative.ChangedMessage,
            "copy during wait preserved");
        var expiring=new Fragment{Text="Короткий срок",Due=Fragment.Now+60000};
        var expired=new ClipNative.TestOutput{OnWriteOpen=()=>expiring.Due=1};
        Expect(!await Send(expired,value:expiring)&&expired.Empties==0&&expired.Closes==1&&w.NoticeText.Text.Contains("истёк"),
            "expiry while waiting stops the transfer before clearing");
        var clear=new ClipNative.TestOutput{ChangeBefore=true};
        Expect(!await Send(clear,ClipTransfer.Clear)&&clear.Empties==0,"clear does not erase a new copy");
        clear=new();
        Expect(await Send(clear,ClipTransfer.Clear)&&clear.Empties==1&&clear.Formats.Count==0&&clear.Reads==0&&w.IsVisible,"explicit clear only");
        var refused=new ClipNative.TestOutput{RejectEmpty=true};
        Expect(!await Send(refused)&&refused.Closes==1&&refused.Formats.Count==0&&w.NoticeText.Text.Contains("очистить"),"empty refusal reported");
        var partial=new ClipNative.TestOutput{RejectAt=4};
        Expect(!await Send(partial,ClipTransfer.Paste)&&partial.Opens==1&&partial.Empties==1&&partial.Formats.Count==3&&partial.Closes==1&&w.NoticeText.Text.Contains("форматы"),
            "partial write never retried or pasted");
        var privacy=new ClipNative.TestOutput{RejectAt=2};
        Expect(!await Send(privacy)&&!privacy.Formats.ContainsKey(13)&&privacy.Closes==1,"privacy marker refusal stops payload");
        Expect(!await Send(new(){RejectClose=true})&&w.NoticeText.Text.Contains("завершить"),"close failure reported");
        var invalid=new ClipNative.TestOutput();
        Expect(!await Send(invalid,value:new(){Image=[1,2,3]})&&invalid.Opens==0&&w.NoticeText.Text.Contains("подготовить"),
            "bad image leaves clipboard intact");
        Expect(!await Send(new(){ChangeAfter=true})&&w.IsVisible&&w.NoticeText.Text==ClipNative.ChangedMessage,"replacement after copy reported");
        var failures=new Dictionary<string,ClipNative.TestOutput>{
            ["wrong marker"]=new(){WrongMarker=true},["new owner"]=new(){ChangeAfter=true},
            ["changed sequence"]=new(){ChangeAfterRead=true},["locked readback"]=new(){ReadLocks=100}
        };
        foreach(var (reason,failure) in failures){
            Expect(!await Send(failure,ClipTransfer.Paste)&&failure.Empties==1&&pastes==0&&w.IsVisible&&w.Notice.IsVisible,
                "unverified clipboard stops paste and keeps history open, "+reason);
        }
        Expect(w.NoticeText.Text.Contains("проверить"),"readback timeout distinguished from failed write");
        var paste=new ClipNative.TestOutput{ReadLocks=6};
        Expect(await Send(paste,ClipTransfer.PasteText)&&paste.Empties==1&&paste.Reads==7&&paste.Closes==2&&paste.Formats.Count==3&&
            lastSequence==paste.Sequence&&pastes==1,"retry marker read only and paste verified plain text exactly once");
        Expect(!w.Notice.IsVisible&&w.IsVisible,"successful retry clears the earlier warning");
        s.P.HideAfterCopy=false;
        var png=SamplePic();var image=new ClipNative.TestOutput();
        Expect(await Send(image,value:new(){Image=png})&&image.Formats.Count==4&&image.Formats[8].AsSpan().StartsWith(ClipNative.ToDib(png))&&
            image.Formats.Values.Any(b=>b.AsSpan().StartsWith(png))&&image.Reads==0,"PNG and DIB retained in prepared blocks");
        var files=new ClipNative.TestOutput();
        var paths=new[]{@"C:\Test\Путь.txt",@"C:\Test\Другой.txt"};
        Expect(await Send(files,value:new(){Paths=paths})&&files.Formats[15].AsSpan(20).StartsWith(Encoding.Unicode.GetBytes(string.Join('\0',paths)+"\0\0")),
            "file list and double terminator retained in prepared block");
        var cancelled=new ClipNative.TestOutput{WriteLocks=100};
        var pending=Send(cancelled);
        await cancelled.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Expect(!await Send(new()),"second command blocked during write");
        w.Leave(false);
        Expect(!await pending&&cancelled.Empties==0&&!w.IsVisible,"closing history cancels pending write");
    }
}
