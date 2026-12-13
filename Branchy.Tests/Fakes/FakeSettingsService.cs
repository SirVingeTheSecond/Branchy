using Branchy.Models;
using Branchy.Services;

namespace Branchy.Tests.Fakes;

public class FakeSettingsService : ISettingsService
{
    private SavedWindowState? _windowState;

    public string? LastRepositoryPath { get; set; }

    public string? GetLastRepositoryPath() => LastRepositoryPath;

    public void SetLastRepositoryPath(string? path) => LastRepositoryPath = path;

    public SavedWindowState? GetWindowState() => _windowState;

    public void SetWindowState(SavedWindowState state) => _windowState = state;
}
