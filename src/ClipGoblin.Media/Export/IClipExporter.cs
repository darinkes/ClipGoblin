using ClipGoblin.Core.Clips;

namespace ClipGoblin.Media.Export;

/// <summary>Cuts and exports clips from recordings.</summary>
public interface IClipExporter
{
    /// <summary>What this machine can export; the result is cached after the first call.</summary>
    Task<ExportCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Where a lossless clip starting at <paramref name="startSeconds"/> really starts: copying cannot
    /// start between keyframes.
    /// </summary>
    Task<double> GetLosslessStartAsync(string sourcePath, double startSeconds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes the clip. The file only appears at <see cref="ExportRequest.OutputPath"/> once it is complete;
    /// on cancellation or failure nothing is left behind.
    /// </summary>
    /// <exception cref="ArgumentException">The request is invalid (see <see cref="ExportRequest.Validate"/>).</exception>
    /// <exception cref="ClipExportException">The export failed.</exception>
    /// <exception cref="OperationCanceledException">The export was cancelled.</exception>
    Task ExportAsync(ExportRequest request, IProgress<ExportProgress>? progress, CancellationToken cancellationToken = default);
}

/// <summary>Which encoders are available.</summary>
/// <param name="HardwareH264">A GPU encoder (NVIDIA NVENC, AMD AMF or Intel Quick Sync): fast.</param>
/// <param name="SoftwareH264">Windows' Media Foundation encoder: works without a suitable GPU, but slower.</param>
public sealed record ExportCapabilities(bool HardwareH264, bool SoftwareH264)
{
    /// <summary>Whether <paramref name="preset"/> can be exported at all; the single source of truth for the UI.</summary>
    public bool Supports(ExportPreset preset)
    {
        return preset.Video == ClipVideoMode.Copy || HardwareH264 || SoftwareH264;
    }

    /// <summary>True if the preset only works with the slow software encoder, worth a hint in the UI.</summary>
    public bool IsSlow(ExportPreset preset)
    {
        return preset.Video == ClipVideoMode.Encode && !HardwareH264 && SoftwareH264;
    }
}

public sealed class ClipExportException(string message, Exception? innerException = null) : Exception(message, innerException);
