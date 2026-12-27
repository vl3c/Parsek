using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The stay and leg rules of design-mission-profile.md 4.8.3 (ii) and (i), one 4.8.5 case
    /// row each: where a stay starts after an SOI exit, which maneuvers a departure walk steps
    /// over, and the leg names of 4.8.4 (escape, free return).
    /// </summary>
    [Collection("Sequential")]
    public class MissionPhaseStayTests : IDisposable
    {
        private const double LkoSma = 680000, LkoEcc = 0.005;
        private const double MunTransferSma = 6400000, MunTransferEcc = 0.894;
        // A return from the Mun: Ap at the Mun's orbit, Pe 375 km over Kerbin (clear).
        private const double ReturnSma = 6500000, ReturnEcc = 0.85;

        public MissionPhaseStayTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static PhasePlan Analyze(params Recording[] pieces) => MissionPhaseAnalyzerTests.Analyze(pieces);

        private static PhasePlan Analyze(List<ProfileAnchorInput> anchors, params Recording[] pieces)
            => MissionPhaseAnalyzerTests.Analyze(anchors, pieces);

        private static string Trace(PhasePlan plan) => MissionPhaseAnalyzerTests.Trace(plan);

        private static string Kinds(PhasePlan plan) => string.Join(",", plan.Phases.Select(p => p.Kind.ToString()));

        private static List<ProfileEvent> Burns(PhasePlan plan)
            => MissionProfileBuilder.AllEvents(plan.Phases).Where(e => e.Kind == ProfileEventKind.Burn).ToList();

        private static string BurnKinds(PhasePlan plan) => string.Join(",", Burns(plan).Select(b => b.BurnKind.ToString()));

        private static ProfilePhase Single(PhasePlan plan, ProfilePhaseKind kind) => plan.Phases.Single(p => p.Kind == kind);

        // A firing of `seconds` from `t` in Kerbin's SOI at `alt`.
        private static ProfilePiece Fire(ProfilePiece p, double t, double seconds, string body = "Kerbin", double alt = 80000)
            => p.Sec(SegmentEnvironment.ExoPropulsive, t, t + seconds, body, alt, alt).Engine(t - 1, t + seconds - 1);

        // ------------------------------------------------------------------ (i) departures

        // catches (4.8.5 "trim 5 min later"): a trim after the transfer burn read as the
        // departure (or as an orbit change that moves the Transfer to it): the coast between
        // reaches the Mun and did not go around, so the walk steps over the trim.
        [Fact]
        public void Departure_TrimFiveMinutesLater_IsACorrectionInsideTheTransfer()
        {
            ProfilePiece p = new ProfilePiece("trim5").Cp(0, 1000, "Kerbin", LkoSma, LkoEcc);
            p = Fire(p, 1000, 25).Cp(1025, 1325, "Kerbin", MunTransferSma, MunTransferEcc);
            p = Fire(p, 1325, 5).Cp(1330, 5000, "Kerbin", 6410000, MunTransferEcc);
            PhasePlan plan = Analyze(p.Cp(5000, 9000, "Mun", -500000, 1.7)
                .Ends(TerminalState.Orbiting, "Mun", -500000, 1.7, 9000).Build());
            Assert.True(BurnKinds(plan) == "Transfer,Correction", Trace(plan));
            Assert.Equal(999, Single(plan, ProfilePhaseKind.Transfer).StartUT, 3);
            Assert.Equal(0, plan.Maneuvers);
        }

        // Low Kerbin orbit, kicks into the orbits `kicks` (each coasted for a little over one
        // revolution), then a last burn into a Mun encounter.
        private static PhasePlan KicksThenTransfer(string id, (double sma, double ecc)[] kicks, double lastSma, double lastEcc)
        {
            ProfilePiece p = new ProfilePiece(id).Cp(0, 1000, "Kerbin", LkoSma, LkoEcc);
            double t = 1000;
            foreach (var k in kicks)
            {
                p = Fire(p, t, 10);
                double period = 2 * Math.PI * Math.Sqrt(k.sma * k.sma * k.sma / 3.5316e12);
                double end = t + 10 + period * 1.02;
                p = p.Cp(t + 10, end, "Kerbin", k.sma, k.ecc);
                t = end;
            }
            p = Fire(p, t, 10).Cp(t + 10, t + 40000, "Kerbin", lastSma, lastEcc);
            Recording r = p.Cp(t + 40000, t + 45000, "Mun", -500000, 1.7)
                .Ends(TerminalState.Orbiting, "Mun", -500000, 1.7, t + 45000).Build();
            return Analyze(r);
        }

        // catches (4.8.5 "three kicks one revolution apart"): the kicks dragged into the
        // Transfer (owner ruling 2026-12-03: the Transfer starts at the last burn; the kicks are
        // orbit changes in the orbit section).
        [Fact]
        public void Departure_ThreeKicksOneRevolutionApart_TransferFromTheLastBurn()
        {
            PhasePlan plan = KicksThenTransfer("kicks",
                new[] { (1000000.0, 0.32), (1500000.0, 0.55), (2000000.0, 0.66) }, MunTransferSma, MunTransferEcc);
            Assert.True(BurnKinds(plan) == "OrbitChange,OrbitChange,OrbitChange,Transfer", Trace(plan));
            ProfileEvent last = Burns(plan).Last();
            Assert.Equal(last.UT, Single(plan, ProfilePhaseKind.Transfer).StartUT, 3);
            Assert.All(Burns(plan).Take(3), b => Assert.Equal(ProfilePhaseKind.Orbit,
                plan.Phases.First(ph => ph.Events.Contains(b)).Kind));
        }

        // catches (4.8.5 "the same with a last kick small enough to pass the correction
        // test"): a small last burn stepped over because it passes the correction test and the
        // kick orbit before it reaches the Mun: that orbit went around, so the walk stops.
        [Fact]
        public void Departure_SmallLastKickAfterARevolution_TransferFromThatBurn()
        {
            PhasePlan plan = KicksThenTransfer("kicksSmall",
                new[] { (2000000.0, 0.66), (4000000.0, 0.83), (5600000.0, 0.878) }, MunTransferSma, MunTransferEcc);
            Assert.True(BurnKinds(plan) == "OrbitChange,OrbitChange,OrbitChange,Transfer", Trace(plan));
            Assert.Equal(Burns(plan).Last().UT, Single(plan, ProfilePhaseKind.Transfer).StartUT, 3);
        }

        // An orbit (`sma0`, `ecc0`), a small change into (`sma1`, `ecc1`), 15 minutes of coast,
        // a burn into (`sma2`, `ecc2`) that reaches the Mun.
        private static PhasePlan ChangeThenSmallTransfer(string id, double sma0, double ecc0,
            double sma1, double ecc1, double sma2, double ecc2)
        {
            ProfilePiece p = new ProfilePiece(id).Cp(0, 1000, "Kerbin", sma0, ecc0);
            p = Fire(p, 1000, 10, alt: 5400000).Cp(1010, 1910, "Kerbin", sma1, ecc1);
            p = Fire(p, 1910, 10, alt: 5400000).Cp(1920, 30000, "Kerbin", sma2, ecc2);
            return Analyze(p.Cp(30000, 35000, "Mun", -500000, 1.7)
                .Ends(TerminalState.Orbiting, "Mun", -500000, 1.7, 35000).Build());
        }

        // catches (4.8.5 "high orbit, small raise, 15 min, small burn that reaches the Mun"):
        // the raise dragged into the Transfer: the coast between does not reach the Mun.
        [Fact]
        public void Departure_HighOrbitSmallRaise_TransferFromTheSecondBurn()
        {
            PhasePlan plan = ChangeThenSmallTransfer("high", 6000000, 0.01, 6500000, 0.05, 7800000, 0.25);
            Assert.True(BurnKinds(plan) == "OrbitChange,Transfer", Trace(plan));
            Assert.Equal(1909, Single(plan, ProfilePhaseKind.Transfer).StartUT, 3);
        }

        // catches (4.8.5 "15,000 km orbit"): the apoapsis half of the band alone saying every
        // orbit outside the Mun reaches it: the periapsis half keeps the change out.
        [Fact]
        public void Departure_FifteenThousandKmOrbit_OutsideTheBand_TransferFromTheSecondBurn()
        {
            PhasePlan plan = ChangeThenSmallTransfer("k15000", 15600000, 0.005, 15400000, 0.02, 13500000, 0.15);
            Assert.True(BurnKinds(plan) == "OrbitChange,Transfer", Trace(plan));
            Assert.Equal(1909, Single(plan, ProfilePhaseKind.Transfer).StartUT, 3);
        }

        // catches (4.8.5 "transfer burn in two halves 5 min apart"): the first half pulled into
        // the Transfer: rule (v), the last burn starts the leg.
        [Fact]
        public void Departure_TransferBurnInTwoHalvesFiveMinutesApart_OrbitChangeThenTransfer()
        {
            ProfilePiece p = new ProfilePiece("halves").Cp(0, 1000, "Kerbin", LkoSma, LkoEcc);
            p = Fire(p, 1000, 20).Cp(1020, 1320, "Kerbin", 2500000, 0.728);
            p = Fire(p, 1320, 20).Cp(1340, 5000, "Kerbin", MunTransferSma, MunTransferEcc);
            PhasePlan plan = Analyze(p.Cp(5000, 9000, "Mun", -500000, 1.7)
                .Ends(TerminalState.Orbiting, "Mun", -500000, 1.7, 9000).Build());
            Assert.True(BurnKinds(plan) == "OrbitChange,Transfer", Trace(plan));
            Assert.Equal(1319, Single(plan, ProfilePhaseKind.Transfer).StartUT, 3);
        }

        // catches (4.8.5 "capture, trim an hour later"): a trim after the capture read as part
        // of the Transfer or as a second capture.
        [Fact]
        public void Arrival_CaptureThenTrimAnHourLater_TrimIsAnOrbitChangeInTheOrbit()
        {
            ProfilePiece p = new ProfilePiece("captrim").Cp(0, 1000, "Kerbin", LkoSma, LkoEcc);
            p = Fire(p, 1000, 25).Cp(1025, 5000, "Kerbin", MunTransferSma, MunTransferEcc)
                .Cp(5000, 9000, "Mun", -500000, 1.7);
            p = Fire(p, 9000, 20, "Mun", 150000).Cp(9020, 12620, "Mun", 350000, 0.01);
            p = Fire(p, 12620, 5, "Mun", 150000).Cp(12625, 20000, "Mun", 340000, 0.01);
            PhasePlan plan = Analyze(p.Ends(TerminalState.Orbiting, "Mun", 340000, 0.01, 20000).Build());
            Assert.True(Kinds(plan) == "Orbit,Transfer,Orbit", Trace(plan));
            Assert.Equal("Transfer,Capture,OrbitChange", BurnKinds(plan));
            Assert.Equal(9019, plan.Phases[1].EndUT, 3);
            Assert.Contains(Burns(plan)[2], plan.Phases[2].Events);
        }

        // catches (4.8.5 "capture into an ellipse that crosses a moon's band, small burn at Ap,
        // encounter with the moon"): the walk stepping over the small burn into the capture
        // (the arrival read as the departure): the small burn is the first maneuver of the
        // stay, so it is the Transfer burn and the planet's orbit starts at the capture's end.
        [Fact]
        public void Departure_CaptureEllipseCrossingTheMunsBand_SmallBurnAtApIsTheTransferBurn()
        {
            ProfilePiece p = new ProfilePiece("capmoon").StartsOn("Sun")
                .Cp(0, 1000, "Sun", 15000000000, 0.1)
                .Cp(1000, 50000, "Kerbin", -5000000, 1.3);
            p = Fire(p, 50000, 60, alt: 300000).Cp(50060, 80000, "Kerbin", 7000000, 0.9);
            p = Fire(p, 80000, 5, alt: 12700000).Cp(80005, 100000, "Kerbin", 7200000, 0.88);
            PhasePlan plan = Analyze(p.Cp(100000, 105000, "Mun", -500000, 1.7)
                .Ends(TerminalState.Orbiting, "Mun", -500000, 1.7, 105000).Build());
            Assert.True(BurnKinds(plan) == "Capture,Transfer", Trace(plan));
            ProfilePhase orbit = plan.Phases.Single(ph => ph.Kind == ProfilePhaseKind.Orbit && ph.Body == "Kerbin");
            Assert.Equal(50059, orbit.StartUT, 3);
            Assert.Equal(79999, orbit.EndUT, 3);
            ProfilePhase toMun = plan.Phases.Last(ph => ph.Kind == ProfilePhaseKind.Transfer);
            Assert.Equal(79999, toMun.StartUT, 3);
            Assert.Equal("Mun", toMun.TargetBody);
        }

        // ------------------------------------------------------------------ (ii) arrivals by exit

        // Mun orbit, a departure out of the Mun's SOI, and Kerbin from t=3000 built by `kerbin`.
        private static ProfilePiece FromMun(string id)
        {
            ProfilePiece p = new ProfilePiece(id).StartsOn("Mun").Cp(0, 1000, "Mun", 250000, 0.01);
            return Fire(p, 1000, 20, "Mun", 50000).Cp(1020, 3000, "Mun", -1000000, 1.5);
        }

        // The end of a fall into Kerbin's atmosphere from `t`: the edge, the air, a splashdown.
        private static ProfilePiece Splash(ProfilePiece p, double t)
            => p.Sec(SegmentEnvironment.ExoBallistic, t, t + 100, "Kerbin", 80000, 70000)
                .Sec(SegmentEnvironment.Atmospheric, t + 100, t + 500, "Kerbin", 70000, 0)
                .Sec(SegmentEnvironment.SurfaceMobile, t + 500, t + 600, "Kerbin", 0, 0)
                .Ends(TerminalState.Splashed);

        private static double KerbinPeriod(double sma) => 2 * Math.PI * Math.Sqrt(sma * sma * sma / 3.5316e12);

        // catches (4.8.5 "return from the Mun, Pe lowered into the air half way home"): a Kerbin
        // orbit and a Deorbit read from the burn that drops the low point into the air: the
        // stretch ends at that burn with no arrival maneuver, so the visit has no stay.
        [Fact]
        public void Return_PeLoweredIntoTheAirHalfWayHome_CorrectionInTheReturnThenReentry()
        {
            ProfilePiece p = FromMun("retair").Cp(3000, 20000, "Kerbin", ReturnSma, ReturnEcc);
            p = Fire(p, 20000, 10, alt: 6000000).Cp(20010, 30000, "Kerbin", 6330000, 0.895);
            PhasePlan plan = Analyze(Splash(p, 30000).Build());
            Assert.True(Kinds(plan) == "Orbit,Transfer,Reentry,SurfaceStay", Trace(plan));
            Assert.Equal("Kerbin", plan.Phases[1].TargetBody);
            Assert.Equal("Return to Kerbin", ProfileLabels.PhaseLabel(plan.Phases[1], "Kerbin", null));
            ProfileEvent mid = Burns(plan)[1];
            Assert.Equal(ProfileBurnKind.Correction, mid.BurnKind);
            Assert.Equal(MissionPhaseAnalyzer.RuleCorrectionInLeg, mid.Rule);
            Assert.Contains(mid, plan.Phases[1].Events);
        }

        // catches (4.8.5 "return into a clear Kerbin orbit, two revolutions, deorbit"): the
        // stay found at the deorbit (the stretch ending at a maneuver) instead of at the exit.
        [Fact]
        public void Return_IntoAClearOrbitTwoRevolutionsThenDeorbit_ReturnEndsAtTheExit()
        {
            double t = 3000 + 2 * KerbinPeriod(ReturnSma);
            ProfilePiece p = FromMun("ret2rev").Cp(3000, t, "Kerbin", ReturnSma, ReturnEcc);
            p = Fire(p, t, 10, alt: 375000).Cp(t + 10, t + 3000, "Kerbin", 6200000, 0.9);
            PhasePlan plan = Analyze(Splash(p, t + 3000).Build());
            Assert.True(Kinds(plan) == "Orbit,Transfer,Orbit,Deorbit,Reentry,SurfaceStay", Trace(plan));
            Assert.Equal(3000, plan.Phases[1].EndUT, 3);
            Assert.Equal(MissionPhaseAnalyzer.RuleSoiIntoOrbit, plan.Phases[2].Rule);
            Assert.Equal("Return,Deorbit", BurnKinds(plan));
            Assert.Equal(t - 1, plan.Phases[3].StartUT, 3);
        }

        // catches (4.8.5 "return into a clear Kerbin orbit, recording ends"): the Return left
        // open to the line's end.
        [Fact]
        public void Return_IntoAClearOrbitRecordingEnds_ReturnEndsAtTheExit()
        {
            Recording r = FromMun("retend").Cp(3000, 20000, "Kerbin", ReturnSma, ReturnEcc)
                .Ends(TerminalState.Orbiting, "Kerbin", ReturnSma, ReturnEcc, 20000).Build();
            PhasePlan plan = Analyze(r);
            Assert.True(Kinds(plan) == "Orbit,Transfer,Orbit", Trace(plan));
            Assert.Equal(3000, plan.Phases[1].EndUT, 3);
            Assert.Equal("Return to Kerbin", ProfileLabels.PhaseLabel(plan.Phases[1], "Kerbin", null));
            Assert.Equal(ProfileBurnKind.Return, Burns(plan).Single().BurnKind);
        }

        // catches (4.8.5 "return, small correction, braking burn at Pe, three revolutions"):
        // the Return ended at the SOI exit a day before the braking burn, the braking burn named
        // an orbit change by the orbits alone, or the correction named an orbit change.
        [Fact]
        public void Return_CorrectionThenBrakingBurnThenThreeRevolutions_ReturnEndsAtTheCapture()
        {
            ProfilePiece p = FromMun("retbrake").Cp(3000, 20000, "Kerbin", ReturnSma, ReturnEcc);
            p = Fire(p, 20000, 5, alt: 6000000).Cp(20005, 30000, "Kerbin", 6450000, 0.85);
            double end = 30030 + 3.2 * KerbinPeriod(1200000);
            p = Fire(p, 30000, 30, alt: 370000).Cp(30030, end, "Kerbin", 1200000, 0.3);
            PhasePlan plan = Analyze(p.Ends(TerminalState.Orbiting, "Kerbin", 1200000, 0.3, end).Build());
            Assert.True(Kinds(plan) == "Orbit,Transfer,Orbit", Trace(plan));
            Assert.Equal("Return,Correction,Capture", BurnKinds(plan));
            Assert.Equal(MissionPhaseAnalyzer.RuleCorrectionBeforeStay, Burns(plan)[1].Rule);
            Assert.Equal(MissionPhaseAnalyzer.RuleArrivalCapture, Burns(plan)[2].Rule);
            Assert.Equal(30029, plan.Phases[1].EndUT, 3);
            Assert.Equal("Kerbin", plan.Phases[2].Body);
        }

        // catches (4.8.5 "return, braking burn into low orbit, deorbit burn a third of a
        // revolution later"): the short orbit not counted as a stay because it did not go
        // around (the capture put the ship there: rule 6).
        [Fact]
        public void Return_BrakingBurnThenDeorbitAThirdOfARevolutionLater_ShortOrbitThenDeorbit()
        {
            ProfilePiece p = FromMun("retlow").Cp(3000, 30000, "Kerbin", ReturnSma, ReturnEcc);
            double dt = KerbinPeriod(700000) / 3;
            p = Fire(p, 30000, 30, alt: 370000).Cp(30030, 30030 + dt, "Kerbin", 700000, 0.02);
            p = Fire(p, 30030 + dt, 10).Cp(30040 + dt, 31500 + dt, "Kerbin", 640000, 0.07);
            PhasePlan plan = Analyze(Splash(p, 31500 + dt).Build());
            Assert.True(Kinds(plan) == "Orbit,Transfer,Orbit,Deorbit,Reentry,SurfaceStay", Trace(plan));
            Assert.Equal("Return,Capture,Deorbit", BurnKinds(plan));
            Assert.Equal(30029, plan.Phases[1].EndUT, 3);
            Assert.Equal(30029 + dt, plan.Phases[3].StartUT, 3);
        }

        // catches (4.8.5 "return, braking burn, 0.4 revolution, phasing burn, 0.5 revolution,
        // dock"): the braking burn named a phasing burn because a dock follows (the capture of
        // (ii) goes above table 4.4), or the stay not found because the ship never went around.
        [Fact]
        public void Return_BrakingPhasingDock_RendezvousInsideTheKerbinOrbit()
        {
            ProfilePiece p = FromMun("retdock").Cp(3000, 30000, "Kerbin", ReturnSma, ReturnEcc);
            double t1 = 30030 + 0.4 * KerbinPeriod(1200000);
            p = Fire(p, 30000, 30, alt: 370000).Cp(30030, t1, "Kerbin", 1200000, 0.3);
            double t2 = t1 + 10 + 0.5 * KerbinPeriod(1300000);
            p = Fire(p, t1, 10, alt: 500000).Cp(t1 + 10, t2 + 100, "Kerbin", 1300000, 0.25);
            PhasePlan plan = Analyze(new List<ProfileAnchorInput>
            {
                new ProfileAnchorInput { Kind = ProfileEventKind.Docking, UT = t2, RefName = "Station", OwnShipAbsorbed = true },
            }, p.Ends(TerminalState.Docked).Build());
            Assert.True(Kinds(plan) == "Orbit,Transfer,Orbit,Rendezvous,Docked", Trace(plan));
            Assert.Equal("Return,Capture,Phasing", BurnKinds(plan));
            Assert.Equal(30029, plan.Phases[1].EndUT, 3);
        }

        // catches (4.8.3 (ii), "read again"): a Pe lowered into the air half way home, raised
        // again, then a braking burn and three revolutions read as no stay (only the first
        // stretch read) or as a stay starting at the raise.
        [Fact]
        public void Return_PeLoweredThenRaisedThenBraking_ReadAgainFindsTheCapture()
        {
            ProfilePiece p = FromMun("retagain").Cp(3000, 15000, "Kerbin", ReturnSma, ReturnEcc);
            p = Fire(p, 15000, 10, alt: 7000000).Cp(15010, 22000, "Kerbin", 6330000, 0.895);
            p = Fire(p, 22000, 10, alt: 4000000).Cp(22010, 30000, "Kerbin", ReturnSma, ReturnEcc);
            double end = 30030 + 3.2 * KerbinPeriod(1200000);
            p = Fire(p, 30000, 30, alt: 370000).Cp(30030, end, "Kerbin", 1200000, 0.3);
            PhasePlan plan = Analyze(p.Ends(TerminalState.Orbiting, "Kerbin", 1200000, 0.3, end).Build());
            Assert.True(Kinds(plan) == "Orbit,Transfer,Orbit", Trace(plan));
            Assert.Equal("Return,Correction,Correction,Capture", BurnKinds(plan));
            Assert.Equal(30029, plan.Phases[1].EndUT, 3);
        }

        // ------------------------------------------------------------------ legs across a visit

        // catches (4.8.5 "Kerbin to Duna with a mid-course burn, large or small"): a burn in
        // solar orbit read as a departure that opens a second Transfer.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Leg_KerbinToDunaWithAMidCourseBurn_OneTransferToDuna(bool large)
        {
            ProfilePiece p = new ProfilePiece(large ? "dunaL" : "dunaS").Cp(0, 1000, "Kerbin", LkoSma, LkoEcc);
            p = Fire(p, 1000, 100).Cp(1100, 50000, "Kerbin", -3000000, 1.2)
                .Cp(50000, 2000000, "Sun", 17500000000, 0.22);
            p = Fire(p, 2000000, 50, "Sun", 13600000000)
                .Cp(2000050, 5000000, "Sun", large ? 22000000000 : 17600000000, large ? 0.38 : 0.22);
            PhasePlan plan = Analyze(p.Cp(5000000, 5100000, "Duna", -500000, 1.5)
                .Ends(TerminalState.Orbiting, "Duna", -500000, 1.5, 5100000).Build());
            Assert.True(Kinds(plan) == "Orbit,Transfer", Trace(plan));
            Assert.Equal("Duna", plan.Phases[1].TargetBody);
            Assert.Equal(999, plan.Phases[1].StartUT, 3);
            Assert.Equal("Transfer,Correction", BurnKinds(plan));
            Assert.Equal(MissionPhaseAnalyzer.RuleCorrectionInLeg, Burns(plan)[1].Rule);
        }

        // catches (4.8.5 "escape burn, recording ends in solar orbit"): an escape labelled a
        // bare transfer, or the Sun orbit not opened at the SOI exit.
        [Fact]
        public void Leg_EscapeBurnRecordingEndsInSolarOrbit_EscapeFromKerbinThenSunOrbit()
        {
            ProfilePiece p = new ProfilePiece("escape").Cp(0, 1000, "Kerbin", LkoSma, LkoEcc);
            p = Fire(p, 1000, 100).Cp(1100, 50000, "Kerbin", -3000000, 1.2)
                .Cp(50000, 200000, "Sun", 14500000000, 0.07);
            PhasePlan plan = Analyze(p.Ends(TerminalState.Orbiting, "Sun", 14500000000, 0.07, 200000).Build());
            Assert.True(Kinds(plan) == "Orbit,Transfer,Orbit", Trace(plan));
            Assert.Equal(ProfileBurnKind.Escape, Burns(plan).Single().BurnKind);
            Assert.Equal("Escape from Kerbin", ProfileLabels.PhaseLabel(plan.Phases[1], "Kerbin", null));
            Assert.Equal(50000, plan.Phases[1].EndUT, 3);
            Assert.Equal("Sun orbit", ProfileLabels.PhaseLabel(plan.Phases[2], "Kerbin", null));
        }

        // catches (4.8.5 "around the Mun and back, no capture"): a free return labelled a bare
        // Transfer, or its flyby sub-phase lost.
        [Fact]
        public void Leg_AroundTheMunAndBack_MunFreeReturnWithTheFlybyInside()
        {
            ProfilePiece p = new ProfilePiece("freeret").Cp(0, 1000, "Kerbin", LkoSma, LkoEcc);
            p = Fire(p, 1000, 25).Cp(1025, 5000, "Kerbin", MunTransferSma, MunTransferEcc)
                .Cp(5000, 9000, "Mun", -500000, 1.7)
                .Cp(9000, 20000, "Kerbin", 5000000, 0.85);
            PhasePlan plan = Analyze(p.Ends(TerminalState.Orbiting, "Kerbin", 5000000, 0.85, 20000).Build());
            ProfilePhase leg = Single(plan, ProfilePhaseKind.Transfer);
            Assert.True(leg.StartUT == 999, Trace(plan));
            Assert.Equal("Mun free return", ProfileLabels.PhaseLabel(leg, "Kerbin", null));
            Assert.Equal(ProfilePhaseKind.Flyby, leg.SubPhases.Single().Kind);
            Assert.Equal("Mun flyby", ProfileLabels.PhaseLabel(leg.SubPhases.Single(), "Kerbin", null));
        }

        // catches (4.8.4 `<Body> free return`, todo PROFILE-STEP2-REVIEW-LEFTOVERS item 1): a
        // leg that passes the Mun and leaves Kerbin's SOI again on a hyperbola, with the line
        // ending there, named a free return although it never came back to an entry or a stay
        // at Kerbin. It reads a bare Transfer; the flyby sub-phase keeps its name.
        [Fact]
        public void Leg_MunFlybyThenHyperbolicInKerbinSoi_NotAFreeReturn()
        {
            ProfilePiece p = new ProfilePiece("flyout").Cp(0, 1000, "Kerbin", LkoSma, LkoEcc);
            p = Fire(p, 1000, 25).Cp(1025, 5000, "Kerbin", MunTransferSma, MunTransferEcc)
                .Cp(5000, 9000, "Mun", -500000, 1.7)
                .Cp(9000, 20000, "Kerbin", -3000000, 1.3);
            PhasePlan plan = Analyze(p.Ends(TerminalState.Orbiting, "Kerbin", -3000000, 1.3, 20000).Build());
            ProfilePhase leg = Single(plan, ProfilePhaseKind.Transfer);
            Assert.True(leg.EndUT == 20000, Trace(plan));
            Assert.Null(leg.FreeReturnBody);
            Assert.Equal("Transfer", ProfileLabels.PhaseLabel(leg, "Kerbin", null));
            Assert.Equal("Mun flyby", ProfileLabels.PhaseLabel(leg.SubPhases.Single(), "Kerbin", null));
        }

        // catches (4.8.4): a free return that comes back to an ENTRY at the body it left (the
        // atmosphere, no stay first) losing its name to the stricter rule.
        [Fact]
        public void Leg_MunFlybyBackIntoKerbinsAtmosphere_MunFreeReturn()
        {
            ProfilePiece p = new ProfilePiece("freeretEntry").Cp(0, 1000, "Kerbin", LkoSma, LkoEcc);
            p = Fire(p, 1000, 25).Cp(1025, 5000, "Kerbin", MunTransferSma, MunTransferEcc)
                .Cp(5000, 9000, "Mun", -500000, 1.7)
                .Cp(9000, 20000, "Kerbin", 5000000, 0.875)
                .Sec(SegmentEnvironment.Atmospheric, 20000, 20400, "Kerbin", 70000, 1000)
                .Sec(SegmentEnvironment.SurfaceStationary, 20400, 20500, "Kerbin", 70, 70);
            PhasePlan plan = Analyze(p.Ends(TerminalState.Landed).Build());
            ProfilePhase leg = Single(plan, ProfilePhaseKind.Transfer);
            Assert.True(plan.Phases[plan.Phases.IndexOf(leg) + 1].Kind == ProfilePhaseKind.Reentry, Trace(plan));
            Assert.Equal("Mun free return", ProfileLabels.PhaseLabel(leg, "Kerbin", null));
        }

        // A burn out of a solar orbit, then Jool's SOI on a hyperbola.
        private static ProfilePiece ToJool(string id)
            => Fire(new ProfilePiece(id).StartsOn("Sun").Cp(0, 1000, "Sun", 40000000000, 0.66), 1000, 25, "Sun", 14000000000)
                .Cp(1025, 5000, "Sun", 41000000000, 0.67);

        private static string Tree(ProfilePhase p)
            => ProfileLabels.PhaseLabel(p, "Kerbin", null) + "[" + string.Join(", ",
                p.SubPhases.Select(s => (s.StartUT, Tree(s)))
                    .Concat(p.Events.Where(e => e.Kind == ProfileEventKind.SoiEntry || e.Kind == ProfileEventKind.SoiExit)
                        .Select(e => (e.UT, ProfileLabels.EventLabel(e, null, null, default(GameCalendar)))))
                    .OrderBy(x => x.Item1).Select(x => x.Item2)) + "]";

        // catches (V, 2026-12-26, Jool 2 - Fly-By): a moon passed so low that the pass has a
        // low-band stretch had no flyby of its own (its entry sat in Jool's, its exit outside
        // both), Jool's flyby ended at the moon's entry, its exit opened the solar orbit after
        // it, and the leg read `Jool free return` on a probe that never came back to a planet.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Leg_PastJoolAndBop_EachFlybyHoldsItsOwnEntryAndExit(bool low)
        {
            ProfilePiece p = ToJool("bop" + low).Cp(5000, 9000, "Jool", -200000000, 1.2);
            p = low
                ? p.Cp(9000, 9200, "Bop", -134, 666).Sec(SegmentEnvironment.Approach, 9200, 9230, "Bop", 33000, 24000)
                    .Cp(9230, 9400, "Bop", -134, 666)
                : p.Cp(9000, 9400, "Bop", -134, 666);
            p = p.Cp(9400, 20000, "Jool", -200000000, 1.2).Cp(20000, 30000, "Sun", 100000000000, 0.4);
            PhasePlan plan = Analyze(p.Ends(TerminalState.Orbiting, "Sun", 100000000000, 0.4, 30000).Build());
            Assert.True("Orbit,Transfer,Orbit" == string.Join(",", plan.Phases.Select(x => x.Kind)), Trace(plan));
            Assert.Equal("Transfer to Jool[Jool flyby[Entered Jool SOI, Bop flyby[Entered Bop SOI, Left Bop SOI], Left Jool SOI]]",
                Tree(plan.Phases[1]));
            Assert.Equal("Sun orbit[]", Tree(plan.Phases[2]));
            // Bop's low point is Bop's fly-by's figure: Jool's reads Jool's own path.
            ProfilePhase jool = plan.Phases[1].SubPhases[0];
            Assert.InRange(jool.ClosestAltitude, 33999999, 34000001);
            Assert.InRange(jool.SubPhases[0].ClosestAltitude, low ? 23999 : 24109, low ? 24001 : 24111);
        }

        // catches: `Jool flyby` on a probe that passed Pol and then fell into Jool (V's Poll 1):
        // it never left Jool, so only Pol has a flyby.
        [Fact]
        public void Leg_PastPolThenIntoJool_OnlyPolIsAFlyby()
        {
            ProfilePiece p = ToJool("pol").Cp(5000, 9000, "Jool", -200000000, 1.01).Cp(9000, 9400, "Pol", -100, 523)
                .Cp(9400, 20000, "Jool", -200000000, 1.002)
                .Sec(SegmentEnvironment.Atmospheric, 20000, 20006, "Jool", 200000, 133000);
            PhasePlan plan = Analyze(p.Ends(TerminalState.Destroyed).Build());
            Assert.True("Orbit,Transfer,Reentry" == string.Join(",", plan.Phases.Select(x => x.Kind)), Trace(plan));
            Assert.Equal("Transfer to Jool[Entered Jool SOI, Pol flyby[Entered Pol SOI, Left Pol SOI]]", Tree(plan.Phases[1]));
        }

        // catches: two moons passed one after the other, the first one's exit left outside its
        // flyby (only the last sub-phase kept its closing event).
        [Fact]
        public void Leg_PastTwoMoons_EachKeepsItsExit()
        {
            ProfilePiece p = ToJool("two").Cp(5000, 9000, "Jool", -200000000, 1.2).Cp(9000, 9400, "Bop", -134, 666)
                .Cp(9400, 12000, "Jool", -200000000, 1.2).Cp(12000, 12400, "Pol", -100, 523)
                .Cp(12400, 20000, "Jool", -200000000, 1.2).Cp(20000, 30000, "Sun", 100000000000, 0.4);
            PhasePlan plan = Analyze(p.Ends(TerminalState.Orbiting, "Sun", 100000000000, 0.4, 30000).Build());
            Assert.Equal("Transfer to Jool[Jool flyby[Entered Jool SOI, Bop flyby[Entered Bop SOI, Left Bop SOI], "
                + "Pol flyby[Entered Pol SOI, Left Pol SOI], Left Jool SOI]]", Tree(plan.Phases[1]));
        }

        // catches: a pass through a planet's air on the way read outside that planet's flyby.
        [Fact]
        public void Leg_ThroughJoolsAirAndOut_AtmosphericFlybyInsideTheFlyby()
        {
            ProfilePiece p = ToJool("air").Cp(5000, 9000, "Jool", -200000000, 1.03)
                .Sec(SegmentEnvironment.Atmospheric, 9000, 9100, "Jool", 200000, 190000)
                .Cp(9100, 20000, "Jool", -210000000, 1.03).Cp(20000, 30000, "Sun", 100000000000, 0.4);
            PhasePlan plan = Analyze(p.Ends(TerminalState.Orbiting, "Sun", 100000000000, 0.4, 30000).Build());
            Assert.True("Transfer to Jool[Jool flyby[Entered Jool SOI, Atmospheric flyby[], Left Jool SOI]]"
                == Tree(plan.Phases[1]), Trace(plan));
        }

        // catches: the exit moved into the stay it ended when the ship left with no burn (the
        // transfer starts at the exit, so the exit is its first row).
        [Fact]
        public void SoiExit_WithNoBurn_OpensTheTransferItStarts()
        {
            ProfilePiece p = new ProfilePiece("drift").StartsOn("Mun")
                .Sec(SegmentEnvironment.ExoBallistic, 0, 100, "Mun", 100000, 400000)
                .Cp(100, 5000, "Kerbin", -3000000, 4);
            PhasePlan plan = Analyze(p.Ends(TerminalState.Orbiting, "Kerbin", -3000000, 4, 5000).Build());
            ProfilePhase leg = Single(plan, ProfilePhaseKind.Transfer);
            Assert.True(leg.Events.Any(e => e.Kind == ProfileEventKind.SoiExit), Trace(plan));
        }
    }
}
