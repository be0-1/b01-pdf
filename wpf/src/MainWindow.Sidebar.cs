using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace B01PDF;

public partial class MainWindow
{
    private readonly DispatcherTimer sidebarTimer = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private readonly HashSet<Button> sidebarCards = new();
    private int sidebarColumns = 1;
    private double sidebarWidth = 190;

    private static (int Columns, double Width) SidebarLayout(double available, double requested)
    {
        double safe = Math.Max(40, available - 28);
        int columns = available >= 2 * requested ? 2 : 1;
        double width = Math.Max(24, Math.Min(requested, safe / columns - 16));
        return (columns, width);
    }

    private void SidebarSizeChanged(object s, SizeChangedEventArgs e)
    {
        if (!IsLoaded || Sidebar.Visibility != Visibility.Visible || !e.WidthChanged) return;
        sidebarTimer.Stop();
        sidebarTimer.Start();
    }

    private void SidebarThumbnailSizeChanged(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        sidebarTimer.Stop();
        sidebarTimer.Start();
    }

    private void ToggleSidebar()
    {
        if (SideColumn.Width.Value > 0)
        {
            sidebarWidth = Math.Max(105, SideColumn.ActualWidth);
            SideColumn.Width = new GridLength(0);
            Sidebar.Visibility = Visibility.Collapsed;
            SidebarSplitter.Visibility = Visibility.Collapsed;
        }
        else
        {
            SideColumn.Width = new GridLength(sidebarWidth);
            Sidebar.Visibility = Visibility.Visible;
            SidebarSplitter.Visibility = Visibility.Visible;
            RebuildSidebar();
        }
        Refresh();
    }

