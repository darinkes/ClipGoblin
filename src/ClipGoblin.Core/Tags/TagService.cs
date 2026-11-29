using ClipGoblin.Core.Library;

namespace ClipGoblin.Core.Tags;

/// <summary>
/// The tags of the library: which tags exist and which tags each recording has. Built-in tags are set
/// automatically from what is known about a recording and can be recoloured but never renamed or deleted.
/// The user can make tags of their own and rename, recolour or delete them. Any tag can be added to or
/// removed from a single recording, and that change wins over the automatic one.
/// Thread-safe; changes are saved right away.
/// </summary>
public sealed class TagService
{
    /// <summary>The colours new tags get in turn, so a few new tags don't all look the same.</summary>
    private static readonly TagColor[] s_newTagColors =
        [TagColor.Purple, TagColor.Blue, TagColor.Gold, TagColor.Green, TagColor.Grey, TagColor.Red];

    private readonly LibraryDatabase _database;
    private readonly Lock _lock = new();

    /// <summary>Colours the user chose for built-in tags.</summary>
    private readonly Dictionary<string, TagColor> _builtInColors = [];

    private readonly List<Tag> _userTags = [];

    /// <summary>Per normalized path: the tags added (true) or removed (false) by the user.</summary>
    private readonly Dictionary<string, Dictionary<string, bool>> _changes = [];

    public TagService(LibraryDatabase database)
    {
        _database = database;
        foreach ((string tagId, string colorName) in database.GetTagColors())
        {
            if (Enum.TryParse(colorName, out TagColor color))
            {
                _builtInColors[tagId] = color;
            }
        }

        foreach ((string id, string name, string colorName) in database.GetUserTags())
        {
            TagColor color = Enum.TryParse(colorName, out TagColor parsed) ? parsed : TagColor.Grey;
            _userTags.Add(new Tag(id, name, color, IsBuiltIn: false));
        }

        foreach ((string path, string tagId, bool assigned) in database.GetTagChanges())
        {
            ChangesFor(path)[tagId] = assigned;
        }
    }

    /// <summary>Raised after tags or a recording's tags changed, on the thread that changed them.</summary>
    public event EventHandler? Changed;

    /// <summary>Every tag in display order: the built-in ones first, then the user's alphabetically.</summary>
    public IReadOnlyList<Tag> All
    {
        get
        {
            lock (_lock)
            {
                return AllUnlocked();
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
            foreach (Tag tag in AllUnlocked())
            {
                bool hasTag = changes is not null && changes.TryGetValue(tag.Id, out bool assigned)
                    ? assigned
                    : automatic.Contains(tag.Id);
                if (hasTag)
                {
                    tags.Add(tag);
                }
            }

            return tags;
        }
    }

    /// <summary>
    /// Makes a tag of the user's. A name that already exists, also as a built-in tag, returns that tag instead
    /// of a second one with the same name.
    /// </summary>
    public Tag CreateTag(string name)
    {
        string trimmed = name.Trim();
        if (trimmed.Length == 0)
        {
            throw new ArgumentException("A tag needs a name.", nameof(name));
        }

        Tag tag;
        lock (_lock)
        {
            Tag? existing = AllUnlocked().FirstOrDefault(other => NamesEqual(other.Name, trimmed));
            if (existing is not null)
            {
                return existing;
            }

            TagColor color = s_newTagColors[_userTags.Count % s_newTagColors.Length];
            tag = new Tag($"user:{Guid.NewGuid():N}", trimmed, color, IsBuiltIn: false);
            _userTags.Add(tag);
        }

        _database.SaveUserTag(tag.Id, tag.Name, tag.Color.ToString());
        Changed?.Invoke(this, EventArgs.Empty);
        return tag;
    }

    /// <summary>Renames a tag of the user's; built-in tags keep their names. False when the name is empty or taken.</summary>
    public bool RenameTag(Tag tag, string newName)
    {
        string trimmed = newName.Trim();
        Tag renamed;
        lock (_lock)
        {
            int index = _userTags.FindIndex(userTag => userTag.Id == tag.Id);
            bool isTaken = AllUnlocked().Any(other => other.Id != tag.Id && NamesEqual(other.Name, trimmed));
            if (index < 0 || trimmed.Length == 0 || isTaken)
            {
                return false;
            }

            renamed = _userTags[index] with { Name = trimmed };
            _userTags[index] = renamed;
        }

        _database.SaveUserTag(renamed.Id, renamed.Name, renamed.Color.ToString());
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Deletes a tag of the user's and takes it off every recording; built-in tags can't be deleted.</summary>
    public bool DeleteTag(Tag tag)
    {
        lock (_lock)
        {
            if (_userTags.RemoveAll(userTag => userTag.Id == tag.Id) == 0)
            {
                return false;
            }

            foreach (Dictionary<string, bool> changes in _changes.Values)
            {
                changes.Remove(tag.Id);
            }
        }

        _database.DeleteUserTag(tag.Id);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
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

    /// <summary>Gives a tag another colour, built-in or not.</summary>
    public void SetColor(Tag tag, TagColor color)
    {
        Tag? userTag = null;
        lock (_lock)
        {
            int index = _userTags.FindIndex(other => other.Id == tag.Id);
            if (index >= 0)
            {
                userTag = _userTags[index] with { Color = color };
                _userTags[index] = userTag;
            }
            else
            {
                _builtInColors[tag.Id] = color;
            }
        }

        if (userTag is not null)
        {
            _database.SaveUserTag(userTag.Id, userTag.Name, color.ToString());
        }
        else
        {
            _database.SetTagColor(tag.Id, color.ToString());
        }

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

    /// <summary>Call with the lock held.</summary>
    private List<Tag> AllUnlocked()
    {
        List<Tag> tags = [.. BuiltInTags.All.Select(WithChosenColor)];
        tags.AddRange(_userTags.OrderBy(tag => tag.Name, StringComparer.CurrentCultureIgnoreCase));
        return tags;
    }

    private Tag WithChosenColor(Tag tag)
    {
        return _builtInColors.TryGetValue(tag.Id, out TagColor color) ? tag with { Color = color } : tag;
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

    private static bool NamesEqual(string first, string second)
    {
        return string.Equals(first, second, StringComparison.CurrentCultureIgnoreCase);
    }
}
