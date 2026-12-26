using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The child line that starts in space (design-mission-profile.md 4.8.3, last paragraph):
    /// it opens inside the leg by its own rules when its recording shows where it went, else in
    /// the parent line's leg at the separation instant.
    /// </summary>
    [Collection("Sequential")]
    public class MissionPhaseChildLineTests : IDisposable
    {
        private const double MunTransferSma = 6400000, MunTransferEcc = 0.894;

        public MissionPhaseChildLineTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static PhasePlan Analyze(ProfilePhase parentLeg, Recording piece, ProfileOrbit parentOrbit = default(ProfileOrbit))
        {
            var input = new VesselLineInput
            {
                LineId = piece.RecordingId,
                LaunchBodyName = "Kerbin",
                BodyFacts = RecordingOptimizer.StockBodyFacts,
                ParentLeg = parentLeg,
                ParentOrbit = parentOrbit,
            };
            input.Pieces.Add(piece);
            PhasePlan plan = MissionPhaseAnalyzer.Analyze(input);
            Assert.True(MissionPhaseAnalyzer.PhasesTile(plan, out string why), why);
            return plan;
        }

        private static string Kinds(PhasePlan plan) => string.Join(",", plan.Phases.Select(p => p.Kind.ToString()));

        private static ProfilePhase MunLeg()
            => new ProfilePhase { Kind = ProfilePhaseKind.Transfer, StartUT = 999, EndUT = 9000, Body = "Kerbin", TargetBody = "Mun" };

        // A probe released at 3000 on the Mun transfer ellipse.
        private static ProfilePiece Released(string id) => new ProfilePiece(id, "Probe").Cp(3000, 4000, "Kerbin", MunTransferSma, MunTransferEcc);

        // catches (4.8.5 "probe released during the transfer coast, its recording reaches the
        // SOI change"): its own line already shows the leg.
        [Fact]
        public void ReleasedOnTheLeg_ReachesTheSoiChange_OpensInItsOwnTransfer()
        {
            Recording rec = new ProfilePiece("reach", "Probe").Cp(3000, 5000, "Kerbin", MunTransferSma, MunTransferEcc)
                .Cp(5000, 7000, "Mun", -500000, 1.7).Ends(TerminalState.Orbiting, "Mun", -500000, 1.7, 7000).Build();
            PhasePlan plan = Analyze(MunLeg(), rec);
            Assert.Equal("Transfer", Kinds(plan));
            Assert.Equal("Mun", plan.Phases[0].TargetBody);
            Assert.NotEqual(MissionPhaseAnalyzer.RuleParentLeg, plan.Phases[0].Rule);
        }

        // catches (4.8.5 "probe released during the transfer coast, its recording ends in
        // mid-coast"): the transfer ellipse read alone as a Kerbin orbit.
        [Fact]
        public void ReleasedOnTheLeg_EndsMidCoast_OpensInTheParentsTransfer()
        {
            Recording rec = Released("mid").Ends(TerminalState.Orbiting, "Kerbin", MunTransferSma, MunTransferEcc, 4000).Build();
            PhasePlan plan = Analyze(MunLeg(), rec);
            Assert.Equal("Transfer", Kinds(plan));
            ProfilePhase leg = plan.Phases[0];
            Assert.Equal("Mun", leg.TargetBody);
            Assert.Equal(MissionPhaseAnalyzer.RuleParentLeg, leg.Rule);
            Assert.Equal("Transfer to Mun", ProfileLabels.PhaseLabel(leg, "Kerbin", null));
        }

        // catches: the parent's fact applied with no leg at the separation, or with no parent.
        [Fact]
        public void ReleasedInAnOrbitPhase_OrWithNoParentFact_AsToday()
        {
            Recording rec = Released("orbit").Ends(TerminalState.Orbiting, "Kerbin", MunTransferSma, MunTransferEcc, 4000).Build();
            Assert.Equal("Orbit", Kinds(Analyze(null, rec)));
            var orbit = new ProfilePhase { Kind = ProfilePhaseKind.Orbit, StartUT = 0, EndUT = 9000, Body = "Kerbin" };
            Assert.Equal("Orbit", Kinds(Analyze(orbit, rec)));
        }

        // catches: an EVA kerbal read as a released probe in the parent's leg (an EVA line is
        // grouped on its own, GroupEva, and the builder hands it no leg).
        [Fact]
        public void EvaLine_NeverOpensInTheParentsLeg()
        {
            Recording rec = Released("eva").Ends(TerminalState.Orbiting, "Kerbin", MunTransferSma, MunTransferEcc, 4000).Build();
            var input = new VesselLineInput
            {
                LineId = rec.RecordingId, IsEva = true, LaunchBodyName = "Kerbin",
                BodyFacts = RecordingOptimizer.StockBodyFacts, ParentLeg = MunLeg(),
            };
            input.Pieces.Add(rec);
            Assert.NotEqual(MissionPhaseAnalyzer.RuleParentLeg, MissionPhaseAnalyzer.Analyze(input).Phases[0].Rule);
        }

        // catches: the leg looked up at the wrong instant, or a non-leg phase handed over.
        [Fact]
        public void ParentLegAt_OnlyATransferAtTheSeparation()
        {
            var plan = new PhasePlan();
            plan.Phases.Add(new ProfilePhase { Kind = ProfilePhaseKind.Orbit, StartUT = 0, EndUT = 999, Body = "Kerbin" });
            plan.Phases.Add(MunLeg());
            Assert.Null(MissionPhaseAnalyzer.ParentLegAt(plan, 500));
            Assert.Same(plan.Phases[1], MissionPhaseAnalyzer.ParentLegAt(plan, 3000));
            Assert.Null(MissionPhaseAnalyzer.ParentLegAt(plan, double.NaN));
            Assert.Null(MissionPhaseAnalyzer.ParentLegAt(null, 3000));
        }

        // A probe that flew beside the ship that released it (no orbit recorded), then burned.
        private static Recording ReleasedBesideTheShip(string id, string body = "Kerbin")
            => new ProfilePiece(id, "Probe").StartsOn(body).Sec(SegmentEnvironment.ExoBallistic, 3000, 3080, body)
                .Sec(SegmentEnvironment.ExoPropulsive, 3080, 3087, body).Engine(3080, 3087)
                .Cp(3087, 9000, body, 1350000, 0.02).Ends(TerminalState.Orbiting, body, 1350000, 0.02, 9000).Build();

        private static PhasePlan ParentInOrbit(string body = "Kerbin")
        {
            var plan = new PhasePlan();
            plan.Phases.Add(new ProfilePhase
            {
                Kind = ProfilePhaseKind.Orbit, StartUT = 0, EndUT = 9000, Body = body, FirstOrbit = Orbit(1000000, body),
            });
            plan.ManeuverSpans.Add(new ProfileManeuverSpan
            {
                FirstBurnStartUT = 2000, LastBurnEndUT = 2100, Burns = 1, Body = body, After = Orbit(1300000, body),
            });
            return plan;
        }

        private static ProfileOrbit Orbit(double sma, string body)
        {
            ProfileOrbit o = MissionPhaseAnalyzer.FromSegment(
                new OrbitSegment { semiMajorAxis = sma, eccentricity = 0.01, bodyName = body },
                RecordingOptimizer.StockBodyFacts(body), ProfileEvidenceTier.Stored);
            o.Body = body;
            return o;
        }

        // catches (V's Poll 1, 2026-12-26): a probe released from an orbiting ship opening
        // `In space` with a bare `Burn` because its own first minute recorded no orbit.
        [Fact]
        public void ReleasedInTheParentsOrbit_WithNoOrbitOfItsOwn_StartsOnTheParentsOrbit()
        {
            Recording rec = ReleasedBesideTheShip("beside");
            Assert.Equal("Unclassified,Orbit", Kinds(Analyze(null, rec)));
            PhasePlan plan = Analyze(null, rec, MissionPhaseAnalyzer.ParentOrbitAt(ParentInOrbit(), 3000));
            Assert.Equal("Orbit", Kinds(plan));
            Assert.Equal(1300000, plan.Phases[0].FirstOrbit.Elements.semiMajorAxis, 0);
            Assert.Equal(ProfileBurnKind.OrbitChange,
                plan.Phases[0].Events.Single(e => e.Kind == ProfileEventKind.Burn).BurnKind);
        }

        // catches: the parent's orbit beating the child's own, or one around another body.
        [Fact]
        public void ParentsOrbit_NeverReplacesTheChildsOwn()
        {
            ProfileOrbit parent = MissionPhaseAnalyzer.ParentOrbitAt(ParentInOrbit(), 3000);
            Recording own = Released("own").Ends(TerminalState.Orbiting, "Kerbin", MunTransferSma, MunTransferEcc, 4000).Build();
            Assert.Equal(MunTransferSma, Analyze(null, own, parent).Phases[0].FirstOrbit.Elements.semiMajorAxis, 0);
            Assert.Equal("Unclassified,Orbit", Kinds(Analyze(null, ReleasedBesideTheShip("mun", "Mun"), parent)));
        }

        // catches: the orbit read at the wrong instant, during a burn, or outside an orbit stay.
        [Fact]
        public void ParentOrbitAt_TheStayAtTheSeparation()
        {
            PhasePlan plan = ParentInOrbit();
            Assert.Equal(1000000, MissionPhaseAnalyzer.ParentOrbitAt(plan, 1000).Elements.semiMajorAxis, 0);
            Assert.False(MissionPhaseAnalyzer.ParentOrbitAt(plan, 2050).IsKnown);
            Assert.Equal(1300000, MissionPhaseAnalyzer.ParentOrbitAt(plan, 3000).Elements.semiMajorAxis, 0);
            Assert.False(MissionPhaseAnalyzer.ParentOrbitAt(plan, double.NaN).IsKnown);
            Assert.False(MissionPhaseAnalyzer.ParentOrbitAt(null, 3000).IsKnown);
            plan.Phases[0].Kind = ProfilePhaseKind.Transfer;
            Assert.False(MissionPhaseAnalyzer.ParentOrbitAt(plan, 3000).IsKnown);
        }

        // catches: a child that burned into a parking orbit after its release kept in the
        // parent's leg for its whole line (its own recording shows where it went).
        [Fact]
        public void ReleasedOnTheLeg_ThenBurnsIntoAnOrbit_ReadsItsOwnLine()
        {
            Recording rec = Released("park").Sec(SegmentEnvironment.ExoPropulsive, 4000, 4060).Engine(4000, 4060)
                .Cp(4060, 8860, "Kerbin", 1300000, 0.01).Ends(TerminalState.Orbiting, "Kerbin", 1300000, 0.01, 8860).Build();
            PhasePlan plan = Analyze(MunLeg(), rec);
            Assert.DoesNotContain(plan.Phases, p => p.Rule == MissionPhaseAnalyzer.RuleParentLeg);
            Assert.Equal(Kinds(Analyze(null, rec)), Kinds(plan));
        }

        // catches: the same, when the recording stops before the new orbit has gone around.
        [Fact]
        public void ReleasedOnTheLeg_ThenBurns_EndsSoonAfter_ReadsItsOwnLine()
        {
            Recording rec = Released("burn").Sec(SegmentEnvironment.ExoPropulsive, 4000, 4060).Engine(4000, 4060)
                .Cp(4060, 4600, "Kerbin", 1300000, 0.01).Ends(TerminalState.Orbiting, "Kerbin", 1300000, 0.01, 4600).Build();
            PhasePlan plan = Analyze(MunLeg(), rec);
            Assert.DoesNotContain(plan.Phases, p => p.Rule == MissionPhaseAnalyzer.RuleParentLeg);
            Assert.Equal(Kinds(Analyze(null, rec)), Kinds(plan));
        }

        // catches: a child whose first coast went around (it stayed in that orbit) put in the
        // parent's leg.
        [Fact]
        public void FirstCoastWentAround_AsToday()
        {
            Recording rec = new ProfilePiece("around", "Probe").Cp(3000, 20000, "Kerbin", 700000, 0.01)
                .Ends(TerminalState.Orbiting, "Kerbin", 700000, 0.01, 20000).Build();
            Assert.Equal("Orbit", Kinds(Analyze(MunLeg(), rec)));
        }
    }
}
