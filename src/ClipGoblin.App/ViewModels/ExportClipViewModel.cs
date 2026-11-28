using System.Collections.ObjectModel;
using ClipGoblin.App.Services;
using ClipGoblin.Core.Clips;
using ClipGoblin.Core.Platform;
using ClipGoblin.Media.Export;
using ClipGoblin.Media.Mpv;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClipGoblin.App.ViewModels;

/// <summary>A preset as offered in the dialog, with whether it can be used for this clip and why not.</summary>
public sealed record PresetOption(ExportPreset Preset, bool IsAvailable, string? Hint)
{
    public string Name => Preset.Name;
}

/// <summary>One way to handle the audio, e.g. "All tracks mixed" or "Only Mic".</summary>
public sealed record AudioChoice(string Name, ClipAudio Audio, int? TrackId);

/// <summary>One audio track of the recording, as the player knows it.</summary>
public sealed record ClipAudioTrack(int Id, string Name);

public enum ExportState
{
    Ready,
    Exporting,
    Done,
    Failed,
    Cancelled,
}

/// <summary>
/// The "Export clip" dialog: choose a preset, the audio and the target file, then export with progress.
/// </summary>
public sealed partial class ExportClipViewModel : ObservableObject
{
    private readonly IClipExporter _exporter;
    private readonly IReadOnlyList<ClipAudioTrack> _audioTracks;
    private readonly Func<string, bool> _fileExists;
    private ExportCapabilities? _capabilities;

    public ExportClipViewModel(
        IClipExporter exporter,
        RecordingViewModel recording,
        ClipRange range,
        IReadOnlyList<ClipAudioTrack> audioTracks,
        Func<string, bool> fileExists)
    {
        _exporter = exporter;
        Recording = recording;
        Range = range;
        _audioTracks = audioTracks;
        _fileExists = fileExists;
        OutputPath = ClipNaming.DefaultOutputPath(recording.Model, range, fileExists);
    }

    /// <summary>Raised after a successful export with the path of the new clip.</summary>
    public event Action<string>? Exported;

    /// <summary>Asks the view to close the dialog, e.g. to continue with the YouTube upload.</summary>
    public event Action? CloseRequested;

    /// <summary>Whether YouTube uploading is set up, so the dialog can offer it after the export.</summary>
    public bool CanUploadToYouTube { get; init; }

    /// <summary>True when the user chose "Upload to YouTube" after the export; the caller continues with it.</summary>
    public bool IsUploadRequested { get; private set; }

    public bool ShowUploadButton => CanUploadToYouTube && IsDone;

    public RecordingViewModel Recording { get; }

    public ClipRange Range { get; }

    public ObservableCollection<PresetOption> Presets { get; } = [];

