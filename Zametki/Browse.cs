namespace Zametki;

public partial class MainWindow
{
    public bool Compact => !library;
    string tab = "feed", section = "pocket", filter = "", scope = "", lastMerge = "";
    bool multi, focusMode, hideSide, hideList, updating, backToSearch;
    readonly HashSet<string> expanded = new();
    CancellationTokenSource? queryCts;
    public static readonly Dictionary<string, Color> LabelColors = new()
    {
        ["Сиреневая"] = Color.FromRgb(175, 148, 255),
        ["Голубая"] = Color.FromRgb(106, 193, 245),
        ["Зелёная"] = Color.FromRgb(97, 203, 155),
        ["Золотая"] = Color.FromRgb(244, 194, 88),
        ["Коралловая"] = Color.FromRgb(253, 137, 126)
    };
    public string CommandName(string id) => WithKey(Defaults[id].name,id);
    string WithKey(string label,string id)=>Keys(id)==""?label:label+" · "+Hint(id);
    string KeyAction(string id,string label)=>Keys(id)==""?"":Hint(id).Replace(" + ","+")+"   "+label;
    string quickHint="";
    string QuickHint()=>string.Join("        ",new[]{
        KeyAction(Keys("back")==""?"save":"back","Сохранить и скрыть"),
        ActualWidth<558?"":KeyAction("next","Ещё мысль")
    }.Where(s=>s!=""));
    Button Btn(string name, Action action, string? tip = null, bool icon = false)
    {
        var b = new Button { Content = name, ToolTip = tip };
        if (icon) b.Style = (Style)FindResource("Icon");
        b.Click += (_, _) => action(); return b;
    }
    void Menu(FrameworkElement target, IEnumerable<(string text, Action action)> choices)
    {
        var m = new ContextMenu
        {
            PlacementTarget = target,
            Placement = PlacementMode.Bottom,
            Background = (Brush)FindResource("Paper"),
            Foreground = (Brush)FindResource("Ink"),
            BorderBrush = (Brush)FindResource("Line"),
            Padding = new(4),
            MinWidth = 185
        };
        foreach (var (name, act) in choices)
        {
            var it = new MenuItem { Header = name, Padding = new(10, 6, 14, 6) };
            it.Click += (_, _) => act(); m.Items.Add(it);
        }
        m.Opened += (_, _) => MenuMotion(m);
        m.IsOpen = true;
    }
    partial void InitFeatures()
    {
        using (var stream = Application.GetResourceStream(new Uri("pack://application:,,,/mark.ico")).Stream)
            Brand.Source = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames.Last();
        foreach (var list in new[] { Feed, Rows, Results })
        {
            list.ItemTemplate = new DataTemplate() { VisualTree = new FrameworkElementFactory(typeof(ResultRow)) };
            list.MouseDoubleClick += (_, e) => { if (e.ChangedButton == MouseButton.Left && list.SelectedItem is Row r && list != Results && list != Rows) OpenRow(r); };
            list.PreviewMouseRightButtonDown += (_, e) =>
            {
                if (ItemsControl.ContainerFromElement(list, e.OriginalSource as DependencyObject) is ListBoxItem { DataContext: Row { Item: { } it } } li) { e.Handled = true; Actions(it, li); }
            };
            list.SelectionChanged += (_, _) =>
            {
                if (updating || list == Results) return;
                ShowBatch(list);
                if (list == Rows && Rows.SelectedItems.Count == 1 && Rows.SelectedItem is Row { Item: { } item } && edit?.Id != item.Id) OpenEntry(item, false);
            };
        }
        CompactRows.ItemTemplate = Rows.ItemTemplate;
        CompactRows.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(CompactRows, e.OriginalSource as DependencyObject) is ListBoxItem { DataContext: Row row } &&
              !Ancestor<Button>(e.OriginalSource as DependencyObject) && e.OriginalSource is not Image) OpenRow(row);
        };
        Results.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(Results, e.OriginalSource as DependencyObject) is ListBoxItem { DataContext: Row row } &&
              !Ancestor<Button>(e.OriginalSource as DependencyObject) && e.OriginalSource is not Image) OpenRow(row);
        };
        Results.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            if (e.VerticalChange > 0 && e.ExtentHeight - e.VerticalOffset - e.ViewportHeight < 400) MoreHits();
        }));
        Query.TextChanged += (_, _) => RunSearch();
        foreach (var c in new[] { Archived, Deleted }) c.Click += (_, _) => RunSearch();
        SizeChanged += (_, _) => { QuickArea.Height = Math.Clamp(ActualHeight * .12, 46, 220); LayoutPanels(); Header(); };
        NavSplit.DragCompleted += (_, _) => pref.Side = NavColumn.ActualWidth;
        ListSplit.DragCompleted += (_, _) => pref.Middle = ListColumn.ActualWidth;
        InitEditor(); InitDesign();
        InitInteraction();
    }
    static bool Ancestor<T>(DependencyObject? o)
    {
        while (o != null) { if (o is T) return true; o = o is Visual ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o); }
        return false;
    }
    partial void Ready()
    {
        ApplyDesign(); UpdateHints(); AutoBackup();
    }
    void UpdateHints()
    {
        Header(); SearchHint.Text = Hint("search").Replace(" + ", "+"); SearchButton.ToolTip = WithKey("Поиск и команды","search");
        SaveQuick.ToolTip = WithKey("Сохранить и скрыть","save"); Next.ToolTip = WithKey("Сохранить и записать ещё","next");
        ModeButton.ToolTip = library ? WithKey("Записать мысль","quick") : "Открыть библиотеку";
        ExitFocus.ToolTip=WithKey("Выйти из режима концентрации","back");
        BackToText.Content=WithKey("Вернуться к тексту","back");
        CloseQuery.Content=Keys("back")==""?"Закрыть":Hint("back");
        foreach(var button in FormatBar.Children.OfType<Button>())
            if(button.Tag is string id)button.ToolTip=WithKey(ExtraKeys[id].name,id);
        Status.Text = library ? "" : (quickHint=QuickHint());
    }
    partial void Cleanup() { FinishDesign(); }
    void LayoutPanels()
    {
        if (!library || !IsInitialized) return;
        bool side = !focusMode && !hideSide && ActualWidth >= 920;
        ExitFocus.Visibility = focusMode ? Visible : Collapsed;
        if (ActualWidth >= 665) CompactList.Visibility = Collapsed;
        bool middle = !focusMode && !hideList && ActualWidth >= 665;
        SetPanel(NavColumn, NavSplit, side, Math.Min(pref.Side, ActualWidth * .25), 146, Math.Max(160, ActualWidth * .3));
        SetPanel(ListColumn, ListSplit, middle, Math.Min(pref.Middle, ActualWidth * .34), 210, Math.Max(215, ActualWidth - (side ? NavColumn.Width.Value : 0) - 345));
        EditorHead.Visibility = focusMode ? Collapsed : Visible;
        Caption.Visibility = Footer.Visibility = focusMode && !searching ? Collapsed : Visible;
        Page.Margin = focusMode ? new(28, 30, 20, 12) : ActualWidth < 960 ? new(18, 0, 10, 0) : new(34, 0, 22, 0);
        Page.MaxWidth = pref.Measure;
        EditorMeta.Visibility = ActualWidth - (side ? NavColumn.Width.Value : 0) - (middle ? ListColumn.Width.Value : 0) > 530 ? Visible : Collapsed;
        PropsPanel.Visibility = focusMode || !propsOpen ? Collapsed : Visible;
        System.Windows.Shell.WindowChrome.GetWindowChrome(this).CaptionHeight = focusMode ? 4 : 48;
        if (focusMode) { SetProps(false); FormatBar.Visibility = Collapsed; }
        else FormatVisibility();
        Editor.MaxWidth = Reader.MaxWidth = pref.Measure;
        TitleBox.MaxWidth = pref.Measure;
    }
    static void SetPanel(ColumnDefinition c, GridSplitter splitter, bool visible, double width, double min, double max)
    {
        c.MinWidth = visible ? min : 0; c.MaxWidth = visible ? max : 0; c.Width = new GridLength(visible ? Math.Clamp(width, min, max) : 0);
        splitter.Visibility = visible ? Visible : Collapsed;
    }
    partial void SwitchMode(bool full)
    {
        Capture.Visibility = full ? Collapsed : Visible; Library.Visibility = LibraryTools.Visibility = full ? Visible : Collapsed;
        if (full && edit != null && db.Index.Get(edit.Id) is { } newer && !unsavedEdits.ContainsKey(edit.Id) && edit != newer && !dirty) { edit = newer; UpdateToolbar(); }
        ModeButton.Tag = full ? "quick" : "library"; ModeText.Text = full ? "Быстрый ввод" : "Библиотека";
        if (!full)
        {
            focusMode = false;
            Caption.Visibility = Footer.Visibility = Visible;
            System.Windows.Shell.WindowChrome.GetWindowChrome(this).CaptionHeight = 48;
        }
        UpdateHints(); LayoutPanels(); AnimateIn(full ? Library : Capture);
    }
    static readonly Dictionary<string, string> sections = new()
    {
        ["pocket"] = "Быстрый карман",
        ["notes"] = "Все заметки",
        ["star"] = "Избранное",
        ["pins"] = "Закреплённые",
        ["archive"] = "Архив",
        ["trash"] = "Корзина"
    };
    static string SectionName(string id) => sections.TryGetValue(id, out var name) ? name : id[(id.IndexOf(':') + 1)..];
    void BuildNav(Entry[] all)
    {
        Nav.Children.Clear();
        void Add(string id, string icon)
        {
            var b = Btn("", () => Navigate(id)); b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Margin = new(0, 1, 0, 1); b.Height = 35; b.FontSize = 14;
            var p = new DockPanel(); var g = new TextBlock { Text = icon, FontFamily = (FontFamily)FindResource("Icons"), Width = 27, FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
            p.Children.Add(g); p.Children.Add(new TextBlock { Text = SectionName(id), TextTrimming = TextTrimming.CharacterEllipsis });
            b.Content = p; if (section == id) { b.SetResourceReference(BackgroundProperty, "Active"); b.SetResourceReference(ForegroundProperty, "Accent"); b.FontWeight = FontWeights.SemiBold; }
            Nav.Children.Add(b);
        }
        Add("pocket", "\uE715"); Add("notes", "\uE8A5"); Add("star", "\uE734"); Add("pins", "\uE718");
        foreach (string kind in new[] { "folder:", "tag:" })
        {
            bool folders = kind == "folder:";
            var title = new TextBlock { Text = folders ? "Папки" : "Теги", FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new(10, 19, 0, 6) };
            title.SetResourceReference(ForegroundProperty, "Mute"); Nav.Children.Add(title);
            var vals = (folders ? all.Select(e => e.Folder) : all.SelectMany(e => e.TagList())).Where(t => t != "").Distinct().Order().ToList();
            foreach (var val in vals) Add(kind + val, folders ? "\uE8B7" : "\uE8EC");
            if (vals.Count == 0)
            {
                var b = Btn(folders ? "Добавить папку" : "Добавить тег", () => { if (edit == null) NewNote(); SetProps(true); (folders ? folder : tags).Focus(); });
                b.SetResourceReference(ForegroundProperty, "Mute"); b.FontSize = 12; Nav.Children.Add(b);
            }
        }
        Nav.Children.Add(new Border { Height = 1, Margin = new(7, 16, 7, 10), Background = (Brush)FindResource("Line") });
        Add("archive", "\uE7B8"); Add("trash", "\uE74D");
    }
    void Navigate(string id)
    {
        CompactList.Visibility = Collapsed; backToSearch = false; HideSearch(); FlushEditor(); section = id; filter = ""; hideList = false; focusMode = false;
        ChangeMode(true); LayoutPanels(); Refresh();
        if (Rows.Items.Count > 0) { Rows.UnselectAll(); Rows.SelectedIndex = 0; if (Rows.SelectedItem is Row { Item: { } first } && edit?.Id != first.Id) OpenEntry(first, false); Rows.ScrollIntoView(Rows.SelectedItem); }
        else Blank();
        if (ActualWidth < 665 && Rows.Items.Count > 0) DoAction("middle"); else Rows.Focus();
    }
    bool Matches(Entry e)
    {
        if (!library) return !e.Archive && !e.Trash && (tab == "feed" ? !e.Note : tab == "recent" ? e.Note : e.Pin);
        if (section == "trash") return e.Trash;
        if (e.Trash) return false;
        if (section == "archive") return e.Archive;
        if (e.Archive) return false;
        return section switch
        {
            "notes" => e.Note,
            "pocket" => !e.Note,
            "star" => e.Star,
            "pins" => e.Pin,
            _ when section.StartsWith("folder:") => e.Folder == section[7..],
            _ => e.TagList().Contains(section[4..])
        };
    }
    static string GroupName(DateTime date) => date.Date == DateTime.Today ? "Сегодня" : date.Date == DateTime.Today.AddDays(-1) ? "Вчера" : date.ToString("d MMMM yyyy");
    partial void Refresh()
    {
        if (!IsInitialized) return;
        var all = db.Index.All(); var list = library ? Rows : Feed;
        if (library) { SectionTitle.Text = SectionName(section); BuildNav(all); }
        else foreach (Button b in Tabs.Children)
        {
            bool active = (string)b.Tag == tab; b.SetResourceReference(ForegroundProperty, active ? "Accent" : "Mute");
            b.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }
        if (!library) MoveTab();
        var selected = list.SelectedItems.OfType<Row>().Select(r => r.Item!.Id).ToHashSet();
        if (library && edit != null && selected.Count < 2) { selected.Clear(); selected.Add(edit.Id); }
        IEnumerable<Entry> subset = all.Where(Matches).Where(e => filter switch
        {
            "Текст" => Entry.Assets.Replace(e.Body, "").Trim().Length > 0,
            "Изображения" => Entry.Assets.IsMatch(e.Body),
            "Ссылки" => Entry.Links.IsMatch(e.Body),
            _ => true
        });
        bool pocket = library ? section == "pocket" : tab == "feed";
        var ordered = subset.OrderByDescending(e => !pocket && e.Pin).ThenByDescending(e => pocket ? e.Created : Math.Max(e.Opened, e.Edited));
        var data = new List<Row>(); DateTime last = default;
        foreach (var e in ordered)
        {
            string group = pocket && last != e.Date.Date ? GroupName(e.Date) : "";
            data.Add(new Row(e, group, Big: expanded.Contains(e.Id))); last = e.Date.Date;
            if (!library && tab == "recent" && data.Count == 60) break;
        }
        if (library) SectionCount.Text = data.Count.ToString();
        updating = true;
        var v = Scroll(list); double y = v?.VerticalOffset ?? 0;
        list.UnselectAll();
        list.ItemsSource = data;
        if (selected.Count == 1) list.SelectedItem = data.FirstOrDefault(r => selected.Contains(r.Item!.Id));
        else if (selected.Count > 0) foreach (var row in data.Where(r => selected.Contains(r.Item!.Id))) list.SelectedItems.Add(row);
        updating = false; v?.ScrollToVerticalOffset(y);
        ShowBatch(list);
        EmptyFeed.Visibility = !library && data.Count == 0 ? Visible : Collapsed;
        EmptyTitle.Text = filter != "" ? "Совпадений нет" : tab == "feed" ? "Карман пока пуст" : tab == "pinned" ? "Нет закреплённых записей" : "Ещё нет заметок";
        EmptyHint.Text = filter != "" ? "Выберите другой фильтр" : tab == "feed" ? "Напишите мысль выше или вставьте скриншот" : tab == "pinned" ? WithKey("Закрепите запись в меню действий","pin") : WithKey("Выберите «Новая заметка»","new");
        NoRows.Visibility = library && data.Count == 0 ? Visible : Collapsed;
        foreach (var b in new[] { Filter, LibFilter }) { b.ToolTip = filter == "" ? "Фильтр по содержимому" : filter; b.SetResourceReference(BackgroundProperty, filter == "" ? "TransparentFill" : "Active"); }
    }
    static ScrollViewer? Scroll(DependencyObject o)
    {
        if (o is ScrollViewer s) return s;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) if (Scroll(VisualTreeHelper.GetChild(o, i)) is { } result) return result;
        return null;
    }
    void ShowBatch(ListBox list)
    {
        var panel = list == Feed ? MultiBar : BatchBar; panel.Children.Clear();
        SelectMany.SetResourceReference(BackgroundProperty, multi ? "Active" : "TransparentFill");
        var items = list.SelectedItems.OfType<Row>().Select(r => r.Item!).ToArray();
        if (items.Length < 2 && !(list == Feed && multi)) return;
        if (items.Length == 0) { panel.Children.Add(new TextBlock { Text = "Выберите записи для объединения", Margin = new(8) }); return; }
        var row = new WrapPanel();
        if (items.All(e => !e.Note && !e.Trash && !e.Archive))
        {
            var b = Btn(items.Length > 1 ? "Объединить в заметку (" + items.Length + ")" : "Создать заметку", () => Merge(items)); b.Style = (Style)FindResource("Primary"); row.Children.Add(b);
        }
        row.Children.Add(Btn(items.All(e => e.Trash) ? "Восстановить" : "В корзину", () => Modify(items, e => e with { Trash = !items.All(i => i.Trash) })));
        row.Children.Add(Btn("Снять выбор", () => { multi = false; list.SelectionMode = SelectionMode.Extended; list.UnselectAll(); ShowBatch(list); }));
        panel.Children.Add(row);
    }
    public void Actions(Entry e, FrameworkElement button)
    {
        if (edit?.Id == e.Id) { FlushEditor(); e = edit; }
        var choices = new List<(string, Action)>();
        void Update(Func<Entry, Entry> change) => Modify(new[] { e }, change);
        bool current = library && !searching && edit?.Id == e.Id;
        if (!current) choices.Add(("Открыть в редакторе", () => OpenRow(new(e, Hit: searching ? searchHits.FirstOrDefault(h => h.Item.Id == e.Id) : null))));
        else
        {
            choices.Add(("История версий", ShowHistory));
            choices.Add(("Экспорт в Markdown или TXT…", ExportOne));
            choices.Add(("Импорт и экспорт…", () => FileMenu(button)));
        }
        choices.Add(("Скопировать", () => CopyItem(e)));
        if (!current || !Toolbar.IsAncestorOf(button)) choices.Add((expanded.Contains(e.Id) ? "Свернуть фрагмент" : "Развернуть фрагмент", () =>
        {
            if (!expanded.Add(e.Id)) expanded.Remove(e.Id);
            if (searching)
            {
                var old = visibleHits.FirstOrDefault(r => r.Item?.Id == e.Id);
                if (old != null) { int index = visibleHits.IndexOf(old); visibleHits[index] = old with { Big = expanded.Contains(e.Id) }; Results.SelectedIndex = index; }
            }
            else Refresh();
        }
            ));
        if (!e.Note && !e.Archive && !e.Trash) choices.Add(("Создать заметку", () => Merge(new[] { e })));
        if (e.Converted != null) choices.Add(("К созданной заметке", () => { if (db.Index.Get(e.Converted) is { } n) OpenRow(new(n)); }));
        choices.Add((e.Pin ? "Открепить" : "Закрепить", () => Update(x => x with { Pin = !x.Pin })));
        choices.Add((e.Star ? "Убрать из избранного" : "В избранное", () => Update(x => x with { Star = !x.Star })));
        if (!e.Trash) choices.Add((e.Archive ? "Вернуть из архива" : "В архив", () => Update(x => x with { Archive = !x.Archive })));
        choices.Add((e.Trash ? "Восстановить" : "В корзину", () => Update(x => x with { Trash = !x.Trash })));
        Menu(button, choices);
    }
    async void Modify(Entry[] items, Func<Entry, Entry> change)
    {
        FlushEditor();
        if (items.Any(e => e.Empty && db.Index.Get(e.Id) == null)) { Status.Text = "Сначала напишите текст или добавьте изображение"; return; }
        var updated = items.Select(e => change(e.Id == edit?.Id ? edit : db.Index.Get(e.Id) ?? e)).ToArray();
        if (edit != null && updated.FirstOrDefault(e => e.Id == edit.Id) is { } curr) { edit = curr; UpdateToolbar(); }
        await writes.Enqueue(() => db.Batch(updated)); Refresh(); if (searching) RunSearch();
        if (library && edit != null && !Matches(edit)) Blank();
    }
    async void Merge(Entry[] rows)
    {
        HideSearch(); FlushEditor();
        try
        {
            var n = await writes.Read(() => db.Merge(rows.Select(e => db.Index.Get(e.Id) ?? e).ToArray()));
            lastMerge = n.Id; multi = false; Feed.SelectionMode = SelectionMode.Extended; Feed.UnselectAll();
            OpenRow(new(n)); UndoMergeButton.Visibility = GoNote.Visibility = Visible; Status.Text = "Создана заметка. Исходные записи в архиве.";
        }
        catch (Exception ex) { Alert(ex); }
    }
    async void UndoMerge()
    {
        FlushEditor(); var id = lastMerge;
        await writes.Enqueue(() => db.UndoMerge(id)); lastMerge = ""; UndoMergeButton.Visibility = GoNote.Visibility = Collapsed;
        Navigate("pocket"); Status.Text = "Объединение отменено. Заметка в корзине.";
    }
    void Alert(Exception ex) => MessageBox.Show(this, ex.Message, "Заметки", MessageBoxButton.OK, MessageBoxImage.Warning);
}
