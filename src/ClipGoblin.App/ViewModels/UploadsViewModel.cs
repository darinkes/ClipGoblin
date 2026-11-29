using System.Collections.ObjectModel;
using System.Globalization;
using ClipGoblin.App.Resources;
using ClipGoblin.App.Services;
using ClipGoblin.Core.YouTube;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClipGoblin.App.ViewModels;

/// <summary>One upload in the list, with a status a gamer can read without knowing YouTube's error codes.</summary>
public sealed partial class UploadJobViewModel(UploadJob job) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(StatusText), nameof(Progress), nameof(IsActive),
        nameof(CanRetry), nameof(CanRemove), nameof(HasLink), nameof(IsFailed))]
    public partial UploadJob Job { get; set; } = job;

    public Guid Id => Job.Id;

    public string Title => Job.Metadata.Title;

    public double Progress => Job.Progress;

    public bool IsActive => Job.State is UploadState.Queued or UploadState.Uploading;

    public bool IsFailed => Job.State == UploadState.Failed;

    public bool CanRetry => Job.State is UploadState.Failed or UploadState.Cancelled;

    public bool CanRemove => Job.IsFinished;

    public bool HasLink => Job.WatchUri is not null;

    public string StatusText => Job.State switch
    {
        UploadState.Queued => UploadStrings.Waiting,
        UploadState.Uploading => DescribeProgress(Job),
        UploadState.Completed => UploadStrings.Uploaded,
        UploadState.Cancelled => UploadStrings.Cancelled,
        _ => DescribeError(Job),
    };

    private static string DescribeProgress(UploadJob job)
    {
        string percent = $"{job.Progress:P0}";
        return job.Remaining is { } remaining
            ? string.Format(CultureInfo.CurrentCulture, UploadStrings.UploadingPercentLeft, percent, Format.Duration(remaining.TotalSeconds))
            : string.Format(CultureInfo.CurrentCulture, UploadStrings.UploadingPercent, percent);
    }

    /// <summary>Turns the error codes the user can act on into advice; anything else shows YouTube's message.</summary>
    private static string DescribeError(UploadJob job)
    {
        return job.ErrorCode switch
        {
            "notSignedIn" => UploadStrings.ErrorNotSignedIn,
            "quotaExceeded" => UploadStrings.ErrorQuota,
            "uploadLimitExceeded" => UploadStrings.ErrorUploadLimit,
            _ => string.Format(CultureInfo.CurrentCulture, UploadStrings.Failed, job.Error),
        };
    }
}

/// <summary>
/// The list of YouTube uploads. The queue reports changes on a background thread;
/// they are applied on the UI thread.
/// </summary>
public sealed partial class UploadsViewModel : ObservableObject
{
    private readonly IUploadQueue _queue;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly Action<Uri> _openBrowser;

    public UploadsViewModel(IUploadQueue queue, IUiDispatcher uiDispatcher, Action<Uri> openBrowser)
    {
        _queue = queue;
        _uiDispatcher = uiDispatcher;
        _openBrowser = openBrowser;

        foreach (UploadJob job in queue.Jobs)
        {
            Jobs.Add(new UploadJobViewModel(job));
        }

        _queue.JobChanged += (_, job) => _uiDispatcher.Post(() => Apply(job));

        // Jobs also leave the queue without the user, e.g. signing out deletes the finished ones.
        _queue.JobRemoved += (_, id) => _uiDispatcher.Post(() => RemoveFromList(id));
    }

    /// <summary>Newest first, like the queue.</summary>
    public ObservableCollection<UploadJobViewModel> Jobs { get; } = [];

    public bool HasJobs => Jobs.Count > 0;

    public int ActiveCount => Jobs.Count(job => job.IsActive);

    public string HeaderText => ActiveCount switch
    {
        0 => UploadStrings.Header,
        1 => UploadStrings.HeaderRunningOne,
        _ => string.Format(CultureInfo.CurrentCulture, UploadStrings.HeaderRunningMany, ActiveCount),
    };

    public bool IsUploading => ActiveCount > 0;

    /// <summary>One line for places outside the upload list, e.g. the player; null when nothing is running.</summary>
    public string? ProgressText
    {
        get
        {
            int active = ActiveCount;
            if (active == 0)
            {
                return null;
            }

            UploadJobViewModel? current = Jobs.FirstOrDefault(job => job.Job.State == UploadState.Uploading);
            if (current is null)
            {
                return active == 1 ? UploadStrings.WaitingOne : string.Format(CultureInfo.CurrentCulture, UploadStrings.WaitingMany, active);
            }

            string percent = current.Progress.ToString("P0", CultureInfo.CurrentCulture);
            return active == 1
                ? string.Format(CultureInfo.CurrentCulture, UploadStrings.UploadingOne, current.Title, percent)
                : string.Format(CultureInfo.CurrentCulture, UploadStrings.UploadingMany, active, percent);
        }
    }

    /// <summary>Queues an upload; the metadata must be valid (the upload dialog checks it).</summary>
    public void Enqueue(string filePath, VideoMetadata metadata)
    {
        UploadJob job = _queue.Enqueue(filePath, metadata);
        Apply(job);
    }

    [RelayCommand]
    private void Cancel(UploadJobViewModel job)
    {
        _queue.Cancel(job.Id);
    }

    [RelayCommand]
    private void Retry(UploadJobViewModel job)
    {
        _queue.Retry(job.Id);
    }

    [RelayCommand]
    private void Remove(UploadJobViewModel job)
    {
        _queue.Remove(job.Id);
        RemoveFromList(job.Id);
    }

    [RelayCommand]
    private void OpenLink(UploadJobViewModel job)
    {
        if (job.Job.WatchUri is { } uri)
        {
            _openBrowser(uri);
        }
    }

    private void Apply(UploadJob job)
    {
        UploadJobViewModel? existing = Jobs.FirstOrDefault(item => item.Id == job.Id);
        if (existing is not null)
        {
            existing.Job = job;
        }
        else
        {
            Jobs.Insert(0, new UploadJobViewModel(job));
        }

        RaiseSummaryChanged();
    }

    /// <summary>Takes a job off the list; nothing happens when it is already gone.</summary>
    private void RemoveFromList(Guid id)
    {
        UploadJobViewModel? existing = Jobs.FirstOrDefault(item => item.Id == id);
        if (existing is not null)
        {
            Jobs.Remove(existing);
            RaiseSummaryChanged();
        }
    }

    private void RaiseSummaryChanged()
    {
        OnPropertyChanged(nameof(HasJobs));
        OnPropertyChanged(nameof(ActiveCount));
        OnPropertyChanged(nameof(HeaderText));
        OnPropertyChanged(nameof(IsUploading));
        OnPropertyChanged(nameof(ProgressText));
    }
}
