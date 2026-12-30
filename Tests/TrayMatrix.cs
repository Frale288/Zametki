namespace Zametki;

public partial class MainWindow
{
    async Task MoreTrayChecks(ClipWindow w,Fragment[] samples,Action<bool,bool,bool> flags,Func<long?,Task> open,Func<Task> outside,Func<Action,Task> copy,Func<int> pasteCount,Func<int> copyCount,Func<bool> plain,Func<string,FrameworkElement,Task> shot)
    {
        var s=clips!;var both=new[]{false,true};int previousCount=db.Index.All().Length;
        Topmost=true;
        foreach(var notes in both)foreach(var clip in both){
            flags(notes,clip,true);
            if(w.IsVisible)w.Leave(false);Summon(false);
            Quick.Text="Проверка "+notes+" "+clip;string draftText=Quick.Text;
            await open(null);
            DispatchMouse(0,(uint)1);DispatchMouse(2,(uint)1);
            var pt=w.Search.PointToScreen(new Point(18,10));
            HandleMouseDown(new((int)pt.X,(int)pt.Y));
            await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            Expect(IsVisible&&w.IsVisible,"internal click and motion ignored "+notes+" "+clip);
            await outside();
            Expect(IsVisible!=notes&&w.IsVisible!=clip,"both windows outside "+notes+" "+clip);
            if(w.IsVisible)w.Leave(false);
            if(!notes){Expect(Quick.Text==draftText,"disabled keeps draft");Finish(true,false);}
            await writes.Drain();await Task.Delay(75);
            Expect(db.Index.All().Count(x=>x.Body==draftText)==1&&db.Index.All().Length==++previousCount,"single capture with no duplicates");
        }
        flags(true,true,true);Summon(false);Quick.Text="Незавершённый ввод";Quick.Select(2,5);Fire(ClipsButton);await WaitBoard(w);w.SelectForTest(samples[0].Id);
        await copy(()=>w.TestAction("cbCopy"));await writes.Drain();
        Expect(!w.IsVisible&&!IsVisible&&db.Draft?.Body==Quick.Text&&db.Index.All().Length==previousCount,"history copy hides both and preserves pocket draft");
        Summon(false);await Frame();
        Expect(Quick.Text=="Незавершённый ввод"&&Quick.SelectionStart==2&&Quick.SelectionLength==5,"draft and selection restored");
        await outside();await outside();
        Expect(db.Index.All().Count(x=>x.Body=="Незавершённый ввод")==1,"second outside click cannot duplicate pocket");
        Summon(false);await outside();Expect(!IsVisible&&db.Index.All().Length==previousCount+1,"empty draft skipped");
        Summon(false);ChangeMode(true);await Frame();await outside();
        Expect(!IsVisible&&library,"full notes hides with topmost");
        Summon(false);flags(false,false,false);ChangeMode(true);await outside();
        Expect(IsVisible&&library,"full notes stays without option");ChangeMode(false);
        Fire(ClipsButton);await WaitBoard(w);
        w.SelectForTest(samples[0].Id);await copy(()=>w.TestAction("cbCopy"));
        Expect(IsVisible&&w.IsVisible,"copy off keeps both visible");
        w.TestKey(Key.Escape);await Frame();Expect(!w.IsVisible&&IsVisible,"Esc works with outside off");
        Finish(true,false);await writes.Drain();await Task.Delay(70);
        flags(false,true,true);await open(null);
        w.TestAction("cbMenu");await Frame();
        var menu=PresentationSource.CurrentSources.Cast<PresentationSource>().Select(x=>x.RootVisual).OfType<DependencyObject>().SelectMany(x=>ClipWindow.Descendants<ContextMenu>(x)).First(x=>x.IsOpen);
        var mp=menu.PointToScreen(new Point(10,10));HandleMouseDown(new((int)mp.X,(int)mp.Y));
        await Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        Expect(w.IsVisible&&menu.IsOpen,"context menu counts as internal");
        var cmd=menu.Items.OfType<MenuItem>().First(x=>x.Header.ToString()!.StartsWith("Копировать"));
        menu.IsOpen=false;await copy(()=>cmd.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
        Expect(!w.IsVisible,"context menu copy");
        await open(null);
        Expect(AssignKeys(new(){{"cbCopy","Ctrl+Shift+F7"}})=="","remap command");
        await copy(()=>w.CommandForTest("Ctrl+Shift+F7",Key.F7));Expect(!w.IsVisible,"remapped command hides");
        AssignKeys(new(){{"cbCopy","Ctrl+Enter"}});
        await open(null);
        s.P.Enabled=true;var previous=copyCount();
        await s.Record(new(){Text="Скопировано извне",Source="notepad"},s.P);await WaitBoard(w);
        Expect(w.IsVisible&&copyCount()==previous,"external event leaves window open");
        s.P.Enabled=false;
        foreach(bool afterCopy in both)foreach(bool afterPaste in both)foreach(bool text in both){
            flags(false,true,afterCopy);s.P.Hide=afterPaste;
            await open(null);
            int p=pasteCount(),n=copyCount();
            w.CommandForTest(text?"Shift+Enter":"Enter",Key.Enter);
            await WaitUntil(()=>pasteCount()==p+1,"paste to origin");await Task.Delay(100);
            Expect(w.IsVisible!=afterPaste&&!IsVisible&&plain()==text&&pasteCount()==p+1&&copyCount()==n+1,$"copy={afterCopy} paste={afterPaste} plain={text} exactly once");
        }
        flags(true,false,false);s.P.Hide=true;s.Save();SavePrefs();
    }
}