using System.Windows.Documents;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MdBlock = Markdig.Syntax.Block;
using MdInline = Markdig.Syntax.Inlines.Inline;

namespace Zametki;

public partial class MainWindow
{
    // The quick field uses short editable markers. Only durable Markdown ever
    // crosses the storage boundary, including in an unfinished draft.
    readonly Dictionary<string, string> aliases = new();
    string ShortImages(string body) => Entry.Assets.Replace(body, m =>
    {
        string token = "【Снимок " + (aliases.Count + 1) + "】"; aliases[token] = m.Value; return token;
    });
    string ExpandImages(string s)
    {
        if (aliases.Count == 0) return s;
        foreach (var pair in aliases) s = s.Replace(pair.Key, pair.Value);
        return s;
    }
    void CopyPending() => CopyNoteData(NoteCopyKind.Unsaved, data =>
    {
        data.SetText(string.Join("\r\n\r\n", captures.Select(c => c.Body).Append(ExpandImages(Quick.Text)).Append(Editor.Text)));
        if (pendingImages.Values.FirstOrDefault() is { } img) data.SetImage(img);
    });
    readonly Dictionary<string, BitmapSource> thumbnails = new();
    readonly Dictionary<string, BitmapSource> pendingImages = new();
    readonly Queue<string> eviction = new();
    static BitmapSource Decode(byte[] bytes, int width = 0)
    {
        using var s = new MemoryStream(bytes);
        var img = new BitmapImage(); img.BeginInit(); img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = s; if (width > 0) img.DecodePixelWidth = width; img.EndInit(); img.Freeze(); return img;
    }
    static byte[] Png(BitmapSource image)
    {
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(image));
        using var ms = new MemoryStream(); enc.Save(ms); return ms.ToArray();
    }
    public async void LoadThumb(Image image, string id)
    {
        image.Tag = id;
        if (!thumbnails.TryGetValue(id, out var bmp))
        {
            try
            {
                var result = await writes.Read(() => db.Asset(id) is { } bytes ? Decode(bytes, 120) : null);
                if (result == null) return;
                if (thumbnails.TryAdd(id, result)) eviction.Enqueue(id);
                while (eviction.Count > 64) thumbnails.Remove(eviction.Dequeue());
                bmp = result;
            }
            catch { return; }
        }
        if ((string?)image.Tag == id) image.Source = bmp;
    }
    public async void ViewImage(string id)
    {
        try
        {
            var bmp = await writes.Read(() => db.Asset(id) is { } b ? Decode(b) : null);
            if (bmp == null) throw new IOException("Изображение отсутствует в библиотеке.");
            var dialog = Dialog("Изображение", 900, 660);
            var contents = new DockPanel();
            var img = new Image { Source = bmp, Stretch = Stretch.Uniform };
            var scroll = new ScrollViewer { Content = img, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(12) };
            bar.Children.Add(Btn("Масштаб 1∶1 / Вписать", () =>
            {
                bool fit = img.Stretch == Stretch.None; img.Stretch = fit ? Stretch.Uniform : Stretch.None;
                scroll.HorizontalScrollBarVisibility = scroll.VerticalScrollBarVisibility = fit ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            }));
            var hint = new NoteCopyHint();
            bar.Children.Add(Btn("Копировать", () => CopyNoteData(NoteCopyKind.Image, data => data.SetImage(bmp), hint)));
            bar.Children.Add(Btn("Сохранить PNG", async () =>
            {
                var save = new SaveFileDialog { Filter = "PNG|*.png", FileName = "Снимок.png" };
                if (save.ShowDialog(dialog) == true) try { await Task.Run(() => File.WriteAllBytes(save.FileName, Png(bmp))); } catch (Exception e) { Alert(e); }
            }));
            DockPanel.SetDock(bar, Dock.Top); contents.Children.Add(bar);
            DockPanel.SetDock(hint, Dock.Top); contents.Children.Add(hint);
            contents.Children.Add(scroll); dialog.Content = contents; dialog.ShowDialog();
        }
        catch (Exception e) { Alert(e); }
    }
    const string LocalFormat = "Zametki.Markdown.1";
    public async void CopyItem(Entry e)
    {
        var asset = Entry.Assets.Match(e.Body);
        BitmapSource? image = null;
        if (asset.Success)
        {
            try
            {
                image = await writes.Read(() => db.Asset(asset.Groups[2].Value) is { } bytes ? Decode(bytes) : null);
            }
            catch (Exception error)
            {
                if (Status.Text == "Скопировано") Status.Text = "";
                CopyHint.Message = error is OutOfMemoryException ? CopyAdvice(error, NoteCopyKind.Entry)
                    : "Не удалось прочитать изображение в записи. Чтобы скопировать только текст, выделите его и нажмите Ctrl + C.";
                return;
            }
        }
        bool copied = CopyNoteData(NoteCopyKind.Entry, data =>
        {
            data.SetText(e.Plain());
            if (image == null) return;
            data.SetImage(image);
            data.SetData(LocalFormat, e.Body, false);
        });
        if (copied && asset.Success && image == null)
        {
            CopyHint.Message = "Скопирован только текст. Изображение не найдено в библиотеке.";
        }
    }
    void Paste(object sender, DataObjectPastingEventArgs e)
    {
        try
        {
            var o = e.SourceDataObject;
            if (o.GetDataPresent(LocalFormat, false) && o.GetData(LocalFormat, false) is string s)
            {
                e.CancelCommand(); ReplaceSelection((TextBox)sender, sender == Quick ? ShortImages(s) : s); return;
            }
            if (!o.GetDataPresent(DataFormats.Bitmap) && !o.GetDataPresent("PNG")) return;
            BitmapSource? bmp = null;
            if (o.GetDataPresent("PNG") && o.GetData("PNG") is MemoryStream stream) bmp = Decode(stream.ToArray());
            else if (o.GetData(DataFormats.Bitmap) is BitmapSource bitmap) bmp = bitmap;
            else if (Clipboard.ContainsImage()) bmp = Clipboard.GetImage();
            if (bmp == null) return;
            e.CancelCommand(); var frozen = bmp.Clone(); frozen.Freeze(); Insert((TextBox)sender, frozen);
        }
        catch (Exception ex) { e.CancelCommand(); Alert(ex); }
    }
    static void ReplaceSelection(TextBox box, string text)
    {
        int start = box.SelectionStart; box.SelectedText = text; box.CaretIndex = start + text.Length; box.Focus();
    }
    void Insert(TextBox target, BitmapSource bitmap)
    {
        string id = Guid.NewGuid().ToString("N"); pendingImages[id] = bitmap;
        SaveBitmap(id, bitmap);
        string tag = $"![Снимок](asset:{id})\r\n"; ReplaceSelection(target, target == Quick ? ShortImages(tag) : tag);
    }
    async void SaveBitmap(string id, BitmapSource bmp)
    {
        await writes.Enqueue(() => db.AddAsset(id, Png(bmp))); pendingImages.Remove(id);
    }
    async void SaveOriginal(string id, byte[] bytes)
    {
        await writes.Enqueue(() => db.AddAsset(id, bytes));
    }
    async void PickImage()
    {
        var ofd = new OpenFileDialog { Filter = "Изображения|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tiff" };
        if (ofd.ShowDialog(this) != true) return;
        if (library && preview) TogglePreview();
        var target = library ? Editor : Quick;
        var item = library ? edit?.Id : draft.Id;
        try
        {
            var original = await Task.Run(() => { var bytes = File.ReadAllBytes(ofd.FileName); Decode(bytes, 120); return bytes; });
            if ((target == Editor ? edit?.Id : draft.Id) == item)
            {
                string id = Guid.NewGuid().ToString("N"); SaveOriginal(id, original);
                var alt = Path.GetFileNameWithoutExtension(ofd.FileName).Replace("]", "").Replace("[", "");
                string tag = $"![{alt}](asset:{id})\r\n";
                ReplaceSelection(target, target == Quick ? ShortImages(tag) : tag);
            }
            else Status.Text = "Выбор записи изменился. Прикрепите файл ещё раз.";
        }
        catch (Exception e) { Alert(e); }
    }
    void UpdateMedia(TextBox box, Panel panel)
    {
        string s = box == Quick ? ExpandImages(box.Text) : box.Text;
        if (!s.Contains("asset:") && !s.Contains("http", StringComparison.OrdinalIgnoreCase))
        {
            if (panel.Children.Count > 0) panel.Children.Clear(); panel.Tag = null; return;
        }
        var media = Entry.Assets.Matches(s).Select(m => m.Groups[2].Value).Distinct().Take(5).ToList();
        var links = Entry.Links.Matches(s).Select(m => m.Value.TrimEnd('.',
            ',', ':', ';')).Distinct().Take(3).ToList();
        string key = string.Join("|", media.Concat(links)); if ((string?)panel.Tag == key) return;
        panel.Tag = key; panel.Children.Clear();
        foreach (var id in media)
        {
            var image = new Image { Height = 30, MaxWidth = 52, Cursor = Cursors.Hand, Margin = new(4, 0, 4, 0), ToolTip = "Открыть изображение" };
            image.MouseLeftButtonUp += (_, _) => ViewImage(id); panel.Children.Add(image); LoadThumb(image, id);
        }
        foreach (var url in links) if (Web(url, out var uri))
        {
            var b = Btn(uri!.Host, () => Launch(url), url); b.MaxWidth = 124; b.SetResourceReference(ForegroundProperty, "Accent"); panel.Children.Add(b);
        }
    }
    static bool Web(string? text, out Uri? uri) => Uri.TryCreate(text, UriKind.Absolute, out uri) && uri.Scheme is "http" or "https";
    internal void Launch(string url)
    {
        if (Web(url, out var u)) try { Process.Start(new ProcessStartInfo(u!.AbsoluteUri) { UseShellExecute = true }); } catch (Exception e) { Alert(e); }
    }
    static readonly MarkdownPipeline pipeline = new MarkdownPipelineBuilder().UseAutoLinks().UseTaskLists().Build();
    async void TogglePreview()
    {
        preview = !preview; UpdateToolbar(); TitleBox.Visibility = preview && !explicitTitle ? Collapsed : Visible;
        Editor.Visibility = preview ? Collapsed : Visible; Reader.Visibility = preview ? Visible : Collapsed;
        FormatBar.Visibility = Collapsed;
        if (!preview) { Reader.Document = null; Editor.Focus(); return; }
        string s = Editor.Text;
        var tree = await Task.Run(() => Markdown.Parse(s, pipeline)); if (!preview || s != Editor.Text) return;
        var doc = new FlowDocument
        {
            FontFamily = FontFamily,
            FontSize = pref.Font,
            Foreground = (Brush)FindResource("Ink"),
            PagePadding = new Thickness(0, 5, 12, 10),
            LineHeight = pref.Font * pref.Spacing
        };
        foreach (var block in tree) RenderBlock(doc.Blocks, block);
        Reader.Document = doc;
    }
    void RenderBlock(BlockCollection dest, MdBlock block)
    {
        var p = new Paragraph { Margin = new(0, 2, 0, 9) };
        if (block is ListBlock list)
        {
            var result = new System.Windows.Documents.List { MarkerStyle = list.IsOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc, Margin = new(12, 0, 0, 5) };
            foreach (ContainerBlock li in list) { var item = new System.Windows.Documents.ListItem(); foreach (var sub in li) RenderBlock(item.Blocks, sub); result.ListItems.Add(item); }
            dest.Add(result); return;
        }
        if (block is ContainerBlock group) { foreach (var sub in group) RenderBlock(dest, sub); return; }
        if (block is HeadingBlock heading) { p.FontWeight = FontWeights.SemiBold; p.FontSize = pref.Font * Math.Max(1.05, 1.8 - .16 * heading.Level); p.LineHeight = p.FontSize * 1.35; }
        if (block is CodeBlock code)
        {
            p.FontFamily = new FontFamily("Consolas"); p.Padding = new(10); p.Background = (Brush)FindResource("Pane"); p.Inlines.Add(code.Lines.ToString());
        }
        else if (block is LeafBlock { Inline: { } inlines }) RenderSpans(p.Inlines, inlines, block.Span.Start);
        else if (block is ThematicBreakBlock) p.Inlines.Add("────────────");
        dest.Add(p);
    }
    void RenderSpans(InlineCollection target, ContainerInline content, int blockStart = -1)
    {
        foreach (MdInline i in content)
        {
            switch (i)
            {
                case Markdig.Extensions.TaskLists.TaskList task:
                    int location = blockStart + 1;
                    if (blockStart >= 0 && blockStart < Editor.Text.Length)
                    {
                        int idx = Editor.Text.IndexOf('[', blockStart, Math.Min(12, Editor.Text.Length - blockStart));
                        if (idx >= 0) location = idx + 1;
                    }
                    var control = new CheckBox { IsChecked = task.Checked, Margin = new(0, 0, 4, 0) };
                    control.Click += (_, _) =>
                    {
                        if (location < 1 || location + 1 >= Editor.Text.Length || Editor.Text[location - 1] != '[') return;
                        Editor.Select(location, 1); Editor.SelectedText = control.IsChecked == true ? "x" : " ";
                    };
                    target.Add(new InlineUIContainer(control)); break;
                case LiteralInline t:
                    string literal = t.Content.ToString();
                    if (literal.StartsWith("[ ] ") || literal.StartsWith("[x] ") || literal.StartsWith("[X] "))
                    {
                        int at = t.Span.Start + 1; var check = new CheckBox { IsChecked = literal[1] != ' ' };
                        check.Click += (_, _) => { if (at >= Editor.Text.Length) return; Editor.Select(at, 1); Editor.SelectedText = check.IsChecked == true ? "x" : " "; };
                        target.Add(new InlineUIContainer(check)); literal = literal[4..];
                    }
                    target.Add(new Run(literal)); break;
                case LineBreakInline: target.Add(new LineBreak()); break;
                case CodeInline code: target.Add(new Run(code.Content) { FontFamily = new FontFamily("Consolas"), Background = (Brush)FindResource("Pane") }); break;
                case EmphasisInline em:
                    Span span = em.DelimiterCount == 2 ? new Bold() : new Italic(); RenderSpans(span.Inlines, em); target.Add(span); break;
                case LinkInline { IsImage: true, Url: { } link } when link.StartsWith("asset:"):
                    string id = link[6..]; var image = new Image { MaxHeight = 255, MaxWidth = Math.Max(180, Editor.ActualWidth - 50), Cursor = Cursors.Hand, Stretch = Stretch.Uniform };
                    image.MouseLeftButtonUp += (_, _) => ViewImage(id); target.Add(new InlineUIContainer(image)); LoadFull(image, id); break;
                case LinkInline a when Web(a.Url, out _):
                    var hyper = new Hyperlink { Foreground = (Brush)FindResource("Accent"), ToolTip = a.Url }; RenderSpans(hyper.Inlines, a); hyper.Click += (_, _) => Launch(a.Url!); target.Add(hyper); break;
                case AutolinkInline auto:
                    var h = new Hyperlink(new Run(auto.Url)) { Foreground = (Brush)FindResource("Accent") }; h.Click += (_, _) => Launch(auto.Url); target.Add(h); break;
                case ContainerInline nested: RenderSpans(target, nested); break;
            }
        }
    }
    async void LoadFull(Image image, string id)
    {
        try { image.Source = await writes.Read(() => db.Asset(id) is { } b ? Decode(b, 850) : null); } catch { }
    }
}
