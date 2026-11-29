using ClipGoblin.App.Resources;
using ClipGoblin.Core.Tags;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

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

/// <summary>What the settings page can do with a tag; the library implements it with the tag service.</summary>
public interface ITagEditor
{
    void SetColor(Tag tag, TagColor color);

    /// <summary>False when the name is empty or already taken; the old name stays then.</summary>
    bool Rename(Tag tag, string newName);

    /// <summary>Asks first, then deletes; only for the user's own tags.</summary>
    Task DeleteAsync(Tag tag, int recordingCount);
}

/// <summary>
/// A tag in the settings: every tag can be recoloured; the user's own tags can also be renamed and deleted,
/// built-in ones are locked.
/// </summary>
public sealed partial class TagSettingViewModel(Tag tag, int recordingCount, ITagEditor editor) : ObservableObject
{
    private TagColor _color = tag.Color;
    private string _name = tag.Name;

    public static IReadOnlyList<TagColor> Colors { get; } = Enum.GetValues<TagColor>();

    public Tag Tag { get; } = tag;

    public bool IsBuiltIn => Tag.IsBuiltIn;

    public bool IsEditable => !Tag.IsBuiltIn;

    public IReadOnlyList<TagColor> AvailableColors => Colors;

    public string CountText => Texts.ForCount(recordingCount, LibraryStrings.RecordingCountOne, LibraryStrings.RecordingCountMany);

    /// <summary>Renames when the text box loses focus; an empty or taken name falls back to the old one.</summary>
    public string Name
    {
        get => _name;
        set
        {
            if (_name == value)
            {
                return;
            }

            if (editor.Rename(Tag, value))
            {
                _name = value.Trim();
            }

            // Also after a refused rename, so the text box shows the name that is really in use.
            OnPropertyChanged();
        }
    }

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
            editor.SetColor(Tag, value);
        }
    }

    [RelayCommand(CanExecute = nameof(IsEditable))]
    private Task DeleteAsync()
    {
        return editor.DeleteAsync(Tag, recordingCount);
    }
}
