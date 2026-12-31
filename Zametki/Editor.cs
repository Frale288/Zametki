namespace Zametki;

public partial class MainWindow
{
    Entry? edit;
    readonly Dictionary<string, Entry> unsavedEdits = new();
    bool filling, dirty, preview, propsOpen, explicitTitle;
    readonly TextBox folder = new(), tags = new(), find = new();
    readonly Button pin = new(), star = new(), reading = new(), label = new();
    readonly DispatcherTimer editorDelay = new() { Interval = TimeSpan.FromMilliseconds(280) };
    int saveNumber;
    void InitEditor()
    {
        foreach (var field in new[] { folder, tags, find }) field.Style = (Style)FindResource("Field");
        folder.ToolTip = "Название папки"; tags.ToolTip = "Теги через пробел или запятую";
        foreach (var (name, field) in new[] { ("Папка", folder), ("Теги", tags) })
        {
            var p = new DockPanel { Margin = new(0, 2, 0, 3) };
            p.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, Width = 60 }); p.Children.Add(field); PropsPanel.Children.Add(p);
        }
        label.HorizontalAlignment = HorizontalAlignment.Left;
        label.Click += (_, _) => Menu(label, LabelColors.Keys.Prepend("").Select(c => (c == "" ? "Без метки" : c, (Action)(() =>
        {
            if (edit == null) return; edit = edit with { Color = c }; UpdateToolbar(); Dirty();
        }))));
        PropsPanel.Children.Add(label);
        foreach (var el in new[] { Btn("\uE8BB", () => { FindBar.Visibility = Collapsed; Editor.Focus(); }, "Закрыть", true), Btn("\uE70D", () => FindNext(1), "Далее", true), Btn("\uE70E", () => FindNext(-1), "Назад", true) })
        {
            DockPanel.SetDock(el, Dock.Right); FindBar.Children.Add(el);
        }
        FindBar.Children.Add(find);
        foreach (var (k, t, hint) in new[] { (Key.H, "H", "Заголовок"), (Key.B, "Ж", "Жирный"), (Key.I, "К", "Курсив"), (Key.L, "•", "Список"), (Key.M, "☑", "Чек-лист"), (Key.Oem3, "‹ ›", "Код"), (Key.U, "↗", "Ссылка") })
        {
            var b = Btn(t, () => ApplyFormat(k), hint);
            b.Tag=FormatId(k);
            b.Focusable = false;
            if (k == Key.B) b.FontWeight = FontWeights.Bold; if (k == Key.I) b.FontStyle = FontStyles.Italic;
            FormatBar.Children.Add(b);
        }
        FormatBar.Visibility = Collapsed;
        pin.Style = star.Style = reading.Style = (Style)FindResource("Icon");
        pin.Click += (_, _) => DoAction("pin");
        star.Click += (_, _) => { if (edit != null) Modify(new[] { edit }, x => x with { Star = !x.Star }); };
        reading.Click += (_, _) => TogglePreview();
        var more = Btn("\uE712", () => { }, "Другие действия", true); more.Click += (_, _) => { if (edit != null) Actions(edit, more); };
        var bar = new WrapPanel();
        foreach (var el in new[]{reading,pin,star,Btn("\uE8EC",()=>SetProps(!propsOpen),"Папка, теги и цвет",true),
            Btn("\uE723",PickImage,"Прикрепить изображение",true),Btn("\uE740",ToggleFocus,"Режим концентрации",true),more}) bar.Children.Add(el);
        DockPanel.SetDock(bar, Dock.Right); Toolbar.Children.Add(bar);
        EditorMeta.SetResourceReference(StyleProperty, "Meta"); Toolbar.Children.Add(EditorMeta);
        Editor.SelectionChanged += (_, _) => FormatVisibility();
        Editor.LostKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(FormatVisibility);
        Editor.GotKeyboardFocus += (_, _) => FormatVisibility();
        TitleBox.GotKeyboardFocus += (_, _) =>
        {
            if (!explicitTitle) { filling = true; TitleBox.Text = ""; filling = false; }
            TitleStyle();
        };
        TitleBox.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Editor.Focus(); } };
        TitleBox.TextChanged += (_, _) => { if (!filling) { explicitTitle = TitleBox.Text.Trim().Length > 0; Dirty(); } };
        TitleBox.LostKeyboardFocus += (_, _) => AutoTitle();
        Editor.TextChanged += (_, _) => { if (filling) return; AutoTitle(); Dirty(); UpdateMedia(Editor, MediaBar); };
        tags.TextChanged += (_, _) => Dirty(); folder.TextChanged += (_, _) => Dirty();
        editorDelay.Tick += (_, _) => FlushEditor();
        Blank();
        foreach (var box in new[] { Quick, Editor }) DataObject.AddPastingHandler(box, Paste);
        foreach (var box in new[] { Quick, Editor, TitleBox, folder, tags }) EnableNoteCopy(box);
    }
    void SetProps(bool on) { propsOpen = on; PropsPanel.Visibility = on ? Visible : Collapsed; if (on) AnimateIn(PropsPanel); }
    void Blank() { FlushEditor(); edit = null; dirty = false; PageMark.Visibility = Collapsed; NoEditor.Visibility = Visible; EditPanel.Visibility = Collapsed; SetProps(false); }
    void TitleStyle() { TitleBox.FontSize = 26; TitleBox.FontWeight = FontWeights.SemiBold; TitleBox.SetResourceReference(ForegroundProperty, "Ink"); }
    void AutoTitle()
    {
        if (explicitTitle) { TitleStyle(); return; }
        if (TitleBox.IsKeyboardFocused) return;
        filling = true;
        TitleBox.Text = "Добавить заголовок"; TitleBox.FontSize = 16; TitleBox.SetResourceReference(ForegroundProperty, "Mute"); TitleBox.FontWeight = FontWeights.Normal;
        filling = false;
    }
    void Dirty()
    {
        if (filling || edit == null) return;
        dirty = true; Status.Text = "Сохраняю…";
        if (!editorDelay.IsEnabled) editorDelay.Start();
    }
    void NewNote()
    {
        CompactList.Visibility = Collapsed; HideSearch(); backToSearch = false;
        var n = new Entry { Note = true, Folder = section.StartsWith("folder:") ? section[7..] : "", Tags = section.StartsWith("tag:") ? section[4..] : "" };
        section = "notes"; filter = ""; ChangeMode(true); OpenEntry(n, true); Refresh(); Editor.Focus();
    }
    Entry SnapshotEditor() => edit! with
    {
        Title = explicitTitle ? TitleBox.Text : "",
        Body = Editor.Text,
        Tags = tags.Text.Trim(),
        Folder = folder.Text.Trim(),
        Caret = Editor.SelectionStart,
        Selection = Editor.SelectionLength,
        Scroll = Editor.VerticalOffset
    };
    partial void FlushEditor()
    {
        editorDelay.Stop();
        if (edit == null || filling) return;
        var current = SnapshotEditor(); bool changed = dirty;
        if (!changed && current == edit) return;
        dirty = false;
        if (current.Empty && db.Index.Get(current.Id) == null) { edit = current; Status.Text = "Пустая заметка"; return; }
        edit = current with { Edited = changed ? DateTime.UtcNow.Ticks : current.Edited };
        SaveEdit(edit, changed);
    }
    async void SaveEdit(Entry e, bool content)
    {
        int seq = ++saveNumber; unsavedEdits[e.Id] = e;
        await writes.Enqueue(() => db.Save(e));
        if (unsavedEdits.GetValueOrDefault(e.Id) == e) unsavedEdits.Remove(e.Id);
        if (content && seq == saveNumber && !dirty) { Status.Text = "Сохранено на устройстве"; Refresh(); CheckFirstBackup(); }
    }
    void UpdateToolbar()
    {
        if (edit == null) return;
        EditorMeta.Text = (edit.Folder != "" ? edit.Folder : edit.Note ? "Заметка" : "Карман") + "   /   " + edit.Date.ToString("d MMMM");
        pin.Content = edit.Pin ? "\uE77A" : "\uE718"; pin.ToolTip = WithKey(edit.Pin ? "Открепить" : "Закрепить запись","pin");
        star.Content = edit.Star ? "\uE735" : "\uE734"; star.ToolTip = edit.Star ? "Убрать из избранного" : "В избранное";
        reading.Content = preview ? "\uE70F" : "\uE890"; reading.ToolTip = WithKey(preview ? "Редактировать" : "Читать Markdown","preview");
        label.Content = edit.Color == "" ? "Выбрать цвет" : edit.Color + " метка";
        pin.SetResourceReference(ForegroundProperty, edit.Pin ? "Accent" : "Mute"); star.SetResourceReference(ForegroundProperty, edit.Star ? "Accent" : "Mute");
    }
    void OpenEntry(Entry item, bool takeFocus, Hit? hit = null)
    {
        FlushEditor();
        if (edit?.Id == item.Id && hit != null) item = edit;
        if (unsavedEdits.TryGetValue(item.Id, out var latest)) item = latest;
        else if (db.Index.Get(item.Id) is { } saved) item = saved;
        filling = true;
        var e = edit = item with { Opened = DateTime.UtcNow.Ticks, Visits = item.Visits + 1 };
        dirty = false; NoEditor.Visibility = Collapsed; EditPanel.Visibility = Visible;
        preview = false; TitleBox.Visibility = Visible; Reader.Visibility = Collapsed; Editor.Visibility = Visible; Reader.Document = null;
        SetProps(false); FindBar.Visibility = Collapsed;
        Editor.Text = e.Body; Editor.ClearUndoStack();
        explicitTitle = e.Title != ""; TitleBox.Text = e.Title; TitleBox.ClearUndoStack();
        folder.Text = e.Folder; tags.Text = e.Tags;
        filling = false; AutoTitle(); UpdateToolbar(); UpdateMedia(Editor, MediaBar);
        int start = hit is { Offset: >= 0 } ? hit.Offset : e.Caret;
        Editor.Select(Math.Clamp(start, 0, e.Body.Length), hit is { Offset: >= 0 } ? hit.Length : e.Selection);
        if (takeFocus) Editor.Focus();
        FormatVisibility();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (edit?.Id != e.Id) return;
            if (hit is { Offset: >= 0 }) RevealMatch(); else Editor.ScrollToVerticalOffset(e.Scroll);
        });
        if (!e.Empty) SaveEdit(e, false);
        if (!backToSearch && lastMerge == "") Status.Text = e.Empty ? "Новая заметка   ·   Сохранится при вводе" : "Изменения сохраняются автоматически";
        PageMark.Visibility = Visible; LinkPage();
    }
    void RevealMatch()
    {
        var line = Editor.GetLineIndexFromCharacterIndex(Editor.SelectionStart);
        if (line >= 0) Editor.ScrollToLine(Math.Max(0, line - 3));
    }
    void FindNext(int direction)
    {
        var s = Editor.Text; var term = find.Text; if (term.Length == 0 || s.Length == 0) return;
        int offset = direction > 0 ? Editor.SelectionStart + Math.Max(1, Editor.SelectionLength) : Editor.SelectionStart - 1;
        const StringComparison cmp = StringComparison.OrdinalIgnoreCase;
        int p = direction > 0 ? s.IndexOf(term, Math.Min(offset, s.Length), cmp) : offset < 0 ? -1 : s.LastIndexOf(term, Math.Min(s.Length - 1, offset + term.Length - 1), cmp);
        if (p < 0) p = direction > 0 ? s.IndexOf(term, cmp) : s.LastIndexOf(term, cmp);
        if (p < 0) { Status.Text = "Строка не найдена"; return; }
        Editor.IsInactiveSelectionHighlightEnabled = true; Editor.Select(p, term.Length); RevealMatch(); Status.Text = "Найдено в строке " + (Editor.GetLineIndexFromCharacterIndex(p) + 1);
    }
    void ApplyFormat(Key key)
    {
        var box = library ? Editor : Quick; int pos = box.SelectionStart;
        var (a, b) = key switch
        {
            Key.H => ("## ", ""),
            Key.B => ("**", "**"),
            Key.I => ("*", "*"),
            Key.L => ("- ", ""),
            Key.M => ("- [ ] ", ""),
            Key.U => ("[", "](https://)"),
            _ => ("```\r\n", "\r\n```")
        };
        string content = box.SelectedText;
        if (b == "") content = content.Replace("\r\n", "\n").Replace("\n", "\r\n" + a);
        box.SelectedText = a + content + b; box.Focus(); box.Select(pos + a.Length, content.Length);
    }
    async void ShowHistory()
    {
        if (edit == null) return; FlushEditor(); var original = edit;
        var versions = await writes.Read(() => db.Versions(original.Id));
        if (versions.Count == 0) { Status.Text = "Предыдущих версий пока нет"; return; }
        var dialog = Dialog("История версий", 670, 520); var panel = new DockPanel { Margin = new(18) };
        var list = new ComboBox { ItemsSource = versions.Select(e => new DateTime(e.Edited, DateTimeKind.Utc).ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss") + "   " + e.Heading()), Padding = new(6) };
        DockPanel.SetDock(list, Dock.Top); panel.Children.Add(list);
        var b = Btn("Восстановить эту версию", () => dialog.DialogResult = true); b.Style = (Style)FindResource("Primary"); DockPanel.SetDock(b, Dock.Bottom); panel.Children.Add(b);
        var text = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(0, 12, 0, 12) };
        panel.Children.Add(text); list.SelectionChanged += (_, _) => text.Text = versions[list.SelectedIndex].Body; list.SelectedIndex = 0;
        dialog.Content = panel;
        if (dialog.ShowDialog() == true)
        {
            var restored = versions[list.SelectedIndex] with { Edited = DateTime.UtcNow.Ticks, Trash = original.Trash, Archive = original.Archive };
            await writes.Enqueue(() => db.Save(restored, false, true)); OpenEntry(restored, true); Refresh();
        }
    }
}
