using ClipGoblin.App.Resources;
using ClipGoblin.App.Services;

namespace ClipGoblin.App.ViewModels;

/// <summary>A sidebar entry: one game (or "All recordings") with its disk usage.</summary>
public sealed class GameGroupViewModel(string name, int count, long sizeBytes, bool isAll = false)
{
    public string Name { get; } = name;
    public int Count { get; } = count;
    public long SizeBytes { get; } = sizeBytes;
    public bool IsAll { get; } = isAll;

    public string Summary => $"{Count} · {Format.Size(SizeBytes)}";

    /// <summary>The longer form for the page header, e.g. "23 recordings · 6.1 GB".</summary>
    public string Description =>
        Texts.ForCount(Count, LibraryStrings.GroupDescriptionOne, LibraryStrings.GroupDescriptionMany, Format.Size(SizeBytes));
}
