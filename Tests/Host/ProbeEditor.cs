// Visible only inside the private noninteractive station created by DesktopRun.
using System;
using System.IO;
using System.Text;
using System.Windows.Forms;
using System.Runtime.InteropServices;
class ProbeEditor{
    [DllImport("user32.dll")]static extern IntPtr GetProcessWindowStation();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool GetUserObjectInformation(IntPtr h,int id,StringBuilder name,int bytes,out int need);
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]static extern IntPtr GetThreadDesktop(uint id);
    [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mod,uint key);
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    [STAThread]static int Main(){
        string expected=Environment.GetEnvironmentVariable("ZAMETKI_TEST_STATION");
        var name=new StringBuilder(160);int len;
        bool sim=Environment.GetEnvironmentVariable("ZAMETKI_TEST_DESKTOP")!=null;
        if(sim){if(!GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()),2,name,320,out len)||!name.ToString().StartsWith("ZametkiChecks_")||name.ToString()!=Environment.GetEnvironmentVariable("ZAMETKI_TEST_DESKTOP"))return 2;}
        else if(expected==null||!expected.StartsWith("Service-0x")||!GetUserObjectInformation(GetProcessWindowStation(),2,name,320,out len)||name.ToString()!=expected)return 1;
        string home=Environment.GetEnvironmentVariable("ZAMETKI_TEST_HOME");
        var f=new Form{Text="Test editor"};var text=new TextBox{Multiline=true,Dock=DockStyle.Fill};
        f.Controls.Add(text);
        var timer=new Timer{Interval=45};
        int count=0;timer.Tick+=delegate{
            if(++count>950||File.Exists(Path.Combine(home,"done"))){f.Close();return;}
            string path=Path.Combine(home,"copy");
            if(File.Exists(path)){
                File.Delete(path);
                if(sim)File.WriteAllText(Path.Combine(home,"copied"),"test");else Clipboard.SetText("Проверка внешнего редактора");
            }
        };
        text.TextChanged+=delegate{if(text.Text=="Проверка внешнего редактора")File.WriteAllText(Path.Combine(home,"pasted"),"ok");};
        f.FormClosing+=delegate{if(sim)UnregisterHotKey(f.Handle,811);};
        f.Shown+=delegate{
            if(sim&&RegisterHotKey(f.Handle,811,0x4007,0x7A))File.WriteAllText(Path.Combine(home,"occupied"),"test");
            text.Focus();File.WriteAllText(Path.Combine(home,"peer"),f.Handle.ToInt64()+" "+text.Handle.ToInt64());timer.Start();};
        Application.Run(f);return 0;
    }
}