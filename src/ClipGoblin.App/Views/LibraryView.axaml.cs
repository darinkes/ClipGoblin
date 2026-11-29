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
