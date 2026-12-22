using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace B01PDF;

internal sealed class PdfDocument : IDisposable
{
    private static readonly object Gate = new();
    private IntPtr handle;
    private GCHandle data;
    private readonly string? password;
    public int Count { get { lock (Gate) return Native.FPDF_GetPageCount(Handle); } }
    private IntPtr Handle => handle != IntPtr.Zero ? handle : throw new ObjectDisposedException(nameof(PdfDocument));

    static PdfDocument() => Native.FPDF_InitLibrary();

    public PdfDocument(string path, string? password = null) : this(File.ReadAllBytes(path), password) { }

    private PdfDocument(byte[] bytes, string? password)
    {
        this.password = password;
        data = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        lock (Gate)
        {
            handle = Native.FPDF_LoadMemDocument64(data.AddrOfPinnedObject(), (nuint)bytes.LongLength, password);
            if (handle == IntPtr.Zero)
            {
                data.Free();
                throw new PdfOpenException(Native.FPDF_GetLastError());
            }
        }
    }

    public Size PageSize(int index)
    {
        lock (Gate)
        {
            if (Native.FPDF_GetPageSizeByIndex(Handle, index, out double w, out double h) == 0 || w <= 0 || h <= 0)
                throw new IOException("Invalid PDF page size.");
            return new Size(w, h);
        }
    }

