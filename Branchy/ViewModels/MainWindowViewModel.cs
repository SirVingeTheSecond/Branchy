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
    private readonly Func<Confirmation, Task<bool>> _confirm;
    private readonly Func<BranchNameRequest, Func<BranchNameAnswer, Task<string?>>, Task> _askBranchName;
    private readonly Func<string, Task> _openFile;
    private readonly TimeProvider _time;
    private readonly DelayedStatus _openingStatus;
    private int _openRequests;
    private bool _isWindowActive = true;

    public MainWindowViewModel(
        IGitService git,
        IFileDialogService fileDialog,
        IFileWatcherService fileWatcher,
        ISettingsService settings,
        Func<Confirmation, Task<bool>> confirm,
        Func<BranchNameRequest, Func<BranchNameAnswer, Task<string?>>, Task> askBranchName,
        Func<string, Task> openFile,
        TimeProvider time,
        ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _git = git;
        _fileDialog = fileDialog;
        _fileWatcher = fileWatcher;
        _settings = settings;
        _confirm = confirm;
        _askBranchName = askBranchName;
        _openFile = openFile;
        _time = time;
        _openingStatus = new DelayedStatus(time);
        RecentRepositories = settings.GetRecentRepositories();

        OpenCommand = CreateCommand(OpenFromFolderPickerAsync);
        OpenRecentCommand = CreateCommand<string>(OpenAsync);
        OpenLastRepositoryCommand = CreateCommand(OpenLastRepositoryAsync);
        TrustRepositoryCommand = CreateCommand(TrustRepositoryAsync, () => CanTrustRepository);

        errorBanner.PropertyChanged += OnErrorBannerPropertyChanged;
        _openingStatus.TextChanged += OnOpeningTextChanged;
    }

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
    [NotifyPropertyChangedFor(nameof(HasRecentRepositories))]
    public partial IReadOnlyList<string> RecentRepositories { get; private set; }

    public bool HasRecentRepositories => RecentRepositories.Count > 0;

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

    /// <summary>
    /// Asks for a folder and opens the repository it belongs to.
    /// </summary>
    public IAsyncRelayCommand OpenCommand { get; }

    /// <summary>
    /// Opens the repository in the folder that the parameter names, usually one of <see cref="RecentRepositories"/>.
    /// </summary>
    public IAsyncRelayCommand<string> OpenRecentCommand { get; }

    public IAsyncRelayCommand OpenLastRepositoryCommand { get; }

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

    private async Task OpenFromFolderPickerAsync()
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

    // Only the newest open replaces the workspace and clears the opening text.
    // An earlier open that finishes after it is dropped.
    private async Task OpenAsync(string folder)
    {
        UntrustedPath = null;
        if (!Directory.Exists(folder))
        {
            ForgetRecentRepository(folder);
            ErrorBanner.Show($"The folder {folder} does not exist.");
            return;
        }

        var request = ++_openRequests;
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
            if (request == _openRequests)
            {
                _openingStatus.Stop();
            }
        }

        if (request != _openRequests)
        {
            repository.Dispose();
            return;
        }

        // The old workspace stops the shared file watcher when it is disposed.
        // It is therefore disposed before the new workspace starts the watcher again.
        Workspace?.Dispose();
        Workspace = new WorkspaceViewModel(repository, _fileWatcher, _confirm, _askBranchName, _openFile, _time, ErrorBanner);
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
