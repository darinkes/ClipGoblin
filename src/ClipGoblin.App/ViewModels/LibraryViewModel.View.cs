using ClipGoblin.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClipGoblin.App.ViewModels;

/// <summary>A column of the details list whose header sorts the library.</summary>
public enum DetailsColumn
{
    Title,
    Game,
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

    /// <summary>
    /// The two orders of each column. The first click on a column takes its usual order (names A–Z, newest,
    /// longest and largest first); clicking the sorted column again turns it round.
    /// </summary>
    private static readonly Dictionary<DetailsColumn, (SortOrder First, SortOrder Reversed)> s_columnOrders = new()
    {
        [DetailsColumn.Title] = (SortOrder.NameAscending, SortOrder.NameDescending),
        [DetailsColumn.Game] = (SortOrder.GameAscending, SortOrder.GameDescending),
        [DetailsColumn.Date] = (SortOrder.Newest, SortOrder.Oldest),
        [DetailsColumn.Length] = (SortOrder.Longest, SortOrder.Shortest),
        [DetailsColumn.Size] = (SortOrder.Largest, SortOrder.Smallest),
    };

    /// <summary>The orders that go from small to large (A–Z, old to new, short to long, small to large).</summary>
    private static readonly HashSet<SortOrder> s_ascendingOrders =
        [SortOrder.NameAscending, SortOrder.GameAscending, SortOrder.Oldest, SortOrder.Shortest, SortOrder.Smallest];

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

    public string GameSortGlyph => SortGlyph(DetailsColumn.Game);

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
    /// A click on a column header: sorts by that column in its usual order, or turns the order round when the
    /// column already sorts. The sort menu offers the same orders and follows along.
    /// </summary>
    [RelayCommand]
    private void SortBy(DetailsColumn column)
    {
        (SortOrder first, SortOrder reversed) = s_columnOrders[column];
        SortOrder order = SelectedSort.Order == first ? reversed : first;
        SelectedSort = SortOptions.First(option => option.Order == order);
    }

    private void NotifySortGlyphsChanged()
    {
        OnPropertyChanged(nameof(TitleSortGlyph));
        OnPropertyChanged(nameof(GameSortGlyph));
        OnPropertyChanged(nameof(DateSortGlyph));
        OnPropertyChanged(nameof(LengthSortGlyph));
        OnPropertyChanged(nameof(SizeSortGlyph));
    }

    /// <summary>The arrow for the column that sorts, pointing up for small to large; empty for the others.</summary>
    private string SortGlyph(DetailsColumn column)
    {
        (SortOrder first, SortOrder reversed) = s_columnOrders[column];
        SortOrder current = SelectedSort.Order;
        if (current != first && current != reversed)
        {
            return "";
        }

        return s_ascendingOrders.Contains(current) ? AscendingGlyph : DescendingGlyph;
    }
}
