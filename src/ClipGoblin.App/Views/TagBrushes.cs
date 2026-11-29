using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using ClipGoblin.Core.Tags;

namespace ClipGoblin.App.Views;

/// <summary>
/// Turns a tag colour into brushes from Styles/Tokens.axaml: the label's fill, and a text colour that stays
/// readable on it (dark on the light colours, white on red).
/// </summary>
public static class TagBrushes
{
    public static FuncValueConverter<TagColor, IBrush?> Background { get; } = new(color => Find(BackgroundKey(color)));

    public static FuncValueConverter<TagColor, IBrush?> Foreground { get; } = new(color => color == TagColor.Red
        ? Brushes.White
        : Find("WindowBackgroundBrush"));

    private static string BackgroundKey(TagColor color)
    {
        return color switch
        {
            TagColor.Gold => "TreasureGoldBrush",
            TagColor.Blue => "ClipBlueBrush",
            TagColor.Red => "YouTubeRedBrush",
            TagColor.Purple => "TagPurpleBrush",
            TagColor.Grey => "TagGreyBrush",
            _ => "GoblinGreenBrush",
        };
    }

    private static IBrush? Find(string key)
    {
        object? brush = null;
        Application.Current?.TryGetResource(key, theme: null, out brush);
        return brush as IBrush;
    }
}
