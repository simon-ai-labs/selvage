using Selvage.Cli.Live;

namespace Selvage.Tests;

/// <summary>What the tests ask of an answer that has to be the end of a request. Another kind of answer fails the test.</summary>
internal static class LiveAnswers
{
    extension(LiveEvent said)
    {
        public LiveOutcome Outcome => Assert.IsInstanceOfType<LiveEvent.Done>(said).Outcome;

        public int? Prepared => Assert.IsInstanceOfType<LiveEvent.Done>(said).Prepared;
    }
}
