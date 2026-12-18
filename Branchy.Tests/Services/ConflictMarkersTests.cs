using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public class ConflictMarkersTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("branchy-markers-");

    public void Dispose() => _folder.Delete(recursive: true);

    // A null content means that the file is missing, as after a conflict that both sides deleted.
    [Theory]
    [InlineData("a\n<<<<<<< HEAD\nours\n=======\ntheirs\n>>>>>>> other\n", true)]
    [InlineData("a\n<<<<<<<< not a marker\n======= not a separator\n", false)]
    [InlineData("<<<<<<< HEAD\n\0", false)]
    [InlineData(null, false)]
    public async Task AreInFileAsync_WithContent_FindsOnlyGitsMarkers(string? content, bool expected)
    {
        var path = Path.Combine(_folder.FullName, "file.txt");
        if (content is not null)
        {
            await File.WriteAllTextAsync(path, content, TestContext.Current.CancellationToken);
        }

        (await ConflictMarkers.AreInFileAsync(path)).Should().Be(expected);
    }
}
