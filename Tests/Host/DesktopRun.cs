// Launch only this solution's isolated checks on an unseen Windows desktop.
// There is no SwitchDesktop call, interactive input, or fallback to Default.
using System;
using System.IO;
using System.Threading;
using System.Runtime.InteropServices;
using System.ComponentModel;

class DesktopRun
{
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct Startup {
        internal int cb;
        internal string reserved,desktop,title;
        internal int x,y,width,height,columns,lines,attr,flags;
        internal short show,size;
        internal IntPtr data,input,output,err;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Info {internal IntPtr process,thread; internal int pid,tid;}
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr CreateDesktop(string name,string device,IntPtr mode,uint flags,uint access,IntPtr sa);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desk);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateProcess(string app,string cmd,IntPtr procAttr,IntPtr threadAttr,bool inherit,uint flags,IntPtr env,string cwd,ref Startup si,out Info pi);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h,uint ms);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h,out int code);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h,uint code);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr CreateWindowStation(string name,uint flags,uint access,IntPtr security);
    [DllImport("user32.dll",SetLastError=true)]static extern bool SetProcessWindowStation(IntPtr station);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool GetUserObjectInformation(IntPtr h,int id,System.Text.StringBuilder n,int size,out int need);
    static int Main(string[] args)
    {
        if(args.Length<2||String.IsNullOrEmpty(Environment.GetEnvironmentVariable("ZAMETKI_TEST_HOME")))return 4;
        string path=Path.GetFullPath(args[0]);
        if(Path.GetFileName(path)!="Zametki.exe"&&Path.GetFileName(path)!="Zametki-Setup.exe")return 5;
        string name="ZametkiChecks_"+Guid.NewGuid().ToString("N");
        string station="WinSta0";
        if(args[1]=="--clip-native"){
            // CWF_CREATE_ONLY and a Windows-generated name. Never reuse an existing clipboard.
            IntPtr objectHandle=CreateWindowStation(null,1,0x37F,IntPtr.Zero);
            if(objectHandle==IntPtr.Zero||!SetProcessWindowStation(objectHandle)){Console.WriteLine("Station: "+(objectHandle==IntPtr.Zero?"create":"select")+" "+Marshal.GetLastWin32Error());return 31;}
            var assigned=new System.Text.StringBuilder(160);int length;
            if(!GetUserObjectInformation(objectHandle,2,assigned,320,out length)||!assigned.ToString().StartsWith("Service-0x"))return 33;
            station=assigned.ToString();
            Environment.SetEnvironmentVariable("ZAMETKI_TEST_STATION",station);
        }
        IntPtr desk=CreateDesktop(name,null,IntPtr.Zero,0,0x01ff,IntPtr.Zero);
        if(desk==IntPtr.Zero)throw new Win32Exception();
        IntPtr probe=IntPtr.Zero;
        try{
            var si=new Startup{cb=Marshal.SizeOf(typeof(Startup)),desktop=station+@"\"+name};
            if(args[1]=="--clip-native"||args[1]=="--clip-peer"||args[1]=="--clip-tray"||args[1]=="--smoke"){
                if(args[1]=="--clip-peer")Environment.SetEnvironmentVariable("ZAMETKI_TEST_DESKTOP",name);
                string peer=Path.Combine(Path.GetDirectoryName(typeof(DesktopRun).Assembly.Location),args[1]=="--clip-tray"||args[1]=="--smoke"?"OutsideProbe.exe":"ProbeEditor.exe");
                Info editor;
                if(!CreateProcess(peer,"\""+peer+"\"",IntPtr.Zero,IntPtr.Zero,false,0,IntPtr.Zero,Path.GetDirectoryName(peer),ref si,out editor))return 32;
                CloseHandle(editor.thread);probe=editor.process;
            }
            Info pi;
            bool smoke=args[1]=="--smoke";
            string cmd="\""+path+"\" "+args[1];
            if(args[1]=="--outside-before"){
                cmd="\"OutsideProbe.exe\" \""+path+"\"";
                path=Path.Combine(Path.GetDirectoryName(typeof(DesktopRun).Assembly.Location),"OutsideProbe.exe");
            }
            if(!CreateProcess(path,cmd,IntPtr.Zero,IntPtr.Zero,false,0,IntPtr.Zero,Path.GetDirectoryName(path),ref si,out pi))throw new Win32Exception();
            Console.WriteLine("Desktop {0}, pid {1}",name,pi.pid);
            try{
                if(WaitForSingleObject(pi.process,smoke?20000u:args[1].StartsWith("--clip")?1800000u:120000u)==258){
                    TerminateProcess(pi.process,9);return 9;
                }
                int code;GetExitCodeProcess(pi.process,out code);if(smoke&&code==0){
                    string proof=Path.Combine(Environment.GetEnvironmentVariable("ZAMETKI_TEST_HOME"),"start.ok");
                    if(!File.Exists(proof))return 7;
                    Console.WriteLine(File.ReadAllText(proof));
                }
                return code;
            }finally{
                CloseHandle(pi.thread); CloseHandle(pi.process);
            }
        }finally{
            // Release the probe's shortcut and executable before another run can start.
            try{
                if(probe!=IntPtr.Zero){
                    File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("ZAMETKI_TEST_HOME"),"done"),"ok");
                    if(WaitForSingleObject(probe,5000)!=0)throw new TimeoutException("Editor probe did not exit");
                }
            }finally{
                if(probe!=IntPtr.Zero)CloseHandle(probe);
                CloseDesktop(desk);
            }
        }
    }
}
