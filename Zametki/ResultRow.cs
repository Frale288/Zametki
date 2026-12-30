using System.Windows.Documents;
namespace Zametki;

public record Row(Entry? Item, string Group = "", Hit? Hit = null, string? Command = null, bool Big = false);

public class ResultRow : Grid
{
    readonly TextBlock date = new() { FontWeight = FontWeights.SemiBold, Margin = new(12, 5, 0, 1) };
    readonly TextBlock stamp = new() { Width = 54, VerticalAlignment = VerticalAlignment.Center, Typography = { NumeralAlignment = FontNumeralAlignment.Tabular } };
    readonly TextBlock meta = new() { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0, 4, 0, 0) };
    readonly TextBlock primary = new() { FontWeight = FontWeights.SemiBold, FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock snippet = new() { TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock badge = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 13, Margin = new(7, 0, 2, 0) };
    readonly Image image = new() { Width = 47, Height = 31, Stretch = Stretch.UniformToFill, Cursor = Cursors.Hand, Margin = new(10, 0, 4, 0) };
    readonly Button more = new() { Content = "\uE712", ToolTip = "Действия", Width = 29 };
    readonly Button copy = new() { Content = "\uE8C8", ToolTip = "Скопировать", Width = 29 };
    readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel text = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly DockPanel box = new();
    readonly Border color = new() { Width = 4, CornerRadius = new(2), Margin = new(0, 2, 7, 2) };
    MainWindow? ParentWindow => Window.GetWindow(this) as MainWindow;
    public ResultRow()
    {
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        Children.Add(date); Children.Add(box); SetRow(box, 1);
        foreach (var b in new[] { date, stamp, meta }) b.SetResourceReference(StyleProperty, "Meta");
        badge.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        badge.SetResourceReference(TextBlock.FontFamilyProperty, "Icons");
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        image.Clip = new RectangleGeometry(new Rect(0, 0, 47, 31), 5, 5);
        foreach (var b in new[] { copy, more }) { b.SetResourceReference(StyleProperty, "Icon"); buttons.Children.Add(b); }
        foreach (var element in new UIElement[] { buttons, badge, image })
        {
            DockPanel.SetDock(element, Dock.Right); box.Children.Add(element);
        }
        foreach (var el in new UIElement[] { stamp, color, text }) box.Children.Add(el);
        text.Children.Add(primary); text.Children.Add(snippet); text.Children.Add(meta);
        more.Click += (_, _) => { if (DataContext is Row { Item: { } item }) ParentWindow?.Actions(item, more); };
        copy.Click += (_, _) => { if (DataContext is Row { Item: { } item }) ParentWindow?.CopyItem(item); };
        image.MouseLeftButtonDown += (_, e) => { if (image.Tag is string id) { ParentWindow?.ViewImage(id); e.Handled = true; } };
        Loaded += (_, _) => Render(); DataContextChanged += (_, _) => { if (IsLoaded) Render(); };
        IsKeyboardFocusWithinChanged += (_, _) => RevealButtons();
        IsMouseDirectlyOverChanged += (_, _) => RevealButtons();
        MouseEnter += (_, _) => RevealButtons(); MouseLeave += (_, _) => RevealButtons();
    }
    void RevealButtons()
    {
        bool show = IsMouseOver || IsKeyboardFocusWithin;
        buttons.Opacity = show ? 1 : 0; buttons.IsHitTestVisible = show;
    }
    static void Emphasize(TextBlock block, string s, string[] terms)
    {
        if (terms.Length == 0) { block.Text = s; return; }
        string norm = s.ToLowerInvariant().Replace('ё', 'е');
        block.Inlines.Clear(); int start = 0;
        while (start < s.Length)
        {
            int p = s.Length, len = 0;
            foreach (string t in terms)
            {
                int pos = norm.IndexOf(t, start, StringComparison.Ordinal);
                if (pos >= 0 && pos < p) { p = pos; len = t.Length; }
            }
            if (start < p) block.Inlines.Add(new Run(s[start..p]));
            if (len == 0) break;
            var run = new Run(s.Substring(p, len)) { FontWeight = FontWeights.SemiBold };
            run.SetResourceReference(TextElement.ForegroundProperty, "HitInk");
            run.SetResourceReference(TextElement.BackgroundProperty, "HitFill");
            block.Inlines.Add(run); start = p + len;
        }
    }
    static readonly Regex white = new(@"\s+", RegexOptions.Compiled);
    static string Passage(Entry item, Hit? hit, bool big)
    {
        var s = item.Body;
        int offset = hit?.Offset ?? -1;
        int start = big ? 0 : Math.Max(0, offset - 56);
        if (!big && offset >= 0)
        {
            int newLine = offset == 0 ? -1 : s.LastIndexOf('\n', offset - 1);
            int sentence = offset == 0 ? -1 : s.LastIndexOf(". ", offset - 1, StringComparison.Ordinal);
            start = Math.Max(start, Math.Max(newLine + 1, sentence < 0 ? 0 : sentence + 2));
        }
        if (start > 0 && start < s.Length && !char.IsWhiteSpace(s[start - 1]))
        {
            int next = s.IndexOfAny(new[] { ' ', '\r', '\n' }, start, Math.Min(26, s.Length - start));
            if (next >= 0) start = next + 1;
            if (start < s.Length && char.IsLowSurrogate(s[start])) start++;
        }
        int end = big ? s.Length : Math.Min(s.Length, start + 285);
        if (hit != null && offset >= 0 && !big)
        {
            int stop = s.IndexOfAny(new[] { '\r', '\n' }, offset);
            if (stop > offset) end = Math.Min(end, stop);
        }
        if (end < s.Length && char.IsLowSurrogate(s[end])) end--;
        var body = s[start..end];
        if (body.Contains("asset:")) body = Entry.Assets.Replace(body, m => m.Groups[1].Value == "Снимок" ? "" : m.Groups[1].Value);
        if (!big) body = white.Replace(body, " ");
        body = body.Trim();
        if (body == "") body = Entry.Assets.IsMatch(s) ? "Изображение" : item.Title;
        if (hit is { Offset: < 0, Terms.Length: > 0 }) body = string.Join("   ", new[] { item.Title, item.Folder, item.Tags }.Where(x => x.Length > 0)).Trim();
        return (start > 0 && char.IsLower(body.FirstOrDefault()) ? "…" : "") + body + (end < s.Length && s[end] is not ('\r' or '\n') ? "…" : "");
    }
    void Render()
    {
        if (DataContext is not Row row || ParentWindow is not { } win) return;
        RevealButtons();
        date.Text = row.Group; date.Visibility = row.Group.Length > 0 ? Visible : Collapsed;
        image.Source = null; image.Tag = null; image.Visibility = color.Visibility = badge.Visibility = Collapsed;
        var item = row.Item;
        bool search = row.Hit != null, compact = win.Compact && !search;
        stamp.Visibility = compact && item != null ? Visible : Collapsed;
        buttons.Visibility = item == null ? Collapsed : Visible;
        copy.Visibility = compact || search ? Visible : Collapsed;
        primary.Visibility = compact && item?.Note == true || (!compact && !search && item != null) ? Visible : Collapsed;
        meta.Visibility = compact ? Collapsed : Visible; snippet.Visibility = Visible;
        box.Margin = compact ? new(12, 1, 6, 1) : search ? new(14, 10, 7, 11) : new(13, 9, 5, 9);
        box.MinHeight = compact ? 33 : 0;
        snippet.FontSize = compact ? 15 : search ? 16 : 13;
        snippet.LineHeight = search ? 22 : compact ? 21 : 18;
        snippet.Margin = primary.Visibility == Visible ? new(0, 3, 0, 0) : new(0);
        snippet.MaxHeight = row.Big ? double.PositiveInfinity : snippet.LineHeight * (search ? 3 : 2);
        snippet.SetResourceReference(TextBlock.ForegroundProperty, compact || search ? "Ink" : "Mute");
        if (item == null)
        {
            primary.Visibility = meta.Visibility = Collapsed;
            snippet.Text = win.CommandName(row.Command!); return;
        }
        string role = item.Trash ? "Корзина" : item.Archive ? "Архив" : item.Note ? "Заметка" : "Карман";
        string info = item.Folder != "" ? item.Folder : role;
        string time = item.Date.Date == DateTime.Today ? "Сегодня" : item.Date.Date == DateTime.Today.AddDays(-1) ? "Вчера" : item.Date.ToString("d MMM");
        stamp.Text = item.Date.ToString("HH:mm");
        string source = item.Note && item.Title != "" ? role + "  ·  " + item.Title : role;
        meta.Text = search ? source + "  ·  " + time.ToLowerInvariant() + ", " + stamp.Text :
            time + ", " + stamp.Text + (info != role ? "   ·   " + info : "");
        badge.Text = (item.Pin ? "\uE718" : "") + (item.Star ? " \uE735" : "");
        if (badge.Text.Length > 0 && compact) badge.Visibility = Visible; else if (!search && item.Pin) meta.Text = "Закреплено   ·   " + stamp.Text;
        if (item.Color.Length > 0 && MainWindow.LabelColors.TryGetValue(item.Color, out var c)) { color.Background = new SolidColorBrush(c); color.Visibility = Visible; }
        var body = Passage(item, row.Hit, row.Big);
        snippet.TextWrapping = TextWrapping.Wrap;
        var raw = item.Body.Trim();
        if (!row.Big && compact && raw.Length > 0 && !raw.Contains(' ') && Uri.TryCreate(raw, UriKind.Absolute, out var address) && address.Scheme is "http" or "https")
        {
            snippet.TextWrapping = TextWrapping.NoWrap;
            snippet.Inlines.Clear();
            var link = new Hyperlink(new Run(address.Host)) { ToolTip = raw[..Math.Min(128, raw.Length)] };
            link.SetResourceReference(TextElement.ForegroundProperty, "Accent");
            link.Click += (_, _) => win.Launch(raw);
            snippet.Inlines.Add(link);
            snippet.Inlines.Add("   " + address.PathAndQuery[..Math.Min(75, address.PathAndQuery.Length)]);
            return;
        }
        if (primary.Visibility == Visible)
        {
            var title = item.Heading();
            if (item.Title == "" && title.StartsWith("Снимок")) title = body;
            primary.Text = title;
            if (item.Title == "" && body.StartsWith(title) && title.Length > 0) body = body[title.Length..].Trim();
            if (body.Length == 0 || body == title) snippet.Visibility = Collapsed;
        }
        Emphasize(snippet, body, row.Hit?.Terms ?? Array.Empty<string>());
        if (Entry.Assets.Match(item.Body) is { Success: true } m)
        {
            image.Visibility = Visible; image.ToolTip = "Открыть изображение";
            win.LoadThumb(image, m.Groups[2].Value);
        }
    }
}
