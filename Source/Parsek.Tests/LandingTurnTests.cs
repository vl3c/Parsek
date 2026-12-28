using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Parsek.Display;
using Parsek.Logistics;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// W1 landings PR E1: the arrival turn for looped re-aimed DIRECT landings that hold at the SOI
    /// edge. The builder stamps the plan landing-turn eligible
    /// (<see cref="OrbitArrivalTurn.DecideLandingEligibility"/>) and gives the unit an
    /// <see cref="GhostPlaybackLogic.ArrivalTurnSource"/> that reads each window's angle from the
    /// re-aim resolver's ONE cached window answer, the entry the flight render and the map draw the
    /// turned arrival from; every clock then waits <c>psi / 360</c> of a target day longer at the
    /// SOI edge, so the body-fixed descent replays on its recorded spot.
    ///
    /// <para>The shapes are the ones flight draws (review F4): each committed direct orbit-arrival
    /// fixture on a body with a surface, with a destination parking orbit and a deorbit arc on the
    /// transfer member (the conics the turn rotates) and two later same-vessel pieces, a body-fixed
    /// descent and a Landed surface piece (<see cref="DescentTriggerDirectPathHazardTests.Build"/>).
    /// The window build is Unity-bound, so the resolver's test builder stands in for it and its
    /// angle is the orbit-arrival shell's own (<see cref="OrbitArrivalTurnFixtureTests.SolveWindow"/>,
    /// PR #3315): the cells prove what E1 adds, the eligibility, the source and every clock reading
    /// the cached angle, on windows 0 to 20.</para>
    /// </summary>
    [Collection("Sequential")]
    public partial class LandingTurnTests : IDisposable
    {
        private const int LastWindow = 20;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();

        public LandingTurnTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
            ResetResolver();
        }

        public void Dispose()
        {
            ResetResolver();
            OptimizerRepeatPassSweepTests.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private static void ResetResolver()
        {
            OrbitDepartureTurn.SwitchOffForTesting = false;
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting = null;
            ReaimPlaybackResolver.Shared.RestitchRotationOverrideForTesting = null;
            ReaimPlaybackResolver.Shared.ArrivalTurnOverrideForTesting = null;
            ReaimPlaybackResolver.Shared.ResetForTesting();
        }

        // ================================================================== the eligibility gate

        private static string RefOf(string body)
        {
            switch (body)
            {
                case "Sun": return null;
                case "Kerbin": case "Duna": case "Eve": return "Sun";
                case "Ike": return "Duna";
                case "Gilly": return "Eve";
                case "Mun": return "Kerbin";
                default: return null;
            }
        }

        private const double Arr = 1000.0;
        private const double Trot = 65517.859;

        private static OrbitSegment Seg(string body, double start, double end, bool predicted = false)
            => new OrbitSegment
            {
                bodyName = body, semiMajorAxis = 1e6, eccentricity = 0.1, epoch = start,
                startUT = start, endUT = end, isPredicted = predicted,
            };

        private static TrajectoryPoint Pt(string body, double ut, double alt = 1000.0)
            => new TrajectoryPoint { ut = ut, bodyName = body, latitude = 1.0, longitude = 2.0, altitude = alt };

        private static TrackSection Frames(ReferenceFrame frame, string body, double start, double end)
            => new TrackSection
            {
                referenceFrame = frame,
                environment = SegmentEnvironment.Atmospheric,
                startUT = start,
                endUT = end,
                frames = new List<TrajectoryPoint> { Pt(body, start), Pt(body, end) },
            };

        /// <summary>The transfer member (Sun leg to the arrival, then a Duna capture conic) and two
        /// later pieces of the same vessel: a body-fixed descent and a Landed surface piece.</summary>
        private sealed class Line
        {
            internal Recording Tm, Descent, Surface;
            internal List<Recording> Members => new List<Recording> { Tm, Descent, Surface };
        }

        private static Line EligibleLine()
        {
            var tm = new Recording { RecordingId = "tm", RecordedVesselGuid = "g1" };
            tm.OrbitSegments.Add(Seg("Sun", 0.0, Arr));
            tm.OrbitSegments.Add(Seg("Duna", Arr, 1500.0));
            var descent = new Recording { RecordingId = "descent", RecordedVesselGuid = "g1" };
            descent.TrackSections.Add(Frames(ReferenceFrame.Absolute, "Duna", 1500.0, 2000.0));
            descent.Points.Add(Pt("Duna", 1500.0));
            descent.Points.Add(Pt("Duna", 2000.0, 0.0));
            var surface = new Recording { RecordingId = "surface", RecordedVesselGuid = "g1" };
            surface.TrackSections.Add(Frames(ReferenceFrame.Absolute, "Duna", 2000.0, 2010.0));
            surface.Points.Add(Pt("Duna", 2000.0, 0.0));
            surface.Points.Add(Pt("Duna", 2010.0, 0.0));
            surface.TerminalStateValue = TerminalState.Landed;
            return new Line { Tm = tm, Descent = descent, Surface = surface };
        }

        private static OrbitArrivalTurn.LandingEligibilityInputs Inputs(Line line,
            List<Recording> members = null, List<Recording> riders = null)
            => new OrbitArrivalTurn.LandingEligibilityInputs
            {
                TargetBody = "Duna",
                CommonAncestor = "Sun",
                RecordedArrivalUT = Arr,
                HoldApplied = true,
                HoldIsPlainRotation = true,
                HoldSeconds = 1234.5,
                HoldAlignPeriodSeconds = Trot,
                HoldAtUT = Arr,
                TargetRotationPeriodSeconds = Trot,
                CompressedSpanSeconds = 1e6,
                CadenceSeconds = 2e7,
                LaunchHoldPeriodSeconds = double.NaN,
                TransferMember = line.Tm,
                Members = members ?? line.Members,
                LoopRiders = riders ?? new List<Recording>(),
                ReferenceBodyOf = RefOf,
            };

        private static string Decide(in OrbitArrivalTurn.LandingEligibilityInputs i)
            => OrbitArrivalTurn.DecideLandingEligibility(i);

        [Fact]
        public void Eligibility_TheDirectLandingShape_IsEligible()
        {
            Assert.Null(Decide(Inputs(EligibleLine())));
            // A splashdown is a landing too, and the launch hold's day fits the room.
            Line l = EligibleLine();
            l.Surface.TerminalStateValue = TerminalState.Splashed;
            var i = Inputs(l);
            i.LaunchHoldPeriodSeconds = 21549.425183;
            Assert.Null(Decide(i));
            // Body-fixed debris rides the clock unchanged and stays on its recorded ground track.
            var debris = new Recording { RecordingId = "debris" };
            debris.TrackSections.Add(Frames(ReferenceFrame.Absolute, "Duna", 1200.0, 1300.0));
            debris.TerminalStateValue = TerminalState.Destroyed;
            Assert.Null(Decide(Inputs(EligibleLine(), riders: new List<Recording> { debris })));
        }

        [Fact]
        public void Eligibility_UnitShapeReasons_InTheirOrder()
        {
            var i = Inputs(EligibleLine());
            i.TransferMember = null;
            Assert.Equal(OrbitArrivalTurn.ReasonNoTransferMember, Decide(i));

            i = Inputs(EligibleLine());
            i.CommonAncestor = "Kerbin";
            Assert.Equal(OrbitArrivalTurn.ReasonNotHeliocentric, Decide(i));

            i = Inputs(EligibleLine());
            i.DepartedFromHeliocentricPark = true;
            Assert.Equal(OrbitArrivalTurn.ReasonSolarPark, Decide(i));

            i = Inputs(EligibleLine());
            i.HasStation = true;
            Assert.Equal(OrbitArrivalTurn.ReasonStation, Decide(i));

            i = Inputs(EligibleLine());
            i.DropMode = true;
            Assert.Equal(OrbitArrivalTurn.ReasonDropMode, Decide(i));

            Line anchored = EligibleLine();
            anchored.Descent.LoopAnchorVesselId = 42u;
            Assert.Equal(OrbitArrivalTurn.ReasonLoopAnchor, Decide(Inputs(anchored)));

            i = Inputs(EligibleLine());
            i.DescentTriggerEngaged = true;
            Assert.Equal(OrbitArrivalTurn.ReasonDescentTrigger, Decide(i));
        }

        [Fact]
        public void Eligibility_NotLanding_WhenTheLineDoesNotEndOnTheTargetSurface()
        {
            Line orbit = EligibleLine();
            orbit.Surface.TerminalStateValue = TerminalState.Orbiting;
            Assert.Equal(OrbitArrivalTurn.ReasonNotLanding, Decide(Inputs(orbit)));

            // Landed on a moon (Ike) is not a landing on the target.
            Line moon = EligibleLine();
            foreach (TrackSection s in moon.Surface.TrackSections)
                for (int k = 0; k < s.frames.Count; k++)
                {
                    TrajectoryPoint p = s.frames[k];
                    p.bodyName = "Ike";
                    s.frames[k] = p;
                }
            moon.Surface.Points.Clear();
            Assert.Equal(OrbitArrivalTurn.ReasonNotLanding, Decide(Inputs(moon)));

            // A later piece of ANOTHER vessel does not continue the line.
            Line other = EligibleLine();
            other.Surface.RecordedVesselGuid = "g2";
            other.Descent.RecordedVesselGuid = "g2";
            Assert.Equal(OrbitArrivalTurn.ReasonNotLanding, Decide(Inputs(other)));
        }

        // How the last piece meets the vessel it docks with, the body it ends over and whether that is a landing.
        // A dock with a base is one: landed beside it, or straight down onto its port. A station is met in an
        // orbit, whether that orbit is written as a section or as a coast alone.
        [Theory]
        [InlineData((int)SegmentEnvironment.SurfaceStationary, "Duna", false, true)]
        [InlineData((int)SegmentEnvironment.SurfaceMobile, "Duna", false, true)]
        [InlineData((int)SegmentEnvironment.Atmospheric, "Duna", false, true)]
        [InlineData((int)SegmentEnvironment.Approach, "Duna", false, true)]
        [InlineData((int)SegmentEnvironment.ExoBallistic, "Duna", false, false)]
        [InlineData((int)SegmentEnvironment.ExoPropulsive, "Duna", false, false)]
        [InlineData((int)SegmentEnvironment.Atmospheric, "Duna", true, false)]
        [InlineData((int)SegmentEnvironment.SurfaceStationary, "Ike", false, false)]
        public void Eligibility_ADockWithABase_IsALanding(int environment, string body, bool coastsAfter, bool landing)
        {
            Line docked = EligibleLine();
            docked.Surface.TerminalStateValue = TerminalState.Docked;
            docked.Surface.TrackSections[0] = Env((SegmentEnvironment)environment, body, 2000.0, 2010.0);
            if (coastsAfter)
                docked.Surface.OrbitSegments.Add(Seg(body, 2010.0, 2500.0));
            Assert.Equal(landing ? null : OrbitArrivalTurn.ReasonNotLanding, Decide(Inputs(docked)));
            // The latest section decides, wherever it stands in the list.
            docked.Surface.TrackSections.Insert(0, Env(SegmentEnvironment.Atmospheric, "Duna", 1990.0, 2000.0));
            Assert.Equal(landing ? null : OrbitArrivalTurn.ReasonNotLanding, Decide(Inputs(docked)));
            // Nothing recorded that says where it docked.
            docked.Surface.TrackSections.Clear();
            Assert.Equal(OrbitArrivalTurn.ReasonNotLanding, Decide(Inputs(docked)));
        }

        private delegate void Mutate(ref OrbitArrivalTurn.LandingEligibilityInputs x);

        [Fact]
        public void Eligibility_NoRotationHold_ForEveryHoldTheTurnDoesNotMove()
        {
            var cases = new List<Mutate>
            {
                (ref OrbitArrivalTurn.LandingEligibilityInputs x) => x.HoldApplied = false,
                (ref OrbitArrivalTurn.LandingEligibilityInputs x) => x.HoldIsPlainRotation = false, // station, joint, moon config
                (ref OrbitArrivalTurn.LandingEligibilityInputs x) => x.HoldSeconds = 0.0,
                (ref OrbitArrivalTurn.LandingEligibilityInputs x) => x.HoldSeconds = double.PositiveInfinity,
                (ref OrbitArrivalTurn.LandingEligibilityInputs x) => x.HoldAlignPeriodSeconds = 7211.0, // another period
                (ref OrbitArrivalTurn.LandingEligibilityInputs x) => x.HoldAtUT = Arr + 30.0, // a hold inside the SOI
                (ref OrbitArrivalTurn.LandingEligibilityInputs x) => x.HoldAtUT = double.NaN,
                (ref OrbitArrivalTurn.LandingEligibilityInputs x) => x.TargetRotationPeriodSeconds = 0.0, // no rotation
                (ref OrbitArrivalTurn.LandingEligibilityInputs x) => x.TargetRotationPeriodSeconds = double.NaN,
            };
            for (int c = 0; c < cases.Count; c++)
            {
                var i = Inputs(EligibleLine());
                cases[c](ref i);
                Assert.True(OrbitArrivalTurn.ReasonNoRotationHold == Decide(i), "case " + c + ": " + Decide(i));
            }
            // The tolerance at the SOI entry is a microsecond.
            var near = Inputs(EligibleLine());
            near.HoldAtUT = Arr + 1e-7;
            Assert.Null(Decide(near));
        }

        [Fact]
        public void Eligibility_NoRoom_WhenTheCadenceCannotHoldAWholeTargetDay()
        {
            var i = Inputs(EligibleLine());
            i.CadenceSeconds = i.CompressedSpanSeconds + Trot;
            Assert.Null(Decide(i));                           // exactly fits
            i.CadenceSeconds = i.CompressedSpanSeconds + Trot - 1e-3;
            Assert.Equal(OrbitArrivalTurn.ReasonNoRoom, Decide(i));
            i.CadenceSeconds = i.CompressedSpanSeconds + Trot + 100.0;
            i.LaunchHoldPeriodSeconds = 21549.425183;         // the launch borrow takes room too
            Assert.Equal(OrbitArrivalTurn.ReasonNoRoom, Decide(i));
            i.CadenceSeconds = double.NaN;
            Assert.Equal(OrbitArrivalTurn.ReasonNoRoom, Decide(i));
        }

        // catches: a landing past a moon that waits at the edge and is drawn through the planet (todo
        // LOOP-LANDING-PAST-A-MOON-GOES-THROUGH-THE-PLANET), or a run of 1.0.6 that changes under way.
        [Fact]
        public void Eligibility_MoonPass_Turns_ButNotOnTheTimingOf106()
        {
            var moon = Inputs(EligibleLine());
            moon.ConstrainedMoonCount = 1;
            // The transfer member passes Ike after the arrival (a flyby conic).
            Line pass = EligibleLine();
            pass.Tm.OrbitSegments.Add(Seg("Ike", 1500.0, 1600.0));
            // A later piece has a body-fixed sample on Ike.
            Line frames = EligibleLine();
            frames.Descent.TrackSections[0].frames.Insert(1, Pt("Ike", 1600.0));
            foreach (OrbitArrivalTurn.LandingEligibilityInputs of106 in new[] { moon, Inputs(pass), Inputs(frames) })
            {
                Assert.Equal(OrbitArrivalTurn.ReasonMoonPass, Decide(of106));
                OrbitArrivalTurn.LandingEligibilityInputs now = of106;
                now.TurnsPastMoons = true;
                Assert.Null(Decide(now));
            }
        }

        [Fact]
        public void Eligibility_LeavesTarget_WhenTheLineFliesOutOfTheDestinationSystem()
        {
            Line l = EligibleLine();
            l.Tm.OrbitSegments.Add(Seg("Sun", 1500.0, 1600.0));
            Assert.Equal(OrbitArrivalTurn.ReasonLeavesTarget, Decide(Inputs(l)));
        }

        [Fact]
        public void Eligibility_PieceHasConic_ForEveryInertialKindOnALaterPiece()
        {
            var kinds = new Dictionary<string, Action<Recording>>
            {
                ["recorded-segment"] = r => r.OrbitSegments.Add(Seg("Duna", 1600.0, 1700.0)),
                ["predicted-segment"] = r => r.OrbitSegments.Add(Seg("Duna", 1600.0, 1700.0, predicted: true)),
                ["checkpoint"] = r => r.TrackSections.Add(new TrackSection
                {
                    referenceFrame = ReferenceFrame.Absolute, startUT = 1600.0, endUT = 1700.0,
                    checkpoints = new List<OrbitSegment> { Seg("Duna", 1600.0, 1700.0) },
                }),
                ["orbital-checkpoint-section"] = r => r.TrackSections.Add(new TrackSection
                {
                    referenceFrame = ReferenceFrame.OrbitalCheckpoint, startUT = 1600.0, endUT = 1700.0,
                    frames = new List<TrajectoryPoint> { Pt("Duna", 1600.0), Pt("Duna", 1700.0) },
                }),
                ["relative-section"] = r => r.TrackSections.Add(Frames(ReferenceFrame.Relative, "Duna", 1600.0, 1700.0)),
                ["terminal-orbit"] = r =>
                {
                    r.TerminalStateValue = TerminalState.Orbiting;
                    r.TerminalOrbitBody = "Duna";
                },
            };
            foreach (var kv in kinds)
            {
                Line l = EligibleLine();
                kv.Value(l.Descent);
                Assert.True(OrbitArrivalTurn.ReasonPieceHasConic == Decide(Inputs(l)), kv.Key + ": " + Decide(Inputs(l)));
            }
            // A terminal orbit on a piece that ends Landed is not drawn: not a conic.
            Line landed = EligibleLine();
            landed.Surface.TerminalOrbitBody = "Duna";
            Assert.Null(Decide(Inputs(landed)));
        }

        [Fact]
        public void Eligibility_RelativeSectionOnTheTransferMember_AfterTheArrival()
        {
            Line l = EligibleLine();
            l.Tm.TrackSections.Add(Frames(ReferenceFrame.Relative, "Duna", 1100.0, 1200.0));
            Assert.Equal(OrbitArrivalTurn.ReasonRelativeSection, Decide(Inputs(l)));
            // Before the arrival it is not in the turned part.
            Line before = EligibleLine();
            before.Tm.TrackSections.Add(Frames(ReferenceFrame.Relative, "Sun", 100.0, 200.0));
            Assert.Null(Decide(Inputs(before)));
        }

        [Fact]
        public void Eligibility_MemberAtTarget_AndDebrisInOrbitAtTarget()
        {
            Line l = EligibleLine();
            var other = new Recording { RecordingId = "other", RecordedVesselGuid = "g2" };
            other.TrackSections.Add(Frames(ReferenceFrame.Absolute, "Duna", 1100.0, 1200.0));
            var members = l.Members;
            members.Add(other);
            Assert.Equal(OrbitArrivalTurn.ReasonMemberAtTarget, Decide(Inputs(l, members)));

            // Decision D2 (todo REAIM-LANDING-DROPPED-STAGE-TURN, owner ruling 2026-12-20): a stage
            // left in orbit at the target while the ship lands is turned with the ship when the
            // engine draws it on this unit's clock (its loop-sync parent is a member). It used to
            // decline the landing (debris-in-orbit-at-target).
            Line d = EligibleLine();
            var stage = new Recording { RecordingId = "stage", LoopSyncParentIdx = 0 };
            stage.OrbitSegments.Add(Seg("Duna", 1100.0, 1900.0));
            stage.TerminalStateValue = TerminalState.Orbiting;
            stage.TerminalOrbitBody = "Duna";
            var linked = Inputs(d, riders: new List<Recording> { stage });
            linked.MemberIndices = new[] { 0, 1, 2 };
            var outcome = new OrbitArrivalTurn.LandingRiderOutcome();
            Assert.Null(OrbitArrivalTurn.DecideLandingEligibility(linked, outcome));
            Assert.Equal(new[] { "stage" }, outcome.TurnedRiderIds.ToArray());
            Assert.Null(outcome.DeclinedRiderId);

            // The same stage on no clock of this unit cannot be turned: today's look, named.
            var unlinked = Inputs(EligibleLine(), riders: new List<Recording> { stage });
            var unlinkedOutcome = new OrbitArrivalTurn.LandingRiderOutcome();
            Assert.Equal(OrbitArrivalTurn.ReasonDebrisUnlinked,
                OrbitArrivalTurn.DecideLandingEligibility(unlinked, unlinkedOutcome));
            Assert.Equal("stage", unlinkedOutcome.DeclinedRiderId);
            Assert.Empty(unlinkedOutcome.TurnedRiderIds);
        }

        // ---- a transfer member that itself comes down on a predicted ground tail (todo
        // REAIM-LANDING-TURN-PREDICTED-TAIL-DOUBLE-TURN) ----

        private const double DunaMu = 3.0136321e11;
        private const double DunaTouchdownUT = 1500.0;

        /// <summary>A predicted Duna fall from the SOI entry to the ground: an inclined,
        /// eccentric conic with its periapsis under the surface.</summary>
        private static OrbitSegment DunaFall(bool predicted = true)
            => new OrbitSegment
            {
                bodyName = "Duna", startUT = Arr, endUT = DunaTouchdownUT, isPredicted = predicted,
                semiMajorAxis = 330000.0, eccentricity = 0.12, inclination = 37.5,
                longitudeOfAscendingNode = 3.25, argumentOfPeriapsis = 71.0,
                meanAnomalyAtEpoch = 2.6, epoch = Arr,
            };

        /// <summary>The line is the transfer member alone: its Sun leg to the arrival, then a
        /// predicted Duna fall ending Landed on Duna (the shape a scene-exit tail would write).</summary>
        private static Recording PredictedLandingMember(TerminalState terminal = TerminalState.Landed)
        {
            var tm = new Recording { RecordingId = "tm", RecordedVesselGuid = "g1" };
            tm.OrbitSegments.Add(Seg("Sun", 0.0, Arr));
            tm.OrbitSegments.Add(DunaFall());
            tm.TerminalStateValue = terminal;
            tm.TerminalPosition = new SurfacePosition { body = "Duna", latitude = 1.0, longitude = 2.0 };
            return tm;
        }

        [Fact]
        public void Eligibility_PredictedGroundTailOnTheTransferMember_Declines()
        {
            Recording tm = PredictedLandingMember();
            var line = new Line { Tm = tm, Descent = null, Surface = null };
            Assert.Equal(OrbitArrivalTurn.ReasonPredictedGroundTail,
                Decide(Inputs(line, members: new List<Recording> { tm })));
            Recording splashed = PredictedLandingMember(TerminalState.Splashed);
            Assert.Equal(OrbitArrivalTurn.ReasonPredictedGroundTail,
                Decide(Inputs(new Line { Tm = splashed }, members: new List<Recording> { splashed })));

            // The same fall recorded (not predicted): the playback never turns it with the
            // planet, so only the window's psi turns it and the gate admits it.
            Recording recorded = PredictedLandingMember();
            recorded.OrbitSegments[1] = DunaFall(predicted: false);
            Assert.Null(Decide(Inputs(new Line { Tm = recorded }, members: new List<Recording> { recorded })));

            // A predicted Duna segment on a transfer member the line continues past (an
            // unterminated chain piece) is not a ground-ending tail: the playback turns it by psi
            // only, like the rest of the arrival, and the gate admits it.
            Line chain = EligibleLine();
            chain.Tm.OrbitSegments[1] = new OrbitSegment
            {
                bodyName = "Duna", startUT = Arr, endUT = 1500.0, isPredicted = true,
                semiMajorAxis = 1e6, eccentricity = 0.1, epoch = Arr,
            };
            Assert.False(GhostPlaybackLogic.IsGroundEndingPredictedTail(chain.Tm, chain.Tm.OrbitSegments[1]));
            Assert.Null(Decide(Inputs(chain)));
        }

        /// <summary>The gate's copy of the R4b rule answers like the playback's own
        /// (<see cref="GhostPlaybackLogic.IsGroundEndingPredictedTail"/>) on every ending, a
        /// recorded final segment, a final segment about another body, and segments before and
        /// after the arrival.</summary>
        [Fact]
        public void HasGroundEndingPredictedTailAfter_IsThePlaybackRule()
        {
            var endings = new TerminalState?[]
            {
                null, TerminalState.Orbiting, TerminalState.SubOrbital, TerminalState.Docked,
                TerminalState.Destroyed, TerminalState.Landed, TerminalState.Splashed, TerminalState.Recovered,
            };
            var shapes = new List<Func<Recording>>
            {
                () => PredictedLandingMember(),
                () => { var r = PredictedLandingMember(); r.OrbitSegments[1] = DunaFall(predicted: false); return r; },
                () => { var r = PredictedLandingMember(); r.OrbitSegments.Add(Seg("Ike", 1500.0, 1600.0, predicted: true)); return r; },
                () => { var r = PredictedLandingMember(); r.OrbitSegments.Add(Seg("Duna", 1500.0, 1600.0)); return r; },
                () => { var r = PredictedLandingMember(); r.OrbitSegments.Insert(1, Seg("Duna", Arr, 1100.0, predicted: true)); return r; },
                () => { var r = new Recording(); r.OrbitSegments.Add(Seg("Duna", 100.0, 900.0, predicted: true)); return r; },
                () => new Recording(),
            };
            int checkedCount = 0;
            for (int k = 0; k < shapes.Count; k++)
            {
                foreach (TerminalState? ending in endings)
                {
                    Recording r = shapes[k]();
                    r.TerminalStateValue = ending;
                    bool want = false;
                    foreach (OrbitSegment seg in r.OrbitSegments)
                        want |= seg.endUT > Arr && GhostPlaybackLogic.IsGroundEndingPredictedTail(r, seg);
                    Assert.True(want == OrbitArrivalTurn.HasGroundEndingPredictedTailAfter(r, Arr),
                        "shape " + k + " ending " + (ending?.ToString() ?? "none") + ": playback " + want);
                    checkedCount++;
                }
            }
            Assert.Equal(shapes.Count * endings.Length, checkedCount);
            Assert.True(OrbitArrivalTurn.HasGroundEndingPredictedTailAfter(PredictedLandingMember(), Arr));
            Assert.False(OrbitArrivalTurn.HasGroundEndingPredictedTailAfter(PredictedLandingMember(), DunaTouchdownUT));
        }

        /// <summary>
        /// Why the gate declines that shape. A turned window's assembler call
        /// (<see cref="ReaimPlaybackResolver.AssembleWindowArrival"/>) turns the predicted fall by
        /// psi with the other target conics, and the playback then turns the same segment with
        /// the planet by the whole replay offset (owner ruling R4b:
        /// <see cref="GhostPlaybackLogic.ResolveTailPlanetTurnSeconds"/> on the window's
        /// <see cref="ReaimedTrajectory"/>, which delegates the Landed ending; the node turn is
        /// <see cref="GhostPlaybackLogic.TurnOrbitSegmentWithPlanet"/>, the flight's rigid turn).
        /// R4b alone puts the touchdown on its recorded spot, and the replay offset already holds
        /// the turned wait psi / 360 * T_rot, so the composed turn brings the ghost down psi east
        /// of that spot, hundreds of km off. A declined window assembles the fall bit for bit and
        /// R4b alone places it.
        /// </summary>
        [Theory]
        [InlineData(30.0, 0)]
        [InlineData(30.0, 3)]
        [InlineData(-75.0, 7)]
        public void PredictedGroundTail_ATurnedWindowWouldTurnItTwice_OffTheRecordedSpot(double psi, int window)
        {
            const double cadence = 2e7;
            TrajectoryMath.FrameTransform.RotationPeriodForTesting = b => Trot;
            try
            {
                CelestialBody duna = (CelestialBody)System.Runtime.Serialization.FormatterServices
                    .GetUninitializedObject(typeof(CelestialBody));
                Recording tm = PredictedLandingMember();
                OrbitSegment raw = tm.OrbitSegments[1];
                var plan = new ReaimMissionPlan
                {
                    TargetBody = "Duna", CommonAncestor = "Sun",
                    RecordedDepartureUT = 0.0, RecordedArrivalUT = Arr,
                };
                OrbitSegment transfer = Seg("Sun", 0.0, Arr);

                List<OrbitSegment> turnedWindow = ReaimPlaybackResolver.AssembleWindowArrival(
                    tm.OrbitSegments, transfer, plan, 0, double.NaN, double.NaN, 0.0, 0.0,
                    hasDepartureOverride: false, arrivalTurned: true, arrivalTurnDeg: psi, restitchDeg: 0.0);
                List<OrbitSegment> declinedWindow = ReaimPlaybackResolver.AssembleWindowArrival(
                    tm.OrbitSegments, transfer, plan, 0, double.NaN, double.NaN, 0.0, 0.0,
                    hasDepartureOverride: false, arrivalTurned: false, arrivalTurnDeg: 0.0, restitchDeg: 0.0);
                OrbitSegment turnedFall = turnedWindow.Single(x => x.bodyName == "Duna");
                OrbitSegment declinedFall = declinedWindow.Single(x => x.bodyName == "Duna");
                Assert.Equal(raw.longitudeOfAscendingNode, declinedFall.longitudeOfAscendingNode);
                double lanTurn = turnedFall.longitudeOfAscendingNode - raw.longitudeOfAscendingNode;
                Assert.Equal(0.0, Math.IEEERemainder(lanTurn - psi, 360.0), 9);

                // The live clock at the replayed touchdown: window * cadence later, plus the
                // turned wait at the SOI edge.
                double replayOffset = window * cadence + psi / 360.0 * Trot + (psi < 0 ? Trot : 0.0);
                var turnedTraj = new ReaimedTrajectory(tm, turnedWindow);
                var declinedTraj = new ReaimedTrajectory(tm, declinedWindow);
                double r4bTurned = GhostPlaybackLogic.ResolveTailPlanetTurnSeconds(
                    turnedTraj, turnedFall, isReplay: true,
                    playbackUT: DunaTouchdownUT, currentUT: DunaTouchdownUT + replayOffset);
                double r4bDeclined = GhostPlaybackLogic.ResolveTailPlanetTurnSeconds(
                    declinedTraj, declinedFall, isReplay: true,
                    playbackUT: DunaTouchdownUT, currentUT: DunaTouchdownUT + replayOffset);
                Assert.Equal(-replayOffset, r4bTurned, 6);
                Assert.Equal(-replayOffset, r4bDeclined, 6);

                OrbitSegment drawnTurned = GhostPlaybackLogic.TurnOrbitSegmentWithPlanet(turnedFall, r4bTurned, duna);
                OrbitSegment drawnDeclined = GhostPlaybackLogic.TurnOrbitSegmentWithPlanet(declinedFall, r4bDeclined, duna);
                OrbitSegment r4bOnly = GhostPlaybackLogic.TurnOrbitSegmentWithPlanet(raw, r4bDeclined, duna);
                Assert.True(GhostPlaybackLogic.TryComputeTailWorldOffset(
                    drawnTurned, DunaMu, DunaTouchdownUT, out Vector3d turnedSpot, out _));
                Assert.True(GhostPlaybackLogic.TryComputeTailWorldOffset(
                    drawnDeclined, DunaMu, DunaTouchdownUT, out Vector3d declinedSpot, out _));
                Assert.True(GhostPlaybackLogic.TryComputeTailWorldOffset(
                    r4bOnly, DunaMu, DunaTouchdownUT, out Vector3d recordedSpot, out _));

                // The declined window comes down where R4b alone puts the recorded fall.
                Assert.True((declinedSpot - recordedSpot).magnitude < 1e-3,
                    "declined window off the recorded spot by " + (declinedSpot - recordedSpot).magnitude + " m");
                // The turned window comes down psi round the spin axis from it.
                var pole = new Vector3d(0.0, 1.0, 0.0);
                double offDeg = GhostPlaybackLogic.SignedAngleAboutAxis(recordedSpot, turnedSpot, pole)
                    * 180.0 / Math.PI;
                double miss = (turnedSpot - recordedSpot).magnitude;
                output.WriteLine($"psi={psi.ToString("R", IC)} window={window} turnedOff={offDeg.ToString("F6", IC)}deg " +
                    $"miss={miss.ToString("F0", IC)}m");
                Assert.Equal(0.0, Math.IEEERemainder(Math.Abs(offDeg) - Math.Abs(psi), 360.0), 6);
                Assert.True(miss > 100000.0, "the composed turn misses by " + miss + " m");
            }
            finally
            {
                TrajectoryMath.FrameTransform.ResetForTesting();
            }
        }

        [Fact]
        public void Eligibility_IsReadOnlyAndRepeatable()
        {
            Line l = EligibleLine();
            var i = Inputs(l);
            string first = Decide(i);
            int segs = l.Tm.OrbitSegments.Count, pts = l.Descent.Points.Count;
            Assert.Equal(first, Decide(i));
            Assert.Equal(segs, l.Tm.OrbitSegments.Count);
            Assert.Equal(pts, l.Descent.Points.Count);
        }

        // ================================================================== the resolver seam

        [Fact]
        public void ShouldSolveLandingTurn_OnlyForALandingPlanThatIsNotAnOrbitTurn()
        {
            Assert.False(ReaimPlaybackResolver.ShouldSolveLandingTurn(new ReaimMissionPlan()));
            Assert.True(ReaimPlaybackResolver.ShouldSolveLandingTurn(new ReaimMissionPlan { LandingTurnEligible = true }));
            Assert.False(ReaimPlaybackResolver.ShouldSolveLandingTurn(
                new ReaimMissionPlan { LandingTurnEligible = true, OrbitArrivalTurnEligible = true }));
        }

        [Fact]
        public void TheWindowDigest_SeparatesALandingTurnPlanFromToday()
        {
            var plan = new ReaimMissionPlan { TargetBody = "Duna", CommonAncestor = "Sun" };
            var turned = plan;
            turned.LandingTurnEligible = true;
            var declined = plan;
            declined.LandingTurnDecline = OrbitArrivalTurn.ReasonMoonPass;
            var segs = new List<OrbitSegment> { Seg("Sun", 0.0, Arr) };
            var sched = new ReaimWindowPlanner.ReaimWindowSchedule();
            ulong a = ReaimWindowDigest.Compute(segs, plan, sched);
            Assert.NotEqual(a, ReaimWindowDigest.Compute(segs, turned, sched));
            Assert.NotEqual(a, ReaimWindowDigest.Compute(segs, declined, sched));
            var past = turned;
            past.PassedMoons = new[] { "Ike" };
            Assert.NotEqual(ReaimWindowDigest.Compute(segs, turned, sched), ReaimWindowDigest.Compute(segs, past, sched));
        }

        // ================================================================== the fixture shapes

        private sealed class Fixture
        {
            internal DescentTriggerDirectPathHazardTests.Shape Shape;
            internal GhostPlaybackLogic.LoopUnit Unit;
            internal Recording Tm;
            internal double T;
            internal readonly Dictionary<long, OrbitArrivalTurnFixtureTests.WindowOutcome> Outcomes =
                new Dictionary<long, OrbitArrivalTurnFixtureTests.WindowOutcome>();
            internal double Psi(long w)
                => Outcomes.TryGetValue(w, out var o) && o.Reason == null ? o.Shell.PsiDeg : 0.0;
        }

        // The resolver's test builder: the member's own segments stand in for the window's
        // re-aimed list (the clock reads only the angle), and the angle is the shell's own, so the
        // cached entry carries what BuildWindowSegments would put in it. With
        // <paramref name="assemble"/> the builder returns what BuildWindowSegments returns on the
        // direct path instead: its own assembler call (ReaimPlaybackResolver.AssembleWindowArrival)
        // over the member's segments, the window's turn and decline, so the cached list carries
        // the turned arrival conics the flight and the map draw (the recorded heliocentric leg
        // stands in for the window's transfer conic, which no landing cell reads).
        private static Fixture Load(string fixture, int parkRevs,
            Func<long, double> psiOverride = null, bool assemble = false,
            Action<List<Recording>, int, DescentTriggerDirectPathHazardTests.Shape> afterArrival = null)
        {
            var f = new Fixture { Shape = DescentTriggerDirectPathHazardTests.Build(fixture, parkRevs,
                DescentTriggerDirectPathHazardTests.Ending.Landing, afterArrival: afterArrival) };
            f.Unit = f.Shape.U.Unit;
            f.Tm = f.Shape.U.Committed[f.Shape.U.TransferMemberIndex];
            f.T = f.Shape.AlignPeriod;
            ReaimMissionPlan plan = f.Shape.U.Plan;
            ReaimWindowPlanner.ReaimWindowSchedule sched = f.Shape.U.Schedule;
            var k = OrbitArrivalTurnFixtureTests.Body(plan.LaunchBody);
            var t = OrbitArrivalTurnFixtureTests.Body(plan.TargetBody);
            for (long w = 0; w <= LastWindow + 1; w++)
                f.Outcomes[w] = OrbitArrivalTurnFixtureTests.SolveWindow(
                    plan, k, t, w, sched.DepartureUTForWindow(w), sched.TofSeconds);
            // A slow target's windows turn to the ground instead (LandingAim); their path round the Sun is
            // ReaimResolverStockOrbitTests.DirectLanding_TurnsItsWayInToTheGround's.
            if (plan.LandingHold.EveryWindowTurns)
                for (long w = 0; w <= LastWindow + 1; w++)
                    f.Outcomes[w] = new OrbitArrivalTurnFixtureTests.WindowOutcome
                    {
                        Window = w,
                        Shell = new OrbitArrivalTurn.ShellResult { Turned = true, PsiDeg = plan.LandingHold.GroundTurn(w) },
                        ArrivalGapMeters = 0.0,
                    };
            string tmId = f.Tm.RecordingId;
            ReaimPlaybackResolver.Shared.ResetForTesting();
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting =
                (string id, IReadOnlyList<OrbitSegment> segs, ReaimMissionPlan p,
                    ReaimWindowPlanner.ReaimWindowSchedule s, long w, out double shift) =>
                {
                    shift = 0.0;
                    if (!assemble)
                        return new List<OrbitSegment>(segs ?? new List<OrbitSegment>());
                    bool turned = f.Outcomes.TryGetValue(w, out var o) && o.Reason == null;
                    double psi = psiOverride != null ? psiOverride(w) : f.Psi(w);
                    return ReaimPlaybackResolver.AssembleWindowArrival(
                        segs, p.HeliocentricLeg, p, w, double.NaN, double.NaN, 0.0, 0.0,
                        hasDepartureOverride: false, arrivalTurned: turned, arrivalTurnDeg: psi, restitchDeg: 0.0);
                };
            ReaimPlaybackResolver.Shared.ArrivalTurnOverrideForTesting = (id, w) =>
            {
                Assert.Equal(tmId, id);
                return psiOverride != null ? psiOverride(w) : f.Psi(w);
            };
            return f;
        }

        private static GhostPlaybackLogic.LoopUnit WithoutSource(GhostPlaybackLogic.LoopUnit unit)
        {
            object boxed = unit;
            FieldInfo field = typeof(GhostPlaybackLogic.LoopUnit).GetField(
                "<ArrivalTurnSource>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field);
            field.SetValue(boxed, null);
            return (GhostPlaybackLogic.LoopUnit)boxed;
        }

        private sealed class Reading
        {
            internal double Psi, W, WTurned, Shift, ResidualDeg, TouchdownSampleUT, DrawnDescentUT, RouteLoopUT, TdLoop,
                ManifestLoopUT, SpanLoopUT, EntryLive, DrawnPsi;
            internal long RouteCycle, ManifestCycle, DrawnWindow;
        }

        /// <summary>One window of a turned unit, through every reader: the span clock at the
        /// touchdown (forward map, no bisection residue in the shift), the Tracking Station / map
        /// sample of the descent and surface pieces, the route delivery clock, the render
        /// manifest's frame, and the resolver's own window answer at the SOI entry (the angle the
        /// flight render and the map draw).</summary>
        private static Reading Read(Fixture f, GhostPlaybackLogic.LoopUnit unit, long n, string at)
        {
            var r = new Reading();
            var s = f.Shape;
            double tdGuess = DescentTriggerDirectPathHazardTests.ClockLiveAt(unit, n, s.TouchdownUT - 1.0, at);
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, tdGuess, out double tdLoop, out long c), at);
            Assert.Equal(n, c);
            r.SpanLoopUT = tdLoop;
            r.TdLoop = tdLoop;
            r.Shift = tdGuess - tdLoop;
            r.Psi = f.Psi(n);
            r.W = GhostPlaybackLogic.ComputePerLoopArrivalHoldSeconds(unit.ArrivalHoldSeconds, n, unit.CadenceSeconds, f.T);
            r.WTurned = GhostPlaybackLogic.ApplyArrivalTurnToHold(r.W, unit.ArrivalTurnSource, n, f.T);
            r.ResidualDeg = DescentTriggerDirectPathHazardTests.WrapHalf(
                360.0 * DescentTriggerDirectPathHazardTests.Mod(r.Shift, f.T) / f.T - r.Psi, 360.0);

            GhostPlaybackLogic.LoopUnitSet set = DescentTriggerDirectPathHazardTests.UnitSet(unit);
            Recording descent = s.U.Committed[s.FirstPieceIndex];
            Recording surface = s.U.Committed[s.FirstPieceIndex + 1];
            r.DrawnDescentUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                s.FirstPieceIndex, descent.StartUT, descent.EndUT, tdGuess - 0.5, set, out bool hiddenDescent);
            Assert.False(hiddenDescent, at + ": the descent piece is drawn before the touchdown");
            double surfaceProbe = tdGuess + 1.0 + 5.0;
            r.TouchdownSampleUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                s.FirstPieceIndex + 1, surface.StartUT, surface.EndUT, surfaceProbe, set, out bool hiddenSurface);
            Assert.False(hiddenSurface, at + ": the surface piece is drawn after the touchdown");

            Assert.True(RouteLoopClock.TryGetRouteLoopState(unit, tdGuess - 0.5, out r.RouteLoopUT, out r.RouteCycle, out _),
                at + ": route clock");
            GhostPlaybackLogic.SpanLoopFrame frame =
                Parsek.MapRender.RenderCompositionRecorder.ComputeUnitClockFrame(in unit, tdGuess - 0.5);
            Assert.True(frame.Resolved, at + ": manifest");
            r.ManifestLoopUT = frame.LoopUT;
            r.ManifestCycle = frame.CycleIndex;

            // The angle the drawn arrival carries: the resolver's window at the SOI entry.
            r.EntryLive = DescentTriggerDirectPathHazardTests.ClockLiveAt(unit, n, f.Shape.U.Plan.RecordedArrivalUT + 1.0, at);
            ReaimMemberKey key = unit.ResolveReaimMemberKey(f.Tm.RecordingId, f.Tm.OrbitSegments);
            Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                key, f.Tm.OrbitSegments, f.Shape.U.Plan, f.Shape.U.Schedule,
                unit.PhaseAnchorUT, unit.SpanStartUT, unit.SpanEndUT, unit.CadenceSeconds, r.EntryLive,
                out List<OrbitSegment> _, out r.DrawnWindow), at + ": drawn window");
            Assert.True(ReaimPlaybackResolver.Shared.TryGetWindowDecision(
                key, f.Tm.OrbitSegments, f.Shape.U.Plan, f.Shape.U.Schedule, r.DrawnWindow,
                out ReaimPlaybackResolver.WindowDecision d), at + ": drawn decision");
            r.DrawnPsi = d.OrbitArrivalTurnDeg;
            return r;
        }

        private void AssertOnTheSpot(Fixture f, Reading r, long n, string at)
        {
            var s = f.Shape;
            // The arrival the clock times is the arrival the flight render and the map draw.
            Assert.Equal(n, r.DrawnWindow);
            Assert.Equal(r.Psi, r.DrawnPsi);
            Assert.Equal(r.Psi, f.Unit.ArrivalTurnSource.TurnDegrees(n));
            // The planet turned psi further than whole days by the touchdown: the turned arrival
            // conics meet the body-fixed descent, which lands on its recorded spot.
            Assert.True(Math.Abs(r.ResidualDeg) < 1e-6,
                at + ": the planet stands " + r.ResidualDeg.ToString("R", IC) + " deg off the turned arrival (psi "
                + r.Psi.ToString("R", IC) + ")");
            // The hold the clock applied is W' in [0, T_rot) and never clamped.
            Assert.True(r.WTurned >= 0.0 && r.WTurned < f.T, at + ": W'=" + r.WTurned.ToString("R", IC));
            // The drawn descent and the surface piece are the recorded body-fixed samples (0 m off
            // the recorded touchdown): the map / TS sample reads the recorded UT.
            Assert.True(Math.Abs(r.TdLoop - (s.TouchdownUT - 1.0)) < 1e-2, at + ": touchdown loop UT " + r.TdLoop.ToString("R", IC));
            Assert.True(Math.Abs(r.DrawnDescentUT - (r.TdLoop - 0.5)) < 1e-6,
                at + ": drawn descent " + r.DrawnDescentUT.ToString("R", IC) + " vs " + (r.TdLoop - 0.5).ToString("R", IC));
            Assert.True(Math.Abs(r.TouchdownSampleUT - (r.TdLoop + 6.0)) < 1e-6,
                at + ": drawn surface " + r.TouchdownSampleUT.ToString("R", IC) + " vs " + (r.TdLoop + 6.0).ToString("R", IC));
            // The route delivery clock and the render manifest read the loop UT the map draws.
            Assert.Equal(n, r.RouteCycle);
            Assert.Equal(n, r.ManifestCycle);
            Assert.True(Math.Abs(r.RouteLoopUT - r.DrawnDescentUT) < 1e-6, at + ": route " + r.RouteLoopUT.ToString("R", IC));
            Assert.True(Math.Abs(r.ManifestLoopUT - r.DrawnDescentUT) < 1e-6, at + ": manifest " + r.ManifestLoopUT.ToString("R", IC));
        }

        /// <summary>
        /// Windows 0 to 20 of each direct landing shape: the builder stamps the unit landing-turn
        /// eligible and gives it the source; on every window the clock waits W' and the touchdown
        /// lands on the recorded spot with the arrival turned by the window's psi; the shell's SOI
        /// edge gap is under 10 cm on every turned window; the map / TS, the route clock and the
        /// render manifest read the same loop UT; a declined window keeps today's clock bit for bit.
        /// Red on PR C (no source: the clock ignores psi, off the spot by psi on every turned window).
        /// </summary>
        [Theory]
        [InlineData("duna-direct-recorded", 3, 0)]
        [InlineData("eve-orbit-recorded", 3, 17)]
        [InlineData("eve-orbit-recorded", 1, 17)]
        [InlineData("dres-orbit-recorded", 3, 0)]
        [InlineData("eeloo-orbit-recorded", 3, 0)]
        [InlineData("moho-orbit-recorded", 3, 0)]
        public void DirectLanding_TurnedWindows_TouchDownOnTheRecordedSpot(string fixture, int parkRevs, int expectedDeclined)
        {
            Fixture f = Load(fixture, parkRevs);
            ReaimMissionPlan plan = f.Shape.U.Plan;
            Assert.False(plan.OrbitArrivalTurnEligible);
            Assert.True(plan.LandingTurnEligible, fixture + ": " + plan.LandingTurnDecline);
            Assert.Null(plan.LandingTurnDecline);
            Assert.NotNull(f.Unit.ArrivalTurnSource);
            Assert.Equal(f.Tm.RecordingId, f.Unit.ArrivalTurnSource.MemberId);
            Assert.Same(f.Tm.OrbitSegments, f.Unit.ArrivalTurnSource.MemberSegments);
            Assert.Null(f.Unit.TransferMemberRecordingId); // the S4 / descent-trigger id stays unset
            Assert.False(f.Unit.HasDescentTrigger);

            GhostPlaybackLogic.LoopUnit today = WithoutSource(f.Unit);
            int declined = 0, turned = 0;
            var rows = new List<string>();
            for (long n = 0; n <= LastWindow; n++)
            {
                string at = fixture + " w" + n;
                OrbitArrivalTurnFixtureTests.WindowOutcome o = f.Outcomes[n];
                Reading r = Read(f, f.Unit, n, at);
                rows.Add(string.Format(IC, "w{0} {1} psi={2:F3} W={3:F1} W'={4:F1} res={5:G3}deg gap={6:G3}m",
                    n, o.Reason ?? "turned", r.Psi, r.W, r.WTurned, r.ResidualDeg, o.ArrivalGapMeters));
                AssertOnTheSpot(f, r, n, at);
                if (o.Reason == null)
                {
                    turned++;
                    Assert.True(o.ArrivalGapMeters < 0.1, at + ": SOI edge gap " + o.ArrivalGapMeters.ToString("R", IC) + " m");
                    Assert.NotEqual(0.0, r.Psi);
                }
                else
                {
                    declined++;
                    Assert.Equal(0.0, r.Psi);
                    Assert.Equal(r.W, r.WTurned);
                    // Today's unit, bit for bit, through every reader.
                    Reading t = Read(f, today, n, at + " today");
                    Assert.Equal(t.Shift, r.Shift);
                    Assert.Equal(t.SpanLoopUT, r.SpanLoopUT);
                    Assert.Equal(t.RouteLoopUT, r.RouteLoopUT);
                    Assert.Equal(t.ManifestLoopUT, r.ManifestLoopUT);
                    Assert.Equal(t.DrawnDescentUT, r.DrawnDescentUT);
                }
            }
            output.WriteLine(string.Join("\n", rows));
            Assert.True(expectedDeclined == declined, fixture + ": declined " + declined + "\n" + string.Join("\n", rows));
            Assert.Equal(LastWindow + 1, turned + declined);
        }

        // ================================================================== the hand-off (review F4)

        private static Vector3d StoredPosition(OrbitSegment seg, double mu, double ut)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(seg, mu, out var orbit));
            return orbit.GetPositionAtUT(ut);
        }

        // A body-fixed sample placed at live UT ut, in the stored element frame (z = the polar axis):
        // the inverse of TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed, inertial longitude
        // = body-fixed longitude + rotationAngle(ut).
        private static Vector3d Place(TrajectoryPoint p, in TrajectoryMath.BoundaryFrame.BodyRotation rot, double ut)
            => TrajectoryMath.BoundaryFrame.BodyFixedCartesian(
                p.latitude, p.longitude + TrajectoryMath.BoundaryFrame.RotationAngleDegAt(rot, ut), p.altitude, rot.Radius);

        // The target conic the descent starts from: the latest target-body segment ending at the seam.
        private static OrbitSegment ArcEndingAt(IReadOnlyList<OrbitSegment> segs, string body, double seam)
        {
            OrbitSegment? arc = null;
            foreach (OrbitSegment x in segs)
                if (x.bodyName == body && x.startUT < seam && Math.Abs(x.endUT - seam) < 1e-6
                    && (!arc.HasValue || x.startUT > arc.Value.startUT))
                    arc = x;
            Assert.True(arc.HasValue, body + " arc ending at " + seam.ToString("R", IC));
            return arc.Value;
        }

        private static void SetFirstSample(Recording descent, double lat, double lon, double alt)
        {
            TrackSection section = descent.TrackSections[0];
            TrajectoryPoint p = section.frames[0];
            p.latitude = lat; p.longitude = lon; p.altitude = alt;
            section.frames[0] = p;
            descent.TrackSections[0] = section;
            TrajectoryPoint q = descent.Points[0];
            q.latitude = lat; q.longitude = lon; q.altitude = alt;
            descent.Points[0] = q;
        }

        /// <summary>
        /// The hand-off the turn exists for (plan review F4), through the assembler call the flight
        /// draws (<see cref="ReaimPlaybackResolver.AssembleWindowArrival"/>, cached by the resolver)
        /// and the held clock: on windows 0 to 20 of each direct landing, the drawn deorbit conic,
        /// propagated on its own clock to the descent start, meets the descent's first body-fixed
        /// sample placed with the planet's rotation at the live UT the held clock starts the
        /// descent, within 1 m. The shape's synthetic descent starts 60 km up at (5, 30); a recorded
        /// descent starts where the arc ends, so the cell writes that point, lowered through the
        /// product's frame relation at the recorded UT, into the first sample. The sign: the
        /// conics turn by +psi about the pole (a LAN advance) and the clock waits +psi / 360 of a
        /// target day, which turns the planet by +psi under them; a flipped sign on either side
        /// misses by 2 r sin(psi) (red under both mutations, todo REAIM-LANDING-ARRIVAL-TURN).
        /// </summary>
        [Theory]
        [InlineData("duna-direct-recorded", 3)]
        [InlineData("eve-orbit-recorded", 3)]
        [InlineData("eve-orbit-recorded", 1)]
        [InlineData("dres-orbit-recorded", 3)]
        [InlineData("eeloo-orbit-recorded", 3)]
        [InlineData("moho-orbit-recorded", 3)]
        public void DirectLanding_TurnedArrivalConic_MeetsTheDescentAtTheHeldClock(string fixture, int parkRevs)
        {
            Fixture f = Load(fixture, parkRevs, assemble: true);
            DescentTriggerDirectPathHazardTests.Shape s = f.Shape;
            ReaimMissionPlan plan = s.U.Plan;
            Assert.True(plan.LandingTurnEligible, fixture + ": " + plan.LandingTurnDecline);
            Assert.NotNull(f.Unit.ArrivalTurnSource);
            Assert.False(f.Unit.HasDescentTrigger);
            string target = s.Target;
            var bodies = new OrbitArrivalTurnFixtureTests.RotatingStockBodies();
            var rot = new TrajectoryMath.BoundaryFrame.BodyRotation
            {
                BodyName = target, Radius = bodies.Radius(target), GravParameter = bodies.GravParameter(target),
                RotationPeriod = f.T, InitialRotationDeg = 37.0, Rotates = true,
            };
            Assert.True(TrajectoryMath.BoundaryFrame.IsUsable(rot));
            double mu = rot.GravParameter, seam = s.SeamUT;

            // The recorded flight: the deorbit arc ends where the descent's first sample starts.
            OrbitSegment recordedArc = ArcEndingAt(f.Tm.OrbitSegments, target, seam);
            Vector3d recordedEnd = StoredPosition(recordedArc, mu, seam);
            Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                recordedEnd, rot, seam, out double lat, out double lon, out double alt));
            Recording descent = s.U.Committed[s.FirstPieceIndex];
            SetFirstSample(descent, lat, lon, alt);
            TrajectoryPoint first = descent.TrackSections[0].frames[0];
            Assert.Equal(seam, first.ut);
            Assert.True((Place(first, rot, seam) - recordedEnd).magnitude < 1e-3, "the recorded hand-off");

            ReaimMemberKey key = f.Unit.ResolveReaimMemberKey(f.Tm.RecordingId, f.Tm.OrbitSegments);
            int turned = 0;
            double worst = 0.0;
            var rows = new List<string>();
            for (long n = 0; n <= LastWindow; n++)
            {
                string at = fixture + " w" + n;
                // The held clock: the live UT the descent starts, nudged onto the loop UT that is
                // exactly the recorded descent start (the clock runs at rate 1 after the hold).
                double held = DescentTriggerDirectPathHazardTests.DescentStartLive(s, n);
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(f.Unit, held, out double loopAtHeld, out long c), at);
                Assert.Equal(n, c);
                Assert.True(Math.Abs(loopAtHeld - seam) < 1e-3, at + ": loop UT " + loopAtHeld.ToString("R", IC));
                double handoff = held + (seam - loopAtHeld);

                // The window the flight draws at the hand-off, from the resolver's cache.
                Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                    key, f.Tm.OrbitSegments, plan, s.U.Schedule,
                    f.Unit.PhaseAnchorUT, f.Unit.SpanStartUT, f.Unit.SpanEndUT, f.Unit.CadenceSeconds, handoff - 1.0,
                    out List<OrbitSegment> drawn, out long window), at + ": drawn window");
                Assert.Equal(n, window);
                double psi = f.Psi(n);
                Assert.Equal(psi, f.Unit.ArrivalTurnSource.TurnDegrees(n));
                OrbitSegment drawnArc = ArcEndingAt(drawn, target, seam);
                Vector3d conicEnd = StoredPosition(drawnArc, mu, seam);
                Vector3d sample = Place(first, rot, handoff);
                double gap = (conicEnd - sample).magnitude;
                if (gap > worst) worst = gap;
                rows.Add(string.Format(IC, "w{0} psi={1:F3} gap={2:G3}m turnedBy={3:G3}m",
                    n, psi, gap, (conicEnd - recordedEnd).magnitude));
                Assert.True(gap < 1.0, at + ": the turned arc ends " + gap.ToString("R", IC)
                    + " m from the descent's first sample at the held clock (psi " + psi.ToString("R", IC) + ")");
                if (psi != 0.0)
                {
                    turned++;
                    // Not vacuous: the drawn arc did turn away from the recorded one.
                    Assert.True((conicEnd - recordedEnd).magnitude > 1000.0, at + ": the drawn arc is not turned");
                }
                else
                {
                    Assert.Equal(recordedArc.longitudeOfAscendingNode, drawnArc.longitudeOfAscendingNode);
                }
            }
            output.WriteLine(string.Join("\n", rows));
            Assert.True(turned > 0, fixture + ": no turned window");
            output.WriteLine(fixture + ": worst hand-off gap " + worst.ToString("R", IC) + " m over " + turned + " turned windows");
        }

        /// <summary>
        /// The two readers of a landing-turned window beside the arrival conics: the flight
        /// ghost's window (<see cref="ReaimPlaybackResolver.ResolveForFrame"/>) names the target
        /// as the body whose recorded post-arrival sections it places on (todo
        /// REAIM-SUBSTITUTED-MEMBER-FLIGHT-GHOST-STALLS), and the map's conic anchor list
        /// (<see cref="GhostMapPresence.ResolveLandingTurnedMapOrbitSegments"/> through
        /// <see cref="GhostTrajectoryPolylineRenderer.SelectLegAnchorSegments"/>) is the window's
        /// turned list, so a target leg brackets on the turned arc the map draws (todo
        /// MAP-REAIM-LANDING-LEG-UNTURNED). On an unturned window both stay on today's answer.
        /// </summary>
        [Theory]
        [InlineData("eve-orbit-recorded", 3)]
        [InlineData("duna-direct-recorded", 3)]
        public void ALandingTurnedWindow_PlacesTheRecordedSectionsAndAnchorsOnTheTurnedArc(string fixture, int parkRevs)
        {
            Fixture f = Load(fixture, parkRevs, assemble: true);
            DescentTriggerDirectPathHazardTests.Shape s = f.Shape;
            ReaimMissionPlan plan = s.U.Plan;
            Assert.True(plan.LandingTurnEligible, fixture + ": " + plan.LandingTurnDecline);
            string target = s.Target;
            double seam = s.SeamUT;
            OrbitSegment recordedArc = ArcEndingAt(f.Tm.OrbitSegments, target, seam);
            GhostPlaybackLogic.LoopUnitSet set = DescentTriggerDirectPathHazardTests.UnitSet(f.Unit);
            int member = s.U.TransferMemberIndex;
            ReaimMemberKey key = f.Unit.ResolveReaimMemberKey(f.Tm.RecordingId, f.Tm.OrbitSegments);
            int turned = 0, flat = 0;
            for (long n = 0; n <= LastWindow; n++)
            {
                string at = fixture + " w" + n;
                double held = DescentTriggerDirectPathHazardTests.DescentStartLive(s, n);
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(f.Unit, held, out double loopAtHeld, out long c), at);
                Assert.Equal(n, c);
                double live = held + (seam - loopAtHeld) - 1.0;
                bool isTurned = f.Psi(n) != 0.0;

                var window = ReaimPlaybackResolver.Shared.ResolveForFrame(
                    key, f.Tm, plan, s.U.Schedule, f.Unit.PhaseAnchorUT, f.Unit.SpanStartUT,
                    f.Unit.SpanEndUT, f.Unit.CadenceSeconds, live, out long w) as ReaimedTrajectory;
                Assert.NotNull(window);
                Assert.Equal(n, w);
                Assert.Equal(isTurned ? target : null, window.LandingTurnBodies.Planet);

                List<OrbitSegment> anchorList = GhostMapPresence.ResolveLandingTurnedMapOrbitSegments(
                    member, f.Tm.RecordingId, f.Tm.OrbitSegments, live, set, out TurnedBodies anchorBody);
                List<OrbitSegment> forTarget = GhostTrajectoryPolylineRenderer.SelectLegAnchorSegments(
                    anchorList, anchorBody, target);
                if (!isTurned)
                {
                    flat++;
                    Assert.Null(forTarget);
                    continue;
                }
                turned++;
                Assert.Equal(target, anchorBody.Planet);
                Assert.NotNull(forTarget);
                // A leg on another body keeps the recording's own segments.
                Assert.Null(GhostTrajectoryPolylineRenderer.SelectLegAnchorSegments(
                    anchorList, anchorBody, plan.CommonAncestor));
                // The anchor's before-bracket of a target leg starting at the seam is the turned
                // arc the window draws, not the recorded one.
                GhostTrajectoryPolylineRenderer.FindBracketingOrbitSegments(
                    forTarget, target, seam, seam + 10.0, out int beforeIdx, out _);
                Assert.True(beforeIdx >= 0, at + ": no before-bracket");
                OrbitSegment bracket = forTarget[beforeIdx];
                Assert.Equal(seam, bracket.endUT, 6);
                Assert.Equal(ArcEndingAt(window.OrbitSegments, target, seam).longitudeOfAscendingNode,
                    bracket.longitudeOfAscendingNode);
                Assert.NotEqual(recordedArc.longitudeOfAscendingNode, bracket.longitudeOfAscendingNode);
            }
            Assert.True(turned > 0, fixture + ": no turned window");
            output.WriteLine(fixture + ": turned=" + turned + " flat=" + flat);
        }

        /// <summary>
        /// The route delivery instant through warp catch-up
        /// (<see cref="RouteLoopClock.TryComputeSecondsToNextDockInstant"/>, the countdown the run
        /// queue fires a held window at) on a turned landing unit: on windows 0 to 20 it is the
        /// instant the turned clock reaches the touchdown, the planet turned psi past whole days
        /// there, and on a turned window it differs from today's (no source) instant.
        /// </summary>
        [Theory]
        [InlineData("eve-orbit-recorded", 3)]
        [InlineData("dres-orbit-recorded", 3)]
        [InlineData("moho-orbit-recorded", 3)]
        public void TheRouteDockInstant_ThroughWarpCatchUp_IsTheTurnedTouchdown(string fixture, int parkRevs)
        {
            Fixture f = Load(fixture, parkRevs);
            GhostPlaybackLogic.LoopUnit today = WithoutSource(f.Unit);
            double dock = f.Shape.TouchdownUT;
            int turned = 0;
            for (long n = 0; n <= LastWindow; n++)
            {
                string at = fixture + " w" + n;
                double now = f.Unit.PhaseAnchorUT + n * f.Unit.CadenceSeconds + 1.0;
                Assert.True(RouteLoopClock.TryComputeSecondsToNextDockInstant(f.Unit, now, dock, n - 1, out double sec), at);
                double instant = now + sec;
                double expected = DescentTriggerDirectPathHazardTests.ClockLiveAt(f.Unit, n, dock, at);
                Assert.True(Math.Abs(instant - expected) < 5.0 * RouteLoopClock.DockInstantToleranceSeconds,
                    at + ": dock instant " + instant.ToString("R", IC) + " vs the clock's " + expected.ToString("R", IC));
                double psi = f.Psi(n);
                double residual = DescentTriggerDirectPathHazardTests.WrapHalf(
                    360.0 * DescentTriggerDirectPathHazardTests.Mod(instant - dock, f.T) / f.T - psi, 360.0);
                Assert.True(Math.Abs(residual) < 360.0 * 5.0 * RouteLoopClock.DockInstantToleranceSeconds / f.T + 1e-6,
                    at + ": the planet stands " + residual.ToString("R", IC) + " deg off the turned arrival at delivery");
                if (psi != 0.0)
                {
                    turned++;
                    Assert.True(RouteLoopClock.TryComputeSecondsToNextDockInstant(today, now, dock, n - 1, out double secToday), at);
                    Assert.True(Math.Abs(now + secToday - instant) > 1.0, at + ": the turned instant is today's");
                }
            }
            Assert.True(turned > 0, fixture + ": no turned window");
        }

        /// <summary>
        /// The moon-pass landing (duna-one, through Ike) turns like every other landing, and its ships are aimed
        /// at Ike, which comes round with the landing place.
        /// </summary>
        [Fact]
        public void DunaOne_MoonPassLanding_Turns()
        {
            OrbitDepartureTurn.SwitchOffForTesting = true; // the unit's launch end turns
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit("duna-one-recorded");
            Assert.True(u.Plan.LandingTurnEligible, u.Plan.LandingTurnDecline);
            Assert.Equal(new[] { "Ike" }, u.Plan.PassedMoons);
            Assert.NotNull(u.Unit.ArrivalTurnSource);
        }

        /// <summary>Moho's day is 56 Kerbin days: every launch turns its way in to the ground, so none waits
        /// and none is skipped for the wait (LandingCadenceReserveTests).</summary>
        [Fact]
        public void Moho_Landing_NeverWaits()
        {
            Fixture f = Load("moho-orbit-recorded", 3);
            Assert.False(f.Unit.IsCadenceReserved);
            Assert.True(f.Shape.U.Plan.LandingTurnEligible, f.Shape.U.Plan.LandingTurnDecline);
            for (long n = 0; n <= LastWindow; n++)
                Assert.Equal(0.0, Read(f, f.Unit, n, "w" + n).WTurned);
        }

        /// <summary>A Moho window whose build fails draws the recorded way in, and its clock still takes the
        /// turn that needs no wait: there is no room for one, and the way down replays over its ground.</summary>
        [Fact]
        public void AFailedMohoWindow_StillLandsOnTheSpotWithNoWait()
        {
            Fixture f = Load("moho-orbit-recorded", 3);
            ReaimPlaybackResolver.Shared.ResetForTesting();
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting =
                (string id, IReadOnlyList<OrbitSegment> segs, ReaimMissionPlan p,
                    ReaimWindowPlanner.ReaimWindowSchedule s, long w, out double shift) =>
                    throw new InvalidOperationException("synthetic build failure");
            for (long n = 0; n <= LastWindow; n++)
            {
                double psi = f.Unit.ArrivalTurnSource.TurnDegrees(n);
                Assert.Equal(f.Shape.U.Plan.LandingHold.GroundTurn(n), psi);
                double landed = DescentTriggerDirectPathHazardTests.ClockLiveAt(f.Unit, n, f.Shape.TouchdownUT, "w" + n) - f.Shape.TouchdownUT;
                Assert.True(Math.Abs(DescentTriggerDirectPathHazardTests.WrapHalf(landed - psi / 360.0 * f.T, f.T)) < 1e-3, "w" + n);
            }
        }

        // ================================================================== W' near 0 (review note)

        /// <summary>
        /// <c>W' = (W + S) mod T_rot</c> can bring a window's hold to 0 (or a hair under a whole
        /// day). The unit-level gates read the BASE hold W0, so a turned hold of 0 is a 0-second
        /// wait, never "no hold": the touchdown still lands with the planet turned by psi, and the
        /// span, route, map and manifest clocks agree. Also a hold a nanosecond over 0 and one a
        /// nanosecond under a day.
        /// </summary>
        [Theory]
        [InlineData(0.0)]
        [InlineData(1e-9)]
        [InlineData(-1e-9)]
        public void TurnedHoldNearZero_StillLandsOnTheSpot(double targetHoldOffset)
        {
            const long n = 3;
            Fixture probe = Load("eve-orbit-recorded", 3);
            double w = GhostPlaybackLogic.ComputePerLoopArrivalHoldSeconds(
                probe.Unit.ArrivalHoldSeconds, n, probe.Unit.CadenceSeconds, probe.T);
            Assert.True(w > 0.0);
            // psi such that W + psi / 360 * T = T + offset (mod T): the turned hold sits at the wrap.
            double psi = (probe.T - w + targetHoldOffset) / probe.T * 360.0;
            Fixture f = Load("eve-orbit-recorded", 3, win => win == n ? psi : probe.Psi(win));
            f.Outcomes[n].Reason = null;
            f.Outcomes[n].Shell.PsiDeg = psi;
            Reading r = Read(f, f.Unit, n, "w'~0 " + targetHoldOffset.ToString("R", IC));
            output.WriteLine("W=" + r.W.ToString("R", IC) + " W'=" + r.WTurned.ToString("R", IC)
                + " psi=" + psi.ToString("R", IC) + " residual=" + r.ResidualDeg.ToString("R", IC));
            Assert.True(r.WTurned < 1e-6 || r.WTurned > probe.T - 1e-6, "W' " + r.WTurned.ToString("R", IC));
            AssertOnTheSpot(f, r, n, "w'~0");
            // The clock is continuous and monotone through the SOI edge (no pause, no jump back).
            double entry = DescentTriggerDirectPathHazardTests.ClockLiveAt(f.Unit, n, f.Shape.U.Plan.RecordedArrivalUT, "edge");
            double prev = double.NegativeInfinity;
            for (double ut = entry - 5.0; ut <= entry + 5.0; ut += 0.5)
            {
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(f.Unit, ut, out double loop, out long c));
                Assert.Equal(n, c);
                Assert.True(loop >= prev, "loop UT went back at " + ut.ToString("R", IC));
                Assert.True(RouteLoopClock.TryGetRouteLoopState(f.Unit, ut, out double routeLoop, out _, out _));
                Assert.Equal(loop, routeLoop);
                prev = loop;
            }
        }

        // ================================================================== determinism

        /// <summary>
        /// The window answer is the same whichever reader asks first, after a cold load and after
        /// the unit is rebuilt: the source's token is text (member id and plan digest), so a rebuilt
        /// unit reads the same cached entry, and a cold build answers what the warm one did.
        /// </summary>
        [Fact]
        public void TheTurnedClock_IsTheSame_ColdWarmRebuiltAndWhicheverReaderIsFirst()
        {
            Fixture f = Load("dres-orbit-recorded", 3);
            var reference = new List<double>();
            for (long n = 0; n <= LastWindow; n++)
            {
                Reading r = Read(f, f.Unit, n, "warm w" + n);
                reference.Add(r.Shift);
                reference.Add(r.RouteLoopUT);
            }
            string token = f.Unit.ArrivalTurnSource.Token;

            // Cold load, then the route clock reads each window first.
            ReaimPlaybackResolver.Shared.ResetForColdLoad("test");
            var routeFirst = new List<double>();
            for (long n = 0; n <= LastWindow; n++)
            {
                double edge = f.Unit.PhaseAnchorUT + n * f.Unit.CadenceSeconds + 0.5 * f.Unit.CadenceSeconds;
                RouteLoopClock.TryGetRouteLoopState(f.Unit, edge, out _, out _, out _);
                Reading r = Read(f, f.Unit, n, "route-first w" + n);
                routeFirst.Add(r.Shift);
                routeFirst.Add(r.RouteLoopUT);
            }
            Assert.Equal(reference, routeFirst);

            // The unit rebuilt from scratch (a new source object): the same token and readings.
            Fixture g = Load("dres-orbit-recorded", 3);
            Assert.Equal(token, g.Unit.ArrivalTurnSource.Token);
            var rebuilt = new List<double>();
            for (long n = 0; n <= LastWindow; n++)
            {
                Reading r = Read(g, g.Unit, n, "rebuilt w" + n);
                rebuilt.Add(r.Shift);
                rebuilt.Add(r.RouteLoopUT);
            }
            Assert.Equal(reference, rebuilt);
        }

        /// <summary>A window whose build fails answers no turn to the clock and today's look to
        /// the render together (the negative entry), so a failure never lands off the spot.</summary>
        [Fact]
        public void AFailedWindowBuild_GivesNoTurnToTheClock()
        {
            Fixture f = Load("dres-orbit-recorded", 3);
            GhostPlaybackLogic.LoopUnit today = WithoutSource(f.Unit);
            ReaimPlaybackResolver.Shared.ResetForTesting();
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting =
                (string id, IReadOnlyList<OrbitSegment> segs, ReaimMissionPlan p,
                    ReaimWindowPlanner.ReaimWindowSchedule s, long w, out double shift) =>
                    throw new InvalidOperationException("synthetic build failure");
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            Assert.Equal(0.0, f.Unit.ArrivalTurnSource.TurnDegrees(4));
            double probe = f.Unit.PhaseAnchorUT + 4.6 * f.Unit.CadenceSeconds;
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(f.Unit, probe, out double a, out long ca));
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(today, probe, out double b, out long cb));
            Assert.Equal(b, a);
            Assert.Equal(cb, ca);
        }

        // ================================================================== the build log

        [Fact]
        public void TheBuild_LogsTheLandingTurnOncePerBuild()
        {
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MissionLoopUnitBuilder.SuppressLogging = false;
            DescentTriggerDirectPathHazardTests.Build("dres-orbit-recorded", 3, DescentTriggerDirectPathHazardTests.Ending.Landing);
            Assert.Contains(logLines, l => l.Contains("[Reaim]") && l.Contains("landing turn ELIGIBLE (Kerbin->Dres)")
                && l.Contains("Trot=34800s"));
            logLines.Clear();
            OrbitArrivalTurnFixtureTests.BuildUnit("duna-one-recorded");
            Assert.Contains(logLines, l => l.Contains("[Reaim]")
                && l.Contains("landing turn ELIGIBLE (Kerbin->Duna)") && l.Contains(" passes=Ike"));
        }
    }
}
