using System.IO;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Xps;
using System.Windows.Threading;

namespace B01PDF;

public partial class MainWindow
{
    private CancellationTokenSource? activeOperation;
    private bool closeApproved;
    private bool closePromptActive;
    private readonly DispatcherTimer operationResultTimer = new() { Interval = TimeSpan.FromSeconds(3) };

    private CancellationTokenSource BeginOperation(string name)
    {
        operationResultTimer.Stop();
        var operation = new CancellationTokenSource();
        activeOperation = operation;
        resizeTimer.Stop();
        sidebarTimer.Stop();
        CancelRenders();
        Toolbar.IsEnabled = false;
        WorkArea.IsEnabled = false;
        OperationPanel.Visibility = Visibility.Visible;
        OperationPanel.Focus();
        OperationBar.Visibility = Visibility.Visible;
        OperationBar.Value = 0;
        OperationBar.IsIndeterminate = true;
        OperationText.Text = $"{L(name)} · {L("Preparing")} · {L("ESC to cancel")}";
        return operation;
    }

    private void CancelActiveOperation()
    {
        if (activeOperation == null || activeOperation.IsCancellationRequested) return;
        OperationText.Text = L("Cancelling");
        activeOperation.Cancel();
    }

    private void EndOperation(CancellationTokenSource operation, string result, bool success)
    {
        if (!ReferenceEquals(activeOperation, operation)) return;
        activeOperation = null;
        operation.Dispose();
        Toolbar.IsEnabled = true;
        WorkArea.IsEnabled = true;
        OperationBar.IsIndeterminate = false;
        if (success) OperationBar.Value = 100;
        else OperationBar.Visibility = Visibility.Collapsed;
        OperationText.Text = L(result);
        operationResultTimer.Stop();
        operationResultTimer.Tick -= HideOperationResult;
        operationResultTimer.Tick += HideOperationResult;
        operationResultTimer.Start();
        if (document != null) ResetPages();
    }

    private void HideOperationResult(object? sender, EventArgs e)
    {
        operationResultTimer.Stop();
        if (activeOperation == null) OperationPanel.Visibility = Visibility.Collapsed;
    }

    private async Task<bool> SaveDocumentAsync(string destination)
    {
        if (document == null || activeOperation != null) return false;
        var target = document;
        string operationResult = "Operation failed";
        bool success = false;
        var operation = BeginOperation("Saving");
        long expected = 0;
        try
        {
            expected = new FileInfo(path).Length;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        var progress = new Progress<long>(bytes =>
        {
            if (!ReferenceEquals(activeOperation, operation) || operation.IsCancellationRequested) return;
            double percent = expected > 0 ? Math.Min(95, 100d * bytes / expected) : 0;
            OperationBar.IsIndeterminate = expected <= 0;
            if (expected > 0) OperationBar.Value = percent;
            string estimate = expected > 0 ? $" · ~{percent:F0}%" : "";
            OperationText.Text = $"{L("Saving")}{estimate} · {bytes / (1024d * 1024):F2} MB · {L("ESC to cancel")}";
        });
        try
        {
            await Task.Run(() => target.Save(destination, operation.Token, progress));
            path = destination;
            dirty = false;
            success = true;
            operationResult = "Save complete";
            return true;
        }
        catch (OperationCanceledException)
        {
            operationResult = "Operation cancelled";
            return false;
        }
        catch (Exception ex)
        {
            Error(ex);
            return false;
        }
        finally { EndOperation(operation, operationResult, success); }
    }

    private async void HandleClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (activeOperation != null)
        {
            e.Cancel = true;
            CancelActiveOperation();
            return;
        }
        if (closePromptActive)
        {
            e.Cancel = true;
            return;
        }
        if (!closeApproved && dirty)
        {
            e.Cancel = true;
            closePromptActive = true;
            bool accepted = false;
            try { accepted = await MayDiscardAsync(); }
            finally { closePromptActive = false; }
            if (accepted)
            {
                closeApproved = true;
                _ = Dispatcher.BeginInvoke(Close, DispatcherPriority.Normal);
            }
            return;
        }
        SavePreferences();
        resizeTimer.Stop();
        sidebarTimer.Stop();
        operationResultTimer.Stop();
        CancelRenders();
        document?.Dispose();
    }

