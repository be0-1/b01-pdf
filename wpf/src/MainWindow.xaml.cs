using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Documents;
using System.Windows.Threading;

namespace B01PDF;

public partial class MainWindow : Window
{
    private PdfDocument? document;
    private string path = "";
    private bool dirty, syncing, light;
    private int current;
    private double zoom = 100;
    private string fit = "page";
    private readonly Dictionary<Image, CancellationTokenSource> imageJobs = new();
    private readonly Dictionary<(int, int), BitmapSource> cache = new();
    private readonly DispatcherTimer resizeTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly SemaphoreSlim renderQueue = new(1);
    private record PageEntry(int Index, Size Size) { public int Number => Index + 1; }
    private PageEntry[] pages = [];

    public MainWindow()
    {
        InitializeComponent();
        StateChanged += (_, _) => UpdateMaximizeIcon();
        sidebarTimer.Tick += (_, _) => { sidebarTimer.Stop(); RebuildSidebar(); };
        resizeTimer.Tick += (_, _) => { resizeTimer.Stop(); RenderFittedPages(); };
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        RestorePreferences();
        var args = Environment.GetCommandLineArgs();
        if (args.Length > 1 && File.Exists(args[1])) Open(args[1]);
    }

    private string? verificationReport;
    private void Error(Exception ex)
    {
        if (verificationReport != null) { File.AppendAllText(verificationReport, ex.ToString()); throw new InvalidOperationException("UI verification error", ex); }
        Ask(L("Error"), ex.Message, "OK");
    }
    private async Task<bool> MayDiscardAsync()
    {
        if (!dirty) return true;
        int answer = Ask(L("Save changes?"), L("Your PDF has unsaved changes."), "Save", "Don't Save", "Cancel");
        return answer == 1 || (answer == 0 && await TrySaveCurrentAsync());
    }
    private PdfDocument Load(string file)
    {
        try { return new PdfDocument(file); }
        catch (PdfOpenException ex) when (ex.Code == 4)
        {
            var prompt = Dialog("PDF password", 350, 185);
            prompt.ResizeMode = ResizeMode.NoResize;
            var panel = new StackPanel { Margin = new Thickness(12) };
            var password = new PasswordBox { Margin = new Thickness(0, 7, 0, 8) };
            var ok = new Button { Content = L("Open"), IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
            panel.Children.Add(new TextBlock { Text = L("Enter the document password.") });
            panel.Children.Add(password);
            panel.Children.Add(ok);
            ok.Click += (_, _) => prompt.DialogResult = true;
            prompt.Content = panel;
            if (prompt.ShowDialog() != true) throw new OperationCanceledException();
            return new PdfDocument(file, password.Password);
        }
    }

    private async void Open(string file)
    {
        if (activeOperation != null || !await MayDiscardAsync()) return;
        try
        {
            var next = Load(file);
            if (next.Count == 0) { next.Dispose(); throw new IOException("This PDF contains no pages."); }
            RememberPosition();
            CancelRenders();
            document?.Dispose();
            document = next;
            path = file;
            dirty = false;
            current = preferences.Remember && preferences.Positions.TryGetValue(path, out var saved) ? saved : 0;
            ResetPages();
            if (preferences.Remember && preferences.Offsets.TryGetValue(path, out var offset)) _ = Dispatcher.BeginInvoke(() => SingleScroll.ScrollToVerticalOffset(offset), DispatcherPriority.Loaded);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Error(ex); }
    }

    private void ResetPages()
    {
        if (document == null) return;
        CancelRenders();
        pages = Enumerable.Range(0, document.Count).Select(i => new PageEntry(i, document.PageSize(i))).ToArray();
        syncing = true;
        RebuildSidebar();
        Continuous.ItemsSource = pages;
        syncing = false;
        current = Math.Clamp(current, 0, pages.Length - 1);
        Empty.Visibility = Visibility.Collapsed;
        Refresh();
    }

    private void CancelRenders()
    {
        foreach (var job in imageJobs.Values) job.Cancel();
        imageJobs.Clear();
        cache.Clear();
        ClearNoteHover();
    }

    private double DisplayWidth(PageEntry page)
    {
        double width = page.Size.Width * 96 / 72 * zoom / 100;
        int columns = Mode.SelectedIndex == 1 ? 2 : 1;
        if (fit != "")
        {
            width = Math.Max(80, (Viewer.ActualWidth - 55) / columns);
            if (fit == "page") width = Math.Min(width, Math.Max(80, Viewer.ActualHeight - 45) * page.Size.Width / page.Size.Height);
        }
        return width;
    }

    private async void Render(Image image, PageEntry page, bool thumbnail, bool keepBitmap = false)
    {
        if (document == null) return;
        StopImage(image);
        var job = new CancellationTokenSource();
        imageJobs[image] = job;
        var doc = document;
        int pixels;
        if (thumbnail) pixels = Math.Max(100, (int)Math.Ceiling((double.IsFinite(image.Width) ? image.Width : 150) * VisualTreeHelper.GetDpi(this).DpiScaleX));
        else
        {
            double width = DisplayWidth(page);
            image.Width = width;
            image.Height = width * page.Size.Height / page.Size.Width;
            image.MouseMove -= NoteHover;
            image.MouseMove += NoteHover;
            image.MouseLeave -= NoteHoverLeave;
            image.MouseLeave += NoteHoverLeave;
            pixels = (int)Math.Ceiling(width * VisualTreeHelper.GetDpi(this).DpiScaleX);
        }
        pixels = Math.Clamp(pixels, 1, 8192);
        if (ReferenceEquals(hoverImage, image)) ClearNoteHover();
        if (!keepBitmap || image.Tag is not int index || index != page.Index) image.Source = null;
        image.Tag = page.Index;
        try
        {
            if (!cache.TryGetValue((page.Index, pixels), out var bitmap))
            {
                await renderQueue.WaitAsync(job.Token);
                try
                {
                    job.Token.ThrowIfCancellationRequested();
                    bool sharp = preferences.Sharp && !thumbnail;
                    bool hideNotes = preferences.HideNoteIcons;
                    bitmap = await Task.Run(() =>
                    {
                        var result = doc.Render(page.Index, pixels, job.Token, hideNotes: hideNotes);
                        return sharp ? Sharpen(result) : result;
                    }, job.Token);
                }
                finally { renderQueue.Release(); }
                if (job.IsCancellationRequested || document != doc) return;
                if (cache.Values.Sum(x => (long)x.PixelWidth * x.PixelHeight * 4) + (long)bitmap.PixelWidth * bitmap.PixelHeight * 4 > 96L * 1024 * 1024) cache.Clear();
                cache[(page.Index, pixels)] = bitmap;
            }
            if (!job.IsCancellationRequested && document == doc) image.Source = bitmap;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!job.IsCancellationRequested) Status.Text = ex.Message; }
        finally
        {
            if (imageJobs.TryGetValue(image, out var active) && active == job) imageJobs.Remove(image);
            job.Dispose();
        }
    }

