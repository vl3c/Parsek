using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The descent rules of design-mission-profile.md 4.8.3 (iii) and (iv) and the names of
    /// 4.8.4 (`Deorbit burn` on every body, the straight-down `Landing burn`, `Periapsis
    /// lowering`, no aborted legs), one 4.8.5 case row each.
    /// </summary>
    [Collection("Sequential")]
    public class MissionPhaseDescentTests : IDisposable
    {
        private const double LkoSma = 680000, LkoEcc = 0.005;
        private const double MunTransferSma = 6400000, MunTransferEcc = 0.894;
        // Stock Mun: radius 200 km, the low band below 25 km.
        private const double LmoSma = 230000, LmoEcc = 0.01;
        private const double MunMu = 6.5138398e10;

        public MissionPhaseDescentTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static PhasePlan Analyze(params Recording[] pieces) => MissionPhaseAnalyzerTests.Analyze(pieces);

        private static string Trace(PhasePlan plan) => MissionPhaseAnalyzerTests.Trace(plan);

        private static string Kinds(PhasePlan plan) => string.Join(",", plan.Phases.Select(p => p.Kind.ToString()));

        private static List<ProfileEvent> Burns(PhasePlan plan)
            => MissionProfileBuilder.AllEvents(plan.Phases).Where(e => e.Kind == ProfileEventKind.Burn).ToList();

        private static List<ProfileEvent> SpaceBurns(PhasePlan plan) => Burns(plan).Where(b => !b.FloorBurn).ToList();

        private static string SpaceBurnKinds(PhasePlan plan) => string.Join(",", SpaceBurns(plan).Select(b => b.BurnKind.ToString()));

        private static ProfilePhase Single(PhasePlan plan, ProfilePhaseKind kind) => plan.Phases.Single(p => p.Kind == kind);

        private static ProfilePiece Fire(ProfilePiece p, double t, double seconds, string body, double alt)
            => p.Sec(SegmentEnvironment.ExoPropulsive, t, t + seconds, body, alt, alt).Engine(t - 1, t + seconds - 1);

        private static double MunPeriod(double sma) => 2 * Math.PI * Math.Sqrt(sma * sma * sma / MunMu);

        // The rest of a fall onto the Mun from `t`: down to the low band, a landing burn in it,
        // touchdown.
        private static ProfilePiece MunLanding(ProfilePiece p, double t)
            => p.Sec(SegmentEnvironment.ExoBallistic, t, t + 300, "Mun", 30000, 25000)
                .Sec(SegmentEnvironment.Approach, t + 300, t + 400, "Mun", 25000, 3000).Engine(t + 340, t + 395)
                .Sec(SegmentEnvironment.SurfaceStationary, t + 400, t + 500, "Mun", 3000, 3000);

        private static ProfilePiece MunOrbit(string id)
            => new ProfilePiece(id).StartsOn("Mun").Cp(0, 1000, "Mun", LmoSma, LmoEcc);

        // ------------------------------------------------------------------ airless, from a stay

        // catches (4.8.5 "lower Pe to 3 km, coast half a revolution, brake"): the Descent
        // opened at the burn that lowers the low point while it stays clear: that burn is an
        // orbit change, the braking maneuver opens the Descent.
        [Fact]
        public void TwoStepDescent_LowerThenBrake_DescentFromTheBrakingManeuver()
        {
            ProfilePiece p = Fire(MunOrbit("twostep"), 1000, 10, "Mun", 30000);
            double brake = 1010 + 0.5 * MunPeriod(217650);
            p = p.Cp(1010, brake, "Mun", 217650, 0.0673);
            p = Fire(p, brake, 10, "Mun", 3000).Cp(brake + 10, brake + 200, "Mun", 150000, 0.4);
            PhasePlan plan = Analyze(MunLanding(p, brake + 200).Ends(TerminalState.Landed).Build());
            Assert.True(Kinds(plan) == "Orbit,Descent,SurfaceStay", Trace(plan));
            Assert.Equal("OrbitChange,Deorbit", SpaceBurnKinds(plan));
            Assert.Equal(brake - 1, plan.Phases[1].StartUT, 3);
        }

        // catches (4.8.5 "Pe left 300 m over the reference radius, touchdown before a
        // revolution", rule iv): a low point just over the reference radius read as an orbit,
        // so the burn is an orbit change and the Descent waits for the low band.
        [Fact]
        public void GroundBeatsPeriapsis_PeJustOverTheReferenceRadius_DeorbitBurn()
        {
            ProfilePiece p = Fire(MunOrbit("pe300"), 1000, 10, "Mun", 30000).Cp(1010, 1500, "Mun", 216000, 0.0727);
            PhasePlan plan = Analyze(MunLanding(p, 1500).Ends(TerminalState.Landed).Build());
            Assert.True(SpaceBurnKinds(plan) == "Deorbit", Trace(plan));
            // The stored low point is clear; the ground that follows makes the coast a fall.
            Assert.Equal(ProfilePeriapsis.SubSurface, SpaceBurns(plan)[0].After.Periapsis);
            Assert.Equal("Orbit,Descent,SurfaceStay", Kinds(plan));
            Assert.Equal(999, plan.Phases[1].StartUT, 3);
            Assert.Equal("Deorbit burn", ProfileLabels.BurnLabel(SpaceBurns(plan)[0].BurnKind, 1));
        }

        // catches (todo PROFILE-STEP2-REVIEW-LEFTOVERS item 3): rule (iv) reading the ground
        // only from a touchdown or a Destroyed ending, while (iii) also reads a line that stops
        // inside the fall's floor run as ending on the ground. The same low point 300 m over
        // the reference radius, the recording stopping in the low band (SubOrbital): (iv)
        // agrees with (iii), the coast is a fall and the burn the deorbit.
        [Fact]
        public void GroundBeatsPeriapsis_RecordingStopsInTheLowBand_DeorbitBurn()
        {
            ProfilePiece p = Fire(MunOrbit("pe300stop"), 1000, 10, "Mun", 30000).Cp(1010, 1500, "Mun", 216000, 0.0727)
                .Sec(SegmentEnvironment.ExoBallistic, 1500, 1800, "Mun", 30000, 25000)
                .Sec(SegmentEnvironment.Approach, 1800, 1900, "Mun", 25000, 2000);
            PhasePlan plan = Analyze(p.Ends(TerminalState.SubOrbital).Build());
            Assert.True(SpaceBurnKinds(plan) == "Deorbit", Trace(plan));
            Assert.Equal("Orbit,Descent", Kinds(plan));
            Assert.Equal(999, plan.Phases[1].StartUT, 3);
            Assert.Equal(1900, plan.Phases[1].EndUT, 3);
        }

        // catches (4.8.4): a burn in space after the deorbit, still on the fall, left unnamed
        // (`Burn`) instead of a `Landing burn` inside the Descent.
        [Fact]
        public void BurnOnTheFallInsideADescent_IsALandingBurn()
        {
            ProfilePiece p = Fire(MunOrbit("onfall"), 1000, 10, "Mun", 30000).Cp(1010, 1300, "Mun", 150000, 0.4);
            p = Fire(p, 1300, 10, "Mun", 28000).Cp(1310, 1500, "Mun", 140000, 0.45);
            PhasePlan plan = Analyze(MunLanding(p, 1500).Ends(TerminalState.Landed).Build());
            Assert.True(SpaceBurnKinds(plan) == "Deorbit,Landing", Trace(plan));
            Assert.Equal(MissionPhaseAnalyzer.RuleDescentLanding, SpaceBurns(plan)[1].Rule);
            Assert.Equal("Orbit,Descent,SurfaceStay", Kinds(plan));
        }

        // catches (4.8.5 "deorbit on an airless body, the ship is destroyed on the way down"):
        // a fall with no touchdown read as no descent at all.
        [Fact]
        public void Deorbit_DestroyedOnTheWayDown_DescentToTheDestruction()
        {
            ProfilePiece p = Fire(MunOrbit("crash"), 1000, 10, "Mun", 30000).Cp(1010, 1500, "Mun", 150000, 0.4)
                .Sec(SegmentEnvironment.ExoBallistic, 1500, 1800, "Mun", 30000, 25000)
                .Sec(SegmentEnvironment.Approach, 1800, 1900, "Mun", 25000, 2000);
            PhasePlan plan = Analyze(p.Ends(TerminalState.Destroyed).Build());
            Assert.True(Kinds(plan) == "Orbit,Descent", Trace(plan));
            Assert.Equal(999, plan.Phases[1].StartUT, 3);
            Assert.Equal(1900, plan.Phases[1].EndUT, 3);
            Assert.Equal(ProfileBurnKind.Deorbit, SpaceBurns(plan).Single().BurnKind);
        }

        // catches (4.8.5 "deorbit on an airless body, the recording ends during the fall").
        [Fact]
        public void Deorbit_RecordingEndsDuringTheFall_DescentToTheLineEnd()
        {
            ProfilePiece p = Fire(MunOrbit("endfall"), 1000, 10, "Mun", 30000).Cp(1010, 1500, "Mun", 150000, 0.4);
            PhasePlan plan = Analyze(p.Ends(TerminalState.SubOrbital).Build());
            Assert.True(Kinds(plan) == "Orbit,Descent", Trace(plan));
            Assert.Equal(999, plan.Phases[1].StartUT, 3);
            Assert.Equal(1500, plan.Phases[1].EndUT, 3);
            Assert.Equal(ProfileBurnKind.Deorbit, SpaceBurns(plan).Single().BurnKind);
        }

        // catches (4.8.5 "touch and go on an airless body"): a second of ground contact folded
        // away, or the climb after it read as anything but an Ascent.
        [Fact]
        public void TouchAndGo_DescentSurfaceAscent()
        {
            ProfilePiece p = Fire(MunOrbit("touchgo"), 1000, 10, "Mun", 30000).Cp(1010, 1500, "Mun", 150000, 0.4)
                .Sec(SegmentEnvironment.ExoBallistic, 1500, 1800, "Mun", 30000, 25000)
                .Sec(SegmentEnvironment.Approach, 1800, 1900, "Mun", 25000, 3000)
                .Sec(SegmentEnvironment.SurfaceStationary, 1900, 1901, "Mun", 3000, 3000)
                .Sec(SegmentEnvironment.Approach, 1901, 2000, "Mun", 3000, 25000).Engine(1900, 1990)
                .Sec(SegmentEnvironment.ExoBallistic, 2000, 2100, "Mun", 25000, 30000);
            p = Fire(p, 2100, 20, "Mun", 30000).Cp(2120, 5000, "Mun", LmoSma, LmoEcc);
            PhasePlan plan = Analyze(p.Ends(TerminalState.Orbiting, "Mun", LmoSma, LmoEcc, 5000).Build());
            Assert.True(Kinds(plan).StartsWith("Orbit,Descent,SurfaceStay,Ascent", StringComparison.Ordinal), Trace(plan));
            Assert.Equal(999, plan.Phases[1].StartUT, 3);
        }

        // ------------------------------------------------------------------ airless, straight down

        // A Mun arrival: low Kerbin orbit, the transfer burn, the Mun hyperbola from 5000 with
        // (`sma`, `ecc`).
        private static ProfilePiece MunArrival(string id, double sma, double ecc)
        {
            ProfilePiece p = new ProfilePiece(id).Cp(0, 1000, "Kerbin", LkoSma, LkoEcc);
            return Fire(p, 1000, 25, "Kerbin", 80000).Cp(1025, 5000, "Kerbin", MunTransferSma, MunTransferEcc)
                .Cp(5000, 9000, "Mun", sma, ecc);
        }

        // catches (4.8.5 "arrival at an airless body, braking maneuver before the low band,
        // never in orbit"): the braking burn read as a correction inside the Transfer, which
        // then runs to the low band.
        [Fact]
        public void StraightDown_BrakingBeforeTheLowBand_DescentFromTheBrakingManeuver()
        {
            ProfilePiece p = Fire(MunArrival("straight", -500000, 1.7), 9000, 30, "Mun", 100000);
            PhasePlan plan = Analyze(MunLanding(p, 9030).Ends(TerminalState.Landed).Build());
            Assert.True(Kinds(plan) == "Orbit,Transfer,Descent,SurfaceStay", Trace(plan));
            Assert.Equal(8999, plan.Phases[1].EndUT, 3);
            Assert.Equal(8999, plan.Phases[2].StartUT, 3);
            Assert.Equal(MissionPhaseAnalyzer.RuleStraightDown, plan.Phases[2].Rule);
            Assert.Equal("Transfer,Landing", SpaceBurnKinds(plan));
            Assert.All(Burns(plan).Skip(1), b => Assert.Equal(ProfileBurnKind.Landing, b.BurnKind));
        }

        // catches (4.8.5 "arrival path already aimed at the ground, burns only in the low
        // band"): unchanged: the Transfer runs to the low band, which opens the Descent.
        [Fact]
        public void StraightDown_AimedAtTheGroundBurnsOnlyInTheLowBand_DescentFromTheLowBand()
        {
            ProfilePiece p = MunArrival("aimed", -500000, 1.3);
            PhasePlan plan = Analyze(MunLanding(p, 9000).Ends(TerminalState.Landed).Build());
            Assert.True(Kinds(plan) == "Orbit,Transfer,Descent,SurfaceStay", Trace(plan));
            Assert.Equal(9300, plan.Phases[2].StartUT, 3);
            Assert.Equal("low-band-arrival", plan.Phases[2].Rule);
            Assert.Equal(ProfileBurnKind.Landing, Burns(plan).Single(b => b.FloorBurn).BurnKind);
        }

        // catches (4.8.5 "arrival at an airless body, far-out burn that aims the path at the
        // ground and leaves it escaping"): that burn read as the landing burn that opens the
        // Descent.
        [Fact]
        public void StraightDown_FarOutBurnLeavingItEscaping_IsACorrectionInTheTransfer()
        {
            ProfilePiece p = new ProfilePiece("farout").Cp(0, 1000, "Kerbin", LkoSma, LkoEcc);
            p = Fire(p, 1000, 25, "Kerbin", 80000).Cp(1025, 5000, "Kerbin", MunTransferSma, MunTransferEcc)
                .Cp(5000, 7000, "Mun", -500000, 1.7);
            p = Fire(p, 7000, 10, "Mun", 2000000).Cp(7010, 9000, "Mun", -500000, 1.3);
            PhasePlan plan = Analyze(MunLanding(p, 9000).Ends(TerminalState.Landed).Build());
            Assert.True(SpaceBurnKinds(plan) == "Transfer,Correction", Trace(plan));
            Assert.Contains(SpaceBurns(plan)[1], Single(plan, ProfilePhaseKind.Transfer).Events);
            Assert.Equal("low-band-arrival", Single(plan, ProfilePhaseKind.Descent).Rule);
        }

        // ------------------------------------------------------------------ no aborted legs

        // catches (4.8.5 "deorbit, then a burn back to a clear orbit, never on the ground",
        // owner ruling): a Descent (or a Deorbit) opened and then an orbit opened again.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void UndoneFall_DeorbitThenBackToOrbit_TwoOrbitChangesOneOrbitPhase(bool lowBandDip)
        {
            ProfilePiece p = Fire(MunOrbit(lowBandDip ? "undonedip" : "undone"), 1000, 10, "Mun", 30000)
                .Cp(1010, 1200, "Mun", 150000, 0.4);
            if (lowBandDip)
                p = p.Sec(SegmentEnvironment.Approach, 1200, 1250, "Mun", 25000, 24000)
                    .Sec(SegmentEnvironment.ExoBallistic, 1250, 1300, "Mun", 25000, 26000);
            else
                p = p.Sec(SegmentEnvironment.ExoBallistic, 1200, 1300, "Mun", 30000, 26000);
            p = Fire(p, 1300, 10, "Mun", 26000).Cp(1310, 5000, "Mun", LmoSma, LmoEcc);
            PhasePlan plan = Analyze(p.Ends(TerminalState.Orbiting, "Mun", LmoSma, LmoEcc, 5000).Build());
            Assert.True(Kinds(plan) == "Orbit", Trace(plan));
            Assert.Equal("OrbitChange,OrbitChange", SpaceBurnKinds(plan));
            Assert.All(SpaceBurns(plan), b => Assert.Equal(MissionPhaseAnalyzer.RuleUndoneFall, b.Rule));
        }

        // catches (4.8.5 "burn to suborbital, burn back to orbit, one revolution, burn to
        // suborbital, touchdown"): the first fall opening the Descent.
        [Fact]
        public void UndoneFallThenARealOne_DescentFromTheLastManeuver()
        {
            ProfilePiece p = Fire(MunOrbit("twice"), 1000, 10, "Mun", 30000).Cp(1010, 1300, "Mun", 150000, 0.4);
            double t = 1310 + 1.05 * MunPeriod(LmoSma);
            p = Fire(p, 1300, 10, "Mun", 26000).Cp(1310, t, "Mun", LmoSma, LmoEcc);
            p = Fire(p, t, 10, "Mun", 30000).Cp(t + 10, t + 300, "Mun", 150000, 0.4);
            PhasePlan plan = Analyze(MunLanding(p, t + 300).Ends(TerminalState.Landed).Build());
            Assert.True(Kinds(plan) == "Orbit,Descent,SurfaceStay", Trace(plan));
            Assert.Equal("OrbitChange,OrbitChange,Deorbit", SpaceBurnKinds(plan));
            Assert.Equal(t - 1, plan.Phases[1].StartUT, 3);
        }

        // catches (4.8.5 "escape burn, then a burn back to a clear orbit before the SOI exit"):
        // an escape and a capture (a Transfer and a second orbit) read from a burn the ship
        // took back.
        [Fact]
        public void UndoneEscape_EscapeThenBackToOrbit_TwoOrbitChanges()
        {
            ProfilePiece p = Fire(new ProfilePiece("undoneesc").Cp(0, 1000, "Kerbin", LkoSma, LkoEcc), 1000, 10, "Kerbin", 80000)
                .Cp(1010, 1300, "Kerbin", -3000000, 1.2);
            p = Fire(p, 1300, 10, "Kerbin", 300000).Cp(1310, 5000, "Kerbin", 700000, 0.02);
            PhasePlan plan = Analyze(p.Ends(TerminalState.Orbiting, "Kerbin", 700000, 0.02, 5000).Build());
            Assert.True(Kinds(plan) == "Orbit", Trace(plan));
            Assert.Equal("OrbitChange,OrbitChange", SpaceBurnKinds(plan));
            Assert.All(SpaceBurns(plan), b => Assert.Equal(MissionPhaseAnalyzer.RuleUndoneEscape, b.Rule));
        }

        // ------------------------------------------------------------------ atmosphere bodies

        // Kerbin passes: an Air span from `t` for 200 s, then a coast to `t + 2000`.
        private static ProfilePiece Pass(ProfilePiece p, double t, double sma, double ecc)
            => p.Sec(SegmentEnvironment.Atmospheric, t, t + 200, "Kerbin", 70000, 55000)
                .Cp(t + 200, t + 2000, "Kerbin", sma, ecc);

        // catches (4.8.5 "clear orbit, Pe lowered into the air, four braking passes, raise"):
        // the lowering read as a deorbit (a Deorbit phase before the campaign), or left in the
        // orbit section: `Periapsis lowering` opens the Aerobraking.
        [Fact]
        public void PeriapsisLowering_FourBrakingPassesThenRaise_OpensTheAerobraking()
        {
            ProfilePiece p = Fire(new ProfilePiece("lower").Cp(0, 1000, "Kerbin", 1000000, 0.2), 1000, 10, "Kerbin", 300000)
                .Cp(1010, 2000, "Kerbin", 900000, 0.27);
            p = Pass(p, 2000, 850000, 0.23);
            p = Pass(p, 4000, 800000, 0.18);
            p = Pass(p, 6000, 780000, 0.15);
            p = Pass(p, 8000, 760000, 0.13);
            p = Fire(p, 10000, 10, "Kerbin", 100000).Cp(10010, 12000, "Kerbin", 780000, 0.05);
            PhasePlan plan = Analyze(p.Ends(TerminalState.Orbiting, "Kerbin", 780000, 0.05, 12000).Build());
            Assert.True(Kinds(plan) == "Orbit,Aerobraking,Orbit", Trace(plan));
            Assert.Equal(999, plan.Phases[1].StartUT, 3);
            Assert.Equal("PeriapsisLowering,PeriapsisRaise", SpaceBurnKinds(plan));
            Assert.Equal("Periapsis lowering", ProfileLabels.BurnLabel(ProfileBurnKind.PeriapsisLowering, 1));
            Assert.Equal("Periapsis lowerings (2)", ProfileLabels.BurnGroupLabel(ProfileBurnKind.PeriapsisLowering, 2));
        }

        // catches: braking passes before a landing: the lowering opens the Aerobraking (its
        // first pass came back out), the Reentry starts at the final entry.
        [Fact]
        public void PeriapsisLowering_BrakingPassesThenLanding_AerobrakingThenReentry()
        {
            ProfilePiece p = Fire(new ProfilePiece("lowerland").Cp(0, 1000, "Kerbin", 1000000, 0.2), 1000, 10, "Kerbin", 300000)
                .Cp(1010, 2000, "Kerbin", 900000, 0.27);
            p = Pass(p, 2000, 850000, 0.23)
                .Sec(SegmentEnvironment.Atmospheric, 4000, 4600, "Kerbin", 70000, 0)
                .Sec(SegmentEnvironment.SurfaceMobile, 4600, 4700, "Kerbin", 0, 0);
            PhasePlan plan = Analyze(p.Ends(TerminalState.Splashed).Build());
            Assert.True(Kinds(plan) == "Orbit,Aerobraking,Reentry,SurfaceStay", Trace(plan));
            Assert.Equal(999, plan.Phases[1].StartUT, 3);
            Assert.Equal(4000, plan.Phases[2].StartUT, 3);
            Assert.Equal(ProfileBurnKind.PeriapsisLowering, SpaceBurns(plan).Single().BurnKind);
        }

        // catches (4.8.4): on an atmosphere body, a burn on the fall after the deorbit and
        // before the entry named `Burn` (or a landing burn): it is a Correction in the Deorbit.
        [Fact]
        public void KerbinDeorbit_BurnOnTheFallBeforeTheEntry_IsACorrection()
        {
            ProfilePiece p = Fire(new ProfilePiece("kdeorbit").Cp(0, 1000, "Kerbin", LkoSma, LkoEcc), 1000, 10, "Kerbin", 80000)
                .Cp(1010, 1500, "Kerbin", 640000, 0.07);
            p = Fire(p, 1500, 5, "Kerbin", 75000).Cp(1505, 1800, "Kerbin", 635000, 0.07)
                .Sec(SegmentEnvironment.Atmospheric, 1800, 2300, "Kerbin", 70000, 0)
                .Sec(SegmentEnvironment.SurfaceMobile, 2300, 2400, "Kerbin", 0, 0);
            PhasePlan plan = Analyze(p.Ends(TerminalState.Splashed).Build());
            Assert.True(Kinds(plan) == "Orbit,Deorbit,Reentry,SurfaceStay", Trace(plan));
            Assert.Equal("Deorbit,Correction", SpaceBurnKinds(plan));
            Assert.Equal(MissionPhaseAnalyzer.RuleFallCorrection, SpaceBurns(plan)[1].Rule);
            Assert.Contains(SpaceBurns(plan)[1], plan.Phases[1].Events);
        }
    }
}
