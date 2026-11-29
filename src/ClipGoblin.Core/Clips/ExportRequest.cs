using ClipGoblin.Core.Resources;

namespace ClipGoblin.Core.Clips;

/// <summary>Everything needed to export one clip.</summary>
/// <param name="AudioTrackId">mpv track id when <paramref name="Audio"/> is <see cref="ClipAudio.SingleTrack"/>, otherwise null.</param>
public sealed record ExportRequest(
    string SourcePath,
    ClipRange Range,
    string OutputPath,
    ExportPreset Preset,
    ClipAudio Audio,
    int? AudioTrackId)
{
    /// <summary>
    /// Returns why the request cannot be exported, or null if it can. Exporters run the same check,
    /// so an editor can show the problem before starting.
    /// </summary>
    public string? Validate()
    {
        if (!Preset.SupportedAudio.Contains(Audio))
        {
            return $"\"{Preset.Name}\" cannot export the audio as {Audio}.";
        }

        if (Audio == ClipAudio.SingleTrack && AudioTrackId is null)
        {
            return CoreStrings.ExportChooseTrack;
        }

        if (string.Equals(Path.GetFullPath(SourcePath), Path.GetFullPath(OutputPath), StringComparison.OrdinalIgnoreCase))
        {
            return CoreStrings.ExportOverwritesRecording;
        }

        return null;
    }
}

/// <summary>How far an export is.</summary>
/// <param name="Fraction">0 to 1; exactly 1 is reported once when the export has finished.</param>
/// <param name="Remaining">Estimated time left, or null while there is no estimate yet.</param>
public readonly record struct ExportProgress(double Fraction, TimeSpan? Remaining);
