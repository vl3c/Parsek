using System;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The shared pause rule of the three playback loops (todo GPE2-5 / PAT-6 / PAT-3, and the
    /// Space Center's no-ghost build memo, PAT-4): keyed by recording id, ended by its real-time
    /// pause or a committed-list change, forgotten when the recording works again.
    /// </summary>
    public class PlaybackEntryFailurePauseTests
    {
        [Fact]
        public void NothingFailed_NothingIsPaused()
        {
            var pause = new PlaybackEntryFailurePause();
            Assert.Equal(0, pause.Count);
            Assert.False(pause.IsPaused("a", 0, 1));
            Assert.False(pause.RecordSuccess("a", out int failures));
            Assert.Equal(0, failures);
        }

        [Fact]
        public void AFailure_PausesForItsTime_ThenLetsItTryAgain()
        {
            var pause = new PlaybackEntryFailurePause();
            Assert.Equal(1, pause.RecordFailure("a", 100.0, 5));
            Assert.True(pause.IsPaused("a", 100.0, 5));
            Assert.True(pause.IsPaused("a", 109.99, 5));
            Assert.False(pause.IsPaused("a", 110.0, 5));
            Assert.False(pause.IsPaused("b", 100.0, 5));
            // Still remembered until it works: the next failure counts on.
            Assert.Equal(1, pause.Count);
            Assert.Equal(2, pause.RecordFailure("a", 110.0, 5));
            Assert.True(pause.IsPaused("a", 115.0, 5));
        }

        [Fact]
        public void ACommittedListChange_EndsThePause()
        {
            var pause = new PlaybackEntryFailurePause();
            pause.RecordFailure("a", 100.0, 5);
            Assert.False(pause.IsPaused("a", 101.0, 6));
        }

        [Fact]
        public void AnEndlessPause_LastsUntilTheCommittedListChanges()
        {
            var pause = new PlaybackEntryFailurePause();
            pause.RecordFailure("a", 0.0, 5, double.PositiveInfinity);
            Assert.True(pause.IsPaused("a", 1e12, 5));
            Assert.False(pause.IsPaused("a", 0.0, 6));
        }

        [Fact]
        public void ASuccess_ForgetsTheRecording_AndReportsItsFailures()
        {
            var pause = new PlaybackEntryFailurePause();
            pause.RecordFailure("a", 0.0, 5);
            pause.RecordFailure("a", 20.0, 5);
            Assert.True(pause.RecordSuccess("a", out int failures));
            Assert.Equal(2, failures);
            Assert.Equal(0, pause.Count);
            Assert.False(pause.IsPaused("a", 21.0, 5));
        }

        [Fact]
        public void ARecordingWithNoId_IsNeverPaused()
        {
            var pause = new PlaybackEntryFailurePause();
            Assert.Null(PlaybackEntryFailurePause.ResolveKey(null, ""));
            Assert.Equal("fallback", PlaybackEntryFailurePause.ResolveKey("", "fallback"));
            Assert.Equal("id", PlaybackEntryFailurePause.ResolveKey("id", "fallback"));
            Assert.Equal(0, pause.RecordFailure(null, 0.0, 1));
            Assert.Equal(0, pause.Count);
            Assert.False(pause.IsPaused(null, 0.0, 1));
        }

        [Fact]
        public void TheFailureLine_NamesTheRecording_TheExceptionType_AndCarriesTheStackOnlyOnce()
        {
            Exception ex;
            try { throw new NullReferenceException("boom"); }
            catch (Exception caught) { ex = caught; }

            string first = PlaybackEntryFailurePause.FormatFailure("flight", 3, "rec-1", "Ship", ex, 1,
                "ghost-hidden", PlaybackEntryFailurePause.PauseSeconds);
            Assert.Contains("scene=flight #3 id=rec-1 vessel='Ship' NullReferenceException: boom", first);
            Assert.Contains("cleanup=ghost-hidden", first);
            Assert.Contains("paused 10s real time", first);
            Assert.Contains(nameof(TheFailureLine_NamesTheRecording_TheExceptionType_AndCarriesTheStackOnlyOnce), first);

            string again = PlaybackEntryFailurePause.FormatFailure("flight", 3, "rec-1", "Ship", ex, 2,
                null, PlaybackEntryFailurePause.PauseSeconds);
            Assert.Contains("NullReferenceException: boom", again);
            Assert.DoesNotContain(nameof(TheFailureLine_NamesTheRecording_TheExceptionType_AndCarriesTheStackOnlyOnce), again);
            Assert.DoesNotContain("cleanup=", again);

            string endless = PlaybackEntryFailurePause.FormatFailure("space-center", 0, null, null, null, 1,
                null, double.PositiveInfinity);
            Assert.Contains("id=(none)", endless);
            Assert.Contains("until the committed list changes or the scene reloads", endless);
        }
    }
}
