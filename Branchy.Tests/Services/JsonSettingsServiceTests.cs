using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Fakes;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public sealed class JsonSettingsServiceTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("branchy-settings-");

    public void Dispose() => _folder.Delete(recursive: true);

    private string SettingsFile => Path.Combine(_folder.FullName, "settings.json");

    [Fact]
    public void SetTheme_AfterAnUnreadableFile_KeepsTheUnreadableFileBesideTheNewOne()
    {
        File.WriteAllText(SettingsFile, "{ not json");
        var settings = new JsonSettingsService(SettingsFile, new FakeLogService());

        settings.SetTheme(AppTheme.Light);

        File.ReadAllText(SettingsFile + JsonSettingsService.UnreadableSuffix).Should().Be("{ not json");
        new JsonSettingsService(SettingsFile, new FakeLogService()).GetTheme().Should().Be(AppTheme.Light);
    }

}
