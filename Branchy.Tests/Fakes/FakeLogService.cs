using Branchy.Services;

namespace Branchy.Tests.Fakes;

public class FakeLogService : ILogService
{
    public void Warning(string message)
    {
    }

    public void Error(string message, Exception exception)
    {
    }
}
