using System;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Заметки")]
[assembly: AssemblyVersion("1.1.2.0")]
[assembly: AssemblyProduct("Заметки")]

internal static class Setup
{
    static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Zametki");
    static readonly string App=Path.Combine(Root,"Zametki.exe");
    static readonly string Remove=Path.Combine(Root,"Uninstall.exe");
    static readonly string Link=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"Заметки.lnk");
    const string Reg=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Zametki";
    static void CheckRunning()
    {
        foreach(var p in Process.GetProcessesByName("Zametki"))
            if(String.Equals(p.MainModule.FileName,App,StringComparison.OrdinalIgnoreCase))
                throw new IOException("Сначала выберите «Выход» в меню значка «Заметок» в трее.");
    }
    static bool Confirm(string title,string text)
    {
        return MessageBox.Show(text,title,MessageBoxButtons.YesNo,MessageBoxIcon.Question)==DialogResult.Yes;
    }
    static void Extract(string name,string path)
    {
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using(var output=File.Open(tmp,FileMode.CreateNew,FileAccess.Write)){
            if(input==null)throw new IOException("Неполный комплект установки.");
            if(name=="Payload"){
                using(var gz=new System.IO.Compression.GZipStream(input,System.IO.Compression.CompressionMode.Decompress))gz.CopyTo(output);
            }else input.CopyTo(output);
        }
        if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
    }
    [STAThread] static int Main(string[] args)
    {
        try {
            Application.EnableVisualStyles();
#if REMOVE
            if(args.Length==1 && args[0]=="--remove" && !String.Equals(Application.ExecutablePath,Remove,StringComparison.OrdinalIgnoreCase)){
                System.Threading.Thread.Sleep(900);
                CheckRunning();
                if(File.Exists(Link))File.Delete(Link);
                using(var run=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run",true)){
                    if(run!=null && (run.GetValue("Zametki") as string)=="\""+App+"\" --tray")run.DeleteValue("Zametki",false);
                }
                Registry.CurrentUser.DeleteSubKeyTree(Reg,false);
                if(File.Exists(App))File.Delete(App);
                File.Delete(Path.Combine(Root,"Notices.txt"));
                if(File.Exists(Remove))File.Delete(Remove);
                if(Directory.Exists(Root)&&Directory.GetFileSystemEntries(Root).Length==0)Directory.Delete(Root);
                MessageBox.Show("Приложение удалено. Библиотека сохранена в %LOCALAPPDATA%\\Zametki.","Заметки");
                return 0;
            }
            if(!Confirm("Удаление «Заметок»","Удалить программу? Библиотека и копии останутся на компьютере."))return 0;
            CheckRunning();
            string temp=Path.Combine(Path.GetTempPath(),"Zametki-Remove-"+Guid.NewGuid().ToString("N")+".exe");
            File.Copy(Application.ExecutablePath,temp);
            Process.Start(temp,"--remove");
#else
            if(args.Length==1 && args[0]=="--verify"){
                using(var payload=Assembly.GetExecutingAssembly().GetManifestResourceStream("Payload"))
                using(var uninstaller=Assembly.GetExecutingAssembly().GetManifestResourceStream("Uninstaller")){
                    if(payload==null||payload.Length<10000000||uninstaller==null||uninstaller.Length<4096)return 1;
                    using(var gz=new System.IO.Compression.GZipStream(payload,System.IO.Compression.CompressionMode.Decompress))
                    using(var sha=System.Security.Cryptography.SHA256.Create())
                    using(var appStream=File.OpenRead(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath),"Zametki.exe"))){
                        return BitConverter.ToString(sha.ComputeHash(gz))==BitConverter.ToString(sha.ComputeHash(appStream))?0:1;
                    }
                }
            }
            if(!Environment.Is64BitOperatingSystem)throw new PlatformNotSupportedException("Требуется 64-разрядная Windows.");
            if(!Confirm("Установка «Заметок»","Установить «Заметки» для текущего пользователя и добавить ярлык в меню «Пуск»?\n\n"+Root+"\n\nСуществующая библиотека сохранится."))return 0;
            CheckRunning();
            Directory.CreateDirectory(Root);
            Extract("Payload",App);
            Extract("Uninstaller",Remove);
            Extract("Notices",Path.Combine(Root,"Notices.txt"));
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic shortcut=shell.CreateShortcut(Link);
            shortcut.TargetPath=App;shortcut.WorkingDirectory=Root;shortcut.IconLocation=App+",0";shortcut.Save();
            using(var key=Registry.CurrentUser.CreateSubKey(Reg)){
                key.SetValue("DisplayName","Заметки");
                key.SetValue("DisplayVersion","1.1.2");
                key.SetValue("DisplayIcon",App);
                key.SetValue("InstallLocation",Root);
                key.SetValue("UninstallString","\""+Remove+"\"");
                key.SetValue("NoModify",1);key.SetValue("NoRepair",1);
                key.SetValue("EstimatedSize",(int)(new FileInfo(App).Length/1024));
            }
            if(Confirm("Установка завершена","Открыть «Заметки» сейчас?"))Process.Start(App);
#endif
            return 0;
        }catch(Exception e){MessageBox.Show(e.Message,"Заметки",MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
    }
}
