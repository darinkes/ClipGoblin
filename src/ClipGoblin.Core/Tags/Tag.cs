using ClipGoblin.Core.Library;
using ClipGoblin.Core.Resources;

namespace ClipGoblin.Core.Tags;

/// <summary>The colours a tag can have. The UI maps each to a brush; user tags will pick from the same set.</summary>
public enum TagColor
{
    Green,
    Gold,
    Blue,
    Red,
    Purple,
    Grey,
}

/// <summary>A label on a recording, shown on its card and usable as a filter.</summary>
/// <param name="Id">Stable identifier. Built-in tags start with "builtin:", so user tags can never clash with them.</param>
/// <param name="IsBuiltIn">Built-in tags follow from facts about a recording and can't be edited or assigned by hand.</param>
public sealed record Tag(string Id, string Name, TagColor Color, bool IsBuiltIn);

/// <summary>
/// The tags ClipGoblin ships with. Each one is derived from what is known about a recording: how NVIDIA saved
/// it, or whether ClipGoblin uploaded it. Tags the user creates and assigns will come from the database later
/// and appear next to these.
/// </summary>
/// <remarks>
/// The names are in the user interface language, read once: the app sets that language before it first
/// touches these tags. Only the IDs are stored, so the names can change with the language.
/// </remarks>
public static class BuiltInTags
{
    public static Tag Replay { get; } = new("builtin:replay", TagStrings.Replay, TagColor.Green, IsBuiltIn: true);

    public static Tag Highlight { get; } = new("builtin:highlight", TagStrings.Highlight, TagColor.Gold, IsBuiltIn: true);

    public static Tag Clip { get; } = new("builtin:clip", TagStrings.Clip, TagColor.Blue, IsBuiltIn: true);

    public static Tag OnYouTube { get; } = new("builtin:youtube", TagStrings.OnYouTube, TagColor.Red, IsBuiltIn: true);

    /// <summary>All built-in tags in display order.</summary>
    public static IReadOnlyList<Tag> All { get; } = [Replay, Highlight, Clip, OnYouTube];

    /// <summary>The built-in tags of a recording, in display order.</summary>
    public static IReadOnlyList<Tag> For(Recording recording, bool isOnYouTube)
    {
        List<Tag> tags = [];
        Tag? kind = recording.Kind switch
        {
            RecordingKind.InstantReplay => Replay,
            RecordingKind.Highlight => Highlight,
            RecordingKind.Clip => Clip,
            _ => null,
        };
        if (kind is not null)
        {
            tags.Add(kind);
        }

        if (isOnYouTube)
        {
            tags.Add(OnYouTube);
        }

        return tags;
    }
}
