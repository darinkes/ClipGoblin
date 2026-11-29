using ClipGoblin.Core.Library;

namespace ClipGoblin.Core.Tags;

/// <summary>
/// The tags of the library: which tags exist (with the colours the user chose) and which tags each recording
/// has. Built-in tags are set automatically from what is known about a recording; the user can add or remove
/// any tag on a single recording, and that change wins over the automatic one. Built-in tags can be
/// recoloured but never deleted. Tags the user creates will be added to <see cref="All"/> later.
/// Thread-safe; changes are saved right away.
/// </summary>
public sealed class TagService
{
    private readonly LibraryDatabase _database;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, TagColor> _colors = [];

    /// <summary>Per normalized path: the tags added (true) or removed (false) by the user.</summary>
    private readonly Dictionary<string, Dictionary<string, bool>> _changes = [];

    public TagService(LibraryDatabase database)
    {
        _database = database;
        foreach ((string tagId, string colorName) in database.GetTagColors())
        {
            if (Enum.TryParse(colorName, out TagColor color))
            {
                _colors[tagId] = color;
            }
        }

        foreach ((string path, string tagId, bool assigned) in database.GetTagChanges())
        {
            ChangesFor(path)[tagId] = assigned;
        }
    }

    /// <summary>Raised after a tag's colour or a recording's tags changed, on the thread that changed them.</summary>
    public event EventHandler? Changed;

    /// <summary>Every tag in display order, with the colours the user chose.</summary>
    public IReadOnlyList<Tag> All
    {
        get
        {
            lock (_lock)
            {
                return [.. BuiltInTags.All.Select(WithChosenColor)];
            }
        }
    }

    /// <summary>The tags of a recording: its automatic tags plus the ones the user added, minus the ones removed.</summary>
    public IReadOnlyList<Tag> TagsFor(Recording recording, bool isOnYouTube)
    {
        HashSet<string> automatic = [.. BuiltInTags.For(recording, isOnYouTube).Select(tag => tag.Id)];
        string path = LibraryDatabase.NormalizePath(recording.Path);
        lock (_lock)
        {
            Dictionary<string, bool>? changes = _changes.GetValueOrDefault(path);
            List<Tag> tags = [];
            foreach (Tag tag in BuiltInTags.All)
            {
                bool hasTag = changes is not null && changes.TryGetValue(tag.Id, out bool assigned)
                    ? assigned
                    : automatic.Contains(tag.Id);
                if (hasTag)
                {
                    tags.Add(WithChosenColor(tag));
                }
            }

            return tags;
        }
    }

    /// <summary>Adds or removes a tag on one recording. Matching the automatic choice again forgets the change.</summary>
    public void SetTag(Recording recording, bool isOnYouTube, Tag tag, bool assigned)
    {
        bool isAutomatic = BuiltInTags.For(recording, isOnYouTube).Any(automaticTag => automaticTag.Id == tag.Id);
        bool? change = assigned == isAutomatic ? null : assigned;
        string path = LibraryDatabase.NormalizePath(recording.Path);
        lock (_lock)
        {
            if (change is null)
            {
                ChangesFor(path).Remove(tag.Id);
            }
            else
            {
                ChangesFor(path)[tag.Id] = change.Value;
            }
        }

        _database.SetTagChange(recording.Path, tag.Id, change);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Gives a tag another colour; built-in tags too.</summary>
    public void SetColor(Tag tag, TagColor color)
    {
        lock (_lock)
        {
            _colors[tag.Id] = color;
        }

        _database.SetTagColor(tag.Id, color.ToString());
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Keeps a recording's tag changes when it is renamed or moved in ClipGoblin.</summary>
    public void MovePath(string oldPath, string newPath)
    {
        string oldKey = LibraryDatabase.NormalizePath(oldPath);
        string newKey = LibraryDatabase.NormalizePath(newPath);
        lock (_lock)
        {
            if (_changes.Remove(oldKey, out Dictionary<string, bool>? changes))
            {
                _changes[newKey] = changes;
            }
        }

        _database.MoveTagChanges(oldPath, newPath);
    }

    /// <summary>Drops the tag changes of a deleted recording.</summary>
    public void Forget(string path)
    {
        lock (_lock)
        {
            _changes.Remove(LibraryDatabase.NormalizePath(path));
        }

        _database.MoveTagChanges(path, newPath: null);
    }

    private Tag WithChosenColor(Tag tag)
    {
        return _colors.TryGetValue(tag.Id, out TagColor color) ? tag with { Color = color } : tag;
    }

    private Dictionary<string, bool> ChangesFor(string normalizedPath)
    {
        if (!_changes.TryGetValue(normalizedPath, out Dictionary<string, bool>? changes))
        {
            changes = [];
            _changes[normalizedPath] = changes;
        }

        return changes;
    }
}