    public ObservableCollection<AudioChoice> AudioChoices { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeEstimateText), nameof(ValidationError))]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    public partial PresetOption? SelectedPreset { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ValidationError))]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    public partial AudioChoice? SelectedAudio { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ValidationError), nameof(OutputFileName), nameof(OutputFolder))]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    public partial string OutputPath { get; set; }

    /// <summary>
    /// The file name part of <see cref="OutputPath"/>, editable on its own: the full path is long and
    /// would hide the name, which is what users actually want to change.
    /// </summary>
    public string OutputFileName
    {
        get => Path.GetFileName(OutputPath);
        set => OutputPath = Path.Combine(OutputFolder, value);
    }

    public string OutputFolder => Path.GetDirectoryName(OutputPath) ?? "";

    /// <summary>For lossless clips: where the clip really starts, if that differs noticeably from the in-mark.</summary>
    [ObservableProperty]
    public partial string? KeyframeHint { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(IsDone), nameof(ShowUploadButton))]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand), nameof(RevealCommand))]
    public partial ExportState State { get; set; }

    [ObservableProperty]
    public partial double ProgressFraction { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = "";

    public string RangeText =>
        $"{Format.Position(Range.StartSeconds)} – {Format.Position(Range.EndSeconds)} ({Format.Position(Range.DurationSeconds)})";

    public bool IsBusy => State == ExportState.Exporting;

    public bool IsDone => State == ExportState.Done;

    /// <summary>False when there is only one way to handle the audio, so the dialog can hide the choice.</summary>
    public bool HasAudioChoice => AudioChoices.Count > 1;

    /// <summary>Rough size of the result, so the user sees what e.g. "lossless" costs.</summary>
    public string SizeEstimateText
    {
        get
        {
            long? bytes = EstimateSizeBytes();
            return bytes is null ? "" : $"about {Format.Size(bytes.Value)}";
        }
    }

    /// <summary>Why the clip can't be exported as set up, or null if it can.</summary>
    public string? ValidationError
    {
        get
        {
            if (SelectedPreset is null || SelectedAudio is null)
            {
                return "Choose a preset and the audio.";
            }

            if (!SelectedPreset.IsAvailable)
            {
                return SelectedPreset.Hint;
            }

            if (string.IsNullOrWhiteSpace(OutputFileName))
            {
                return "Enter a file name for the clip.";
            }

            if (OutputFileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                return "The file name contains characters that aren't allowed.";
            }

            if (_fileExists(OutputPath))
            {
                return "A file with this name already exists.";
            }

            return CreateRequest().Validate();
        }
    }

    /// <summary>Asks the exporter what this PC can do and fills in the presets. Call once after creating.</summary>
    public async Task InitializeAsync()
    {
        _capabilities = await _exporter.GetCapabilitiesAsync();
        Presets.Clear();
        foreach (ExportPreset preset in ExportPreset.All)
        {
            Presets.Add(DescribePreset(preset, _capabilities));
        }

        SelectedPreset = Presets.FirstOrDefault(option => option.IsAvailable) ?? Presets.FirstOrDefault();
    }

    [RelayCommand(CanExecute = nameof(CanExport), IncludeCancelCommand = true)]
    private async Task ExportAsync(CancellationToken cancellationToken)
    {
        ExportRequest request = CreateRequest();
        var progress = new Progress<ExportProgress>(OnProgress);

        State = ExportState.Exporting;
        ProgressFraction = 0;
        StatusText = "Exporting…";
        try
        {
            await _exporter.ExportAsync(request, progress, cancellationToken);
            State = ExportState.Done;
            ProgressFraction = 1;
            StatusText = $"Saved as {Path.GetFileName(request.OutputPath)}";
            Exported?.Invoke(request.OutputPath);
        }
        catch (OperationCanceledException)
        {
            State = ExportState.Cancelled;
            StatusText = "Export cancelled. Nothing was saved.";
        }
        catch (Exception e) when (e is ClipExportException or ArgumentException)
        {
            State = ExportState.Failed;
            StatusText = $"Export failed: {e.Message}";
        }
    }

    [RelayCommand(CanExecute = nameof(IsDone))]
    private void Reveal()
    {
        FileActions.Reveal(OutputPath);
    }

    /// <summary>Closes this dialog and lets the caller open the upload dialog, so two dialogs never stack.</summary>
    [RelayCommand]
    private void UploadToYouTube()
    {
        IsUploadRequested = true;
        CloseRequested?.Invoke();
    }

    private bool CanExport()
    {
        return State != ExportState.Exporting && State != ExportState.Done && ValidationError is null;
    }

    partial void OnSelectedPresetChanged(PresetOption? value)
    {
        RebuildAudioChoices();
        _ = UpdateKeyframeHintAsync();
    }

    private void OnProgress(ExportProgress progress)
    {
        // A late report from a cancelled or failed export must not overwrite the final status.
        if (State != ExportState.Exporting)
        {
            return;
        }

        ProgressFraction = progress.Fraction;
        string percent = $"{progress.Fraction:P0}";
        StatusText = progress.Remaining is { } remaining
            ? $"Exporting… {percent}, {Format.Duration(remaining.TotalSeconds)} left"
            : $"Exporting… {percent}";
    }

    private ExportRequest CreateRequest()
    {
        return new ExportRequest(
            SourcePath: Recording.Model.Path,
            Range: Range,
            OutputPath: OutputPath,
            Preset: SelectedPreset?.Preset ?? ExportPreset.Lossless,
            Audio: SelectedAudio?.Audio ?? ClipAudio.AllTracks,
            AudioTrackId: SelectedAudio?.TrackId);
    }

    private PresetOption DescribePreset(ExportPreset preset, ExportCapabilities capabilities)
    {
        if (!capabilities.Supports(preset))
        {
            return new PresetOption(preset, IsAvailable: false, "No video encoder was found on this PC.");
        }

        if (preset.TargetSizeBytes is { } targetBytes
            && ClipBitrate.VideoKbpsForTargetSize(targetBytes, Range.DurationSeconds, preset.AudioBitrateKbps) is null)
        {
            double maxSeconds = ClipBitrate.MaxDurationSeconds(targetBytes, preset.AudioBitrateKbps);
            return new PresetOption(preset, IsAvailable: false,
                $"The clip is too long for {Format.Size(targetBytes)}; keep it under {Format.Duration(maxSeconds)}.");
        }

        if (capabilities.IsSlow(preset))
        {
            return new PresetOption(preset, IsAvailable: true, "Uses the Windows encoder (slower): no graphics card encoder was found.");
        }

        if (preset.Video == ClipVideoMode.Copy)
        {
            return new PresetOption(preset, IsAvailable: true, "Fastest, no quality loss.");
        }

        return new PresetOption(preset, IsAvailable: true, Hint: null);
    }

    /// <summary>
    /// Offers the audio handling the preset supports: copying keeps tracks apart or picks one,
    /// encoding mixes them or picks one. With a single track there is nothing to choose.
    /// </summary>
    private void RebuildAudioChoices()
    {
        AudioChoices.Clear();
        if (SelectedPreset is null)
        {
            return;
        }

        bool isCopy = SelectedPreset.Preset.Video == ClipVideoMode.Copy;
        if (_audioTracks.Count == 0)
        {
            AudioChoices.Add(new AudioChoice("Original audio", isCopy ? ClipAudio.AllTracks : ClipAudio.Mixed, null));
        }
        else if (_audioTracks.Count == 1)
        {
            ClipAudio audio = isCopy ? ClipAudio.AllTracks : ClipAudio.SingleTrack;
            int? trackId = isCopy ? null : _audioTracks[0].Id;
            AudioChoices.Add(new AudioChoice("Original audio", audio, trackId));
        }
        else
        {
            AudioChoices.Add(isCopy
                ? new AudioChoice("All tracks, kept separate", ClipAudio.AllTracks, null)
                : new AudioChoice("All tracks mixed", ClipAudio.Mixed, null));
            foreach (ClipAudioTrack track in _audioTracks)
            {
                AudioChoices.Add(new AudioChoice($"Only {track.Name}", ClipAudio.SingleTrack, track.Id));
            }
        }

        SelectedAudio = AudioChoices[0];
        OnPropertyChanged(nameof(HasAudioChoice));
    }

    private async Task UpdateKeyframeHintAsync()
    {
        KeyframeHint = null;
        if (SelectedPreset?.Preset.Video != ClipVideoMode.Copy)
        {
            return;
        }

        double actualStart;
        try
        {
            actualStart = await _exporter.GetLosslessStartAsync(Recording.Model.Path, Range.StartSeconds);
        }
        catch (Exception e) when (e is ClipExportException or MpvException or IOException or TimeoutException)
        {
            // The hint is only informative; without it the export still works.
            return;
        }

        // The user may have picked another preset while the keyframe was looked up.
        if (SelectedPreset?.Preset.Video != ClipVideoMode.Copy)
        {
            return;
        }

        // Copying can only start at a keyframe, so the start moves back to one; the end is exact.
        // Differences below a frame or two aren't visible, so the hint only appears when the start moves noticeably.
        if (Range.StartSeconds - actualStart > 0.05)
        {
            KeyframeHint = $"Lossless clips start at a keyframe: this one starts at {Format.Position(actualStart)}.";
        }
    }

    private long? EstimateSizeBytes()
    {
        if (SelectedPreset is null)
        {
            return null;
        }

        ExportPreset preset = SelectedPreset.Preset;
        double seconds = Range.DurationSeconds;
        if (preset.Video == ClipVideoMode.Encode)
        {
            // The same calculation the exporter uses, so the estimate matches the file.
            return ClipBitrate.EstimatedSizeBytes(preset, seconds);
        }

        // Copying keeps the original bitrate, so the clip is the same share of the file as of the duration.
        double recordingSeconds = Recording.Info?.DurationSeconds ?? 0;
        return recordingSeconds > 0 ? (long)(Recording.Model.SizeBytes * seconds / recordingSeconds) : null;
    }
}
