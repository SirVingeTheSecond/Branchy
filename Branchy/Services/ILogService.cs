namespace Branchy.Services;

public interface ILogService
{
    void Warning(string message);

    void Error(string message, Exception exception);
}
