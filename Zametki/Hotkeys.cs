namespace Zametki;

internal static class Chords
{
    internal static string Caption(string chord) => Regex.Replace(chord,@"\bD([0-9])\b","$1").Replace("OemComma",",").Replace("Oem3","Ё").Replace("OemTilde","Ё").Replace("+"," + ").Replace("Space","Пробел").Replace("Escape","Esc");
    internal static string FieldText(string chord)=>chord==""?"Не назначено":Caption(chord);
    internal static string Read(KeyEventArgs e)
    {
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        return Format(key,Keyboard.Modifiers);
    }
    internal static string Format(Key key, ModifierKeys m) =>
        (m.HasFlag(ModifierKeys.Control)?"Ctrl+":"")+(m.HasFlag(ModifierKeys.Alt)?"Alt+":"")+
        (m.HasFlag(ModifierKeys.Shift)?"Shift+":"")+(m.HasFlag(ModifierKeys.Windows)?"Win+":"")+
        (key==Key.Enter?"Enter":key.ToString());
    internal static bool Valid(string s,bool global)
    {
        if(!Enum.TryParse<Key>(s.Split('+')[^1],out var k) || k is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System or Key.ImeProcessed or Key.DeadCharProcessed) return false;
        if(global && !s.Contains('+') && k is not (>=Key.F1 and <=Key.F24))return false;
        if(!s.Contains('+') && k is (>=Key.A and <=Key.Z) or (>=Key.D0 and <=Key.D9) or (>=Key.NumPad0 and <=Key.NumPad9))return false;
        return KeyInterop.VirtualKeyFromKey(k)>0;
    }
    internal static bool Register(IntPtr h,int id,string s)
    {
        if(!Valid(s,true))return false;
        uint m=0x4000;
        if(s.Contains("Alt+"))m|=1;
        if(s.Contains("Ctrl+"))m|=2;
        if(s.Contains("Shift+"))m|=4;
        if(s.Contains("Win+"))m|=8;
        return Native.RegisterHotKey(h,id,m,(uint)KeyInterop.VirtualKeyFromKey(Enum.Parse<Key>(s.Split('+')[^1])));
    }
}