    private void StopImage(Image image)
    {
        if (imageJobs.Remove(image, out var job)) job.Cancel();
    }

    private void Refresh()
    {
        if (document == null || pages.Length == 0 || !IsLoaded) return;
        resizeTimer.Stop();
        syncing = true;
        PageInput.Text = (current + 1).ToString();
        Total.Text = $"/ {pages.Length}";
        ZoomInput.Text = $"{Math.Round(DisplayWidth(pages[current]) / (pages[current].Size.Width * 96 / 72) * 100)}%";
        FitPage.Background = fit == "page" ? (Brush)new BrushConverter().ConvertFrom("#5468E7")! : Brushes.Transparent;
        FitWidth.Background = fit == "width" ? (Brush)new BrushConverter().ConvertFrom("#5468E7")! : Brushes.Transparent;
        SelectSidebarPage();
        bool scroll = Mode.SelectedIndex == 2;
        SingleScroll.Visibility = scroll ? Visibility.Collapsed : Visibility.Visible;
        Continuous.Visibility = scroll ? Visibility.Visible : Visibility.Collapsed;
        Spread.Children.Clear();
        if (scroll)
        {
            Continuous.Items.Refresh();
            Continuous.SelectedIndex = current;
            Continuous.ScrollIntoView(pages[current]);
        }
        else
        {
            int start = Mode.SelectedIndex == 1 ? current / 2 * 2 : current;
            int count = Mode.SelectedIndex == 1 ? 2 : 1;
            for (int i = start; i < Math.Min(start + count, pages.Length); i++)
            {
                var image = new Image { Margin = new Thickness(7), Stretch = Stretch.Uniform };
                image.Unloaded += ImageUnloaded;
                Spread.Children.Add(image);
                Render(image, pages[i], false);
            }
            SingleScroll.ScrollToTop();
        }
        AppTitle.Text = Title = string.IsNullOrWhiteSpace(path) ? "B01PDF" : Path.GetFileNameWithoutExtension(path);
        Status.Text = path + (dirty ? "  • " + L("Unsaved changes") : "");
        UpdateNoteCount();
        syncing = false;
    }