    private async Task PrintDocumentAsync(PrintDialog dialog, int first, int last)
    {
        if (document == null || activeOperation != null) return;
        var target = document;
        first = Math.Clamp(first, 0, target.Count - 1);
        last = Math.Clamp(last, first, target.Count - 1);
        int total = last - first + 1;
        var size = new Size(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
        string queueName = dialog.PrintQueue.Name;
        string? serverName = dialog.PrintQueue.HostingPrintServer?.Name;
        using var ticketStream = dialog.PrintTicket.GetXmlStream();
        byte[] ticketXml = ticketStream.ToArray();
        string jobName = Path.GetFileName(path);

        bool success = false;
        string result = "Operation failed";
        var operation = BeginOperation("Printing");
        var progress = new Progress<int>(page =>
        {
            if (!ReferenceEquals(activeOperation, operation) || operation.IsCancellationRequested) return;
            OperationBar.IsIndeterminate = false;
            OperationBar.Value = Math.Max(OperationBar.Value, Math.Min(99, 100d * page / total));
            OperationText.Text = $"{L("Printing")} · {page}/{total} · {OperationBar.Value:F0}% · {L("ESC to cancel")}";
        });
        try
        {
            await RunStaAsync(() =>
            {
                operation.Token.ThrowIfCancellationRequested();
                bool local = string.IsNullOrWhiteSpace(serverName) || string.Equals(serverName.TrimStart((char)92), Environment.MachineName, StringComparison.OrdinalIgnoreCase) || string.Equals(serverName.TrimStart((char)92), "localhost", StringComparison.OrdinalIgnoreCase);
                using PrintServer server = local ? new LocalPrintServer() : new PrintServer(serverName!);
                using PrintQueue queue = server.GetPrintQueue(queueName);
                queue.CurrentJobSettings.Description = jobName;
                using var stream = new MemoryStream(ticketXml);
                var ticket = new PrintTicket(stream);
                var paginator = new PdfPaginator(target, first, last, size, operation.Token, progress);
                WritePrintJob(PrintQueue.CreateXpsDocumentWriter(queue), paginator, ticket, operation.Token);
            });
            success = true;
            result = "Print submitted";
        }
        catch (OperationCanceledException) { result = "Operation cancelled"; }
        catch (Exception ex) { Error(ex); }
        finally { EndOperation(operation, result, success); }
    }

    internal static Task RunStaAsync(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { action(); completion.TrySetResult(); }
            catch (Exception ex) { completion.TrySetException(ex); }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    internal static void WritePrintJob(XpsDocumentWriter writer, PdfPaginator paginator, PrintTicket ticket, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        var frame = new DispatcherFrame();
        Exception? failure = null;
        bool cancelled = false;
        bool completed = false;
        void Finish(Exception? error, bool wasCancelled)
        {
            if (completed) return;
            completed = true;
            failure = error;
            cancelled = wasCancelled;
            frame.Continue = false;
        }
        writer.WritingCompleted += (_, e) => Finish(e.Error, e.Cancelled);
        writer.WritingCancelled += (_, e) => Finish(e.Error, true);
        DispatcherUnhandledExceptionEventHandler unhandled = (_, e) =>
        {
            e.Handled = true;
            Finish(e.Exception, cancellation.IsCancellationRequested);
        };
        dispatcher.UnhandledException += unhandled;
        using var registration = cancellation.Register(() =>
        {
            dispatcher.BeginInvoke(() =>
            {
                if (completed) return;
                try { writer.CancelAsync(); }
                catch (Exception ex) { Finish(ex, false); }
            }, DispatcherPriority.Send);
        });
        try
        {
            writer.WriteAsync(paginator, ticket);
            if (!completed) Dispatcher.PushFrame(frame);
            if (cancelled || failure is OperationCanceledException) throw new OperationCanceledException(cancellation);
            if (failure != null) throw new IOException("Printing failed.", failure);
        }
        finally { dispatcher.UnhandledException -= unhandled; }
    }
}



