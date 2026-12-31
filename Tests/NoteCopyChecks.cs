namespace Zametki;

public partial class MainWindow
{
    // QA builds never send note data to the Windows clipboard.
    Action<DataObject> TestNoteOutput = _ => throw new InvalidOperationException("Unexpected clipboard output");

    void CheckUnsavedCopy(Task pending)
    {
        var original = ErrorText.Text;
        var button = Named(ErrorPanel, "Скопировать");
        TestNoteOutput = _ => throw new ExternalException("test exception");
        Fire(button);
        Expect(CopyHint.IsVisible && CopyHint.Message.Contains("открытыми") && ErrorPanel.IsVisible &&
            ErrorText.Text == original && !pending.IsCompleted, "copy failure leaves the pending write and recovery controls intact");
        DataObject? result = null;
        TestNoteOutput = data => result = data;
        Fire(button);
        Expect(result?.GetText().Contains(Editor.Text) == true && !CopyHint.IsVisible && ErrorPanel.IsVisible && !pending.IsCompleted,
            "pending content can be copied again without retrying the database write");
    }

    async Task CheckNoteCopy(Entry imageItem, string imageId)
    {
        const string detail = "CLIPBRD_E_CANT_OPEN 0x800401D0 internal error";
        var text = new Entry { Body = "Проверка копирования" };
        var width = Width;
        Width = MinWidth;
        await Frame();
        foreach (var (error, expected) in new (Exception, string)[] {
            (new COMException(detail, unchecked((int)0x800401D0)), "занят"),
            (new ExternalException(detail, unchecked((int)0x800401D4)), "завершить"),
            (new UnauthorizedAccessException(detail), "доступ"),
            (new OutOfMemoryException(detail), "памяти"),
            (new InvalidOperationException(detail), "выделите")
        })
        {
            TestNoteOutput = _ => throw error;
            CopyItem(text);
            await Frame();
            Expect(CopyHint.IsVisible && CopyHint.Message.Contains(expected) && !CopyHint.Message.Contains(detail) &&
                !CopyHint.Message.Contains("0x") && CopyHint.ActualWidth <= ActualWidth && Status.Text != "Скопировано",
                "plain note hint without technical details, " + expected);
        }
        await HistoryShot("note-copy", Surface);
        Fire(CopyHint);
        Expect(!CopyHint.IsVisible, "copy hint dismissible");
        Quick.Text = text.Body;
        Quick.Focus(); Quick.Select(9, 11);
        TestNoteOutput = _ => throw new Exception(detail);
        ApplicationCommands.Copy.Execute(null, Quick);
        Expect(CopyHint.IsVisible && CopyHint.Message.Contains("меньший") && Quick.SelectedText == "копирования" &&
            Quick.IsKeyboardFocused && Quick.Text == text.Body, "quick selection and focus survive unsuccessful copy");
        int calls = 0;
        DataObject? written = null;
        void Accept(DataObject data) { calls++; written = data; }
        TestNoteOutput = Accept;
        ApplicationCommands.Copy.Execute(null, Quick);
        Expect(calls == 1 && written?.GetText() == Quick.SelectedText && !CopyHint.IsVisible && Status.Text == "Скопировано",
            "retry sends only selected text once and clears warning");
        Quick.Text = ""; FlushDraft(); await writes.Drain();
        Width = width;
        NewNote(); Editor.Text = text.Body; Editor.Focus(); Editor.Select(0, 8);
        ToggleFocus(); await Frame();
        TestNoteOutput = _ => throw new COMException(detail, unchecked((int)0x800401D0));
        ApplicationCommands.Copy.Execute(null, Editor); await Frame();
        Expect(CopyHint.IsVisible && !Footer.IsVisible && Editor.SelectedText == "Проверка" && Editor.IsKeyboardFocused,
            "copy hint visible in focus mode without changing the editor selection");
        await HistoryShot("note-focus-copy", Surface);
        ToggleFocus();
        TestNoteOutput = Accept;
        ApplicationCommands.Copy.Execute(null, Editor);
        Expect(calls == 2 && written?.GetText() == "Проверка" && !CopyHint.IsVisible, "editor copy after failed attempt");
        CopyItem(imageItem);
        await WaitUntil(() => calls == 3, "note with attachment not copied");
        Expect(written?.GetText() == imageItem.Plain() && written.ContainsImage() &&
            written.GetData(LocalFormat, false) as string == imageItem.Body, "image, text and original note markup preserved");

        var missing = new Entry { Body = "Текст ![Пример](asset:" + Guid.NewGuid().ToString("N") + ")" };
        CopyItem(missing);
        await WaitUntil(() => calls == 4, "missing attachment fallback not copied");
        Expect(CopyHint.Message.Contains("только текст") && written?.GetText() == missing.Plain() &&
            !written.GetDataPresent(LocalFormat, false), "missing attachment clearly identified without broken markup");
        var broken = Guid.NewGuid().ToString("N");
        await writes.Enqueue(() => db.AddAsset(broken, new byte[] { 1, 2, 3 }));
        CopyItem(new() { Body = "![Пример](asset:" + broken + ")" });
        await WaitUntil(() => CopyHint.Message.Contains("прочитать"), "invalid image advice missing");
        Expect(calls == 4 && !CopyHint.Message.Contains(broken), "invalid image does not overwrite clipboard or expose private details");
        CopyItem(text);
        Expect(calls == 5 && !CopyHint.IsVisible, "successful full note copy clears previous failure");

        ViewImage(imageId);
        await WaitUntil(() => OwnedWindows.OfType<Window>().Any(d => d.Title == "Изображение" && d.IsVisible), "image viewer missing");
        var viewer = OwnedWindows.OfType<Window>().Single(d => d.Title == "Изображение");
        try
        {
            var content = (FrameworkElement)viewer.Content;
            var button = Named(content, "Копировать");
            var hint = ClipWindow.Descendants<NoteCopyHint>(content).Single();
            TestNoteOutput = _ => throw new Exception(detail);
            Fire(button); await Frame();
            Expect(hint.IsVisible && hint.Message.Contains("Сохранить PNG") && !CopyHint.IsVisible, "image copy failure shown in the viewer");
            await HistoryShot("note-image-copy", content);
            TestNoteOutput = Accept;
            Fire(button);
            Expect(calls == 6 && written?.ContainsImage() == true && !hint.IsVisible && viewer.IsVisible,
                "image copy retry keeps viewer open and clears the warning");
        }
        finally { viewer.Close(); }
    }
}
