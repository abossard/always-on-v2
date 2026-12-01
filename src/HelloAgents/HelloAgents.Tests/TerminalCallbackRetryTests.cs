using HelloAgents.Api.Grains;

namespace HelloAgents.Tests;

public class TerminalCallbackRetryTests
{
    [Test]
    public async Task RetryBudgetIsBoundedByAttemptsAndTerminalAge()
    {
        var started = DateTimeOffset.UtcNow;

        await Assert.That(TerminalCallbackRetry.CanAttempt(started, 0, started)).IsTrue();
        await Assert.That(TerminalCallbackRetry.CanAttempt(started, 719, started.AddHours(23))).IsTrue();
        await Assert.That(TerminalCallbackRetry.CanAttempt(started, 720, started)).IsFalse();
        await Assert.That(TerminalCallbackRetry.CanAttempt(started, 1, started.AddHours(24))).IsFalse();
    }
}
