using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace B01PDF;

public partial class MainWindow
{
    private sealed class Preferences
    {
        public bool Korean { get; set; }
        public bool Light { get; set; }
        public bool Remember { get; set; } = true;
        public bool Sharp { get; set; }
        public bool HideNoteIcons { get; set; }
        public bool Sidebar { get; set; } = true;
        public double SidebarWidth { get; set; } = 190;
        public double ThumbnailSize { get; set; } = 150;
        public int Mode { get; set; }
        public double Zoom { get; set; } = 100;
        public string Fit { get; set; } = "page";
        public Dictionary<string, int> Positions { get; set; } = new();
        public Dictionary<string, double> Offsets { get; set; } = new();
        public Dictionary<string, string> Shortcuts { get; set; } = new();
    }

    private Preferences preferences = new();
    private static readonly string PreferencesPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "B01PDF", "settings.json");
    private static readonly Dictionary<string, string> DefaultShortcuts = new()
    {
        ["Open"] = "Ctrl+O", ["Settings"] = "Ctrl+OemComma", ["Print"] = "Ctrl+P",
        ["Save"] = "Ctrl+S", ["Save As"] = "Ctrl+Shift+S", ["Fit Page"] = "Ctrl+D0", ["Fit Width"] = "Ctrl+D9",
        ["100%"] = "Ctrl+D1", ["200%"] = "Ctrl+D2", ["300%"] = "Ctrl+D3", ["50%"] = "Ctrl+Oem3",
        ["Zoom In"] = "Ctrl+OemPlus", ["Zoom Out"] = "Ctrl+OemMinus", ["1 Page"] = "Alt+D1",
        ["2 Pages"] = "Alt+D2", ["Scroll"] = "Alt+D3", ["Sidebar"] = "F9", ["Quit"] = "Ctrl+Q"
    };

    private void RestorePreferences()
    {
        try
        {
            string legacy = Path.Combine(AppContext.BaseDirectory, "settings.json");
            string source = File.Exists(PreferencesPath) ? PreferencesPath : legacy;
            if (File.Exists(source)) preferences = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(source)) ?? new Preferences();
        }
        catch (Exception ex) { Status.Text = "Could not load settings: " + ex.Message; }
        ApplyTheme(preferences.Light);
        ApplyLanguage();
        zoom = Math.Clamp(double.IsFinite(preferences.Zoom) ? preferences.Zoom : 100, 10, 400);
        fit = preferences.Fit is "page" or "width" ? preferences.Fit : "";
        Mode.SelectedIndex = Math.Clamp(preferences.Mode, 0, 2);
        sidebarWidth = Math.Clamp(preferences.SidebarWidth, 105, 620);
        SideColumn.Width = new GridLength(sidebarWidth);
        SidebarThumbnailSlider.Value = Math.Clamp(preferences.ThumbnailSize, 65, 210);
        if (!preferences.Sidebar && SideColumn.Width.Value > 0) SidebarClick(this, new RoutedEventArgs());
    }

    private void RememberPosition()
    {
        if (!preferences.Remember || document == null) return;
        preferences.Positions[path] = current;
        preferences.Offsets[path] = SingleScroll.VerticalOffset;
    }

    private void SavePreferences()
    {
        if (verificationReport != null) return;
        RememberPosition();
        preferences.Light = light;
        preferences.Zoom = zoom;
        preferences.Fit = fit;
        preferences.Mode = Mode.SelectedIndex;
        preferences.Sidebar = SideColumn.Width.Value > 0;
        preferences.SidebarWidth = preferences.Sidebar ? SideColumn.ActualWidth : sidebarWidth;
        preferences.ThumbnailSize = SidebarThumbnailSlider.Value;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PreferencesPath)!);
            string temp = PreferencesPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(preferences, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, PreferencesPath, true);
        }
        catch (Exception ex) { Error(new IOException("Could not save settings: " + ex.Message)); }
    }

    private Window Dialog(string title, double width, double height)
    {
        var window = new Window
        {
            Owner = this, Title = L(title), Width = width, Height = height,
            MinWidth = 320, MinHeight = 220, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            FontFamily = FontFamily, FontSize = 13, ShowInTaskbar = false
        };
        window.Resources.MergedDictionaries.Add(Resources);
        window.SetResourceReference(BackgroundProperty, "Panel");
        window.SetResourceReference(ForegroundProperty, "Text");
        InstallDialogChrome(window);
        return window;
    }

    private Button ActionButton(string label, Action action)
    {
        var button = new Button { Content = L(label), Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(3) };
        button.Click += (_, _) => action();
        return button;
    }

    private void SettingsClick(object s, RoutedEventArgs e)
    {
        var window = Dialog("Settings", 465, 680);
        var dock = new DockPanel { Margin = new Thickness(18) };
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(footer, Dock.Bottom);
        dock.Children.Add(footer);
        var content = new StackPanel();
        dock.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        void Label(string text) => content.Children.Add(new TextBlock { Text = L(text), Margin = new Thickness(0, 12, 0, 5), FontWeight = FontWeights.SemiBold });
        Label("Language");
        var language = new ComboBox { ItemsSource = new[] { "English", "한국어" }, SelectedIndex = preferences.Korean ? 1 : 0 };
        content.Children.Add(language);
        Label("Appearance");
        var theme = new ComboBox { ItemsSource = new[] { L("Dark"), L("Light") }, SelectedIndex = light ? 1 : 0 };
        content.Children.Add(theme);
        Label("Image filter");
        var filter = new ComboBox { ItemsSource = new[] { L("Original"), L("Sharp") }, SelectedIndex = preferences.Sharp ? 1 : 0 };
        content.Children.Add(filter);
        var remember = new CheckBox { Content = L("Remember last page position"), IsChecked = preferences.Remember, Margin = new Thickness(0, 14, 0, 5) };
        content.Children.Add(remember);
        var hideNotes = new CheckBox { Content = L("Hide note icons"), IsChecked = preferences.HideNoteIcons, Margin = new Thickness(0, 10, 0, 5) };
        content.Children.Add(hideNotes);
        content.Children.Add(new TextBlock { Text = L("Restore the last page when reopening a PDF."), TextWrapping = TextWrapping.Wrap });
        Label("Keyboard shortcuts");
        var editors = new Dictionary<string, TextBox>();
        foreach (var entry in DefaultShortcuts)
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var editor = new TextBox { Width = 144, IsReadOnly = true, Text = preferences.Shortcuts.GetValueOrDefault(entry.Key, entry.Value) };
            editor.PreviewKeyDown += (_, keyEvent) =>
            {
                var key = keyEvent.Key == Key.System ? keyEvent.SystemKey : keyEvent.Key;
                if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift) return;
                try
                {
                    editor.Text = key == Key.Back && Keyboard.Modifiers == ModifierKeys.None ? "" : new KeyGestureConverter().ConvertToInvariantString(new KeyGesture(key, Keyboard.Modifiers)) ?? "";
                }
                catch (NotSupportedException) { }
                catch (ArgumentException) { }
                keyEvent.Handled = true;
            };
            editors[entry.Key] = editor;
            DockPanel.SetDock(editor, Dock.Right);
            row.Children.Add(editor);
            row.Children.Add(new TextBlock { Text = L(entry.Key), VerticalAlignment = VerticalAlignment.Center });
            content.Children.Add(row);
        }
        content.Children.Add(ActionButton("Restore Default Shortcuts", () => { foreach (var entry in DefaultShortcuts) editors[entry.Key].Text = entry.Value; }));
        Label("Updates");
        content.Children.Add(new TextBlock { Text = "B01PDF 2.0.01", Margin = new Thickness(0, 0, 0, 6) });
        content.Children.Add(ActionButton("Check for Updates", () =>
        {

            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/be0-1/b01-pdf/releases/latest") { UseShellExecute = true }); }
            catch (Exception ex) { Error(ex); }
        }));
        footer.Children.Add(ActionButton("Cancel", () => window.DialogResult = false));
        footer.Children.Add(ActionButton("OK", () =>
        {
            var assigned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var value in editors.Values)
            {
                if (value.Text.Length == 0) continue;
                if (!assigned.Add(value.Text) || value.Text is "Left" or "Right" or "Up" or "Down" or "PageUp" or "PageDown" or "Home" or "End")
                {
                    Ask(L("Keyboard shortcuts"), L("Invalid or conflicting shortcut: ") + value.Text, "OK");
                    return;
                }
            }
            preferences.Shortcuts = editors.ToDictionary(x => x.Key, x => x.Value.Text);
            preferences.Remember = remember.IsChecked == true;
            if (!preferences.Remember) { preferences.Positions.Clear(); preferences.Offsets.Clear(); }
            preferences.Sharp = filter.SelectedIndex == 1;
            preferences.HideNoteIcons = hideNotes.IsChecked == true;
            preferences.Korean = language.SelectedIndex == 1;
            ApplyLanguage();
            ApplyTheme(theme.SelectedIndex == 1);
            if (document != null) ResetPages();
            else Refresh();
            SavePreferences();
            window.DialogResult = true;
        }));
        window.Content = dock;
        window.ShowDialog();
    }

    private bool HandleShortcut(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        foreach (var entry in DefaultShortcuts)
        {
            string gestureText = preferences.Shortcuts.GetValueOrDefault(entry.Key, entry.Value);
            if (string.IsNullOrEmpty(gestureText)) continue;
            KeyGesture? gesture;
            try { gesture = new KeyGestureConverter().ConvertFromInvariantString(gestureText) as KeyGesture; }
            catch (NotSupportedException) { continue; }
            catch (ArgumentException) { continue; }
            if (gesture == null || gesture.Key != key || gesture.Modifiers != Keyboard.Modifiers) continue;
            switch (entry.Key)
            {
                case "Open": OpenClick(this, e); break;
                case "Settings": SettingsClick(this, e); break;
                case "Print": PrintClick(this, e); break;
                case "Save": SaveCurrentClick(this, e); break;
                case "Save As": SaveClick(this, e); break;
                case "Fit Page": SetFit("page"); break;
                case "Fit Width": SetFit("width"); break;
                case "100%": ChangeZoom(100); break;
                case "200%": ChangeZoom(200); break;
                case "300%": ChangeZoom(300); break;
                case "50%": ChangeZoom(50); break;
                case "Zoom In": Step(1); break;
                case "Zoom Out": Step(-1); break;
                case "1 Page": Mode.SelectedIndex = 0; break;
                case "2 Pages": Mode.SelectedIndex = 1; break;
                case "Scroll": Mode.SelectedIndex = 2; break;
                case "Sidebar": SidebarClick(this, e); break;
                case "Quit": Close(); break;
            }
            return true;
        }
        return false;
    }

    private string[]? verificationImageFiles;
    private void EditorClick(object s, RoutedEventArgs e)
    {
        if (document == null) { Ask("B01PDF", L("Open a PDF first."), "OK"); return; }
        PdfDocument original = document;
        PdfDocument working;
        try { working = original.CopyForEditing(); }
        catch (Exception ex) { Error(ex); return; }
        int originalPage = current;
        bool originalDirty = dirty;
        bool saved = false;
        CancelRenders();
        document = working;
        ResetPages();
        var window = Dialog("PDF Editor", 825, 650);
        var dock = new DockPanel { Margin = new Thickness(14) };
        var controls = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(controls, Dock.Top);
        dock.Children.Add(controls);
        var rows = new ListBox { SelectionMode = SelectionMode.Single };
        rows.SetResourceReference(BackgroundProperty, "Canvas");
        ScrollViewer.SetHorizontalScrollBarVisibility(rows, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetVirtualizationMode(rows, VirtualizationMode.Standard);
        var rowStyle = new Style(typeof(ListBoxItem));
        rowStyle.Setters.Add(new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Left));
        rowStyle.Setters.Add(new Setter(PaddingProperty, new Thickness(0)));
        rowStyle.Setters.Add(new Setter(MarginProperty, new Thickness(0)));
        rowStyle.Setters.Add(new Setter(FocusableProperty, false));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        rowStyle.Setters.Add(new Setter(TemplateProperty, new ControlTemplate(typeof(ListBoxItem)) { VisualTree = presenter }));
        rows.ItemContainerStyle = rowStyle;

        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        dock.Children.Add(footer);
        var slider = new Slider { Minimum = 85, Maximum = 210, Value = 135, Width = 145, TickFrequency = 5, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
        var buttonPanel = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(buttonPanel, Dock.Right);
        footer.Children.Add(buttonPanel);
        buttonPanel.Children.Add(ActionButton("Cancel", window.Close));
        var save = ActionButton("Save", () =>
        {
            saved = true;
            window.Close();
        });
        save.Background = new SolidColorBrush(Color.FromRgb(84, 104, 231));
        save.Foreground = Brushes.White;
        buttonPanel.Children.Add(save);
        var sizePanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        sizePanel.Children.Add(new TextBlock { Text = L("Thumbnail size"), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        sizePanel.Children.Add(slider);
        footer.Children.Add(sizePanel);
        var editorGrid = new Grid();
        editorGrid.Children.Add(rows);
        var insertionOverlay = new Canvas { IsHitTestVisible = false };
        var insertionBar = new Border { Width = 3, Background = new SolidColorBrush(Color.FromRgb(84, 104, 231)), CornerRadius = new CornerRadius(1.5), Visibility = Visibility.Collapsed };
        insertionOverlay.Children.Add(insertionBar);
        editorGrid.Children.Add(insertionOverlay);
        dock.Children.Add(editorGrid);

        int selected = current;
        CancellationTokenSource? imageImport = null;
        var realized = new HashSet<Button>();
        Point dragOrigin = new();
        const string dragFormat = "B01PDF.Editor.PageIndex";
        Button? dragSource = null;
        bool dragging = false;
        void MoveTo(int source, int target)
        {
            if (source == target || source < 0 || source >= pages.Length || target < 0 || target >= pages.Length) return;
            Edit(() => { document.MovePage(source, target); current = target; });
            selected = current;
            Reload();
        }
        void UpdateSelection()
        {
            foreach (var button in realized)
            {
                bool isSelected = button.DataContext is PageEntry page && page.Index == selected;
                button.Background = isSelected ? new SolidColorBrush(Color.FromRgb(84, 104, 231)) : Brushes.Transparent;
                if (isSelected) button.Foreground = Brushes.White;
                else button.SetResourceReference(ForegroundProperty, "Text");
            }
        }
        void Reload()
        {
            if (imageImport != null) return;
            double width = slider.Value;
            int columns = Math.Max(1, (int)((Math.Max(300, rows.ActualWidth) - 12) / (width + 18)));
            var card = new FrameworkElementFactory(typeof(Button));
            card.SetValue(WidthProperty, width + 16);

            card.SetValue(CursorProperty, Cursors.Hand);
            card.SetValue(PaddingProperty, new Thickness(4));
            card.SetValue(MarginProperty, new Thickness(2));
            card.AddHandler(LoadedEvent, new RoutedEventHandler((sender, _) =>
            {
                if (sender is Button button) { realized.Add(button); UpdateSelection(); }
            }));
            card.AddHandler(UnloadedEvent, new RoutedEventHandler((sender, _) =>
            {
                if (sender is Button button) realized.Remove(button);
            }));
            card.AddHandler(Button.ClickEvent, new RoutedEventHandler((sender, _) =>
            {
                if (sender is Button { DataContext: PageEntry page })
                {
                    selected = page.Index;
                    UpdateSelection();
                }
            }));
            card.AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((sender, e) =>
            {
                dragOrigin = e.GetPosition(rows);
                if (sender is Button { DataContext: PageEntry page } button) { dragSource = button; selected = page.Index; UpdateSelection(); }
            }));
            card.AddHandler(PreviewMouseMoveEvent, new MouseEventHandler((sender, e) =>
            {
                if (dragging || e.LeftButton != MouseButtonState.Pressed || sender is not Button { DataContext: PageEntry page } cardButton || cardButton != dragSource) return;
                Point position = e.GetPosition(rows);
                if (Math.Abs(position.X - dragOrigin.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(position.Y - dragOrigin.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                var data = new DataObject(dragFormat, page.Index);
                dragging = true;
                try { DragDrop.DoDragDrop(cardButton, data, DragDropEffects.Move); }
                finally { dragging = false; dragSource = null; insertionBar.Visibility = Visibility.Collapsed; UpdateSelection(); }
                e.Handled = true;
            }));
            var stack = new FrameworkElementFactory(typeof(StackPanel));
            var image = new FrameworkElementFactory(typeof(Image));
            image.SetValue(WidthProperty, width);
            image.SetValue(HeightProperty, width * 1.42);
            image.SetValue(Image.StretchProperty, Stretch.Uniform);
            image.AddHandler(LoadedEvent, new RoutedEventHandler(ThumbnailLoaded));
            image.AddHandler(UnloadedEvent, new RoutedEventHandler(ImageUnloaded));
            stack.AppendChild(image);
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            text.SetValue(MarginProperty, new Thickness(0, 6, 0, 2));
            text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Number") { StringFormat = L("Page") + " {0}" });
            stack.AppendChild(text);
            card.AppendChild(stack);
            var items = new FrameworkElementFactory(typeof(ItemsControl));
            items.SetBinding(ItemsControl.ItemsSourceProperty, new System.Windows.Data.Binding());
            var horizontal = new FrameworkElementFactory(typeof(StackPanel));
            horizontal.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            items.SetValue(ItemsControl.ItemsPanelProperty, new ItemsPanelTemplate(horizontal));
            items.SetValue(ItemsControl.ItemTemplateProperty, new DataTemplate { VisualTree = card });
            rows.ItemTemplate = new DataTemplate { VisualTree = items };
            rows.ItemsSource = pages.Chunk(columns).ToArray();
            if (rows.Items.Count > 0) rows.ScrollIntoView(rows.Items[Math.Clamp(selected / columns, 0, rows.Items.Count - 1)]);
        }
        (int Slot, Rect Bounds, bool After)? FindInsertion(Point point)
        {
            var candidates = realized.Where(button => button.IsLoaded && button.DataContext is PageEntry)
                .Select(button =>
                {
                    var origin = button.TranslatePoint(new Point(0, 0), editorGrid);
                    return (Page: (PageEntry)button.DataContext, Bounds: new Rect(origin, new Size(button.ActualWidth, button.ActualHeight)));
                })
                .Where(item => item.Bounds.Bottom > 0 && item.Bounds.Top < editorGrid.ActualHeight)
                .ToArray();
            if (candidates.Length == 0) return null;
            double VerticalDistance(Rect rect) => Math.Max(0, Math.Max(rect.Top - point.Y, point.Y - rect.Bottom));
            double HorizontalDistance(Rect rect) => Math.Max(0, Math.Max(rect.Left - point.X, point.X - rect.Right));
            var closest = candidates.OrderBy(item => VerticalDistance(item.Bounds))
                .ThenBy(item => HorizontalDistance(item.Bounds)).First();
            bool after = point.X >= closest.Bounds.Left + closest.Bounds.Width / 2;
            return (closest.Page.Index + (after ? 1 : 0), closest.Bounds, after);
        }
        rows.AllowDrop = true;
        rows.PreviewDragOver += (_, e) =>
        {
            if (!e.Data.GetDataPresent(dragFormat)) return;
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
            Point point = e.GetPosition(editorGrid);
            if (FindInsertion(point) is { } location)
            {
                Canvas.SetLeft(insertionBar, (location.After ? location.Bounds.Right + 2 : location.Bounds.Left - 2) - 1.5);
                Canvas.SetTop(insertionBar, location.Bounds.Top + 3);
                insertionBar.Height = Math.Max(8, location.Bounds.Height - 6);
                insertionBar.Visibility = Visibility.Visible;
            }
            else insertionBar.Visibility = Visibility.Collapsed;
            if (FindEditorScrollViewer(rows) is ScrollViewer scroller)
            {
                if (point.Y < 28) scroller.LineUp();
                else if (point.Y > rows.ActualHeight - 28) scroller.LineDown();
            }
        };
        rows.PreviewDragLeave += (_, e) =>
        {
            if (!new Rect(new Size(rows.ActualWidth, rows.ActualHeight)).Contains(e.GetPosition(rows)))
                insertionBar.Visibility = Visibility.Collapsed;
        };
        rows.PreviewDrop += (_, e) =>
        {
            if (e.Data.GetData(dragFormat) is not int source) return;
            e.Handled = true;
            insertionBar.Visibility = Visibility.Collapsed;
            if (FindInsertion(e.GetPosition(editorGrid)) is { } location)
                MoveTo(source, InsertionDestination(source, location.Slot, pages.Length));
        };
        void Run(Action action)
        {
            current = Math.Clamp(selected, 0, pages.Length - 1);
            action();
            selected = current;
            Reload();
        }
        controls.Children.Add(ActionButton("Add blank", () => Run(() => AddClick(this, new RoutedEventArgs()))));
        controls.Children.Add(ActionButton("Import PDF", () => Run(() => ImportClick(this, new RoutedEventArgs()))));
        var imageStatus = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 0, 0) };
        controls.Children.Add(ActionButton("Add images", async () =>
        {
            if (imageImport != null) return;
            string[] files;
            if (verificationImageFiles != null) files = verificationImageFiles;
            else
            {
                var chooser = new Microsoft.Win32.OpenFileDialog { Filter = L("Image files") + " (*.jpg, *.jpeg, *.png)|*.jpg;*.jpeg;*.png", Multiselect = true, CheckFileExists = true };
                if (chooser.ShowDialog(window) != true) return;
                files = chooser.FileNames;
            }
            int insertAt = Math.Clamp(selected + 1, 0, pages.Length);
            using var cancellation = new CancellationTokenSource();
            imageImport = cancellation;
            controls.IsEnabled = false;
            rows.IsEnabled = false;
            footer.IsEnabled = false;
            resizeTimer.Stop();
            sidebarTimer.Stop();
            CancelRenders();
            window.Focus();
            imageStatus.Text = $"{L("Adding images")} 0/{files.Length} · {L("ESC to cancel")}";
            var progress = new Progress<int>(count => { if (imageImport == cancellation) imageStatus.Text = $"{L("Adding images")} {count}/{files.Length} · {L("ESC to cancel")}"; });
            try
            {
                await Task.Run(() => working.InsertImages(insertAt, files, cancellation.Token, progress));
                dirty = true;
                current = selected = insertAt;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Error(new IOException(L("Image import failed") + ": " + ex.Message, ex)); }
            finally
            {
                imageImport = null;
                controls.IsEnabled = rows.IsEnabled = footer.IsEnabled = true;
                imageStatus.Text = "";
                ResetPages();
                Reload();
            }
        }));
        window.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && imageImport != null) { imageImport.Cancel(); e.Handled = true; } };
        window.Closing += (_, e) => { if (imageImport != null) { imageImport.Cancel(); e.Cancel = true; } };
        controls.Children.Add(imageStatus);
        controls.Children.Add(ActionButton("Delete", () => Run(() => DeleteClick(this, new RoutedEventArgs()))));
        controls.Children.Add(ActionButton("↑ Move up", () => Run(() =>
        {
            if (current > 0) Edit(() => { document.MovePage(current, current - 1); current--; });
        })));
        controls.Children.Add(ActionButton("↓ Move down", () => Run(() =>
        {
            if (current < pages.Length - 1) Edit(() => { document.MovePage(current, current + 1); current++; });
        })));
        var resize = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
        resize.Tick += (_, _) => { resize.Stop(); Reload(); };
        void QueueReload() { resize.Stop(); resize.Start(); }
        slider.ValueChanged += (_, _) => QueueReload();
        rows.SizeChanged += (_, _) => QueueReload();
        window.Content = dock;
        window.Loaded += (_, _) => Reload();
        try { window.ShowDialog(); }
        finally
        {
            resize.Stop();
            CancelRenders();
            if (saved)
            {
                original.Dispose();
                current = Math.Clamp(selected, 0, document.Count - 1);
            }
            else
            {
                working.Dispose();
                document = original;
                dirty = originalDirty;
                current = originalPage;
            }
            ResetPages();
        }
    }
    internal static int InsertionDestination(int source, int slot, int count)
    {
        return Math.Clamp(slot > source ? slot - 1 : slot, 0, count - 1);
    }
    private static ScrollViewer? FindEditorScrollViewer(DependencyObject root)
    {
        if (root is ScrollViewer viewer) return viewer;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindEditorScrollViewer(VisualTreeHelper.GetChild(root, i)) is ScrollViewer child) return child;
        return null;
    }
    private void UpdateNoteCount()
    {
        if (NotesButton == null) return;
        if (document == null) { NotesButton.Header = L("Notes"); return; }
        try
        {
            int count = document.Notes(current).Count;
            NotesButton.Header = count == 0 ? L("Notes") : $"{L("Notes")} ({count})";
        }
        catch { NotesButton.Header = L("Notes"); }
    }

    private void NotesClick(object s, RoutedEventArgs e)
    {
        if (document == null) return;
        var window = Dialog($"{L("PDF Notes")} — {L("Page")} {current + 1}", 560, 440);
        var dock = new DockPanel { Margin = new Thickness(12) };
        var buttons = new WrapPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        dock.Children.Add(buttons);
        var list = new ListBox { Width = 180, DisplayMemberPath = "Text" };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        DockPanel.SetDock(list, Dock.Left);
        dock.Children.Add(list);
        var editor = new TextBox { AcceptsReturn = true, VerticalContentAlignment = VerticalAlignment.Top, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(10, 0, 0, 0) };
        dock.Children.Add(editor);
        Point? location = noteLocationPage == current ? noteLocation : null;
        noteLocation = null;
        noteLocationPage = -1;
        var notes = new List<(int Index, string Text)>();
        void Reload(int selection = 0)
        {
            notes = document.Notes(current);
            list.ItemsSource = notes.Select((note, index) => new { Text = $"{L("Note")} {index + 1}: {note.Text.Replace("\n", " ")[..Math.Min(note.Text.Length, 20)]}" }).ToArray();
            list.SelectedIndex = Math.Clamp(selection, -1, notes.Count - 1);
            if (list.SelectedIndex < 0) editor.Clear();
        }
        list.SelectionChanged += (_, _) => { if (list.SelectedIndex >= 0 && list.SelectedIndex < notes.Count) editor.Text = notes[list.SelectedIndex].Text; };
        buttons.Children.Add(ActionButton("New", () => { list.SelectedIndex = -1; editor.Clear(); editor.Focus(); }));
        buttons.Children.Add(ActionButton("Save Note", () =>
        {
            if (string.IsNullOrWhiteSpace(editor.Text)) return;
            int index = list.SelectedIndex;
            string value = editor.Text;
            Edit(() => { if (index < 0) document.AddNote(current, value, location); else document.ChangeNote(current, notes[index].Index, value); });
            Reload(index < 0 ? notes.Count : index);
        }));
        buttons.Children.Add(ActionButton("Delete", () =>
        {
            if (list.SelectedIndex < 0) return;
            int index = list.SelectedIndex;
            if (Ask(L("PDF Notes"), L("Delete this note?"), "Delete", "Cancel") != 0) return;
            Edit(() => document.ChangeNote(current, notes[index].Index, null));
            Reload();
        }));
        buttons.Children.Add(ActionButton("Close", window.Close));
        window.Content = dock;
        try { Reload(location.HasValue ? -1 : 0); window.ShowDialog(); }
        catch (Exception ex) { Error(ex); }
    }

    internal void VerifyUi(string file, string report)
    {
        verificationReport = report;
        File.AppendAllText(report, "Starting UI verification\n");
        Show();
        var frame = new System.Windows.Threading.DispatcherFrame();
        Dispatcher.BeginInvoke(() => frame.Continue = false, System.Windows.Threading.DispatcherPriority.Background);
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        UpdateLayout();
        Open(file);
        UpdateLayout();
        if (document == null || pages.Length != 2) throw new InvalidOperationException("Viewer did not open the edited fixture.");
        if (AppTitle.Text != Path.GetFileNameWithoutExtension(file) || Title != AppTitle.Text) throw new InvalidOperationException("Document title failed.");
        if (PageInput.TextAlignment != TextAlignment.Center || ZoomInput.TextAlignment != TextAlignment.Center) throw new InvalidOperationException("Page and zoom alignment failed.");
        var operation = BeginOperation("Saving");
        if (!OperationPanel.IsVisible || Toolbar.IsEnabled || WorkArea.IsEnabled) throw new InvalidOperationException("Operation display failed.");
        var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this)!, Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        OnKey(this, escape);
        if (!escape.Handled || !operation.IsCancellationRequested) throw new InvalidOperationException("ESC cancellation failed.");
        EndOperation(operation, "Operation cancelled", false);
        if (SidebarLayout(299, 150).Columns != 1 || SidebarLayout(300, 150).Columns != 2 || SidebarLayout(620, 150).Columns != 2)
            throw new InvalidOperationException("Sidebar column threshold failed.");
        SideColumn.Width = new GridLength(340);
        SidebarThumbnailSlider.Value = 150;
        UpdateLayout();
        RebuildSidebar();
        if (sidebarColumns != 2 || Thumbnails.Items.Count != 1) throw new InvalidOperationException("Sidebar two-column layout failed.");
        SideColumn.Width = new GridLength(190);
        UpdateLayout();
        RebuildSidebar();
        if (sidebarColumns != 1 || Thumbnails.Items.Count != 2) throw new InvalidOperationException("Sidebar one-column layout failed.");
        Mode.SelectedIndex = 0;
        SetFit("page");
        Navigate(0);
        UpdateLayout();
        var fittedImage = Spread.Children.OfType<Image>().Single();
        double originalWidth = fittedImage.Width;
        Height -= 120;
        UpdateLayout();
        if (!ReferenceEquals(fittedImage, Spread.Children.OfType<Image>().Single()) || fittedImage.Width >= originalWidth)
            throw new InvalidOperationException("Live Fit Page resize failed.");
        Height += 120;
        UpdateLayout();
        SetFit("width");
        var widthImage = Spread.Children.OfType<Image>().Single();
        double beforeWidth = widthImage.Width;
        double previousSidebarWidth = SideColumn.Width.Value;
        SideColumn.Width = new GridLength(previousSidebarWidth + 80);
        UpdateLayout();
        if (!ReferenceEquals(widthImage, Spread.Children.OfType<Image>().Single()) || widthImage.Width >= beforeWidth)
            throw new InvalidOperationException("Live Fit Width resize failed.");
        SideColumn.Width = new GridLength(previousSidebarWidth);
        SetFit("page");
        UpdateLayout();
        var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
        {
            RoutedEvent = Mouse.PreviewMouseWheelEvent
        };
        SingleScroll.RaiseEvent(wheel);
        if (!wheel.Handled || current != 1) throw new InvalidOperationException("Fit Page wheel navigation failed.");
        if (!NotesButton.Header.ToString()!.Contains("(1)")) throw new InvalidOperationException($"Note count is missing: {NotesButton.Header}; loaded={IsLoaded}; note count={document.Notes(current).Count}.");
        static IEnumerable<T> Elements<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T target) yield return target;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in Elements<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
        }
        void ClickButton(Window dialog, string label) => Elements<Button>(dialog).First(button => Equals(button.Content, label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void CheckDialog(Action launch, string title, Action<Window>? verify = null)
        {
            File.AppendAllText(report, "Opening " + title + "\n");
            bool shown = false;
            int ticks = 0;
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += (_, _) =>
            {
                var dialog = Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.Owner == this && x.Title.StartsWith(title));
                if (dialog == null)
                {
                    if (++ticks > 25)
                    {
                        timer.Stop();
                        foreach (var other in Application.Current.Windows.OfType<Window>().Where(x => x != this).ToArray()) other.Close();
                    }
                    return;
                }
                shown = true;
                timer.Stop();
                if (verify == null) dialog.Close(); else verify(dialog);
            };
            timer.Start();
            launch();
            timer.Stop();
            if (!shown) throw new InvalidOperationException(title + " dialog did not appear.");
            File.AppendAllText(report, "Closed " + title + "\n");
        }
        preferences.Korean = false;
        ApplyLanguage();
        CheckDialog(() => SettingsClick(this, new RoutedEventArgs()), "Settings", dialog =>
        {
            Elements<ComboBox>(dialog).First().SelectedIndex = 1;
            Elements<CheckBox>(dialog).Single(box => Equals(box.Content, "Hide note icons")).IsChecked = true;
            ClickButton(dialog, "OK");
        });
        if (!preferences.HideNoteIcons || !preferences.Korean || !Equals(SettingsButton.Content, "설정") || !Equals(FitPage.Content, "페이지 맞춤"))
            throw new InvalidOperationException("Korean language switch failed.");
        CheckDialog(() => SettingsClick(this, new RoutedEventArgs()), "설정", dialog =>
        {
            Elements<ComboBox>(dialog).First().SelectedIndex = 0;
            Elements<CheckBox>(dialog).Single(box => Equals(box.Content, "메모 아이콘 숨기기")).IsChecked = false;
            ClickButton(dialog, "확인");
        });
        if (preferences.Korean || !Equals(SettingsButton.Content, "Settings")) throw new InvalidOperationException("English language switch failed.");
        verificationImageFiles = [
            Path.Combine(Path.GetDirectoryName(file)!, "image-page-test.png"),
            Path.Combine(Path.GetDirectoryName(file)!, "image-page-test.jpg")
        ];
        CheckDialog(() => EditorClick(this, new RoutedEventArgs()), "PDF Editor", dialog =>
        {
            ClickButton(dialog, "Add images");
            var waiting = new System.Windows.Threading.DispatcherFrame();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            var deadline = DateTime.UtcNow.AddSeconds(5);
            timer.Tick += (_, _) =>
            {
                if (Elements<Button>(dialog).Any(button => Equals(button.Content, "Add images") && button.IsEnabled) || DateTime.UtcNow > deadline)
                {
                    timer.Stop();
                    waiting.Continue = false;
                }
            };
            timer.Start();
            System.Windows.Threading.Dispatcher.PushFrame(waiting);
            if (pages.Length != 4 || !dirty) throw new InvalidOperationException("Image import through editor did not create both pages.");
            ClickButton(dialog, "Cancel");
        });
        verificationImageFiles = null;
        if (document.Count != 2 || dirty) throw new InvalidOperationException("Image editor cancel changed the original.");
        CheckDialog(() => EditorClick(this, new RoutedEventArgs()), "PDF Editor", dialog =>
        {
            var slider = Elements<Slider>(dialog).Single();
            slider.Value = 180;
            ClickButton(dialog, "Add blank");
            if (document.Count != 3) throw new InvalidOperationException("Editor add failed.");
            ClickButton(dialog, "Cancel");
        });
        if (document.Count != 2 || dirty) throw new InvalidOperationException("Editor cancel did not restore original document.");
        CheckDialog(() => EditorClick(this, new RoutedEventArgs()), "PDF Editor", dialog =>
        {
            ClickButton(dialog, "Add blank");
            ClickButton(dialog, "Save");
        });
        if (document.Count != 3 || !dirty) throw new InvalidOperationException("Editor staging failed.");
        using (var reopened = new PdfDocument(file))
            if (reopened.Count != 2) throw new InvalidOperationException("Editor staging modified the PDF file.");
        Navigate(1);
        CheckDialog(() => NotesClick(this, new RoutedEventArgs()), "PDF Notes");
        dirty = true;
        bool canExit = true;
        bool WaitForDecision()
        {
            var decision = MayDiscardAsync();
            if (!decision.IsCompleted)
            {
                var waiting = new System.Windows.Threading.DispatcherFrame();
                decision.GetAwaiter().OnCompleted(() => waiting.Continue = false);
                System.Windows.Threading.Dispatcher.PushFrame(waiting);
            }
            return decision.GetAwaiter().GetResult();
        }
        CheckDialog(() => canExit = WaitForDecision(), "Save changes?", dialog => ClickButton(dialog, "Cancel"));
        if (canExit || !dirty) throw new InvalidOperationException("Cancel closing failed.");
        CheckDialog(() => canExit = WaitForDecision(), "Save changes?", dialog => ClickButton(dialog, "Don't Save"));
        if (!canExit) throw new InvalidOperationException("Discard closing failed.");
        CheckDialog(() => canExit = WaitForDecision(), "Save changes?", dialog => ClickButton(dialog, "Save"));
        if (!canExit || dirty) throw new InvalidOperationException("Save before closing failed.");
        using (var reopened = new PdfDocument(file))
            if (reopened.Count != 3) throw new InvalidOperationException("Explicit save did not persist staged edits.");
        CancelRenders();
        document.Dispose();
        document = null;
        Hide();
    }
    private static BitmapSource Sharpen(BitmapSource source)
    {
        int w = source.PixelWidth, h = source.PixelHeight, stride = w * 4;
        var original = new byte[stride * h];
        source.CopyPixels(original, stride, 0);
        var output = (byte[])original.Clone();
        for (int y = 1; y < h - 1; y++)
            for (int x = 1; x < w - 1; x++)
                for (int channel = 0; channel < 3; channel++)
                {
                    int i = y * stride + x * 4 + channel;
                    int edge = 4 * original[i] - original[i - 4] - original[i + 4] - original[i - stride] - original[i + stride];
                    if (Math.Abs(edge) > 3) output[i] = (byte)Math.Clamp(original[i] + edge / 3, 0, 255);
                }
        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, output, stride);
        result.Freeze();
        return result;
    }
}




























