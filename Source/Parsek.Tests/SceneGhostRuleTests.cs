using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Parsek.Display;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;

namespace Parsek.Tests
{
    /// <summary>
    /// One committed flight, four scenes: does each show its ghost, and does each put its vessel
    /// into the world at its end? FLIGHT (<c>F</c>), the map's ghost line (<c>M</c>), the Space
    /// Center (<c>K</c>) and the Tracking Station (<c>T</c>) each compose the answer from the
    /// shared predicates in their own code; this runs that code over the same flights and compares.
    /// A case where the scenes do not all agree says why.
    /// <para>FLIGHT is the real flags pass, the Tracking Station the real create pass and spawn
    /// collection. The Space Center's update cannot run without the game, so its gates are asked in
    /// its order here. Mission loop units are not covered: they need a mission.</para>
    /// </summary>
    [Collection("Sequential")]
    public class SceneGhostRuleTests : IDisposable
    {
        private const uint Pid = 4242u;
        private const string LaunchGuid = "0123456789abcdef0123456789abcdef";
        private const double Start = 100, End = 5000, During = 1000, After = 6000;

        private readonly List<string> logLines = new List<string>();
        private readonly Planetarium savedPlanetarium;

        public SceneGhostRuleTests()
        {
            savedPlanetarium = InstallPlanetarium(During);
            Reset();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            FlightRecorder.FrameCountProviderForTesting = () => 7;
            RelativeAnchorResolver.FrameProviderForTesting = () => 7;
        }

        public void Dispose()
        {
            Reset();
            Planetarium.fetch = savedPlanetarium;
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            FlightRecorder.FrameCountProviderForTesting = null;
            RelativeAnchorResolver.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekSettingsPersistence.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            SessionSuppressionState.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            GhostPlaybackLogic.ResetVesselExistsOverride();
            GhostPlaybackLogic.ResetVesselCacheForTesting();
        }

        // ---------------------------------------------------------------- the cases

        private sealed class Case
        {
            internal string Shows, Spawns, Why;
            internal bool WentBack, VesselLive;
            internal Action<Recording> Flight = rec => { };
            internal Action<ParsekScenario> World = scenario => { };
            internal Recording Beside;
        }

        private const string RealVesselStands =
            "the Tracking Station lists the real vessel, so it draws no ghost of it, and its spawn takes that vessel over";

        private static readonly Dictionary<string, Case> Cases = new Dictionary<string, Case>
        {
            ["flown and never gone back to"] = new Case { Shows = "", Spawns = "" },
            ["flown and never gone back to, vessel still there"] = new Case
                { VesselLive = true, Shows = "", Spawns = "T", Why = RealVesselStands },
            ["gone back to"] = new Case { WentBack = true, Shows = "FMKT", Spawns = "FKT" },
            ["gone back to, vessel there"] = new Case
                { WentBack = true, VesselLive = true, Shows = "FMK", Spawns = "FKT", Why = RealVesselStands },
            ["during a Re-Fly of another mission"] = new Case
                { World = s => s.ActiveReFlySessionMarker = ReFlyOf("another"), Shows = "", Spawns = "" },
            ["during a Re-Fly of its own mission"] = new Case
                { World = s => s.ActiveReFlySessionMarker = ReFlyOf("tree"), Shows = "FMKT", Spawns = "FKT" },
            ["loops"] = new Case { Flight = r => r.LoopPlayback = true, Shows = "FMKT", Spawns = "" },
            ["loops, gone back to"] = new Case
                { Flight = r => r.LoopPlayback = true, WentBack = true, Shows = "FMKT", Spawns = "FKT" },
            ["the next piece of its flight loops"] = new Case
                { Flight = r => InChain(r, 0), Beside = InChain(Flown("next", loops: true), 1), Shows = "", Spawns = "" },
            ["the next piece of its flight loops, gone back to"] = new Case
            {
                Flight = r => InChain(r, 0), Beside = InChain(Flown("next", loops: true), 1), WentBack = true,
                Shows = "FMKT", Spawns = "",
            },
            ["an earlier piece of its flight loops, on its predicted end, vessel there"] = new Case
            {
                Flight = r => PredictTheEnd(InChain(r, 1)), Beside = InChain(Flown("launch", loops: true), 0),
                WentBack = true, VesselLive = true, Shows = "", Spawns = "FKT",
            },
            ["on its predicted end, vessel gone"] = new Case
                { Flight = PredictTheEnd, WentBack = true, Shows = "FMKT", Spawns = "FKT" },
            ["on its predicted end, vessel there"] = new Case
                { Flight = PredictTheEnd, WentBack = true, VesselLive = true, Shows = "", Spawns = "FKT" },
            ["ghost switched off"] = new Case
                { Flight = r => r.PlaybackEnabled = false, WentBack = true, Shows = "", Spawns = "FKT" },
            ["replaced by a Re-Fly"] = new Case
            {
                WentBack = true, Beside = Flown("fork"), Shows = "", Spawns = "",
                World = s => s.RecordingSupersedes.Add(new RecordingSupersedeRelation
                    { RelationId = "r", OldRecordingId = "flight", NewRecordingId = "fork" }),
            },
            ["taken off the timeline by a rewind"] = new Case
            {
                WentBack = true, Shows = "", Spawns = "",
                World = s => s.RecordingRewindRetirements = new List<RecordingRewindRetirement>
                    { new RecordingRewindRetirement { RetirementId = "r", RecordingId = "flight" } },
            },
        };

