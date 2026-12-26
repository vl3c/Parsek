using System;
using System.Collections.Generic;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo FRAME-COST-MANY-RECORDINGS: the flight flags pass reads the live vessels' launch guids
    /// in one walk instead of one per recording, and only while it runs.
    /// </summary>
    [Collection("Sequential")]
    public class LiveVesselGuidsTests : IDisposable
    {
        private static readonly Guid First = new Guid("11111111-1111-1111-1111-111111111111");
        private static readonly Guid Second = new Guid("22222222-2222-2222-2222-222222222222");

        public LiveVesselGuidsTests()
        {
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            GhostPlaybackLogic.EndLiveVesselGuidPass();
            GhostPlaybackLogic.ResetVesselExistsOverride();
            FlightRecorder.FrameCountProviderForTesting = null;
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        [Fact]
        public void OneWalkAnswersAPass_AndTheNextPassWalksAgain()
        {
            int walks = 0;
            Guid live = First;
            var guids = new LiveVesselGuids(into => { walks++; into.Note(5u, live); });
            Assert.False(guids.IsOpen);

            guids.Open();
            Assert.Equal(0, walks);
            Assert.Equal(First.ToString("N"), guids.Of(5u));
            Assert.Null(guids.Of(6u));
            Assert.Equal(First.ToString("N"), guids.Of(5u));
            Assert.Equal(1, walks);
            guids.Close();
            Assert.False(guids.IsOpen);

            live = Second;
            guids.Open();
            Assert.Equal(Second.ToString("N"), guids.Of(5u));
            Assert.Equal(2, walks);
        }

        /// <summary>The first vessel of a pid in list order answers for it, an empty guid included,
        /// as in the walk per question.</summary>
        [Fact]
        public void TheFirstVesselOfAPid_Answers()
        {
            var guids = new LiveVesselGuids(into =>
            {
                into.Note(5u, First);
                into.Note(5u, Second);
                into.Note(6u, Guid.Empty);
                into.Note(6u, Second);
            });
            guids.Open();
            Assert.Equal(First.ToString("N"), guids.Of(5u));
            Assert.Null(guids.Of(6u));
        }

        [Fact]
        public void AWalkThatThrows_KeepsWhatItReachedAndIsNotRepeated()
        {
            int walks = 0;
            var guids = new LiveVesselGuids(into =>
            {
                walks++;
                into.Note(5u, First);
                throw new InvalidOperationException();
            });
            guids.Open();
            Assert.Null(guids.Of(7u));
            Assert.Equal(First.ToString("N"), guids.Of(5u));
            Assert.Equal(1, walks);
        }

        /// <summary>Between two passes a vessel can appear or leave, so the pass has to end even when
        /// it throws.</summary>
        [Fact]
        public void TheFlagsPass_ClosesItsGuids_AlsoWhenItThrows()
        {
            FlightRecorder.FrameCountProviderForTesting = () => 123;
            ParsekFlightPlaybackHost host = FlightPlaybackExplainabilityTests.CreateFlightHostForPlaybackFlagTests().PlaybackHost;
            MethodInfo pass = typeof(ParsekFlightPlaybackHost).GetMethod(
                "ComputePlaybackFlags", BindingFlags.Instance | BindingFlags.NonPublic);
            bool openInside = false;
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid =>
            {
                openInside |= GhostPlaybackLogic.passLiveVesselGuids.IsOpen;
                return false;
            });
            var rec = new Recording { RecordingId = "guid-pass", VesselPersistentId = 9u };
            rec.Points.Add(new TrajectoryPoint { ut = 1.0, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 2.0, bodyName = "Kerbin" });
            pass.Invoke(host, new object[] { new List<Recording> { rec }, 100.0, null });
            Assert.True(openInside);
            Assert.False(GhostPlaybackLogic.passLiveVesselGuids.IsOpen);

            Assert.Throws<TargetInvocationException>(() =>
                pass.Invoke(host, new object[] { new List<Recording> { null }, 100.0, null }));
            Assert.False(GhostPlaybackLogic.passLiveVesselGuids.IsOpen);
        }

        [Fact]
        public void ListsId_IsContains()
        {
            Assert.False(GhostPlaybackLogic.ListsId(null, "a"));
            foreach (List<string> ids in new[]
            {
                new List<string>(), new List<string> { "a" }, new List<string> { "b", null, "a" }, new List<string> { "A" },
            })
                foreach (string id in new[] { "a", new string('a', 1), "b", null, "" })
                    Assert.Equal(ids.Contains(id), GhostPlaybackLogic.ListsId(ids, id));
        }

        /// <summary>A held on-change state counts a repeat only while the log's own table would.</summary>
        [Fact]
        public void AHeldLogState_StopsCountingWhenTheLogForgetsOrMovesOn()
        {
            var lines = new List<string>();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = lines.Add;
            ParsekLog.VerboseOverrideForTesting = true;
            string identity = ParsekLog.ComposeKey("Held", "row|4242");
            Assert.Null(ParsekLog.FindOnChangeState(identity));
            Assert.Null(ParsekLog.FindOnChangeState(null));
            Assert.False(ParsekLog.CountOnChangeRepeat(null, "a"));

            ParsekLog.OnChangeState Print(string state)
            {
                ParsekLog.VerboseOnChangeComposed("Held", identity, state, state, s => "state " + s);
                return ParsekLog.FindOnChangeState(identity);
            }

            ParsekLog.OnChangeState held = Print("a");
            Assert.True(ParsekLog.CountOnChangeRepeat(held, "a"));
            Assert.True(ParsekLog.CountOnChangeRepeat(held, "a"));
            Assert.False(ParsekLog.CountOnChangeRepeat(held, "b"));
            Print("b");
            Assert.Contains(lines, l => l.Contains("state b") && l.Contains("suppressed=2"));
            Assert.False(ParsekLog.CountOnChangeRepeat(held, "a"));

            held = Print("b");
            ParsekLog.ResetRateLimits();
            Assert.False(ParsekLog.CountOnChangeRepeat(held, "b"));
            held = Print("b");
            ParsekLog.ClearVerboseOnChangeIdentitiesWithPrefix("Held", "row|");
            Assert.False(ParsekLog.CountOnChangeRepeat(held, "b"));
            held = Print("b");
            Assert.True(ParsekLog.CountOnChangeRepeat(held, "b"));
            ParsekLog.ForgetKeysNamingNumbers(new[] { 4242u });
            Assert.False(ParsekLog.CountOnChangeRepeat(held, "b"));
        }
    }
}
