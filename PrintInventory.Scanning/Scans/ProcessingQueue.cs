using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace PrintInventory.Scanning.Scans;

// Runs the heavy work one scan at a time in the background (the GPU can do only one).
// The phone asks for the state again and again; it does not wait for the request.
public class ProcessingQueue(
    ScanStore store, PhotoPreparer preparer, IReconstructionEngine engine, ModelProcessor processor,
    ILogger<ProcessingQueue> logger) : BackgroundService
{
    private readonly Channel<string> waiting = Channel.CreateUnbounded<string>();

    // Returns an error for the user, or null when the scan was queued.
    public string? Enqueue(Scan scan)
    {
        if (engine.UnavailableReason is string reason)
        {
            return reason;
        }
        if (scan.State == ScanState.Processing)
        {
            return "Bu tarama zaten işleniyor.";
        }
        if (store.PhotoCount(scan.Id) < 3)
        {
            return "Önce fotoğraf yükleyin.";
        }
        store.Change(scan.Id, s => s with { State = ScanState.Processing, Error = null });
        waiting.Writer.TryWrite(scan.Id);
        return null;
    }

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        await foreach (string id in waiting.Reader.ReadAllAsync(stopping))
        {
            try
            {
                await ProcessAsync(id, stopping);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                MarkFailed(id, "İşlem yarıda kaldı (program kapatıldı). Tekrar başlatın.");
                return;
            }
            catch (Exception error)
            {
                logger.LogError(error, "Scan {Id} failed", id);
                MarkFailed(id, error.Message);
            }
        }
    }

    private async Task ProcessAsync(string id, CancellationToken cancel)
    {
        if (store.Find(id) is not { } scan)
        {
            return; // deleted while waiting
        }
        if (!scan.PhotosPrepared)
        {
            PrepareResult prepared = await preparer.PrepareAsync(store.OriginalsFolder(id), store.ImagesFolder(id), cancel);
            if (prepared.Converted < 3)
            {
                throw new InvalidOperationException("Kullanılabilir fotoğraf çok az.");
            }
            scan = store.Change(id, s => s with { PhotosPrepared = true });
        }

        string work = Path.Combine(store.Folder(id), "work");
        Directory.CreateDirectory(work);
        string stl = await engine.ReconstructAsync(store.ImagesFolder(id), work, cancel);
        await using FileStream file = File.OpenRead(stl);
        await processor.AcceptAsync(scan, file, cancel);
    }

    private void MarkFailed(string id, string message)
    {
        if (store.Find(id) != null)
        {
            store.Change(id, s => s with { State = ScanState.Failed, Error = message });
        }
    }
}