        public static IEnumerable<object[]> CaseNames => Cases.Keys.Select(name => new object[] { name });

        private static Recording Flown(string id, bool loops = false)
        {
            var rec = new Recording
            {
                RecordingId = id, TreeId = "tree", VesselName = "Ship", LoopPlayback = loops,
                VesselPersistentId = Pid, RecordedVesselGuid = LaunchGuid, VesselSnapshot = new ConfigNode("VESSEL"),
            };
            rec.Points.Add(new TrajectoryPoint { ut = Start, bodyName = "Kerbin", altitude = 80000 });
            rec.Points.Add(new TrajectoryPoint { ut = Start + 60, bodyName = "Kerbin", altitude = 80000 });
            rec.OrbitSegments.Add(new OrbitSegment
                { startUT = Start + 60, endUT = End, bodyName = "Kerbin", semiMajorAxis = 700000, eccentricity = 0.01 });
            return rec;
        }

        private static Recording InChain(Recording rec, int index)
        {
            rec.ChainId = "chain";
            rec.ChainIndex = index;
            return rec;
        }

        private static void PredictTheEnd(Recording rec)
        {
            OrbitSegment coast = rec.OrbitSegments[0];
            coast.isPredicted = true;
            rec.OrbitSegments[0] = coast;
        }

        private static ReFlySessionMarker ReFlyOf(string treeId) => new ReFlySessionMarker
        {
            SessionId = "session", TreeId = treeId, OriginChildRecordingId = "origin", ActiveReFlyRecordingId = "attempt",
            InvokedUT = 900, RewindPointUT = 900, PreSessionBranchPointIds = new List<string>(),
        };

        // ---------------------------------------------------------------- the scenes

