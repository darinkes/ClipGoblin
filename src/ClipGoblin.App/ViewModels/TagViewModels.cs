using ClipGoblin.Core.Tags;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ClipGoblin.App.ViewModels;

/// <summary>One tag on a card, with a hint where there is more to say (the title on YouTube).</summary>
public sealed record TagChip(Tag Tag, string? ToolTip)
{
    public string Name => Tag.Name;

    public TagColor Color => Tag.Color;
}

/// <summary>A tag in the sidebar: click it to show only recordings with that tag.</summary>
public sealed class TagGroupViewModel(Tag tag, int count)
{
    public Tag Tag { get; } = tag;

    public string Name => Tag.Name;

    public TagColor Color => Tag.Color;

    public int Count { get; } = count;
}

/// <summary>
/// A tag in the selection's "Tags" menu. Checked when every selected recording has it, unchecked when none
/// has it, undecided (null) for a mix; ticking or unticking applies it to the whole selection.
/// </summary>
public sealed class TagOptionViewModel(Tag tag, bool? isChecked, Action<Tag, bool> setTag) : ObservableObject
{
    private bool? _isChecked = isChecked;

    public Tag Tag { get; } = tag;

    public string Name => Tag.Name;

    public TagColor Color => Tag.Color;

    public bool? IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value || value is null)
            {
                return;
            }

            _isChecked = value;
            OnPropertyChanged();
            setTag(Tag, value.Value);
        }
    }
}

/// <summary>A tag in the settings, where its colour can be changed. Built-in tags can't be deleted.</summary>
public sealed class TagColorViewModel(Tag tag, Action<Tag, TagColor> setColor) : ObservableObject
{
    private TagColor _color = tag.Color;

    public static IReadOnlyList<TagColor> Colors { get; } = Enum.GetValues<TagColor>();

    public Tag Tag { get; } = tag;

    public string Name => Tag.Name;

    public IReadOnlyList<TagColor> AvailableColors => Colors;

    public TagColor Color
    {
        get => _color;
        set
        {
            if (_color == value)
            {
                return;
            }

            _color = value;
            OnPropertyChanged();
            setColor(Tag, value);
        }
    }
}
