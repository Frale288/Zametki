namespace Zametki;

public partial class MainWindow
{
    bool wasQuick, queryPending, openWhenReady;
    string[] cycleOrder = Array.Empty<string>();
    int cycleIndex;
    long lastCycle;
    void CycleNotes()
    {
        long now = Environment.TickCount64;
        if (cycleOrder.Length == 0 || now - lastCycle > 1400 || cycleOrder[cycleIndex] != edit?.Id)
        {
            cycleOrder = db.Index.All().Where(e => e.Note && !e.Trash && !e.Archive)
                .OrderByDescending(e => e.Id == edit?.Id).ThenByDescending(e => e.Opened).ThenByDescending(e => e.Edited)
                .Select(e => e.Id).ToArray();
            cycleIndex = Array.IndexOf(cycleOrder, edit?.Id);
        }
        lastCycle = now;
        if (cycleOrder.Length == 0) return;
        cycleIndex = (cycleIndex + 1) % cycleOrder.Length;
        if (db.Index.Get(cycleOrder[cycleIndex]) is { } note) OpenRow(new(note));
    }
    void ChooseSection()
    {
        var all = db.Index.All();
        var choices = sections.Keys.Concat(all.Where(e => e.Folder != "").Select(e => "folder:" + e.Folder).Distinct())
            .Concat(all.SelectMany(e => e.TagList()).Distinct().Select(t => "tag:" + t));
        var entries = choices.Select(id => (id.StartsWith("tag:") ? "#" + SectionName(id) : SectionName(id), (Action)(() => Navigate(id)))).ToList();
        entries.Insert(0, ("Новая заметка", NewNote));
        entries.Add(("Импорт и экспорт…", () => FileMenu(LibraryTools)));
        Menu(LibraryTools, entries);
    }
    List<Hit> searchHits = new();
    System.Collections.ObjectModel.ObservableCollection<Row> visibleHits = new();
    void MoreHits()
    {
        if (Results.ItemsSource != visibleHits) return;
        int n = Math.Min(searchHits.Count, visibleHits.Count + 72);
        for (int i = visibleHits.Count; i < n; i++) visibleHits.Add(new Row(searchHits[i].Item, Hit: searchHits[i]));
    }
    int querySelection;
    double queryScroll;
    public event Action<string>? SearchRendered;
    void ShowSearch(bool restore = false)
    {
        CompactList.Visibility = Collapsed;
        if (!searching)
        {
            if (!restore) { wasQuick = !library; backToSearch = false; }
            FlushDraft(); FlushEditor(); searching = true; SearchLayer.Visibility = Visible;
            Capture.Visibility = Library.Visibility = Collapsed;
            if (restore) { Results.SelectedIndex = querySelection; Scroll(Results)?.ScrollToVerticalOffset(queryScroll); }
            else RunSearch();
        }
        Header(); LayoutPanels(); Query.Focus(); if (!restore) Query.SelectAll(); else Query.CaretIndex = Query.Text.Length;
        Status.Text = "↑ ↓   Выбрать     Enter   Открыть     >   Команды";
    }
    void HideSearch()
    {
        if (!searching) return;
        queryPending = openWhenReady = false; queryCts?.Cancel(); searching = false; SearchLayer.Visibility = Collapsed;
        Capture.Visibility = library ? Collapsed : Visible; Library.Visibility = library ? Visible : Collapsed;
        UpdateHints(); LayoutPanels();
        if (library) Editor.Focus(); else Quick.Focus();
    }
    async void RunSearch()
    {
        if (!searching) return;
        queryPending = true; openWhenReady = false; queryCts?.Cancel(); var token = (queryCts = new()).Token;
        string q = Query.Text.Trim(), limit = scope; bool archive = Archived.IsChecked == true, trash = Deleted.IsChecked == true;
        if (q.StartsWith('>'))
        {
            var cmds = Defaults.Keys.Where(id => id is not ("global" or "search" or "save" or "next") &&
                CommandName(id).Contains(q[1..].Trim(), StringComparison.CurrentCultureIgnoreCase)).Select(id => new Row(null, Command: id)).ToList();
            SearchEmpty.Visibility = cmds.Count == 0 ? Visible : Collapsed; queryPending = false; Results.ItemsSource = cmds; Results.SelectedIndex = 0; SearchCount.Text = "Команды · " + cmds.Count; return;
        }
        try
        {
            await writes.Drain();
            token.ThrowIfCancellationRequested();
            List<Hit> hits = await Task.Run(() => db.Index.Search(q, limit, archive, trash, token, false), token);
            token.ThrowIfCancellationRequested();
            void Apply(List<Hit> h)
            {
                SearchEmpty.Visibility = h.Count == 0 ? Visible : Collapsed; searchHits = h;
                visibleHits = new(h.Take(72).Select(hit => new Row(hit.Item, Hit: hit)));
                Results.ItemsSource = visibleHits;
                Results.SelectedIndex = h.Count > 0 ? 0 : -1; Scroll(Results)?.ScrollToHome();
                SearchCount.Text = h.Count == 0 ? "" : (q.Length == 0 ? "Недавние · " : "Найдено · ") + h.Count;
                queryPending = false; SearchRendered?.Invoke(q);
                if (openWhenReady && Results.SelectedItem is Row chosen) { openWhenReady = false; OpenRow(chosen); }
            }
            if (hits.Count > 0 || q.Length < 4) Apply(hits);
            if (q.Length >= 4 && hits.Count < 12)
            {
                if (hits.Count > 0 && q.Length < 7) await Task.Delay(120, token);
                var other = await Task.Run(() => db.Index.Search(q, limit, archive, trash, token, true), token);
                if (!token.IsCancellationRequested && (hits.Count == 0 || other.Count != hits.Count && Results.SelectedIndex <= 0)) Apply(other);
            }
        }
        catch (OperationCanceledException) { }
    }
    void OpenRow(Row row)
    {
        CompactList.Visibility = Collapsed;
        if (row.Command != null) { HideSearch(); DoAction(row.Command); return; }
        if (row.Item == null) return;
        if (searching)
        {
            querySelection = Results.SelectedIndex; queryScroll = Scroll(Results)?.VerticalOffset ?? 0;
            HideSearch(); backToSearch = true;
        }
        var e = db.Index.Get(row.Item.Id) ?? row.Item;
        if (edit?.Id == e.Id) e = SnapshotEditor();
        section = e.Trash ? "trash" : e.Archive ? "archive" : e.Note ? "notes" : "pocket"; filter = "";
        ChangeMode(true); Rows.UnselectAll(); OpenEntry(e, true, row.Hit); Refresh();
        if (Rows.SelectedItem != null) Rows.ScrollIntoView(Rows.SelectedItem);
        LinkPage();
        if (backToSearch) Status.Text = "Esc   Вернуться к результатам поиска";
    }
    partial void CloseLayer(ref bool handled)
    {
        handled = true;
        if (CompactList.IsVisible) { CompactList.Visibility = Collapsed; Editor.Focus(); }
        else if (searching) { HideSearch(); if (wasQuick) ChangeMode(false); backToSearch = false; }
        else if (library && FindBar.IsVisible) { FindBar.Visibility = Collapsed; Editor.Focus(); }
        else if (library && Editor.SelectionLength > 0 && !backToSearch) { Editor.Select(Editor.SelectionStart + Editor.SelectionLength, 0); Editor.Focus(); }
        else if (library && propsOpen) SetProps(false);
        else if (library && focusMode) ToggleFocus();
        else if (library && preview) TogglePreview();
        else if (library && backToSearch) { backToSearch = false; ShowSearch(true); }
        else if (!library && multi) { multi = false; Feed.SelectionMode = SelectionMode.Extended; Feed.UnselectAll(); ShowBatch(Feed); }
        else handled = false;
    }
    void ToggleFocus()
    {
        if (!library || edit == null) return;
        focusMode = !focusMode; LayoutPanels(); AnimateIn(EditPanel); Editor.Focus();
        Status.Text = focusMode ? "Режим концентрации     ·     Esc   Вернуть панели" : "Esc   Сохранить и скрыть";
    }
    partial void HandleKey(KeyEventArgs e, string command)
    {
        if (command != "")
        {
            if (searching && command is not ("search" or "new" or "notes" or "pocket" or "settings")) return;
            DoAction(command); return;
        }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.B or Key.I or Key.L or Key.H or Key.Oem3 or Key.M or Key.U)
        {
            if (Keyboard.FocusedElement == Editor || Keyboard.FocusedElement == Quick) { ApplyFormat(e.Key); e.Handled = true; }
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        if (CompactList.IsVisible)
        {
            if (e.Key == Key.Enter && CompactRows.SelectedItem is Row compact) { e.Handled = true; OpenRow(compact); }
            return;
        }
        if (FindBar.IsVisible && find.IsKeyboardFocusWithin && e.Key == Key.Enter) { e.Handled = true; FindNext(1); return; }
        var list = searching ? Results : library ? Rows : Feed;
        if (Keyboard.FocusedElement is Button && e.Key == Key.Enter) return;
        if (e.Key is Key.Up or Key.Down && (searching || list.IsKeyboardFocused || (!library && Quick.IsKeyboardFocused && Quick.Text == "")))
        {
            if (list.Items.Count == 0) return;
            list.SelectedIndex = Math.Clamp(list.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, list.Items.Count - 1);
            list.ScrollIntoView(list.SelectedItem); e.Handled = true;
            if (!searching) list.Focus(); return;
        }
        if (e.Key == Key.Enter && searching && queryPending) { openWhenReady = e.Handled = true; return; }
        if (e.Key == Key.Enter && Keyboard.FocusedElement is Button) return;
        if (e.Key == Key.Enter && (searching || list.IsKeyboardFocusWithin) && list.SelectedItem is Row r) { e.Handled = true; OpenRow(r); }
    }
    partial void DoAction(string id)
    {
        switch (id)
        {
            case "global": Summon(true); break;
            case "settings": Settings(); break;
            case "quick": HideSearch(); backToSearch = false; ChangeMode(false); Quick.Focus(); break;
            case "search": ShowSearch(); break;
            case "closeSearch": HideSearch(); break;
            case "new": NewNote(); break;
            case "pocket": case "notes": Navigate(id); break;
            case "find": if (!library && Feed.SelectedItem is Row r) OpenRow(r); if (library && edit != null) { if (preview) TogglePreview(); FindBar.Visibility = Visible; find.Focus(); find.SelectAll(); } break;
            case "pin":
                var selected = library ? edit : (Feed.SelectedItem as Row)?.Item;
                if (selected != null) Modify(new[] { selected }, e => e with { Pin = !e.Pin });
                break;
            case "preview": if (library && edit != null) TogglePreview(); break;
            case "focus": ToggleFocus(); break;
            case "cycle":
                CycleNotes(); break;
            case "feed": case "recent": case "pinned": tab = id; filter = ""; Refresh(); AnimateIn(Feed); break;
            case "filter":
                Menu(library ? LibFilter : Filter, new[] { "", "Текст", "Ссылки", "Изображения" }.Select(f => ((filter == f ? "✓  " : "") + (f == "" ? "Всё" : f), (Action)(() => { filter = f; Refresh(); })))); break;
            case "scope":
                Menu(Scope, new[] { "", "pocket", "notes" }.Concat(db.Index.All().Where(e => e.Folder != "").Select(e => "folder:" + e.Folder).Distinct()).Select(s =>
                (s == "" ? "Везде" : SectionName(s), (Action)(() => { scope = s; Scope.Content = (s == "" ? "Везде" : SectionName(s)) + "  ⌄"; RunSearch(); Query.Focus(); })))); break;
            case "multi": multi = !multi; Feed.SelectionMode = multi ? SelectionMode.Multiple : SelectionMode.Extended; if (!multi) Feed.UnselectAll(); ShowBatch(Feed); break;
            case "files": FileMenu(Keyboard.FocusedElement as FrameworkElement ?? Nav); break;
            case "undoMerge": UndoMerge(); break;
            case "goNote": if (db.Index.Get(lastMerge) is { } note) OpenRow(new(note)); break;
            case "side":
                if (ActualWidth < 920) ChooseSection();
                else { hideSide = !hideSide; LayoutPanels(); AnimateIn(Nav); }
                break;
            case "middle":
                if (ActualWidth < 665)
                {
                    CompactList.Visibility = CompactList.Visibility == Visible ? Collapsed : Visible;
                    if (CompactList.Visibility == Visible) { CompactRows.ItemsSource = Rows.ItemsSource; CompactRows.SelectedIndex = Rows.SelectedIndex; CompactRows.Focus(); }
                    break;
                }
                hideList = !hideList; LayoutPanels(); AnimateIn(Rows); break;
            case "attach": PickImage(); break;
            case "attachments": UpdateMedia(Quick, DraftImages); break;
            case "reveal": AnimateIn(Surface); break;
            case "insert": tab = "feed"; filter = ""; Refresh(); Scroll(Feed)?.ScrollToHome(); InsertMotion(); break;
        }
    }
}
