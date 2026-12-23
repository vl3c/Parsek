using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Display;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A vessel's map line across its branch points (docs/dev/design-map-lines-by-section.md 2.6,
    /// 3.8; todo MAP-LINE-ENDS-AT-EVA): which run draws the line, over which pieces, and where a
    /// coast flown under physics is drawn.
    /// </summary>
    [Collection("Sequential")]
    public class MapLinePiecesTests
    {
        // The Duna arrival of Vlad's rewatch: the ship before the EVA, during it and after the
        // boarding, on one line; the group ends at Ike's sphere of influence.
        private const double EvaUT = 111911191.46, BoardUT = 111911209.5, IkeUT = 111911956.1;
        private const double DunaPeriod = 65517.859375;

        private static MapLinePiece Piece(string id, double start, double end)
            => new MapLinePiece { RecordingId = id, StartUT = start, EndUT = end };

        private static List<MapLinePiece> DunaLine() => new List<MapLinePiece>
        {
            Piece("before", 85488700, 111911191.42), Piece("during", EvaUT, 111911209.46),
            Piece("after", BoardUT, 111912722.66), Piece("ike", 111912722.7, 111912736.9),
        };

        private static Recording Rec(string id, double start, double end, string chain = null)
            => new Recording { RecordingId = id, ExplicitStartUT = start, ExplicitEndUT = end, ChainId = chain };

        private static List<Recording> Committed(IEnumerable<MapLinePiece> pieces)
            => pieces.Select(p => Rec(p.RecordingId, p.StartUT, p.EndUT, p.RecordingId + "-chain")).ToList();

        private static List<(int index, Recording rec)> Run(List<Recording> committed, params string[] ids)
            => ids.Select(id => committed.FindIndex(r => r.RecordingId == id))
                .Select(i => (i, committed[i])).ToList();

        // catches: the ghost's piece read wrong around a branch point, where the old piece ends a
        // frame before the new one starts (or a little after it).
        [Theory]
        [InlineData(111911100.0, 0)]
        [InlineData(111911191.44, 1)] // the 40 ms between the two: the piece about to start
        [InlineData(EvaUT, 1)]
        [InlineData(BoardUT, 2)]
        [InlineData(111912900.0, -1)] // past the line
        [InlineData(1000.0, -1)]
        [InlineData(double.NaN, -1)]
        public void FindHeadPiece_IsThePieceTheGhostIsOn(double headUT, int expected)
            => Assert.Equal(expected, MapLinePieces.FindHeadPiece(DunaLine(), headUT));

        [Fact]
        public void FindHeadPiece_OverlappingEnds_TheLastStartedHoldsIt()
        {
            var pieces = new List<MapLinePiece> { Piece("a", 0, 100.2), Piece("b", 100, 200) };
            Assert.Equal(0, MapLinePieces.FindHeadPiece(pieces, 99.9));
            Assert.Equal(1, MapLinePieces.FindHeadPiece(pieces, 100.1));
        }

        // catches: the line stopping at the EVA (the defect), or running past the group's end.
        [Theory]
        [InlineData("before", 111911100.0, "before,during,after")]
        [InlineData("during", 111911200.0, "during,after")]
        [InlineData("after", 111911430.0, "after")]
        public void AddPiecesAhead_TheLineRunsToTheSoiChange(string holder, double headUT, string expected)
        {
            List<MapLinePiece> line = DunaLine();
            List<Recording> committed = Committed(line);
            List<(int index, Recording rec)> run = Run(committed, holder);
            int at = MapLinePieces.FindHeadPiece(line, headUT);
            Assert.Equal(MapLineRunRole.HoldsHead, GhostTrajectoryPolylineRenderer.ResolveLineRunRole(line, at, run, headUT));
            GhostTrajectoryPolylineRenderer.AddLinePiecesAhead(line, at, IkeUT, committed, null, run);
            Assert.Equal(expected, string.Join(",", run.Select(m => m.rec.RecordingId)));
            Assert.All(run, m => Assert.Same(committed[m.index], m.rec));
        }

        // catches: a line drawn across time it does not hold (a docked leg on another line), a
        // recording no longer committed, or one replayed on a loop clock.
        [Fact]
        public void AddPiecesAhead_StopsAtAHole_AMissingPiece_AndALoop()
        {
            var line = new List<MapLinePiece> { Piece("a", 0, 100), Piece("b", 100, 200), Piece("c", 200, 300), Piece("d", 301.5, 400) };
            string Ahead(List<Recording> committed, GhostPlaybackLogic.LoopUnitSet units = null)
            {
                List<(int index, Recording rec)> run = Run(committed, "a");
                GhostTrajectoryPolylineRenderer.AddLinePiecesAhead(line, 0, 1000, committed, units, run);
                return string.Join(",", run.Select(m => m.rec.RecordingId));
            }
            Assert.Equal("a,b,c", Ahead(Committed(line)));
            Assert.Equal("a", Ahead(Committed(line.Where(p => p.RecordingId != "b"))));

            List<Recording> loops = Committed(line);
            loops[2].LoopPlayback = true;
            loops[2].Points.Add(new TrajectoryPoint { ut = 200 });
            loops[2].Points.Add(new TrajectoryPoint { ut = 300 });
            Assert.True(GhostPlaybackEngine.ShouldLoopPlayback(loops[2]));
            Assert.Equal("a,b", Ahead(loops));
        }

        // catches: a chain's own later piece added twice, or the members out of flight order (the
        // window reads them as one time-sorted list).
        [Fact]
        public void AddPiecesAhead_KeepsTheRunsOwnMembers_InFlightOrder()
        {
            var line = new List<MapLinePiece> { Piece("a", 0, 100), Piece("b", 100, 200), Piece("c", 200, 300) };
            List<Recording> committed = Committed(line);
            List<(int index, Recording rec)> run = Run(committed, "a", "c");
            GhostTrajectoryPolylineRenderer.AddLinePiecesAhead(line, 0, 1000, committed, null, run);
            Assert.Equal("a,b,c", string.Join(",", run.Select(m => m.rec.RecordingId)));
        }

        // catches: the same line drawn twice in the second before a piece starts (its run's
        // before-data slack), or a run that is flown losing its line.
        [Fact]
        public void RoleOf_OnlyTheRunOnTheHeadsPieceDrawsTheLineAhead()
        {
            List<MapLinePiece> line = DunaLine();
            List<Recording> committed = Committed(line);
            const double head = BoardUT - 0.5;
            int at = MapLinePieces.FindHeadPiece(line, head);
            Assert.Equal(1, at);
            Assert.Equal(MapLineRunRole.NotReached, GhostTrajectoryPolylineRenderer.ResolveLineRunRole(line, at, Run(committed, "after"), head));
            Assert.Equal(MapLineRunRole.HoldsHead, GhostTrajectoryPolylineRenderer.ResolveLineRunRole(line, at, Run(committed, "during"), head));
            Assert.Equal(MapLineRunRole.OwnPiecesOnly, GhostTrajectoryPolylineRenderer.ResolveLineRunRole(line, at, Run(committed, "before"), head));
            // No piece holds the head (past the line): as before this rule.
            Assert.Equal(MapLineRunRole.OwnPiecesOnly, GhostTrajectoryPolylineRenderer.ResolveLineRunRole(line, -1, Run(committed, "after"), head));
            // A run with a recording of its own at the head is flown now, whatever the line picks.
            var overlap = new List<MapLinePiece> { Piece("a", 0, 100.2), Piece("b", 100, 200) };
            List<Recording> both = Committed(overlap);
            Assert.Equal(MapLineRunRole.OwnPiecesOnly, GhostTrajectoryPolylineRenderer.ResolveLineRunRole(overlap, 1, Run(both, "a"), 100.1));
        }

        [Fact]
        public void IsOwnRunMember_TheRunsRecordingOrItsChain()
        {
            Recording a = Rec("a", 0, 1, "x"), b = Rec("b", 1, 2, "x"), c = Rec("c", 2, 3, "y"), d = Rec("d", 3, 4), e = Rec("e", 4, 5);
            Assert.True(GhostTrajectoryPolylineRenderer.IsOwnRunMember(b, a));
            Assert.False(GhostTrajectoryPolylineRenderer.IsOwnRunMember(c, a));
            Assert.True(GhostTrajectoryPolylineRenderer.IsOwnRunMember(d, d));
            Assert.False(GhostTrajectoryPolylineRenderer.IsOwnRunMember(e, d));
        }

        // ---------------------------------------------------------------- 3.8, the coast in space

        // The stored conics around the EVA (rows of 67c0f4ef and 3bbe3729).
        private static OrbitSegment DunaConic(double start, double end, double sma, double ecc = 0.78300346)
            => MapLineFixtures.Conic(start, end, sma, ecc, "Duna", 0.501971, 65.97308);

        private static MapLineGroup DunaGroup(double smaAfter)
            => MapLineFixtures.Groups(MapLineFixtures.Line(MapLineFixtures.Sec(ProfilePhaseKind.Transfer,
                111843262.3, IkeUT, "Duna", conics: new[]
                {
                    DunaConic(111893999.2, 111911166.8, 1948158.3770), DunaConic(111911218.2, IkeUT, smaAfter),
                }))).Single();

        private static GhostTrajectoryPolylineRenderer.ForwardRunWindow Window(MapLineGroup group)
            => new GhostTrajectoryPolylineRenderer.ForwardRunWindow { Draw = true, Group = group };

        // catches: the EVA's stretch drawn glued to the turning planet (a hook off the orbit), and
        // the one-orbit rule reaching a burn or a stretch with an orbit on one side only, or the
        // decision reaching one its own recording's conics place or a replay with no group (a loop).
        [Fact]
        public void DecideLegInSpace_ACoastOnOneOrbitOnly()
        {
            var none = new List<OrbitSegment>();
            bool InSpace(MapLineGroup g, string body, double start, double end, List<OrbitSegment> own = null)
                => GhostTrajectoryPolylineRenderer.DecideLegInSpace(Window(g), own ?? none, body, start, end);

            MapLineGroup coast = DunaGroup(1948158.3766);
            Assert.Equal(2, coast.Conics.Count);
            Assert.True(InSpace(coast, "Duna", 111911167.0, 111911191.4)); // before the EVA
            Assert.True(InSpace(coast, "Duna", 111911191.5, 111911209.4)); // during it
            Assert.True(InSpace(coast, "Duna", 111911209.5, 111911215.6)); // after the boarding
            Assert.False(InSpace(coast, "Ike", 111911191.5, 111911209.4));
            Assert.False(MapLineGroups.IsCoastOnOneOrbit(coast, "Duna", 111843300, 111843400)); // no orbit before it
            Assert.False(InSpace(coast, "Duna", 111911200, 111911300)); // the orbit after starts inside it
            Assert.False(InSpace(coast, "Duna", 111911191.5, 111911209.4, coast.Conics.ToList()));
            Assert.False(InSpace(null, "Duna", 111911191.5, 111911209.4));
            Assert.False(MapLineGroups.IsCoastOnOneOrbit(DunaGroup(1990000.0), "Duna", 111911191.5, 111911209.4)); // a burn
        }

        // catches (todo MAP-HEAD-LEG-END-BEFORE-ORBIT): a climb or a burn drawn glued to the turning
        // planet although the group draws an orbit after it, and the rule reaching a stretch with no
        // orbit ahead (a landing), one its recording's conics place, or a replay with no group.
        [Fact]
        public void DecideLegInSpace_AStretchThatLeadsIntoAnOrbit()
        {
            var none = new List<OrbitSegment>();
            bool InSpace(MapLineGroup g, string body, double start, double end, List<OrbitSegment> own = null)
                => GhostTrajectoryPolylineRenderer.DecideLegInSpace(Window(g), own ?? none, body, start, end);

            MapLineGroup group = DunaGroup(1990000.0);
            Assert.True(InSpace(group, "Duna", 111843300, 111893990)); // no orbit before it, one after
            Assert.True(InSpace(group, "Duna", 111843300, 111870000)); // a further stretch lies between
            Assert.True(InSpace(group, "Duna", 111870000, 111893999.0));
            Assert.True(InSpace(group, "Duna", 111911191.5, 111911209.4)); // a burn between two orbits
            Assert.False(InSpace(group, "Duna", IkeUT, IkeUT + 300)); // the mirror: an orbit before it only
            Assert.False(InSpace(group, "Duna", 111893000, 111900000)); // the orbit starts inside it
            Assert.False(InSpace(group, "Duna", 111843000, 111843262.3)); // flown before the group
            Assert.False(InSpace(group, "Ike", 111843300, 111893990));
            Assert.False(InSpace(group, "Duna", 111911191.5, 111911209.4, group.Conics.ToList()));
            Assert.False(InSpace(null, "Duna", 111843300, 111893990));
        }

        // catches: a sample turned the wrong way, or not to its own instant: the stretch must pass
        // through the icon at the head and lie on the straight path the ship flew.
        [Fact]
        public void LegPointSpin_PutsEverySampleWhereItWasInSpace()
        {
            const double head = 111911200.0, radius = 3.44e6;
            double Turn(double ut) => 360.0 * ut / DunaPeriod;
            // The ship moves 0.1 degree in space over the 18 s, eastward, slower than the ground.
            double InertialDeg(double ut) => Turn(head) + 0.1 * (ut - head) / 18.0;
            var uts = new[] { EvaUT, head, 111911205.0, 111911209.46 };
            var leg = new GhostTrajectoryPolylineRenderer.LegPolyline
            {
                recordedUTs = uts, startUT = uts[0], endUT = uts[3], lats = new double[4], alts = new double[4],
                lons = uts.Select(ut => InertialDeg(ut) - Turn(ut)).ToArray(),
            };
            double worst = 0, worstGlued = 0;
            for (int i = 0; i < uts.Length; i++)
            {
                double spin = GhostTrajectoryPolylineRenderer.LegPointSpinSeconds(leg, i, 0.0, head);
                double drawn = GhostTrajectoryPolylineRenderer.SeamTurnedLongitude(leg.lons[i], spin, DunaPeriod) + Turn(head);
                double metres = radius * Math.PI / 180.0;
                worst = Math.Max(worst, Math.Abs(drawn - InertialDeg(uts[i])) * metres);
                worstGlued = Math.Max(worstGlued, Math.Abs(leg.lons[i] + Turn(head) - InertialDeg(uts[i])) * metres);
            }
            Assert.True(worst < 1.0, "off the path by " + worst + " m");
            Assert.True(worstGlued > 2500.0, "the glued draw was " + worstGlued + " m off");
            Assert.Equal(0.0, GhostTrajectoryPolylineRenderer.LegPointSpinSeconds(leg, 1, 0.0, head));
            // Every other leg keeps its one seam turn.
            Assert.Equal(12.5, GhostTrajectoryPolylineRenderer.LegPointSpinSeconds(leg, 3, 12.5, double.NaN));
        }
    }
}
