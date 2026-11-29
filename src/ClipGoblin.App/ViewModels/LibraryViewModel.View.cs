using ClipGoblin.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClipGoblin.App.ViewModels;

/// <summary>A column of the details list whose header sorts the library.</summary>
public enum DetailsColumn
{
    Title,
    Date,
    Length,
    Size,
}

/// <summary>
/// How the library shows its recordings: cards of an adjustable size or a details list, both remembered
/// in the settings. The column headers of the details list sort through the same sort options as the menu.
/// </summary>
public sealed partial class LibraryViewModel
{
    public const double MinCardWidth = 180;
    public const double MaxCardWidth = 400;
    public const double DefaultCardWidth = 256;

    /// <summary>How much one notch of Ctrl+mouse wheel changes the card width.</summary>
    private const double CardWidthStep = 20;

    private const string AscendingGlyph = "▲";
    private const string DescendingGlyph = "▼";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCardsLayout), nameof(IsDetailsLayout))]
    public partial LibraryLayout Layout { get; set; }

    public bool IsCardsLayout => Layout == LibraryLayout.Cards;

    public bool IsDetailsLayout => Layout == LibraryLayout.Details;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ThumbnailHeight))]
    public partial double CardWidth { get; set; } = DefaultCardWidth;

    /// <summary>Thumbnails keep the 16:9 of the recordings at every card size.</summary>
    public double ThumbnailHeight => Math.Round(CardWidth * 9 / 16);

    // Sort arrows for the column headers; empty for columns that don't decide the order.
    public string TitleSortGlyph => SortGlyph(DetailsColumn.Title);

    public string DateSortGlyph => SortGlyph(DetailsColumn.Date);

    public string LengthSortGlyph => SortGlyph(DetailsColumn.Length);

    public string SizeSortGlyph => SortGlyph(DetailsColumn.Size);

    /// <summary>Makes the cards bigger (positive) or smaller (negative), e.g. for Ctrl+mouse wheel.</summary>
    public void ResizeCards(int steps)
    {
        CardWidth += steps * CardWidthStep;
    }

    private void LoadViewSettings()
    {
        Layout = _services.Settings.LibraryLayout;
        CardWidth = _services.Settings.CardWidth;
    }

    [RelayCommand]
    private void ShowCards()
    {
        SetLayout(LibraryLayout.Cards);
    }

    [RelayCommand]
    private void ShowDetails()
    {
        SetLayout(LibraryLayout.Details);
    }

    private void SetLayout(LibraryLayout layout)
    {
        Layout = layout;

        // A toggle button unchecks itself when the active one is clicked again; repeating the state re-checks it.
        OnPropertyChanged(nameof(IsCardsLayout));
        OnPropertyChanged(nameof(IsDetailsLayout));
    }

    partial void OnLayoutChanged(LibraryLayout value)
    {
        _services.Settings.LibraryLayout = value;
    }

    partial void OnCardWidthChanged(double value)
    {
        double allowed = AllowedCardWidth(value);
        if (allowed != value)
        {
            // Setting it again raises this once more with the allowed value, which is then saved.
            CardWidth = allowed;
            return;
        }

        _services.Settings.CardWidth = value;
    }

    /// <summary>Whole pixels within the range; a broken setting falls back to the default.</summary>
    private static double AllowedCardWidth(double width)
    {
        if (!double.IsFinite(width))
        {
            return DefaultCardWidth;
        }

        return Math.Round(Math.Clamp(width, MinCardWidth, MaxCardWidth));
    }

    /// <summary>
    /// A click on a column header. Date switches between newest and oldest first; the other columns have one
    /// order each, the same as in the sort menu.
    /// </summary>
    [RelayCommand]
    private void SortBy(DetailsColumn column)
    {
        SortOrder order = column switch
        {
            DetailsColumn.Title => SortOrder.Name,
            DetailsColumn.Length => SortOrder.Longest,
            DetailsColumn.Size => SortOrder.Largest,
            _ => SelectedSort.Order == SortOrder.Newest ? SortOrder.Oldest : SortOrder.Newest,
        };
        SelectedSort = SortOptions.First(option => option.Order == order);
    }

    private void NotifySortGlyphsChanged()
    {
        OnPropertyChanged(nameof(TitleSortGlyph));
        OnPropertyChanged(nameof(DateSortGlyph));
        OnPropertyChanged(nameof(LengthSortGlyph));
        OnPropertyChanged(nameof(SizeSortGlyph));
    }

    private string SortGlyph(DetailsColumn column)
    {
        (DetailsColumn sortedColumn, bool ascending) = SelectedSort.Order switch
        {
            SortOrder.Oldest => (DetailsColumn.Date, true),
            SortOrder.Name => (DetailsColumn.Title, true),
            SortOrder.Longest => (DetailsColumn.Length, false),
            SortOrder.Largest => (DetailsColumn.Size, false),
            _ => (DetailsColumn.Date, false),
        };

        if (column != sortedColumn)
        {
            return "";
        }

        return ascending ? AscendingGlyph : DescendingGlyph;
    }
}
