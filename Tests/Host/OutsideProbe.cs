using System;
using System.IO;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using System.Diagnostics;
using System.Runtime.InteropServices;
class OutsideProbe{
    [DllImport("user32.dll")]static extern IntPtr GetThreadDesktop(uint tid);
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool GetUserObjectInformation(IntPtr h,int i,StringBuilder name,int bytes,out int size);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr wp,IntPtr lp);
    [StructLayout(LayoutKind.Sequential)]struct Transfer{public IntPtr type;public int size;public IntPtr data;}
    class Editor:Form{
        internal TextBox Field;
        protected override void WndProc(ref Message m){
            if(m.Msg==0x4A){
                var t=(Transfer)Marshal.PtrToStructure(m.LParam,typeof(Transfer));
                if(t.size<=0||t.size>1000000)return;
                byte[] data=new byte[t.size];Marshal.Copy(t.data,data,0,t.size);
                if(t.type==(IntPtr)13){
                    Field.Text=Encoding.Unicode.GetString(data).TrimEnd('\0');
                    if(Field.Text!="Маршрут № 23")return;
                }else{
                    using(var stream=new MemoryStream(data))using(var bitmap=Image.FromStream(stream)){
                        if(bitmap.Width!=640||bitmap.Height!=390)return;
                        BackgroundImage=new Bitmap(bitmap);
                    }
                }
                m.Result=(IntPtr)1;return;
            }
            base.WndProc(ref m);
        }
    }
    [STAThread]static int Main(string[] args){
        string dir=Environment.GetEnvironmentVariable("ZAMETKI_TEST_HOME");
        var name=new StringBuilder(120);int size;
        if(!GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()),2,name,240,out size)||!name.ToString().StartsWith("ZametkiChecks_")||String.IsNullOrEmpty(dir))return 1;
        var box=new TextBox{Multiline=true,Dock=DockStyle.Fill,Text="1234567890",Font=new Font("Segoe UI",16)};
        var screen=Array.Find(Screen.AllScreens,s=>!s.Primary)??Screen.PrimaryScreen;
        var form=new Editor{Field=box,Text="Test window",TopMost=true,StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(screen.WorkingArea.Left+4,screen.WorkingArea.Top+10,300,175)};
        form.Controls.Add(box);
        int clicks=0;
        box.MouseDown+=delegate{clicks++;File.WriteAllText(Path.Combine(dir,"clicks"),clicks.ToString());};
        string start=Path.Combine(dir,"peer"),done=Path.Combine(dir,"done");
        Directory.CreateDirectory(dir);
        int n=0;
        var timer=new Timer{Interval=60};Process app=null;IntPtr main=IntPtr.Zero;
        form.Shown+=delegate{
            if(args.Length>0){
                if(Path.GetFileName(args[0])!="Zametki.exe")throw new InvalidOperationException();
                app=Process.Start(new ProcessStartInfo(args[0],"--repro"){UseShellExecute=false});
            }
            File.WriteAllText(start,form.Handle.ToInt64()+" "+box.Handle.ToInt64());
            timer.Start();
        };
        timer.Tick+=delegate{
            n++;
            if(n>1300||File.Exists(done)){form.Close();return;}
            if(app==null)return;
            app.Refresh();
            if(main==IntPtr.Zero){
                if(app.MainWindowHandle==IntPtr.Zero||app.MainWindowTitle!="Заметки")return;
                main=app.MainWindowHandle;n=0;
            }
            if(n==15){
                form.Activate();box.Focus();box.SelectionStart=9;
                SendMessage(box.Handle,0x201,(IntPtr)1,(IntPtr)0x0010000c);
                SendMessage(box.Handle,0x202,IntPtr.Zero,(IntPtr)0x0010000c);
            }
            if(n==24){
                File.WriteAllText(Path.Combine(dir,"before.txt"),"Version "+FileVersionInfo.GetVersionInfo(args[0]).FileVersion+" editor caret "+box.SelectionStart+" notes visible after external editor click "+IsWindowVisible(main));
                form.Close();
            }
        };
        try{Application.Run(form);}finally{if(app!=null&&!app.HasExited){app.Kill();app.WaitForExit();}}
        return 0;
    }
}