    private void Navigate(int index)
    {
        if (document == null) return;
        current = Math.Clamp(index, 0, pages.Length - 1);
        Refresh();
    }

    private void ChangeZoom(double value) { zoom = Math.Clamp(value, 10, 400); fit = ""; Refresh(); }
    private void SetFit(string value) { fit = value; Refresh(); }
    private void Step(int direction) { int[] levels = [10, 25, 33, 50, 75, 100, 150, 200, 300, 400]; double actual = double.TryParse(ZoomInput.Text.TrimEnd('%'), out var n) ? n : zoom; ChangeZoom(direction > 0 ? levels.FirstOrDefault(x => x > actual, 400) : levels.LastOrDefault(x => x < actual, 10)); }
    private void OpenClick(object s, RoutedEventArgs e) { var dialog = new OpenFileDialog { Filter = L("PDF documents") + "|*.pdf" }; if (dialog.ShowDialog() == true) Open(dialog.FileName); }
    private void PreviousClick(object s, RoutedEventArgs e) => Navigate(current - (Mode.SelectedIndex == 1 ? 2 : 1));
    private void NextClick(object s, RoutedEventArgs e) => Navigate(current + (Mode.SelectedIndex == 1 ? 2 : 1));
    private void ZoomOutClick(object s, RoutedEventArgs e) => Step(-1);
    private void ZoomInClick(object s, RoutedEventArgs e) => Step(1);
    private void ActualClick(object s, RoutedEventArgs e) => ChangeZoom(100);
    private void FitWidthClick(object s, RoutedEventArgs e) => SetFit("width");
    private void FitPageClick(object s, RoutedEventArgs e) => SetFit("page");
    private void ModeChanged(object s, SelectionChangedEventArgs e) { if (IsLoaded) Refresh(); }
    private void SidebarClick(object s, RoutedEventArgs e) => ToggleSidebar();
    private void ThemeClick(object s, RoutedEventArgs e)
    {
        ApplyTheme(!light);
    }
    private void ApplyTheme(bool value)
    {
        light = value;
        foreach (var (key, dark, bright) in new[] { ("Panel", "#252731", "#F6F6F8"), ("Canvas", "#191B22", "#D9DBE1"), ("Text", "#E1E3EE", "#242632"), ("Input", "#323540", "#FFFFFF"), ("Border", "#444857", "#D2D4DC"), ("ScrollThumb", "#666B7B", "#B0B4C0") })
            Resources[key] = new BrushConverter().ConvertFrom(light ? bright : dark)!;
    }
    private void PageInputKey(object s, KeyEventArgs e) { if (e.Key == Key.Enter && int.TryParse(PageInput.Text, out var number)) Navigate(number - 1); }
    private void ZoomInputKey(object s, KeyEventArgs e) { if (e.Key == Key.Enter && double.TryParse(ZoomInput.Text.TrimEnd('%'), out var number) && double.IsFinite(number)) ChangeZoom(number); }
    private void ContinuousChanged(object s, SelectionChangedEventArgs e) { if (syncing || Continuous.SelectedIndex < 0) return; current = Continuous.SelectedIndex; syncing = true; PageInput.Text = (current + 1).ToString(); SelectSidebarPage(); syncing = false; UpdateNoteCount(); }
    private void ViewerChanged(object s, SizeChangedEventArgs e)
    {
        if (activeOperation != null || fit == "" || !IsLoaded || document == null || pages.Length == 0) return;
        foreach (var image in FittedPageImages())
        {
            if (image.Tag is not int index || index < 0 || index >= pages.Length) continue;
            var page = pages[index];
            double width = DisplayWidth(page);
            image.Width = width;
            image.Height = width * page.Size.Height / page.Size.Width;
        }
        var currentPage = pages[Math.Clamp(current, 0, pages.Length - 1)];
        ZoomInput.Text = $"{Math.Round(DisplayWidth(currentPage) / (currentPage.Size.Width * 96 / 72) * 100)}%";
        resizeTimer.Stop();
        resizeTimer.Start();
    }

