namespace Zametki;

internal static partial class ClipNative
{
    internal interface IOutput
    {
        uint Sequence {get;}
        IntPtr Owner {get;}
        bool Open(IntPtr window);
        bool Empty();
        bool Put(uint format,IntPtr data);
        bool Close();
        bool HasMarker(uint format,byte[] marker);
    }
    sealed class WindowsOutput:IOutput
    {
        public uint Sequence=>GetClipboardSequenceNumber();
        public IntPtr Owner=>GetClipboardOwner();
        public bool Open(IntPtr window)=>OpenClipboard(window);
        public bool Empty()=>EmptyClipboard();
        public bool Put(uint format,IntPtr data)=>SetClipboardData(format,data)!=0;
        public bool Close()=>CloseClipboard();
        public bool HasMarker(uint format,byte[] marker)=>Raw(format) is {} b&&b.AsSpan().StartsWith(marker);
    }
    internal static IOutput Windows {get;}=new WindowsOutput();
    internal sealed class WriteFailure(string message):IOException(message);
    internal const string ChangedMessage="Содержимое буфера уже изменилось. Повторите действие.";
    const string Unverified="Не удалось проверить содержимое буфера. Автовставка отменена. Повторите попытку.";
    static WriteFailure Refused(string reason)
    {
        int code=Marshal.GetLastPInvokeError();
        return new(code==0?reason:$"{reason} Код Windows {code}.");
    }
    static void Acquire(IOutput output,IntPtr window,CancellationToken cancel)
    {
        // Keep retries on the worker thread. Never retry a partially completed write.
        for(int attempt=0;;attempt++){
            cancel.ThrowIfCancellationRequested();
            if(output.Open(window))return;
            if(attempt==11)throw Refused(window==0?Unverified:"Буфер Windows занят или недоступен. Повторите попытку через секунду.");
            cancel.WaitHandle.WaitOne(Math.Min(100,15*(attempt+1)));
        }
    }
    internal static Task<uint> WriteAsync(IOutput output,IntPtr window,Fragment? item,bool plain,
        bool paste=false,CancellationToken cancel=default)
    {
        if(window==0)throw new ArgumentException(nameof(window));
        // Include time spent waiting for a worker in the check for a newer copy.
        var before=output.Sequence;
        return Task.Run(()=>Write(output,before,window,item,plain,paste,cancel),cancel);
    }
    static uint Write(IOutput output,uint before,IntPtr window,Fragment? item,bool plain,bool paste,CancellationToken cancel)
    {
        var marker=Guid.NewGuid().ToByteArray();
        uint markerFormat=0;
        var blocks=new List<(uint Format,IntPtr Handle)>(8);
        void Prepare(uint format,byte[] data)
        {
            if(format==0)throw Refused("Windows не зарегистрировала формат данных.");
            cancel.ThrowIfCancellationRequested();
            var h=GlobalAlloc(0x42,(nuint)data.Length);
            if(h==0)throw new OutOfMemoryException();
            try{
                var p=GlobalLock(h);
                if(p==0)throw new OutOfMemoryException();
                try{Marshal.Copy(data,0,p,data.Length);}finally{GlobalUnlock(h);}
                blocks.Add((format,h));h=0;
            }finally{if(h!=0)GlobalFree(h);}
        }
        try{
            // Convert and allocate everything before clearing the previous clipboard.
            if(item!=null){
                markerFormat=RegisterClipboardFormat("Zametki.History.Paste.1");
                Prepare(markerFormat,marker);
                Prepare(RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing"),new byte[4]);
                var dib=!plain&&item.Image!=null?ToDib(item.Image):null;
                EmitFormats(item,plain,dib,Prepare);
                if(blocks.Count==2)throw new WriteFailure("В этом фрагменте нет данных для копирования.");
            }
            Acquire(output,window,cancel);
            bool closed;
            try{
                cancel.ThrowIfCancellationRequested();
                if(item is {Due:>0}&&item.Due<=Fragment.Now)throw new WriteFailure("Срок хранения уже истёк.");
                if(output.Sequence!=before)throw new WriteFailure(ChangedMessage);
                if(!output.Empty())throw Refused("Windows не разрешила очистить буфер.");
                for(int i=0;i<blocks.Count;i++){
                    var block=blocks[i];
                    if(!output.Put(block.Format,block.Handle))throw Refused("Windows не приняла все форматы. Повторите копирование.");
                    blocks[i]=default; // Windows owns this handle after SetClipboardData succeeds.
                }
            }finally{closed=output.Close();}
            if(!closed)throw Refused("Не удалось завершить операцию с буфером Windows.");
        }finally{
            foreach(var block in blocks)if(block.Handle!=0)GlobalFree(block.Handle);
        }
        if(item==null)return 1;
        if(output.Owner!=window)throw new WriteFailure(ChangedMessage);
        // Readers can lock the clipboard immediately after CloseClipboard. A completed
        // copy needs no readback. Only automatic paste needs a verified sequence.
        if(!paste)return 1;
        Acquire(output,0,cancel);
        uint sequence;
        try{
            if(output.Owner!=window||!output.HasMarker(markerFormat,marker))throw new WriteFailure(ChangedMessage);
            sequence=output.Sequence;
        }finally{
            if(!output.Close())throw Refused(Unverified);
        }
        if(sequence==0)throw new WriteFailure(Unverified);
        return sequence;
    }
}
