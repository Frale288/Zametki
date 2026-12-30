namespace Zametki;

public static class Transfer
{
    static readonly Regex relative = new(@"!\[([^\]\r\n]*)\]\(([^\r\n\)]+)\)");
    public static Entry Import(Store db, string file, bool pocket = false)
    {
        var text = File.ReadAllText(file); var root = Path.GetFullPath(Path.GetDirectoryName(file)!) + Path.DirectorySeparatorChar;
        if (!file.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            text = relative.Replace(text, m =>
            {
                var rel = Uri.UnescapeDataString(m.Groups[2].Value);
                if (rel.Contains(':') || Path.IsPathRooted(rel) || rel.Contains("..") || rel.Contains('\\')) return m.Value;
                var path = Path.GetFullPath(Path.Combine(root, rel));
                if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(path) ||
                    !new[] { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tiff" }.Contains(Path.GetExtension(path).ToLowerInvariant())) return m.Value;
                string id = Guid.NewGuid().ToString("N"); db.AddAsset(id, File.ReadAllBytes(path));
                return $"![{m.Groups[1].Value}](asset:{id})";
            });
        var item = new Entry { Note = !pocket, Body = text, Title = pocket ? "" : Path.GetFileNameWithoutExtension(file) };
        if (item.Empty) throw new IOException("Файл пуст."); db.Save(item); return item;
    }
    public static void Export(Store db, Entry e, string file)
    {
        bool md = !file.EndsWith(".txt", StringComparison.OrdinalIgnoreCase);
        var text = Entry.Assets.Replace(e.Body, m =>
        {
            string id = m.Groups[2].Value; var bytes = db.Asset(id) ?? throw new IOException("Не найдено вложение " + id);
            string ext = bytes.Length > 3 && bytes[0] == 255 ? ".jpg" : bytes[0] == 71 ? ".gif" : bytes[0] == 66 ? ".bmp" : bytes[0] is 73 or 77 ? ".tiff" : ".png";
            string rel = "assets/" + id + ext; string path = Path.Combine(Path.GetDirectoryName(file)!, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, bytes);
            return md ? $"![{m.Groups[1].Value}]({rel})" : $"[{m.Groups[1].Value} — {rel}]";
        });
        var title = string.IsNullOrWhiteSpace(e.Title) ? "" : (md ? "# " : "") + e.Title + "\r\n\r\n";
        File.WriteAllText(file, title + text, new UTF8Encoding(false));
    }
    public static string SafeName(Entry e)
    {
        string s = string.Join("_", e.Heading().Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.');
        if (s.Length > 65) s = s[..65];
        return s == "" ? "Запись" : s;
    }
}

public partial class MainWindow
{
    string BackupDir => string.IsNullOrWhiteSpace(pref.BackupDir) ? Path.Combine(db.Home, "Backups") : pref.BackupDir;
    readonly DispatcherTimer backupTimer = new() { Interval = TimeSpan.FromHours(24) };
    bool firstBackup;
    void CheckFirstBackup() { if (firstBackup) { firstBackup = false; CheckBackup(); } }
    void AutoBackup()
    {
        firstBackup = db.Index.All().Length == 0;
        backupTimer.Tick += (_, _) => CheckBackup();
        backupTimer.Start(); CheckBackup();
    }
    async void CheckBackup()
    {
        if (!pref.Backups) return;
        var path = BackupDir;
        try
        {
            await writes.Read(() =>
            {
                if ((db.Index.All().Length != 0 || db.Draft != null) && (!Directory.Exists(path) || !Directory.EnumerateFiles(path, "Авто-" + DateTime.Now.ToString("yyyyMMdd") + "-*.zam").Any()))
                    db.Snapshot(path);
                return true;
            });
        }
        catch (Exception e) { Status.Text = "Не удалось создать копию. " + e.Message; }
    }
    void FileMenu(FrameworkElement el)
    {
        var menu = new List<(string, Action)>();
        if (edit != null)
        {
            menu.Add(("История версий", ShowHistory)); menu.Add(("Сохранить как Markdown / TXT…", ExportOne));
        }
        menu.Add(("Импортировать Markdown / TXT…", ImportNotes));
        menu.Add(("Вся библиотека в Markdown…", () => ExportAll(".md")));
        menu.Add(("Вся библиотека в TXT…", () => ExportAll(".txt")));
        menu.Add(("Экспорт библиотеки с историей…", ExportLibrary));
        menu.Add(("Восстановить библиотеку…", Restore));
        Menu(el, menu);
    }
    async void ExportLibrary()
    {
        var save = new SaveFileDialog { Filter = "Библиотека Заметок|*.zam", FileName = "Заметки-" + DateTime.Today.ToString("yyyy-MM-dd") + ".zam" };
        if (save.ShowDialog(this) != true) return;
        FlushDraft(); FlushEditor();
        try { await writes.Read(() => { db.Backup(save.FileName); return true; }); Status.Text = "Библиотека экспортирована"; }
        catch (Exception ex) { Alert(ex); }
    }
    async void Restore()
    {
        var d = new OpenFileDialog { Filter = "Библиотека Заметок|*.zam" };
        if (d.ShowDialog(this) != true || MessageBox.Show(this, "Заменить библиотеку выбранной копией? Текущее состояние будет сохранено в папке Backups.", "Восстановление", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        FlushDraft(); FlushEditor(); IsEnabled = false;
        try
        {
            await writes.Read(() => { db.Restore(d.FileName); return true; });
            edit = null; Blank(); SetDraft(db.Draft ?? new()); HideSearch(); backToSearch = false;
            thumbnails.Clear(); eviction.Clear(); UndoMergeButton.Visibility = GoNote.Visibility = Collapsed;
            section = "pocket"; filter = ""; tab = "feed"; Refresh(); Status.Text = "Библиотека восстановлена";
        }
        catch (Exception e) { Alert(e); }
        finally { IsEnabled = true; }
    }
    async void ImportNotes()
    {
        var d = new OpenFileDialog { Filter = "Markdown и текст|*.md;*.markdown;*.txt", Multiselect = true }; if (d.ShowDialog(this) != true) return;
        try
        {
            var rows = await writes.Read(() => d.FileNames.Select(p => Transfer.Import(db, p)).ToArray());
            OpenRow(new(rows[^1])); Status.Text = "Импортировано файлов — " + rows.Length;
        }
        catch (Exception e) { Alert(e); Refresh(); }
    }
    async void ExportOne()
    {
        FlushEditor(); if (edit is not { } e) return;
        var d = new SaveFileDialog { Filter = "Markdown|*.md|Текст|*.txt", FileName = Transfer.SafeName(e) };
        if (d.ShowDialog(this) != true) return;
        try { await writes.Read(() => { Transfer.Export(db, e, d.FileName); return true; }); Status.Text = "Файл сохранён"; } catch (Exception ex) { Alert(ex); }
    }
    async void ExportAll(string type)
    {
        var d = new OpenFolderDialog { Title = "Куда экспортировать библиотеку" }; if (d.ShowDialog(this) != true) return;
        FlushEditor(); var root = Path.Combine(d.FolderName, "Заметки-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        try
        {
            await writes.Read(() =>
            {
                foreach (var e in db.Index.All())
                {
                    string dir = Path.Combine(root, e.Trash ? "Корзина" : e.Archive ? "Архив" : e.Note ? "Заметки" : "Карман");
                    Directory.CreateDirectory(dir);
                    Transfer.Export(db, e, Path.Combine(dir, $"{e.Date:yyyy-MM-dd} {Transfer.SafeName(e)} {e.Id[..8]}{type}"));
                }
                return true;
            }); Status.Text = "Экспорт завершён";
        }
        catch (Exception ex) { Alert(ex); }
    }
}
