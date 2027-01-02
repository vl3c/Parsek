using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Display;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The map's vessel type filters hide a replayed ship whole (owner ruling 2026-11-29; todo
    /// MAP-FILTER-LEAVES-REPLAY-LINES): what Parsek draws for it asks the filter, and it asks for the
    /// type the ship really has.
    /// </summary>
    [Collection("Sequential")]
    public class GhostMapFilterTests : IDisposable
    {
        // Stock's default: everything but debris and flags (MapViewFiltering.Init).
        private const int StockDefault = ~(1 | 0x400);
        private readonly List<string> logLines = new List<string>();

        public GhostMapFilterTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GhostMapFilter.ForgetLines();
        }

        public void Dispose()
        {
            GhostMapFilter.ForgetLines();
            ParsekLog.ResetTestOverrides();
        }

        // catches: a type judged by another button than stock's, or a filter read the wrong way round.
        [Theory]
        [InlineData(StockDefault, VesselType.Ship, false)]
        [InlineData(StockDefault, VesselType.Debris, true)]
        [InlineData(StockDefault, VesselType.Flag, true)]
        [InlineData(StockDefault, VesselType.DeployedSciencePart, true)]
        [InlineData(-1, VesselType.Debris, false)]
        [InlineData(0x40, VesselType.Ship, false)]
        [InlineData(0x40, VesselType.Probe, true)]
        [InlineData(~0x40, VesselType.Ship, true)]
        [InlineData(~0x40, VesselType.Station, false)]
        [InlineData(~0x8, VesselType.Probe, true)]
        [InlineData(~0x1000, VesselType.Relay, true)]
        public void AType_IsHiddenByItsOwnButton(int filter, VesselType type, bool hidden)
            => Assert.Equal(hidden, GhostMapFilter.HidesType(filter, type));

        // catches: one line per frame, and two launches of one recording answering for each other.
        [Fact]
        public void AChange_IsLoggedOnce_PerShip()
        {
            Assert.False(GhostMapFilter.NoteLines("r1", 7u, hidden: false));
            Assert.True(GhostMapFilter.NoteLines("r1", 7u, hidden: true));
            Assert.False(GhostMapFilter.NoteLines("r1", 7u, hidden: true));
            Assert.False(GhostMapFilter.NoteLines("r1", 8u, hidden: false));
            Assert.True(GhostMapFilter.NoteLines("r1", 7u, hidden: false));
            Assert.False(GhostMapFilter.NoteLines(null, 7u, hidden: true));
            Assert.Equal(2, logLines.Count(l => l.Contains("[GhostMap] Map filter: lines ")));
            Assert.Contains(logLines, l => l.Contains("Map filter: lines off rec=r1 pid=7"));
            Assert.Contains(logLines, l => l.Contains("Map filter: lines on rec=r1 pid=7"));
        }

        private static ConfigNode Snapshot(string type)
        {
            var node = new ConfigNode("VESSEL");
            if (type != null)
                node.AddValue("type", type);
            return node;
        }

        // catches: a probe, station or relay shown as a ship on every piece of its flight but the
        // last, and after a crash, where only the ghost snapshot is kept.
        [Theory]
        [InlineData(null, "Probe", VesselType.Probe)]
        [InlineData(null, "EVA", VesselType.EVA)]
        [InlineData("Station", "Ship", VesselType.Station)]
        [InlineData("", "Relay", VesselType.Relay)]
        [InlineData(null, "NotAType", VesselType.Ship)]
        [InlineData(null, null, VesselType.Ship)]
        public void TheShownType_IsTheRecordedOne_AlsoWithoutAVesselSnapshot(string vessel, string ghost, VesselType expected)
        {
            var rec = new Recording
            {
                VesselSnapshot = vessel == null ? null : Snapshot(vessel.Length == 0 ? null : vessel),
                GhostVisualSnapshot = ghost == null ? null : Snapshot(ghost),
            };
            Assert.Equal(expected, GhostMapPresence.ResolveShownType(rec));
        }

        [Fact]
        public void TheShownType_OfNothing_IsShip()
        {
            Assert.False(GhostMapPresence.TryResolveShownType(null, out VesselType type));
            Assert.Equal(VesselType.Ship, type);
        }

        [Fact]
        public void TheMarkerSummaries_CountWhatTheFilterHides()
        {
            var map = new ParsekFlightMapMarkers.MapMarkerSummary { IsMapView = true, MapFilterHidden = 3 };
            Assert.True(map.HasSignal);
            Assert.EndsWith(" mapFilter=3", ParsekFlightMapMarkers.FormatMapMarkerSummary(map));
            var station = new ParsekTrackingStation.AtmosphericMarkerSummary { MapFilterHidden = 2 };
            Assert.True(station.HasSignal);
            Assert.EndsWith(" mapFilter=2", ParsekTrackingStation.FormatAtmosphericMarkerSummary(station));
            Assert.Equal("skipped-map-filter",
                MapRenderTrace.MarkerOutcomeToken(MapRenderTrace.MarkerOutcome.SkippedMapFilter));
        }

        private static string Code(string file)
            => SourceScanText.ReadCode(Path.Combine(OptimizerRepeatPassSweepTests.RepoRoot(), "Source", "Parsek", file));

        // Every place that puts something of a replay on the map asks the filter before it draws.
        // catches: an ask that was dropped, or moved behind the draw.
        [Theory]
        [InlineData("Patches/GhostOrbitLinePatch.cs", "PostfixCore(", "MapViewFiltering.CheckAgainstFilter(", "line.active = lineActive;")]
        [InlineData("Controllers/ParsekFlightMapMarkers.cs", "bool DrawMapMarkerAt(", "GhostMapFilter.Hides(", "MapMarkerRenderer.DrawMarkerAtScreen(")]
        [InlineData("Controllers/ParsekTrackingStation.cs", "bool DrawOneTsOverlapInstanceMarker(", "GhostMapFilter.Hides(", "MapMarkerRenderer.DrawMarker(")]
        [InlineData("Controllers/ParsekTrackingStation.cs", "VesselType vtype = ResolveVesselTypeWithFallback(committed, rec);", "GhostMapFilter.Hides(", "MapMarkerRenderer.DrawMarker(")]
        [InlineData("Display/GhostTrajectoryPolylineRenderer.cs", "var p = pendingDraws[i];\n                    if", "p.filteredOut", "TryDrawLeg(")]
        [InlineData("Display/GhostTrajectoryPolylineRenderer.cs", "var bridge = pendingBridges[b];", "bridge.filteredOut", "TryDrawSeamBridge(")]
        [InlineData("Display/GhostTrajectoryPolylineRenderer.cs", "var fp = pendingForwardArcs[i];\n                    if", "fp.filteredOut", "DrawForwardArc(")]
        public void EveryDraw_AsksFirst(string file, string from, string ask, string draw)
        {
            string code = Code(file).Replace("\r\n", "\n");
            int start = code.IndexOf(from, StringComparison.Ordinal);
            Assert.True(start >= 0, from);
            int asked = code.IndexOf(ask, start, StringComparison.Ordinal);
            int drawn = code.IndexOf(draw, start, StringComparison.Ordinal);
            Assert.True(asked > 0 && drawn > asked, ask + " before " + draw);
        }

        // catches: the line ahead of a flight of several pieces judged by the piece that decided it,
        // flown already and with no map vessel: the target lost its path, and a piece of another
        // type kept or lost it against its own icon.
        [Fact]
        public void ALineAhead_GoesByThePieceFlyingNow()
        {
            Recording Piece(string id, double from, double to)
            {
                var rec = new Recording { RecordingId = id, ChainId = "c" };
                rec.Points.Add(new TrajectoryPoint { ut = from, bodyName = "Kerbin" });
                rec.Points.Add(new TrajectoryPoint { ut = to, bodyName = "Kerbin" });
                return rec;
            }
            var run = new List<(int index, Recording rec)>
                { (3, Piece("ascent", 100, 200)), (4, Piece("orbit", 200, 900)), (5, Piece("landing", 900, 1000)) };

            Assert.Equal(1, GhostTrajectoryPolylineRenderer.FindRunMemberForFilter(run, 500.0, 0u));
            // A recording with a map vessel of its own is the ship; outside the run nobody else is.
            Assert.Equal(-1, GhostTrajectoryPolylineRenderer.FindRunMemberForFilter(run, 500.0, 77u));
            Assert.Equal(-1, GhostTrajectoryPolylineRenderer.FindRunMemberForFilter(run, 1500.0, 0u));
        }

        // catches: a pass over one ship whose lines are not marked before the next ship's are added
        // (they would go by the next ship's type), and a list that starts the frame half marked.
        [Fact]
        public void TheWalk_MarksEachShipsLines_AfterEachPassOverIt()
        {
            string code = Code("Display/GhostTrajectoryPolylineRenderer.cs");
            int Count(string what) => code.Split(new[] { what }, StringSplitOptions.None).Length - 1;
            Assert.Equal(3, Count("TagFilteredLines("));
            // A line ahead decided for a whole run goes by the piece flying now.
            Assert.Equal(2, Count("TagFilteredRunLines("));
            Assert.Equal(1, Count("BeginFilterTags();"));
            // The three forward passes: primary, overlap secondary, a ship with no line of its own.
            Assert.Equal(3, Count(" DecideForwardWindowForRecording(\n") + Count(" DecideForwardWindowForRecording(\r\n") - 1);
        }

        // The marker hidden by the filter still counts as its chain's marker, or the pass over rows
        // with no ghost draws one for the next piece of the same ship. In the Tracking Station the
        // camera goes on following it.
        [Fact]
        public void AFilteredMarker_KeepsItsChainAndTheCamera()
        {
            string flight = Code("Controllers/ParsekFlightMapMarkers.cs");
            int drew = flight.IndexOf("bool filteredOut = !DrawMapMarkerAt(", StringComparison.Ordinal);
            int noted = flight.IndexOf("drawnChainMarkerBuffer.Add(", drew, StringComparison.Ordinal);
            int left = flight.IndexOf("if (filteredOut)", drew, StringComparison.Ordinal);
            Assert.True(drew > 0 && noted > drew && left > noted);

            string station = Code("Controllers/ParsekTrackingStation.cs");
            int at = 0, asks = 0;
            while ((at = station.IndexOf("if (GhostMapFilter.Hides(", at, StringComparison.Ordinal)) >= 0)
            {
                int follow = station.LastIndexOf("FollowDrawnMarker(", at, StringComparison.Ordinal);
                Assert.True(follow > 0 && at - follow < 200, "the camera follows before the filter is asked");
                asks++;
                at++;
            }
            Assert.Equal(2, asks);
        }

        // Stock counts its buttons again on a rename event, which a ghost's rename never fires.
        [Fact]
        public void ARetypedGhost_HasTheButtonsCountedAgain()
        {
            string code = Code("Ghost/GhostMapPresence.cs");
            int start = code.IndexOf("internal static int RefreshGhostProtoNamesAndTypes(", StringComparison.Ordinal);
            int asked = code.IndexOf("if (retyped > 0)", start, StringComparison.Ordinal);
            Assert.True(asked > start && code.IndexOf("GhostMapFilter.RefreshCounts(", asked, StringComparison.Ordinal) - asked < 80);
        }
    }
}
