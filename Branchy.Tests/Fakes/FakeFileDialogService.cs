using Branchy.Services;

namespace Branchy.Tests.Fakes;

public sealed class FakeFileDialogService : IFileDialogService
{
    public Task<string?> ShowFolderPickerAsync() => Task.FromResult<string?>(null);
}
