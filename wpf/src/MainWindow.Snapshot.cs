using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace B01PDF;

public partial class MainWindow
{
    internal void CaptureSnapshot(string file, string output)
    {
        verificationReport = output + ".error.txt";
        Width = 1200;
        Height = 860;
        Show();
        var initial = new DispatcherFrame();
        Dispatcher.BeginInvoke(() => initial.Continue = false, DispatcherPriority.Background);
        Dispatcher.PushFrame(initial);
        preferences = new Preferences();
        ApplyTheme(false);
        ApplyLanguage();
        Mode.SelectedIndex = 0;
        fit = "page";
        SideColumn.Width = new GridLength(190);
        Sidebar.Visibility = Visibility.Visible;
        SidebarSplitter.Visibility = Visibility.Visible;
        SidebarThumbnailSlider.Value = 150;
        Open(file);
        Navigate(0);
        UpdateLayout();
        var wait = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        var deadline = DateTime.UtcNow.AddSeconds(12);
        timer.Tick += (_, _) =>
        {
            if (Spread.Children.OfType<Image>().Any(image => image.Source != null) && imageJobs.Count == 0 ||
                DateTime.UtcNow >= deadline)
            {
                timer.Stop();
                wait.Continue = false;
            }
        };
        timer.Start();
        Dispatcher.PushFrame(wait);
        if (Spread.Children.OfType<Image>().All(image => image.Source == null)) throw new IOException("Snapshot PDF did not render.");
        UpdateLayout();
        Status.Text = Path.GetFileName(file);
        UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(this);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(output)) encoder.Save(stream);
        Close();
    }
}

