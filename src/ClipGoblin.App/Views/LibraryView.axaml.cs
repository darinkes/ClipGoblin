using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ClipGoblin.App.ViewModels;

namespace ClipGoblin.App.Views;

public partial class LibraryView : UserControl
{
    /// <summary>Wheel movement not yet turned into a card size step; touchpads send many small deltas.</summary>
    private double _wheelRemainder;

    public LibraryView()
    {
        InitializeComponent();

        // Tunnel, so Ctrl+wheel resizes the cards before the list's scroll viewer scrolls with it.
        RecordingList.AddHandler(PointerWheelChangedEvent, OnRecordingListWheel, RoutingStrategies.Tunnel);

        Header.SizeChanged += (_, e) => UpdateHeaderWidthClasses(e.NewSize.Width);
        RecordingArea.SizeChanged += (_, e) => UpdateRecordingAreaWidthClasses(e.NewSize.Width);
    }

    /// <summary>
    /// Narrow headers move search and sort below the title and drop the card size slider. Classes set here
    /// instead of container queries: those made Avalonia watch every element of every card.
    /// </summary>
    private void UpdateHeaderWidthClasses(double width)
    {
        Header.Classes.Set("narrow", width <= 820);
        Header.Classes.Set("tiny", width <= 600);
    }

    /// <summary>Narrow lists drop the details columns that matter least, so the names keep their room.</summary>
    private void UpdateRecordingAreaWidthClasses(double width)
    {
        RecordingArea.Classes.Set("hideGame", width <= 900);
        RecordingArea.Classes.Set("compact", width <= 700);
        RecordingArea.Classes.Set("hideLength", width <= 620);
    }

    /// <summary>Double-clicking a card plays it (the first click already selected it).</summary>
    private void OnRecordingDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is LibraryViewModel viewModel && viewModel.PlayCommand.CanExecute(null))
        {
            viewModel.PlayCommand.Execute(null);
        }
    }

    /// <summary>Ctrl+mouse wheel over the cards makes them bigger or smaller, like zooming in Explorer.</summary>
    private void OnRecordingListWheel(object? sender, PointerWheelEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) || DataContext is not LibraryViewModel { IsCardsLayout: true } viewModel)
        {
            return;
        }

        e.Handled = true;
        _wheelRemainder += e.Delta.Y;
        int steps = (int)Math.Truncate(_wheelRemainder);
        if (steps != 0)
        {
            _wheelRemainder -= steps;
            viewModel.ResizeCards(steps);
        }
    }
}
