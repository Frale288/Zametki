namespace Zametki;

public partial class MainWindow
{
    // Register the mouse only while an opted-in window is visible. No keyboard input,
    // capture, suppression, re-posting or activation changes.
    [StructLayout(LayoutKind.Sequential)]
    struct Device { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Sequential)]
    struct InputHeader { public uint Type, Size; public IntPtr Device, Param; }
    [StructLayout(LayoutKind.Sequential)]
    struct MousePacket
    {
        public InputHeader Header;
        public ushort Motion, Padding, Buttons, Wheel;
        public uint State;
        public int X, Y;
        public uint Extra;
    }
    [DllImport("user32.dll",SetLastError=true)]
    static extern bool RegisterRawInputDevices(ref Device device,uint count,uint size);
    [DllImport("user32.dll")]
    static extern uint GetRawInputData(IntPtr handle,uint command,out MousePacket data,ref uint size,uint header);
    [DllImport("user32.dll")] static extern uint GetMessagePos();
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr w,uint flags);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr w);

    bool observingMouse, stopping;
    IInputElement? copyFocus;
    bool resumeNotes;

    internal void UpdateOutsideInput()
    {
        bool wanted=!stopping && ((pref.HideNotesOutside&&IsVisible) ||
            (pref.HideClipboardOutside&&clips?.Window?.IsVisible==true));
        if(wanted==observingMouse||hwnd==0)return;
        var d=new Device{Page=1,Usage=2,Flags=wanted?0x100u:1u,Target=wanted?hwnd:0};
        if(RegisterRawInputDevices(ref d,1,(uint)Marshal.SizeOf<Device>()))observingMouse=wanted;
        else if(wanted){
            Status.Text="Windows не разрешила отслеживание внешнего клика.";
            Notify(Status.Text);
        }
    }
    void OnMousePacket(IntPtr raw)
    {
        if(!observingMouse)return;
        uint size=(uint)Marshal.SizeOf<MousePacket>();
        if(GetRawInputData(raw,0x10000003,out var packet,ref size,(uint)Marshal.SizeOf<InputHeader>())!=(uint)Marshal.SizeOf<MousePacket>()||
            packet.Header.Type!=0||(packet.Buttons&0x155)==0)return;
        DispatchMouse(packet.Buttons,GetMessagePos());
    }
    void DispatchMouse(ushort flags,uint xy)
    {
        // GetMessagePos belongs to this down event. Keep signed coordinates for left/upper displays.
        if(observingMouse&&(flags&0x155)!=0)HandleMouseDown(new((short)xy,(short)(xy>>16)));
    }
    static bool OwnsHandle(IntPtr window)
    {
        Native.GetWindowThreadProcessId(window,out var pid);
        return pid==Environment.ProcessId;
    }
    void HandleMouseDown(System.Drawing.Point pt)
    {
        var hit=WindowFromPoint(pt);
        if(hit==0||OwnsHandle(hit)||OwnsHandle(GetAncestor(hit,3)))return;
        bool notes=pref.HideNotesOutside&&IsVisible;
        var board=pref.HideClipboardOutside&&clips?.Window is {IsVisible:true} w?w:null;
        if(!notes&&board==null)return;
        int generation=revealGeneration;
        var invocation=board?.Invocation;
        // Let Windows deliver the original click. Ignore a stale event after another hotkey.
        Dispatcher.BeginInvoke(DispatcherPriority.Background,()=>{
            if(stopping)return;
            if(board!=null&&pref.HideClipboardOutside&&board.Invocation==invocation&&board.IsVisible&&IsWindowEnabled(new WindowInteropHelper(board).Handle))
                board.SuspendToTray();
            if(notes&&pref.HideNotesOutside&&generation==revealGeneration&&IsVisible&&IsWindowEnabled(hwnd))
                Finish(true,restoreFocus:false);
        });
    }
    internal void HideForHistoryCopy()
    {
        // Copy is not a commit gesture. Keep a draft (and its insertion point), not a new pocket item.
        if(!IsVisible)return;
        Remember(); FlushDraft(); FlushEditor();
        copyFocus=FocusManager.GetFocusedElement(this);
        resumeNotes=true;
        Hide();SavePrefs();
    }
    bool ResumeNotesAfterCopy()
    {
        if(!resumeNotes)return false;
        resumeNotes=false;
        Place();Show();Place();Activate();Native.SetForegroundWindow(hwnd);
        if(copyFocus is UIElement {IsVisible:true,IsEnabled:true} control)Keyboard.Focus(control);
        else Keyboard.Focus(searching?Query:library?Editor:Quick);
        copyFocus=null;DoAction("reveal");
        return true;
    }
}