    public BitmapSource Render(int index, int width, CancellationToken cancellation, bool printing = false, bool hideNotes = false)
    {
        lock (Gate)
        {
            cancellation.ThrowIfCancellationRequested();
            Size size = PageSize(index);
            width = Math.Clamp(width, 1, 8192);
            int height = Math.Max(1, (int)Math.Min(8192, width * size.Height / size.Width));
            width = Math.Max(1, (int)Math.Min(width, height * size.Width / size.Height));
            if ((long)width * height > 20_000_000)
            {
                double factor = Math.Sqrt(20_000_000d / ((long)width * height));
                width = Math.Max(1, (int)(width * factor));
                height = Math.Max(1, (int)(height * factor));
            }
            IntPtr page = Native.FPDF_LoadPage(Handle, index);
            if (page == IntPtr.Zero) throw new IOException("Cannot load page.");
            IntPtr bitmap = IntPtr.Zero;
            var modified = new List<(IntPtr Handle, int Flags)>();
            var markers = new List<Point>();
            try
            {
                bitmap = Native.FPDFBitmap_Create(width, height, 0);
                if (bitmap == IntPtr.Zero) throw new IOException("Cannot allocate page bitmap.");
                Native.FPDFBitmap_FillRect(bitmap, 0, 0, width, height, 0xffffffff);
                if (!printing)
                {
                    for (int i = 0; i < Native.FPDFPage_GetAnnotCount(page); i++)
                    {
                        IntPtr annotation = Native.FPDFPage_GetAnnot(page, i);
                        if (annotation == IntPtr.Zero) continue;
                        if (Native.FPDFAnnot_GetSubtype(annotation) != 1)
                        {
                            Native.FPDFPage_CloseAnnot(annotation);
                            continue;
                        }
                        int flags = Native.FPDFAnnot_GetFlags(annotation);
                        if ((flags & (1 | 2 | 32)) == 0 && !hideNotes &&
                            Native.FPDFAnnot_GetRect(annotation, out var bounds) != 0 &&
                            Native.FPDF_PageToDevice(page, 0, 0, width, height, 0, bounds.Left, bounds.Top, out int x, out int y) != 0 &&
                            Native.FPDF_PageToDevice(page, 0, 0, width, height, 0, bounds.Right, bounds.Bottom, out int x2, out int y2) != 0)
                            markers.Add(new Point(Math.Min(x, x2), Math.Min(y, y2)));
                        if (Native.FPDFAnnot_SetFlags(annotation, flags | 2) != 0)
                            modified.Add((annotation, flags));
                        else Native.FPDFPage_CloseAnnot(annotation);
                    }
                }
                Native.FPDF_RenderPageBitmap(bitmap, page, 0, 0, width, height, 0, 0x01 | (printing ? 0x800 : 0));
                int stride = Native.FPDFBitmap_GetStride(bitmap);
                var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null,
                    Native.FPDFBitmap_GetBuffer(bitmap), stride * height, stride);
                result.Freeze();
                return markers.Count == 0 ? result : DrawNoteMarkers(result, markers, width, height);
            }
            finally
            {
                foreach (var annotation in modified)
                {
                    Native.FPDFAnnot_SetFlags(annotation.Handle, annotation.Flags);
                    Native.FPDFPage_CloseAnnot(annotation.Handle);
                }
                if (bitmap != IntPtr.Zero) Native.FPDFBitmap_Destroy(bitmap);
                Native.FPDF_ClosePage(page);
            }
        }
    }

    private static Rect NoteMarkerBounds(Point point, int width, int height)
    {
        double side = Math.Clamp(width / 45d, 9, 32);
        return new Rect(Math.Clamp(point.X, 0, Math.Max(0, width - side)),
            Math.Clamp(point.Y, 0, Math.Max(0, height - side)), side, side);
    }

    public List<(Rect Bounds, string Text)> NoteRegions(int index, int width, int height)
    {
        lock (Gate)
        {
            var results = new List<(Rect, string)>();
            IntPtr page = Native.FPDF_LoadPage(Handle, index);
            if (page == IntPtr.Zero) return results;
            try
            {
                var notes = Notes(index);
                foreach (var entry in notes)
                {
                    IntPtr note = Native.FPDFPage_GetAnnot(page, entry.Index);
                    if (note == IntPtr.Zero) continue;
                    try
                    {
                        if ((Native.FPDFAnnot_GetFlags(note) & (1 | 2 | 32)) != 0) continue;
                        if (Native.FPDFAnnot_GetRect(note, out var bounds) == 0) continue;
                        if (Native.FPDF_PageToDevice(page, 0, 0, width, height, 0, bounds.Left, bounds.Top, out int x, out int y) == 0 ||
                            Native.FPDF_PageToDevice(page, 0, 0, width, height, 0, bounds.Right, bounds.Bottom, out int x2, out int y2) == 0) continue;
                        results.Add((NoteMarkerBounds(new Point(Math.Min(x, x2), Math.Min(y, y2)), width, height), entry.Text));
                    }
                    finally { Native.FPDFPage_CloseAnnot(note); }
                }
            }
            finally { Native.FPDF_ClosePage(page); }
            return results;
        }
    }
    private static BitmapSource DrawNoteMarkers(BitmapSource source, List<Point> markers, int width, int height)
    {
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
        {
            dc.DrawImage(source, new Rect(0, 0, width, height));
            double side = Math.Clamp(width / 45d, 9, 32);
            var outline = new Pen(Brushes.DarkGoldenrod, Math.Max(1, side / 16));
            var fill = new SolidColorBrush(Color.FromRgb(255, 222, 102));
            foreach (var point in markers)
            {
                var icon = NoteMarkerBounds(point, width, height);
                dc.DrawRoundedRectangle(fill, outline, icon, side / 6, side / 6);
                for (int line = 0; line < 2; line++)
                {
                    double y = icon.Y + side * (0.37 + line * 0.25);
                    dc.DrawLine(outline, new Point(icon.X + side * 0.23, y), new Point(icon.X + side * 0.77, y));
                }
            }
        }
        var result = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        result.Render(drawing);
        result.Freeze();
        return result;
    }
    public void InsertImages(int index, IReadOnlyList<string> files, CancellationToken cancellation = default, IProgress<int>? progress = null)
    {
        lock (Gate)
        {
            if (index < 0 || index > Count) throw new ArgumentOutOfRangeException(nameof(index));
            int inserted = 0;
            try
            {
                foreach (string file in files)
                {
                    cancellation.ThrowIfCancellationRequested();
                    InsertImagePage(index + inserted, file, cancellation);
                    inserted++;
                    progress?.Report(inserted);
                }
                cancellation.ThrowIfCancellationRequested();
            }
            catch
            {
                while (inserted > 0)
                {
                    Native.FPDFPage_Delete(Handle, index + --inserted);
                }
                throw;
            }
        }
    }

    private void InsertImagePage(int index, string file, CancellationToken cancellation)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        BitmapDecoder decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
        if (decoder is not JpegBitmapDecoder and not PngBitmapDecoder)
            throw new IOException("Only JPEG and PNG images are supported.");
        BitmapFrame frame = decoder.Frames[0];
        if (frame.PixelWidth <= 0 || frame.PixelHeight <= 0 || (long)frame.PixelWidth * frame.PixelHeight > 80_000_000)
            throw new IOException("The image is too large or has an invalid size.");
        BitmapSource source = frame;
        if (decoder is JpegBitmapDecoder)
        {
            try
            {
                if (frame.Metadata is BitmapMetadata metadata && metadata.GetQuery("/app1/ifd/{ushort=274}") is ushort orientation)
                {
                    Matrix transform = orientation switch
                    {
                        2 => new Matrix(-1, 0, 0, 1, 0, 0),
                        3 => new Matrix(-1, 0, 0, -1, 0, 0),
                        4 => new Matrix(1, 0, 0, -1, 0, 0),
                        5 => new Matrix(0, 1, 1, 0, 0, 0),
                        6 => new Matrix(0, 1, -1, 0, 0, 0),
                        7 => new Matrix(0, -1, -1, 0, 0, 0),
                        8 => new Matrix(0, -1, 1, 0, 0, 0),
                        _ => Matrix.Identity
                    };
                    if (!transform.IsIdentity) source = new TransformedBitmap(source, new MatrixTransform(transform));
                }
            }
            catch (NotSupportedException) { }
        }
        bool jpeg = decoder is JpegBitmapDecoder;
        PixelFormat format = jpeg ? PixelFormats.Bgr32 : PixelFormats.Bgra32;
        if (source.Format != format) source = new FormatConvertedBitmap(source, format, null, 0);
        int width = source.PixelWidth;
        int height = source.PixelHeight;
        double scale = Math.Min(72d / 96, 14400d / Math.Max(width, height));
        double pageWidth = width * scale, pageHeight = height * scale;
        int stride = checked(width * 4);
        var pixels = new byte[checked(stride * height)];
        source.CopyPixels(pixels, stride, 0);
        cancellation.ThrowIfCancellationRequested();

        IntPtr page = IntPtr.Zero, image = IntPtr.Zero, bitmap = IntPtr.Zero;
        bool generated = false;
        try
        {
            bitmap = Native.FPDFBitmap_CreateEx(width, height, jpeg ? 3 : 4, IntPtr.Zero, stride);
            if (bitmap == IntPtr.Zero) throw new IOException("Could not allocate image bitmap.");
            int nativeStride = Native.FPDFBitmap_GetStride(bitmap);
            IntPtr buffer = Native.FPDFBitmap_GetBuffer(bitmap);
            if (buffer == IntPtr.Zero || nativeStride < stride) throw new IOException("Invalid image bitmap buffer.");
            if (nativeStride == stride) Marshal.Copy(pixels, 0, buffer, pixels.Length);
            else
                for (int row = 0; row < height; row++)
                    Marshal.Copy(pixels, row * stride, IntPtr.Add(buffer, row * nativeStride), stride);
            cancellation.ThrowIfCancellationRequested();
            page = Native.FPDFPage_New(Handle, index, pageWidth, pageHeight);
            if (page == IntPtr.Zero) throw new IOException("Could not create image page.");
            image = Native.FPDFPageObj_NewImageObj(Handle);
            if (image == IntPtr.Zero ||
                Native.FPDFImageObj_SetBitmap(IntPtr.Zero, 0, image, bitmap) == 0 ||
                Native.FPDFImageObj_SetMatrix(image, pageWidth, 0, 0, pageHeight, 0, 0) == 0)
                throw new IOException("Could not embed image in PDF.");
            int result = Native.FPDFPage_InsertObject(page, image);
            image = IntPtr.Zero; // PDFium owns (or frees) the object after insertion.
            if (result == 0 || Native.FPDFPage_GenerateContent(page) == 0)
                throw new IOException("Could not generate image page.");
            generated = true;
        }
        finally
        {
            if (image != IntPtr.Zero) Native.FPDFPageObj_Destroy(image);
            if (bitmap != IntPtr.Zero) Native.FPDFBitmap_Destroy(bitmap);
            if (page != IntPtr.Zero)
            {
                Native.FPDF_ClosePage(page);
                if (!generated) Native.FPDFPage_Delete(Handle, index);
            }
        }
    }
    public void AddBlank(int index, Size size)
    {
        lock (Gate)
        {
            var page = Native.FPDFPage_New(Handle, index, size.Width, size.Height);
            if (page == IntPtr.Zero) throw new IOException("Cannot insert page.");
            Native.FPDF_ClosePage(page);
        }
    }

    public void AddNote(int index, string contents, Point? location = null)
    {
        lock (Gate)
        {
            var page = Native.FPDF_LoadPage(Handle, index);
            if (page == IntPtr.Zero) throw new IOException("Cannot load page.");
            IntPtr note = IntPtr.Zero;
            try
            {
                var size = PageSize(index);
                note = Native.FPDFPage_CreateAnnot(page, 1);
                if (note == IntPtr.Zero) throw new IOException("Cannot create note.");
                double vx = Math.Clamp(location?.X ?? 12 / size.Width, 0, Math.Max(0, 1 - 20 / size.Width));
                double vy = Math.Clamp(location?.Y ?? 12 / size.Height, 0, Math.Max(0, 1 - 20 / size.Height));
                if (Native.FPDF_DeviceToPage(page, 0, 0, 10000, 10000, 0, (int)(vx * 10000), (int)(vy * 10000), out double x1, out double y1) == 0 ||
                    Native.FPDF_DeviceToPage(page, 0, 0, 10000, 10000, 0, (int)((vx + Math.Min(1, 20 / size.Width)) * 10000), (int)((vy + Math.Min(1, 20 / size.Height)) * 10000), out double x2, out double y2) == 0)
                    throw new IOException("Cannot locate PDF note.");
                var rect = new Native.Rect { Left = (float)Math.Min(x1, x2), Top = (float)Math.Max(y1, y2), Right = (float)Math.Max(x1, x2), Bottom = (float)Math.Min(y1, y2) };
                if (Native.FPDFAnnot_SetRect(note, ref rect) == 0 || Native.FPDFAnnot_SetStringValue(note, "Contents", contents) == 0)
                {
                    Native.FPDFPage_RemoveAnnot(page, Native.FPDFPage_GetAnnotIndex(page, note));
                    throw new IOException("Cannot save note contents.");
                }
            }
            finally
            {
                if (note != IntPtr.Zero) Native.FPDFPage_CloseAnnot(note);
                Native.FPDF_ClosePage(page);
            }
        }
    }

    public void MovePage(int from, int to)
    {
        lock (Gate)
        {
            if (from < 0 || from >= Count || to < 0 || to >= Count)
                throw new ArgumentOutOfRangeException(nameof(to));
            if (from == to) return;
            if (Native.FPDF_MovePages(Handle, new[] { from }, 1, to) == 0)
                throw new IOException("Could not move the page.");
        }
    }

    public List<(int Index, string Text)> Notes(int index)
    {
        lock (Gate)
        {
            var results = new List<(int, string)>();
            var page = Native.FPDF_LoadPage(Handle, index);
            if (page == IntPtr.Zero) throw new IOException("Cannot load page.");
            try
            {
                for (int i = 0; i < Native.FPDFPage_GetAnnotCount(page); i++)
                {
                    var note = Native.FPDFPage_GetAnnot(page, i);
                    if (note == IntPtr.Zero) continue;
                    try
                    {
                        if (Native.FPDFAnnot_GetSubtype(note) != 1) continue;
                        uint size = Native.FPDFAnnot_GetStringValue(note, "Contents", null, 0);
                        if (size == 0 || size > 2_000_000) continue;
                        var buffer = new byte[size];
                        if (Native.FPDFAnnot_GetStringValue(note, "Contents", buffer, size) == size)
                            results.Add((i, System.Text.Encoding.Unicode.GetString(buffer).TrimEnd('\0')));
                    }
                    finally { Native.FPDFPage_CloseAnnot(note); }
                }
            }
            finally { Native.FPDF_ClosePage(page); }
            return results;
        }
    }

    public void ChangeNote(int index, int annotationIndex, string? contents)
    {
        lock (Gate)
        {
            var page = Native.FPDF_LoadPage(Handle, index);
            if (page == IntPtr.Zero) throw new IOException("Cannot load page.");
            try
            {
                if (contents == null)
                {
                    if (Native.FPDFPage_RemoveAnnot(page, annotationIndex) == 0)
                        throw new IOException("Could not remove the note.");
                    return;
                }
                var note = Native.FPDFPage_GetAnnot(page, annotationIndex);
                if (note == IntPtr.Zero) throw new IOException("Cannot load note.");
                try
                {
                    if (Native.FPDFAnnot_SetStringValue(note, "Contents", contents) == 0)
                        throw new IOException("Could not update note.");
                }
                finally { Native.FPDFPage_CloseAnnot(note); }
            }
            finally { Native.FPDF_ClosePage(page); }
        }
    }
    public void Delete(int index)
    {
        lock (Gate)
        {
            if (Count <= 1) throw new InvalidOperationException("A document must contain at least one page.");
            int before = Count;
            Native.FPDFPage_Delete(Handle, index);
            if (Count != before - 1) throw new IOException("Could not delete the page.");
        }
    }

    public void Import(PdfDocument source, int index)
    {
        lock (Gate)
            if (Native.FPDF_ImportPages(Handle, source.Handle, IntPtr.Zero, index) == 0)
                throw new IOException("Could not import pages.");
    }

    public PdfDocument CopyForEditing()
    {
        lock (Gate)
        {
            using var stream = new MemoryStream();
            WriteTo(stream);
            return new PdfDocument(stream.ToArray(), password);
        }
    }

    public void Save(string path, CancellationToken cancellation = default, IProgress<long>? progress = null)
    {
        lock (Gate)
        {
            cancellation.ThrowIfCancellationRequested();
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew))
                {
                    WriteTo(stream, cancellation, progress);
                    stream.Flush(true);
                }
                cancellation.ThrowIfCancellationRequested();
                File.Move(temp, path, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    private void WriteTo(Stream stream, CancellationToken cancellation = default, IProgress<long>? progress = null)
    {
        long written = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Exception? failure = null;
        Native.Writer callback = (_, buffer, length) =>
        {
            try
            {
                cancellation.ThrowIfCancellationRequested();
                var bytes = new byte[checked((int)length)];
                Marshal.Copy(buffer, bytes, 0, bytes.Length);
                stream.Write(bytes);
                written += bytes.Length;
                if (watch.ElapsedMilliseconds >= 80)
                {
                    progress?.Report(written);
                    watch.Restart();
                }
                return 1;
            }
            catch (Exception ex)
            {
                failure ??= ex;
                return 0;
            }
        };
        cancellation.ThrowIfCancellationRequested();
        var writer = new Native.FileWrite { Version = 1, WriteBlock = callback };
        bool saved = Native.FPDF_SaveAsCopy(Handle, ref writer, 0) != 0;
        GC.KeepAlive(callback);
        cancellation.ThrowIfCancellationRequested();
        if (failure != null) throw new IOException("PDF save failed.", failure);
        if (!saved) throw new IOException("PDF save failed.");
        progress?.Report(written);
    }    public void Dispose()
    {
        lock (Gate)
        {
            if (handle == IntPtr.Zero) return;
            Native.FPDF_CloseDocument(handle);
            handle = IntPtr.Zero;
            if (data.IsAllocated) data.Free();
        }
    }

    private static class Native
    {
        private const string Dll = "pdfium.dll";
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int Writer(IntPtr self, IntPtr buffer, uint size);
        [StructLayout(LayoutKind.Sequential)] public struct FileWrite { public int Version; public Writer WriteBlock; }
        [DllImport(Dll)] public static extern void FPDF_InitLibrary();
        [DllImport(Dll)] public static extern uint FPDF_GetLastError();
        [DllImport(Dll)] public static extern IntPtr FPDF_LoadMemDocument64(IntPtr data, nuint size, [MarshalAs(UnmanagedType.LPUTF8Str)] string? password);
        [DllImport(Dll)] public static extern void FPDF_CloseDocument(IntPtr doc);
        [DllImport(Dll)] public static extern int FPDF_GetPageCount(IntPtr doc);
        [DllImport(Dll)] public static extern int FPDF_GetPageSizeByIndex(IntPtr doc, int index, out double width, out double height);
        [DllImport(Dll)] public static extern IntPtr FPDF_LoadPage(IntPtr doc, int index);
        [DllImport(Dll)] public static extern void FPDF_ClosePage(IntPtr page);
        [DllImport(Dll)] public static extern IntPtr FPDFBitmap_Create(int width, int height, int alpha);
        [DllImport(Dll)] public static extern IntPtr FPDFBitmap_CreateEx(int width, int height, int format, IntPtr buffer, int stride);
        [DllImport(Dll)] public static extern IntPtr FPDFPageObj_NewImageObj(IntPtr document);
        [DllImport(Dll)] public static extern int FPDFImageObj_SetBitmap(IntPtr pages, int count, IntPtr image, IntPtr bitmap);
        [DllImport(Dll)] public static extern int FPDFImageObj_SetMatrix(IntPtr image, double a, double b, double c, double d, double e, double f);
        [DllImport(Dll)] public static extern int FPDFPage_InsertObject(IntPtr page, IntPtr image);
        [DllImport(Dll)] public static extern int FPDFPage_GenerateContent(IntPtr page);
        [DllImport(Dll)] public static extern void FPDFPageObj_Destroy(IntPtr image);
        [DllImport(Dll)] public static extern void FPDFBitmap_FillRect(IntPtr bitmap, int left, int top, int width, int height, uint color);
        [DllImport(Dll)] public static extern void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int x, int y, int width, int height, int rotation, int flags);
        [DllImport(Dll)] public static extern IntPtr FPDFBitmap_GetBuffer(IntPtr bitmap);
        [DllImport(Dll)] public static extern int FPDFBitmap_GetStride(IntPtr bitmap);
        [DllImport(Dll)] public static extern void FPDFBitmap_Destroy(IntPtr bitmap);
        [DllImport(Dll)] public static extern IntPtr FPDFPage_New(IntPtr doc, int index, double width, double height);
        [DllImport(Dll)] public static extern void FPDFPage_Delete(IntPtr doc, int index);
        [DllImport(Dll)] public static extern int FPDF_ImportPages(IntPtr dest, IntPtr src, IntPtr range, int index);
        [StructLayout(LayoutKind.Sequential)] public struct Rect { public float Left, Top, Right, Bottom; }
        [DllImport(Dll)] public static extern IntPtr FPDFPage_CreateAnnot(IntPtr page, int subtype);
        [DllImport(Dll)] public static extern void FPDFPage_CloseAnnot(IntPtr annotation);
        [DllImport(Dll)] public static extern int FPDFPage_GetAnnotIndex(IntPtr page, IntPtr annotation);
        [DllImport(Dll)] public static extern int FPDFPage_RemoveAnnot(IntPtr page, int index);
        [DllImport(Dll)] public static extern int FPDF_DeviceToPage(IntPtr page, int x, int y, int w, int h, int rotation, int deviceX, int deviceY, out double pageX, out double pageY);
        [DllImport(Dll)] public static extern int FPDF_PageToDevice(IntPtr page, int x, int y, int w, int h, int rotation, double pageX, double pageY, out int deviceX, out int deviceY);
        [DllImport(Dll)] public static extern int FPDFAnnot_GetRect(IntPtr annotation, out Rect rect);
        [DllImport(Dll)] public static extern int FPDFAnnot_GetFlags(IntPtr annotation);
        [DllImport(Dll)] public static extern int FPDFAnnot_SetFlags(IntPtr annotation, int flags);
        [DllImport(Dll)] public static extern int FPDFAnnot_SetRect(IntPtr annotation, ref Rect rect);
        [DllImport(Dll)] public static extern int FPDFAnnot_SetStringValue(IntPtr annotation, [MarshalAs(UnmanagedType.LPStr)] string key, [MarshalAs(UnmanagedType.LPWStr)] string value);
        [DllImport(Dll)] public static extern int FPDF_MovePages(IntPtr doc, int[] indices, uint count, int destination);
        [DllImport(Dll)] public static extern int FPDFPage_GetAnnotCount(IntPtr page);
        [DllImport(Dll)] public static extern IntPtr FPDFPage_GetAnnot(IntPtr page, int index);
        [DllImport(Dll)] public static extern int FPDFAnnot_GetSubtype(IntPtr annotation);
        [DllImport(Dll)] public static extern uint FPDFAnnot_GetStringValue(IntPtr annotation, [MarshalAs(UnmanagedType.LPStr)] string key, [Out] byte[]? buffer, uint size);
        [DllImport(Dll)] public static extern int FPDF_SaveAsCopy(IntPtr doc, ref FileWrite writer, uint flags);
    }
}

internal sealed class PdfOpenException(uint code) : IOException($"Could not open PDF (PDFium error {code}).")
{
    public uint Code { get; } = code;
}










