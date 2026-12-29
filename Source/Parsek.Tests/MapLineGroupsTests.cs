using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Shared builders for the map group cells: a Profile line written out section by section
    /// (docs/dev/design-map-lines-by-section.md 2.3), so each group rule of 2.4 is driven by
    /// exactly the facts it reads.
    /// </summary>
    internal static class MapLineFixtures
    {
        internal static ProfileOrbit InOrbit(string body = "Kerbin", ProfileEvidenceTier tier = ProfileEvidenceTier.Stored)
            => new ProfileOrbit
            {
                Tier = tier, Body = body, HasElements = tier == ProfileEvidenceTier.Stored,
                HasMeasured = tier == ProfileEvidenceTier.Measured,
                Energy = ProfileOrbitEnergy.Bound, Periapsis = ProfilePeriapsis.Clear,
                HeldAltitude = double.NaN,
            };

        internal static ProfileOrbit Falling(string body = "Kerbin")
            => new ProfileOrbit
            {
                Tier = ProfileEvidenceTier.Stored, Body = body, HasElements = true,
                Energy = ProfileOrbitEnergy.Bound, Periapsis = ProfilePeriapsis.InAir, HeldAltitude = double.NaN,
            };

        internal static ProfileOrbit Leaving(string body = "Kerbin")
            => new ProfileOrbit
            {
                Tier = ProfileEvidenceTier.Stored, Body = body, HasElements = true,
                Energy = ProfileOrbitEnergy.Escaping, Periapsis = ProfilePeriapsis.Clear, HeldAltitude = double.NaN,
            };

        /// <summary>A held altitude: the Profile says in orbit, with no shape to draw.</summary>
        internal static ProfileOrbit Held(string body = "Kerbin")
            => new ProfileOrbit
            {
                Tier = ProfileEvidenceTier.Inferred, Body = body,
                Energy = ProfileOrbitEnergy.Bound, Periapsis = ProfilePeriapsis.Clear, HeldAltitude = 80000,
            };

        internal static RecordingAirPass Pass(double entry, double exit) => new RecordingAirPass(entry, exit);

        internal static ProfileManeuverSpan Man(ProfileBurnKind kind, double start, double end, int burns = 1,
            string body = "Kerbin", ProfileOrbit before = default(ProfileOrbit), ProfileOrbit after = default(ProfileOrbit))
            => new ProfileManeuverSpan
            {
                BurnKind = kind, FirstBurnStartUT = start, LastBurnEndUT = end, Burns = burns, Body = body,
                Before = before, After = after,
            };

        internal static OrbitSegment Conic(double start, double end, double sma, double ecc = 0.001,
            string body = "Kerbin", double inc = 0, double argPe = 0)
            => new OrbitSegment
            {
                startUT = start, endUT = end, bodyName = body, semiMajorAxis = sma, eccentricity = ecc,
                inclination = inc, argumentOfPeriapsis = argPe, epoch = start,
            };

        internal static RecordingSection Sec(ProfilePhaseKind kind, double start, double end, string body = "Kerbin",
            IEnumerable<ProfileManeuverSpan> maneuvers = null, IEnumerable<RecordingSoiChange> soi = null,
            IEnumerable<OrbitSegment> conics = null, string unclassified = null,
            ProfileOrbit first = default(ProfileOrbit), IEnumerable<RecordingAirPass> passes = null,
            ProfileOrbit last = default(ProfileOrbit))
            => new RecordingSection
            {
                LineId = "line", Kind = kind, StartUT = start, EndUT = end, Body = body,
                Label = kind.ToString(),
                Maneuvers = maneuvers?.ToList() ?? new List<ProfileManeuverSpan>(),
                SoiChanges = soi?.ToList() ?? new List<RecordingSoiChange>(),
                Conics = conics?.ToList() ?? new List<OrbitSegment>(),
                UnclassifiedReason = unclassified,
                FirstOrbit = first,
                LastOrbit = last,
                AirPasses = passes?.ToList() ?? new List<RecordingAirPass>(),
            };

        internal static RecordingSectionLine Line(params RecordingSection[] sections)
        {
            for (int i = 0; i < sections.Length; i++) sections[i].Index = i;
            return new RecordingSectionLine
            {
                LineId = "line",
                Sections = sections,
                LineStartUT = sections.Length > 0 ? sections[0].StartUT : double.NaN,
                LineEndUT = sections.Length > 0 ? sections[sections.Length - 1].EndUT : double.NaN,
            };
        }

        internal static MapLineGroup[] Groups(RecordingSectionLine line)
        {
            MapLineGroup[] groups = MapLineGroups.Build(line, RecordingOptimizer.StockBodyFacts, out string why);
            Assert.True(why == null, "fallback: " + why);
            AssertTiles(line, groups);
            return groups;
        }

        /// <summary>Groups are sorted, half-open, with no gap and no overlap, from the first
        /// section's start to the last section's end.</summary>
        internal static void AssertTiles(RecordingSectionLine line, IReadOnlyList<MapLineGroup> groups)
        {
            Assert.NotEmpty(groups);
            Assert.Equal(line.Sections[0].StartUT, groups[0].StartUT, 9);
            Assert.Equal(line.Sections[line.Sections.Count - 1].EndUT, groups[groups.Count - 1].EndUT, 9);
            for (int i = 0; i < groups.Count; i++)
            {
                Assert.Equal(i, groups[i].Index);
                Assert.True(groups[i].EndUT > groups[i].StartUT, "empty group " + groups[i]);
                Assert.Equal(i == groups.Count - 1, groups[i].IsLast);
                if (i > 0) Assert.Equal(groups[i - 1].EndUT, groups[i].StartUT);
            }
        }

        internal static string Shape(IEnumerable<MapLineGroup> groups)
            => string.Join(" | ", groups.Select(g => g.ToString()));
    }

    /// <summary>
    /// The map's group builder and lookup (docs/dev/design-map-lines-by-section.md 2.4, 7.2):
    /// one cell per group rule over a line written out section by section.
    /// </summary>
    public class MapLineGroupsTests
    {
        private static RecordingSection Sec(ProfilePhaseKind kind, double start, double end, string body = "Kerbin",
            IEnumerable<ProfileManeuverSpan> maneuvers = null, IEnumerable<RecordingSoiChange> soi = null,
            IEnumerable<OrbitSegment> conics = null, string unclassified = null, ProfileOrbit first = default(ProfileOrbit))
            => MapLineFixtures.Sec(kind, start, end, body, maneuvers, soi, conics, unclassified, first);

        private static ProfileManeuverSpan Man(ProfileBurnKind kind, double start, double end, int burns = 1,
            string body = "Kerbin", ProfileOrbit before = default(ProfileOrbit), ProfileOrbit after = default(ProfileOrbit))
            => MapLineFixtures.Man(kind, start, end, burns, body, before, after);

        private static MapLineGroup[] Groups(params RecordingSection[] sections)
            => MapLineFixtures.Groups(MapLineFixtures.Line(sections));

        // ------------------------------------------------------------------ G1 / G1b

        // catches (G1): the ascent and the circularization drawn as two groups, or the launch
        // group closing at the circularization burn's start instead of its end.
        [Fact]
        public void Build_LaunchToOrbit_IsOneGroupToTheCircularizationEnd()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Ascent, 0, 200),
                Sec(ProfilePhaseKind.Circularization, 200, 300,
                    maneuvers: new[] { Man(ProfileBurnKind.Circularization, 270, 300, after: MapLineFixtures.InOrbit()) }),
                Sec(ProfilePhaseKind.Orbit, 300, 2000, first: MapLineFixtures.InOrbit()));
            Assert.Equal(2, g.Length);
            Assert.Equal(MapGroupRule.Launch, g[0].Rule);
            Assert.Equal(0, g[0].StartUT);
            Assert.Equal(300, g[0].EndUT);
            Assert.Equal("start", g[0].OpenedBy.ToString());
            Assert.Equal("maneuver:Circularization", g[0].ClosedBy.ToString());
            Assert.Equal(MapGroupRule.Orbit, g[1].Rule);
            Assert.Equal("maneuver:Circularization", g[1].OpenedBy.ToString());
            Assert.True(g[1].HasStayElements);
            Assert.Same(g[1].ArrivedBy, g[0].ClosingManeuver);
        }

        // catches (G1b): the launch group closing at the Profile's Transfer edge (the injection's
        // last burn's end) instead of the injection's first burn's start.
        [Fact]
        public void Build_Injection_LaunchGroupClosesAtTheInjectionFirstBurnStart()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Ascent, 0, 200),
                Sec(ProfilePhaseKind.Injection, 200, 400,
                    maneuvers: new[] { Man(ProfileBurnKind.Injection, 250, 400, burns: 2) }),
                Sec(ProfilePhaseKind.Transfer, 400, 5000, soi: new[] { new RecordingSoiChange(4000, "Kerbin", "Mun") }));
            Assert.True(g.Length == 3, MapLineFixtures.Shape(g));
            Assert.Equal(MapGroupRule.Launch, g[0].Rule);
            Assert.Equal(250, g[0].EndUT);
            Assert.Equal("maneuver:Injection", g[0].ClosedBy.ToString());
            Assert.Equal(MapGroupRule.Transfer, g[1].Rule);
            Assert.Equal(250, g[1].StartUT);
            Assert.Equal(4000, g[1].EndUT);
            Assert.Equal("maneuver:Injection", g[1].OpenedBy.ToString());
            Assert.Equal("Mun", g[2].Body);
        }

        // catches (G1b with no Transfer after it): the injection's burn left in the launch
        // group, or the tail lost from the tiling.
        [Fact]
        public void Build_InjectionWithNoTransferAfter_BurnIsItsOwnLegGroup()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Ascent, 0, 200),
                Sec(ProfilePhaseKind.Injection, 200, 400, maneuvers: new[] { Man(ProfileBurnKind.Injection, 250, 400) }),
                Sec(ProfilePhaseKind.Unclassified, 400, 600, unclassified: MissionPhaseAnalyzer.ReasonOrbitUnknown));
            Assert.True(g.Length == 3, MapLineFixtures.Shape(g));
            Assert.Equal(250, g[0].EndUT);
            Assert.Equal(MapGroupRule.Transfer, g[1].Rule);
            Assert.Equal(400, g[1].EndUT);
            Assert.Equal(MapGroupRule.Other, g[2].Rule);
        }

        // ------------------------------------------------------------------ G2 / G2b

        // catches (G2, R4): an orbit change cutting at its first burn's start (the burn would
        // be the next group's) or not cutting at all.
        [Fact]
        public void Build_OrbitWithOrbitChange_CutsAtTheLastBurnEnd()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Orbit, 0, 10000, first: MapLineFixtures.InOrbit(),
                    maneuvers: new[] { Man(ProfileBurnKind.PlaneChange, 3000, 3040, after: MapLineFixtures.InOrbit()) }));
            Assert.True(g.Length == 2, MapLineFixtures.Shape(g));
            Assert.Equal(3040, g[0].EndUT);
            Assert.Equal("maneuver:PlaneChange", g[0].ClosedBy.ToString());
            Assert.NotNull(g[0].ClosingManeuver);
            Assert.Equal(3000, g[0].ClosingManeuver.FirstBurnStartUT);
            Assert.Single(g[0].Maneuvers);
            Assert.True(g[1].HasStayElements);
        }

        // catches (G2): the Profile's Rendezvous edge (the phasing burn's START) taken as a cut.
        [Fact]
        public void Build_OrbitToRendezvousEdge_IsNotACut()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Orbit, 0, 5000, first: MapLineFixtures.InOrbit()),
                Sec(ProfilePhaseKind.Rendezvous, 5000, 8000, first: MapLineFixtures.InOrbit(),
                    maneuvers: new[] { Man(ProfileBurnKind.Phasing, 5000, 5010, after: MapLineFixtures.InOrbit()) }));
            Assert.True(g.Length == 2, MapLineFixtures.Shape(g));
            Assert.Equal(5010, g[0].EndUT);
            Assert.DoesNotContain(g, x => Math.Abs(x.StartUT - 5000) < 1e-9);
        }

        // catches (G2): phasing or approach not read as orbit changes (no cut), or an approach
        // of three burns cut at each burn instead of at the maneuver's end.
        [Fact]
        public void Build_PhasingAndApproach_CutAtTheirEnds()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Orbit, 0, 5000, first: MapLineFixtures.InOrbit()),
                Sec(ProfilePhaseKind.Rendezvous, 5000, 8000,
                    maneuvers: new[]
                    {
                        Man(ProfileBurnKind.Phasing, 5000, 5010),
                        Man(ProfileBurnKind.Approach, 7000, 7100, burns: 3),
                    }),
                Sec(ProfilePhaseKind.Docked, 8000, 8100),
                Sec(ProfilePhaseKind.Orbit, 8100, 9000));
            Assert.True(g.Length == 5, MapLineFixtures.Shape(g));
            Assert.Equal(new double[] { 0, 5010, 7100, 8000, 8100 }, g.Select(x => x.StartUT).ToArray());
            Assert.Equal("maneuver:Approach", g[1].ClosedBy.ToString());
            Assert.Equal(MapGroupRule.Docked, g[3].Rule);
        }

        // catches (G7): the dock or the undock edge moved, or the docked span merged into an orbit.
        [Fact]
        public void Build_Docked_KeepsTheDockEdges()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Rendezvous, 0, 8000, maneuvers: new[] { Man(ProfileBurnKind.Approach, 7000, 7100) }),
                Sec(ProfilePhaseKind.Docked, 8000, 9000),
                Sec(ProfilePhaseKind.Orbit, 9000, 9500));
            MapLineGroup docked = g.Single(x => x.Rule == MapGroupRule.Docked);
            Assert.Equal(8000, docked.StartUT);
            Assert.Equal(9000, docked.EndUT);
            Assert.Equal("section:Docked", docked.OpenedBy.ToString());
            Assert.Equal("section:Orbit", docked.ClosedBy.ToString());
            Assert.Equal("section:Docked", g[docked.Index - 1].ClosedBy.ToString());
        }

        // catches (G7, S11-G1): a docked stay in orbit drawn only up to the undock instead of as
        // its whole ellipse, or a tug's orbit change while docked cutting nothing.
        [Fact]
        public void Build_DockedInOrbit_IsAStayWithItsFullEllipse()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Orbit, 0, 1000, first: MapLineFixtures.InOrbit()),
                Sec(ProfilePhaseKind.Docked, 1000, 9000, first: MapLineFixtures.InOrbit(),
                    maneuvers: new[] { Man(ProfileBurnKind.OrbitChange, 5000, 5040, after: MapLineFixtures.InOrbit()) }),
                Sec(ProfilePhaseKind.Transfer, 9000, 20000));
            Assert.True(g.Length == 4, MapLineFixtures.Shape(g));
            Assert.Equal(new double[] { 0, 1000, 5040, 9000 }, g.Select(x => x.StartUT).ToArray());
            foreach (MapLineGroup docked in new[] { g[1], g[2] })
            {
                Assert.Equal(MapGroupRule.Docked, docked.Rule);
                Assert.True(docked.HasStayElements, docked.ToString());
                Assert.True(MapLineGroups.IsStayConic(docked, 700000, 0.01, 600000, 70000, 84159286));
                Assert.Equal(MapArcClipMode.FullEllipse, MapLineGroups.ResolveArcClip(
                    docked.StartUT, docked.EndUT, docked.StartUT + 1, docked, 1958, false, true).Mode);
            }
            // The path flown to the ground while docked is no ellipse.
            Assert.False(MapLineGroups.IsStayConic(g[1], 500000, 0.4, 600000, 70000, 84159286));
        }

        // catches (G2b): a burnless stay with a new stored conic drawn as one group, or the
        // same orbit stored twice (a recorder fragment) cut.
        [Fact]
        public void Build_StayBurnless_ImplicitCutAtANewConic()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Orbit, 281.16, 2681.16, first: MapLineFixtures.InOrbit(), conics: new[]
                {
                    MapLineFixtures.Conic(281.16, 431.16, 700000),
                    MapLineFixtures.Conic(431.16, 581.16, 700000), // a fragment of the same orbit
                    MapLineFixtures.Conic(581.16, 881.16, 720000, 0.02),
                    MapLineFixtures.Conic(881.16, 1781.16, 8000000, 0.9),
                    MapLineFixtures.Conic(1781.16, 2681.16, 8200000, 0.88),
                }));
            Assert.True(g.Length == 4, MapLineFixtures.Shape(g));
            Assert.Equal(new[] { 281.16, 581.16, 881.16, 1781.16 }, g.Select(x => x.StartUT).ToArray());
            Assert.All(g.Skip(1), x => Assert.Equal("implicit", x.OpenedBy.ToString()));
            Assert.All(g.Skip(1), x => Assert.True(x.HasOpeningConic));
            // The opening conic gives the group its orbit (bound and clear around Kerbin).
            Assert.All(g, x => Assert.True(x.HasStayElements, x.ToString()));
        }

        // catches (G2b, 8.2 A24): a cut where only an element that does not move the orbit
        // moved (the argument of periapsis of a nearly round orbit, the node of a nearly
        // equatorial one), or a few metres of recorder re-seed; and a real burnless change of
        // the orbit read as the same stay. The numbers are the fixtures' (cs-career-mun4,
        // depot-route, interbody-route Duna).
        [Fact]
        public void Build_StayShape_CutsOnlyAShapeChangeOverTheTolerance()
        {
            OrbitSegment Seg(double start, double sma, double ecc, double inc, double lan, double argPe)
                => new OrbitSegment
                {
                    startUT = start, endUT = start + 100, bodyName = "Mun", semiMajorAxis = sma, eccentricity = ecc,
                    inclination = inc, longitudeOfAscendingNode = lan, argumentOfPeriapsis = argPe, epoch = start,
                };
            OrbitSegment round = Seg(0, 428782.0, 5.945e-5, 1.0349, 179.081, 19.377);
            OrbitSegment roundArgPe = Seg(100, 428782.014, 5.912e-5, 1.0349, 179.081, 19.104);
            Assert.False(TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(round, roundArgPe));
            Assert.True(MapLineGroups.IsSameStayShape(round, roundArgPe));
            OrbitSegment equatorial = Seg(0, 700000, 0.01, 0.0001, 10, 40);
            OrbitSegment nodeMoved = Seg(100, 700000, 0.01, 0.0001, 70, -20);
            Assert.True(MapLineGroups.IsSameStayShape(equatorial, nodeMoved));
            OrbitSegment duna = Seg(0, 558257, 0.007744, 0.5242, 72.625, 214.367);
            OrbitSegment dunaChanged = Seg(100, 558062, 0.007749, 0.5275, 72.254, 217.354);
            Assert.False(MapLineGroups.IsSameStayShape(duna, dunaChanged));
            OrbitSegment depot = Seg(0, 808818, 0.007714, 0.1035, 123.954, 102.477);
            OrbitSegment depotReseed = Seg(100, 808816.318, 0.007712, 0.1035, 123.939, 102.620);
            Assert.True(MapLineGroups.IsSameStayShape(depot, depotReseed));
            OrbitSegment dunaFirst = Seg(0, 558265, 0.008159, 0.5217, 73.027, 213.941);
            Assert.False(MapLineGroups.IsSameStayShape(dunaFirst, duna));
            // Each axis alone: only the plane turns by 0.1 deg; only the periapsis turns by 10 deg.
            OrbitSegment plane0 = Seg(0, 700000, 0.01, 0.5, 30, 40), plane1 = Seg(100, 700000, 0.01, 0.6, 30, 40);
            Assert.False(MapLineGroups.IsSameStayShape(plane0, plane1));
            OrbitSegment apse1 = Seg(100, 700000, 0.01, 0.5, 30, 50);
            Assert.False(MapLineGroups.IsSameStayShape(plane0, apse1));
            OrbitSegment otherBody = roundArgPe;
            otherBody.bodyName = "Minmus";
            Assert.False(MapLineGroups.IsSameStayShape(round, otherBody));
            MapLineGroups.StayShapeChangeMeters(round, roundArgPe, out double da, out double de, out double dn);
            Assert.InRange(da, 0.013, 0.015);
            Assert.InRange(de, 0, 1);
            Assert.InRange(dn, 0, 1);

            MapLineGroup[] g = Groups(Sec(ProfilePhaseKind.Orbit, 0, 400, body: "Mun", first: MapLineFixtures.InOrbit("Mun"),
                conics: new[] { round, roundArgPe, Seg(200, 428782, 5.9e-5, 1.0349, 179.081, 300),
                    Seg(300, 558257, 0.007744, 0.5242, 72.625, 214.367) }));
            Assert.True(g.Length == 2, MapLineFixtures.Shape(g));
            Assert.Equal(300, g[1].StartUT);
            Assert.Equal("implicit", g[1].OpenedBy.ToString());
        }

        // catches (dedupe): a maneuver cut a hair before an SOI change at the same instant kept
        // as the edge with the SOI change's body dropped, so the group after it stays on the
        // old body; and an order that depends on the sort's stability.
        [Fact]
        public void Build_ManeuverAndSoiAtOneInstant_KeepTheNewBody()
        {
            foreach (double burnEnd in new[] { 5000 - 5e-7, 5000.0 })
            {
                MapLineGroup[] g = Groups(Sec(ProfilePhaseKind.Orbit, 0, 10000, first: MapLineFixtures.InOrbit(),
                    maneuvers: new[] { Man(ProfileBurnKind.OrbitChange, 4000, burnEnd) },
                    soi: new[] { new RecordingSoiChange(5000, "Kerbin", "Mun") }));
                Assert.True(g.Length == 2, MapLineFixtures.Shape(g));
                Assert.Equal("Kerbin", g[0].Body);
                Assert.Equal("Mun", g[1].Body);
                Assert.Equal("maneuver:OrbitChange", g[1].OpenedBy.ToString());
            }
        }

        // catches (Build's contract): a build with no body facts giving G2b groups that
        // silently have no stay elements; it gives no groups and says why.
        [Fact]
        public void Build_NoBodyFacts_FallsBackWithAReason()
        {
            RecordingSectionLine line = MapLineFixtures.Line(Sec(ProfilePhaseKind.Orbit, 0, 100, first: MapLineFixtures.InOrbit()));
            Assert.Empty(MapLineGroups.Build(line, null, out string why));
            Assert.Equal(MapGroupFallback.NoBodyFacts, why);
            RecordingSectionLine eva = MapLineFixtures.Line(Sec(ProfilePhaseKind.EvaSurface, 0, 100));
            eva.IsEva = true;
            MapLineGroups.Build(eva, null, out why);
            Assert.Equal(MapGroupFallback.Eva, why);
        }

        // catches (G2b next to a maneuver): an implicit cut doubled at an orbit change's end,
        // where the maneuver already cut the stay.
        [Fact]
        public void Build_ImplicitCut_NotAddedWhereAManeuverCut()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Orbit, 0, 6000, first: MapLineFixtures.InOrbit(),
                    maneuvers: new[] { Man(ProfileBurnKind.OrbitChange, 2980, 3000) },
                    conics: new[]
                    {
                        MapLineFixtures.Conic(0, 2980, 700000),
                        MapLineFixtures.Conic(3000, 6000, 900000, 0.1),
                    }));
            Assert.True(g.Length == 2, MapLineFixtures.Shape(g));
            Assert.Equal("maneuver:OrbitChange", g[1].OpenedBy.ToString());
        }

        // catches (2.5, 4.8.3 (iii)): a fall and a burn back to orbit inside one Orbit section
        // drawn as one stay; the falling piece must be its own group, with no stay shape.
        [Fact]
        public void Build_FallAndBurnBack_FallingPieceIsItsOwnOpenGroup()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Orbit, 0, 5000, body: "Mun", first: MapLineFixtures.InOrbit("Mun"),
                    maneuvers: new[]
                    {
                        Man(ProfileBurnKind.OrbitChange, 1000, 1010, body: "Mun",
                            before: MapLineFixtures.InOrbit("Mun"), after: MapLineFixtures.Falling("Mun")),
                        Man(ProfileBurnKind.OrbitChange, 1300, 1310, body: "Mun",
                            before: MapLineFixtures.Falling("Mun"), after: MapLineFixtures.InOrbit("Mun")),
                    }));
            Assert.True(g.Length == 3, MapLineFixtures.Shape(g));
            Assert.Equal(new double[] { 0, 1010, 1310 }, g.Select(x => x.StartUT).ToArray());
            Assert.True(g[0].HasStayElements);
            Assert.Equal(ProfileOrbitKind.Falling, g[1].StartOrbit.Kind);
            Assert.False(g[1].HasStayElements);
            Assert.True(g[2].HasStayElements);
        }

        // catches (R3): a departure inside an orbit run not opening the group at its first burn's start.
        [Fact]
        public void Build_DepartureInsideAnOrbitRun_CutsAtTheFirstBurnStart()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Orbit, 0, 5000, first: MapLineFixtures.InOrbit(),
                    maneuvers: new[] { Man(ProfileBurnKind.Transfer, 4000, 4030) }));
            Assert.True(g.Length == 2, MapLineFixtures.Shape(g));
            Assert.Equal(4000, g[1].StartUT);
            Assert.Equal("maneuver:Transfer", g[0].ClosedBy.ToString());
        }

        // catches: a correction (or an unnamed burn) cutting a stay.
        [Fact]
        public void Build_CorrectionAndUnknownBurns_AreNoCut()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Orbit, 0, 5000, first: MapLineFixtures.InOrbit(),
                    maneuvers: new[] { Man(ProfileBurnKind.Correction, 1000, 1010), Man(ProfileBurnKind.Unknown, 2000, 2010) }));
            Assert.Single(g);
            Assert.Equal(2, g[0].Maneuvers.Count);
        }

        // ------------------------------------------------------------------ G3

        // catches (G3, R7): a transfer drawn across the SOI change as one group, or the group's
        // body not following the change.
        [Fact]
        public void Build_TransferAcrossSoi_OneGroupPerBody()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Transfer, 1870, 21590, soi: new[] { new RecordingSoiChange(16425, "Kerbin", "Mun") },
                    maneuvers: new[]
                    {
                        Man(ProfileBurnKind.Transfer, 1870, 1895),
                        Man(ProfileBurnKind.Correction, 4895, 4915),
                        Man(ProfileBurnKind.Capture, 21568, 21590, body: "Mun", after: MapLineFixtures.InOrbit("Mun")),
                    }),
                Sec(ProfilePhaseKind.Orbit, 21590, 21773, body: "Mun"));
            Assert.True(g.Length == 3, MapLineFixtures.Shape(g));
            Assert.Equal("Kerbin", g[0].Body);
            Assert.Equal(16425, g[0].EndUT);
            Assert.Equal("soi", g[0].ClosedBy.ToString());
            Assert.Equal("Mun", g[1].Body);
            Assert.Equal("maneuver:Capture", g[1].ClosedBy.ToString());
            Assert.Equal(2, g[0].Maneuvers.Count);
            Assert.Equal("maneuver:Capture", g[2].OpenedBy.ToString());
            Assert.Equal(ProfileOrbitKind.InOrbit, g[2].StartOrbit.Kind);
        }

        // catches (G3): a flyby's corrections cutting the leg, or an SOI change missed.
        [Fact]
        public void Build_TransferFlybySubPhase_CutsOnlyAtTheSoiChanges()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Transfer, 0, 30000,
                    soi: new[] { new RecordingSoiChange(10000, "Kerbin", "Mun"), new RecordingSoiChange(18000, "Mun", "Kerbin") },
                    maneuvers: new[] { Man(ProfileBurnKind.Correction, 5000, 5010), Man(ProfileBurnKind.Correction, 12000, 12010, body: "Mun") }));
            Assert.Equal(new[] { "Kerbin", "Mun", "Kerbin" }, g.Select(x => x.Body).ToArray());
            Assert.Equal(new double[] { 0, 10000, 18000 }, g.Select(x => x.StartUT).ToArray());
        }

        // catches: an SOI exit and entry at the same instant (the plan records both) giving a
        // zero-length group.
        [Fact]
        public void Build_SoiExitAndEntryAtOneInstant_IsOneCut()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Transfer, 0, 30000,
                    soi: new[] { new RecordingSoiChange(10000, "Kerbin", "Mun"), new RecordingSoiChange(10000, "Kerbin", "Mun") }));
            Assert.Equal(2, g.Length);
        }

        // ------------------------------------------------------------------ G4 / G4b

        // catches (G4): deorbit, descent and reentry drawn as separate groups.
        [Fact]
        public void Build_DeorbitDescentReentry_IsOneGroup()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Orbit, 0, 1000, first: MapLineFixtures.InOrbit()),
                Sec(ProfilePhaseKind.Deorbit, 1000, 1500, maneuvers: new[] { Man(ProfileBurnKind.Deorbit, 1000, 1020) }),
                Sec(ProfilePhaseKind.Descent, 1500, 1800),
                Sec(ProfilePhaseKind.Reentry, 1800, 2200),
                Sec(ProfilePhaseKind.SurfaceStay, 2200, 2300));
            Assert.True(g.Length == 3, MapLineFixtures.Shape(g));
            Assert.Equal(MapGroupRule.Fall, g[1].Rule);
            Assert.Equal(1000, g[1].StartUT);
            Assert.Equal(2200, g[1].EndUT);
            Assert.Equal("maneuver:Deorbit", g[1].OpenedBy.ToString());
            Assert.Equal(MapGroupRule.SurfaceOrAir, g[2].Rule);
        }

        // catches (G4): a fall already under way not taking a later deorbit section of the same
        // fall (a second deorbit burn while falling); and (G4b) a falling coast taking a deorbit,
        // which only its own reentry or descent joins.
        [Fact]
        public void Build_FallThenSecondDeorbit_IsOneGroup()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Orbit, 0, 1000, first: MapLineFixtures.InOrbit()),
                Sec(ProfilePhaseKind.Deorbit, 1000, 1400, maneuvers: new[] { Man(ProfileBurnKind.Deorbit, 1000, 1020) }),
                Sec(ProfilePhaseKind.Deorbit, 1400, 1800, maneuvers: new[] { Man(ProfileBurnKind.Deorbit, 1400, 1410) }),
                Sec(ProfilePhaseKind.Reentry, 1800, 2200));
            Assert.True(g.Length == 2, MapLineFixtures.Shape(g));
            Assert.Equal(MapGroupRule.Fall, g[1].Rule);
            Assert.Equal(1000, g[1].StartUT);
            Assert.Equal(2200, g[1].EndUT);

            MapLineGroup[] coast = Groups(
                Sec(ProfilePhaseKind.Unclassified, 0, 1000, unclassified: MissionPhaseAnalyzer.ReasonFallingNoAscent),
                Sec(ProfilePhaseKind.Deorbit, 1000, 1400, maneuvers: new[] { Man(ProfileBurnKind.Deorbit, 1000, 1020) }));
            Assert.True(coast.Length == 2, MapLineFixtures.Shape(coast));
            Assert.Equal(1000, coast[1].StartUT);
        }

        // catches (G4b): a falling coast the Profile left Unclassified drawn apart from its own reentry.
        [Fact]
        public void Build_UnclassifiedFallingThenReentry_IsOneFallingGroup()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Unclassified, 0, 2186, unclassified: MissionPhaseAnalyzer.ReasonFallingNoAscent),
                Sec(ProfilePhaseKind.Reentry, 2186, 2348));
            Assert.Single(g);
            Assert.Equal(MapGroupRule.Fall, g[0].Rule);
            Assert.Equal(2348, g[0].EndUT);
        }

        // catches (G4b): a suborbital hop's coast drawn apart from its reentry.
        [Fact]
        public void Build_SuborbitalHopThenReentry_IsOneFallingGroup()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.SuborbitalHop, 32.94, 2186.58),
                Sec(ProfilePhaseKind.Reentry, 2186.58, 2348.55));
            Assert.Single(g);
            Assert.Equal(MapGroupRule.Fall, g[0].Rule);
            Assert.Equal(ProfilePhaseKind.SuborbitalHop, g[0].Phase);
        }

        // catches (G4b scope): a falling coast merged with a fall on another body, or an
        // Unclassified for another reason taken as falling.
        [Fact]
        public void Build_FallingCoast_DoesNotJoinAcrossBodiesOrOtherReasons()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Unclassified, 0, 100, unclassified: MissionPhaseAnalyzer.ReasonOrbitUnknown),
                Sec(ProfilePhaseKind.Reentry, 100, 200));
            Assert.Equal(2, g.Length);
            Assert.Equal(MapGroupRule.Other, g[0].Rule);
            MapLineGroup[] h = Groups(
                Sec(ProfilePhaseKind.SuborbitalHop, 0, 100, body: "Mun"),
                Sec(ProfilePhaseKind.Descent, 100, 200, body: "Kerbin"));
            Assert.Equal(2, h.Length);
        }

        // ------------------------------------------------------------------ G5 / G6 / G8

        // catches (G5): an aerobraking section cut at its passes (it is one open group; Q2 (a)).
        [Fact]
        public void Build_Aerobraking_IsOneOpenGroup()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Orbit, 0, 1000, first: MapLineFixtures.InOrbit()),
                Sec(ProfilePhaseKind.Aerobraking, 1000, 9000,
                    maneuvers: new[] { Man(ProfileBurnKind.PeriapsisLowering, 1000, 1010), Man(ProfileBurnKind.PeriapsisRaise, 8950, 9000) }),
                Sec(ProfilePhaseKind.Orbit, 9000, 12000, first: MapLineFixtures.InOrbit()));
            Assert.True(g.Length == 3, MapLineFixtures.Shape(g));
            Assert.Equal(MapGroupRule.AirPass, g[1].Rule);
            Assert.Equal(1000, g[1].StartUT);
            Assert.Equal(9000, g[1].EndUT);
            Assert.Equal(9000, MapLineGroups.ResolveMapDrawWindow(g[1], 3000, double.NaN, double.NaN).Stop);
        }

        // catches (G6, G8): a surface stay, a flight or an Unclassified merged with a neighbour.
        [Fact]
        public void Build_SurfaceFlightAndOther_AreOneGroupEach()
        {
            MapLineGroup[] g = Groups(
                Sec(ProfilePhaseKind.Flight, 0, 100),
                Sec(ProfilePhaseKind.SurfaceStay, 100, 200),
                Sec(ProfilePhaseKind.Unclassified, 200, 300, unclassified: MissionPhaseAnalyzer.ReasonNoRuleClaimedIt));
            Assert.Equal(new[] { MapGroupRule.SurfaceOrAir, MapGroupRule.SurfaceOrAir, MapGroupRule.Other },
                g.Select(x => x.Rule).ToArray());
        }

        // ------------------------------------------------------------------ G9

        // catches (G9): an EVA line given groups (the Profile's EVA rules group differently).
        [Fact]
        public void Build_Eva_FallsBack()
        {
            RecordingSectionLine line = MapLineFixtures.Line(Sec(ProfilePhaseKind.EvaSurface, 0, 100));
            line.IsEva = true;
            Assert.Empty(MapLineGroups.Build(line, RecordingOptimizer.StockBodyFacts, out string why));
            Assert.Equal(MapGroupFallback.Eva, why);
        }

        // catches (G9): groups drawn from a plan that does not tile, or from sections with a gap.
        [Fact]
        public void Build_TilingProblem_FallsBack()
        {
            RecordingSectionLine line = MapLineFixtures.Line(Sec(ProfilePhaseKind.Orbit, 0, 100));
            line.TilingProblem = "gap at 50";
            Assert.Empty(MapLineGroups.Build(line, RecordingOptimizer.StockBodyFacts, out string why));
            Assert.Equal(MapGroupFallback.Tiling, why);

            RecordingSectionLine gap = MapLineFixtures.Line(Sec(ProfilePhaseKind.Orbit, 0, 100), Sec(ProfilePhaseKind.Orbit, 101, 200));
            Assert.Empty(MapLineGroups.Build(gap, RecordingOptimizer.StockBodyFacts, out why));
            Assert.Equal(MapGroupFallback.Tiling, why);
        }

        // catches (G9): a none answer or a line with no section read as groups.
        [Fact]
        public void Build_NoneSlice_FallsBack()
        {
            Assert.Equal(MapGroupFallback.NonePrefix + RecordingSectionReason.NotOnALine,
                MapLineGroups.SliceFallbackReason(RecordingSectionSlice.None("r", RecordingSectionReason.NotOnALine)));
            Assert.Equal(MapGroupFallback.NotReady, MapLineGroups.SliceFallbackReason(null));
            Assert.Empty(MapLineGroups.Build(MapLineFixtures.Line(), RecordingOptimizer.StockBodyFacts, out string why));
            Assert.Equal(MapGroupFallback.Empty, why);
            Assert.Empty(MapLineGroups.Build(null, RecordingOptimizer.StockBodyFacts, out why));
            Assert.Equal(MapGroupFallback.Empty, why);
        }

        // ------------------------------------------------------------------ determinism

        // catches: groups that depend on anything but the line (a hidden static, an order).
        [Fact]
        public void Build_SameLine_SameGroups()
        {
            Func<RecordingSectionLine> make = () => MapLineFixtures.Line(
                Sec(ProfilePhaseKind.Ascent, 0, 200),
                Sec(ProfilePhaseKind.Circularization, 200, 300, maneuvers: new[] { Man(ProfileBurnKind.Circularization, 270, 300) }),
                Sec(ProfilePhaseKind.Orbit, 300, 9000, maneuvers: new[] { Man(ProfileBurnKind.PlaneChange, 3000, 3040) },
                    conics: new[] { MapLineFixtures.Conic(300, 3000, 700000), MapLineFixtures.Conic(4000, 9000, 700000, 0.2) }),
                Sec(ProfilePhaseKind.Transfer, 9000, 20000, soi: new[] { new RecordingSoiChange(15000, "Kerbin", "Mun") }));
            string a = MapLineFixtures.Shape(MapLineGroups.Build(make(), RecordingOptimizer.StockBodyFacts, out string _));
            string b = MapLineFixtures.Shape(MapLineGroups.Build(make(), RecordingOptimizer.StockBodyFacts, out string _));
            RecordingSectionLine once = make();
            string c = MapLineFixtures.Shape(MapLineGroups.Build(once, RecordingOptimizer.StockBodyFacts, out string _));
            string d = MapLineFixtures.Shape(MapLineGroups.Build(once, RecordingOptimizer.StockBodyFacts, out string _));
            Assert.Equal(a, b);
            Assert.Equal(a, c);
            Assert.Equal(c, d);
        }

        // ------------------------------------------------------------------ Find

        private static MapLineGroup[] ThreeGroups()
            => Groups(
                Sec(ProfilePhaseKind.Flight, 100, 200),
                Sec(ProfilePhaseKind.SurfaceStay, 200, 300),
                Sec(ProfilePhaseKind.Flight, 300, 400));

        // catches (2.4 half-open): a head exactly on an edge read in the group it closes, so
        // the hand-over happens twice.
        [Fact]
        public void Find_HeadOnEdge_IsTheNextGroup()
        {
            MapLineGroup[] g = ThreeGroups();
            Assert.Equal(0, MapLineGroups.Find(g, 100));
            Assert.Equal(0, MapLineGroups.Find(g, 199.999));
            Assert.Equal(1, MapLineGroups.Find(g, 200));
            Assert.Equal(2, MapLineGroups.Find(g, 300));
            Assert.Equal(2, MapLineGroups.Find(g, 399.999));
        }

        // catches (FRM-1): a head before the line's start given its first group.
        [Fact]
        public void Find_BeforeLineStart_IsNone()
        {
            MapLineGroup[] g = ThreeGroups();
            Assert.Equal(-1, MapLineGroups.Find(g, 99.999));
            Assert.Equal(-1, MapLineGroups.Find(g, double.NegativeInfinity));
            Assert.Equal(-1, MapLineGroups.Find(g, double.NaN));
            Assert.Equal(MapGroupFallback.BeforeLine,
                MapLineGroups.FrameFallbackReason(new MapGroupFrameFacts { TreeReady = true }, g, 50, out int idx));
            Assert.Equal(-1, idx);
        }

        // catches (2.4): a "last group" catch at or past the line's end; the fallback names it.
        [Fact]
        public void Find_AtOrPastLineEnd_IsNoneAndFallsBackOutsideLine()
        {
            MapLineGroup[] g = ThreeGroups();
            Assert.Equal(-1, MapLineGroups.Find(g, 400));
            Assert.Equal(-1, MapLineGroups.Find(g, 1e9));
            Assert.Equal(MapGroupFallback.OutsideLine,
                MapLineGroups.FrameFallbackReason(new MapGroupFrameFacts { TreeReady = true }, g, 400, out int idx));
            Assert.Equal(-1, idx);
            Assert.Equal(-1, MapLineGroups.Find(Array.Empty<MapLineGroup>(), 150));
            Assert.Equal(-1, MapLineGroups.Find(null, 150));
        }

        // catches: the binary search drifting on a long line (every head inside, every group).
        [Fact]
        public void Find_EveryHeadOfALongLine_IsItsOwnGroup()
        {
            var secs = new List<RecordingSection>();
            for (int i = 0; i < 37; i++)
                secs.Add(Sec(i % 2 == 0 ? ProfilePhaseKind.Flight : ProfilePhaseKind.SurfaceStay, i * 10, i * 10 + 10));
            MapLineGroup[] g = Groups(secs.ToArray());
            Assert.Equal(37, g.Length);
            for (int i = 0; i < 37; i++)
            {
                Assert.Equal(i, MapLineGroups.Find(g, i * 10));
                Assert.Equal(i, MapLineGroups.Find(g, i * 10 + 5));
                Assert.Equal(i, MapLineGroups.Find(g, i * 10 + 9.999));
            }
        }
    }
}
