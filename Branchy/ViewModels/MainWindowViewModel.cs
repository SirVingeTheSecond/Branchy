using System.ComponentModel;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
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
    private readonly DelayedRunningText _openingRunningText;
    private int _openRequestCount;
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
        _openingRunningText = new DelayedRunningText(time);
        RecentRepositories = settings.GetRecentRepositories();

        OpenRepositoryCommand = CreateCommand(OpenFromFolderPickerAsync);
        OpenRecentCommand = CreateCommand<string>(OpenAsync);
        OpenLastRepositoryCommand = CreateCommand(OpenLastRepositoryAsync);
        TrustRepositoryCommand = CreateCommand(TrustRepositoryAsync, () => CanTrustRepository);

        errorBanner.PropertyChanged += OnErrorBannerPropertyChanged;
        _openingRunningText.TextChanged += OnOpeningTextChanged;
    }

    [ObservableProperty]
    public partial WorkspaceViewModel? Workspace { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecentRepositories))]
    public partial IReadOnlyList<string> RecentRepositories { get; private set; }

    public bool HasRecentRepositories => RecentRepositories.Count > 0;

    public string OpeningText => _openingRunningText.Text;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTrustRepository))]
    [NotifyCanExecuteChangedFor(nameof(TrustRepositoryCommand))]
    private partial string? UntrustedRepositoryPath { get; set; }

    public bool CanTrustRepository => UntrustedRepositoryPath is not null;

    public IAsyncRelayCommand OpenRepositoryCommand { get; }

    public IAsyncRelayCommand<string> OpenRecentCommand { get; }

    public IAsyncRelayCommand OpenLastRepositoryCommand { get; }

    public IAsyncRelayCommand TrustRepositoryCommand { get; }

    public override void Dispose()
    {
        ErrorBanner.PropertyChanged -= OnErrorBannerPropertyChanged;
        _openingRunningText.TextChanged -= OnOpeningTextChanged;
        _openingRunningText.Dispose();
        Workspace?.Dispose();
    }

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
            UntrustedRepositoryPath = null;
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
        var path = UntrustedRepositoryPath ?? throw new InvalidOperationException("No repository waits to be trusted.");
        await _git.AddSafeDirectoryAsync(path);
        await OpenAsync(path);
    }

    // Only the newest open replaces the workspace and clears the opening text.
    private async Task OpenAsync(string folder)
    {
        UntrustedRepositoryPath = null;
        if (!Directory.Exists(folder))
        {
            ForgetRecentRepository(folder);
            ErrorBanner.Show($"The folder {folder} does not exist.");
            return;
        }

        var request = ++_openRequestCount;
        Repository repository;
        _openingRunningText.Start("Opening");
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
        finally
        {
            if (request == _openRequestCount)
            {
                _openingRunningText.Stop();
            }
        }

        if (request != _openRequestCount)
        {
            repository.Dispose();
            return;
        }

        // The old workspace stops the shared file watcher when it is disposed and has to go before the new one starts it.
        Workspace?.Dispose();
        Workspace = new WorkspaceViewModel(repository, _fileWatcher, _confirm, _askBranchName, _openFile, _time, ErrorBanner);
        RememberRecentRepository(repository.Location.WorkingTree);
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
