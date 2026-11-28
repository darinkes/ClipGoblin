using System.Diagnostics.CodeAnalysis;

namespace ClipGoblin.Core.Clips;

/// <summary>The part of a recording that becomes a clip, in seconds from the start of the file.</summary>
public sealed record ClipRange
{
    public ClipRange(double startSeconds, double endSeconds)
    {
        string? error = Validate(startSeconds, endSeconds);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        StartSeconds = startSeconds;
        EndSeconds = endSeconds;
    }

    public double StartSeconds { get; }

    public double EndSeconds { get; }

    public double DurationSeconds => EndSeconds - StartSeconds;

    /// <summary>Returns why the marks don't form a valid range, or null if they do.</summary>
    public static string? Validate(double startSeconds, double endSeconds)
    {
        if (!double.IsFinite(startSeconds) || !double.IsFinite(endSeconds))
        {
            return "Start and end must be set.";
        }

        if (startSeconds < 0)
        {
            return "The start must not be before the beginning of the recording.";
        }

        if (endSeconds <= startSeconds)
        {
            return "The end must be after the start.";
        }

        return null;
    }

    /// <summary>Creates the range without throwing, so an editor can show <paramref name="error"/> next to the marks.</summary>
    public static bool TryCreate(
        double startSeconds,
        double endSeconds,
        [NotNullWhen(true)] out ClipRange? range,
        [NotNullWhen(false)] out string? error)
    {
        error = Validate(startSeconds, endSeconds);
        range = error is null ? new ClipRange(startSeconds, endSeconds) : null;
        return range is not null;
    }
}
