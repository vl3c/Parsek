using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// What the rival lane never names (multiplayer plan R3W-28). A rival is only seen (design 7.7), so the
    /// files that draw the rivals reach nothing that spawns a vessel, loops, relays, writes the player's
    /// career or reads the player's own recordings, nor a static cache keyed by the bare recording id: an
    /// own save can hold the same ids as a rival's.
    /// </summary>
    public class RivalLaneWiringGateTests
    {
        private const string LaneFile = "Source/Parsek/Controllers/ParsekFlightRivalLane.cs";
        private const string PolicyFile = "Source/Parsek/RaceWorld/RivalPlaybackPolicy.cs";

        /// <summary>A new file that draws rivals goes here, in this order.</summary>
        private static readonly string[] Files =
        {
            LaneFile,
            "Source/Parsek/Controllers/ParsekTrackingStationRivalLane.cs",
            "Source/Parsek/Patches/RivalMapFilterPatch.cs",
            "Source/Parsek/RaceCore/RivalMapFilter.cs",
            "Source/Parsek/RaceWorld/RivalBreakups.cs",
            "Source/Parsek/RaceWorld/RivalFlags.cs",
            "Source/Parsek/RaceWorld/RivalFlight.Beside.cs",
            "Source/Parsek/RaceWorld/RivalFlight.Launch.cs",
            "Source/Parsek/RaceWorld/RivalGhostRoom.cs",
            "Source/Parsek/RaceWorld/RivalLaneCost.cs",
            "Source/Parsek/RaceWorld/RivalLaneFrame.cs",
            "Source/Parsek/RaceWorld/RivalLoopShip.cs",
            "Source/Parsek/RaceWorld/RivalMapPresence.cs",
            "Source/Parsek/RaceWorld/RivalPauses.cs",
            "Source/Parsek/RaceWorld/RivalPlaces.cs",
            PolicyFile,
            "Source/Parsek/RaceWorld/RivalSeams.cs",
            "Source/Parsek/RaceWorld/RivalStyleSource.cs",
        };

        private static readonly string[] Banned =
        {
            // A vessel out of a ghost, and what the own lane keeps to make one.
            "VesselSpawner", "SpawnVesselOrChainTip", "TryRetireEndedFlightAtKsc", "heldGhosts", "pendingSpawn", "spawnFailures",
            "RunSpawnDeathChecks", "FlushDeferredSpawns", "RetryHeldGhostSpawns",
            // The network, the own lane's map vessels, markers and labels, loops and routes.
            "GhostCommNetManager", "DriveGhostCommNet", "CheckPendingMapVessels", "CoastLineEndGhost", "SetLoopUnits", "Reaim",
            "DriveMissionLoopUnits", "DriveMapPresence", "ParsekFlightMapMarkers",
            // A rival's loop is a few numbers of his standing; the code that plans and draws the player's own knows nothing of it.
            "LoopUnit", "LoopTails", "PlainLoop", "PlannedLoops", "PlaybackRows", "LaunchList", "LaunchStretch", "DrawnLaunch",
            // The player's own recordings, career and replay state.
            "PlaybackScopeTracker", "RemovedReplayFlags", "Ledger", "GameStateRecorder", "CommittedRecording", "RecordingStore",
            // Static caches keyed by the bare recording id (playback plan 9.6).
            "tailLiftPlan", "TailLiftPlan", "previewRecordingForTailLift", "SectionAnnotationStore", "RenderSessionState",
        };

        private static readonly Regex BannedName = new Regex(string.Join("|", Banned), RegexOptions.CultureInvariant);

        // Only null may be given to these: the engine reads it as "none", and the own lane's answers are of its own list.
        private static readonly Regex NullOnly = new Regex(
            @"(?<![A-Za-z0-9_])(activeReFlyMarker|ResolveChainNextIndex|IsGhostHeld)\s*(?:\+|\?\?)?=(?!=)(?!\s*null\s*[,;}])", RegexOptions.CultureInvariant);

        private static List<string> Violations(string file, string text)
        {
            string code = GrepAuditTests.RaceLexFile(file, "", text).MaskedText;
            return BannedName.Matches(code).Cast<Match>().Select(m => m.Value)
                .Concat(NullOnly.Matches(code).Cast<Match>().Select(m => m.Groups[1].Value + " not null"))
                .Distinct().OrderBy(v => v, StringComparer.Ordinal).ToList();
        }

        private static string Read(string file)
        {
            return SourceTextCache.ReadAllText(Path.Combine(GrepAuditTests.ResolveRepoRoot(), file));
        }

        [Fact]
        public void TheRivalLane_NamesNothingThatActsOnTheGame()
        {
            string[] found = Files.SelectMany(f => Violations(f, Read(f)).Select(v => f + ": " + v)).ToArray();
            Assert.True(found.Length == 0, "a rival is only seen (design 7.7), so the files that draw the rivals must not name:\n"
                + string.Join("\n", found));
        }

        [Fact]
        public void TheRivalLane_SaysNullWhereTheOwnLaneAnswers()
        {
            Assert.Contains("activeReFlyMarker = null", Read(LaneFile));
            Assert.Contains("engine.ResolveChainNextIndex = null;", Read(PolicyFile));
            Assert.Contains("engine.IsGhostHeld = null;", Read(PolicyFile));
        }

        [Fact]
        public void TheRivalLane_TellsTheEngineWhereAShipGoesOn()
        {
            string lane = Read(LaneFile);
            Assert.Contains("engine.ResolveSeamHandoverPair = seams.PairOf;", lane);
            Assert.Contains("var breakups = new RivalBreakups(places.Flights, places.ShipOf);", lane);
            Assert.Contains("engine.ResolvePartsCarriedOn = breakups.PartsCarriedOn;", lane);
            Assert.Contains("engine.ResolvePartsOfNextShips = breakups.PartsOfNextShips;", lane);
            Assert.Contains("GroundLift = new RivalGroundLift(places.Flights).At", lane);
            int judged = lane.IndexOf("RivalLaneFrame.ComputeFlags(", StringComparison.Ordinal), told = lane.IndexOf("seams.Stamp(ut, flags, hasGhost);", StringComparison.Ordinal);
            Assert.True(judged >= 0 && judged < told && told < lane.IndexOf("engine.UpdatePlayback(", StringComparison.Ordinal));
        }

        [Fact]
        public void TheRivalLane_AsksTheRoomBeforeAGhostIsBuilt()
        {
            string lane = Read(LaneFile);
            Assert.Contains("engine.MayBuildGhost = slot => room.Take(", lane);
            // A ship that waits in a pause of its flight makes room as well.
            Assert.Contains("leftover: places.IsLoop(slot) || places.Flights[slot].IsDrawnOnAt(now));", lane);
            int begin = lane.IndexOf("room.Begin(own + rivals);", StringComparison.Ordinal);
            Assert.True(begin >= 0 && begin < lane.IndexOf("engine.UpdatePlayback(", StringComparison.Ordinal));
        }

        /// <summary>The own removal frees the pose provider, so the rivals leave first.</summary>
        [Fact]
        public void TheTrackingStation_DrivesTheRivals_AndEndsThemWithItsScene()
        {
            string station = Read("Source/Parsek/Controllers/ParsekTrackingStation.cs");
            Assert.Contains("ParsekTrackingStationRivalLane.Drive(ref rivalLane);", station);
            int end = station.IndexOf("rivalLane?.Dispose(sceneEnds: true);", StringComparison.Ordinal);
            Assert.True(end >= 0 && end < station.IndexOf("RemoveAllGhostVessels(\"tracking-station-cleanup\"", StringComparison.Ordinal));
        }

        /// <summary>A file of the lane that the list does not know is found by its name.</summary>
        [Fact]
        public void EveryFileOfTheLane_IsInTheList()
        {
            string source = Path.Combine(GrepAuditTests.ResolveRepoRoot(), "Source", "Parsek");
            string[] lane = Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
                .Select(f => f.Substring(source.Length).Replace('\\', '/'))
                .Where(f => Regex.IsMatch(f, @"/(\w*RivalLane[\w.]*|RivalPlayback[\w.]*|RivalStyle[\w.]*|RivalGhost[\w.]*|RivalMap[\w.]*|RivalFlags[\w.]*|RivalFlight\.(Beside|Launch)|RivalLoop[\w.]*|RivalPauses[\w.]*|RivalPlaces[\w.]*|RivalSeams[\w.]*|RivalBreakups[\w.]*)\.cs$") && !f.StartsWith("/InGameTests/"))
                .Select(f => "Source/Parsek" + f).OrderBy(f => f, StringComparer.Ordinal).ToArray();
            Assert.Equal(Files, lane);
        }

        [Fact]
        public void EveryBannedName_IsRedWhenItIsPlanted_AndQuietInACommentOrAText()
        {
            string clean = Read(PolicyFile);
            int end = clean.LastIndexOf('}');
            string Plant(string line) => clean.Substring(0, end) + line + "\n}";
            foreach (string name in Banned)
            {
                Assert.Equal(new[] { name }, Violations(PolicyFile, Plant("class P { object x = " + name + ".Current; }")));
                Assert.Empty(Violations(PolicyFile, Plant("// " + name + "\nclass P { string s = \"" + name + "\"; }")));
            }
            Assert.Equal(new[] { "ResolveChainNextIndex not null" }, Violations(PolicyFile, Plant("class P { void F() { engine.ResolveChainNextIndex = i => i; } }")));
            Assert.Equal(new[] { "IsGhostHeld not null" }, Violations(PolicyFile, Plant("class P { void F() { engine.IsGhostHeld += i => true; } }")));
            Assert.Equal(new[] { "activeReFlyMarker not null" }, Violations(PolicyFile, Plant("class P { object c = new F { activeReFlyMarker = marker }; }")));
        }
    }
}
