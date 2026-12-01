using DarkUxChallenge.Api;

namespace DarkUxChallenge.Tests;

public class CompletionTests
{
    [Test]
    public async Task UnsolvedAttemptDoesNotChangeUser()
    {
        var user = new DarkUxUser { UserId = UserId.New() };
        var updated = user.WithCompletion(1, false, false, DateTimeOffset.UtcNow);

        await Assert.That(ReferenceEquals(updated, user)).IsTrue();
        await Assert.That(updated.Completions.Count).IsEqualTo(0);
    }

    [Test]
    public async Task LegacyUnsolvedEntryIsHiddenAndLaterSolveIsMerged()
    {
        var earlier = DateTimeOffset.UtcNow.AddMinutes(-1);
        var now = DateTimeOffset.UtcNow;
        var user = new DarkUxUser
        {
            UserId = UserId.New(),
            Completions = [new LevelCompletion(1, false, false, earlier)]
        };

        await Assert.That(UserResponse.From(user).Completions.Count).IsEqualTo(0);
        var solved = user.WithCompletion(1, true, false, now)
            .WithCompletion(1, false, true, now.AddMinutes(1));
        await Assert.That(solved.Completions.Count).IsEqualTo(1);
        await Assert.That(solved.Completions[0].SolvedByHuman).IsTrue();
        await Assert.That(solved.Completions[0].SolvedByAutomation).IsTrue();
        await Assert.That(solved.Completions[0].CompletedAt).IsEqualTo(now);
        await Assert.That(UserResponse.From(solved).Completions[0].Solved).IsTrue();
    }
}
