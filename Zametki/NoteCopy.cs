using System.Windows.Automation;

namespace Zametki;

// The footer can be hidden in focus mode. Keep the warning beside the content
// and separate from the panel for unsaved changes.
internal sealed class NoteCopyHint : Button
{
    readonly TextBlock text = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    public NoteCopyHint()
    {
        SetResourceReference(StyleProperty, typeof(Button));
        SetResourceReference(BackgroundProperty, "Paper");
        SetResourceReference(ForegroundProperty, "Warn");
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var row = new DockPanel();
        var close = new TextBlock { Text = "×", FontSize = 17, Margin = new(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(close, Dock.Right);
        row.Children.Add(close);
        row.Children.Add(text);
        Content = row;
        Visibility = Collapsed;
        Padding = new(16, 7, 16, 7);
        ToolTip = "Закрыть подсказку";
        Click += (_, _) => Message = "";
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
    }
    internal string Message
    {
        get => text.Text;
        set
        {
            text.Text = value;
            AutomationProperties.SetName(this, value);
            Visibility = value.Length == 0 ? Collapsed : Visible;
        }
    }
}

public partial class MainWindow
{
    enum NoteCopyKind { Selection, Entry, Image, Unsaved }

    void EnableNoteCopy(TextBox field)
    {
        // Keyboard shortcuts and the TextBox context menu share this command.
        CommandManager.AddPreviewExecutedHandler(field, (_, e) =>
        {
            if (e.Command != ApplicationCommands.Copy || field.SelectionLength == 0) return;
            e.Handled = true;
            CopyNoteData(NoteCopyKind.Selection, data => data.SetText(field.SelectedText));
        });
    }

    static string CopyAdvice(Exception error, NoteCopyKind kind)
    {
        const int cannotOpen = unchecked((int)0x800401D0);
        const int cannotClose = unchecked((int)0x800401D4);
        const int accessDenied = unchecked((int)0x80070005);
        return error.GetBaseException() switch
        {
            { HResult: cannotOpen } => "Буфер обмена занят. Подождите секунду и повторите копирование.",
            { HResult: cannotClose } => "Не удалось завершить копирование. Перед вставкой скопируйте ещё раз.",
            { HResult: accessDenied } => "Windows не разрешила доступ к буферу обмена. Проверьте, работает ли копирование в другой программе.",
            OutOfMemoryException => "Не хватает памяти. Закройте лишние программы и повторите копирование.",
            _ when kind == NoteCopyKind.Image => "Не удалось скопировать изображение. Нажмите «Сохранить PNG» и вставьте файл.",
            _ when kind == NoteCopyKind.Unsaved => "Не удалось скопировать данные. Оставьте «Заметки» открытыми и нажмите «Скопировать» ещё раз.",
            _ when kind == NoteCopyKind.Entry => "Не удалось скопировать запись. Откройте её, выделите нужный текст и нажмите Ctrl + C.",
            _ => "Не удалось скопировать текст. Попробуйте выделить меньший фрагмент и нажмите Ctrl + C."
        };
    }

    bool CopyNoteData(NoteCopyKind kind, Action<DataObject> prepare, NoteCopyHint? localHint = null)
    {
        var hint = localHint ?? CopyHint;
        try
        {
            var data = new DataObject();
            prepare(data);
#if QA
            TestNoteOutput(data);
#else
            Clipboard.SetDataObject(data, true);
#endif
            hint.Message = "";
            if (localHint == null) Status.Text = "Скопировано";
            return true;
        }
        catch (Exception error)
        {
            if (localHint == null && Status.Text == "Скопировано") Status.Text = "";
            hint.Message = CopyAdvice(error, kind);
            return false;
        }
    }
}
