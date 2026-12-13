using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Branchy.ViewModels;

public partial class DiffViewModel : ViewModelBase
{
    private readonly Repository _repository;
    private readonly LatestRead _diffRead = new();

    public DiffViewModel(Repository repository, ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        DiffText = string.Empty;
    }

    [ObservableProperty]
    public partial string DiffText { get; private set; }

    [ObservableProperty]
    public partial bool HasFile { get; private set; }

    public async Task ShowAsync(FileChangeViewModel? change)
    {
        HasFile = change is not null;
        if (change is null)
        {
            _diffRead.Cancel();
            DiffText = string.Empty;
            return;
        }

        try
        {
            await _diffRead.RunAsync(token => _repository.GetDiffAsync(change.Change, token), diff => DiffText = diff.Text);
        }
        catch (Exception exception)
        {
            ErrorBanner.Report(exception);
            DiffText = string.Empty;
        }
    }

    public override void Dispose() => _diffRead.Cancel();
}
