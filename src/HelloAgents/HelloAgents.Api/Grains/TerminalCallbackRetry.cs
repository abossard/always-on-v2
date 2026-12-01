namespace HelloAgents.Api.Grains;

public static class TerminalCallbackRetry
{
    public static readonly TimeSpan Delay = TimeSpan.FromSeconds(5);
    public const int MaxAttempts = 720;
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

    public static bool CanAttempt(DateTimeOffset startedAt, int attempts, DateTimeOffset now)
        => attempts < MaxAttempts && now - startedAt < MaxAge;
}
