using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;

namespace Branchy.Services;

public sealed class FileDialogService : IFileDialogService
{
    public async Task<string?> ShowFolderPickerAsync()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } window })
        {
            throw new InvalidOperationException("The folder picker needs the main window to be open.");
        }

        var folders = await window.StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { AllowMultiple = false });

        return folders.FirstOrDefault()?.TryGetLocalPath();
    }
}
