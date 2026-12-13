using Branchy.Models;
using Branchy.Services;

namespace Branchy.Tests.Fakes;

public sealed class FakeSettingsService : ISettingsService
{
    private SavedWindowState? _windowState;

    public IReadOnlyList<string> RecentRepositories { get; set; } = [];

    public IReadOnlyList<string> GetRecentRepositories() => RecentRepositories;

    public void SetRecentRepositories(IReadOnlyList<string> paths) => RecentRepositories = paths;

    public SavedWindowState? GetWindowState() => _windowState;

    public void SetWindowState(SavedWindowState state) => _windowState = state;
}
