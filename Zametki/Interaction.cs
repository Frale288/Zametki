namespace Zametki;

public partial class MainWindow
{
    readonly TextBlock EditorMeta = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TranslateTransform underline = new(), glintX = new(), edgeY = new();
    internal static readonly MotionCurve Out = new(.23, 1, .32, 1), Move = new(.77, 0, .175, 1);
    // WPF's IEasingFunction uses normalized elapsed time, not the Bezier parameter.
    internal sealed class MotionCurve(double x1, double y1, double x2, double y2) : IEasingFunction
    {
        static double At(double u, double a, double b) => 3 * u * (1 - u) * ((1 - u) * a + u * b) + u * u * u;
        public double Ease(double t)
        {
            if (t is <= 0 or >= 1) return t;
            double lo = 0, hi = 1;
            for (int i = 0; i < 13; i++)
            {
                double mid = (hi + lo) / 2;
                if (At(mid, x1, x2) < t) lo = mid; else hi = mid;
            }
            return At((hi + lo) / 2, y1, y2);
        }
    }
    void To(Animatable target, DependencyProperty prop, double end, int ms, bool moving = false, double? origin = null)
    {
        double current = (double)target.GetValue(prop);
        double from = Math.Abs(current - end) > .0001 ? current : origin ?? current;
        target.BeginAnimation(prop, null);
        target.SetValue(prop, end);
        if (!motion || !IsVisible || Math.Abs(end - from) < .001) return;
        target.BeginAnimation(prop, new DoubleAnimation(from, end, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = moving ? Move : Out,
            FillBehavior = FillBehavior.Stop
        }, HandoffBehavior.SnapshotAndReplace);
    }
    void Fade(UIElement element, int ms, double from = .45)
    {
        if (!motion || !IsVisible) return;
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(element.Opacity < .999 ? element.Opacity : from, 1, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = Out,
            FillBehavior = FillBehavior.Stop
        }, HandoffBehavior.SnapshotAndReplace);
    }
    void Header()
    {
        if (WindowLabel == null) return;
        WindowLabel.Text = searching ? "Поиск" : library ? "Заметки" : "Быстрый карман";
        SearchButton.Visibility = searching ? Collapsed : Visible;
        SearchHint.Visibility = ActualWidth < 637 ? Collapsed : Visible;
        SearchLabel.Visibility = ActualWidth < 575 ? Collapsed : Visible;
        ModeButton.Visibility = searching ? Collapsed : Visible;
        Maximize.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        Maximize.ToolTip = WindowState == WindowState.Maximized ? "Восстановить" : "Развернуть";
        ModeArrow.Text = library ? "\uE70F" : "\uE72A";
        AttachLabel.Visibility = DraftImages.Children.Count > 0 ? Collapsed : Visible;
        if (!library && !searching && ActualWidth < 558 && Status.Text.StartsWith("Esc   Сохранить")) Status.Text = "Esc   Сохранить и скрыть";
        else if (!library && !searching && ActualWidth >= 558 && Status.Text == "Esc   Сохранить и скрыть") Status.Text += "        " + Hint("next").Replace(" + ", "+") + "   Ещё мысль";
    }
    void FormatVisibility()
    {
        bool show = Editor.SelectionLength > 0 && Editor.IsKeyboardFocusWithin && !preview && !focusMode;
        FormatBar.Visibility = show ? Visible : Collapsed;
        Toolbar.Visibility = show ? Hidden : Visible;
    }
    void InitInteraction()
    {
        TabLine.RenderTransform = underline; Glint.RenderTransform = glintX; PageMark.RenderTransform = edgeY;
        SourceInitialized += (_, _) => Header();
        StateChanged += (_, _) => Header();
        Tabs.Loaded += (_, _) => MoveTab();
        foreach (var list in new[] { Feed, Rows, Results })
        {
            list.SelectionChanged += (_, e) =>
            {
                if (updating || !motion || !list.IsVisible || e.AddedItems.Count != 1 || e.RemovedItems.Count != 1) return;
                if (list.ItemContainerGenerator.ContainerFromItem(e.AddedItems[0]) is not ListBoxItem next ||
                    list.ItemContainerGenerator.ContainerFromItem(e.RemovedItems[0]) is not ListBoxItem old) return;
                if (next.Template.FindName("marker", next) is not Border mark) return;
                double travel = old.TranslatePoint(new Point(), next).Y;
                if (old.Template.FindName("marker", old) is Border { RenderTransform: TranslateTransform t }) travel += t.Y;
                var shift = new TranslateTransform(); mark.RenderTransform = shift;
                To(shift, TranslateTransform.YProperty, 0, 100, true, Math.Clamp(travel, -104, 104));
            };
            list.PreviewKeyDown += (_, e) =>
            {
                if (list.SelectedItem is not Row { Item: { } selected }) return;
                if (e.Key == Key.Apps || e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)
                {
                    e.Handled = true; Actions(selected, list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) as FrameworkElement ?? list);
                }
                else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; CopyItem(selected); }
            };
        }
        Quick.TextChanged += (_, _) => AttachLabel.Visibility = DraftImages.Children.Count > 0 ? Collapsed : Visible;
        MouseMove += (_, e) =>
        {
            if (!depth || !IsVisible || e.StylusDevice != null || Mouse.LeftButton == MouseButtonState.Pressed) return;
            var p = e.GetPosition(this);
            To(glintX, TranslateTransform.XProperty, Math.Clamp(p.X - 95, -80, ActualWidth - 110), 160);
        };
        AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (!motion) return;
            DependencyObject? item = e.OriginalSource as DependencyObject;
            while (item is Visual && item is not Button) item = VisualTreeHelper.GetParent(item);
            if (item is not Button b) return;
            if (b.RenderTransform is not ScaleTransform { IsFrozen: false } scale)
            {
                scale = new(); b.RenderTransform = scale; b.RenderTransformOrigin = new(.5, .5);
                b.LostMouseCapture += (_, _) => Press(scale, 1);
            }
            Press(scale, .97);
        }), true);
    }
    void Press(ScaleTransform s, double value)
    {
        To(s, ScaleTransform.ScaleXProperty, value, 100); To(s, ScaleTransform.ScaleYProperty, value, 100);
    }
    void MoveTab()
    {
        if (!Tabs.IsLoaded) return;
        var b = Tabs.Children.OfType<Button>().First(button => (string)button.Tag == tab);
        if (b.ActualWidth < 20) return;
        TabLine.Width = b.ActualWidth - 20;
        To(underline, TranslateTransform.XProperty, b.TranslatePoint(new Point(), Tabs).X, 145, true);
    }
    void MenuMotion(ContextMenu menu)
    {
        if (!motion) return;
        menu.RenderTransformOrigin = new(0, 0);
        var scale = new ScaleTransform(.97, .97); menu.RenderTransform = scale;
        Press(scale, 1); Fade(menu, 150);
    }
    void LinkPage()
    {
        if (!library || !motion || !IsVisible) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (!PageMark.IsVisible) return;
            double start = 44;
            if (Rows.SelectedItem != null && Rows.ItemContainerGenerator.ContainerFromItem(Rows.SelectedItem) is ListBoxItem li && li.IsVisible)
                start = li.TranslatePoint(new Point(0, li.ActualHeight * .5), Library).Y - 84;
            To(edgeY, TranslateTransform.YProperty, 0, 200, true, start);
        });
    }
    void InsertMotion()
    {
        if (!motion) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            for (int i = 0; i < Math.Min(16, Feed.Items.Count); i++)
            {
                if (Feed.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem item) break;
                if (i == 0) { Fade(item, 160); continue; }
                var trans = item.RenderTransform as TranslateTransform;
                if (trans == null || trans.IsFrozen) item.RenderTransform = trans = new();
                To(trans, TranslateTransform.YProperty, 0, 160, false, -Math.Min(36, item.ActualHeight));
            }
        });
    }
    // Only the light-catching rim and shadow move. Input and text are live at full size.
    void AnimateIn(FrameworkElement el)
    {
        if (!motion || !IsVisible) return;
        if (el == Surface || el == Capture || el == Library || el == EditPanel)
        {
            Fade(GlassEdge, 160, .25); Fade(Shine, 160, .35);
            if (!depth) return;
            var zoom = GlassEdge.RenderTransform as ScaleTransform;
            if (zoom == null || zoom.IsFrozen)
            {
                GlassEdge.RenderTransformOrigin = new(.5, .5); GlassEdge.RenderTransform = zoom = new ScaleTransform();
            }
            To(zoom, ScaleTransform.ScaleXProperty, 1, 160, false, .97);
            To(zoom, ScaleTransform.ScaleYProperty, 1, 160, false, .97);
            if (el == Library) LinkPage();
        }
        else if (el != Feed) Fade(el, 125, .78);
    }
}