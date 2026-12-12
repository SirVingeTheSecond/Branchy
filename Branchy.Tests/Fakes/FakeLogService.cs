using Branchy.Services;

namespace Branchy.Tests.Fakes;

public sealed class FakeLogService : ILogService
{
    public void Warning(string message)
    {
    }

    public void Error(string message, Exception exception)
    {
    }
}
