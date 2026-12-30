namespace Zametki;

public partial class MainWindow
{
    bool motion, glass, depth;
    bool Dark => pref.Theme == "Тёмная" || pref.Theme == "Системная" &&
        (int?)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) == 0;
    Window Dialog(string title, int width, int height)
    {
        var dialog = new Window
        {
            Owner = this,
            Title = title,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = Math.Min(width, SystemParameters.WorkArea.Width),
            Height = Math.Min(height, SystemParameters.WorkArea.Height),
            MinWidth = Math.Min(width, 545),
            MinHeight = 300,
            Background = (Brush)FindResource("Shell"),
            Foreground = (Brush)FindResource("Ink"),
            FontFamily = FontFamily,
            FontSize = 14,
            ShowInTaskbar = false,
            Icon = Icon
        };
        dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; dialog.Close(); } };
        dialog.SourceInitialized += (_, _) => { int dark = Dark ? 1 : 0; Native.DwmSetWindowAttribute(new WindowInteropHelper(dialog).Handle, 20, ref dark, 4); };
        return dialog;
    }
    void InitDesign()
    {
        Application.Current.Resources["TransparentFill"] = Brushes.Transparent;
        SystemParameters.StaticPropertyChanged += SystemUpdate;
        SystemEvents.UserPreferenceChanged += ThemeUpdate;
    }
    void FinishDesign() { SystemParameters.StaticPropertyChanged -= SystemUpdate; SystemEvents.UserPreferenceChanged -= ThemeUpdate; backupTimer.Stop(); }
    void SystemUpdate(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Dispatcher.BeginInvoke(ApplyDesign);
    void ThemeUpdate(object sender, UserPreferenceChangedEventArgs e) => Dispatcher.BeginInvoke(ApplyDesign);
    void ApplyDesign() => RenderDesign((int?)Registry.GetValue(
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1) != 0);

    void RenderDesign(bool systemTransparency)
    {
        bool high = SystemParameters.HighContrast;
        motion = pref.Motion && SystemParameters.ClientAreaAnimation && !high;
        glass = pref.Glass && systemTransparency && !high && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621);
        depth = motion && pref.Depth;
        bool dark = Dark;
        Palette(Application.Current.Resources,dark,high);
        if (hwnd != 0)
        {
            int d = dark ? 1 : 0, round = 2, material = glass ? 3 : 1;
            Native.DwmSetWindowAttribute(hwnd, 20, ref d, 4);
            Native.DwmSetWindowAttribute(hwnd, 33, ref round, 4);
            if (Native.DwmSetWindowAttribute(hwnd, 38, ref material, 4) != 0) glass = false;
            var chrome = System.Windows.Shell.WindowChrome.GetWindowChrome(this);
            if (chrome != null) chrome.GlassFrameThickness = glass ? new Thickness(-1) : new Thickness(0);
        }
        Background = glass ? Brushes.Transparent : (Brush)FindResource("Shell");
        var tint = ((SolidColorBrush)FindResource("Shell")).Clone(); tint.Opacity = glass ? .82 : 1; Surface.Background = tint;
        Shine.Visibility = high ? Collapsed : Visible;
        Shine.Background = new RadialGradientBrush(Color.FromArgb(43, 125, 150, 236), Colors.Transparent) { Center = new(.27, 0), GradientOrigin = new(.27, 0), RadiusX = .85, RadiusY = 1 };
        Glint.Visibility = depth ? Visible : Collapsed;
        GlassEdge.Visibility = high ? Collapsed : Visible;
        Editor.FontSize = pref.Font; TextBlock.SetLineHeight(Editor, pref.Font * pref.Spacing); TextBlock.SetLineStackingStrategy(Editor, LineStackingStrategy.BlockLineHeight);
        LayoutPanels();
        clips?.Window?.Theme();
    }
    internal static void Palette(ResourceDictionary resources,bool dark,bool high)
    {
        var colors = new Dictionary<string, (string dark, string light, Color hc)>
        {
            ["Shell"] = ("#1B1E26", "#EFF2FA", SystemColors.WindowColor),
            ["ListBy"] = ("#FA191B21", "#FBF5F7FC", SystemColors.WindowColor),
            ["Composer"] = ("#D7252934", "#E6FFFFFF", SystemColors.WindowColor),
            ["Chip"] = ("#179EAED2", "#124459AD", SystemColors.ControlColor),
            ["Placeholder"] = ("#B9C1D5", "#616A7E", SystemColors.GrayTextColor),
            ["Floating"] = ("#FA292C36", "#FCFDFEFF", SystemColors.WindowColor),
            ["Rim"] = ("#38CEDBFA", "#404B5D8F", SystemColors.WindowTextColor),
            ["FooterGlass"] = ("#65202632", "#65EBF0FE", SystemColors.WindowColor),
            ["HitFill"] = ("#B9CEFF", "#CBD8FF", SystemColors.HighlightColor),
            ["HitInk"] = ("#141D36", "#132A69", SystemColors.HighlightTextColor),
            ["Paper"] = ("#202228", "#FCFDFF", SystemColors.WindowColor),
            ["Pane"] = ("#721A1D26", "#AAE2E9F6", SystemColors.WindowColor),
            ["Ink"] = ("#F3F4FC", "#1A2136", SystemColors.WindowTextColor),
            ["ChromeInk"] = ("#D5DCEC", "#304161", SystemColors.WindowTextColor),
            ["Mute"] = ("#A6AEBF", "#536079", SystemColors.WindowTextColor),
            ["Action"] = ("#AFC4FF", "#455BC1", SystemColors.HighlightColor),
            ["OnAction"] = ("#141C39", "#FFFFFF", SystemColors.HighlightTextColor),
            ["Accent"] = ("#B0C7FF", "#384FAD", SystemColors.HotTrackColor),
            ["Line"] = ("#249CAECD", "#35264172", SystemColors.WindowTextColor),
            ["FocusLine"] = ("#838DA9FF", "#908296DE", SystemColors.HotTrackColor),
            ["Hover"] = ("#1D99B2FF", "#148193F1", SystemColors.ControlColor),
            ["Active"] = ("#30394F", "#D6DFFD", SystemColors.ControlColor),
            ["Warn"] = ("#FFBCAC", "#A32B1F", SystemColors.WindowTextColor)
        };
        foreach (var (key, c) in colors)
        {
            var brush = new SolidColorBrush(high ? c.hc : (Color)ColorConverter.ConvertFromString(dark ? c.dark : c.light)); brush.Freeze(); resources[key] = brush;
        }

        if (!high)
        {
            LinearGradientBrush Film(params (double position, string hex)[] stops)
            {
                var b = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, .7) };
                foreach (var (pos, hex) in stops) b.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(hex), pos));
                b.Freeze(); return b;
            }
            resources["Lip"] = Film((0, dark ? "#8096B7E5" : "#CCFFFFFF"), (.32, dark ? "#47C9D7FD" : "#6093A2D8"), (.63, dark ? "#227786AB" : "#36B5C0D7"), (1, dark ? "#4996AAE1" : "#8097ACD7"));
            resources["Composer"] = Film((0, dark ? "#A5323B50" : "#B4EEF3FF"), (.45, dark ? "#CD272C38" : "#E5FFFFFF"), (1, dark ? "#EF22252E" : "#E9F9FAFE"));
            resources["Action"] = Film((0, dark ? "#BADCFF" : "#365CC9"), (1, dark ? "#B5B9FC" : "#544EC0"));
            resources["Active"] = Film((0, dark ? "#354360" : "#CCDDFE"), (1, dark ? "#2D3345" : "#E2E8FF"));
        }
        else resources["Lip"] = SystemColors.WindowTextBrush;
    }
    const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal static void DependsOn(CheckBox toggle,UIElement content,bool whenChecked=true)
    {
        void Update(){
            bool enabled=toggle.IsChecked==whenChecked;
            content.IsEnabled=enabled;
            content.Opacity=enabled?1:.45;
        }
        toggle.Checked+=(_,_)=>Update();
        toggle.Unchecked+=(_,_)=>Update();
        Update();
    }
    void Settings()
    {
        var w = Dialog("Настройки", 775, 668);
        w.MinHeight = 400;
        var outer = new DockPanel { Margin = new(22, 16, 22, 18) };
        var footer = new DockPanel { Margin = new(0, 12, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom); outer.Children.Add(footer);
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 0, 0, 12) };
        DockPanel.SetDock(tabs, Dock.Top); outer.Children.Add(tabs);
        var pages = new Grid(); outer.Children.Add(pages);
        StackPanel panel = null!;
        w.Content = outer;
        void Heading(string s)
        {
            panel = new StackPanel { Margin = new(2, 0, 12, 0) };
            var page = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Visible };
            int index = pages.Children.Count; pages.Children.Add(page);
            void Select()
            {
                for (int i = 0; i < pages.Children.Count; i++)
                {
                    pages.Children[i].Visibility = index == i ? Visible : Collapsed;
                    var button = (Button)tabs.Children[i];
                    button.SetResourceReference(BackgroundProperty, index == i ? "Active" : "TransparentFill");
                    button.SetResourceReference(ForegroundProperty, index == i ? "Accent" : "Mute");
                }
            }
            var b = Btn(s, Select); b.FontSize = 14; b.FontWeight = FontWeights.SemiBold; b.Margin = new(0, 0, 5, 0);
            tabs.Children.Add(b); if (index == 0) Select(); else page.Visibility = Collapsed;
        }
        void RowOf(string name, FrameworkElement input)
        {
            var row = new DockPanel { Margin = new(0, 4, 0, 4) }; row.Children.Add(new TextBlock { Text = name, Width = 231, VerticalAlignment = VerticalAlignment.Center }); row.Children.Add(input); panel.Children.Add(row);
        }
        CheckBox Check(string labelText, bool value)
        {
            var box = new CheckBox { Content = labelText, IsChecked = value, Margin = new(0, 6, 0, 6) }; panel.Children.Add(box); return box;
        }
        ComboBox Pick(string name, object[] choices, object current)
        {
            var box = new ComboBox { ItemsSource = choices, SelectedItem = current, Padding = new(6) }; RowOf(name, box); return box;
        }
        void Subhead(string text) { var t = new TextBlock { Text = text, Margin = new(0, 14, 0, 9), FontSize = 17, FontWeight = FontWeights.SemiBold }; panel.Children.Add(t); }
        Heading("Оформление"); Subhead("Текст и тема");
        var theme = Pick("Тема", new object[] { "Тёмная", "Светлая", "Системная" }, pref.Theme);
        var font = Pick("Размер текста", new object[] { 13, 14, 15, 16, 17, 18, 20, 22, 24, 28, 32 }, pref.Font);
        var spacing = Pick("Межстрочный интервал", new object[] { 1.2, 1.35, 1.5, 1.65, 1.8, 2.0 }, pref.Spacing);
        var width = Pick("Ширина текста", new object[] { 480, 580, 640, 680, 730, 860, 1000, 1500 }, pref.Measure);
        Subhead("Эффекты"); var transparency = Check("Прозрачность окна", pref.Glass); var animations = Check("Анимации", pref.Motion);
        var effects = Check("Объём и параллакс", pref.Depth);
        DependsOn(animations,effects);
        Heading("Запуск и данные"); Subhead("При входе в Windows");
        bool autostart = Registry.CurrentUser.OpenSubKey(RunPath)?.GetValue("Zametki") is string;
        var run = Check("Запускать в трее при входе в Windows", autostart);
        Subhead("Резервные копии"); var auto = Check("Резервная копия каждый день", pref.Backups);
        var path = new TextBox { Text = BackupDir, Style = (Style)FindResource("Field"), IsReadOnly = true };
        var schedule = new StackPanel();
        panel.Children.Add(schedule);
        schedule.Children.Add(path);
        schedule.Children.Add(Btn("Папка копий…", () => { var d = new OpenFolderDialog { Title = "Папка резервных копий" }; if (d.ShowDialog(w) == true) path.Text = d.FolderName; }));
        DependsOn(auto,schedule);
        var actions = new WrapPanel { Margin = new(0, 6, 0, 7) };
        actions.Children.Add(Btn("Создать копию", async () => { try { FlushDraft(); FlushEditor(); string dir = path.IsEnabled ? path.Text : BackupDir; string file = await writes.Read(() => db.Snapshot(dir, "Копия")); MessageBox.Show(w, file, "Копия создана"); } catch (Exception e) { Alert(e); } }));
        actions.Children.Add(Btn("Восстановить…", () => { w.Close(); Restore(); }));
        panel.Children.Add(actions);
        var data = new TextBlock { Text = "Данные   " + db.Home, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new(0, 7, 0, 5) };
        data.SetResourceReference(ForegroundProperty, "Mute"); panel.Children.Add(data);
        Heading("Поведение окон");
        const string outside = "Скрывать в трей при клике вне приложения";
        Subhead("Заметки");
        var hideNotes = Check(outside, pref.HideNotesOutside);
        Subhead("Буфер обмена");
        var hideClipboard = Check(outside, pref.HideClipboardOutside);
        var explanation = new TextBlock
        {
            Text = "Клик на рабочем столе, панели задач или в другой программе скроет выбранные окна. Непустая мысль сохранится в кармане. Можно переключаться между модулями или нажимать Alt + Tab, не скрывая окна.",
            TextWrapping = TextWrapping.Wrap, FontSize = 14, Margin = new(0, 18, 12, 0)
        };
        explanation.SetResourceReference(ForegroundProperty, "Mute");
        panel.Children.Add(explanation);
        Heading("Горячие клавиши");
        var keyboard = KeyPage(panel, false);
        w.Closed += (_,_)=>EndCapture();
        var apply = Btn("Применить", () =>
        {
            try
            {
                if(keyboard.Any(x=>(string)x.Value.Tag!=Keys(x.Key)) && !CommitKeys(keyboard,w)) return;
                pref.HideNotesOutside = hideNotes.IsChecked == true;
                pref.HideClipboardOutside = hideClipboard.IsChecked == true;
                UpdateOutsideInput();
                pref.Font = (int)font.SelectedValue; pref.Theme = (string)theme.SelectedValue; pref.Spacing = (double)spacing.SelectedValue; pref.Measure = (int)width.SelectedValue;
                pref.Glass = transparency.IsChecked == true; pref.Motion = animations.IsChecked == true; pref.Depth = effects.IsChecked == true;
                pref.Backups = auto.IsChecked == true; if(pref.Backups)pref.BackupDir = path.Text;
                if (autostart != run.IsChecked)
                {
                    using var key = Registry.CurrentUser.CreateSubKey(RunPath);
                    if (run.IsChecked == true) key.SetValue("Zametki", "\"" + Environment.ProcessPath + "\" --tray"); else key.DeleteValue("Zametki", false);
                }
                ApplyDesign(); SavePrefs(); UpdateHints(); UpdateToolbar(); Refresh(); w.Close();
            }
            catch (Exception e) { MessageBox.Show(w, e.Message); }
        });
        apply.Style = (Style)FindResource("Primary"); DockPanel.SetDock(apply, Dock.Right); footer.Children.Add(apply);
        var cancel = Btn("Отмена", w.Close); cancel.HorizontalAlignment = HorizontalAlignment.Left; footer.Children.Add(cancel);
        w.ShowDialog();
    }
}
