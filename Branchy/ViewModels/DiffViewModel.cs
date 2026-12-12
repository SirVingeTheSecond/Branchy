using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Branchy.ViewModels;

/// <summary>
/// Shows the diff of the selected file.
/// Selecting another file cancels the load of the one before.
/// </summary>
public sealed partial class DiffViewModel : ViewModelBase
{
    private readonly Repository _repository;
    private readonly ErrorBannerViewModel _errorBanner;
    private CancellationTokenSource _load = new();

    public DiffViewModel(Repository repository, ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        _errorBanner = errorBanner;
        DiffText = string.Empty;
    }

    [ObservableProperty]
    public partial string DiffText { get; private set; }

    [ObservableProperty]
    public partial bool HasSelection { get; private set; }

    public async Task ShowAsync(FileChangeViewModel? change)
    {
        await _load.CancelAsync();
        var load = new CancellationTokenSource();
        _load = load;

        HasSelection = change is not null;
        if (change is null)
        {
            DiffText = string.Empty;
            return;
        }

        try
        {
            var diff = await _repository.GetDiffAsync(change.Change, load.Token);
            if (!load.IsCancellationRequested)
            {
                DiffText = diff;
            }
        }
        catch (Exception exception)
        {
            // A newer selection replaced this load.
            // Its failure, the cancellation included, no longer matters.
            if (load.IsCancellationRequested)
            {
                return;
            }

            _errorBanner.Report(exception);
            DiffText = string.Empty;
        }
    }

    public override void Dispose() => _load.Cancel();
}
