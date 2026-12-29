using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Where a Docked phase opens and ends (design-mission-profile.md 4.3, "The two ends of
    /// Docked"): it is a stay, so it ends at the undock or where the joined ships leave the stay,
    /// a dock in a leg is an event of that leg, and the hovers say who flew docked to whom.
    /// </summary>
    [Collection("Sequential")]
    public class MissionPhaseDockTests : IDisposable
    {
        private const double LkoSma = 690000, LkoEcc = 0.01;

        public MissionPhaseDockTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static ProfileAnchorInput Dock(double ut, string name = "Lander")
            => new ProfileAnchorInput { Kind = ProfileEventKind.Docking, UT = ut, RefName = name };

        private static ProfileAnchorInput Undock(double ut, string name = "Lander")
            => new ProfileAnchorInput { Kind = ProfileEventKind.Undocking, UT = ut, RefName = name };

        private static PhasePlan Analyze(ProfilePiece piece, params ProfileAnchorInput[] anchors)
            => MissionPhaseAnalyzerTests.Analyze(anchors.ToList(), piece.Build());

        private static string Kinds(PhasePlan plan) => string.Join(",", plan.Phases.Select(p => p.Kind.ToString()));

        private static void Reads(string kinds, PhasePlan plan)
        {
            Assert.True(kinds == Kinds(plan), MissionPhaseAnalyzerTests.Trace(plan));
            Assert.Null(plan.TilingProblem);
        }

        private static ProfilePhase PhaseWith(PhasePlan plan, ProfileEventKind kind)
            => plan.Phases.Single(p => p.Events.Any(e => e.Kind == kind));

        private static ProfilePiece Fire(ProfilePiece p, double t, double seconds, string body = "Kerbin")
            => p.Sec(SegmentEnvironment.ExoPropulsive, t, t + seconds, body).Engine(t - 1, t + seconds - 1);

        // Low Kerbin orbit, the transfer burn at 2000, the Mun at 7000, captured at 9020.
        private static ProfilePiece ToTheMun()
        {
            ProfilePiece p = Fire(new ProfilePiece("cm").Cp(0, 2000, "Kerbin", LkoSma, LkoEcc), 2000, 20)
                .Cp(2020, 7000, "Kerbin", 6050000, 0.88)
                .Cp(7000, 9000, "Mun", -500000, 1.7);
            return Fire(p, 9000, 20, "Mun").Cp(9020, 20000, "Mun", 250000, 0.02)
                .Ends(TerminalState.Orbiting, "Mun", 250000, 0.02, 20000);
        }

        // catches (S11-G1, Vlad 2026-12-29): the whole trip of a lander and a command ship that
        // docked in Kerbin orbit read as one "Docked".
        [Fact]
        public void DockedInOrbit_ThenFlownToTheMun_DockedEndsAtTheTransferBurn()
        {
            PhasePlan plan = Analyze(ToTheMun(), Dock(500), Undock(15000));
            Reads("Orbit,Docked,Transfer,Orbit", plan);
            Assert.Equal(500, plan.Phases[1].StartUT, 6);
            Assert.Equal(1999, plan.Phases[1].EndUT, 6);
            Assert.Equal("Mun", plan.Phases[2].TargetBody);
            Assert.Equal("Mun", plan.Phases[3].Body);
            // The undock is an event of the Mun orbit, which goes on after it.
            Assert.Same(plan.Phases[3], PhaseWith(plan, ProfileEventKind.Undocking));
            Assert.Equal(20000, plan.Phases[3].EndUT, 6);
        }

        // catches: the legs of a pair that never undocked swallowed up to the line's end.
        [Fact]
        public void NeverUndocked_TheLegsAreStillRead()
            => Reads("Orbit,Docked,Transfer,Orbit", Analyze(ToTheMun(), Dock(500)));

        // catches: a lander that comes back up and docks again in Mun orbit without its Docked, or
        // one that flies home docked without its Return.
        [Fact]
        public void SecondDockAtTheMun_OpensDockedAgain()
        {
            PhasePlan plan = Analyze(ToTheMun(), Dock(500), Undock(12000), Dock(16000), Undock(17000));
            Reads("Orbit,Docked,Transfer,Orbit,Docked,Orbit", plan);
            Assert.Equal(16000, plan.Phases[4].StartUT, 6);
            Assert.Equal(17000, plan.Phases[4].EndUT, 6);
        }

        // catches: a dock on the way to the Mun (a lander taken out of its stage) cutting the
        // transfer in two with a "Docked" that lasts to the undock.
        [Theory]
        [InlineData(4000)] // still around Kerbin
        [InlineData(8000)] // coasting in the Mun's sphere of influence
        public void DockOnTheWay_IsAnEventOfTheTransfer(double dockUT)
        {
            PhasePlan plan = Analyze(ToTheMun(), Dock(dockUT), Undock(15000));
            Reads("Orbit,Transfer,Orbit", plan);
            Assert.Same(plan.Phases[1], PhaseWith(plan, ProfileEventKind.Docking));
        }

        // catches: a tug's small push ending Docked, though the pair stays around Kerbin.
        [Fact]
        public void OrbitChangeWhileDocked_StaysInsideDocked()
        {
            ProfilePiece p = Fire(new ProfilePiece("tug").Cp(0, 1000, "Kerbin", LkoSma, LkoEcc), 1000, 10)
                .Cp(1010, 3000, "Kerbin", 720000, 0.01)
                .Ends(TerminalState.Orbiting, "Kerbin", 720000, 0.01, 3000);
            PhasePlan plan = Analyze(p, Dock(500), Undock(2000));
            Reads("Orbit,Docked,Orbit", plan);
            Assert.Equal(2000, plan.Phases[1].EndUT, 6);
            Assert.Contains(plan.Phases[1].Events, e => e.Kind == ProfileEventKind.Burn && e.BurnKind == ProfileBurnKind.OrbitChange);
        }

        // Two docks round Kerbin with one burn between them at 1000.
        private static ProfilePiece TwoDocks()
            => Fire(new ProfilePiece("two").Cp(0, 1000, "Kerbin", LkoSma, LkoEcc), 1000, 10)
                .Cp(1010, 5000, "Kerbin", 720000, 0.01)
                .Ends(TerminalState.Orbiting, "Kerbin", 720000, 0.01, 5000);

        // catches: joined ships that fly to a third ship without a Rendezvous (a leg, 4.8.3).
        [Fact]
        public void JoinedShipsFlyToAThird_DockedEndsAtTheRendezvous()
        {
            PhasePlan plan = Analyze(TwoDocks(), Dock(500), Dock(3000, "Station"));
            Reads("Orbit,Docked,Rendezvous,Docked", plan);
            Assert.Equal(999, plan.Phases[1].EndUT, 6);
            Assert.Equal("Station", plan.Phases[2].Anchor.RefName);
        }

        // catches: a tug that pushes, undocks and docks again: its push is no way to a dock.
        [Fact]
        public void PushThenUndockThenDock_StaysInsideDocked()
            => Reads("Orbit,Docked,Orbit,Docked", Analyze(TwoDocks(), Dock(500), Undock(2000), Dock(3000)));

        // catches: the way to a second station after an undock left in the orbit, because the
        // Rendezvous of the first dock was still the last one opened.
        [Fact]
        public void SecondStation_HasItsOwnRendezvous()
        {
            ProfilePiece p = Fire(new ProfilePiece("tour").Cp(0, 1000, "Kerbin", LkoSma, LkoEcc), 1000, 10)
                .Cp(1010, 3000, "Kerbin", 720000, 0.01);
            p = Fire(p, 3000, 10).Cp(3010, 6000, "Kerbin", 760000, 0.01)
                .Ends(TerminalState.Orbiting, "Kerbin", 760000, 0.01, 6000);
            PhasePlan plan = Analyze(p, Dock(2000, "A"), Undock(2500, "A"), Dock(5000, "B"), Undock(5500, "B"));
            Reads("Orbit,Rendezvous,Docked,Orbit,Rendezvous,Docked,Orbit", plan);
            Assert.Equal("B", plan.Phases[4].Anchor.RefName);
        }

        // catches: a lander that comes down with its partner still docked read as "Docked" on the way
        // down and on the ground.
        [Fact]
        public void LandedWhileDocked_DescentAndSurfaceAreRead()
        {
            ProfilePiece p = Fire(new ProfilePiece("down").Cp(0, 2000, "Mun", 250000, 0.02), 2000, 20, "Mun")
                .Cp(2020, 3000, "Mun", 200000, 0.3)
                .Sec(SegmentEnvironment.Approach, 3000, 3300, "Mun", 20000, 100)
                .Sec(SegmentEnvironment.SurfaceStationary, 3300, 5000, "Mun", 100, 100)
                .Ends(TerminalState.Landed, "Mun");
            PhasePlan plan = Analyze(p, Dock(500), Undock(4000));
            Reads("Orbit,Docked,Descent,SurfaceStay", plan);
            Assert.Same(plan.Phases[3], PhaseWith(plan, ProfileEventKind.Undocking));
        }

        // catches: a launch that docked on its pad and flew off with its partner, all "Docked".
        [Fact]
        public void DockedOnThePad_DockedEndsAtLiftoff()
        {
            ProfilePiece p = Fire(new ProfilePiece("pad").Launch()
                    .Sec(SegmentEnvironment.SurfaceStationary, 0, 300)
                    .Sec(SegmentEnvironment.Atmospheric, 300, 500, alt0: 70, alt1: 70000)
                    .Cp(500, 700, "Kerbin", 500000, 0.4), 700, 20)
                .Cp(720, 3000, "Kerbin", LkoSma, LkoEcc)
                .Ends(TerminalState.Orbiting, "Kerbin", LkoSma, LkoEcc, 3000);
            PhasePlan plan = Analyze(p, Dock(100));
            Reads("Prelaunch,Docked,Ascent,Circularization,Orbit", plan);
            Assert.Equal(300, plan.Phases[1].EndUT, 6);
        }

        // Kerbin orbit, out to the Sun at 6000, then on the same solar orbit for a tenth of a lap
        // and into Duna's sphere of influence.
        private static ProfilePiece ToDuna()
        {
            ProfilePiece p = Fire(new ProfilePiece("duna").Cp(0, 2000, "Kerbin", LkoSma, LkoEcc), 2000, 60)
                .Cp(2060, 90000, "Kerbin", -4000000, 1.17)
                .Cp(90000, 5000000, "Sun", 17000000000, 0.22)
                .Cp(5000000, 5050000, "Duna", -900000, 1.5);
            return Fire(p, 5050000, 20, "Duna").Cp(5050020, 5090000, "Duna", 600000, 0.02)
                .Ends(TerminalState.Orbiting, "Duna", 600000, 0.02, 5090000);
        }

        // catches: two ships that dock half way between the planets ending the transfer there with
        // a "Sun orbit" from the moment they left Kerbin.
        [Fact]
        public void DockHalfWayBetweenPlanets_IsAnEventOfTheTransfer()
        {
            PhasePlan plan = Analyze(ToDuna(), Dock(1000000), Undock(1100000));
            Reads("Orbit,Transfer,Orbit", plan);
            Assert.Equal("Duna", plan.Phases[1].TargetBody);
            Assert.Same(plan.Phases[1], PhaseWith(plan, ProfileEventKind.Docking));
        }

        // catches the other way: a ship that left its solar orbit for a station arrives with that burn, and
        // the dock there is a stay.
        [Fact]
        public void DockAfterAnOrbitChangeRoundTheSun_IsAStay()
        {
            ProfilePiece p = Fire(new ProfilePiece("sun").Cp(0, 2000, "Kerbin", LkoSma, LkoEcc), 2000, 60)
                .Cp(2060, 90000, "Kerbin", -4000000, 1.17)
                .Cp(90000, 1000000, "Sun", 17000000000, 0.22);
            p = Fire(p, 1000000, 60, "Sun").Cp(1000060, 3000000, "Sun", 11000000000, 0.05)
                .Ends(TerminalState.Orbiting, "Sun", 11000000000, 0.05, 3000000);
            PhasePlan plan = Analyze(p, Dock(1500000, "Station"), Undock(1600000, "Station"));
            Reads("Orbit,Transfer,Orbit,Docked,Orbit", plan);
        }

        // catches: a station the ship did fly to round the Sun, by a burn no bigger than a large
        // correction, taken for a dock on the way, with its Rendezvous and Docked lost.
        [Fact]
        public void StationInSolarOrbit_ThenOnward_IsAStay()
        {
            ProfilePiece p = Fire(new ProfilePiece("station").Cp(0, 2000, "Kerbin", LkoSma, LkoEcc), 2000, 60)
                .Cp(2060, 90000, "Kerbin", -4000000, 1.17)
                .Cp(90000, 1000000, "Sun", 15000000000, 0.1);
            p = Fire(p, 1000000, 60, "Sun").Cp(1000060, 3500000, "Sun", 13800000000, 0.02);
            p = Fire(p, 3500000, 60, "Sun").Cp(3500060, 6500000, "Sun", 17200000000, 0.21)
                .Cp(6500000, 6550000, "Duna", -900000, 1.5);
            p = Fire(p, 6550000, 20, "Duna").Cp(6550020, 6590000, "Duna", 700000, 0.02)
                .Ends(TerminalState.Orbiting, "Duna", 700000, 0.02, 6590000);
            PhasePlan plan = Analyze(p, Dock(1500000), Undock(2500000));
            Reads("Orbit,Transfer,Orbit,Rendezvous,Docked,Orbit,Transfer,Orbit", plan);
            Assert.Equal(1500000, plan.Phases[4].StartUT, 6);
            Assert.Equal(2500000, plan.Phases[4].EndUT, 6);
        }

        // catches: a station so close to the ship's own solar orbit that a small burn reaches it, read as
        // on the way because the ship left it later with a large one.
        [Fact]
        public void StationNearTheShipsSolarOrbit_ThenAWiderOrbit_IsAStay()
        {
            ProfilePiece p = Fire(new ProfilePiece("near").Cp(0, 2000, "Kerbin", LkoSma, LkoEcc), 2000, 60)
                .Cp(2060, 90000, "Kerbin", -4000000, 1.17)
                .Cp(90000, 1000000, "Sun", 14200000000, 0.05);
            p = Fire(p, 1000000, 60, "Sun").Cp(1000060, 3500000, "Sun", 14000000000, 0.03);
            p = Fire(p, 3500000, 60, "Sun").Cp(3500060, 6500000, "Sun", 18000000000, 0.2)
                .Ends(TerminalState.Orbiting, "Sun", 18000000000, 0.2, 6500000);
            Reads("Orbit,Transfer,Orbit,Rendezvous,Docked,Orbit", Analyze(p, Dock(1500000), Undock(2500000)));
        }

        // catches: three laps flown docked round Kerbin read as the way back from the Mun, because a
        // later burn restarted the count of laps.
        [Fact]
        public void LapsFlownDocked_AreAStay()
        {
            ProfilePiece p = new ProfilePiece("laps").Cp(0, 3000, "Mun", -500000, 1.7).Cp(3000, 20000, "Kerbin", 6000000, 0.8);
            p = Fire(p, 20000, 10).Cp(20010, 170000, "Kerbin", 6010000, 0.8);
            p = Fire(p, 170000, 20).Cp(170020, 300000, "Kerbin", 4000000, 0.7)
                .Ends(TerminalState.Orbiting, "Kerbin", 4000000, 0.7, 300000);
            Reads("Transfer,Orbit,Docked,Orbit", Analyze(p, Dock(18000), Undock(160000)));
        }

        // catches: a pair that docks on the way back from the Mun and then brakes into Kerbin orbit
        // read as staying from the moment it left the Mun.
        [Fact]
        public void DockOnTheWayHome_ThenCapture_IsAnEventOfTheTransfer()
        {
            ProfilePiece p = new ProfilePiece("home").Cp(0, 3000, "Mun", -500000, 1.7).Cp(3000, 20000, "Kerbin", 6000000, 0.88);
            p = Fire(p, 20000, 20).Cp(20020, 60000, "Kerbin", 800000, 0.05)
                .Ends(TerminalState.Orbiting, "Kerbin", 800000, 0.05, 60000);
            Reads("Transfer,Orbit", Analyze(p, Dock(10000)));
        }

        // catches: the orbit a tug's push reaches from an unknown one left "In space" after the undock.
        [Fact]
        public void PushFromAnUnknownOrbit_StillReachesTheOrbit()
        {
            ProfilePiece p = Fire(new ProfilePiece("unknown").Sec(SegmentEnvironment.ExoBallistic, 0, 40), 40, 10)
                .Cp(50, 5000, "Kerbin", LkoSma, LkoEcc);
            p = Fire(p, 5000, 10).Cp(5010, 9000, "Kerbin", 720000, 0.01)
                .Ends(TerminalState.Orbiting, "Kerbin", 720000, 0.01, 9000);
            PhasePlan plan = Analyze(p, Dock(20), Undock(2000), Dock(4000, "B"));
            Reads("Unclassified,Docked,Orbit,Docked", plan);
        }

        // catches: joined ships on the ground still "Docked", with no descent read before it.
        [Fact]
        public void DockedInSpace_OnTheGround_DockedEndsAtTheLanding()
        {
            ProfilePiece p = new ProfilePiece("ground").Cp(0, 2000, "Mun", 250000, 0.02)
                .Sec(SegmentEnvironment.SurfaceStationary, 2000, 5000, "Mun", 100, 100)
                .Ends(TerminalState.Landed, "Mun");
            PhasePlan plan = Analyze(p, Dock(500));
            Assert.Equal("Docked,SurfaceStay", string.Join(",", plan.Phases.Skip(1).Select(x => x.Kind.ToString())));
            Assert.Equal(2000, plan.Phases[1].EndUT, 6);
        }

        // catches: ships that dock while still falling and reach orbit together "Docked" across it.
        [Fact]
        public void DockedWhileFalling_DockedEndsWhereTheOrbitIsReached()
        {
            ProfilePiece p = Fire(new ProfilePiece("falling").Cp(0, 300, "Kerbin", 500000, 0.4), 300, 20)
                .Cp(320, 5000, "Kerbin", LkoSma, LkoEcc)
                .Ends(TerminalState.Orbiting, "Kerbin", LkoSma, LkoEcc, 5000);
            Reads("Unclassified,Docked,Orbit", Analyze(p, Dock(100), Undock(4000)));
        }

        // catches: a tug that leaves ending the hover's word on the ship still docked; and the other
        // way, a hover naming a tug that docked to our partner and was left behind with it.
        [Theory]
        [InlineData("B", "Flown docked together with A.")]
        [InlineData("A", "")]
        [InlineData("Renamed", "Flown docked together with A.")]
        public void Hover_NamesTheShipThatStayed(string left, string said)
        {
            PhasePlan plan = Analyze(ToTheMun(), Dock(500, "A"), Dock(800, "B"), Undock(1200, left));
            ProfilePhase transfer = plan.Phases.Single(p => p.Kind == ProfilePhaseKind.Transfer);
            Assert.Equal(said, MissionProfileBuilder.JoinedSentence(plan, transfer));
        }

        // catches: a hover that does not say two ships fly together, or says it where they do not.
        [Fact]
        public void Hovers_SayThatTwoShipsFlyTogether()
        {
            PhasePlan plan = Analyze(ToTheMun(), Dock(500), Undock(15000));
            string[] said = plan.Phases.Select(p => MissionProfileBuilder.JoinedSentence(plan, p)).ToArray();
            Assert.Equal(new[]
            {
                "", "", "Flown docked together with Lander.", "Docked together with Lander for part of it.",
            }, said);
        }

        [Fact]
        public void Hover_NamesEveryPartner_AndOneWithoutAName()
        {
            PhasePlan plan = Analyze(ToTheMun(), Dock(500), Dock(1000, null), Dock(4000, "Probe"));
            ProfilePhase transfer = plan.Phases.Single(p => p.Kind == ProfilePhaseKind.Transfer);
            Assert.Equal("Flown docked together with Lander and another ship. Docked together with Probe for part of it.",
                MissionProfileBuilder.JoinedSentence(plan, transfer));
        }
    }
}
