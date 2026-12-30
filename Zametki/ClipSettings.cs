namespace Zametki;

internal partial class ClipWindow
{
    static TextBox Input(string value,bool multi=false)
    {
        var b=new TextBox{Text=value,AcceptsReturn=multi,TextWrapping=multi?TextWrapping.Wrap:TextWrapping.NoWrap,VerticalContentAlignment=multi?VerticalAlignment.Top:VerticalAlignment.Center,VerticalScrollBarVisibility=multi?ScrollBarVisibility.Auto:ScrollBarVisibility.Hidden,MinHeight=multi?90:32,Margin=new(0,3,0,3)};
        b.SetResourceReference(StyleProperty,"Field");return b;
    }
    static CheckBox Check(string label,bool value)=>new(){Content=Text(label),IsChecked=value,Margin=new(0,7,0,7)};
    static void Field(Panel panel,string label,FrameworkElement input)
    {
        var row=new DockPanel{Margin=new(0,4,0,4)};
        var t=Text(label);t.Width=164;t.Margin=new(0,0,7,0);row.Children.Add(t);row.Children.Add(input);panel.Children.Add(row);
    }
    static ComboBox Pick<T>(IEnumerable<T> choices,T current)
    {
        var c=new ComboBox{ItemsSource=choices.ToArray(),SelectedItem=current,MinHeight=32,Padding=new(6)};return c;
    }
    static long Number(TextBox field,bool zero=false)
    {
        if(zero&&field.Text.Trim()=="")return 0;
        if(!long.TryParse(field.Text,out long n)||n<(zero?0:1))throw new FormatException();return n;
    }
    static void Info(Panel p,string msg)
    {
        var t=Text(msg,13,"Mute");t.Margin=new(0,7,0,10);p.Children.Add(t);
    }
    StackPanel Form(string title,string name,out WrapPanel buttons,Action? previous=null)
    {
        var root=new DockPanel{Margin=new(22,16,16,14),MaxWidth=750};
        var h=Text(title,19);h.FontWeight=FontWeights.SemiBold;h.Margin=new(0,0,0,14);DockPanel.SetDock(h,Dock.Top);root.Children.Add(h);
        buttons=new WrapPanel{Margin=new(0,12,0,0)};DockPanel.SetDock(buttons,Dock.Bottom);root.Children.Add(buttons);
        buttons.Children.Add(ButtonOf("Назад",Back));
        var panel=new StackPanel{Margin=new(0,0,12,0)};
        root.Children.Add(new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Visible});
        Layer(name,root,previous);return panel;
    }
    void SortMenu(FrameworkElement el)
    {
        void Sort(string name){View.Sort=name;View.Reverse=name is not ("Алфавит" or "Тип" or "Источник" or "Вручную");Reload();service.Save();}
        var choices=Fragment.Sorts.Select(x=>((View.Sort==x?"✓  ":"")+x,(Action)(()=>Sort(x)))).ToList();
        choices.Add((View.Reverse?"↑  По возрастанию":"↓  По убыванию",()=>{View.Reverse=!View.Reverse;Reload();service.Save();}));
        Menu(el,choices);
    }
    void Filters()
    {
        var panel=Form("Фильтры","filters",out var row);
        var type=Pick(Fragment.Types.Prepend("Все"),View.Kind);
        TextBox Value(long n)=>Input(n==0?"":n.ToString());
        var days=Value(View.Days);var min=Value(View.Min);var max=Value(View.Max);var source=Input(View.Source);var tag=Input(View.Tag);var star=Check("Только избранное",View.Favorite);
        Field(panel,"Тип",type);Field(panel,"Последние дни",days);
        var presets=new WrapPanel();foreach(int d in new[]{1,7,30,90})presets.Children.Add(ButtonOf(d+" дн.",()=>days.Text=d.ToString()));panel.Children.Add(presets);
        Field(panel,"Источник",source);Field(panel,"Тег",tag);Field(panel,"От, байт",min);Field(panel,"До, байт",max);panel.Children.Add(star);
        row.Children.Add(ButtonOf("Сбросить",()=>{P.Views[section]=new(){Sort=View.Sort,Reverse=View.Reverse};Back();}));
        row.Children.Add(ButtonOf("Применить",()=>{
            try{
                var v=View with{Kind=(string)type.SelectedItem,Days=checked((int)Number(days,true)),Min=Number(min,true),Max=Number(max,true),Source=source.Text.Trim(),Tag=tag.Text.Trim(),Favorite=star.IsChecked==true};
                if(v.Max>0&&v.Min>v.Max||v.Days>90000000)throw new FormatException();
                P.Views[section]=v;service.Save();Back();
            }catch{Message("Проверьте период и границы размера.");}
        },true));
    }
    void PauseMenu(FrameworkElement el)
    {
        var choices=new List<(string,Action)>();
        void Pause(long until){P.Enabled=true;P.Pause=until;service.Save();UpdateKeys();service.Wake();}
        if(!P.Recording(Fragment.Now))choices.Add((P.Enabled?"Возобновить":"Включить историю",()=>Pause(0)));
        else{
            foreach(int min in new[]{5,15,30})choices.Add(("Пауза на "+min+" минут",()=>Pause(Fragment.Now+60000*min)));
            choices.Add(("На другой срок…",()=>{
                var p=Form("Приостановить запись","pause",out var bar);
                var field=Duration(p,"Пауза",new(45,"минут"),false);
                bar.Children.Add(ButtonOf("Приостановить",()=>{try{var v=field()!;Pause(v.Value==0?long.MaxValue:v.Until(Fragment.Now));Back();}catch{Message("Укажите положительный срок.");}},true));
            }));
            choices.Add(("До возобновления",()=>Pause(long.MaxValue)));
            choices.Add(("Выключить запись",()=>{P.Enabled=false;service.Save();UpdateKeys();Reload();}));
        }
        choices.Add(("Приватный режим",()=>Execute("private")));
        Menu(el,choices);
    }
    Func<Lease?> Duration(StackPanel p,string name,Lease? current,bool inherit=true,bool fast=false)
    {
        var mode=Pick(inherit?new[]{"Наследовать","Бессрочно","Свой срок"}:new[]{"Бессрочно","Свой срок"},current==null?"Наследовать":current.Value==0?"Бессрочно":"Свой срок");
        var val=Input((current?.Value>0?current.Value:30).ToString());val.Width=65;val.Margin=new(6,0,5,0);
        var units=Pick(Lease.Units,current?.Unit??"дней");units.Width=116;
        var line=new WrapPanel();mode.Width=144;line.Children.Add(mode);line.Children.Add(val);line.Children.Add(units);
        Field(p,name,line);
        void Set(){val.IsEnabled=units.IsEnabled=(string)mode.SelectedItem=="Свой срок";val.Opacity=units.Opacity=val.IsEnabled?1:.42;}
        mode.SelectionChanged+=(_,_)=>Set();Set();
        if(fast){
            var bar=new WrapPanel{Margin=new(0,3,0,8)};
            foreach(int n in new[]{0,1,7,30,90}){
                var b=ButtonOf(n==0?"1 час":n==1?"Сутки":n+" дн.",()=>{mode.SelectedItem="Свой срок";val.Text=Math.Max(1,n).ToString();units.SelectedItem=n==0?"часов":"дней";});
                b.SetResourceReference(ForegroundProperty,"Accent");bar.Children.Add(b);
            }
            p.Children.Add(bar);
        }
        return ()=>mode.SelectedItem switch{"Наследовать"=>null,"Бессрочно"=>new(),_=>new(Number(val),(string)units.SelectedItem)};
    }
    void PersonalTerm()
    {
        var panel=Form("Хранение фрагмента","term",out var bar);
        Info(panel,Current?.Reason??"");
        var field=Duration(panel,"Личный срок",Current?.Own,true,true);
        Info(panel,"Срок отсчитывается от последнего копирования. Бессрочный фрагмент защищён от автоматической очистки.");
        bar.Children.Add(ButtonOf("Сохранить",async ()=>{
            try{
                var ids=await Selection();var term=field();
                var (result,stamp)=await service.Run(d=>(d.Change(ids,P.Policy,x=>x.Own=term,forecast:true),d.Revision));
                if(!panel.IsVisible||!Confirm($"Изменить срок для {ids.Length} записей? Под удаление попадёт {result.Count:N0} записей, объём содержимого — {Fragment.Size(result.Bytes)}."))return;
                if(!await service.Run(d=>{if(d.Revision!=stamp)return false;d.Change(ids,P.Policy,x=>x.Own=term);return true;})){
                    Message("История изменилась. Рассчитайте срок ещё раз.");return;
                }
                if(result.Count>0)Purge();Back();service.Wake();
            }catch(FormatException){Message("Укажите положительное число.");}catch(Exception ex){service.Fail(ex);}
        },true));
    }
    static readonly string[] pages={"Основные","История","Хранение","Сортировка","Дубликаты","Форматы","Горячие клавиши","Внешний вид","Автоматизация","Исключения","Приватность","Резервные копии","Статистика"};
    internal void Settings(string page="Основные")
    {
        if(service.Locked||P.Private)return;
        Notes.EndCapture();
        var outer=new DockPanel();
        var left=new DockPanel{Width=Math.Clamp(ActualWidth*.25,180,212),Background=(Brush)FindResource("Pane")};
        var backButton=ButtonOf("‹   К истории",Back);backButton.Margin=new(10,8,10,8);DockPanel.SetDock(backButton,Dock.Bottom);left.Children.Add(backButton);
        var filter=Input("");filter.Margin=new(10,10,10,6);filter.ToolTip="Поиск по настройкам";
        var holder=new Grid();holder.Children.Add(filter);
        var label=Text("Искать настройку",13,"Mute");label.Margin=new(19,3,0,0);label.IsHitTestVisible=false;holder.Children.Add(label);
        DockPanel.SetDock(holder,Dock.Top);left.Children.Add(holder);
        var nav=new StackPanel{Margin=new(8,3,0,0)};
        left.Children.Add(new ScrollViewer{Content=nav,VerticalScrollBarVisibility=ScrollBarVisibility.Visible});outer.Children.Add(left);
        var right=new DockPanel{Margin=new(25,18,14,14)};outer.Children.Add(right);
        Layer("settings",outer);
        var buttons=new Dictionary<string,Button>();
        void Select(string name){
            Notes.EndCapture();Message("");right.Children.Clear();
            foreach(var (n,b) in buttons){b.SetResourceReference(BackgroundProperty,n==name?"Active":"TransparentFill");b.SetResourceReference(ForegroundProperty,n==name?"Accent":"Ink");}
            var head=Text(name,21);head.Margin=new(0,0,0,12);head.FontWeight=FontWeights.SemiBold;DockPanel.SetDock(head,Dock.Top);right.Children.Add(head);
            var actions=new WrapPanel{Margin=new(0,10,0,0)};DockPanel.SetDock(actions,Dock.Bottom);right.Children.Add(actions);
            var content=new StackPanel{Margin=new(0,0,12,0)};
            right.Children.Add(new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Visible,HorizontalScrollBarVisibility=ActualWidth<700?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled});
            SettingsBody(name,content,actions);
        }
        foreach(string name in pages){
            var b=ButtonOf(name,()=>Select(name));b.HorizontalContentAlignment=HorizontalAlignment.Left;b.Margin=new(0,1,0,1);buttons[name]=b;nav.Children.Add(b);
        }
        string[] words={"положение курсор запуск окно режим копирование копирования скрывать трей вставки","очистить запись","сроки размер лимит защита время","порядок направление","повтор копии","типы фото текст","комбинации вставка вызов","тема цвет прозрачность","правила пропуск","приложения пароли","hello блокировка","бэкап восстановление","объём память"};
        filter.TextChanged+=(_,_)=>{
            label.Visibility=filter.Text==""?Visible:Hidden;
            for(int i=0;i<pages.Length;i++)buttons[pages[i]].Visibility=(pages[i]+" "+words[i]).Contains(filter.Text,StringComparison.CurrentCultureIgnoreCase)?Visible:Collapsed;
        };
        Select(page);
    }
    void SettingsBody(string page,StackPanel p,WrapPanel actions)
    {
        var temp=P.ClonePrefs();var changed=new List<Action>();
        void Toggle(string name,bool value,Action<bool> apply){
            var box=Check(name,value);p.Children.Add(box);changed.Add(()=>apply(box.IsChecked==true));
        }
        void Choice<T>(string name,IEnumerable<T> values,T value,Action<T> apply){
            var combo=Pick(values,value);Field(p,name,combo);changed.Add(()=>apply((T)combo.SelectedItem));
        }
        void Amount(string label,long initial,Action<long> save){
            var val=Input(initial.ToString());Field(p,label,val);changed.Add(()=>save(Number(val,true)));
        }
        Dictionary<string,Button>? keys=null;
        switch(page){
          case "Основные":
            Choice("Режим",new[]{"Компактный","Расширенный"},P.Expanded?"Расширенный":"Компактный",v=>temp.Expanded=v=="Расширенный");
            Toggle("Открывать около курсора",P.Cursor,v=>temp.Cursor=v);
            Toggle("Сворачивать приложение в трей после копирования из истории",P.HideAfterCopy,v=>temp.HideAfterCopy=v);
            Toggle("Скрывать после вставки",P.Hide,v=>temp.Hide=v);
            Toggle("Держать окно поверх остальных",P.Top,v=>temp.Top=v);
            Toggle("Восстанавливать раздел и запрос",P.Remember,v=>temp.Remember=v);
            Info(p,"По умолчанию поиск пуст, окно открывается в центре рабочего экрана. Фильтры хранятся отдельно для каждого раздела.");break;
          case "История":
            Toggle("Записывать новые копирования",P.Enabled,v=>{temp.Enabled=v;if(!v||!P.Enabled)temp.Pause=0;});
            Info(p,"Запись работает только пока запущены «Заметки». Для паузы нажмите на индикатор в шапке. При отключении накопленные фрагменты остаются.");
            p.Children.Add(Heading("Удалить из истории приложения"));
            var days=Input("7");Field(p,"За последние дни",days);
            var row=new WrapPanel();p.Children.Add(row);
            row.Children.Add(ButtonOf("Очистить период…",()=>{try{ClearHistory(checked(Fragment.Now-Number(days)*86400000L),false);}catch{Message("Проверьте период.");}}));
            row.Children.Add(ButtonOf("Очистить корзину…",()=>ClearHistory(0,true)));row.Children.Add(ButtonOf("Удалить всю историю…",()=>ClearHistory(0,false)));
            p.Children.Add(Heading("Системный буфер Windows"));
            p.Children.Add(ButtonOf("Очистить текущее содержимое…",async ()=>{if(Confirm("Очистить только текущий буфер Windows? История приложения сохранится.")&&await service.Send(null,ClipTransfer.Clear,target))Message("Текущий буфер очищен.");}));break;
          case "Хранение":StorageOptions(p,actions);return;
          case "Сортировка":
            Info(p,"Раздел «"+section.TrimStart('@')+"». Для отдельного порядка откройте нужную коллекцию или раздел.");
            var view=temp.View(section);
            Choice("Сортировать по",Fragment.Sorts,view.Sort,v=>view.Sort=v);
            Toggle("По убыванию",view.Reverse,v=>view.Reverse=v);
            Info(p,"Для ручного порядка перетаскивайте строки или нажимайте "+KeyName("cbUp")+" и "+KeyName("cbDown")+".");break;
          case "Дубликаты":
            Choice("При повторе",new[]{"Поднимать наверх","Каждая копия","Только счётчик"},P.Duplicates,v=>temp.Duplicates=v);
            Info(p,"Сравниваются текст, пути, оформление и изображение. При объединении копирование обновляет срок, вставка его не меняет.");break;
          case "Форматы":
            foreach(var t in Fragment.Types.SkipLast(1))Toggle(t,!P.Off.Contains(t),on=>{temp.Off.Remove(t);if(!on)temp.Off.Add(t);});
            Amount("Лимит записи, байт",P.Single,v=>temp.Single=v);Info(p,"0 — без ограничения. В одной записи сохраняются доступные варианты текста, HTML, RTF и снимка. У файлов и папок сохраняются пути.");break;
          case "Горячие клавиши":keys=Notes.KeyPage(p,true);break;
          case "Внешний вид":
            Choice("Тема",new[]{"Как в заметках","Тёмная","Светлая"},P.Theme,v=>temp.Theme=v);
            Choice("Отступ строк",new[]{4,7,10,14},P.Gap,v=>temp.Gap=v);
            Choice("Миниатюры",new[]{26,34,44,56,70},P.Thumb,v=>temp.Thumb=v);
            Choice("Строки текста",new[]{1,2,3,4,5},P.Lines,v=>temp.Lines=v);
            Toggle("Показывать время",P.Time,v=>temp.Time=v);Toggle("Показывать источник",P.Source,v=>temp.Source=v);
            Toggle("Прозрачность",P.Glass,v=>temp.Glass=v);Toggle("Анимации",P.Motion,v=>temp.Motion=v);break;
          case "Исключения":
            Info(p,"Укажите имена процессов через запятую или по одному в строке. Можно с расширением .exe. Например, firefox.exe.");
            var skip=Input(P.Exceptions,true);p.Children.Add(skip);changed.Add(()=>temp.Exceptions=skip.Text);
            Info(p,"Копии из известных менеджеров паролей и данные с системной меткой запрета исключаются до записи. Текст без метки, особенно из браузера, может оказаться паролем.");break;
          case "Приватность":
            Info(p,"База, вложения и поисковый индекс зашифрованы SQLCipher. Ключ защищён Windows для текущей учётной записи. Windows Hello дополнительно блокирует доступ через интерфейс.");
            var hello=Check("Запрашивать Windows Hello при открытии",P.Hello);hello.IsEnabled=false;p.Children.Add(hello);
            var status=Text("Проверка доступности…",13,"Mute");p.Children.Add(status);
            async void Available(){hello.IsEnabled=await DeviceFeatures.CanVerify();status.Text=hello.IsEnabled?"Доступно на этом устройстве.":"Windows Hello недоступна. Требуется поддерживаемая Windows 11 и настроенный способ входа.";}
            Available();changed.Add(()=>temp.Hello=hello.IsChecked==true);
            p.Children.Add(Heading("Приватный режим"));
            Info(p,"Приостанавливает запись и скрывает фрагменты до выхода из режима.");
            p.Children.Add(ButtonOf("Включить приватный режим",()=>{P.Private=true;queue=[];service.Save();Gate();}));break;
          case "Автоматизация":Rules(p);return;
          case "Резервные копии":
            Toggle("Автоматически создавать отдельные копии",P.Backups,v=>temp.Backups=v);
            var path=Input(service.BackupFolder);path.IsReadOnly=true;p.Children.Add(path);
            p.Children.Add(ButtonOf("Выбрать папку…",()=>{var d=new OpenFolderDialog();if(d.ShowDialog(this)==true)path.Text=d.FolderName;}));changed.Add(()=>temp.Folder=path.Text);
            Amount("Интервал, часов",P.Hours,v=>temp.Hours=v is >0 and <=1000000?(int)v:throw new FormatException());
            Amount("Хранить, дней",P.KeepDays,v=>temp.KeepDays=checked((int)v));
            Info(p,"0 дней — бессрочно. Старые копии очищаются при создании следующей. Храните .zclip и .key вместе. Для восстановления нужен исходный профиль Windows с его ключами DPAPI. Без них на другом ПК история не откроется. Копии заметок не содержат историю буфера.");
            var tools=new WrapPanel();p.Children.Add(tools);
            tools.Children.Add(ButtonOf("Создать копию",async ()=>{
                var folder=path.Text;try{var saved=await service.Run(d=>d.Backup(folder,P,0));Message("Готово · "+saved);}catch(Exception e){service.Fail(e);}
            }));
            tools.Children.Add(ButtonOf("Восстановить…",RestoreHistory));break;
          case "Статистика":
            var info=Text("Подсчёт…",15);p.Children.Add(info);
            async void Stats(){
                try{info.Text=await service.Run(d=>d.Statistics())+"\nКеш миниатюр — "+Fragment.Size(thumbs.Values.Sum(b=>(long)b.PixelWidth*b.PixelHeight*4))+" (оценка)";}catch(Exception e){service.Fail(e);}
            }
            Stats();return;
        }
        actions.Children.Add(ButtonOf("Применить",async ()=>{
            try{
                foreach(var apply in changed)apply();
                if(keys!=null&&!Notes.CommitKeys(keys,this))return;
                if(temp.Hello!=P.Hello&&!await DeviceFeatures.Verify(handle)){Message("Windows Hello не подтвердила изменение.");return;}
                if(!temp.Remember)temp.LastQuery="";
                service.P=temp;service.Save();Theme();Back();service.Wake();
            }catch(Exception e)when(e is FormatException or OverflowException){Message("Проверьте числа и допустимый диапазон.");}
        },true));
        actions.Children.Add(ButtonOf("Отмена",Back));
    }

    void StorageOptions(StackPanel p,WrapPanel actions)
    {
        var policy=P.ClonePrefs().Policy;
        var def=Duration(p,"Срок хранения",policy.Default,false,true);
        Func<long> Limit(string name,long value,bool bytes){
            long scale=bytes?(value%1073741824==0?1073741824:value%1048576==0?1048576:1):1;
            var mode=Pick(new[]{"Без ограничений","Не более"},value==0?"Без ограничений":"Не более");mode.Width=161;
            var input=Input(value>0?(value/scale).ToString():bytes?"10":"100000");input.Width=99;input.Margin=new(6,0,6,0);
            var units=Pick(new[]{"Б","КБ","МБ","ГБ"},scale==1?"Б":scale==1048576?"МБ":"ГБ");units.Width=80;
            void Toggle(){input.IsEnabled=units.IsEnabled=mode.SelectedIndex==1;input.Opacity=units.Opacity=input.IsEnabled?1:.42;}
            mode.SelectionChanged+=(_,_)=>Toggle();Toggle();
            var row=new WrapPanel();row.Children.Add(mode);row.Children.Add(input);if(bytes)row.Children.Add(units);Field(p,name,row);
            return ()=>mode.SelectedIndex==0?0:checked(Number(input)*(bytes?1L<<(10*units.SelectedIndex):1));
        }
        var count=Limit("Число записей",policy.Count,false);var size=Limit("Объём истории",policy.Bytes,true);
        p.Children.Add(Heading("Защитить от автоматической очистки"));
        var protect=new WrapPanel();
        var pins=Check("Закреплённые",policy.Pins);var stars=Check("Избранное",policy.Stars);var albums=Check("В коллекциях",policy.Albums);
        foreach(var b in new[]{pins,stars,albums}){b.Margin=new(0,5,20,5);protect.Children.Add(b);}p.Children.Add(protect);
        p.Children.Add(Heading("Срок по типу"));
        var fields=Fragment.Types.ToDictionary(k=>k,k=>Duration(p,k,policy.ByType.GetValueOrDefault(k)));
        Info(p,"Личный срок важнее правила, типа и общего срока. Бессрочный выбор у записи защищает её от лимитов. В корзине сроки продолжают действовать. Резервные копии хранятся отдельно.");
        var choice=Pick(new[]{"Для всей истории","Только для новых записей"},"Для всей истории");choice.Width=225;
        actions.Children.Add(choice);
        var apply=ButtonOf("Рассчитать и применить",async ()=>{
            try{
                policy.Default=def()!;policy.Count=count();policy.Bytes=size();
                policy.Pins=pins.IsChecked==true;policy.Stars=stars.IsChecked==true;policy.Albums=albums.IsChecked==true;
                policy.ByType.Clear();foreach(var (kind,field) in fields)if(field() is {} term)policy.ByType[kind]=term;
                var only=choice.SelectedIndex==1;
                var (preview,stamp)=await service.Run(d=>(d.Policy(policy,true,only,P.Policy),d.Revision));
                if(!p.IsVisible||layer!="settings")return;
                if(!Confirm((only?"У старых записей сохранятся текущие сроки. ":"Применить ко всей истории? ")+
                    $"\nБудет безвозвратно удалено записей — {preview.Count:N0}.\nОбъём содержимого — {Fragment.Size(preview.Bytes)}. Файл базы может сохранить размер."+(preview.Blocked?"\nОстались защищённые записи сверх лимита.":"")))return;
                if(!await service.Run(d=>{if(stamp!=d.Revision)return false;d.Policy(policy,false,only,P.Policy);return true;})){
                    Message("История изменилась. Нажмите «Рассчитать и применить» ещё раз.");return;
                }
                P.Policy=policy;service.Save();Purge();Back();service.Wake();
            }catch(Exception e)when(e is FormatException or OverflowException){Message("Укажите положительные целые числа в пределах допустимого объёма.");}
            catch(Exception e){service.Fail(e);}
        },true);apply.Margin=new(8,0,0,0);actions.Children.Add(apply);
    }
    void Rules(StackPanel p)
    {
        Info(p,"Исключения и пропуск действуют первыми. Теги и коллекции объединяются. Срок задаёт верхнее подходящее правило со сроком.");
        p.Children.Add(ButtonOf("＋  Создать правило",()=>RuleEditor(new(),-1)));
        for(int i=0;i<P.Rules.Count;i++){
            int index=i;var rule=P.Rules[i];var row=new DockPanel{Margin=new(0,6,0,0)};
            void MoveRule(int distance){
                int j=index+distance;if(j<0||j>=P.Rules.Count)return;
                (P.Rules[index],P.Rules[j])=(P.Rules[j],P.Rules[index]);service.Save();Settings("Автоматизация");
            }
            foreach(var b in new[]{Icon("\uE74D","Удалить",()=>{if(Confirm("Удалить правило?")){P.Rules.RemoveAt(index);service.Save();Settings("Автоматизация");}}),Icon("\uE70D","Ниже",()=>MoveRule(1)),Icon("\uE70E","Выше",()=>MoveRule(-1))}){DockPanel.SetDock(b,Dock.Right);row.Children.Add(b);}
            var check=Check("",rule.Enabled);check.Click+=(_,_)=>{rule.Enabled=check.IsChecked==true;service.Save();};row.Children.Add(check);
            row.Children.Add(ButtonOf(rule.Name,()=>RuleEditor(rule with{},index)));p.Children.Add(row);
        }
        p.Children.Add(Heading("Примеры для настройки"));
        foreach(var ex in new[]{new ClipRule{Name="Помечать ссылки",Kind="Ссылки",Tag="Ссылки"},new(){Name="Добавлять код в коллекцию",Kind="Код",Album="Код"},new(){Name="Хранить снимки 30 дней",Kind="Фото",Term=new(30)},new(){Name="Пропускать изображения больше 20 МБ",Kind="Фото",Above=20*1048576,Skip=true}})
            p.Children.Add(ButtonOf(ex.Name,()=>RuleEditor(ex,-1)));
    }
    void RuleEditor(ClipRule r,int index)
    {
        var panel=Form("Правило","rule",out var row,()=>Settings("Автоматизация"));
        var name=Input(r.Name);Field(panel,"Название",name);
        panel.Children.Add(Heading("Если совпадают все условия"));
        var type=Pick(Fragment.Types.Prepend("Все"),r.Kind);Field(panel,"Тип",type);
        var source=Input(r.Source);Field(panel,"Источник содержит",source);
        var phrase=Input(r.Phrase);Field(panel,"В тексте есть",phrase);
        var bytes=Input(r.Above.ToString());Field(panel,"Больше, байт",bytes);
        panel.Children.Add(Heading("То"));
        var skip=Check("Пропустить запись",r.Skip);panel.Children.Add(skip);
        var tag=Input(r.Tag);var album=Input(r.Album);Field(panel,"Добавить тег",tag);Field(panel,"Коллекция",album);
        var time=Duration(panel,"Срок",r.Term);
        panel.Children.Add(Heading("Проверить без сохранения в историю"));
        var example=Input("Пример");var app=Input("notepad");var sampleKind=Pick(Fragment.Types,r.Kind=="Все"?"Текст":r.Kind);var volume=Input("250");
        Field(panel,"Текст",example);Field(panel,"Приложение",app);Field(panel,"Тип данных",sampleKind);Field(panel,"Размер, байт",volume);
        bool ReadRule(){
            try{
                r.Kind=(string)type.SelectedItem;r.Source=source.Text.Trim();r.Phrase=phrase.Text;r.Above=Number(bytes,true);
                r.Skip=skip.IsChecked==true;r.Tag=tag.Text.Trim();r.Album=album.Text.Trim();r.Term=time();r.Name=name.Text.Trim();return true;
            }catch{Message("Проверьте размер и срок.");return false;}
        }
        row.Children.Add(ButtonOf("Проверить",()=>{
            if(!ReadRule())return;
            try{
                var sample=new Fragment{Kind=(string)sampleKind.SelectedItem,Text=example.Text,Source=app.Text,Bytes=Number(volume,true)};
                Message(P.Excluded(sample.Source)?"Источник исключён":!r.Matches(sample)?"Условия не совпадают":r.Skip?"Будет пропущено":"Совпадение · "+string.Join("  ",r.Tag,r.Album,r.Term?.Caption));
            }catch{Message("Проверьте размер примера.");}
        }));
        row.Children.Add(ButtonOf("Сохранить",()=>{
            if(!ReadRule())return;
            if(r.Name==""){Message("Задайте название правила.");return;}
            if(index<0)P.Rules.Add(r);else P.Rules[index]=r;
            if(r.Album!=""&&!P.Albums.Contains(r.Album))P.Albums.Add(r.Album);
            service.Save();Message("");Back();
        },true));
    }
    async void ClearHistory(long since,bool trash)
    {
        try{
            var (n,stamp)=await service.Run(d=>(d.Scalar("SELECT count(*) FROM item WHERE last>=@p0"+(trash?" AND trash=1":""),since),d.Revision));
            if(!IsVisible||layer!="settings")return;
            if(!Confirm($"Безвозвратно удалить {n:N0} записей {(trash?"из корзины":since==0?"из всей истории, включая корзину и защищённые записи":"за период, включая защищённые записи")}? Резервные копии и системный буфер сохранятся."))return;
            if(!await service.Run(d=>{if(stamp!=d.Revision)return false;d.Clear(null,since,trash);return true;})){Message("История изменилась. Уточните количество и повторите очистку.");return;}
            queue=[];Purge();Message("Очистка завершена");
        }catch(Exception e){service.Fail(e);}
    }
    async void RestoreHistory()
    {
        var file=new OpenFileDialog{Filter="История буфера|*.zclip"};
        if(file.ShowDialog(this)!=true||!Confirm("Заменить историю буфера из копии? Текущая история будет сохранена отдельно. Просроченные записи будут пропущены."))return;
        try{
            var path=file.FileName;var folder=service.BackupFolder;
            P.Albums=await service.Run(d=>{d.Backup(folder,P,0);return d.Restore(path,P.Policy);});
            queue=[];Purge();section="История";service.Save();Back();service.Wake();Message("История восстановлена");
        }catch{Message("Копия не открыта. Проверьте файл .key рядом с .zclip и исходный профиль Windows.");}
    }
}