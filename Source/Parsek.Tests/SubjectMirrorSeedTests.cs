using System;
using System.Collections.Generic;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo PRE-PARSEK-SCIENCE-FORGOTTEN: the live subject mirror counts the science a subject
    /// held before Parsek, as the walk does; the persisted store holds the ledger's rows only.
    /// </summary>
    [Collection("Sequential")]
    public class SubjectMirrorSeedTests : IDisposable
    {
        private const string Subject = "mysteryGoo@KerbinSrfLandedLaunchPad";

        public SubjectMirrorSeedTests() { ResetAll(); KspStatePatcher.SuppressUnityCallsForTesting = true; }

        public void Dispose() { ResetAll(); }

        private static void ResetAll()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            Ledger.ResetForTesting();
            CommittedMilestoneReach.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
        }

        [Fact]
        public void ClockPassesACommittedRow_ThePreParsekScienceStillCounts()
        {
            CommittedMilestoneReach.SuppressedRecordingIdsProviderForTesting = () => null;
            Assert.True(Ledger.TrySetSubjectSeed(PreLedgerSubjectSeed.CreateCaptured(new[]
            {
                new KeyValuePair<string, PreLedgerSubjectSeed.Entry>(Subject,
                    new PreLedgerSubjectSeed.Entry { Science = 3.0, Cap = 10.0 }),
            })));
            Ledger.AddAction(new GameAction
            {
                UT = 500.0, Type = GameActionType.ScienceEarning, RecordingId = "rec",
                SubjectId = Subject, ScienceAwarded = 2f, SubjectMaxValue = 10f,
            });

            // The rewind's walk stops at UT 100; the row at 500 is still ahead.
            LedgerOrchestrator.RecalculateAndPatch(100.0);

            // The live flight passes UT 500 while the KSP patch is deferred.
            CommittedMilestoneReach.Apply(Ledger.Actions, 600.0, "flight-clock");
            Assert.True(ScienceSubjectPatch.TryResolveCommittedScience(Subject, out float after));
            Assert.Equal(5.0, (double)after, 3);
        }

        private static PreLedgerSubjectSeed Seed(double science, double cap) =>
            PreLedgerSubjectSeed.CreateCaptured(new[]
            {
                new KeyValuePair<string, PreLedgerSubjectSeed.Entry>(Subject,
                    new PreLedgerSubjectSeed.Entry { Science = science, Cap = cap }),
            });

        private static float Credited(float awarded, PreLedgerSubjectSeed seed) =>
            Assert.Single(LedgerOrchestrator.BuildCommittedScienceSubjectCredits(new List<GameAction>
            {
                new GameAction
                {
                    UT = 500.0, Type = GameActionType.ScienceEarning, SubjectId = Subject,
                    ScienceAwarded = awarded, SubjectMaxValue = 10f,
                },
            }, out _, seed)).Value;

        [Fact]
        public void Credits_WithASeed_StartAtItAndStayUnderTheCap()
        {
            Assert.Equal(5f, Credited(2f, Seed(3.0, 10.0)));
            Assert.Equal(10f, Credited(9f, Seed(3.0, 10.0)));
        }

        [Fact]
        public void Credits_WithoutASeed_AreTheRowsAlone()
        {
            Assert.Equal(2f, Credited(2f, null));
            Assert.Equal(2f, Credited(2f, PreLedgerSubjectSeed.NotCaptured));
        }

        [Fact]
        public void PersistedCommittedScience_LeavesTheSeedOut()
        {
            Assert.True(Ledger.TrySetSubjectSeed(Seed(3.0, 10.0)));
            Ledger.AddAction(new GameAction
            {
                UT = 50.0, Type = GameActionType.ScienceEarning, RecordingId = "rec",
                SubjectId = Subject, ScienceAwarded = 2f, SubjectMaxValue = 10f,
            });
            LedgerOrchestrator.RecalculateAndPatch(100.0);
            Assert.True(GameStateStore.TryGetCommittedSubjectScience(Subject, out float stored));
            Assert.Equal(2f, stored);
        }
    }
}
