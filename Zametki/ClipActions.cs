using System.Windows.Documents;
namespace Zametki;

internal partial class ClipWindow
{
    void Command(object sender,RoutedEventArgs e)
    {
        if(sender is not Button{Tag:string id} b)return;
        if(id=="dismiss"){Message("");service.Error="";return;}
        if(id=="close"){Leave(true);return;}
        if(layer=="gate")return;
        if(id=="top"){P.Top=!P.Top;Theme();service.Save();return;}
        if(layer!=""){if(id=="settings")Back();return;}
        switch(id){
            case "pause":PauseMenu(b);break;
            case "settings":Settings();break;
            case "wide":
                RememberSize();P.Expanded=!P.Expanded;Place();Layout();Appear();service.Save();Search.Focus();break;
            case "sort":SortMenu(b);break;
            case "filters":Filters();break;
            case "clear":Search.Clear();Search.Focus();break;
            case "cbTop":ToStart();break;
            case "reset":P.Views[section]=new(){Sort=View.Sort,Reverse=View.Reverse};Reload();break;
            case "queue":Batch(false,true);break;
            case "menu":Actions(b);break;
        }
    }
    void Menu(FrameworkElement el,IEnumerable<(string,Action)> entries)
    {
        var menu=new ContextMenu{PlacementTarget=el,Placement=PlacementMode.Bottom,MinWidth=203,MaxHeight=Math.Max(260,ActualHeight-28),Padding=new(4)};
        foreach(var key in Resources.Keys)menu.Resources[key]=Resources[key];
        menu.SetResourceReference(BackgroundProperty,"Paper");menu.SetResourceReference(ForegroundProperty,"Ink");
        foreach(var (s,action) in entries){
            if(s==""){menu.Items.Add(new Separator());continue;}
            var mi=new MenuItem{Header=s,Padding=new(9,5,11,5)};mi.Click+=(_,_)=>action();menu.Items.Add(mi);
        }
        menu.Opened+=(_,_)=>{
            if(!motion)return;
            var t=new ScaleTransform(.97,.97);menu.RenderTransform=t;
            Animate(t,ScaleTransform.ScaleXProperty,.97,1,150);Animate(t,ScaleTransform.ScaleYProperty,.97,1,150);
        };
        menu.IsOpen=true;
    }
    internal void RowMenu(Fragment c,FrameworkElement button){if(!List.SelectedItems.Contains(c))List.SelectedItem=c;Actions(button);}
    internal void OpenPreview(Fragment c){List.SelectedItem=c;Execute("cbPreview");}
    void Actions(FrameworkElement el)
    {
        var choices=new List<(string,Action)>();
        void Add(string name,string id)=>choices.Add((name+(id.StartsWith("cb")&&KeyName(id)!=""?"     "+KeyName(id):""),()=>Execute(id)));
        if(Current is {} c){
            bool many=all||List.SelectedItems.Count>1;
            if(!many){
                Add("Вставить","cbPaste");Add("Без оформления","cbPlain");Add("Копировать","cbCopy");
                Add("Просмотреть","cbPreview");Add("Изменить","cbEdit");Add("Изменить перед вставкой…","modify");
                if(c.Asset!=""){Add("Сохранить PNG…","image");Add("Распознать текст","ocr");if(c.Ocr!="")Add("Скопировать распознанное","copyOcr");}
            }else{Add("Копировать выбранное","cbCopy");Add("Объединить или вставить по одному…","batch");}
            Add(c.Pin?"Открепить":"Закрепить","cbPin");Add(c.Star?"Из избранного":"В избранное","star");
            Add("Коллекции и теги…","albums");Add(many?"Срок для выбранных…":"Срок для этой записи…","term");
            Add(many?"Объединить в заметку…":"Создать заметку","note");Add("Добавить в существующую заметку…","append");Add("Отправить в быстрый карман","pocket");
            Add(c.Trash?"Восстановить":"В корзину","cbDelete");if(c.Trash)Add("Удалить навсегда…","purge");
        }
        Add("Новый шаблон…","template");
        if(Side.ActualWidth<10)choices.Add(("Разделы и коллекции…",()=>Menu(MoreButton,routes.Keys.Select(k=>(k.TrimStart('@'),(Action)(()=>Go(k)))).Append(("Настроить коллекции…",()=>Collections(false))))));
        Add("Приватный режим","private");Menu(el,choices);
    }
    async Task<long[]> Selection()
    {
        if(!all)return List.SelectedItems.Cast<Fragment>().Select(c=>c.Id).ToArray();
        var v=View with {};var q=Search.Text;var where=section;
        return await service.Run(d=>{var ids=new List<long>();d.Search(q,where,v,0,-1,default,ids);return ids.ToArray();});
    }
    async Task<Fragment[]> Retrieve(long[] ids)=>await service.Run(d=>ids.Select(id=>d.Get(id)??throw new InvalidDataException()).ToArray());
    bool Confirm(string msg,bool final=false)
    {
#if QA
        if(TestConfirm!=null)return TestConfirm(msg,final);
#endif
        return MessageBox.Show(this,msg,final?"Подтвердите удаление":"Буфер обмена",MessageBoxButton.YesNo,
            final?MessageBoxImage.Warning:MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    }
    async void Execute(string id)
    {
        if(busy||copyBusy||reviewing||P.Private||service.Locked)return;
        if(id=="cbMenu"){Actions(MoreButton);return;}
        if(id=="cbTop"){ToStart();return;}
        if(id=="cbFind"){Search.Focus();Search.SelectAll();return;}
        if(id=="cbSettings"){Settings();return;}
        if(id=="cbAll"){List.SelectAll();all=true;UpdateKeys();return;}
        if(id=="template"){Edit(new(){Kind="Шаблоны",Source="Заметки"},false);return;}
        if(id=="private"){P.Private=true;service.Save();queue=[];Gate();return;}
        if(id=="cbNext"){NextInQueue();return;}
        if(id.Length==3&&int.TryParse(id[2..],out int number)){
            if(loading||number<1||number>items.Count)return;
            List.SelectedItem=items[number-1];id="cbPaste";
        }
        if(loading||Current is not {} c){
            if(id=="cbCopy")Message("Выберите запись для копирования.");return;
        }
        if(id=="albums"){Collections(true);return;}
        if(id=="batch"||(id is "note" or "append" or "pocket")&&(all||List.SelectedItems.Count>1)){Batch(id=="note",false,id);return;}
        if(id=="term"){PersonalTerm();return;}
        busy=true;
        try{
            var invocation=Invocation;
            var ids=await Selection();if(invocation!=Invocation||!IsVisible||layer is not ("" or "preview"))return;
            if(id=="cbCopy"){
                var parts=await Retrieve(ids);
                if(IsVisible&&Invocation==invocation)await CopyParts(parts,"\r\n");
                return;
            }
            if(id is "cbDelete" or "cbPin" or "star" or "purge"){
                if(id=="cbDelete"&&ids.Length>1&&!Confirm((c.Trash?"Восстановить":"Отправить в корзину")+" выбранные записи ("+ids.Length+")?"))return;
                if(id=="purge"){
                    if(!ConfirmRemoval("Удалить выбранные записи из корзины? Копии и системный буфер сохранятся.",ids.Length))return;
                    await service.Work(d=>d.Clear(ids));Purge();
                }else{
                    void Change(Fragment x){if(id=="cbPin")x.Pin=!c.Pin;else if(id=="star")x.Star=!c.Star;else x.Trash=!c.Trash;}
                    if(id=="cbPin"&&c.Pin||id=="star"&&c.Star){
                        if(!await ReviewCleanup(List,"Снять защиту и применить сроки хранения?",
                            (d,preview,ok)=>d.Change(ids,P.Policy,Change,forecast:preview,approved:ok),true))return;
                    }else await service.Work(d=>d.Change(ids,P.Policy,Change));
                }
                all=false;Reload(true);service.Wake();return;
            }
            if(id is "cbUp" or "cbDown"){
                int dest=List.SelectedIndex+(id=="cbUp"?-1:1);
                if(dest>=0&&dest<items.Count)await Move(c,items[dest],dest<List.SelectedIndex);return;
            }
            var item=await service.Run(d=>d.Get(c.Id));
            if(invocation!=Invocation||!IsVisible||P.Private||service.Locked)return;
            if(item==null){Reload();return;}
            switch(id){
                case "cbPreview":Preview(item);break;
                case "cbEdit":case "modify":Edit(item,id=="modify");break;
                case "cbPaste":case "cbPlain":await service.Send(item,id=="cbPlain"?ClipTransfer.PasteText:ClipTransfer.Paste,target);break;
                case "image":
                    var save=new SaveFileDialog{Filter="PNG|*.png",FileName="Снимок.png"};
                    if(save.ShowDialog(this)==true)await File.WriteAllBytesAsync(save.FileName,item.Image!);break;
                case "ocr":
                    Message("Распознавание на устройстве…");
                    var ocr=await Task.Run(()=>DeviceFeatures.Ocr(item.Image!));
                    if(ocr==null){Message("Нет языкового компонента OCR. Добавьте распознавание текста в языковых параметрах Windows или сохраните изображение.");break;}
                    if(ocr==""){Message("На изображении не удалось найти текст.");break;}
                    await service.Work(d=>d.Change([item.Id],P.Policy,x=>x.Ocr=ocr));if(layer=="preview")Back();Message("Текст распознан. В действиях доступно копирование результата.");Reload(true);break;
                case "copyOcr":await service.Send(new(){Text=item.Ocr,Due=item.Due},ClipTransfer.CopyText,target);break;
                case "note":case "append":case "pocket":Transfer([item],id);break;
            }
        }catch(Exception e){service.Fail(e);}finally{busy=false;}
    }
    async Task Move(Fragment c,Fragment dest,bool earlier)
    {
        if(View.Sort!="Вручную"){Message("Выберите сортировку «Вручную», чтобы менять порядок.");return;}
        await service.Work(d=>d.Reorder(c.Id,dest.Id,earlier!=View.Reverse));Reload(true);
    }
    void DragOrder()
    {
        Point at=new();Fragment? moving=null;
        List.PreviewMouseLeftButtonDown+=(_,e)=>{at=e.GetPosition(List);moving=Row(e.OriginalSource)?.DataContext as Fragment;};
        List.PreviewMouseMove+=(_,e)=>{
            if(moving==null||View.Sort!="Вручную"||e.LeftButton!=MouseButtonState.Pressed||(e.GetPosition(List)-at).Length<9)return;
            var c=moving;moving=null;DragDrop.DoDragDrop(List,new DataObject("Zametki.Fragment.Order",c.Id.ToString()),DragDropEffects.Move);
        };
        List.AllowDrop=true;List.DragOver+=(_,e)=>{e.Handled=true;e.Effects=e.Data.GetDataPresent("Zametki.Fragment.Order",false)?DragDropEffects.Move:DragDropEffects.None;};
        List.Drop+=async (_,e)=>{
            e.Handled=true;
            if(View.Sort=="Вручную"&&e.Data.GetData("Zametki.Fragment.Order",false) is string s&&long.TryParse(s,out long id)&&items.FirstOrDefault(x=>x.Id==id) is {} c&&Row(e.OriginalSource) is {DataContext:Fragment dst} li&&dst!=c)
                try{await Move(c,dst,e.GetPosition(li).Y<li.ActualHeight/2);}catch(Exception ex){service.Fail(ex);}
        };
    }
    void RenderDetails()
    {
        Details.Children.Clear();Tools.Visibility=Current==null?Hidden:Visible;
        foreach(var b in Tools.Children.OfType<Button>()){
            if(b.Tag==null)continue;
            bool selected=b.Tag as string=="star"?Current?.Star==true:b.Tag as string=="cbPin"&&Current?.Pin==true;
            b.SetResourceReference(ForegroundProperty,selected?"Accent":"Mute");
            if(b.Tag as string=="star")b.Content=selected?"\uE735":"\uE734";
            if(b.Tag as string=="cbPin")b.Content=selected?"\uE840":"\uE718";
            if(b.Tag as string=="cbDelete"){b.ToolTip=Current?.Trash==true?"Восстановить":"В корзину";b.Content=Current?.Trash==true?"\uE7A7":"\uE74D";}
            if(b.Tag as string=="star")b.ToolTip=selected?"Из избранного":"В избранное";
            if(b.Tag as string=="cbPin")b.ToolTip=selected?"Открепить":"Закрепить";
        }
        if(!large||Current is not {} c)return;
        Scroller(Inspector)?.ScrollToHome();
        FillDetails(Details,c,false);
    }
    void Preview(Fragment c)
    {
        var panel=Form("Предпросмотр","preview",out var row);
        row.Children.Add(ButtonOf("Копировать",()=>Execute("cbCopy")));
        row.Children.Add(ButtonOf("Вставить",()=>Execute("cbPaste"),true));
        row.Children.Add(ButtonOf("Изменить",()=>Execute("cbEdit")));
        FillDetails(panel,c,true);Overlay.Focusable=true;Overlay.Focus();
    }
    async void FillDetails(StackPanel panel,Fragment c,bool full)
    {
        var snap=version;
        try{
            var head=Text(c.Title!=""?c.Title:c.Kind=="Фото"?"Изображение":c.Kind,19);
            head.FontWeight=FontWeights.SemiBold;head.Margin=new(0,5,0,12);panel.Children.Add(head);
            if(c.Asset!=""){
                var photo=new Image{MaxHeight=full?900:285,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Left,Cursor=Cursors.Hand};
                panel.Children.Add(photo);photo.MouseLeftButtonUp+=(_,_)=>{if(!full)OpenPreview(c);};
                var data=await service.Run(d=>ClipNative.Decode(c.Image??d.Photo(c.Asset)!,full?0:780));
                if(snap!=version||!IsVisible||!panel.Children.Contains(photo))return;
                photo.Source=data;
                var actions=new WrapPanel();
                actions.Children.Add(ButtonOf("Распознать",()=>Execute("ocr")));actions.Children.Add(ButtonOf("Сохранить PNG",()=>Execute("image")));
                if(c.Ocr!="")actions.Children.Add(ButtonOf("Копировать текст",()=>Execute("copyOcr")));
                panel.Children.Add(actions);
            }
            if(Fragment.ColorValue(c.Text,out var color)){
                panel.Children.Add(new Border{Background=new SolidColorBrush(color),Height=100,CornerRadius=new(8),Margin=new(0,0,0,8)});
                panel.Children.Add(Text($"#{color.R:X2}{color.G:X2}{color.B:X2}     RGB({color.R}, {color.G}, {color.B})",15,"Accent"));
            }
            if(c.Ocr!=""&&c.Text!=""){panel.Children.Add(Heading("Распознанный текст"));panel.Children.Add(Text(c.Ocr));}
            if(c.Kind=="Таблицы"){
                var grid=new Grid();
                int y=0;
                foreach(var line in c.Text.Split('\n').Take(full?500:15)){
                    grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
                    int x=0;
                    foreach(var part in line.TrimEnd('\r').Split('\t').Take(60)){
                        if(x==grid.ColumnDefinitions.Count)grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                        var cell=new Border{Child=Text(part,14,y==0?"Accent":"Ink"),Padding=new(8,6,8,6),BorderThickness=new(0,0,1,1)};
                        cell.SetResourceReference(Border.BorderBrushProperty,"Line");Grid.SetRow(cell,y);Grid.SetColumn(cell,x++);grid.Children.Add(cell);
                    }y++;
                }
                panel.Children.Add(new ScrollViewer{Content=grid,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled});
            }
            if(c.Kind=="Код"){
                var code=Text("");code.FontFamily=new("Cascadia Mono, Consolas");
                int prev=0;string src=c.Text[..Math.Min(c.Text.Length,12000)];
                foreach(Match m in Regex.Matches(src,@"(?m)//[^\r\n]*|""[^""\n]*""|\b(var|class|let|def|public|int|return|if|else|const|function|true|false|import|[0-9]+)\b")){
                    code.Inlines.Add(src[prev..m.Index]);code.Inlines.Add(new Run(m.Value){Foreground=(Brush)FindResource(m.Value.StartsWith("//")?"Mute":"Accent")});prev=m.Index+m.Length;
                }
                code.Inlines.Add(src[prev..]);panel.Children.Add(code);
            }
            if(c.Plain!=""&&(full||c.Kind is not ("Таблицы" or "Код")||Search.Text!="")){
                var box=Input(c.Plain,true);EnableHistorySelection(box);box.IsReadOnly=true;box.IsInactiveSelectionHighlightEnabled=true;box.MaxHeight=full?500:230;box.MinHeight=44;
                box.FontSize=15;box.BorderThickness=new(0);panel.Children.Add(box);
                int pos=-1;
                foreach(var term in ClipStore.Terms(Search.Text).SelectMany(t=>new[]{t,ClipStore.Flip(t)})){
                    pos=Fragment.Norm(box.Text).IndexOf(term,StringComparison.Ordinal);if(pos<0)continue;
                    box.Select(pos,term.Length);
                    box.Loaded+=(_,_)=>{int line=box.GetLineIndexFromCharacterIndex(box.SelectionStart);if(line>=0)box.ScrollToLine(Math.Max(0,line-1));};break;
                }
            }
            if(c.Paths!=null){
                var missing=await Task.Run(()=>c.Paths.Where(x=>x.StartsWith(@"\\")||!File.Exists(x)&&!Directory.Exists(x)).ToList());
                if(snap!=version||!panel.Children.Contains(head))return;
                if(missing.Count>0)panel.Children.Add(Text("Недоступны или требуют сетевого доступа\n"+string.Join("\n",missing),13,"Warn"));
            }
            if(c.Comment!="")panel.Children.Add(Text(c.Comment,14,"Mute"));
            if(c.Tags!="")panel.Children.Add(Text("#"+c.Tags,13,"Accent"));
            if(c.Groups.Count>0)panel.Children.Add(Text(string.Join(" · ",c.Groups),13,"Accent"));
            panel.Children.Add(new Border{Height=1,Margin=new(0,17,0,10),Background=(Brush)FindResource("Line")});
            void Prop(string key,string value){
                var r=new DockPanel{Margin=new(0,5,0,5)};var t=Text(key,13,"Mute");t.Width=132;r.Children.Add(t);r.Children.Add(Text(value,13));panel.Children.Add(r);
            }
            Prop("Источник",c.Source);Prop("Тип и размер",c.Kind+"  ·  "+Fragment.Size(c.Bytes));Prop("Впервые",Fragment.Date(c.First).ToString("g"));Prop("Скопировано",Fragment.Date(c.Last).ToString("g"));Prop("Копий / вставок",c.Copies+" / "+c.Uses);
            Prop("Хранение",c.Reason);if(c.Frozen)panel.Children.Add(Text("Сохранены прежние условия",12,"Mute"));
        }catch{if(panel.IsVisible)panel.Children.Add(Text("Не удалось открыть представление",13,"Warn"));}
    }

    void Edit(Fragment c,bool temp)
    {
        var panel=Form(temp?"Изменить перед вставкой":c.Id==0?"Новый шаблон":"Редактировать","edit",out var row);
        var title=Input(c.Title);var comment=Input(c.Comment);var tags=Input(c.Tags);var body=Input(c.Plain,true);body.MinHeight=140;body.MaxHeight=255;
        transformBody=body;
        foreach(var field in new[]{body,title,comment,tags})EnableHistorySelection(field);
        if(!temp)Field(panel,"Название",title);
        var actions=new WrapPanel();
        actions.Children.Add(ButtonOf("АБВ",()=>body.Text=body.Text.ToUpperInvariant()));
        actions.Children.Add(ButtonOf("абв",()=>body.Text=body.Text.ToLowerInvariant()));
        actions.Children.Add(ButtonOf("Убрать лишние пробелы",()=>body.Text=Regex.Replace(body.Text.Trim(),@"[ \t]+"," ")));
        if(c.Paths==null||temp){panel.Children.Add(actions);panel.Children.Add(body);}
        if(!temp){Field(panel,"Комментарий",comment);Field(panel,"Теги",tags);}
        if(c.Html!=null||c.Rtf!=null)panel.Children.Add(Text("Изменённый текст сохранится без оформления.",13,"Mute"));
        if(temp||c.Paths==null)row.Children.Add(ButtonOf("Копировать",()=>CopyTextFromHistory(body.SelectionLength>0?body.SelectedText:body.Text)));
        var original=body.Text;
        bool dirty()=>body.Text!=original||title.Text!=c.Title||tags.Text!=c.Tags||comment.Text!=c.Comment;
        leaveCheck=()=>!dirty()||Confirm("Закрыть без сохранения изменений?");
        row.Children.Add(ButtonOf(temp?"Вставить":"Сохранить",async ()=>{
            var input=body.Text;
            if(string.IsNullOrWhiteSpace(input)&&(temp||c.Image==null)){Message("Введите текст.");return;}
            var name=title.Text;var t=tags.Text;var memo=comment.Text;
            try{
                if(temp){leaveCheck=null;await service.Send(new(){Text=input,Id=c.Id},ClipTransfer.PasteText,target);return;}
                if(c.Id==0)await service.Run(d=>d.Add(new(){Kind="Шаблоны",Source="Заметки",Text=input,Title=name,Tags=t,Comment=memo},P,false));
                else if(!await ReviewCleanup(panel,"Сохранить правку и применить условия хранения?",(d,preview,ok)=>d.Change([c.Id],P.Policy,x=>{
                    x.Title=name;x.Tags=t;x.Comment=memo;
                    if(input!=original){x.Text=input;x.Html=x.Rtf=null;}
                },true,preview,ok),true))return;
                leaveCheck=null;Back();if(c.Id==0)Go("Шаблоны");
            }catch(Exception e){service.Fail(e);}
        },true));
        body.Focus();
    }
    void Collections(bool adding)
    {
        var panel=Form("Коллекции и теги","collections",out var bar);
        var name=Input("");Field(panel,"Новая коллекция",name);
        var checks=new Dictionary<string,CheckBox>();
        void Add(string group){
            var row=new DockPanel();var check=Check(group,adding&&Current?.Groups.Contains(group)==true);
            checks[group]=check;
            void Update(bool delete){
                var value=Input(group);
                var p=Form(delete?"Удалить коллекцию":"Название коллекции","collections",out var actions);
                if(delete)p.Children.Add(Text("После удаления коллекции к её записям применятся сроки и лимиты истории."));else p.Children.Add(value);
                actions.Children.Add(ButtonOf(delete?"Удалить":"Сохранить",async ()=>{
                    var to=delete?"":value.Text.Trim();
                    if(!delete&&(to==""||P.Albums.Contains(to)))return;
                    try{
                        if(!await ReviewCleanup(p,"Изменить коллекцию и применить условия хранения?",
                            (d,preview,ok)=>d.Album(group,to,P.Policy,preview,ok),true))return;
                        P.Albums.Remove(group);if(to!="")P.Albums.Add(to);
                        foreach(var rule in P.Rules.Where(r=>r.Album==group))rule.Album=to;
                        if(P.Views.Remove("@"+group,out var v)&&to!="")P.Views["@"+to]=v;
                        if(section=="@"+group)section=to!=""?"@"+to:"История";
                        service.Save();Back();service.Wake();
                    }catch(Exception e){service.Fail(e);}
                },true));
            }
            foreach(var b in new[]{Icon("\uE74D","Удалить",()=>Update(true)),Icon("\uE70F","Переименовать",()=>Update(false))}){DockPanel.SetDock(b,Dock.Right);row.Children.Add(b);}
            row.Children.Add(adding?check:ButtonOf(group,()=>{Back();Go("@"+group);}));panel.Children.Add(row);
        }
        foreach(var n in P.Albums)Add(n);
        var tags=Input("");if(adding)Field(panel,"Добавить теги",tags);
        bar.Children.Add(ButtonOf(adding?"Применить":"Создать",async ()=>{
            var n=name.Text.Trim();
            try{
                if(adding){
                    var ids=await Selection();var add=checks.Where(k=>k.Value.IsChecked==true).Select(k=>k.Key).ToList();
                    if(n!="")add.Add(n);
                    var t=tags.Text;
                    if(!await ReviewCleanup(panel,"Изменить коллекции и применить условия хранения?",
                        (d,preview,ok)=>d.Change(ids,P.Policy,x=>{x.Tags=Fragment.Join(x.Tags,t);x.Groups=ids.Length>1?x.Groups.Union(add).ToList():add.Distinct().ToList();},forecast:preview,approved:ok),true))return;
                }
                if(n!=""&&!P.Albums.Contains(n))P.Albums.Add(n);
                service.Save();Back();service.Wake();
            }catch(Exception e){service.Fail(e);}
        },true));
    }
    async void Batch(bool note,bool queued,string action="batch")
    {
        try{
            var ids=queued?queue:await Selection();
            var parts=await Retrieve(ids);
            if(!IsVisible||parts.Length==0)return;
            var panel=Form(queued?"Очередь вставки":"Порядок фрагментов","queue",out var bar);
            var sep=Input(@"\n\n");Field(panel,"Разделитель",sep);
            var list=new ListBox{Height=216,DisplayMemberPath="Label",ItemsSource=parts,SelectedIndex=0};
            panel.Children.Add(list);
            var moves=new WrapPanel();panel.Children.Add(moves);
            void Swap(int delta){
                int i=list.SelectedIndex,j=i+delta;if(i<0||j<0||j>=parts.Length)return;
                (parts[i],parts[j])=(parts[j],parts[i]);list.Items.Refresh();list.SelectedIndex=j;
            }
            moves.Children.Add(ButtonOf("↑ Выше",()=>Swap(-1)));moves.Children.Add(ButtonOf("↓ Ниже",()=>Swap(1)));
            string Separator()=>sep.Text.Replace(@"\n","\r\n").Replace(@"\t","\t");
            async Task CopyCombined(){
                if(copyBusy||busy)return;
                copyBusy=true;
                try{await CopyParts(parts,Separator());}
                catch(Exception ex){service.Fail(ex);}
                finally{copyBusy=false;}
            }
            copyBatch=CopyCombined;
            moves.Children.Add(ButtonOf("Копировать",()=>_=CopyCombined()));
            if(queued)bar.Children.Add(ButtonOf("Отменить очередь",()=>{queue=[];Back();}));
            if(action=="batch"){
                if(!queued){
                    bar.Children.Add(ButtonOf("Объединить текст",async ()=>{
                        try{
                            var joined=string.Join(Separator(),parts.Select(c=>c.Plain));
                            if(joined==""){Message("Выберите фрагменты с текстом.");return;}
                            await service.Run(d=>d.Add(new(){Text=joined,Source="Заметки"},P,false));Back();Go("История");
                        }catch(Exception e){service.Fail(e);}
                    }));
                    moves.Children.Add(ButtonOf("Вставить вместе",async ()=>{await service.Send(new(){Text=string.Join(Separator(),parts.Select(c=>c.Plain))},ClipTransfer.PasteText,target);}));
                }
                panel.Children.Add(Text("Для следующего фрагмента вызовите буфер и "+(KeyName("cbNext")==""?"откройте «Очередь»": "нажмите "+KeyName("cbNext"))+".",13,"Mute"));
                bar.Children.Add(ButtonOf(queued?"Вставить следующий":"По одному",()=>{queue=parts.Select(c=>c.Id).ToArray();Back();NextInQueue();},true));
            }else bar.Children.Add(ButtonOf(note?"Объединить в заметку":action=="pocket"?"В карман":"Выбрать заметку",()=>Transfer(parts,action,Separator()),true));
        }catch(Exception e){queue=[];service.Fail(e);}
    }
    bool advancing;
    async void NextInQueue()
    {
        if(advancing)return;
        if(queue.Length==0){Message("Очередь пуста");return;}
        try{
            advancing=true;
            var invocation=Invocation;var head=queue[0];
            var c=await service.Run(d=>d.Get(head));
            if(invocation!=Invocation||!IsVisible||queue.Length==0||head!=queue[0])return;
            if(c==null||c.Trash){queue=queue[1..];Message("Фрагмент недоступен. Выберите следующий.");}
            else if(await service.Send(c,ClipTransfer.Paste,target))queue=queue[1..];
            UpdateKeys();
        }catch(Exception e){service.Fail(e);}finally{advancing=false;}
    }
    void Transfer(Fragment[] parts,string action,string sep="\r\n\r\n")
    {
        async void Commit(string? id){
            try{
                if(parts.Any(c=>c.Due!=0&&c.Due<=Fragment.Now))throw new InvalidDataException();
                await Notes.Receive(parts,id,action=="pocket",sep);
                if(layer!="")Back();Message(action=="pocket"?"Сохранено в быстром кармане":"Сохранено в заметках");
            }catch{Message("Не удалось передать фрагменты. Исходные данные сохранены.");}
        }
        if(action!="append"){Commit(null);return;}
        var p=Form("Добавить в заметку","choose",out _);var query=Input("");p.Children.Add(query);
        var list=new ListBox{Height=264,DisplayMemberPath="Value"};p.Children.Add(list);
        void Filter()=>list.ItemsSource=Notes.Destinations(query.Text);
        query.TextChanged+=(_,_)=>Filter();Filter();
        p.Children.Add(ButtonOf("Добавить",()=>{if(list.SelectedItem is KeyValuePair<string,string> pick)Commit(pick.Key);},true));
        query.Focus();
    }
}
public sealed partial class Store
{
    internal void TransferAtomic(Entry item,Dictionary<string,byte[]> assets)
    {
        Atomic(()=>{foreach(var (id,bytes) in assets)AddAsset(id,bytes);Put(item,true);});Index.Put(item);
    }
}
public partial class MainWindow
{
    internal KeyValuePair<string,string>[] Destinations(string q)=>db.Index.All().Where(x=>x.Note&&!x.Trash&&!x.Archive&&x.Heading().Contains(q,StringComparison.CurrentCultureIgnoreCase)).OrderByDescending(x=>x.Edited).Select(x=>KeyValuePair.Create(x.Id,x.Heading())).ToArray();
    internal async Task Receive(Fragment[] clips,string? id,bool pocket,string separator)
    {
        FlushEditor();
        var entry=await writes.Read(()=>{
            var existing=id==null?new Entry{Note=!pocket}:db.Index.Get(id)??throw new InvalidDataException();
            var assets=new Dictionary<string,byte[]>();
            string Part(Fragment clip){
                string text=clip.Plain;
                if(clip.Html!=null&&ClipNative.PlainHtml(clip.Html,true) is {Length:>0} rich)text=rich;
                else if(clip.Rtf!=null&&ClipRtf.Text(clip.Rtf).ReplaceLineEndings()==text.Trim().ReplaceLineEndings())text=ClipRtf.Text(clip.Rtf,true);
                if(clip.Kind=="Код")text=new string((char)96,3)+"\r\n"+text+"\r\n"+new string((char)96,3);
                if(clip.Image!=null){
                    var asset=Guid.NewGuid().ToString("N");assets[asset]=clip.Image;text="![Снимок](asset:"+asset+")\r\n"+text;
                }
                return text;
            }
            string body=string.Join(separator,clips.Select(Part));
            if(string.IsNullOrWhiteSpace(body))throw new InvalidDataException();
            var updated=existing with{Body=(existing.Body==""?"":existing.Body+"\r\n\r\n")+body,Edited=DateTime.UtcNow.Ticks};
            db.TransferAtomic(updated,assets);return updated;
        });
        if(edit?.Id==entry.Id)OpenEntry(entry,false);
        Refresh();CheckFirstBackup();
    }
}
