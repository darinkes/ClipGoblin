namespace ClipGoblin.Core.YouTube;

public enum VideoPrivacy
{
    Private,
    Unlisted,
    Public,
}

/// <summary>Title, description and visibility of an uploaded video.</summary>
public sealed record VideoMetadata(
    string Title,
    string Description,
    IReadOnlyList<string> Tags,
    VideoPrivacy Privacy)
{
    public const int MaxTitleLength = 100;
    public const int MaxDescriptionLength = 5000;

    /// <summary>YouTube's tag limit counts all tags together, including separators.</summary>
    public const int MaxTagsLength = 500;

    /// <summary>YouTube's "Gaming" category.</summary>
    public const string GamingCategoryId = "20";

    /// <summary>Returns why YouTube would reject the metadata, or null if it is fine.</summary>
    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Title))
        {
            return "The title must not be empty.";
        }

        if (Title.Length > MaxTitleLength)
        {
            return $"The title can have at most {MaxTitleLength} characters.";
        }

        // YouTube rejects angle brackets in titles and descriptions.
        if (Title.Contains('<') || Title.Contains('>') || Description.Contains('<') || Description.Contains('>'))
        {
            return "Title and description cannot contain < or >.";
        }

        if (Description.Length > MaxDescriptionLength)
        {
            return $"The description can have at most {MaxDescriptionLength} characters.";
        }

        if (Tags.Sum(tag => tag.Length + 1) > MaxTagsLength)
        {
            return $"The tags can have at most {MaxTagsLength} characters together.";
        }

        return null;
    }

    internal VideoResource ToResource()
    {
        var snippet = new VideoSnippet(Title.Trim(), Description, Tags, GamingCategoryId);
        var status = new VideoStatus(ToApiValue(Privacy), SelfDeclaredMadeForKids: false);
        return new VideoResource(Id: null, snippet, status);
    }

    private static string ToApiValue(VideoPrivacy privacy)
    {
        return privacy switch
        {
            VideoPrivacy.Public => "public",
            VideoPrivacy.Unlisted => "unlisted",
            _ => "private",
        };
    }
}

/// <summary>How far an upload is.</summary>
public readonly record struct UploadProgress(long BytesSent, long TotalBytes)
{
    public double Fraction => TotalBytes > 0 ? (double)BytesSent / TotalBytes : 0;
}

/// <summary>A finished upload.</summary>
public sealed record UploadedVideo(string VideoId)
{
    public Uri WatchUri => new($"https://youtu.be/{VideoId}");
}
