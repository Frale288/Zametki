namespace Zametki;

public partial class MainWindow : Window
{
    readonly Store db;
    readonly Preferences pref;
    string SettingsPath => Path.Combine(db.Home, "settings.json");
    readonly WriteQueue writes = new();
    Entry draft = new();
    IntPtr hwnd, previous;
    Forms.NotifyIcon tray = null!;
    bool allowExit, library, searching, loading, savingHide;
    int revealGeneration;
    int hotId;
    readonly DispatcherTimer draftDelay = new() { Interval = TimeSpan.FromMilliseconds(110) };
    public MainWindow(Store store)
    {
        db = store; pref = Preferences.Load(SettingsPath);
        InitializeComponent();
        draftDelay.Tick += (_, _) => FlushDraft();
        Closing += (_, e) => { if (!allowExit) { e.Cancel = true; Finish(true); } };
        PreviewKeyDown += OnKey;
        writes.Changed += err =>
        {
            if (err == null) { ErrorPanel.Visibility = Collapsed; return; }
            ErrorPanel.Visibility = Visible;
            ErrorText.Text = "Не удалось записать данные. Ввод остаётся в памяти. " + err.Message;
            if (!IsVisible) Summon(false);
        };
        InitFeatures();
    }
    partial void InitFeatures();
    partial void Ready();
    partial void Refresh();
    partial void FlushEditor();
    partial void SwitchMode(bool full);
    partial void HandleKey(KeyEventArgs e, string command);
    partial void CloseLayer(ref bool handled);
    partial void DoAction(string id);
    partial void Cleanup();
    public void Start(bool hidden)
    {
        hwnd = new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(hwnd)!.AddHook(WndProc);
        using var ico = Application.GetResourceStream(new Uri("pack://application:,,,/mark.ico")).Stream;
        tray = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(ico, 32, 32), Text = "Заметки", Visible = true };
        var menu = tray.ContextMenuStrip = new Forms.ContextMenuStrip();
        menu.Items.Add("Записать мысль", null, (_, _) => Summon(false));
        menu.Items.Add("Библиотека", null, (_, _) => { Summon(false); ChangeMode(true); });
        menu.Items.Add("Настройки", null, (_, _) => { Summon(false); DoAction("settings"); });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => ExitApp());
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Summon(false); };
        SetDraft(db.Draft ?? new());
        Ready();
        StartModules();
        Refresh();
        if (!hidden) Summon(false);
    }
    public void Summon(bool toggle)
    {
        if (clips?.Window is { IsVisible:true } clip)
        {
            if (!clip.Leave(true)) return;
            if (IsVisible && IsActive) return;
            toggle = false;
        }
        if (OwnedWindows.OfType<Window>().LastOrDefault(w => w.IsVisible) is { } child) { child.Activate(); return; }
        if (!IsEnabled) return;
        var current = Native.GetForegroundWindow();
        if (current == 0) current = Native.GetActiveWindow();
        if (toggle && WindowState != WindowState.Minimized && IsVisible && (current == hwnd || IsActive)) { Finish(true); return; }
        revealGeneration++;
        if (current != hwnd && current != 0) previous = current;
        bool hidden = !IsVisible;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (hidden && ResumeNotesAfterCopy()) return;
        if (searching) DoAction("closeSearch");
        if (library) ChangeMode(false);
        else if (hidden || Forms.Screen.FromHandle(current).DeviceName != Forms.Screen.FromHandle(hwnd).DeviceName) Place();
        if (hidden) { Show(); Place(); }
        if (!library && !searching) backToSearch = false;
        Activate(); Native.SetForegroundWindow(hwnd);
        Quick.Focus(); Keyboard.Focus(Quick);
        DoAction("reveal");
    }
    void Remember()
    {
        if (!IsVisible || WindowState != WindowState.Normal || !Native.GetWindowRect(hwnd, out var r)) return;
        var screen = Forms.Screen.FromHandle(hwnd);
        var area = screen.WorkingArea; double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var pos = new Placement(screen.DeviceName, (r.Left - area.Left) / scale, (r.Top - area.Top) / scale, ActualWidth, ActualHeight);
        if (library) pref.Large = pos; else pref.Small = pos;
    }
    void Place()
    {
        var screen = Forms.Screen.FromHandle(previous == 0 || !Native.IsWindow(previous) ? hwnd : previous);
        var a = screen.WorkingArea;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        try { if (previous != 0 && Native.IsWindow(previous)) scale = Math.Max(1, Native.GetDpiForWindow(previous) / 96d); } catch (EntryPointNotFoundException) { }
        try
        {
            var point = new System.Drawing.Point(a.X + a.Width / 2, a.Y + a.Height / 2);
            if (Native.GetDpiForMonitor(Native.MonitorFromPoint(point, 2), 0, out uint dpi, out _) == 0) scale = dpi / 96d;
        }
        catch (EntryPointNotFoundException) { }
        var bounds = WindowBounds(screen, scale, library ? pref.Large : pref.Small, library);
        Native.SetWindowPos(hwnd, 0, bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x14);
    }
    static System.Drawing.Rectangle WindowBounds(Forms.Screen screen, double scale, Placement? pos, bool library)
    {
        var a = screen.WorkingArea;
        int w = Math.Min(a.Width, (int)((pos?.W ?? (library ? 1170 : 660)) * scale));
        int h = Math.Min(a.Height, (int)((pos?.H ?? (library ? 756 : 466)) * scale));
        int x = pos?.Screen == screen.DeviceName ? (int)(pos.X * scale) : (a.Width - w) / 2;
        int y = pos?.Screen == screen.DeviceName ? (int)(pos.Y * scale) : (a.Height - h) / 2;
        return new(a.X + Math.Clamp(x, 0, a.Width - w), a.Y + Math.Clamp(y, 0, a.Height - h), w, h);
    }
    void ChangeMode(bool full)
    {
        CompactList.Visibility = Collapsed;
        if (library == full) return;
        if (full) FlushDraft();
        Remember(); FlushEditor();
        library = full;
        if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        Place(); SwitchMode(full); Refresh();
        if (!full && !searching) Quick.Focus();
        if (full && edit != null && !preview && !searching) Editor.Focus();
    }
    void SetDraft(Entry value)
    {
        loading = true; draft = value; aliases.Clear(); Quick.Text = ShortImages(value.Body);
        Quick.Select(Math.Min(value.Caret, Quick.Text.Length), Math.Min(value.Selection, Quick.Text.Length));
        Quick.ScrollToVerticalOffset(value.Scroll); Quick.ClearUndoStack();
        loading = false; DoAction("attachments");
    }
    Entry SnapshotDraft() => draft with { Body = ExpandImages(Quick.Text), Caret = Quick.SelectionStart, Selection = Quick.SelectionLength, Scroll = Quick.VerticalOffset, Edited = DateTime.UtcNow.Ticks };
    void DraftChanged(object sender, TextChangedEventArgs e)
    {
        if (loading || !IsInitialized) return;
        if (!draftDelay.IsEnabled) draftDelay.Start();
        if (Quick.Text.Length == 1 && hotId != 0 && !searching && !library) UpdateHints();
        DoAction("attachments");
    }
    void FlushDraft()
    {
        draftDelay.Stop(); var e = SnapshotDraft();
        if (draft.Body != e.Body || draft.Caret != e.Caret || draft.Selection != e.Selection || draft.Scroll != e.Scroll) { draft = e; _ = writes.Enqueue(() => db.SaveDraft(e)); }
    }
    readonly List<Entry> captures = new();
    async void Finish(bool hide, bool restoreFocus = true)
    {
        if (savingHide || quitting) return;
        int hideGeneration = revealGeneration;
        if (hide && !restoreFocus && IsVisible) { Remember(); Hide(); }
        if (hide && searching) DoAction("closeSearch");
        FlushEditor();
        if (!hide && library) ChangeMode(false);
        var current = SnapshotDraft() with { Created = DateTime.UtcNow.Ticks };
        draftDelay.Stop();
        Task task;
        if (!current.Empty)
        {
            captures.Add(current); SetDraft(new()); task = writes.Enqueue(() => db.Save(current, true));
        }
        else { SetDraft(new()); task = writes.Enqueue(() => db.SaveDraft(null)); }
        if (hide) { savingHide = true; Remember(); backToSearch = false; } else Quick.Focus();
        await task;
        captures.Remove(current); if (hide) savingHide = false;
        if (hide && hideGeneration == revealGeneration && Quick.Text.Length == 0 && !dirty)
        {
            if (IsVisible)
            {
                bool returnFocus = IsActive || Native.GetForegroundWindow() == hwnd || Native.GetActiveWindow() == hwnd;
                Hide();
                if (restoreFocus && returnFocus && Native.IsWindow(previous))
                {
                    Native.GetWindowThreadProcessId(previous, out uint owner);
                    if (owner == Environment.ProcessId) Native.SetActiveWindow(previous);
                    else Native.SetForegroundWindow(previous);
                }
            }
            SavePrefs();
        }
        if (!hide && !library && IsVisible && !current.Empty) { DoAction("insert"); Status.Text = "Сохранено в кармане     ·     Можно писать дальше"; }
        else Refresh();
        if (!current.Empty) CheckFirstBackup();
    }
    void SavePrefs() { try { pref.Save(SettingsPath); } catch (Exception e) { Status.Text = "Настройки не сохранены. " + e.Message; } }
    bool quitting;
    public bool PrepareSessionEnd()
    {
        if (clips?.Window is { IsVisible:true } clip && !clip.Leave(false)) return false;
        Remember(); FlushDraft(); FlushEditor();
        // Drain the serialized writer while WPF is still processing continuations.
        var drain = writes.Drain();
        if (!drain.IsCompleted && writes.Error == null)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            timer.Tick += (_, _) => frame.Continue = false; timer.Start();
            _ = drain.ContinueWith(_ => Dispatcher.BeginInvoke(() => frame.Continue = false));
            Dispatcher.PushFrame(frame); timer.Stop();
        }
        if (!drain.IsCompletedSuccessfully) return false;
        SavePrefs(); Cleanup(); allowExit = true; StopModules();
        tray.Visible = false; tray.Dispose(); db.Dispose(); return true;
    }
    public async void ExitApp()
    {
        if (quitting || clips?.Window is { IsVisible:true } clip && !clip.Leave(false)) return; quitting = true; Remember(); FlushEditor(); FlushDraft();
        Quick.IsReadOnly = Editor.IsReadOnly = TitleBox.IsReadOnly = true;
        await writes.Drain();
        SavePrefs(); Cleanup(); allowExit = true; StopModules();
        tray.Visible = false; tray.Dispose(); db.Dispose(); Application.Current.Shutdown();
    }
    void Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not string id) return;
        switch (id)
        {
            case "minimize": WindowState = WindowState.Minimized; break;
            case "maximize": WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; break;
            case "escape": bool done = false; CloseLayer(ref done); break;
            case "hide": Finish(true); break;
            case "next": Finish(false); break;
            case "quick": DoAction("quick"); break;
            case "library": DoAction("closeSearch"); if (edit == null) Navigate("notes"); else { ChangeMode(true); Editor.Focus(); } break;
            case "retry": writes.Retry(); break;
            case "copyError": CopyPending(); break;
            case "top": Topmost = !Topmost; Stay.SetResourceReference(ForegroundProperty, Topmost ? "Accent" : "ChromeInk"); Stay.Background = Topmost ? (Brush)FindResource("Active") : Brushes.Transparent; break;
            default: DoAction(id); break;
        }
    }
    void CopyText(string data) { try { Clipboard.SetText(data); Status.Text = "Скопировано"; } catch (Exception e) { Status.Text = e.Message; } }
    static readonly Dictionary<string, (string name, string keys)> Defaults = new()
    {
        ["global"] = ("Открыть или скрыть заметки", "Ctrl+Alt+N"),
        ["quick"] = ("Записать мысль", "Ctrl+Shift+N"),
        ["new"] = ("Новая заметка", "Ctrl+N"),
        ["search"] = ("Общий поиск", "Ctrl+K"),
        ["find"] = ("Найти в записи", "Ctrl+F"),
        ["save"] = ("Сохранить и скрыть", "Ctrl+Enter"),
        ["next"] = ("Следующая мысль", "Ctrl+Shift+Enter"),
        ["pin"] = ("Закрепить запись", "Ctrl+P"),
        ["focus"] = ("Концентрация", "Ctrl+Shift+F"),
        ["cycle"] = ("Недавние заметки", "Ctrl+Tab"),
        ["pocket"] = ("Быстрый карман", "Ctrl+D1"),
        ["notes"] = ("Все заметки", "Ctrl+D2"),
        ["preview"] = ("Чтение Markdown", "Ctrl+E"),
        ["settings"] = ("Настройки", "Ctrl+OemComma")
    };
    string Keys(string id) => pref.Keys.GetValueOrDefault(id, AllKeys[id].keys);
    string Hint(string id) => Chords.Caption(Keys(id));
    static string Shortcut(KeyEventArgs e) => Chords.Read(e);
    void OnKey(object sender, KeyEventArgs e)
    {
        string chord = Shortcut(e);
        if (chord == Keys("back")) { e.Handled = true; if (e.IsRepeat) return; bool handled = false; CloseLayer(ref handled); if (!handled) Finish(true); return; }
        if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && Keyboard.FocusedElement is TextBox target && (target == Quick || target == Editor))
        {
            // Plain WPF TextBox can disable the Paste command for bitmap-only data.
            // Read only in response to this explicit user gesture.
            try
            {
                if (Clipboard.GetDataObject() is { } data)
                {
                    var format = data.GetDataPresent(LocalFormat, false) ? LocalFormat : data.GetDataPresent("PNG") ? "PNG" : data.GetDataPresent(DataFormats.Bitmap) ? DataFormats.Bitmap : null;
                    if (format != null)
                    {
                        var request = new DataObjectPastingEventArgs(data, false, format);
                        Paste(target, request);
                        if (request.CommandCancelled) { e.Handled = true; return; }
                    }
                }
            }
            catch (Exception ex) { Status.Text = "Не удалось вставить. " + ex.Message; }
        }
        string cmd = Defaults.Keys.FirstOrDefault(id => id!="global" && Keys(id) == chord) ?? "";
        if (cmd.Length > 0) { e.Handled = true; if (e.IsRepeat) return; }
        if (cmd == "quick") { DoAction("closeSearch"); backToSearch = false; ChangeMode(false); Quick.Focus(); return; }
        if (cmd == "save" || cmd == "next") { if (!searching) Finish(cmd == "save"); return; }
        HandleKey(e, cmd);
    }
}
static class TextExt
{
    public static void ClearUndoStack(this TextBox t) { t.IsUndoEnabled = false; t.IsUndoEnabled = true; }
}
