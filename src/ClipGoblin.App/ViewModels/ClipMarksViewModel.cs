using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClipGoblin.App.ViewModels;

/// <summary>
/// In and out marks for cutting a clip from the playing recording.
/// A missing in-mark means "from the start", a missing out-mark "to the end".
/// </summary>
public sealed partial class ClipMarksViewModel : ObservableObject
{
    private readonly Func<double> _currentPosition;
    private readonly Func<double> _duration;

    public ClipMarksViewModel(Func<double> currentPosition, Func<double> duration)
    {
        _currentPosition = currentPosition;
        _duration = duration;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMarks), nameof(Start), nameof(End), nameof(RangeText))]
    public partial double? InMark { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMarks), nameof(Start), nameof(End), nameof(RangeText))]
    public partial double? OutMark { get; set; }

    public bool HasMarks => InMark is not null || OutMark is not null;

    /// <summary>Clip start in seconds: the in-mark, or the beginning.</summary>
    public double Start => InMark ?? 0;

    /// <summary>Clip end in seconds: the out-mark, or the end of the recording.</summary>
    public double End => OutMark ?? _duration();

    public double Length => Math.Max(0, End - Start);

    public string RangeText => HasMarks ? $"Clip {FormatTime(Start)} – {FormatTime(End)} ({FormatTime(Length)})" : "";

    /// <summary>Forgets both marks, e.g. when another recording is opened.</summary>
    public void Reset()
    {
        InMark = null;
        OutMark = null;
    }

    /// <summary>The recording's duration became known; the default end depends on it.</summary>
    public void NotifyDurationChanged()
    {
        OnPropertyChanged(nameof(End));
        OnPropertyChanged(nameof(RangeText));
    }

    /// <summary>Marks the current position as the clip start. An out-mark before it is dropped.</summary>
    [RelayCommand]
    private void SetIn()
    {
        double position = _currentPosition();
        if (OutMark <= position)
        {
            OutMark = null;
        }

        InMark = position;
    }

    /// <summary>Marks the current position as the clip end. An in-mark after it is dropped.</summary>
    [RelayCommand]
    private void SetOut()
    {
        double position = _currentPosition();
        if (InMark >= position)
        {
            InMark = null;
        }

        OutMark = position;
    }

    [RelayCommand]
    private void Clear()
    {
        Reset();
    }

    private static string FormatTime(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return time.ToString(seconds >= 3600 ? @"h\:mm\:ss\.f" : @"m\:ss\.f");
    }
}
