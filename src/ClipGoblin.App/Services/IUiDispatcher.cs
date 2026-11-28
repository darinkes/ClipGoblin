using Avalonia.Threading;

namespace ClipGoblin.App.Services;

/// <summary>Runs code on the UI thread. Lets background services update view models without knowing about Avalonia.</summary>
public interface IUiDispatcher
{
    void Post(Action action);
}

public sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    public void Post(Action action)
    {
        Dispatcher.UIThread.Post(action);
    }
}
