namespace Zametki;

public partial class MainWindow
{
    // Only subscribed by the existing --smoke check in an explicit test profile.
    // No Windows clipboard reads/writes or input injection in this check.
    internal async void VerifyRelease(object? sender,EventArgs e)
    {
        ContentRendered-=VerifyRelease;
        var dir=Environment.GetEnvironmentVariable("ZAMETKI_TEST_HOME");
        if(dir==null)return;
        try{
            if(!IsVisible||!Quick.IsKeyboardFocused||Quick.Text!=""||db.Index.All().Length!=0||
               clips is not {Window:null,P.Asked:false,P.Enabled:false} s)return;
            void PressHeader()=>ClipsButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            PressHeader();
            if(s.Window is not {IsVisible:true} board||!board.Overlay.IsVisible||File.Exists(s.Store.FileName)
                ||!board.Leave(true)||!Quick.IsKeyboardFocused)return;

            var peer=Path.Combine(dir,"peer");
            for(int i=0;i<150&&!File.Exists(peer);i++)await Task.Delay(20);
            var h=(IntPtr)long.Parse(File.ReadAllText(peer).Split(' ')[1]);
            if(!Native.GetWindowRect(h,out var bounds))return;
            Native.GetWindowThreadProcessId(h,out uint pid);
            if(Process.GetProcessById((int)pid).ProcessName!="OutsideProbe")return;
            uint point=(ushort)(bounds.Left+8)|((uint)(ushort)(bounds.Top+10)<<16);
            pref.HideNotesOutside=true;UpdateOutsideInput();
            Quick.Text="Проверка выпуска";DispatchMouse(1,point);
            await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            await writes.Drain();
            if(IsVisible||db.Index.All().Count(x=>x.Body=="Проверка выпуска")!=1)return;
            Summon(false);Quick.Text="Черновик";
            s.P.Asked=true;
            int copied=0;
            s.TestOutput=(item,plain)=>item?.Text=="Тестовая запись"?(uint)++copied:0;
            await s.Work(d=>d.Add(new(){Text="Тестовая запись"},s.P,false));
            PressHeader();
            for(int i=0;i<150&&board.List.SelectedIndex<0;i++)await Task.Delay(20);
            if(board.List.SelectedIndex!=0||!s.P.HideAfterCopy)return;
            void Copy()=>board.Tools.Children.OfType<Button>().Single(b=>b.Tag as string=="cbCopy").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Copy();
            for(int i=0;i<150&&board.IsVisible;i++)await Task.Delay(20);
            if(IsVisible||board.IsVisible||copied!=1||Quick.Text!="Черновик")return;
            Summon(false);s.P.HideAfterCopy=false;PressHeader();
            await Task.Delay(180);
            Copy();
            for(int i=0;i<150&&copied<2;i++)await Task.Delay(20);
            if(!IsVisible||!board.IsVisible||copied!=2)return;
            pref.HideNotesOutside=false;pref.HideClipboardOutside=true;UpdateOutsideInput();
            DispatchMouse(1,point);
            await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            if(board.IsVisible||!IsVisible||Quick.Text!="Черновик")return;
            File.WriteAllText(Path.Combine(dir,"start.ok"),"Release: focus, consent, Raw Input registration, simulated mouse down over peer, one capture, explicit history copy on/off (memory), draft retained, independent clipboard hiding");
        }catch(Exception ex){File.WriteAllText(Path.Combine(dir,"smoke-error.log"),ex.GetType().Name);}
        finally{ExitApp();}
    }
}