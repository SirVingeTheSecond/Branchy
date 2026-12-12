namespace Branchy.Services;

public interface IFileDialogService
{
    Task<string?> ShowFolderPickerAsync();
}