public partial class MainWindow
{
    static readonly Dictionary<string,(string name,string keys)> ExtraKeys=new()
    {
        ["back"]=("Закрыть слой или сохранить и скрыть","Escape"),
        ["rowMenu"]=("Действия в списке","Shift+F10"),["rowCopy"]=("Скопировать строку","Ctrl+C"),
        ["formatB"]=("Жирный шрифт","Ctrl+B"),["formatI"]=("Курсив","Ctrl+I"),
        ["formatH"]=("Заголовок","Ctrl+H"),["formatL"]=("Список","Ctrl+L"),
        ["formatM"]=("Чек-лист","Ctrl+M"),["formatU"]=("Ссылка","Ctrl+U"),
        ["formatCode"]=("Блок кода",Chords.Format(Key.Oem3,ModifierKeys.Control))
    };
    static string FormatId(Key key)=>key==Key.Oem3?"formatCode":"format"+key;
    static readonly Dictionary<string,Key> FormatKeys=new[]{Key.B,Key.I,Key.L,Key.H,Key.Oem3,Key.M,Key.U}.ToDictionary(FormatId);
    internal static readonly Dictionary<string,(string name,string keys)> BoardKeys=new()
    {
        ["clipboard"]=("Открыть или скрыть буфер обмена","Ctrl+Alt+V"),
        ["cbPaste"]=("Вставить","Enter"),["cbPlain"]=("Вставить без оформления","Shift+Enter"),
        ["cbCopy"]=("Только скопировать","Ctrl+Enter"),["cbPreview"]=("Крупный просмотр","Space"),
        ["cbCopyAlt"]=("Копировать строку","Ctrl+C"),["cbCopyInsert"]=("Копировать строку (доп.)","Ctrl+Insert"),
        ["cbEdit"]=("Редактировать","F2"),["cbPin"]=("Закрепить запись","Ctrl+P"),
        ["cbFind"]=("Поиск","Ctrl+F"),["cbAll"]=("Выбрать всё","Ctrl+A"),
        ["cbDelete"]=("В корзину","Delete"),["cbBack"]=("Закрыть слой или окно","Escape"),
        ["cbUp"]=("Переместить выше","Alt+Up"),["cbDown"]=("Переместить ниже","Alt+Down"),
        ["cbNext"]=("Вставить следующий из очереди","Ctrl+Shift+Enter"),
        ["cbTop"]=("В начало списка","Ctrl+Home"),
        ["cbMenu"]=("Действия","Shift+F10"),["cbSettings"]=("Настройки буфера","Ctrl+OemComma")
    };
    static Dictionary<string,(string name,string keys)> AllKeys
    {
        get
        {
            if(allKeys!=null)return allKeys;
            for(int i=1;i<=9;i++)BoardKeys["cb"+i]=("Вставить строку "+i,"Ctrl+D"+i);
            return allKeys=Defaults.Concat(ExtraKeys).Concat(BoardKeys).ToDictionary();
        }
    }
    static Dictionary<string,(string name,string keys)>? allKeys;
    internal string BoardKey(string id)=>Keys(id);
    internal string BoardHint(string id)=>Hint(id);
    internal bool AppDark=>Dark;
    internal ClipService? clips;
    internal int clipId;
    int serialKey=20;
    string warning="";
    internal void Notify(string msg)
    {
        if(Environment.GetEnvironmentVariable("ZAMETKI_TEST_HOME")==null)
            tray.ShowBalloonTip(4500,"Заметки",msg,Forms.ToolTipIcon.Info);
    }
    void StartModules()
    {
        ClipsButton.PreviewMouseLeftButtonDown+=(_,_)=>clipOrigin=Keyboard.FocusedElement;
        clips=new ClipService(this,hwnd,db.Home);
        var notes=Keys("global");var board=Keys("clipboard");
        if(Chords.Register(hwnd,++serialKey,notes))hotId=serialKey;
        if(notes!=board && !LocalConflict(board) && Chords.Register(hwnd,++serialKey,board))clipId=serialKey;
        UpdateKeyHints();
        if(warning!=""){Status.Text=warning;Notify(warning);}
        IsVisibleChanged+=(_,_)=>UpdateOutsideInput();
        clips.Start();
    }
    void StopModules()
    {
        stopping=true;UpdateOutsideInput();
        foreach(var id in new[]{hotId,clipId})if(id!=0)Native.UnregisterHotKey(hwnd,id);
        clips?.Dispose();
    }
    bool LocalConflict(string s)=>AllKeys.Keys.Any(id=>id is not ("global" or "clipboard")&&Keys(id)==s);
    void UpdateKeyHints()
    {
        warning=hotId==0||clipId==0?"Недоступно сочетание "+(hotId==0?Hint("global"):Hint("clipboard"))+". Измените в настройках горячих клавиш.":"";
        ClipsButton.ToolTip=clipId==0?"Буфер обмена · назначьте свободное сочетание":"Буфер обмена · "+Hint("clipboard");
        tray.Text="Заметки · "+(hotId==0?"проверьте сочетание":Hint("global"));
        UpdateHints();UpdateToolbar();clips?.Window?.UpdateKeys();
    }
    IInputElement? clipOrigin;
    void OpenClipboardWindow(object s,RoutedEventArgs e)
    {
        if(clipOrigin is UIElement { IsVisible:true, IsEnabled:true } field)Keyboard.Focus(field);
        clipOrigin=null;
        clips?.Toggle(true);
    }
    internal IntPtr WndProc(IntPtr handle,int msg,IntPtr w,IntPtr l,ref bool handled)
    {
        if(msg==0xff)OnMousePacket(l);
        if(msg==0x31d)clips?.Changed();
        if(msg==0x218 && (int)w is 7 or 18)clips?.Wake();
        if(msg==0x312 && w!=0 && ((int)w==hotId || (int)w==clipId)){
            handled=true;
            if(capture!=null){ AcceptCapture(Keys((int)w==hotId?"global":"clipboard"));return 0; }
            if(Environment.TickCount64<ignoreHotUntil)return 0;
            if((int)w==hotId)Summon(true);else clips?.Toggle(false);
        }
        return IntPtr.Zero;
    }
    Button? capture;
    long ignoreHotUntil;
    internal bool Capturing=>capture!=null;
    internal void EndCapture()
    {
        if(capture is {} b){b.Content=Chords.FieldText((string)b.Tag);b.ToolTip=null;capture=null;}
    }
    void AcceptCapture(string chord)
    {
        if(capture==null)return;
        capture.Tag=chord;ignoreHotUntil=Environment.TickCount64+140; EndCapture();
    }
    internal Dictionary<string,Button> KeyPage(StackPanel panel,bool board)
    {
        var fields=new Dictionary<string,Button>();
        void Label(string title,bool error=false){
            var t=new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,Margin=new(0,12,0,9),TextWrapping=TextWrapping.Wrap};
            t.SetResourceReference(ForegroundProperty,error?"Warn":"Accent");panel.Children.Add(t);
        }
        if(warning!="")Label(warning,true);
        Label("Глобальные сочетания");
        void Field(string id)
        {
            bool global=id is "global" or "clipboard";
            var row=new DockPanel{Margin=new(0,3,0,3)};
            var b=fields[id]=new Button{Content=Chords.FieldText(Keys(id)),Tag=Keys(id),HorizontalContentAlignment=HorizontalAlignment.Center,MinWidth=114,Padding=new(4,5,4,5)};
            b.SetResourceReference(BackgroundProperty,"Chip");
            System.Windows.Automation.AutomationProperties.SetName(b,AllKeys[id].name);
            void Begin(){
                EndCapture();capture=b;b.Focus();b.Content="Нажмите сочетание клавиш…";b.ToolTip="Esc — отменить";
            }
            b.Click+=(_,_)=>Begin();
            b.LostKeyboardFocus+=(_,_)=>{if(capture==b)EndCapture();};
            b.PreviewKeyDown+=(_,e)=>{
                if(capture!=b)return;
                e.Handled=true;
                if(e.Key==Key.Escape){EndCapture();return;}
                var s=Chords.Read(e);
                if(Chords.Valid(s,global))AcceptCapture(s);
                else if(e.Key is >=Key.A and <=Key.Z or >=Key.D0 and <=Key.D9)b.Content="Добавьте Ctrl, Alt, Shift или Win";
            };
            void Set(string chord){EndCapture();b.Tag=chord;b.Content=Chords.FieldText(chord);}
            void Add(Button x){
                x.Padding=new(7,4,7,4);DockPanel.SetDock(x,Dock.Right);row.Children.Add(x);
                System.Windows.Automation.AutomationProperties.SetName(x,x.Content+" · "+AllKeys[id].name);
            }
            Add(Btn("Сбросить",()=>Set(AllKeys[id].keys),"Вернуть исходное сочетание"));
            if(!global){
                var remove=Btn("Убрать",()=>Set(""),"Оставить команду без сочетания");
                remove.SetBinding(IsEnabledProperty,new System.Windows.Data.Binding("Tag.Length"){Source=b});
                Add(remove);
            }
            Add(Btn("Изменить",Begin));
            var name=new TextBlock{Text=AllKeys[id].name,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,Margin=new(0,0,8,0)};
            name.Width=board?172:218;
            row.Children.Add(name);row.Children.Add(b);panel.Children.Add(row);
        }
        if(!board)Field("global");
        Field("clipboard");
        Label(board?"В списке буфера":"В окне заметок");
        foreach(var id in (board?BoardKeys.Keys.AsEnumerable():Defaults.Keys.Concat(ExtraKeys.Keys)).Where(k=>k is not ("global" or "clipboard")))Field(id);
        return fields;
    }
    internal bool CommitKeys(Dictionary<string,Button> fields,Window owner)
    {
        EndCapture();
        var result=AssignKeys(fields.ToDictionary(k=>k.Key,k=>(string)k.Value.Tag));
        if(result=="")return true;
        MessageBox.Show(owner,result,"Горячие клавиши",MessageBoxButton.OK,MessageBoxImage.Warning);
        return false;
    }
    internal string AssignKeys(Dictionary<string,string> updates)
    {
        var proposed=AllKeys.Keys.ToDictionary(k=>k,k=>updates.GetValueOrDefault(k,Keys(k)));
        foreach(var (id,s) in proposed){
            if(s==""){
                if(id is "global" or "clipboard")return "Для вызова заметок и буфера обмена нужны два сочетания.";
                continue;
            }
            if(!Chords.Valid(s,id is "global" or "clipboard"))return "Нажмите сочетание с модификатором или функциональную клавишу.";
            if(s is "Ctrl+V" or "Ctrl+Z" or "Ctrl+Y" or "Ctrl+X" or "Alt+F4" ||
                s=="Ctrl+C"&&id is not ("rowCopy" or "cbCopyAlt") || s=="Ctrl+Insert"&&id!="cbCopyInsert" || s=="Ctrl+A"&&id!="cbAll")
                return Chords.Caption(s)+" используется редактором или Windows.";
            foreach(var (other,t) in proposed)
                if(id!=other && s==t && (id is "global" or "clipboard" || BoardKeys.ContainsKey(id)==BoardKeys.ContainsKey(other)))
                    return Chords.Caption(s)+" уже назначено команде «"+AllKeys[other].name+"». Выберите другую комбинацию.";
        }
        var active=new Dictionary<string,int>();
        if(hotId!=0)active[Keys("global")]=hotId;
        if(clipId!=0)active[Keys("clipboard")]=clipId;
        var added=new List<int>();bool success=false;
        var prev=pref.Keys;
        try{
            foreach(var id in new[]{"global","clipboard"}){
                string s=proposed[id];
                if(active.ContainsKey(s))continue;
                if(!Chords.Register(hwnd,++serialKey,s)){
                    if(s==Keys(id)&&updates.Any(x=>x.Value!=Keys(x.Key))){active[s]=0;continue;}
                    return "Windows не зарегистрировала "+Chords.Caption(s)+". Сочетание занято или зарезервировано. Выберите другое.";
                }
                added.Add(serialKey);active[s]=serialKey;
            }
            pref.Keys=new(prev);foreach(var (key,value) in updates)pref.Keys[key]=value;
            pref.Save(SettingsPath);
            hotId=active[proposed["global"]];clipId=active[proposed["clipboard"]];
            foreach(int i in active.Values)if(i!=0&&i!=hotId&&i!=clipId)Native.UnregisterHotKey(hwnd,i);
            success=true;UpdateKeyHints();return "";
        }catch(IOException){return "Не удалось записать настройки. Проверьте доступ и свободное место.";}
        catch(UnauthorizedAccessException){return "Нет доступа к файлу настроек.";}
        finally{if(!success){pref.Keys=prev;foreach(int i in added)Native.UnregisterHotKey(hwnd,i);}}
    }
}
