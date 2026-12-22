using System.IO;
using System.Text;
using System.Windows;
namespace B01PDF;
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Length == 3 && e.Args[0] == "--snapshot")
        {
            try { new MainWindow().CaptureSnapshot(e.Args[1], e.Args[2]); Shutdown(0); }
            catch (Exception ex) { File.WriteAllText(e.Args[2] + ".error.txt", ex.ToString()); Shutdown(1); }
            return;
        }
        if (e.Args.Length == 2 && e.Args[0] == "--self-test")
        {

            try { SmokeTest.Run(e.Args[1]); Shutdown(0); }
            catch (Exception ex) { File.AppendAllText(e.Args[1], Environment.NewLine + ex.ToString()); Shutdown(1); }
            return;
        }
        base.OnStartup(e);
        new MainWindow().Show();
    }
}

internal sealed class DirectProgress<T>(Action<T> action) : IProgress<T>
{
    public void Report(T value) => action(value);
}

internal static class SmokeTest
{
    public static void Run(string report)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(report))!;
        var input = Path.Combine(dir, "sample.pdf");
        var edited = Path.Combine(dir, "edited.pdf");
        var pdf = new StringBuilder("%PDF-1.4\n");
        string[] objects = [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            "<< /Length 48 >>\nstream\nBT /F1 24 Tf 72 700 Td (B01PDF prototype) Tj ET\nendstream"
        ];
        var offsets = new List<int> { 0 };
        for (int i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        int xref = pdf.Length;
        pdf.Append($"xref\n0 {offsets.Count}\n0000000000 65535 f \n");
        foreach (var n in offsets.Skip(1)) pdf.Append($"{n:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        File.WriteAllText(input, pdf.ToString(), Encoding.ASCII);
        for (int sourceIndex = 0; sourceIndex < 5; sourceIndex++)
            for (int slot = 0; slot <= 5; slot++)
            {
                var order = Enumerable.Range(0, 5).ToList();
                int expected = order.Take(slot).Count(i => i != sourceIndex);
                if (MainWindow.InsertionDestination(sourceIndex, slot, 5) != expected)
                    throw new Exception("Page insertion boundary failed.");
            }
        using var doc = new PdfDocument(input);
        if (doc.Count != 1) throw new Exception("Open failed.");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var bitmap = doc.Render(0, 1000, CancellationToken.None);
        watch.Stop();
        var renderMs = watch.Elapsed.TotalMilliseconds;
        if (bitmap.PixelWidth < 900) throw new Exception("Render failed.");
        doc.AddBlank(1, doc.PageSize(0));
        using var source = new PdfDocument(input);
        doc.Import(source, 2);
        if (doc.Count != 3) throw new Exception("Insertion failed.");
        doc.Delete(1);
        doc.AddNote(0, "테스트 메모", new Point(.60, .40));
        var notesShown = doc.Render(0, 1000, CancellationToken.None);
        var notesHidden = doc.Render(0, 1000, CancellationToken.None, hideNotes: true);
        int noteX = (int)(notesShown.PixelWidth * .60) + 5;
        int noteY = (int)(notesShown.PixelHeight * .40) + 5;
        byte[] shownPixel = new byte[4], hiddenPixel = new byte[4];
        notesShown.CopyPixels(new Int32Rect(noteX, noteY, 1, 1), shownPixel, 4, 0);
        notesHidden.CopyPixels(new Int32Rect(noteX, noteY, 1, 1), hiddenPixel, 4, 0);
        if (shownPixel.Take(3).SequenceEqual(hiddenPixel.Take(3))) throw new Exception("Note position or icon visibility failed.");
        var region = doc.NoteRegions(0, notesShown.PixelWidth, notesShown.PixelHeight).Single();
        if (!region.Bounds.Contains(new Point(noteX, noteY)) || region.Text != "테스트 메모") throw new Exception("Note hover hit region failed.");
        if (doc.Notes(0).Single().Text != "테스트 메모") throw new Exception("Note read failed.");
        doc.ChangeNote(0, doc.Notes(0).Single().Index, "수정한 메모");
        doc.MovePage(0, 1);
        if (doc.Notes(1).Single().Text != "수정한 메모") throw new Exception("Page move or note edit failed.");
        doc.Save(edited);
        using var check = new PdfDocument(edited);
        if (check.Count != 2 || check.Notes(1).Single().Text != "수정한 메모") throw new Exception("Save/reopen failed.");
        check.ChangeNote(1, check.Notes(1).Single().Index, null);
        if (check.Notes(1).Count != 0) throw new Exception("Note delete failed.");
        var paginator = new PdfPaginator(check, 0, 1, new Size(816, 1056));
        if (paginator.GetPage(1).Visual == null) throw new Exception("Print rendering failed.");
        byte[] originalEdited = File.ReadAllBytes(edited);
        using (var cancelSave = new CancellationTokenSource())
        {
            long written = 0;
            try
            {
                doc.Save(edited, cancelSave.Token, new DirectProgress<long>(bytes =>
                {
                    written = bytes;
                    cancelSave.Cancel();
                }));
                throw new Exception("Cancelled save committed a file.");
            }
            catch (OperationCanceledException)
            {
                if (written <= 0 || !File.ReadAllBytes(edited).SequenceEqual(originalEdited))
                    throw new Exception("Save progress or cancellation did not preserve the original.");
                if (Directory.EnumerateFiles(dir, "edited.pdf.*.tmp").Any())
                    throw new Exception("Cancelled save left a partial file.");
            }
        }
        string xpsPath = Path.Combine(dir, "print-test.xps");
        if (File.Exists(xpsPath)) File.Delete(xpsPath);
        int printProgress = 0;
        MainWindow.RunStaAsync(() =>
        {
            using var xps = new System.Windows.Xps.Packaging.XpsDocument(xpsPath, FileAccess.ReadWrite);
            var writer = System.Windows.Xps.Packaging.XpsDocument.CreateXpsDocumentWriter(xps);
            var printPaginator = new PdfPaginator(doc, 0, 1, new Size(816, 1056), progress: new DirectProgress<int>(n => printProgress = Math.Max(n, printProgress)));
            MainWindow.WritePrintJob(writer, printPaginator, new System.Printing.PrintTicket(), CancellationToken.None);
        }).GetAwaiter().GetResult();
        if (printProgress != 2 || !File.Exists(xpsPath) || new FileInfo(xpsPath).Length == 0)
            throw new Exception("Asynchronous print generation or progress failed.");
        using (var cancelPrint = new CancellationTokenSource())
        {
            cancelPrint.Cancel();
            try
            {
                var cancelledPaginator = new PdfPaginator(doc, 0, 1, new Size(816, 1056), cancelPrint.Token);
                cancelledPaginator.GetPage(0);
                throw new Exception("Cancelled print continued rendering.");
            }
            catch (OperationCanceledException) { }
        }
        string cancelledXps = Path.Combine(dir, "print-cancel-test.xps");
        if (File.Exists(cancelledXps)) File.Delete(cancelledXps);
        using (var duringPrint = new CancellationTokenSource())
        {
            int prepared = 0;
            try
            {
                MainWindow.RunStaAsync(() =>
                {
                    using var xps = new System.Windows.Xps.Packaging.XpsDocument(cancelledXps, FileAccess.ReadWrite);
                    var writer = System.Windows.Xps.Packaging.XpsDocument.CreateXpsDocumentWriter(xps);
                    var printPaginator = new PdfPaginator(doc, 0, 1, new Size(816, 1056), duringPrint.Token,
                        new DirectProgress<int>(page => { prepared = page; duringPrint.Cancel(); }));
                    MainWindow.WritePrintJob(writer, printPaginator, new System.Printing.PrintTicket(), duringPrint.Token);
                }).GetAwaiter().GetResult();
                throw new Exception("Active print job was not cancelled.");
            }
            catch (OperationCanceledException)
            {
                if (prepared != 1) throw new Exception("Print cancellation did not stop after the first page.");
            }
        }
        string png = Path.Combine(dir, "image-page-test.png");
        string jpg = Path.Combine(dir, "image-page-test.jpg");
        var pngPixels = new byte[40 * 20 * 4];
        for (int i = 0; i < pngPixels.Length; i += 4)
        {
            bool left = (i / 4) % 40 < 20;
            pngPixels[i + 2] = left ? (byte)255 : (byte)0;
            pngPixels[i + 1] = left ? (byte)0 : (byte)255;
            pngPixels[i + 3] = left ? (byte)255 : (byte)0;
        }
        var pngSource = System.Windows.Media.Imaging.BitmapSource.Create(40, 20, 96, 96,
            System.Windows.Media.PixelFormats.Bgra32, null, pngPixels, 40 * 4);
        var pngEncoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        pngEncoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(pngSource));
        using (var file = File.Create(png)) pngEncoder.Save(file);

        var jpegPixels = new byte[20 * 40 * 4];
        for (int i = 0; i < jpegPixels.Length; i += 4)
        {
            bool top = i / (20 * 4) < 20;
            jpegPixels[i] = top ? (byte)240 : (byte)0;
            jpegPixels[i + 1] = top ? (byte)20 : (byte)240;
            jpegPixels[i + 2] = 20;
            jpegPixels[i + 3] = 255;
        }
        var jpegSource = System.Windows.Media.Imaging.BitmapSource.Create(20, 40, 96, 96,
            System.Windows.Media.PixelFormats.Bgr32, null, jpegPixels, 20 * 4);
        var jpegEncoder = new System.Windows.Media.Imaging.JpegBitmapEncoder { QualityLevel = 95 };
        jpegEncoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(jpegSource));
        using (var file = File.Create(jpg)) jpegEncoder.Save(file);

        using (var imageDocument = new PdfDocument(edited))
        {
            imageDocument.InsertImages(1, [png, jpg]);
            if (imageDocument.Count != 4 || Math.Abs(imageDocument.PageSize(1).Width / imageDocument.PageSize(1).Height - 2) > .01
                || Math.Abs(imageDocument.PageSize(2).Width / imageDocument.PageSize(2).Height - .5) > .01)
                throw new Exception("Image page insertion or aspect ratio failed.");

            string imagePdf = Path.Combine(dir, "image-pages.pdf");
            imageDocument.Save(imagePdf);
            using var reopened = new PdfDocument(imagePdf);
            if (reopened.Count != 4) throw new Exception("Image pages were not saved.");

            static byte[] Pixel(System.Windows.Media.Imaging.BitmapSource bitmap, double x, double y)
            {
                var value = new byte[4];
                bitmap.CopyPixels(new Int32Rect((int)(bitmap.PixelWidth * x), (int)(bitmap.PixelHeight * y), 1, 1), value, 4, 0);
                return value;
            }

            var pngPage = reopened.Render(1, 200, CancellationToken.None);
            var red = Pixel(pngPage, .25, .5);
            var white = Pixel(pngPage, .75, .5);
            if (red[2] < 220 || red[1] > 40 || red[0] > 40 || white.Take(3).Any(channel => channel < 230))
                throw new Exception("PNG pixels or transparency did not survive PDF save/reopen.");
            var jpgPage = reopened.Render(2, 100, CancellationToken.None);
            var blue = Pixel(jpgPage, .5, .25);
            var green = Pixel(jpgPage, .5, .75);
            if (blue[0] < 180 || green[1] < 180) throw new Exception("JPEG image orientation or pixels failed.");

            using var cancelImages = new CancellationTokenSource();
            try
            {
                reopened.InsertImages(1, [png, jpg], cancelImages.Token, new DirectProgress<int>(_ => cancelImages.Cancel()));
                throw new Exception("Image import cancellation failed.");
            }
            catch (OperationCanceledException) { if (reopened.Count != 4) throw new Exception("Partial image import was not rolled back."); }
            try
            {
                reopened.InsertImages(1, [png, input]);
                throw new Exception("Invalid file imported as an image.");
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or System.IO.FileFormatException)
            {
                if (reopened.Count != 4) throw new Exception("Failed image batch left pages behind.");
            }
        }
        var viewer = new MainWindow();
        File.WriteAllText(report, "PDF core checks passed.\n");
        viewer.VerifyUi(edited, report);
        File.WriteAllText(report, $"PASS: open, render ({renderMs:F1} ms, 1000 px), blank insertion, import, delete, page reorder, note create/read/update/delete, save/reopen, 300 DPI print page generation; WPF viewer, filename title, live Fit Page/Fit Width resize, Fit Page wheel event, English/Korean Settings, PDF Editor grid and slider, editor insertion boundary, sidebar one/two columns, editor Cancel/staged Save, positioned notes, hover regions and hidden icons, explicit Save, atomic save cancellation, asynchronous XPS printing and progress, active print cancellation, JPEG/PNG page insertion through editor, aspect ratios, transparency, save/reopen, batch rollback, ESC operation cancellation, save/discard/cancel confirmation.");
    }
}