    private IEnumerable<Image> FittedPageImages()
    {
        if (Mode.SelectedIndex != 2) return Spread.Children.OfType<Image>().ToArray();
        return RealizedPageImages(Continuous).ToArray();
    }

    private static IEnumerable<Image> RealizedPageImages(DependencyObject root)
    {
        if (root is Image image && image.IsLoaded) yield return image;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in RealizedPageImages(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    private void RenderFittedPages()
    {
        if (activeOperation != null || fit == "" || document == null) return;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        foreach (var image in FittedPageImages())
        {
            if (image.Tag is not int index || index < 0 || index >= pages.Length) continue;
            int pixels = Math.Clamp((int)Math.Ceiling(DisplayWidth(pages[index]) * dpi), 1, 8192);
            if (image.Source is BitmapSource bitmap && bitmap.PixelWidth == pixels) continue;
            Render(image, pages[index], false, keepBitmap: true);
        }
    }
    private void ViewerWheel(object s, MouseWheelEventArgs e)
    {
        if (document == null) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { Step(e.Delta > 0 ? 1 : -1); e.Handled = true; }
        else if (Mode.SelectedIndex != 2 && (fit == "page" || ((e.Delta < 0 && SingleScroll.VerticalOffset >= SingleScroll.ScrollableHeight) || (e.Delta > 0 && SingleScroll.VerticalOffset <= 0)))) { Navigate(current + (e.Delta > 0 ? -1 : 1) * (Mode.SelectedIndex == 1 ? 2 : 1)); e.Handled = true; }
    }
    private void ThumbnailLoaded(object s, RoutedEventArgs e) { if (s is Image image && image.DataContext is PageEntry p) Render(image, p, true); }
    private void ThumbnailChanged(object s, DependencyPropertyChangedEventArgs e) { if (s is Image image && image.IsLoaded && e.NewValue is PageEntry p) Render(image, p, true); }
    private void PageLoaded(object s, RoutedEventArgs e) { if (s is Image image && image.DataContext is PageEntry p) Render(image, p, false); }
    private void PageChanged(object s, DependencyPropertyChangedEventArgs e) { if (s is Image image && image.IsLoaded && e.NewValue is PageEntry p) Render(image, p, false); }
    private void ImageUnloaded(object s, RoutedEventArgs e) { if (s is Image image) { StopImage(image); if (ReferenceEquals(hoverImage, image)) ClearNoteHover(); } }
    private void EmptyClick(object s, MouseButtonEventArgs e) { if (e.ClickCount == 2) OpenClick(s, e); }
    private void OnDrop(object s, DragEventArgs e) { if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0) Open(files[0]); }
    private void OnClosing(object? s, System.ComponentModel.CancelEventArgs e) => HandleClosing(e);
    private void OnKey(object s, KeyEventArgs e)
    {
        if (activeOperation != null)
        {
            if (e.Key == Key.Escape) CancelActiveOperation();
            e.Handled = true;
            return;
        }
        if (HandleShortcut(e)) { e.Handled = true; return; }
        if (Keyboard.FocusedElement is TextBox or ComboBox) return;
        else switch (e.Key) { case Key.PageDown: case Key.Right: NextClick(s, e); break; case Key.PageUp: case Key.Left: PreviousClick(s, e); break; case Key.Home: Navigate(0); break; case Key.End: Navigate(pages.Length - 1); break; default: return; }
        e.Handled = true;
    }

    private void Edit(Action action)
    {
        if (document == null) return;
        try { CancelRenders(); action(); dirty = true; ResetPages(); }
        catch (Exception ex) { Error(ex); Refresh(); }
    }
    private void AddClick(object s, RoutedEventArgs e) { if (document != null) Edit(() => { document.AddBlank(current + 1, pages[current].Size); current++; }); }
    private void NoteClick(object s, RoutedEventArgs e)
    {
        if (document == null) return;
        var prompt = new Window { Owner = this, Title = "Add PDF note", Width = 400, Height = 250, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new DockPanel { Margin = new Thickness(12) };
        var ok = new Button { Content = "Add Note", IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(ok, Dock.Bottom);
        panel.Children.Add(ok);
        var text = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(text);
        prompt.Content = panel;
        ok.Click += (_, _) => prompt.DialogResult = true;
        if (prompt.ShowDialog() == true && !string.IsNullOrWhiteSpace(text.Text)) Edit(() => document.AddNote(current, text.Text));
    }
    private void DeleteClick(object s, RoutedEventArgs e) { if (document != null && Ask(L("Delete page"), L("Delete selected page?") + $" ({current + 1})", "Delete", "Cancel") == 0) Edit(() => document.Delete(current)); }
    private void ImportClick(object s, RoutedEventArgs e)
    {
        if (document == null) return;
        var dialog = new OpenFileDialog { Filter = L("PDF documents") + "|*.pdf" };
        if (dialog.ShowDialog() != true) return;
        try { using var source = Load(dialog.FileName); Edit(() => { document.Import(source, current + 1); current++; }); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Error(ex); }
    }
    private async void SaveClick(object s, RoutedEventArgs e)
    {
        if (document == null || activeOperation != null) return;
        var dialog = new SaveFileDialog { Filter = L("PDF documents") + "|*.pdf", FileName = Path.GetFileNameWithoutExtension(path) + "-edited.pdf", AddExtension = true };
        if (dialog.ShowDialog() == true) await SaveDocumentAsync(dialog.FileName);
    }

    private async void PrintClick(object s, RoutedEventArgs e)
    {
        if (document == null || activeOperation != null) return;
        try
        {
            var dialog = new PrintDialog { UserPageRangeEnabled = true, MinPage = 1, MaxPage = (uint)document.Count, PageRange = new PageRange(1, document.Count) };
            if (dialog.ShowDialog() != true) return;
            int first = dialog.PageRangeSelection == PageRangeSelection.UserPages ? dialog.PageRange.PageFrom - 1 : 0;
            int last = dialog.PageRangeSelection == PageRangeSelection.UserPages ? dialog.PageRange.PageTo - 1 : document.Count - 1;
            await PrintDocumentAsync(dialog, first, last);
        }
        catch (Exception ex) { Error(ex); }
    }
}
internal sealed class PdfPaginator(PdfDocument document, int first, int last, Size size, CancellationToken cancellation = default, IProgress<int>? progress = null) : DocumentPaginator
{
    public override bool IsPageCountValid => true;
    public override int PageCount => last - first + 1;
    public override Size PageSize { get; set; } = size;
    public override IDocumentPaginatorSource? Source => null;
    public override DocumentPage GetPage(int pageNumber)
    {
        cancellation.ThrowIfCancellationRequested();
        if (pageNumber < 0 || pageNumber >= PageCount) return DocumentPage.Missing;
        Size original = document.PageSize(first + pageNumber);
        double scale = Math.Min(PageSize.Width / original.Width, PageSize.Height / original.Height);
        double w = original.Width * scale, h = original.Height * scale;
        var bitmap = document.Render(first + pageNumber, (int)Math.Ceiling(w * 300 / 96), cancellation, true);
        cancellation.ThrowIfCancellationRequested();
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen()) drawing.DrawImage(bitmap, new Rect((PageSize.Width - w) / 2, (PageSize.Height - h) / 2, w, h));
        progress?.Report(pageNumber + 1);
        return new DocumentPage(visual, PageSize, new Rect(PageSize), new Rect(PageSize));
    }
}
















