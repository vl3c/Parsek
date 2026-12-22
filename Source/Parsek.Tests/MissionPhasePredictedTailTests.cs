using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The predicted tail as the line's end (design-mission-profile.md 4.9 conclusion 5): a
    /// line whose recording stops mid-fall reads its end from the finalizer's prediction, the
    /// phases it adds are marked predicted, and no flown fact is read from it.
    /// </summary>
    [Collection("Sequential")]
    public class MissionPhasePredictedTailTests : IDisposable
    {
        // Stock Kerbin: radius 600 km, atmosphere 70 km. Stock Mun: radius 200 km, airless.
        private const double LkoSma = 680000, LkoEcc = 0.005;
        private const double LmoSma = 230000, LmoEcc = 0.01;

        public MissionPhasePredictedTailTests()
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

        private static List<ProfileEvent> SpaceBurns(PhasePlan plan)
            => MissionProfileBuilder.AllEvents(plan.Phases).Where(e => e.Kind == ProfileEventKind.Burn && !e.FloorBurn).ToList();

        private static ProfilePiece Fire(ProfilePiece p, double t, double seconds, string body, double alt)
            => p.Sec(SegmentEnvironment.ExoPropulsive, t, t + seconds, body, alt, alt).Engine(t - 1, t + seconds - 1);

        // A predicted conic from `t0` (at its apoapsis then) to `t1`, as the finalizer writes it.
        private static OrbitSegment Predicted(double t0, double t1, string body, double sma, double ecc)
            => new OrbitSegment
            {
                startUT = t0, endUT = t1, epoch = t0, meanAnomalyAtEpoch = Math.PI, bodyName = body,
                semiMajorAxis = sma, eccentricity = ecc, isPredicted = true,
            };

        private static Recording WithTail(Recording rec, double end, params OrbitSegment[] segments)
        {
            rec.OrbitSegments.AddRange(segments);
            rec.ExplicitEndUT = end;
            return rec;
        }

        // Low Kerbin orbit, the deorbit burn at 1000, 40 s of flown coast with no orbit sample;
        // the recording stops at 1050 and the finalizer predicts the fall: Pe 4.8 km under the
        // surface, the atmosphere top crossed about 242 s later, the ground about 737 s later.
        private static Recording KerbinStopsMidFall(TerminalState terminal)
        {
            ProfilePiece p = Fire(new ProfilePiece("kfall").Cp(0, 1000, "Kerbin", LkoSma, LkoEcc), 1000, 10, "Kerbin", 80000)
                .Sec(SegmentEnvironment.ExoBallistic, 1010, 1050, "Kerbin", 84000, 84500);
            Recording rec = p.Ends(terminal).Build();
            return WithTail(rec, 1780, Predicted(1049.6, 1780, "Kerbin", 640000, 0.07));
        }

        // catches (4.9 conclusion 5): a dropped stage whose recording stops mid-fall read as one
        // phase to the predicted end with no Reentry edge (refly-a, todo
        // PROFILE-PREDICTED-TAIL-BLIND): the predicted entry opens the Reentry and the deorbit is
        // read back from that end.
        [Fact]
        public void RecordingStopsMidFall_PredictedEntryOpensTheReentry()
        {
            PhasePlan plan = Analyze(KerbinStopsMidFall(TerminalState.Destroyed));
            Assert.True(Kinds(plan) == "Orbit,Deorbit,Reentry", Trace(plan));
            Assert.Equal(ProfileBurnKind.Deorbit, SpaceBurns(plan).Single().BurnKind);
            Assert.Equal(1050, plan.PredictedFromUT, 3);
            ProfilePhase reentry = plan.Phases[2];
            Assert.InRange(reentry.StartUT, 1285, 1300);
            Assert.Equal(1780, reentry.EndUT, 3);
            Assert.Equal(reentry.Duration, reentry.PredictedSeconds, 3);
            Assert.Equal(reentry.StartUT - 1050, plan.Phases[1].PredictedSeconds, 3);
            Assert.Equal(0, plan.Phases[0].PredictedSeconds);
        }

        // catches: the predicted conic read as flown evidence (stored elements on the burn's
        // after side, a delta-v estimate from the prediction), or its altitudes in the numbers.
        [Fact]
        public void PredictedConic_NeverStoredEvidence()
        {
            PhasePlan plan = Analyze(KerbinStopsMidFall(TerminalState.Destroyed));
            ProfileEvent burn = SpaceBurns(plan).Single();
            Assert.False(burn.After.HasElements);
            Assert.Equal(ProfileEvidenceTier.Structural, burn.After.Tier);
            Assert.True(double.IsNaN(burn.SpentEstimate));
            Assert.False(burn.Predicted);
            Assert.True(double.IsNaN(plan.Phases[2].MaxAltitude));
        }

        // catches: a conic of a line that does not end on the ground split at its atmosphere
        // dip (a prediction that orbits on is one coast, owner ruling Q3 of the finalizer).
        [Fact]
        public void NotAGroundEnding_PredictedConicStaysOneCoast()
        {
            PhasePlan plan = Analyze(KerbinStopsMidFall(TerminalState.SubOrbital));
            Assert.DoesNotContain(plan.Phases, p => p.Kind == ProfilePhaseKind.Reentry);
            Assert.Equal(1050, plan.PredictedFromUT, 3);
            Assert.Equal(1780, plan.Phases[plan.Phases.Count - 1].EndUT, 3);
        }

        // catches: on an airless body the predicted conic that hits the ground left unread, so
        // the burn has no orbit after and no Descent opens.
        [Fact]
        public void Airless_PredictedConicIntoTheGround_DescentFromTheDeorbit()
        {
            ProfilePiece p = Fire(new ProfilePiece("mfall").StartsOn("Mun").Cp(0, 1000, "Mun", LmoSma, LmoEcc), 1000, 10, "Mun", 30000)
                .Sec(SegmentEnvironment.ExoBallistic, 1010, 1050, "Mun", 30000, 29500);
            Recording rec = WithTail(p.Ends(TerminalState.Destroyed).Build(), 1600, Predicted(1050, 1600, "Mun", 205000, 0.15));
            PhasePlan plan = Analyze(rec);
            Assert.True(Kinds(plan) == "Orbit,Descent", Trace(plan));
            Assert.Equal(ProfileBurnKind.Deorbit, SpaceBurns(plan).Single().BurnKind);
            Assert.Equal(999, plan.Phases[1].StartUT, 3);
            Assert.Equal(1600, plan.Phases[1].EndUT, 3);
            Assert.Equal(550, plan.Phases[1].PredictedSeconds, 3);
        }

        // catches: the same airless line with no prediction gaining a Descent (the conic is
        // the only evidence of the fall).
        [Fact]
        public void Airless_NoPrediction_NoDescent()
        {
            ProfilePiece p = Fire(new ProfilePiece("mnone").StartsOn("Mun").Cp(0, 1000, "Mun", LmoSma, LmoEcc), 1000, 10, "Mun", 30000)
                .Sec(SegmentEnvironment.ExoBallistic, 1010, 1050, "Mun", 30000, 29500);
            PhasePlan plan = Analyze(p.Ends(TerminalState.Destroyed).Build());
            Assert.DoesNotContain(plan.Phases, ph => ph.Kind == ProfilePhaseKind.Descent);
            Assert.True(double.IsNaN(plan.PredictedFromUT));
        }

        // catches: the finalizer's predicted chute descent section read for the Reentry's
        // numbers, or the descent not counted as the line's end.
        [Fact]
        public void PredictedDescentSection_IsTheEndButNotANumber()
        {
            ProfilePiece p = Fire(new ProfilePiece("chute").Cp(0, 1000, "Kerbin", LkoSma, LkoEcc), 1000, 10, "Kerbin", 80000)
                .Cp(1010, 1400, "Kerbin", 640000, 0.07)
                .Sec(SegmentEnvironment.Atmospheric, 1400, 1500, "Kerbin", 70000, 20000);
            Recording rec = p.Ends(TerminalState.Landed).Build();
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric, referenceFrame = ReferenceFrame.Absolute,
                source = TrackSectionSource.Predicted, startUT = 1500, endUT = 1900,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 1500, altitude = 20000, bodyName = "Kerbin", rotation = UnityEngine.Quaternion.identity },
                    new TrajectoryPoint { ut = 1900, altitude = 90000, bodyName = "Kerbin", rotation = UnityEngine.Quaternion.identity },
                },
                checkpoints = new List<OrbitSegment>(), minAltitude = 20000, maxAltitude = 90000,
            });
            rec.ExplicitEndUT = 1900;
            PhasePlan plan = Analyze(rec);
            Assert.True(Kinds(plan) == "Orbit,Deorbit,Reentry", Trace(plan));
            ProfilePhase reentry = plan.Phases[2];
            Assert.Equal(1900, reentry.EndUT, 3);
            Assert.Equal(400, reentry.PredictedSeconds, 3);
            // The flown 70 km, never the predicted section's 90 km.
            Assert.Equal(70000, reentry.MaxAltitude, 3);
        }

        // catches: predicted segments that lie before the flown end (or overlap it) read over
        // flown sections.
        [Fact]
        public void PredictedSegmentsBeforeTheFlownEnd_AreClippedAway()
        {
            Recording rec = KerbinStopsMidFall(TerminalState.Destroyed);
            rec.OrbitSegments.Insert(0, Predicted(500, 900, "Kerbin", 640000, 0.07));
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric, referenceFrame = ReferenceFrame.Absolute,
                source = TrackSectionSource.Predicted, startUT = 1020, endUT = 1040,
                frames = new List<TrajectoryPoint>(), checkpoints = new List<OrbitSegment>(),
                minAltitude = float.NaN, maxAltitude = float.NaN,
            });
            PhasePlan plan = Analyze(rec);
            Assert.True(Kinds(plan) == "Orbit,Deorbit,Reentry", Trace(plan));
            // Three flown sections, then the conic's coast and atmosphere spans only.
            Assert.Equal(5, plan.Sections);
            Assert.Equal(1050, plan.PredictedFromUT, 3);
            Assert.Equal(0, plan.Phases[0].PredictedSeconds);
        }
    }
}