    private void RebuildSidebar()
    {
        if (Thumbnails == null || SidebarThumbnailSlider == null) return;
        var (columns, width) = SidebarLayout(Math.Max(40, Sidebar.ActualWidth), SidebarThumbnailSlider.Value);
        sidebarColumns = columns;
        var row = new Style(typeof(ListBoxItem));
        row.Setters.Add(new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
        row.Setters.Add(new Setter(PaddingProperty, new Thickness(0)));
        row.Setters.Add(new Setter(MarginProperty, new Thickness(0)));
        row.Setters.Add(new Setter(FocusableProperty, false));
        row.Setters.Add(new Setter(TemplateProperty, new ControlTemplate(typeof(ListBoxItem))
        {
            VisualTree = CenteredSidebarPresenter()
        }));
        Thumbnails.ItemContainerStyle = row;

        var card = new FrameworkElementFactory(typeof(Button));
        card.SetValue(WidthProperty, width + 8);
        card.SetValue(PaddingProperty, new Thickness(4));
        card.SetValue(MarginProperty, new Thickness(4, 2, 4, 2));
        card.AddHandler(LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is Button button) { sidebarCards.Add(button); UpdateSidebarSelection(); }
        }));
        card.AddHandler(UnloadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is Button button) sidebarCards.Remove(button);
        }));
        card.AddHandler(Button.ClickEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is Button { DataContext: PageEntry page }) Navigate(page.Index);
        }));
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        var image = new FrameworkElementFactory(typeof(Image));
        image.SetValue(WidthProperty, width);
        image.SetValue(HeightProperty, width * 1.42);
        image.SetValue(Image.StretchProperty, Stretch.Uniform);
        image.AddHandler(LoadedEvent, new RoutedEventHandler(ThumbnailLoaded));
        image.AddHandler(UnloadedEvent, new RoutedEventHandler(ImageUnloaded));
        panel.AppendChild(image);
        var label = new FrameworkElementFactory(typeof(TextBlock));
        label.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        label.SetValue(MarginProperty, new Thickness(0, 4, 0, 0));
        label.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Number"));
        panel.AppendChild(label);
        card.AppendChild(panel);

        var items = new FrameworkElementFactory(typeof(ItemsControl));
        items.SetBinding(ItemsControl.ItemsSourceProperty, new System.Windows.Data.Binding());
        var horizontal = new FrameworkElementFactory(typeof(StackPanel));
        horizontal.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        items.SetValue(ItemsControl.ItemsPanelProperty, new ItemsPanelTemplate(horizontal));
        items.SetValue(ItemsControl.ItemTemplateProperty, new DataTemplate { VisualTree = card });
        Thumbnails.ItemTemplate = new DataTemplate { VisualTree = items };
        Thumbnails.ItemsSource = pages.Chunk(sidebarColumns).ToArray();
        SelectSidebarPage();
    }

    private static FrameworkElementFactory CenteredSidebarPresenter()
    {
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        return presenter;
    }

    private void SelectSidebarPage()
    {
        if (Thumbnails == null || pages.Length == 0) return;
        UpdateSidebarSelection();
        int index = Math.Clamp(current / sidebarColumns, 0, Math.Max(0, Thumbnails.Items.Count - 1));
        if (Thumbnails.Items.Count > 0 && Sidebar.Visibility == Visibility.Visible)
            Thumbnails.ScrollIntoView(Thumbnails.Items[index]);
    }

    private void UpdateSidebarSelection()
    {
        foreach (var button in sidebarCards.ToArray())
        {
            bool selected = button.DataContext is PageEntry page && page.Index == current;
            button.Background = selected ? new SolidColorBrush(Color.FromRgb(84, 104, 231)) : Brushes.Transparent;
            if (selected) button.Foreground = Brushes.White;
            else button.SetResourceReference(ForegroundProperty, "Text");
        }
    }

    private Image? hoverImage;
    private ToolTip? noteBubble;
    private string? hoverText;
    private List<(Rect Bounds, string Text)>? hoverRegions;

    private void NoteHover(object sender, MouseEventArgs e)
    {
        if (preferences.HideNoteIcons || document == null || sender is not Image { Source: BitmapSource bitmap, Tag: int page } image)
        {
            ClearNoteHover();
            return;
        }
        if (!ReferenceEquals(hoverImage, image))
        {
            ClearNoteHover();
            hoverImage = image;
            try { hoverRegions = document.NoteRegions(page, bitmap.PixelWidth, bitmap.PixelHeight); }
            catch { hoverRegions = []; }
        }
        if (hoverRegions == null || image.ActualWidth <= 0 || image.ActualHeight <= 0) return;
        Point mouse = e.GetPosition(image);
        Point pixel = new(mouse.X * bitmap.PixelWidth / image.ActualWidth, mouse.Y * bitmap.PixelHeight / image.ActualHeight);
        string? contents = hoverRegions.FirstOrDefault(region => region.Bounds.Contains(pixel)).Text;
        if (contents == hoverText) return;
        if (noteBubble != null) noteBubble.IsOpen = false;
        hoverText = contents;
        if (string.IsNullOrWhiteSpace(contents)) return;
        var text = new TextBlock { Text = contents, MaxWidth = 330, TextWrapping = TextWrapping.Wrap };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var bubble = new Border { Padding = new Thickness(12, 9, 12, 9), CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1), Child = text };
        bubble.SetResourceReference(Border.BackgroundProperty, "Panel");
        bubble.SetResourceReference(Border.BorderBrushProperty, "Border");
        noteBubble = new ToolTip { Content = bubble, PlacementTarget = image, Placement = PlacementMode.Mouse,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), StaysOpen = true };
        noteBubble.Resources.MergedDictionaries.Add(Resources);
        noteBubble.IsOpen = true;
    }

    private void NoteHoverLeave(object s, MouseEventArgs e) => ClearNoteHover();

    private void ClearNoteHover()
    {
        if (noteBubble != null) noteBubble.IsOpen = false;
        noteBubble = null;
        hoverText = null;
        hoverImage = null;
        hoverRegions = null;
    }
}




