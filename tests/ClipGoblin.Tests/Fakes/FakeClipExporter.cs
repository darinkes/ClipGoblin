using ClipGoblin.Core.Clips;
using ClipGoblin.Media.Export;

namespace ClipGoblin.Tests.Fakes;

/// <summary>
/// Stands in for the real exporter. The export only finishes when the test calls <see cref="Complete"/>
/// or <see cref="Fail"/>, so tests can look at the dialog while it is busy.
/// </summary>
internal sealed class FakeClipExporter : IClipExporter
{
    private TaskCompletionSource? _export;

    public ExportCapabilities Capabilities { get; set; } = new(HardwareH264: true, SoftwareH264: true);

    /// <summary>Where lossless clips "really" start; defaults to exactly the requested time.</summary>
    public Func<double, double> LosslessStart { get; set; } = start => start;

    public ExportRequest? LastRequest { get; private set; }

    public IProgress<ExportProgress>? LastProgress { get; private set; }

    public Task<ExportCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(Capabilities);
    }

    public Task<double> GetLosslessStartAsync(string sourcePath, double startSeconds, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(LosslessStart(startSeconds));
    }

    public async Task ExportAsync(ExportRequest request, IProgress<ExportProgress>? progress, CancellationToken cancellationToken = default)
    {
        LastRequest = request;
        LastProgress = progress;
        _export = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using (cancellationToken.Register(() => _export.TrySetCanceled(cancellationToken)))
        {
            await _export.Task;
        }
    }

    public void Complete()
    {
        _export?.TrySetResult();
    }

    public void Fail(string message)
    {
        _export?.TrySetException(new ClipExportException(message));
    }
}
