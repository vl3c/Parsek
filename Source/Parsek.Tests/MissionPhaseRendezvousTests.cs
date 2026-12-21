using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Rendezvous read back from the dock (design-mission-profile.md 4.5): the walk over
    /// the maneuvers of the orbit a dock ends while the coast before each one reaches the
    /// partner's orbit, the partner's arrival bound and the first-rule fallbacks; and the
    /// maneuver leftovers of step 1 (the dock lookup reads the maneuver's side, an anchor
    /// inside a firing, inner firings and the orbit-unknown gap).
    /// </summary>
    [Collection("Sequential")]
    public class MissionPhaseRendezvousTests : IDisposable
    {
        // Stock Kerbin: radius 600 km. The ship waits at about 90 km, the station holds 300 km.
        private const double WaitSma = 690000, WaitEcc = 0.005;
        private const double StationSma = 900000, StationEcc = 0.001;
        private const double RaiseSma = 795000, RaiseEcc = 0.13;
        private const double DockUT = 5300;

        public MissionPhaseRendezvousTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static string Kinds(PhasePlan plan) => string.Join(",", plan.Phases.Select(p => p.Kind.ToString()));

        private static List<ProfileEvent> SpaceBurns(PhasePlan plan)
            => MissionProfileBuilder.AllEvents(plan.Phases)
                .Where(e => e.Kind == ProfileEventKind.Burn && !e.FloorBurn).ToList();

        private static string BurnKinds(PhasePlan plan) => string.Join(",", SpaceBurns(plan).Select(b => b.BurnKind.ToString()));

        private static ProfilePiece Fire(ProfilePiece p, double t, double seconds, double alt = 90000)
            => p.Sec(SegmentEnvironment.ExoPropulsive, t, t + seconds, "Kerbin", alt, alt).Engine(t - 1, t + seconds - 1);

        // An unrelated orbit change at 1000 (680 -> 690 km sma), the burn up to the station at
        // 3000 (Ap at the station), the arrival at 5000, the dock at 5300.
        private static Recording Chaser(bool unknownCoastBeforeArrival = false)
        {
            ProfilePiece p = new ProfilePiece("chaser").Cp(0, 1000, "Kerbin", 680000, 0.005);
            p = Fire(p, 1000, 10).Cp(1010, 3000, "Kerbin", WaitSma, WaitEcc);
            p = Fire(p, 3000, 10);
            p = unknownCoastBeforeArrival
                ? p.Sec(SegmentEnvironment.ExoBallistic, 3010, 5000, "Kerbin", 95000, 290000)
                : p.Cp(3010, 5000, "Kerbin", RaiseSma, RaiseEcc);
            p = Fire(p, 5000, 10, 298000).Cp(5010, DockUT, "Kerbin", StationSma - 1000, StationEcc);
            return p.Ends(TerminalState.Docked).Build();
        }

        private static Recording Station(double from, bool orbitStored = true)
        {
            ProfilePiece p = new ProfilePiece("station", "Station");
            p = orbitStored
                ? p.Cp(from, DockUT, "Kerbin", StationSma, StationEcc)
                : p.Sec(SegmentEnvironment.ExoBallistic, from, DockUT, "Kerbin", 250000, 320000);
            return p.Ends(TerminalState.Docked).Build();
        }

        private static PhasePlan AnalyzeDock(Recording chaser, params Recording[] partner)
        {
            var dock = new ProfileAnchorInput
            {
                Kind = ProfileEventKind.Docking, UT = DockUT, RefName = "Station", OwnShipAbsorbed = true,
                PartnerPieces = partner.Length == 0 ? null : partner.ToList(),
            };
            return MissionPhaseAnalyzerTests.Analyze(new List<ProfileAnchorInput> { dock }, chaser);
        }

        // catches (4.5, read back from the dock): a phasing wait in a lower orbit that does not
        // touch the station's folded into the Rendezvous; the Rendezvous opens at the burn up
        // to the station and the earlier unrelated burn stays an orbit change.
        [Fact]
        public void PhasingWaitBelowTheStation_RendezvousOpensAtTheBurnUp()
        {
            PhasePlan plan = AnalyzeDock(Chaser(), Station(0));
            Assert.True(BurnKinds(plan) == "OrbitChange,Phasing,Approach", MissionPhaseAnalyzerTests.Trace(plan));
            Assert.Equal("Orbit,Rendezvous,Docked", Kinds(plan));
            Assert.Equal(2999, plan.Phases[1].StartUT, 3);
            Assert.Contains(":walk:", plan.RendezvousReads.Single());
        }

        // catches (4.5, the first rule): with no partner line known the Rendezvous still opens
        // at the first maneuver of the orbit the dock ends.
        [Fact]
        public void NoPartnerLine_FirstManeuverOfTheOrbitOpensTheRendezvous()
        {
            PhasePlan plan = AnalyzeDock(Chaser());
            Assert.Equal("Phasing,Phasing,Approach", BurnKinds(plan));
            Assert.Equal(999, plan.Phases[1].StartUT, 3);
        }

        // catches (4.5: never before the partner exists in the SOI): maneuvers before the
        // station's line starts are orbit changes; the Rendezvous opens at the first one after.
        [Fact]
        public void PartnerArrivesLater_RendezvousNeverBeforeIt()
        {
            PhasePlan plan = AnalyzeDock(Chaser(), Station(4000));
            Assert.Equal("OrbitChange,OrbitChange,Approach", BurnKinds(plan));
            Assert.Equal(4999, plan.Phases[1].StartUT, 3);
        }

        // catches (4.5: "the partner came to us"): no burn after the partner arrives, so no
        // Rendezvous, only the docking.
        [Fact]
        public void PartnerCameToUs_NoRendezvous()
        {
            PhasePlan plan = AnalyzeDock(Chaser(), Station(5100));
            Assert.Equal("OrbitChange,OrbitChange,OrbitChange", BurnKinds(plan));
            Assert.DoesNotContain(plan.Phases, p => p.Kind == ProfilePhaseKind.Rendezvous);
            Assert.Equal(ProfilePhaseKind.Docked, plan.Phases.Last().Kind);
        }

        // catches (4.5: an unknown coast in the walk keeps the first rule).
        [Fact]
        public void UnknownCoastInTheWalk_FirstRuleStands()
        {
            PhasePlan plan = AnalyzeDock(Chaser(unknownCoastBeforeArrival: true), Station(0));
            Assert.Equal(999, plan.Phases.Single(p => p.Kind == ProfilePhaseKind.Rendezvous).StartUT, 3);
            Assert.Contains("fallback-unknown-coast", plan.RendezvousReads.Single());
        }

        // catches (4.5: no orbit for the partner keeps the first rule).
        [Fact]
        public void PartnerWithNoStoredOrbit_FirstRuleStands()
        {
            PhasePlan plan = AnalyzeDock(Chaser(), Station(0, orbitStored: false));
            Assert.Equal(999, plan.Phases.Single(p => p.Kind == ProfilePhaseKind.Rendezvous).StartUT, 3);
            Assert.Contains("fallback-no-partner-orbit", plan.RendezvousReads.Single());
        }

        // catches: the station read only while its own line covers the time; between its
        // pieces it sits in the orbit its last piece ended in (a station recorded once and
        // docked to much later).
        [Fact]
        public void PartnerBetweenItsPieces_ReadsTheTerminalOrbit()
        {
            Recording early = new ProfilePiece("stationEarly", "Station").Cp(0, 500, "Kerbin", StationSma, StationEcc)
                .Ends(TerminalState.Orbiting, "Kerbin", StationSma, StationEcc, 500).Build();
            Recording late = new ProfilePiece("stationLate", "Station")
                .Sec(SegmentEnvironment.ExoBallistic, 5200, DockUT, "Kerbin", 298000, 300000)
                .Ends(TerminalState.Docked).Build();
            PhasePlan plan = AnalyzeDock(Chaser(), early, late);
            Assert.Equal("OrbitChange,Phasing,Approach", BurnKinds(plan));
            Assert.Equal(2999, plan.Phases[1].StartUT, 3);

            // A hyperbolic terminal orbit stamped Orbiting is the stale stamp: no orbit.
            early.TerminalOrbitSemiMajorAxis = -StationSma;
            early.TerminalOrbitEccentricity = 1.2;
            Assert.Contains("fallback-no-partner-orbit", AnalyzeDock(Chaser(), early, late).RendezvousReads.Single());
        }

        // ------------------------------------------------------------------ step 1 leftovers

        // catches (step 1 review): the dock lookup read a later maneuver's inner firing's own
        // orbit after (an escape for a moment between its two firings) as the orbit left, and
        // lost the dock ahead of the earlier phasing burn.
        [Fact]
        public void DockLookup_ReadsTheManeuversOrbitAfter_NotAnInnerFiring()
        {
            ProfilePiece p = new ProfilePiece("inner").Cp(0, 500, "Kerbin", 880000, 0.01);
            p = Fire(p, 500, 10, 290000).Cp(510, 1000, "Kerbin", StationSma, StationEcc);
            p = Fire(p, 1000, 10, 300000).Cp(1010, 1060, "Kerbin", -2000000, 1.4);
            p = Fire(p, 1060, 10, 300000).Cp(1070, 1500, "Kerbin", StationSma, StationEcc);
            var dock = new ProfileAnchorInput { Kind = ProfileEventKind.Docking, UT = 1500, RefName = "Station", OwnShipAbsorbed = true };
            PhasePlan plan = MissionPhaseAnalyzerTests.Analyze(new List<ProfileAnchorInput> { dock },
                p.Ends(TerminalState.Docked).Build());
            Assert.Equal(1, plan.Maneuvers);
            Assert.Equal("Phasing,Approach", BurnKinds(plan));
        }

        // catches (step 1 review): an undock strictly inside a firing broke the maneuver; only
        // one between two firings does.
        [Theory]
        [InlineData(1005, 1)]
        [InlineData(1065, 1)]
        [InlineData(1035, 0)]
        public void AnchorInsideAFiring_DoesNotBreakTheManeuver(double undockUT, int maneuvers)
        {
            ProfilePiece p = new ProfilePiece("undock").Cp(0, 1000, "Kerbin", 680000, 0.005);
            p = Fire(p, 1000, 10).Sec(SegmentEnvironment.ExoBallistic, 1010, 1060, "Kerbin", 90000, 95000);
            p = Fire(p, 1060, 10).Cp(1070, 2000, "Kerbin", 700000, 0.01);
            var undock = new ProfileAnchorInput { Kind = ProfileEventKind.Undocking, UT = undockUT, RefName = "Station" };
            PhasePlan plan = MissionPhaseAnalyzerTests.Analyze(new List<ProfileAnchorInput> { undock },
                p.Ends(TerminalState.Orbiting, "Kerbin", 700000, 0.01, 2000).Build());
            Assert.Equal(maneuvers, plan.Maneuvers);
        }

        // catches (step 1 review): the first firing of a named maneuver, whose own orbit after
        // is a hand-flown coast inside the maneuver, counted as an orbit-unknown gap.
        [Fact]
        public void InnerFiringOfANamedManeuver_AddsNoOrbitUnknownGap()
        {
            ProfilePiece p = new ProfilePiece("gap").Cp(0, 1000, "Kerbin", 680000, 0.005);
            p = Fire(p, 1000, 10).Sec(SegmentEnvironment.ExoBallistic, 1010, 1060, "Kerbin", 90000, 95000);
            p = Fire(p, 1060, 10).Cp(1070, 2000, "Kerbin", 700000, 0.01);
            PhasePlan plan = MissionPhaseAnalyzerTests.Analyze(p.Ends(TerminalState.Orbiting, "Kerbin", 700000, 0.01, 2000).Build());
            List<ProfileEvent> burns = SpaceBurns(plan);
            Assert.Equal("OrbitChange,OrbitChange", BurnKinds(plan));
            Assert.True(burns[0].InnerFiring);
            Assert.False(burns[1].InnerFiring);
            Assert.False(burns[0].After.IsKnown);
            Assert.Equal(0, plan.OrbitUnknown);
            Assert.DoesNotContain(plan.Gaps, g => g.Reason == MissionPhaseAnalyzer.GapOrbitUnknown);
        }
    }
}
