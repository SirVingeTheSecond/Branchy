using System.ComponentModel;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private readonly IGitService _git;
    private readonly IFileDialogService _fileDialog;
    private readonly IFileWatcherService _fileWatcher;
    private readonly ISettingsService _settings;
    private readonly Func<string, Task<bool>> _confirmDiscard;
    private readonly IAsyncRelayCommand[] _openingCommands;
    private bool _isWindowActive = true;

    public MainWindowViewModel(
        IGitService git,
        IFileDialogService fileDialog,
        IFileWatcherService fileWatcher,
        IThemeService theme,
        ISettingsService settings,
        Func<string, Task<bool>> confirmDiscard,
        ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _git = git;
        _fileDialog = fileDialog;
        _fileWatcher = fileWatcher;
        _settings = settings;
        _confirmDiscard = confirmDiscard;

        OpenRepositoryCommand = CreateCommand(() => OpenAsync(PathInput.Trim()), () => !string.IsNullOrWhiteSpace(PathInput));
        OpenLastRepositoryCommand = CreateCommand(OpenLastRepositoryAsync);
        BrowseCommand = CreateCommand(BrowseAsync);
        TrustRepositoryCommand = CreateCommand(TrustRepositoryAsync, () => CanTrustRepository);
        ToggleThemeCommand = new RelayCommand(theme.ToggleTheme);

        // The generated setter notifies OpenRepositoryCommand and therefore runs after the command exists.
        PathInput = string.Empty;

        _openingCommands = [OpenRepositoryCommand, OpenLastRepositoryCommand, BrowseCommand, TrustRepositoryCommand];
        NotifyWhenRunning(nameof(IsBusy), _openingCommands);

        errorBanner.PropertyChanged += OnErrorBannerPropertyChanged;
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenRepositoryCommand))]
    public partial string PathInput { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    public partial WorkspaceViewModel? Workspace { get; private set; }

    public bool IsBusy => _openingCommands.Any(command => command.IsRunning) || Workspace?.Repository.IsBusy == true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTrustRepository))]
    [NotifyCanExecuteChangedFor(nameof(TrustRepositoryCommand))]
    private partial string? UntrustedRepositoryPath { get; set; }

    public bool CanTrustRepository => UntrustedRepositoryPath is not null;

    public IAsyncRelayCommand OpenRepositoryCommand { get; }

    public IAsyncRelayCommand OpenLastRepositoryCommand { get; }

    public IAsyncRelayCommand BrowseCommand { get; }

    public IAsyncRelayCommand TrustRepositoryCommand { get; }

    public IRelayCommand ToggleThemeCommand { get; }

    public override void Dispose()
    {
        ErrorBanner.PropertyChanged -= OnErrorBannerPropertyChanged;
        Workspace?.Dispose();
    }

    public void SetWindowActive(bool isActive)
    {
        _isWindowActive = isActive;
        Workspace?.SetWindowActive(isActive);
    }

    partial void OnWorkspaceChanged(WorkspaceViewModel? oldValue, WorkspaceViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.Repository.IsBusyChanged -= OnRepositoryBusyChanged;
        }

        if (newValue is not null)
        {
            newValue.Repository.IsBusyChanged += OnRepositoryBusyChanged;
            newValue.SetWindowActive(_isWindowActive);
        }
    }

    private void OnRepositoryBusyChanged() => OnPropertyChanged(nameof(IsBusy));

    // The Trust repository button belongs to the message about the untrusted repository.
    private void OnErrorBannerPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ErrorBannerViewModel.HasMessage) && !ErrorBanner.HasMessage)
        {
            UntrustedRepositoryPath = null;
        }
    }

    // A folder deleted since the last run is forgotten without an error.
    private async Task OpenLastRepositoryAsync()
    {
        var path = _settings.GetLastRepositoryPath();
        if (path is null)
        {
            return;
        }

        if (!Directory.Exists(path))
        {
            _settings.SetLastRepositoryPath(null);
            return;
        }

        await OpenAsync(path);
    }

    private async Task BrowseAsync()
    {
        var path = await _fileDialog.ShowFolderPickerAsync();
        if (path is not null)
        {
            await OpenAsync(path);
        }
    }

    private async Task TrustRepositoryAsync()
    {
        var path = UntrustedRepositoryPath ?? throw new InvalidOperationException("No repository waits to be trusted.");
        await _git.AddSafeDirectoryAsync(path);
        await OpenAsync(path);
    }

    private async Task OpenAsync(string folder)
    {
        UntrustedRepositoryPath = null;
        if (!Directory.Exists(folder))
        {
            ErrorBanner.Show($"The folder {folder} does not exist.");
            return;
        }

        Repository repository;
        try
        {
            repository = await Repository.OpenAsync(_git, folder);
        }
        catch (GitException exception) when (exception.UntrustedRepositoryPath is not null)
        {
            UntrustedRepositoryPath = exception.UntrustedRepositoryPath;
            ErrorBanner.Show("Git does not trust the owner of this repository. Click \"Trust repository\" to add it to safe.directory.");
            return;
        }

        // The old workspace stops the shared file watcher when it is disposed and has to go before the new one starts it.
        Workspace?.Dispose();
        Workspace = new WorkspaceViewModel(repository, _fileWatcher, _confirmDiscard, ErrorBanner);
        PathInput = repository.Location.WorkingTree;
        _settings.SetLastRepositoryPath(repository.Location.WorkingTree);
    }
}