        private static Recording Commit(Case c)
        {
            Recording flight = Flown("flight");
            c.Flight(flight);
            var tree = new RecordingTree { Id = "tree", TreeName = "tree", RootRecordingId = "flight", ActiveRecordingId = "none" };
            foreach (Recording rec in c.Beside == null ? new[] { flight } : new[] { flight, c.Beside })
            {
                tree.AddOrReplaceRecording(rec);
                RecordingStore.AddCommittedInternal(rec);
            }
            tree.RebuildBackgroundMap();
            RecordingStore.AddCommittedTreeForTesting(tree);

            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint>(),
            };
            c.World(scenario);
            ParsekScenario.SetInstanceForTesting(scenario);
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => c.VesselLive && pid == Pid);
            GhostPlaybackLogic.SetVesselGuidResolverOverrideForTesting(pid => LaunchGuid);
            if (c.WentBack) PlaybackScopeTracker.NotePlayhead("flight", Start - 50, Start);
            return flight;
        }

        private static TrajectoryPlaybackFlags InFlight(double now)
        {
            ParsekFlight host = FlightPlaybackExplainabilityTests.CreateFlightHostForPlaybackFlagTests();
            MethodInfo pass = typeof(ParsekFlightPlaybackHost)
                .GetMethod("ComputePlaybackFlags", BindingFlags.Instance | BindingFlags.NonPublic);
            return ((TrajectoryPlaybackFlags[])pass.Invoke(host.PlaybackHost,
                new object[] { RecordingStore.CommittedRecordings, now, SessionSuppressionState.ActiveMarker }))[0];
        }

        private static bool OnTheMap(Recording rec, double now)
        {
            IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
            return GhostTrajectoryPolylineRenderer.ClassifyPolylineStaticSkip(
                    rec, GhostMapPresence.ComputeMapSuppressedRecordingIds(committed, now))
                    == GhostTrajectoryPolylineRenderer.PolylineStaticSkipReason.None
                && GhostPlaybackLogic.ResolveMapLineGhostHideReasonForRecording(
                    rec, 0, committed, GhostPlaybackLogic.LoopUnitSet.Empty, now, SessionSuppressionState.ActiveMarker,
                    GhostPlaybackLogic.RealVesselExistsForRecording) == MapLineGhostHideReason.None;
        }

        private static GhostReplayScope ScopeAtTheSpaceCenter(Recording rec, double now)
            => GhostPlaybackLogic.ResolveReplayScope(
                rec, rec.LoopPlayback, now, SessionSuppressionState.ActiveMarker, notePlayhead: true);

        private static bool AtTheSpaceCenter(Recording rec, double now)
        {
            bool historical = ScopeAtTheSpaceCenter(rec, now).HidesGhost;
            return ParsekKSC.ShouldShowInKSC(rec) && (rec.LoopPlayback || (!historical
                && !GhostPlaybackLogic.ShouldHidePredictedTailGhostForScene(
                    rec, now, loopingLike: false, realVesselExists: GhostPlaybackLogic.RealVesselExistsForRecording)));
        }

        private static bool SpawnsAtTheSpaceCenter(Recording rec, double now)
        {
            ParsekScenario scenario = ParsekScenario.Instance;
            bool inactive = EffectiveState.ComputeTimelineInactiveRecordingIds(RecordingStore.CommittedRecordings,
                scenario.RecordingSupersedes, scenario.RecordingRewindRetirements).ContainsKey(rec.RecordingId);
            return !inactive
                && !ScopeAtTheSpaceCenter(rec, now).HoldsSpawn
                && GhostPlaybackLogic.ShouldSpawnAtKscEnd(rec, now).needsSpawn;
        }

        private bool AtTheTrackingStation(double now, string beside)
        {
            GhostMapPresence.CurrentUTNow = () => now;
            logLines.Clear();
            // Building the map vessel itself needs the game: the pass gets as far as asking for it.
            Record.Exception(() => GhostMapPresence.CreateGhostVesselsFromCommittedRecordings());
            bool asked = logLines.Any(l => l.Contains("create-dispatch: rec=flight "));
            Assert.True(asked || logLines.Any(l => l.Contains("ResolveTrackingStationGhostSource") && l.Contains("rec=flight "))
                    || logLines.Any(l => l.Contains("create-dispatch: rec=" + beside + " ")),
                "the Tracking Station pass did not get to the flight:\n" + string.Join("\n", logLines));
            return asked;
        }

        private static bool SpawnsAtTheTrackingStation(double now)
        {
            MethodInfo collect = typeof(GhostMapPresence)
                .GetMethod("CollectTrackingStationSpawnHandoffs", BindingFlags.Static | BindingFlags.NonPublic);
            var indices = (List<int>)collect.Invoke(null, new object[]
            {
                RecordingStore.CommittedRecordings, now, GhostPlaybackLogic.LoopUnitSet.Empty, new Dictionary<uint, GhostChain>(),
            });
            return indices != null && indices.Contains(0);
        }

        // ---------------------------------------------------------------- the test

        // catches: a scene that shows or spawns what the others do not. ARC-1: with any Re-Fly
        // running, the Tracking Station showed every old flight of every mission.
        [Theory]
        [MemberData(nameof(CaseNames))]
        public void EveryScene_GivesTheStatedAnswer(string name)
        {
            Case c = Cases[name];
            Recording flight = Commit(c);

            // In orbit while it plays, on the ground at its end: the Space Center leaves a vessel
            // that ends in orbit to FLIGHT.
            flight.TerminalStateValue = TerminalState.Orbiting;
            string shows = (InFlight(During).skipGhost ? "" : "F") + (OnTheMap(flight, During) ? "M" : "")
                + (AtTheSpaceCenter(flight, During) ? "K" : "") + (AtTheTrackingStation(During, c.Beside?.RecordingId) ? "T" : "");

            flight.TerminalStateValue = TerminalState.Landed;
            GhostPlaybackLogic.ResetVesselCacheForTesting();
            Planetarium.fetch.time = After;
            string spawns = (InFlight(After).needsSpawn ? "F" : "") + (SpawnsAtTheSpaceCenter(flight, After) ? "K" : "")
                + (SpawnsAtTheTrackingStation(After) ? "T" : "");

            Assert.Equal("shows " + c.Shows + ", spawns " + c.Spawns, "shows " + shows + ", spawns " + spawns);
        }

        [Fact]
        public void ACaseWhereTheScenesDiffer_SaysWhy()
        {
            foreach (KeyValuePair<string, Case> entry in Cases)
            {
                bool agree = (entry.Value.Shows == "" || entry.Value.Shows == "FMKT")
                    && (entry.Value.Spawns == "" || entry.Value.Spawns == "FKT");
                Assert.True(agree == (entry.Value.Why == null), entry.Key);
            }
        }
    }
}
