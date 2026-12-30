namespace Zametki;

internal static class ClipNative
{
    const string User="user32.dll";
    [DllImport(User)]internal static extern bool AddClipboardFormatListener(IntPtr window);
    [DllImport(User)]internal static extern bool RemoveClipboardFormatListener(IntPtr window);
    [DllImport(User)]internal static extern uint GetClipboardSequenceNumber();
    [DllImport(User)]static extern IntPtr GetClipboardOwner();
    [DllImport(User)]static extern bool OpenClipboard(IntPtr handle);
    [DllImport(User)]static extern bool CloseClipboard();
    [DllImport(User)]static extern bool EmptyClipboard();
    [DllImport(User)]static extern IntPtr GetClipboardData(uint id);
    [DllImport(User)]static extern IntPtr SetClipboardData(uint id,IntPtr data);
    [DllImport(User)]static extern bool IsClipboardFormatAvailable(uint id);
    [DllImport(User,CharSet=CharSet.Unicode)]static extern uint RegisterClipboardFormat(string name);
    [DllImport("kernel32.dll")]static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")]static extern IntPtr GlobalUnlock(IntPtr h);
    [DllImport("kernel32.dll")]static extern IntPtr GlobalAlloc(uint flags,nuint size);
    [DllImport("kernel32.dll")]static extern IntPtr GlobalFree(IntPtr h);
    [DllImport("kernel32.dll")]static extern nuint GlobalSize(IntPtr h);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern uint DragQueryFile(IntPtr h,uint i,StringBuilder? buffer,uint size);
    [DllImport(User)]static extern uint SendInput(uint count,INPUT[] input,int size);
    [DllImport(User)]static extern short GetAsyncKeyState(int vk);
    [DllImport(User)]static extern bool GetGUIThreadInfo(uint thread,ref GUI info);
    [StructLayout(LayoutKind.Sequential)]struct GUI{public int size,flags;public IntPtr active,focus,capture,menu,move,caret;public Native.Bounds rect;}
    [StructLayout(LayoutKind.Explicit,Size=40)]struct INPUT{
        [FieldOffset(0)]public int type;[FieldOffset(8)]public ushort key;[FieldOffset(12)]public uint flags;
    }
    internal record Target(IntPtr Window,uint Pid,uint Thread,IntPtr Focus)
    {
        public static Target Save(IntPtr w)
        {
            if(w==0)return new(0,0,0,0);
            uint t=Native.GetWindowThreadProcessId(w,out uint p);
            var gui=new GUI{size=Marshal.SizeOf<GUI>()};
            return new(w,p,t,t!=0&&GetGUIThreadInfo(t,ref gui)?gui.focus:0);
        }
        public bool Valid()=>Window!=0&&Thread!=0&&Native.IsWindow(Window)&&Native.GetWindowThreadProcessId(Window,out var p)==Thread&&p==Pid;
        public bool Return()
        {
            if(!Valid())return false;
            if(Pid==Environment.ProcessId)Native.SetActiveWindow(Window);
            return Native.SetForegroundWindow(Window)||Native.GetForegroundWindow()==Window;
        }
        public async Task<bool> Paste(uint sequence)
        {
            if(!Return())return false;
            bool Ready()=>Valid()&&Native.GetForegroundWindow()==Window&&Focus!=0&&Save(Window)==this&&GetClipboardSequenceNumber()==sequence;
            for(int i=0;i<20;i++){
                if(!Valid()||GetClipboardSequenceNumber()!=sequence)return false;
                if(Ready()&&!new[]{16,17,18,91,92,13}.Any(k=>GetAsyncKeyState(k)<0)){
                    INPUT Key(ushort key,bool up=false)=>new(){type=1,key=key,flags=up?2u:0u};
                    INPUT[] keys={Key(17),Key(86),Key(86,true),Key(17,true)};
                    return Ready()&&SendInput(4,keys,40)==4;
                }
                await Task.Delay(14);
            }
            return false;
        }
    }
    static string Source()
    {
        Native.GetWindowThreadProcessId(GetClipboardOwner(),out var pid);
        try{using var p=Process.GetProcessById((int)pid);return pid==0?"Неизвестно":p.ProcessName;}
        catch{return "Неизвестно";}
    }
    internal static bool Sensitive(Func<string,bool> has,Func<string,byte[]?> read)
    {
        if(new[]{"ExcludeClipboardContentFromMonitorProcessing","Clipboard Viewer Ignore","Clipboard History Ignore","DisableClipboardHistory","Password","KeePassXC","org.nspasteboard.ConcealedType","Zametki.History.Paste.1"}.Any(has))return true;
        foreach(var flag in new[]{"CanIncludeInClipboardHistory","CanUploadToCloudClipboard"})
            if(has(flag)&&(read(flag) is not {Length:>=4} d||BitConverter.ToUInt32(d)!=1))return true;
        return false;
    }
    static byte[]? Raw(uint id)
    {
        if(!IsClipboardFormatAvailable(id))return null;
        IntPtr h=GetClipboardData(id);
        if(h==0)return null;
        int n=checked((int)GlobalSize(h));if(n==0)return null;
        IntPtr ptr=GlobalLock(h);if(ptr==0)return null;
        try{var bytes=new byte[n];Marshal.Copy(ptr,bytes,0,n);return bytes;}finally{GlobalUnlock(h);}
    }
    static byte[]? Rich(string name)
    {
        var b=Raw(RegisterClipboardFormat(name));
        if(b==null)return null;
        int n=Array.IndexOf(b,(byte)0);return n<0?b:b[..n];
    }
    static byte[] Png(BitmapSource image)
    {
        using var s=new MemoryStream();var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));encoder.Save(s);return s.ToArray();
    }
    internal static BitmapSource Decode(byte[] source,int width=0)
    {
        using var stream=new MemoryStream(source);
        var b=new BitmapImage();b.BeginInit();b.CacheOption=BitmapCacheOption.OnLoad;
        b.StreamSource=stream;if(width>0)b.DecodePixelWidth=width;b.EndInit();b.Freeze();return b;
    }
    static byte[] FromDib(byte[] dib)
    {
        int header=BitConverter.ToInt32(dib),bits=BitConverter.ToUInt16(dib,14),colors=BitConverter.ToInt32(dib,32);
        if(header<40||header>dib.Length)throw new InvalidDataException();
        if(bits<=8&&colors==0)colors=1<<bits;
        int masks=header==40&&BitConverter.ToInt32(dib,16)==3?12:0;
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream);
        w.Write((ushort)0x4d42);w.Write(14+dib.Length);w.Write(0);w.Write(14+header+4*colors+masks);w.Write(dib);
        return Png(Decode(stream.ToArray()));
    }
    internal static byte[] ToDib(byte[] data)
    {
        var bmp=Decode(data);
        using var stream=new MemoryStream();var enc=new BmpBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));enc.Save(stream);return stream.ToArray()[14..];
    }
    internal static Fragment? Read(uint seq,ClipPrefs prefs)
    {
        for(int i=0;i<6;i++){
            if(GetClipboardSequenceNumber()!=seq)return null;
            if(!OpenClipboard(0)){Thread.Sleep(9*(i+1));continue;}
            var c=new Fragment();byte[]? dib=null;
            try{
                if(GetClipboardSequenceNumber()!=seq)return null;
                c.Source=Source();
                if(prefs.Excluded(c.Source)||Sensitive(n=>IsClipboardFormatAvailable(RegisterClipboardFormat(n)),n=>Raw(RegisterClipboardFormat(n))))return null;
                if(Raw(13) is {} unicode)c.Text=Encoding.Unicode.GetString(unicode).Split('\0')[0];
                c.Html=Rich("HTML Format");c.Rtf=Rich("Rich Text Format");
                if(IsClipboardFormatAvailable(15)&&GetClipboardData(15) is var h&&h!=0){
                    var paths=new List<string>();uint n=DragQueryFile(h,uint.MaxValue,null,0);
                    for(uint j=0;j<n;j++){uint size=DragQueryFile(h,j,null,0)+1;var s=new StringBuilder((int)size);DragQueryFile(h,j,s,size);paths.Add(s.ToString());}
                    if(paths.Count>0)c.Paths=paths.ToArray();
                }
                if(c.Paths==null){c.Image=Raw(RegisterClipboardFormat("PNG"));if(c.Image==null)dib=Raw(8);}
                if(GetClipboardSequenceNumber()!=seq)return null;
            }finally{CloseClipboard();}
            if(dib!=null)c.Image=FromDib(dib);
            if(c.Text==""&&c.Html!=null)c.Text=PlainHtml(c.Html);
            if(c.Text==""&&c.Rtf!=null)c.Text=ClipRtf.Text(c.Rtf);
            return c;
        }
        throw new IOException("Буфер занят другой программой.");
    }
    internal static string PlainHtml(byte[] html,bool markdown=false)
    {
        var s=Encoding.UTF8.GetString(html);
        int start=s.IndexOf("<!--StartFragment-->",StringComparison.OrdinalIgnoreCase);
        if(start>=0)s=s[(start+20)..];
        int end=s.IndexOf("<!--EndFragment-->",StringComparison.OrdinalIgnoreCase);
        if(end>=0)s=s[..end];
        s=Regex.Replace(s,@"(?is)<(script|style|head)\b.*?</\1>","");
        s=Regex.Replace(s,@"(?i)<(?:br\b[^>]*|/p|/tr|/div)>","\n");
        s=Regex.Replace(s,@"(?i)</t[dh]>","\t");
        if(markdown){
            s=Regex.Replace(s,@"(?i)</?(?:b|strong)\b[^>]*>","**");
            s=Regex.Replace(s,@"(?i)</?(?:i|em)\b[^>]*>","_");
            s=Regex.Replace(s,@"(?i)<li\b[^>]*>","- ");
            s=Regex.Replace(s,@"(?is)<a\s+[^>]*href=[""'](https?://[^""']+)[""'][^>]*>(.*?)</a>","[$2]($1)");
        }
        return System.Net.WebUtility.HtmlDecode(Regex.Replace(s,"<[^>]+>","")).Trim();
    }
    static void Set(uint fmt,byte[] b)
    {
        var h=GlobalAlloc(0x42,(nuint)b.Length);
        if(h==0)throw new OutOfMemoryException();
        try{
            var p=GlobalLock(h);if(p==0)throw new IOException();
            try{Marshal.Copy(b,0,p,b.Length);}finally{GlobalUnlock(h);}
            if(SetClipboardData(fmt,h)==0)throw new IOException();h=0;
        }finally{if(h!=0)GlobalFree(h);}
    }
    internal static void EmitFormats(Fragment c,bool plain,byte[]? dib,Action<uint,byte[]> put)
    {
        if(c.Plain!="")put(13,Encoding.Unicode.GetBytes(c.Plain+"\0"));
        if(!plain){
            if(c.Html!=null)put(RegisterClipboardFormat("HTML Format"),[..c.Html,0]);
            if(c.Rtf!=null)put(RegisterClipboardFormat("Rich Text Format"),[..c.Rtf,0]);
            if(dib!=null){put(RegisterClipboardFormat("PNG"),c.Image!);put(8,dib);}
            if(c.Paths!=null){
                byte[] head=new byte[20];head[0]=20;head[16]=1;
                put(15,[..head,..Encoding.Unicode.GetBytes(string.Join('\0',c.Paths)+"\0\0")]);
            }
        }
    }
    internal static uint Write(IntPtr h,Fragment? c,bool plain)
    {
        var marker=Guid.NewGuid().ToByteArray();
        uint markerFormat=RegisterClipboardFormat("Zametki.History.Paste.1");
        var dib=!plain&&c?.Image!=null?ToDib(c.Image):null;
        for(int i=0;i<6;i++){
            if(!OpenClipboard(h)){Thread.Sleep(10*(i+1));continue;}
            try{
                if(!EmptyClipboard())throw new IOException();
                if(c!=null){
                    Set(markerFormat,marker);
                    Set(RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing"),new byte[4]);
                    EmitFormats(c,plain,dib,Set);
                }
            }finally{CloseClipboard();}
            if(c==null)return 1;
            // Bind the paste to this write, even if a different owner copied immediately after close.
            for(int j=0;j<5;j++){
                if(!OpenClipboard(0)){Thread.Sleep(8);continue;}
                try{
                    if(GetClipboardOwner()!=h||Raw(markerFormat) is not {} saved||!saved.AsSpan().StartsWith(marker))return 0;
                    return GetClipboardSequenceNumber();
                }finally{CloseClipboard();}
            }
            return 0;
        }
        throw new IOException();
    }
}