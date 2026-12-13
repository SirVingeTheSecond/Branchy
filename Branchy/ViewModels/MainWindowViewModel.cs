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

    private const string OpeningOperationName = "Opening";

    /// <summary>
    /// The most repositories that <see cref="RecentRepositories"/> keeps.
    /// </summary>
    public const int MaxRecentRepositories = 10;

    // Windows and macOS compare file names without case by default.
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly IGitService _git;
    private readonly IFileDialogService _fileDialog;
    private readonly IFileWatcherService _fileWatcher;
    private readonly ISettingsService _settings;
    private readonly Func<string, Task<bool>> _confirmDiscard;
    private readonly TimeProvider _time;
    private readonly DelayedStatus _openingStatus;
    private bool _isWindowActive = true;

    public MainWindowViewModel(
        IGitService git,
        IFileDialogService fileDialog,
        IFileWatcherService fileWatcher,
        ISettingsService settings,
        Func<string, Task<bool>> confirmDiscard,
        TimeProvider time,
        ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _git = git;
        _fileDialog = fileDialog;
        _fileWatcher = fileWatcher;
        _settings = settings;
        _confirmDiscard = confirmDiscard;
        _time = time;
        _openingStatus = new DelayedStatus(time);
        RecentRepositories = settings.GetRecentRepositories();

        OpenCommand = CreateCommand(() => OpenAsync(PathInput.Trim()), () => !string.IsNullOrWhiteSpace(PathInput));
        OpenLastRepositoryCommand = CreateCommand(OpenLastRepositoryAsync);
        BrowseCommand = CreateCommand(BrowseAsync);
        TrustRepositoryCommand = CreateCommand(TrustRepositoryAsync, () => CanTrustRepository);

        // The generated setter notifies OpenCommand and therefore runs after the command exists.
        PathInput = string.Empty;

        errorBanner.PropertyChanged += OnErrorBannerPropertyChanged;
        _openingStatus.TextChanged += OnOpeningTextChanged;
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
    public partial WorkspaceViewModel? Workspace { get; private set; }

    /// <summary>
    /// The roots of the repositories opened last, newest first and without duplicates.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> RecentRepositories { get; private set; }

    /// <summary>
    /// "Opening..." while git reads a repository that takes longer than <see cref="DelayedStatus.Delay"/> to open.
    /// Empty otherwise.
    /// </summary>
    public string OpeningText => _openingStatus.Text;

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

    public override void Dispose()
    {
        ErrorBanner.PropertyChanged -= OnErrorBannerPropertyChanged;
        _openingStatus.TextChanged -= OnOpeningTextChanged;
        _openingStatus.Dispose();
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

    partial void OnWorkspaceChanged(WorkspaceViewModel? value) => value?.SetWindowActive(_isWindowActive);

    private void OnOpeningTextChanged() => OnPropertyChanged(nameof(OpeningText));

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
        if (RecentRepositories.Count == 0)
        {
            return;
        }

        var path = RecentRepositories[0];
        if (!Directory.Exists(path))
        {
            ForgetRecentRepository(path);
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
            ForgetRecentRepository(folder);
            ErrorBanner.Show($"The folder {folder} does not exist.");
            return;
        }

        Repository repository;
        _openingStatus.Start(OpeningOperationName);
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
        finally
        {
            _openingStatus.Stop();
        }

        // The old workspace stops the shared file watcher when it is disposed.
        // It is therefore disposed before the new workspace starts the watcher again.
        Workspace?.Dispose();
        Workspace = new WorkspaceViewModel(repository, _fileWatcher, _confirmDiscard, _time, ErrorBanner);
        PathInput = repository.Path;
        RememberRecentRepository(repository.Path);
    }

    private void RememberRecentRepository(string path) =>
        SetRecentRepositories([path, .. RecentRepositories.Where(recent => !PathComparer.Equals(recent, path)).Take(MaxRecentRepositories - 1)]);

    private void ForgetRecentRepository(string path) =>
        SetRecentRepositories([.. RecentRepositories.Where(recent => !PathComparer.Equals(recent, path))]);

    private void SetRecentRepositories(IReadOnlyList<string> paths)
    {
        RecentRepositories = paths;
        _settings.SetRecentRepositories(paths);
    }
}
