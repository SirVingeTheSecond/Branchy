using System.ComponentModel;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

/// <summary>
/// Opens one repository at a time and shows its <see cref="Workspace"/>.
/// </summary>
public sealed partial class MainWindowViewModel : ViewModelBase
{
    private const string UntrustedRepositoryMessage =
        "Git does not trust the owner of this repository. Click \"Trust repository\" to add it to safe.directory.";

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

        OpenCommand = CreateCommand(() => OpenAsync(PathInput.Trim()), () => !string.IsNullOrWhiteSpace(PathInput));
        OpenLastRepositoryCommand = CreateCommand(OpenLastRepositoryAsync);
        BrowseCommand = CreateCommand(BrowseAsync);
        TrustRepositoryCommand = CreateCommand(TrustRepositoryAsync, () => CanTrustRepository);
        ToggleThemeCommand = new RelayCommand(theme.ToggleTheme);

        // The generated setter notifies OpenCommand and therefore runs after the command exists.
        PathInput = string.Empty;

        _openingCommands = [OpenCommand, OpenLastRepositoryCommand, BrowseCommand, TrustRepositoryCommand];
        NotifyWhenRunning(nameof(IsBusy), _openingCommands);

        errorBanner.PropertyChanged += OnErrorBannerPropertyChanged;
    }

    /// <summary>
    /// The folder typed in the path box.
    /// Opening it is a separate step through <see cref="OpenCommand"/>.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand))]
    public partial string PathInput { get; set; }

    /// <summary>
    /// The open repository.
    /// It is null while none is open.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    public partial WorkspaceViewModel? Workspace { get; private set; }

    /// <summary>
    /// Whether a repository opens or a git command runs in the open one.
    /// </summary>
    public bool IsBusy => _openingCommands.Any(command => command.IsRunning) || Workspace?.Repository.IsBusy == true;

    /// <summary>
    /// The repository that git refused because it does not trust its owner.
    /// It is null when no repository waits to be trusted.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTrustRepository))]
    [NotifyCanExecuteChangedFor(nameof(TrustRepositoryCommand))]
    private partial string? UntrustedPath { get; set; }

    public bool CanTrustRepository => UntrustedPath is not null;

    public IAsyncRelayCommand OpenCommand { get; }

    public IAsyncRelayCommand OpenLastRepositoryCommand { get; }

    public IAsyncRelayCommand BrowseCommand { get; }

    public IAsyncRelayCommand TrustRepositoryCommand { get; }

    public IRelayCommand ToggleThemeCommand { get; }

    public override void Dispose()
    {
        ErrorBanner.PropertyChanged -= OnErrorBannerPropertyChanged;
        Workspace?.Dispose();
    }

    /// <summary>
    /// The window calls this when it gains or loses focus.
    /// </summary>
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
            UntrustedPath = null;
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
        var path = UntrustedPath ?? throw new InvalidOperationException("No repository waits to be trusted.");
        await _git.AddSafeDirectoryAsync(path);
        await OpenAsync(path);
    }

    private async Task OpenAsync(string folder)
    {
        UntrustedPath = null;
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
            UntrustedPath = exception.UntrustedRepositoryPath;
            ErrorBanner.Show(UntrustedRepositoryMessage);
            return;
        }

        // The old workspace stops the shared file watcher when it is disposed.
        // It is therefore disposed before the new workspace starts the watcher again.
        Workspace?.Dispose();
        Workspace = new WorkspaceViewModel(repository, _fileWatcher, _confirmDiscard, ErrorBanner);
        PathInput = repository.Path;
        _settings.SetLastRepositoryPath(repository.Path);
    }
}
