using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Parsek.Reaim;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// W1 steps D and E2, the later-piece turn (todo REAIM-LATER-PIECE-TURN): identification of the
    /// transfer member's later pieces from stored data (one cell per decline reason), the landing
    /// switch pinned on and the parked-ship re-fly switch pinned off, the eligibility exemptions they
    /// gate, the per-window piece turn (conics, checkpoints, terminal LAN, the body-fixed shift and
    /// its sign), the wrapper's delegation, the resolver entry and its cache, the readers that see
    /// through a piece, the fail-closed rotation period, and the committed fixtures through the real
    /// builder (moho2-landing-stock: the turned conics meet the recorded body-fixed samples).
    /// </summary>
    [Collection("Sequential")]
    public class LaterPieceTurnTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private const double Arr = 1000.0;
        private const double DunaTrot = 65517.859;

        public LaterPieceTurnTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            OrbitArrivalTurn.LandingPieceSwitchOnForTesting = false;
            OrbitArrivalTurn.LandingPieceSwitchOffForTesting = false;
            OrbitArrivalTurn.ParkedReflyPieceSwitchOnForTesting = false;
            ResetResolver();
        }

        public void Dispose()
        {
            OrbitArrivalTurn.LandingPieceSwitchOnForTesting = false;
            OrbitArrivalTurn.LandingPieceSwitchOffForTesting = false;
            OrbitArrivalTurn.ParkedReflyPieceSwitchOnForTesting = false;
            ResetResolver();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
        }

        private static void ResetResolver()
        {
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting = null;
            ReaimPlaybackResolver.Shared.RestitchRotationOverrideForTesting = null;
            ReaimPlaybackResolver.Shared.ArrivalTurnOverrideForTesting = null;
            ReaimPlaybackResolver.Shared.ResetForTesting();
        }

        // ================================================================== synthetic lines

        private static string RefOf(string body)
        {
            switch (body)
            {
                case "Kerbin": case "Duna": case "Eve": return "Sun";
                case "Ike": return "Duna";
                default: return null;
            }
        }

        private static OrbitSegment Seg(string body, double start, double end, bool predicted = false, double lan = 30.0)
            => new OrbitSegment
            {
                bodyName = body, startUT = start, endUT = end, epoch = start, semiMajorAxis = 1e6,
                eccentricity = 0.1, inclination = 5.0, longitudeOfAscendingNode = lan, argumentOfPeriapsis = 45.0,
                isPredicted = predicted,
            };

        private static TrajectoryPoint Pt(string body, double ut, double lon = 2.0, double alt = 1000.0)
            => new TrajectoryPoint
            {
                ut = ut, bodyName = body, latitude = 1.0, longitude = lon, altitude = alt,
                rotation = new Quaternion(0.1f, 0.2f, 0.3f, 0.927362f),
            };

        private static TrackSection Frames(ReferenceFrame frame, string body, double start, double end,
            SegmentEnvironment env = SegmentEnvironment.ExoBallistic)
            => new TrackSection
            {
                referenceFrame = frame, environment = env, startUT = start, endUT = end,
                frames = new List<TrajectoryPoint> { Pt(body, start), Pt(body, end) },
            };

        private static Recording Rec(string id, double start, double end, string guid = "g1")
        {
            var r = new Recording { RecordingId = id, RecordedVesselGuid = guid, VesselName = "Ship" };
            r.ExplicitStartUT = start;
            r.ExplicitEndUT = end;
            return r;
        }

        // A Kerbin -> Sun -> Duna transfer member ending its own recording at 1500.
        private static Recording Tm()
        {
            Recording tm = Rec("tm", 0.0, 1500.0);
            tm.OrbitSegments.Add(Seg("Sun", 0.0, Arr));
            tm.OrbitSegments.Add(Seg("Duna", Arr, 1500.0));
            return tm;
        }

        // A landing line: a deorbit piece (a Duna conic) then a body-fixed Landed surface piece.
        private static List<Recording> LandingLine(out Recording tm)
        {
            tm = Tm();
            Recording deorbit = Rec("deorbit", 1500.0, 1600.0);
            deorbit.OrbitSegments.Add(Seg("Duna", 1500.0, 1600.0));
            Recording surface = Rec("surface", 1600.0, 2000.0);
            surface.TrackSections.Add(Frames(ReferenceFrame.Absolute, "Duna", 1600.0, 2000.0, SegmentEnvironment.Atmospheric));
            surface.Points.Add(Pt("Duna", 1600.0));
            surface.Points.Add(Pt("Duna", 2000.0, alt: 0.0));
            surface.TerminalStateValue = TerminalState.Landed;
            return new List<Recording> { tm, deorbit, surface };
        }

        // A parked-ship re-fly line: the transfer member ends in orbit at Duna, the ship is flown
        // again later from that orbit and ends in orbit again.
        private static List<Recording> ReflyLine(out Recording tm)
        {
            tm = Tm();
            tm.TerminalStateValue = TerminalState.Orbiting;
            tm.TerminalOrbitBody = "Duna";
            Recording again = Rec("again", 5000.0, 6000.0);
            again.OrbitSegments.Add(Seg("Duna", 5000.0, 6000.0, lan: 100.0));
            again.TerminalStateValue = TerminalState.Orbiting;
            again.TerminalOrbitBody = "Duna";
            again.TerminalOrbitLAN = 100.0;
            return new List<Recording> { tm, again };
        }

        // The forward step of a line whose legs follow in list order with no fence.
        private static LaterPieceForwardStep Chain(List<Recording> line, string stopAfter = null, string fence = null)
        {
            return (string id, out string f) =>
            {
                f = null;
                if (stopAfter != null && id == stopAfter)
                {
                    f = fence;
                    return null;
                }
                int i = line.FindIndex(r => r.RecordingId == id);
                return i >= 0 && i + 1 < line.Count ? line[i + 1].RecordingId : null;
            };
        }

        private static LaterPieceSet Identify(List<Recording> line, Recording tm, LaterPieceForwardStep forward = null)
            => OrbitArrivalTurn.IdentifyLaterPieces(new OrbitArrivalTurn.LaterPieceInputs
            {
                TargetBody = "Duna",
                RecordedArrivalUT = Arr,
                TransferMember = tm,
                Committed = line,
                MemberIndices = Enumerable.Range(0, line.Count).ToList(),
                Forward = forward ?? Chain(line),
                ReferenceBodyOf = RefOf,
                TargetRotationPeriodSeconds = DunaTrot,
            });

        // ================================================================== the switches

        [Fact]
        public void LandingSwitch_ShipsOn_ParkedReflySwitch_ShipsOff()
        {
            Assert.True(OrbitArrivalTurn.LandingPieceSwitch);
            Assert.False(OrbitArrivalTurn.ParkedReflyPieceSwitch);
            Assert.True(OrbitArrivalTurn.IsPieceSwitchOn(LaterPieceUse.Landing));
            Assert.False(OrbitArrivalTurn.IsPieceSwitchOn(LaterPieceUse.ParkedRefly));
            Assert.False(OrbitArrivalTurn.IsPieceSwitchOn(LaterPieceUse.None));
            // The test-only off wins over everything, the re-fly test-only on is independent.
            OrbitArrivalTurn.LandingPieceSwitchOnForTesting = true;
            OrbitArrivalTurn.LandingPieceSwitchOffForTesting = true;
            Assert.False(OrbitArrivalTurn.IsPieceSwitchOn(LaterPieceUse.Landing));
            OrbitArrivalTurn.ParkedReflyPieceSwitchOnForTesting = true;
            Assert.True(OrbitArrivalTurn.IsPieceSwitchOn(LaterPieceUse.ParkedRefly));
        }

        // catches: the last orbit of a flight, cut off as a row of its own, that stays where it was recorded while the way in
        // turns; and a ship flown again with samples, whose switch waits for a recorded flight.
        [Fact]
        public void ALaterRowOfOrbitsAlone_TurnsWithoutTheReflySwitch()
        {
            List<Recording> line = ReflyLine(out Recording tm);
            LaterPieceSet set = Identify(line, tm);
            Assert.Equal(LaterPieceUse.ParkedRefly, set.Use);
            Assert.True(OrbitArrivalTurn.IsPieceSwitchOn(set));
            Assert.True(MissionLoopUnitBuilder.SettleLaterPieces("m", set, true, false).SwitchOn);
            Assert.False(MissionLoopUnitBuilder.SettleLaterPieces("m", set, false, false).SwitchOn);
            Assert.Single(MissionLoopUnitBuilder.OrbitTurnLinePieces(set, line, out bool accepted));
            Assert.True(accepted);

            line[1].Points.Add(new TrajectoryPoint { ut = 5500.0, bodyName = "Duna", altitude = 100000.0 });
            Assert.False(OrbitArrivalTurn.IsPieceSwitchOn(Identify(line, tm)));
            line[1].Points.Clear();
            line[1].TrackSections.Add(new TrackSection
            {
                startUT = 5400.0, endUT = 5500.0, referenceFrame = ReferenceFrame.Absolute, environment = SegmentEnvironment.ExoPropulsive,
            });
            Assert.False(OrbitArrivalTurn.IsPieceSwitchOn(Identify(line, tm)));
            Assert.False(OrbitArrivalTurn.IsPieceSwitchOn(LaterPieceSet.None));
            Assert.False(OrbitArrivalTurn.IsPieceSwitchOn((LaterPieceSet)null));
        }

        // ================================================================== identification

        [Fact]
        public void Identify_NoLaterPiece_IsNone()
        {
            Recording tm = Tm();
            Assert.Same(LaterPieceSet.None, Identify(new List<Recording> { tm }, tm));
            // A member of another launch (different guid, same craft-baked pid) is not a piece.
            Recording other = Rec("other", 5000.0, 6000.0, guid: "g2");
            other.VesselPersistentId = tm.VesselPersistentId = 4242;
            other.OrbitSegments.Add(Seg("Duna", 5000.0, 6000.0));
            Assert.Same(LaterPieceSet.None, Identify(new List<Recording> { tm, other }, tm));
            // An EVA kerbal of the same launch is not a leg of the vessel.
            Recording eva = Rec("eva", 5000.0, 6000.0);
            eva.EvaCrewName = "Jeb";
            eva.OrbitSegments.Add(Seg("Duna", 5000.0, 6000.0));
            Assert.Same(LaterPieceSet.None, Identify(new List<Recording> { tm, eva }, tm));
            // A piece whose data all ends before the arrival is not a later piece.
            Recording early = Rec("early", 0.0, 500.0);
            early.OrbitSegments.Add(Seg("Kerbin", 0.0, 500.0));
            Assert.Same(LaterPieceSet.None, Identify(new List<Recording> { tm, early }, tm));
        }

        [Fact]
        public void Identify_SameLine_ByGuid_OrWithNoGuidBySameChain()
        {
            Recording tm = Tm();
            Recording p = Rec("p", 5000.0, 6000.0);
            Assert.True(OrbitArrivalTurn.IsSameVesselLine(tm, p));
            Recording upper = Rec("upper", 5000.0, 6000.0, guid: "G1");
            Assert.True(OrbitArrivalTurn.IsSameVesselLine(tm, upper)); // guids compare normalized
            Recording a = Rec("a", 0, 1, guid: null), b = Rec("b", 2, 3, guid: null);
            a.ChainId = b.ChainId = "c1";
            Assert.True(OrbitArrivalTurn.IsSameVesselLine(a, b));
            b.ChainBranch = 1;
            Assert.False(OrbitArrivalTurn.IsSameVesselLine(a, b));
        }

        [Fact]
        public void Identify_LandingLine_AcceptsBoth_TurnsOnlyTheConicPiece()
        {
            List<Recording> line = LandingLine(out Recording tm);
            LaterPieceSet set = Identify(line, tm);
            Assert.Equal(LaterPieceUse.Landing, set.Use);
            Assert.Null(set.Decline);
            Assert.True(set.Accepted);
            Assert.Equal(new[] { "deorbit", "surface" }, set.AcceptedIds);
            Assert.Equal(new[] { 1, 2 }, set.AcceptedIndices);
            Assert.Equal(new[] { "deorbit" }, set.TurnedIds);
            Assert.Equal(new[] { 1 }, set.TurnedIndices);
            Assert.Same(line[1], set.TurnedRecordings.Single());
            Assert.False(set.SwitchOn);
            Assert.Equal(DunaTrot, set.TargetRotationPeriodSeconds);
        }

        [Fact]
        public void Identify_CoastHole_DeclinesEveryPieceThatPlaybackBridges()
        {
            // A recorded conic across the hole: nothing to bridge, the piece turns.
            List<Recording> line = LandingLine(out Recording tm);
            line[1].OrbitSegments[0] = Seg("Duna", 1540.0, 1580.0);
            line[1].TrackSections.Add(Frames(ReferenceFrame.Absolute, "Duna", 1520.0, 1540.0));
            line[1].TrackSections.Add(Frames(ReferenceFrame.Absolute, "Duna", 1580.0, 1600.0));
            Assert.Null(Identify(line, tm).Decline);
            // A checkpoint section across it: the same.
            line = LandingLine(out tm);
            line[1].TrackSections.Add(Frames(ReferenceFrame.Absolute, "Duna", 1500.0, 1520.0));
            line[1].TrackSections.Add(Frames(ReferenceFrame.OrbitalCheckpoint, "Duna", 1520.0, 1580.0));
            line[1].TrackSections.Add(Frames(ReferenceFrame.Absolute, "Duna", 1580.0, 1600.0));
            Assert.Null(Identify(line, tm).Decline);
            // A body-fixed piece keeps its bridge, but the bridge is a conic: the held clock moves the
            // samples at both ends by psi and not the bridge, so the piece holds inertial data.
            line = LandingLine(out tm);
            line[2].TrackSections.Insert(0, Frames(ReferenceFrame.Absolute, "Duna", 1600.0, 1620.0));
            line[2].TrackSections[1] = Frames(ReferenceFrame.Absolute, "Duna", 1700.0, 2000.0);
            Assert.Equal(OrbitArrivalTurn.ReasonPieceCoastHole, Identify(line, tm).Decline);
            Assert.True(OrbitArrivalTurn.HoldsInertialDataAfter(line[2], "Duna", Arr, RefOf));
            // A hole that ends by the arrival, or at a body outside the target's system, is not the
            // turn's business.
            Assert.False(OrbitArrivalTurn.HoldsInertialDataAfter(line[2], "Duna", 1700.0, RefOf));
            Assert.False(OrbitArrivalTurn.HoldsInertialDataAfter(line[2], "Eve", Arr, RefOf));
            Assert.False(OrbitArrivalTurn.HasUnrecordedCoastAfter(null, "Duna", Arr, RefOf));
        }

        [Fact]
        public void Identify_ReflyLine_TurnsEveryPiece()
        {
            List<Recording> line = ReflyLine(out Recording tm);
            LaterPieceSet set = Identify(line, tm);
            Assert.Equal(LaterPieceUse.ParkedRefly, set.Use);
            Assert.Null(set.Decline);
            Assert.Equal(new[] { "again" }, set.TurnedIds);
        }

        [Fact]
        public void Identify_DeclineReasons_InOrder_WholeLineOrNothing()
        {
            var cases = new List<(string reason, Func<List<Recording>> build, Func<List<Recording>, LaterPieceForwardStep> fwd)>
            {
                (OrbitArrivalTurn.ReasonPieceNotLater, () =>
                {
                    List<Recording> l = ReflyLine(out _);
                    l[1].ExplicitStartUT = 1200.0; // starts before the transfer member ends
                    return l;
                }, null),
                (OrbitArrivalTurn.ReasonPieceUnlinked, () => ReflyLine(out _), l => Chain(l, stopAfter: "tm")),
                (OrbitArrivalTurn.ReasonPieceFence + ":undock", () => ReflyLine(out _),
                    l => Chain(l, stopAfter: "tm", fence: "undock")),
                (OrbitArrivalTurn.ReasonMoon, () =>
                {
                    List<Recording> l = ReflyLine(out _);
                    l[1].OrbitSegments.Add(Seg("Ike", 5500.0, 5600.0));
                    return l;
                }, null),
                (OrbitArrivalTurn.ReasonLeavesTarget, () =>
                {
                    List<Recording> l = ReflyLine(out _);
                    l[1].OrbitSegments.Add(Seg("Sun", 5600.0, 5700.0));
                    return l;
                }, null),
                (OrbitArrivalTurn.ReasonRelativeSection, () =>
                {
                    List<Recording> l = ReflyLine(out _);
                    l[1].TrackSections.Add(Frames(ReferenceFrame.Relative, "Duna", 5000.0, 5100.0));
                    return l;
                }, null),
                (OrbitArrivalTurn.ReasonLanding, () =>
                {
                    // Lands, then a later piece flies to orbit again: still a re-fly line.
                    List<Recording> l = ReflyLine(out _);
                    Recording landed = Rec("landed", 2000.0, 3000.0);
                    landed.TrackSections.Add(Frames(ReferenceFrame.Absolute, "Duna", 2000.0, 3000.0,
                        SegmentEnvironment.SurfaceStationary));
                    landed.TerminalStateValue = TerminalState.Landed;
                    l.Insert(1, landed);
                    return l;
                }, null),
                (OrbitArrivalTurn.ReasonNotInOrbit, () =>
                {
                    List<Recording> l = ReflyLine(out _);
                    l[1].TerminalStateValue = TerminalState.Destroyed;
                    return l;
                }, null),
                (OrbitArrivalTurn.ReasonAtmosphereOrSurface, () =>
                {
                    List<Recording> l = ReflyLine(out _);
                    l[1].TrackSections.Add(Frames(ReferenceFrame.Absolute, "Duna", 5000.0, 5100.0,
                        SegmentEnvironment.Atmospheric));
                    return l;
                }, null),
                (OrbitArrivalTurn.ReasonPieceCoastHole, () =>
                {
                    List<Recording> l = LandingLine(out _);
                    l[1].OrbitSegments[0] = Seg("Duna", 1500.0, 1520.0);
                    l[1].TrackSections.Add(Frames(ReferenceFrame.Absolute, "Duna", 1520.0, 1540.0));
                    l[1].TrackSections.Add(Frames(ReferenceFrame.Absolute, "Duna", 1580.0, 1600.0));
                    return l;
                }, null),
                (OrbitArrivalTurn.ReasonPredictedGroundTail, () =>
                {
                    List<Recording> l = LandingLine(out _);
                    l[2].OrbitSegments.Add(Seg("Duna", 1990.0, 2000.0, predicted: true));
                    return l;
                }, null),
            };
            foreach (var c in cases)
            {
                List<Recording> line = c.build();
                Recording tm = line[0];
                LaterPieceSet set = Identify(line, tm, c.fwd?.Invoke(line));
                Assert.True(c.reason == set.Decline, c.reason + " -> " + (set.Decline ?? "<accepted>"));
                Assert.False(set.Accepted);
                Assert.NotNull(set.DeclinedPieceId);
                Assert.Empty(set.AcceptedIds);
                Assert.Empty(set.TurnedIds);
                Assert.NotEmpty(set.LineIndices);
            }
        }

        [Fact]
        public void StepVesselLineForward_SequenceSwitchAndFences()
        {
            var s = new MissionStructure();
            MissionLeg Leg(string id) { var l = new MissionLeg { RecordingId = id }; s.LegsById[id] = l; return l; }
            MissionLeg a = Leg("a"), b = Leg("b"), c = Leg("c"), d = Leg("d"), e = Leg("e");
            a.SequenceNextId = "b";
            Assert.Equal("b", MissionLoopUnitBuilder.StepVesselLineForward(s, "a", out string f));
            Assert.Null(f);
            // A debris split is not a leg: no fence. Another controlled vessel leaving is one.
            a.EndBranchPointType = BranchPointType.JointBreak;
            Assert.Equal("b", MissionLoopUnitBuilder.StepVesselLineForward(s, "a", out f));
            a.BranchChildIds.Add("e");
            Assert.Null(MissionLoopUnitBuilder.StepVesselLineForward(s, "a", out f));
            Assert.Equal("split", f);
            // The vessel's own switch continuation continues the line.
            b.EndBranchPointType = BranchPointType.VesselSwitchContinuation;
            b.BranchChildIds.Add("c");
            Assert.Equal("c", MissionLoopUnitBuilder.StepVesselLineForward(s, "b", out f));
            c.EvaCrewName = "Jeb";
            Assert.Null(MissionLoopUnitBuilder.StepVesselLineForward(s, "b", out f));
            Assert.Equal("vesselswitchcontinuation", f);
            // Dock, undock, board and EVA fence even with a sequence successor.
            d.SequenceNextId = "e";
            foreach (BranchPointType t in new[] { BranchPointType.Dock, BranchPointType.Undock,
                         BranchPointType.Board, BranchPointType.EVA })
            {
                d.EndBranchPointType = t;
                Assert.Null(MissionLoopUnitBuilder.StepVesselLineForward(s, "d", out f));
                Assert.Equal(t.ToString().ToLowerInvariant(), f);
            }
            // The line's end.
            Assert.Null(MissionLoopUnitBuilder.StepVesselLineForward(s, "e", out f));
            Assert.Null(f);
        }

        // ================================================================== eligibility exemptions

        private static OrbitArrivalTurn.EligibilityInputs OrbitInputs(List<Recording> line)
            => new OrbitArrivalTurn.EligibilityInputs
            {
                TargetBody = "Duna", CommonAncestor = "Sun", RecordedArrivalUT = Arr,
                TransferMember = line[0], Members = line, ReferenceBodyOf = RefOf,
            };

        [Fact]
        public void OrbitTurn_PiecesExemptOnlyWhenGiven()
        {
            List<Recording> line = ReflyLine(out _);
            OrbitArrivalTurn.EligibilityInputs i = OrbitInputs(line);
            Assert.Equal(OrbitArrivalTurn.ReasonMemberAtTarget, OrbitArrivalTurn.DecideEligibility(i));
            i.LinePieces = new List<Recording> { line[1] };
            i.LinePiecesAccepted = true;
            Assert.Null(OrbitArrivalTurn.DecideEligibility(i));
            i.LinePiecesAccepted = false;
            Assert.Equal(OrbitArrivalTurn.ReasonPieceNotTurnable, OrbitArrivalTurn.DecideEligibility(i));
            // Another member at the target still declines first.
            Recording other = Rec("other", 5000.0, 6000.0, guid: "g2");
            other.OrbitSegments.Add(Seg("Duna", 5000.0, 6000.0));
            line.Add(other);
            i.LinePiecesAccepted = true;
            Assert.Equal(OrbitArrivalTurn.ReasonMemberAtTarget, OrbitArrivalTurn.DecideEligibility(i));
        }

        private static OrbitArrivalTurn.LandingEligibilityInputs LandingInputs(List<Recording> line)
            => new OrbitArrivalTurn.LandingEligibilityInputs
            {
                TargetBody = "Duna", CommonAncestor = "Sun", RecordedArrivalUT = Arr,
                HoldApplied = true, HoldIsPlainRotation = true, HoldSeconds = 1234.5,
                HoldAlignPeriodSeconds = DunaTrot, HoldAtUT = Arr, TargetRotationPeriodSeconds = DunaTrot,
                CompressedSpanSeconds = 1e6, CadenceSeconds = 2e7, LaunchHoldPeriodSeconds = double.NaN,
                TransferMember = line[0], Members = line, LoopRiders = new List<Recording>(),
                ReferenceBodyOf = RefOf,
            };

        [Fact]
        public void LandingTurn_TurnedPiecesExemptFromPieceHasConic_OnlyWhenGiven()
        {
            List<Recording> line = LandingLine(out _);
            OrbitArrivalTurn.LandingEligibilityInputs i = LandingInputs(line);
            Assert.Equal(OrbitArrivalTurn.ReasonPieceHasConic, OrbitArrivalTurn.DecideLandingEligibility(i));
            i.TurnedLinePieces = new List<Recording> { line[1] };
            Assert.Null(OrbitArrivalTurn.DecideLandingEligibility(i));
            // Only the listed piece is exempt.
            line[2].OrbitSegments.Add(Seg("Duna", 1700.0, 1800.0));
            Assert.Equal(OrbitArrivalTurn.ReasonPieceHasConic, OrbitArrivalTurn.DecideLandingEligibility(i));
        }

        [Fact]
        public void Builder_SettlesAndLogsTheWouldTurnLine_OnlyWhileTheSwitchIsOff()
        {
            OrbitArrivalTurn.LandingPieceSwitchOffForTesting = true;
            List<Recording> line = LandingLine(out Recording tm);
            LaterPieceSet set = Identify(line, tm);
            OrbitArrivalTurn.LandingEligibilityInputs i = LandingInputs(line);
            string decline = OrbitArrivalTurn.DecideLandingEligibility(i);
            Assert.True(MissionLoopUnitBuilder.WouldLandingTurnTakePieces(i, decline, set, line));
            LaterPieceSet off = MissionLoopUnitBuilder.SettleLaterPieces("M", set, false, true);
            Assert.Same(set, off);
            Assert.False(off.SwitchOn);
            Assert.Contains(logLines, l => l.Contains("[Reaim]") && l.Contains("later-piece switch off")
                && l.Contains("landing turn would take 1 later piece(s) [deorbit]"));

            OrbitArrivalTurn.LandingPieceSwitchOffForTesting = false;
            Assert.False(MissionLoopUnitBuilder.WouldLandingTurnTakePieces(i, decline, set, line));
            Assert.NotNull(MissionLoopUnitBuilder.LandingTurnLinePieces(set, line));
            LaterPieceSet on = MissionLoopUnitBuilder.SettleLaterPieces("M", set, true, false);
            Assert.True(on.SwitchOn);
            Assert.False(MissionLoopUnitBuilder.SettleLaterPieces("M", set, false, false).SwitchOn);
        }

        // ================================================================== the per-window turn

        [Fact]
        public void BodyFixedTurn_IsZeroForALanding_AndPsiForAnOrbitArrival()
        {
            double[] psis = { 37.0, -151.0, 179.0, 0.0 };
            foreach (double psi in psis)
            {
                // The landing's clock waits the turn (W' = (W + S) mod T), including across the wrap.
                double[] holds = { 0.0, 0.9 * DunaTrot, 0.5 * DunaTrot };
                foreach (double w in holds)
                {
                    double s = Parsek.Reaim.LandingTurnHold.TurnSeconds(psi, DunaTrot);
                    double wPrime = ((w + s) % DunaTrot + DunaTrot) % DunaTrot;
                    Assert.Equal(0.0, OrbitArrivalTurn.PieceBodyFixedTurnDeg(psi, wPrime - w, DunaTrot));
                }
                Assert.Equal(OrbitArrivalTurn.Wrap180(psi), OrbitArrivalTurn.PieceBodyFixedTurnDeg(psi, 0.0, DunaTrot), 12);
            }
            Assert.Equal(-160.0, OrbitArrivalTurn.PieceBodyFixedTurnDeg(200.0, 0.0, DunaTrot), 9);
            Assert.Equal(0.0, OrbitArrivalTurn.PieceBodyFixedTurnDeg(double.NaN, 0.0, DunaTrot));
            Assert.Equal(0.0, OrbitArrivalTurn.PieceBodyFixedTurnDeg(30.0, 100.0, double.NaN));
        }

        [Fact]
        public void TurnPieceSurface_TurnsTargetConicsAndCheckpoints_DelegatesBodyFixedOnALanding()
        {
            var segs = new List<OrbitSegment> { Seg("Duna", 1500, 1600, lan: 350.0), Seg("Ike", 1600, 1700),
                Seg("Duna", 1700, 1800, predicted: true, lan: 10.0) };
            var sections = new List<TrackSection>
            {
                new TrackSection
                {
                    referenceFrame = ReferenceFrame.OrbitalCheckpoint, startUT = 1500, endUT = 1600,
                    checkpoints = new List<OrbitSegment> { Seg("Duna", 1500, 1600, lan: 20.0) },
                },
                Frames(ReferenceFrame.Absolute, "Duna", 1600, 1700),
            };
            var points = new List<TrajectoryPoint> { Pt("Duna", 1600), Pt("Duna", 1700) };
            OrbitArrivalTurn.TurnedPieceSurface s =
                OrbitArrivalTurn.TurnPieceSurface(segs, sections, points, "Duna", 25.0, 0.0);
            Assert.Equal(15.0, s.Segments[0].longitudeOfAscendingNode, 9);
            Assert.Equal(segs[1].longitudeOfAscendingNode, s.Segments[1].longitudeOfAscendingNode);
            Assert.Equal(35.0, s.Segments[2].longitudeOfAscendingNode, 9);
            Assert.True(s.Segments[2].isPredicted);
            Assert.NotNull(s.Sections);
            Assert.Equal(45.0, s.Sections[0].checkpoints[0].longitudeOfAscendingNode, 9);
            Assert.Equal(20.0, sections[0].checkpoints[0].longitudeOfAscendingNode); // the recording is untouched
            Assert.Same(sections[1].frames, s.Sections[1].frames); // body-fixed: no turn on a landing
            Assert.Null(s.Points);

            // No target checkpoint and no body-fixed turn: the sections are delegated too.
            OrbitArrivalTurn.TurnedPieceSurface plain = OrbitArrivalTurn.TurnPieceSurface(
                segs, new List<TrackSection> { sections[1] }, points, "Duna", 25.0, 0.0);
            Assert.Null(plain.Sections);
            Assert.Null(plain.Points);
        }

        [Fact]
        public void TurnPieceSurface_OrbitArrivalShiftsBodyFixedData_OnTheTargetOnly()
        {
            var sections = new List<TrackSection>
            {
                Frames(ReferenceFrame.Absolute, "Duna", 5000, 5100),
                Frames(ReferenceFrame.Absolute, "Kerbin", 5100, 5200),
            };
            sections[0] = WithBodyFixed(sections[0]);
            var points = new List<TrajectoryPoint> { Pt("Duna", 5000, lon: 170.0), Pt("Kerbin", 5100) };
            OrbitArrivalTurn.TurnedPieceSurface s = OrbitArrivalTurn.TurnPieceSurface(
                new List<OrbitSegment>(), sections, points, "Duna", 25.0, 25.0);
            Assert.Equal(-165.0, s.Points[0].longitude, 9); // wrapped
            Assert.Equal(points[1].longitude, s.Points[1].longitude);
            Assert.Equal(27.0, s.Sections[0].frames[0].longitude, 9);
            Assert.Equal(27.0, s.Sections[0].bodyFixedFrames[0].longitude, 9);
            Assert.Same(sections[1].frames, s.Sections[1].frames);
            Assert.Equal(170.0, points[0].longitude); // the recording is untouched
        }

        private static TrackSection WithBodyFixed(TrackSection sec)
        {
            sec.bodyFixedFrames = new List<TrajectoryPoint> { Pt("Duna", sec.startUT), Pt("Duna", sec.endUT) };
            return sec;
        }

        [Fact]
        public void ShiftBodyFixedPoint_TurnsTheAttitudeWithThePosition_AboutTheBodysUpAxis()
        {
            // The sign: the body-local position at lon + D is AngleAxis(-D, up) times the one at lon,
            // so the shifted attitude keeps its pose against the local surface.
            const double R = 320000.0, D = 40.0;
            TrajectoryPoint p = Pt("Duna", 5000, lon: 12.0, alt: 5000.0);
            p.latitude = 23.0;
            TrajectoryPoint q = OrbitArrivalTurn.ShiftBodyFixedPoint(p, D);
            Assert.Equal(52.0, q.longitude, 9);
            Assert.Equal(p.latitude, q.latitude);
            Assert.Equal(p.altitude, q.altitude);
            Quaternion turn = TrajectoryMath.PureAngleAxis((float)-D, Vector3.up);
            Vector3d before = GhostCoastAttitudePlan.BodyLocalPosition(p.latitude, p.longitude, p.altitude, R);
            Vector3d after = GhostCoastAttitudePlan.BodyLocalPosition(q.latitude, q.longitude, q.altitude, R);
            Vector3 moved = TrajectoryMath.PureRotateVector(turn, new Vector3((float)before.x, (float)before.y, (float)before.z));
            Assert.True((new Vector3d(moved.x, moved.y, moved.z) - after).magnitude < 1.0,
                "position rotation sign: " + (new Vector3d(moved.x, moved.y, moved.z) - after).magnitude);
            foreach (Vector3 axis in new[] { Vector3.forward, Vector3.up, Vector3.right })
            {
                Vector3 expected = TrajectoryMath.PureRotateVector(turn, TrajectoryMath.PureRotateVector(p.rotation, axis));
                Vector3 got = TrajectoryMath.PureRotateVector(q.rotation, axis);
                Assert.True((expected - got).magnitude < 1e-5f, axis + ": " + (expected - got).magnitude);
            }
            Assert.Equal(p, OrbitArrivalTurn.ShiftBodyFixedPoint(p, 0.0));
        }

        [Fact]
        public void LanTurn_MovesBodyFixedLongitude_ByTheSameAngle_AtOneUT()
        {
            // The body-fixed turn's sign agrees with the inertial one: a LAN advance of +D is a
            // body-fixed longitude change of +D at the same UT.
            var body = EveRotation();
            OrbitSegment seg = EveConic();
            OrbitSegment turned = ReaimSegmentAssembler.RotateLanForParkRephase(seg, 40.0);
            Func<string, TrajectoryMath.BoundaryFrame.BodyRotation?> bodies = n => body;
            Assert.True(TrajectoryMath.BoundaryFrame.TryOrbitSegmentBodyFixedAtUT(
                new List<OrbitSegment> { seg }, 1200.0, bodies, out _, out double lat0, out double lon0, out _));
            Assert.True(TrajectoryMath.BoundaryFrame.TryOrbitSegmentBodyFixedAtUT(
                new List<OrbitSegment> { turned }, 1200.0, bodies, out _, out double lat1, out double lon1, out _));
            Assert.Equal(lat0, lat1, 6);
            Assert.Equal(OrbitArrivalTurn.Wrap180(lon0 + 40.0), lon1, 6);
        }

        private static TrajectoryMath.BoundaryFrame.BodyRotation EveRotation()
            => new TrajectoryMath.BoundaryFrame.BodyRotation
            {
                BodyName = "Eve", Radius = 700000.0, GravParameter = 8.1717302e12,
                RotationPeriod = 80500.0, InitialRotationDeg = 15.0, Rotates = true,
            };

        private static OrbitSegment EveConic()
            => new OrbitSegment
            {
                bodyName = "Eve", startUT = 1000.0, endUT = 1400.0, epoch = 1000.0,
                semiMajorAxis = 760000.0, eccentricity = 0.07, inclination = 12.0,
                longitudeOfAscendingNode = 30.0, argumentOfPeriapsis = 20.0, meanAnomalyAtEpoch = 0.3,
            };

        /// <summary>
        /// The E2 preview (todo REAIM-LATER-PIECE-TURN; production switch off): no committed landing
        /// has a later piece holding a target conic, so a synthetic deorbit piece stands in. The
        /// landing window waits psi / 360 of a target day, so the recorded first body-fixed sample
        /// of the surface piece replays at its recorded lat / lon; the deorbit conic turned by this
        /// file's piece turn, read at the same recorded UT in the frame of the held live UT, meets it
        /// within 1 m. The unturned conic misses it by the turn's arc.
        /// </summary>
        [Fact]
        public void E2Preview_TurnedDeorbitConicMeetsTheFirstBodyFixedSample()
        {
            TrajectoryMath.BoundaryFrame.BodyRotation eve = EveRotation();
            OrbitSegment deorbit = EveConic();
            const double seamUT = 1400.0, psi = 63.0;
            Func<string, TrajectoryMath.BoundaryFrame.BodyRotation?> bodies = n => eve;
            // The recorded first body-fixed sample of the next piece sits on the recorded conic.
            Assert.True(TrajectoryMath.BoundaryFrame.TryOrbitSegmentBodyFixedAtUT(
                new List<OrbitSegment> { deorbit }, seamUT, bodies, out _,
                out double lat, out double lon, out double alt));

            OrbitArrivalTurn.TurnedPieceSurface s = OrbitArrivalTurn.TurnPieceSurface(
                new List<OrbitSegment> { deorbit }, null, null, "Eve", psi,
                OrbitArrivalTurn.PieceBodyFixedTurnDeg(psi,
                    Parsek.Reaim.LandingTurnHold.TurnSeconds(psi, eve.RotationPeriod), eve.RotationPeriod));
            double liveUT = seamUT + Parsek.Reaim.LandingTurnHold.TurnSeconds(psi, eve.RotationPeriod);

            double Gap(OrbitSegment conic)
            {
                Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    conic, eve.GravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit));
                Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                    orbit.GetPositionAtUT(seamUT), eve, liveUT, out double la, out double lo, out double al));
                Vector3d a = GhostCoastAttitudePlan.BodyLocalPosition(lat, lon, alt, eve.Radius);
                Vector3d b = GhostCoastAttitudePlan.BodyLocalPosition(la, lo, al, eve.Radius);
                return (a - b).magnitude;
            }
            Assert.True(Gap(s.Segments[0]) < 1.0, "turned gap " + Gap(s.Segments[0]));
            Assert.True(Gap(deorbit) > 100000.0, "unturned gap " + Gap(deorbit));
        }

        // ================================================================== the wrapper

        [Fact]
        public void Wrapper_DelegatesShapeAndIdentity_TurnsTerminalLanOnTheTarget()
        {
            List<Recording> line = ReflyLine(out _);
            Recording piece = line[1];
            piece.PartEvents.Add(new PartEvent { ut = 5001.0 });
            OrbitArrivalTurn.TurnedPieceSurface s = OrbitArrivalTurn.TurnPieceSurface(
                piece.OrbitSegments, piece.TrackSections, piece.Points, "Duna", 30.0, 0.0);
            var w = new ReaimedPieceTrajectory(piece, s, 30.0, "Duna");
            Assert.Same(piece, w.Inner);
            Assert.Same(piece.Points, w.Points);
            Assert.Same(piece.TrackSections, w.TrackSections);
            Assert.Same(piece.PartEvents, w.PartEvents);
            Assert.Same(piece.FlagEvents, w.FlagEvents);
            Assert.Equal(piece.RecordingId, w.RecordingId);
            Assert.Equal(piece.StartUT, w.StartUT);
            Assert.Equal(piece.EndUT, w.EndUT);
            Assert.Equal(piece.TerminalStateValue, w.TerminalStateValue);
            Assert.True(w.HasOrbitSegments);
            Assert.Equal(130.0, w.OrbitSegments[0].longitudeOfAscendingNode, 9);
            Assert.Equal(100.0, piece.OrbitSegments[0].longitudeOfAscendingNode);
            Assert.Equal(130.0, w.TerminalOrbitLAN, 9);
            piece.TerminalOrbitBody = "Kerbin";
            Assert.Equal(100.0, w.TerminalOrbitLAN);
            Assert.Equal(100.0, new ReaimedPieceTrajectory(piece, s, 0.0, "Duna").TerminalOrbitLAN);
        }

        // ================================================================== the resolver entry

        private const double KerbinPeriod = 9203545.0, DunaPeriod = 17315400.0;
        private const double SpanStart = 1000.0, SpanEnd = 5000.0;
        private const double RecDep = 2000.0, RecArr = 5000.0, RecTof = 3000.0;

        private static ReaimWindowPlanner.ReaimWindowSchedule Schedule()
            => ReaimWindowPlanner.Plan(KerbinPeriod, DunaPeriod, RecDep, RecTof, SpanStart, SpanEnd, 100_000.0);

        private static List<OrbitSegment> TransferSegments()
            => new List<OrbitSegment>
            {
                new OrbitSegment { startUT = RecDep - 100.0, endUT = RecArr + 100.0, bodyName = "Sun", semiMajorAxis = 1.5e10 },
            };

        private static ReaimMissionPlan PlanWith(LaterPieceSet set)
            => new ReaimMissionPlan
            {
                Supported = true, LaunchBody = "Kerbin", TargetBody = "Duna", CommonAncestor = "Sun",
                RecordedDepartureUT = RecDep, RecordedArrivalUT = RecArr, RecordedTransferTofSeconds = RecTof,
                LaterPieces = set,
            };

        private static int builds;

        private static void ArmFakeBuilder(double psi)
        {
            builds = 0;
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting =
                (string id, IReadOnlyList<OrbitSegment> s, ReaimMissionPlan p, ReaimWindowPlanner.ReaimWindowSchedule sc,
                    long w, out double shift) =>
                {
                    shift = 0.0;
                    builds++;
                    return new List<OrbitSegment> { new OrbitSegment { startUT = RecDep, endUT = RecArr, bodyName = "Sun" } };
                };
            ReaimPlaybackResolver.Shared.ArrivalTurnOverrideForTesting = (id, w) => psi;
        }

        private IPlaybackTrajectory ResolvePiece(Recording piece, ReaimMissionPlan plan, out long window)
        {
            ReaimWindowPlanner.ReaimWindowSchedule sc = Schedule();
            Assert.True(sc.Valid, sc.Reason);
            List<OrbitSegment> ts = TransferSegments();
            return ReaimPlaybackResolver.Shared.ResolvePieceForFrame(
                ReaimMemberKey.Compute("tm", ts, plan, sc), ts, piece, plan, sc,
                sc.PhaseAnchorUT, SpanStart, SpanEnd, sc.CadenceSeconds, sc.FirstDepartureUT + 10.0, out window);
        }

        [Fact]
        public void Resolver_SwitchOffOrUnlisted_HandsTheRecordedPieceBack_AndCachesNothing()
        {
            ArmFakeBuilder(30.0);
            List<Recording> line = ReflyLine(out Recording tm);
            LaterPieceSet off = Identify(line, tm);
            Assert.Same(line[1], ResolvePiece(line[1], PlanWith(off), out _));
            Assert.Same(line[1], ResolvePiece(line[1], PlanWith(null), out _));
            Assert.Equal(0, ReaimPlaybackResolver.Shared.CachedWindowCount);
            Assert.Equal(0, builds);
            LaterPieceSet on = off.WithSwitch(true, new ulong[] { 7UL });
            Assert.Same(tm, ResolvePiece(tm, PlanWith(on), out _)); // not a listed piece
        }

        [Fact]
        public void Resolver_SwitchOn_TurnsThePieceByTheTransfersPsi_OncePerWindow()
        {
            ArmFakeBuilder(30.0);
            List<Recording> line = ReflyLine(out Recording tm);
            ReaimMissionPlan plan = PlanWith(Identify(line, tm).WithSwitch(true, new ulong[] { 7UL }));
            IPlaybackTrajectory a = ResolvePiece(line[1], plan, out long w0);
            var turned = Assert.IsType<ReaimedPieceTrajectory>(a);
            Assert.Equal(130.0, turned.OrbitSegments[0].longitudeOfAscendingNode, 9);
            Assert.Equal(30.0, turned.TurnDeg);
            Assert.Equal(2, ReaimPlaybackResolver.Shared.CachedWindowCount); // transfer + piece
            Assert.Contains(logLines, l => l.Contains("[Reaim]") && l.Contains("later piece turned: piece=again")
                && l.Contains("use=parked-refly") && l.Contains("psi=30") && l.Contains("bodyFixedTurn=30"));
            int lines = logLines.Count(l => l.Contains("later piece turned"));
            IPlaybackTrajectory b = ResolvePiece(line[1], plan, out long w1);
            Assert.Equal(w0, w1);
            Assert.Same(turned.OrbitSegments, b.OrbitSegments); // the cached entry
            Assert.Equal(2, ReaimPlaybackResolver.Shared.CachedWindowCount);
            Assert.Equal(1, builds);
            Assert.Equal(lines, logLines.Count(l => l.Contains("later piece turned")));
            // The map path reads the same entry by id.
            ReaimWindowPlanner.ReaimWindowSchedule sc = Schedule();
            List<OrbitSegment> ts = TransferSegments();
            Assert.True(ReaimPlaybackResolver.Shared.TryResolvePieceWindowSegments(
                ReaimMemberKey.Compute("tm", ts, plan, sc), ts, "again", plan, sc,
                sc.PhaseAnchorUT, SpanStart, SpanEnd, sc.CadenceSeconds, sc.FirstDepartureUT + 10.0,
                out List<OrbitSegment> mapSegs, out long mw));
            Assert.Equal(w0, mw);
            Assert.Same(turned.OrbitSegments, mapSegs);
        }

        [Fact]
        public void Resolver_ZeroPsiOrAMissedWindow_KeepsThePieceFaithful()
        {
            ArmFakeBuilder(0.0);
            List<Recording> line = ReflyLine(out Recording tm);
            ReaimMissionPlan plan = PlanWith(Identify(line, tm).WithSwitch(true, new ulong[] { 7UL }));
            Assert.Same(line[1], ResolvePiece(line[1], plan, out _));
            ResetResolver();
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting =
                (string id, IReadOnlyList<OrbitSegment> s, ReaimMissionPlan p, ReaimWindowPlanner.ReaimWindowSchedule sc,
                    long w, out double shift) => { shift = 0.0; return null; };
            ReaimPlaybackResolver.Shared.ArrivalTurnOverrideForTesting = (id, w) => 30.0;
            Assert.Same(line[1], ResolvePiece(line[1], plan, out _));
        }

        [Fact]
        public void Resolver_LandingPiece_TakesNoBodyFixedTurn()
        {
            ArmFakeBuilder(45.0);
            List<Recording> line = LandingLine(out Recording tm);
            Recording deorbit = line[1];
            deorbit.Points.Add(Pt("Duna", 1550.0));
            ReaimMissionPlan plan = PlanWith(Identify(line, tm).WithSwitch(true, new ulong[] { 9UL }));
            var w = Assert.IsType<ReaimedPieceTrajectory>(ResolvePiece(deorbit, plan, out _));
            Assert.Same(deorbit.Points, w.Points);
            Assert.Equal(75.0, w.OrbitSegments[0].longitudeOfAscendingNode, 9);
            Assert.Contains(logLines, l => l.Contains("later piece turned: piece=deorbit") && l.Contains("bodyFixedTurn=0 "));
        }

        // ================================================================== committed fixtures

        [Fact]
        public void Eve3LandingStock_HasTwoBodyFixedPieces_NoneTurned_AndTheUnitIsUnchanged()
        {
            MissionLoopUnitBuilder.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            OrbitArrivalTurn.LandingPieceSwitchOffForTesting = true;
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit("eve3-landing-stock",
                committed => CommittedListOptimizer.PopulateLoopSyncParentIndices(committed));
            LaterPieceSet set = u.Plan.LaterPieces;
            Assert.NotNull(set);
            Assert.Equal(LaterPieceUse.Landing, set.Use);
            Assert.Null(set.Decline);
            Assert.Equal(2, set.AcceptedIds.Length);
            Assert.Empty(set.TurnedIds);
            Assert.False(set.SwitchOn);
            Assert.True(u.Plan.LandingTurnEligible, u.Plan.LandingTurnDecline);

            // The shipped landing switch (on) changes nothing here: no piece holds a target conic.
            OrbitArrivalTurn.LandingPieceSwitchOffForTesting = false;
            OrbitArrivalTurnFixtureTests.LoadedUnit on = OrbitArrivalTurnFixtureTests.BuildUnit("eve3-landing-stock",
                committed => CommittedListOptimizer.PopulateLoopSyncParentIndices(committed));
            Assert.False(on.Plan.LaterPieces.SwitchOn);
            Assert.Equal(u.Plan.LandingTurnEligible, on.Plan.LandingTurnEligible);
            Assert.Equal(u.Plan.LandingTurnRiderIds, on.Plan.LandingTurnRiderIds);
        }

        [Fact]
        public void Eve3LandingStock_WithADeorbitConicOnAPiece_DeclinesOff_AndTurnsWithTheSwitchOn()
        {
            MissionLoopUnitBuilder.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit("eve3-landing-stock",
                committed => CommittedListOptimizer.PopulateLoopSyncParentIndices(committed));
            string pieceId = u.Plan.LaterPieces.AcceptedIds[0];
            Action<List<Recording>> addConic = committed =>
            {
                CommittedListOptimizer.PopulateLoopSyncParentIndices(committed);
                Recording p = committed.Single(r => r.RecordingId == pieceId);
                p.OrbitSegments.Add(new OrbitSegment
                {
                    bodyName = "Eve", startUT = p.StartUT, endUT = p.StartUT + 5.0, epoch = p.StartUT,
                    semiMajorAxis = 760000.0, eccentricity = 0.07, inclination = 12.0,
                });
            };

            MissionLoopUnitBuilder.SuppressLogging = false;
            OrbitArrivalTurn.LandingPieceSwitchOffForTesting = true;
            OrbitArrivalTurnFixtureTests.LoadedUnit off = OrbitArrivalTurnFixtureTests.BuildUnit("eve3-landing-stock", addConic);
            Assert.False(off.Plan.LandingTurnEligible);
            Assert.Equal(OrbitArrivalTurn.ReasonPieceHasConic, off.Plan.LandingTurnDecline);
            Assert.Equal(new[] { pieceId }, off.Plan.LaterPieces.TurnedIds);
            Assert.False(off.Plan.LaterPieces.SwitchOn);
            Assert.Contains(logLines, l => l.Contains("later-piece switch off") && l.Contains(pieceId));

            OrbitArrivalTurn.LandingPieceSwitchOffForTesting = false;
            OrbitArrivalTurnFixtureTests.LoadedUnit on = OrbitArrivalTurnFixtureTests.BuildUnit("eve3-landing-stock", addConic);
            Assert.True(on.Plan.LandingTurnEligible, on.Plan.LandingTurnDecline);
            Assert.True(on.Plan.LaterPieces.SwitchOn);
            Assert.NotEqual(0UL, on.Plan.LaterPieces.TurnedDigests.Single());
            Assert.True(on.Plan.LaterPieces.TryGetSubstitutedPiece(pieceId, out ulong digest));
            Assert.Equal(on.Plan.LaterPieces.TurnedDigests[0], digest);
        }

        [Theory]
        [InlineData("duna-direct-recorded")]
        [InlineData("dres-orbit-recorded")]
        [InlineData("eve-orbit-recorded")]
        [InlineData("moho-orbit-recorded")]
        [InlineData("jool-orbit-recorded")]
        [InlineData("eeloo-orbit-recorded")]
        public void OrbitFixtures_HaveNoLaterPiece(string fixture)
        {
            MissionLoopUnitBuilder.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(fixture);
            Assert.Equal(LaterPieceUse.None, u.Plan.LaterPieces.Use);
            Assert.False(u.Plan.LaterPieces.SwitchOn);
        }

        [Fact]
        public void InterbodyRoute_ReflyLineDeclines_PieceNotLater_AndKeepsItsReason()
        {
            MissionLoopUnitBuilder.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit("interbody-route-recorded");
            LaterPieceSet set = u.Plan.LaterPieces;
            Assert.Equal(LaterPieceUse.ParkedRefly, set.Use);
            Assert.Equal(OrbitArrivalTurn.ReasonPieceNotLater, set.Decline);
            Assert.Equal(OrbitArrivalTurn.ReasonMemberAtTarget, u.Plan.OrbitArrivalTurnDecline);
            // With the re-fly switch on the decline names the pieces instead.
            OrbitArrivalTurn.ParkedReflyPieceSwitchOnForTesting = true;
            OrbitArrivalTurnFixtureTests.LoadedUnit on = OrbitArrivalTurnFixtureTests.BuildUnit("interbody-route-recorded");
            Assert.False(on.Plan.LaterPieces.SwitchOn);
            Assert.Equal(OrbitArrivalTurn.ReasonPieceNotTurnable, on.Plan.OrbitArrivalTurnDecline);
        }
        // ================================================================== E2: readers that see a piece

        [Fact]
        public void Readers_SeeThroughATurnedPiece_ToItsRecording()
        {
            List<Recording> line = ReflyLine(out _);
            Recording piece = line[1];
            OrbitArrivalTurn.TurnedPieceSurface s = OrbitArrivalTurn.TurnPieceSurface(
                piece.OrbitSegments, piece.TrackSections, piece.Points, "Duna", 30.0, 30.0);
            var w = new ReaimedPieceTrajectory(piece, s, 30.0, "Duna");
            var window = new ReaimedTrajectory(w, new List<OrbitSegment>());

            Assert.True(ReaimedTrajectory.IsReaimWindow(w));
            Assert.True(ReaimedTrajectory.IsReaimWindow(window));
            Assert.False(ReaimedTrajectory.IsReaimWindow(piece));
            Assert.False(ReaimedTrajectory.IsReaimWindow(null));
            Assert.Same(piece, ReaimedTrajectory.UnwrapRecorded(w));
            Assert.Same(piece, ReaimedTrajectory.UnwrapRecorded(window));
            Assert.Same(piece, ReaimedTrajectory.UnwrapRecorded(piece));
            Assert.Null(ReaimedTrajectory.UnwrapRecorded(null));
            // The loop turn-back compares the recording's own section list; a re-fly piece turns
            // its sections, so only the unwrap reaches the list the bodies were built from.
            Assert.Same(piece, LoopTurnBackBodies.Unwrap(w));
            Assert.Same(piece.TrackSections, LoopTurnBackBodies.Unwrap(w).TrackSections);
            // The nozzle glow walks the recording's own chain history.
            Assert.Same(piece, GhostPlaybackLogic.ResolveNozzleGlowHistoryRecording(w));
            Assert.Same(piece, GhostPlaybackLogic.ResolveNozzleGlowHistoryRecording(window));
        }

        // ================================================================== E2: fail closed on T_rot

        [Fact]
        public void RotationPeriod_UnknownForALanding_TurnsNothing()
        {
            Assert.True(OrbitArrivalTurn.PieceTurnHasRotationPeriod(LaterPieceUse.Landing, DunaTrot));
            Assert.False(OrbitArrivalTurn.PieceTurnHasRotationPeriod(LaterPieceUse.Landing, double.NaN));
            Assert.False(OrbitArrivalTurn.PieceTurnHasRotationPeriod(LaterPieceUse.Landing, 0.0));
            Assert.False(OrbitArrivalTurn.PieceTurnHasRotationPeriod(LaterPieceUse.Landing, -5.0));
            Assert.False(OrbitArrivalTurn.PieceTurnHasRotationPeriod(LaterPieceUse.Landing, double.PositiveInfinity));
            // A re-fly line waits nothing, so it needs no period.
            Assert.True(OrbitArrivalTurn.PieceTurnHasRotationPeriod(LaterPieceUse.ParkedRefly, double.NaN));
        }

        private static LaterPieceSet IdentifyLandingWithPeriod(List<Recording> line, Recording tm, double period)
            => OrbitArrivalTurn.IdentifyLaterPieces(new OrbitArrivalTurn.LaterPieceInputs
            {
                TargetBody = "Duna", RecordedArrivalUT = Arr, TransferMember = tm, Committed = line,
                MemberIndices = Enumerable.Range(0, line.Count).ToList(), Forward = Chain(line),
                ReferenceBodyOf = RefOf, TargetRotationPeriodSeconds = period,
            });

        [Fact]
        public void Builder_LandingSetWithNoRotationPeriod_StaysOff_AndSaysWhy()
        {
            List<Recording> line = LandingLine(out Recording tm);
            LaterPieceSet nan = IdentifyLandingWithPeriod(line, tm, double.NaN);
            Assert.True(nan.Accepted);
            Assert.Single(nan.TurnedIds);
            LaterPieceSet settled = MissionLoopUnitBuilder.SettleLaterPieces("M", nan, true, false);
            Assert.False(settled.SwitchOn);
            Assert.Contains(logLines, l => l.Contains("[Reaim]") && l.Contains("later pieces not switched on")
                && l.Contains("use=landing") && l.Contains("reason=rotation-period-unknown"));
            // The same line with a known period switches on.
            Assert.True(MissionLoopUnitBuilder.SettleLaterPieces("M",
                IdentifyLandingWithPeriod(line, tm, DunaTrot), true, false).SwitchOn);
        }

        [Fact]
        public void Resolver_LandingPieceWithNoRotationPeriod_StaysFaithful()
        {
            ArmFakeBuilder(45.0);
            List<Recording> line = LandingLine(out Recording tm);
            Recording deorbit = line[1];
            ReaimMissionPlan plan = PlanWith(
                IdentifyLandingWithPeriod(line, tm, double.NaN).WithSwitch(true, new ulong[] { 9UL }));
            Assert.Same(deorbit, ResolvePiece(deorbit, plan, out _));
            Assert.Contains(logLines, l => l.Contains("[Reaim]") && l.Contains("later piece not turned: piece=deorbit")
                && l.Contains("reason=rotation-period-unknown"));
            Assert.DoesNotContain(logLines, l => l.Contains("later piece turned: piece=deorbit"));
            // Asked again in the same window: the failed build is remembered, nothing more is logged.
            int n = logLines.Count(l => l.Contains("later piece not turned"));
            Assert.Same(deorbit, ResolvePiece(deorbit, plan, out _));
            Assert.Equal(n, logLines.Count(l => l.Contains("later piece not turned")));
        }

        // ================================================================== E2: one vessel line

        [Fact]
        public void LandingDecision_ReadsTheSameVesselLineAsIdentification()
        {
            Recording tm = Tm();
            Recording sameUpper = Rec("upper", 1500.0, 1600.0, guid: "G1");
            sameUpper.OrbitSegments.Add(Seg("Duna", 1500.0, 1600.0));
            Recording eva = Rec("eva", 1500.0, 1600.0, guid: "g1");
            eva.EvaCrewName = "Jeb";
            eva.Points.Add(Pt("Duna", 1550.0));
            Recording other = Rec("other", 1500.0, 1600.0, guid: "g2");
            other.Points.Add(Pt("Duna", 1550.0));
            var members = new List<Recording> { tm, sameUpper, eva, other };
            List<Recording> pieces = OrbitArrivalTurn.LaterLinePieces(tm, members, Arr);
            foreach (Recording r in members.Where(r => !ReferenceEquals(r, tm)))
                Assert.Equal(OrbitArrivalTurn.IsSameVesselLine(tm, r), pieces.Contains(r));
            Assert.Equal(new[] { "upper" }, pieces.Select(r => r.RecordingId).ToArray());
        }

        // ================================================================== E2: the map's terminal orbit

        [Fact]
        public void MapTerminalOrbitSynthesis_IsRefusedForATurnedPiece()
        {
            MissionLoopUnitBuilder.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            OrbitArrivalTurnFixtureTests.LoadedUnit u0 = OrbitArrivalTurnFixtureTests.BuildUnit("eve3-landing-stock",
                committed => CommittedListOptimizer.PopulateLoopSyncParentIndices(committed));
            string pieceId = u0.Plan.LaterPieces.AcceptedIds[0];
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit("eve3-landing-stock",
                committed =>
                {
                    CommittedListOptimizer.PopulateLoopSyncParentIndices(committed);
                    Recording p = committed.Single(r => r.RecordingId == pieceId);
                    p.OrbitSegments.Add(new OrbitSegment
                    {
                        bodyName = "Eve", startUT = p.StartUT, endUT = p.StartUT + 5.0, epoch = p.StartUT,
                        semiMajorAxis = 760000.0, eccentricity = 0.07, inclination = 12.0,
                    });
                });
            Assert.True(u.Plan.LaterPieces.SwitchOn);
            int pieceIdx = u.Committed.FindIndex(r => r.RecordingId == pieceId);
            Assert.Contains(pieceIdx, u.Unit.MemberIndices);
            var units = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { u.Unit.OwnerIndex, u.Unit } },
                u.Unit.MemberIndices.ToDictionary(i => i, i => u.Unit.OwnerIndex));

            // A recording the synthesis would otherwise accept (same-body terminal orbit).
            var safe = new Recording { RecordingId = pieceId, TerminalOrbitBody = "Eve", TerminalOrbitSemiMajorAxis = 760000.0 };
            safe.Points.Add(Pt("Eve", 10.0));
            Assert.True(GhostMapPresence.IsTerminalOrbitSynthesisSafeForLoopMember(safe));
            Assert.True(GhostMapPresence.IsSwitchedOnLaterPiece(pieceIdx, safe, units));
            Assert.False(GhostMapPresence.IsTerminalOrbitSynthesisSafeForLoopMember(pieceIdx, safe, units));
            // The transfer member is no piece; another index is no member; no set reads the wrapper only.
            Assert.False(GhostMapPresence.IsSwitchedOnLaterPiece(u.TransferMemberIndex, u.Committed[u.TransferMemberIndex], units));
            Assert.True(GhostMapPresence.IsTerminalOrbitSynthesisSafeForLoopMember(-7, safe, units));
            Assert.True(GhostMapPresence.IsTerminalOrbitSynthesisSafeForLoopMember(pieceIdx, safe, null));
            var w = new ReaimedPieceTrajectory(safe, default(OrbitArrivalTurn.TurnedPieceSurface), 20.0, "Eve");
            Assert.False(GhostMapPresence.IsTerminalOrbitSynthesisSafeForLoopMember(-7, w, null));
            // Switched off, the same piece is a plain recording again.
            OrbitArrivalTurn.LandingPieceSwitchOffForTesting = true;
            OrbitArrivalTurnFixtureTests.LoadedUnit off = OrbitArrivalTurnFixtureTests.BuildUnit("eve3-landing-stock",
                committed => CommittedListOptimizer.PopulateLoopSyncParentIndices(committed));
            var offUnits = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { off.Unit.OwnerIndex, off.Unit } },
                off.Unit.MemberIndices.ToDictionary(i => i, i => off.Unit.OwnerIndex));
            Assert.False(GhostMapPresence.IsSwitchedOnLaterPiece(pieceIdx, safe, offUnits));
        }

        [Fact]
        public void MapLegAnchor_ATurnedPiece_AnchorsOnItsTurnedConics()
        {
            // The polyline brackets a target-body leg with ResolveLandingTurnedMapOrbitSegments'
            // list (else the recorded one). For a switched-on piece on a landing-turned window it
            // must be the same turned list the map draws, or the leg swings psi off the drawn arcs.
            MissionLoopUnitBuilder.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            OrbitArrivalTurnFixtureTests.LoadedUnit u0 = OrbitArrivalTurnFixtureTests.BuildUnit("eve3-landing-stock",
                committed => CommittedListOptimizer.PopulateLoopSyncParentIndices(committed));
            string pieceId = u0.Plan.LaterPieces.AcceptedIds[0];
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit("eve3-landing-stock",
                committed =>
                {
                    CommittedListOptimizer.PopulateLoopSyncParentIndices(committed);
                    Recording p = committed.Single(r => r.RecordingId == pieceId);
                    p.OrbitSegments.Add(new OrbitSegment
                    {
                        bodyName = "Eve", startUT = p.StartUT, endUT = p.StartUT + 5.0, epoch = p.StartUT,
                        semiMajorAxis = 760000.0, eccentricity = 0.07, inclination = 12.0,
                    });
                });
            Assert.True(u.Plan.LaterPieces.SwitchOn);
            ArmFakeBuilder(45.0);
            int pieceIdx = u.Committed.FindIndex(r => r.RecordingId == pieceId);
            Recording piece = u.Committed[pieceIdx];
            var units = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { u.Unit.OwnerIndex, u.Unit } },
                u.Unit.MemberIndices.ToDictionary(i => i, i => u.Unit.OwnerIndex));
            double ut = u.Unit.ReaimSchedule.Value.FirstDepartureUT + 10.0;
            // The landing turn leaves the S4 transfer id unset; the pieces carry their own link.
            Assert.Null(u.Unit.TransferMemberRecordingId);
            Assert.Equal(u.Committed[u.TransferMemberIndex].RecordingId, u.Unit.LaterPieceTransferRecordingId);
            Assert.Same(u.Committed[u.TransferMemberIndex].OrbitSegments, u.Unit.LaterPieceTransferSegments);

            List<OrbitSegment> drawn = GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                pieceIdx, pieceId, piece.OrbitSegments, ut, units);
            Assert.NotSame(piece.OrbitSegments, drawn);
            List<OrbitSegment> anchor = GhostMapPresence.ResolveLandingTurnedMapOrbitSegments(
                pieceIdx, pieceId, piece.OrbitSegments, ut, units, out TurnedBodies body);
            Assert.Same(drawn, anchor);
            Assert.Equal("Eve", body.Planet);
            Assert.Equal(piece.OrbitSegments[piece.OrbitSegments.Count - 1].longitudeOfAscendingNode + 45.0,
                anchor[anchor.Count - 1].longitudeOfAscendingNode, 6);

            // The flight scene's substitution reads the same link: it swaps the piece alone.
            var trajectories = u.Committed.Select(r => (IPlaybackTrajectory)r).ToList();
            Assert.Equal(1, ParsekFlightPlaybackHost.SubstituteLaterPieces(u.Unit, ut, trajectories));
            Assert.IsType<ReaimedPieceTrajectory>(trajectories[pieceIdx]);
            for (int i = 0; i < trajectories.Count; i++)
                if (i != pieceIdx)
                    Assert.Same(u.Committed[i], trajectories[i]);

            // Switched off, no piece list is offered: the leg keeps the recorded conics (as drawn).
            OrbitArrivalTurn.LandingPieceSwitchOffForTesting = true;
            OrbitArrivalTurnFixtureTests.LoadedUnit off = OrbitArrivalTurnFixtureTests.BuildUnit("eve3-landing-stock",
                committed => CommittedListOptimizer.PopulateLoopSyncParentIndices(committed));
            var offUnits = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { off.Unit.OwnerIndex, off.Unit } },
                off.Unit.MemberIndices.ToDictionary(i => i, i => off.Unit.OwnerIndex));
            Recording offPiece = off.Committed[pieceIdx];
            trajectories = off.Committed.Select(r => (IPlaybackTrajectory)r).ToList();
            Assert.Equal(0, ParsekFlightPlaybackHost.SubstituteLaterPieces(off.Unit, ut, trajectories));
            Assert.Null(GhostMapPresence.ResolveLandingTurnedMapOrbitSegments(
                pieceIdx, pieceId, offPiece.OrbitSegments, ut, offUnits, out TurnedBodies offBody));
            Assert.True(offBody.IsNone);
        }

        [Fact]
        public void TrackingStationRefresh_TurnedPieceGetsNoTerminalOrbitRescue()
        {
            var rec = new Recording { RecordingId = "piece", TerminalOrbitBody = "Eve", TerminalOrbitSemiMajorAxis = 760000.0 };
            rec.ExplicitStartUT = 0.0;
            rec.ExplicitEndUT = 100.0;
            rec.Points.Add(Pt("Eve", 0.0));
            rec.Points.Add(Pt("Eve", 100.0));
            GhostMapPresence.ResolveTrackingStationRefreshRemovalReason(
                rec, false, true, false, false, false, 50.0, 50.0, 30.0, rec.OrbitSegments,
                out bool accept);
            Assert.True(accept);
            GhostMapPresence.ResolveTrackingStationRefreshRemovalReason(
                rec, false, true, false, false, false, 50.0, 50.0, 30.0, rec.OrbitSegments,
                out bool acceptPiece, turnedLaterPiece: true);
            Assert.False(acceptPiece);
        }

        // ================================================================== E2: moho2-landing-stock

        private const string Moho2 = "moho2-landing-stock";
        private const double MohoTrot = 1210000.0;

        // Stock Moho. InitialRotationDeg 190 puts the recorded conics on the recorded body-fixed
        // samples (2.2 m, the recording's own seam), every other value misses by tens of km.
        private static TrajectoryMath.BoundaryFrame.BodyRotation MohoRotation()
            => new TrajectoryMath.BoundaryFrame.BodyRotation
            {
                BodyName = "Moho", Radius = 250000.0, GravParameter = 1.6860938e11,
                RotationPeriod = MohoTrot, InitialRotationDeg = 190.0, Rotates = true,
            };

        private static List<Recording> LoadMoho2(out Recording tm, out RecordingTree tree)
        {
            OptimizerRepeatPassSweepTests.Reset();
            OptimizerRepeatPassSweepTests.LoadFixture(
                System.IO.Path.Combine(FixtureCorpus.HarnessSavesRoot(), Moho2));
            List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
            tree = RecordingStore.CommittedTrees.Single();
            tm = committed.Single(r => !r.IsDebris && r.OrbitSegments.Any(s => s.bodyName == "Sun")
                && r.OrbitSegments.Any(s => s.bodyName == "Moho"));
            return committed;
        }

        private static double MohoArrival(Recording tm)
            => tm.OrbitSegments.First(s => s.bodyName == "Moho").startUT;

        private static LaterPieceSet IdentifyMoho2(List<Recording> committed, Recording tm, RecordingTree tree)
        {
            var bodies = new OrbitArrivalTurnFixtureTests.RotatingStockBodies();
            MissionStructure structure = MissionStructureBuilder.Build(tree);
            return OrbitArrivalTurn.IdentifyLaterPieces(new OrbitArrivalTurn.LaterPieceInputs
            {
                TargetBody = "Moho", RecordedArrivalUT = MohoArrival(tm), TransferMember = tm, Committed = committed,
                MemberIndices = Enumerable.Range(0, committed.Count).Where(i => !committed[i].IsDebris).ToList(),
                Forward = (string id, out string fence) => MissionLoopUnitBuilder.StepVesselLineForward(structure, id, out fence),
                ReferenceBodyOf = b => bodies.ReferenceBodyName(b),
                TargetRotationPeriodSeconds = bodies.RotationPeriod("Moho"),
            });
        }

        [Fact]
        public void Moho2LandingStock_StaysFaithful_ItsTransferLeavesAFiveRevSolarPark()
        {
            MissionLoopUnitBuilder.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            List<Recording> committed = LoadMoho2(out Recording tm, out _);
            var bodies = new OrbitArrivalTurnFixtureTests.RotatingStockBodies();
            List<ReaimLoiterCompressor.LoiterRun> sunRuns = ReaimLoiterCompressor
                .DetectRuns(tm.OrbitSegments, bodies.GravParameter).Where(r => r.BodyName == "Sun").ToList();
            Assert.Single(sunRuns);
            Assert.Equal(5, sunRuns[0].WholeRevs);
            Assert.True(sunRuns[0].WholeRevs > ReaimLoiterCompressor.DefaultKeepRevs);
            int transferIdx = tm.OrbitSegments.FindIndex(s => s.bodyName == "Sun" && s.startUT > sunRuns[0].EndUT - 1.0);
            Assert.True(transferIdx > 0);
            Assert.False(ReaimClassifier.IsHeliocentricParkingDeparture(
                tm.OrbitSegments, transferIdx, "Kerbin", "Sun", bodies));
            // Through the real builder: no tree builds a re-aim unit (the loop stays faithful).
            MissionLoopUnitBuilder.SuppressLogging = false;
            var ex = Assert.ThrowsAny<Exception>(() => OrbitArrivalTurnFixtureTests.BuildUnit(Moho2,
                c => CommittedListOptimizer.PopulateLoopSyncParentIndices(c)));
            Assert.Contains("no tree built an engaged re-aim unit", ex.Message);
            Assert.Contains(logLines, l => l.Contains("heliocentric parking orbit or mid-course correction"));
        }

        [Fact]
        public void Moho2LandingStock_LandingLine_TurnsItsTwoConicPieces_AndTheStageThatFliesOffAgain()
        {
            MissionLoopUnitBuilder.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            List<Recording> committed = LoadMoho2(out Recording tm, out RecordingTree tree);
            LaterPieceSet set = IdentifyMoho2(committed, tm, tree);
            Assert.Equal(LaterPieceUse.Landing, set.Use);
            Assert.Null(set.Decline);
            Assert.Equal(new[] { "fc85fc82", "073f1920", "f8fbe03c", "bbdc6f08" },
                set.AcceptedIds.Select(id => id.Substring(0, 8)).ToArray());
            Assert.Equal(new[] { "073f1920", "f8fbe03c" }, set.TurnedIds.Select(id => id.Substring(0, 8)).ToArray());

            // The landing decision with the hold and the room granted, so only the line decides.
            CommittedListOptimizer.PopulateLoopSyncParentIndices(committed);
            double arr = MohoArrival(tm);
            List<int> idx = Enumerable.Range(0, committed.Count).Where(i => !committed[i].IsDebris).ToList();
            var bodies = new OrbitArrivalTurnFixtureTests.RotatingStockBodies();
            OrbitArrivalTurn.LandingEligibilityInputs Inputs() => new OrbitArrivalTurn.LandingEligibilityInputs
            {
                TargetBody = "Moho", CommonAncestor = "Sun", RecordedArrivalUT = arr, MemberIndices = idx,
                Members = idx.Select(i => committed[i]).ToList(), LoopRiders = committed.Where(r => r.IsDebris).ToList(),
                ReferenceBodyOf = b => bodies.ReferenceBodyName(b), TransferMember = tm,
                HoldApplied = true, HoldIsPlainRotation = true, HoldSeconds = 1000.0, HoldAlignPeriodSeconds = MohoTrot,
                HoldAtUT = arr, TargetRotationPeriodSeconds = MohoTrot, CompressedSpanSeconds = 1e6, CadenceSeconds = 1e8,
                LaunchHoldPeriodSeconds = double.NaN,
                TurnedLinePieces = MissionLoopUnitBuilder.LandingTurnLinePieces(set, committed),
            };
            var rider = new OrbitArrivalTurn.LandingRiderOutcome();
            // Its dropped stage leaves Moho again; it turns with the ship as long as it is there.
            Assert.Null(OrbitArrivalTurn.DecideLandingEligibility(Inputs(), rider));
            Assert.Contains(rider.TurnedRiderIds, id => id.StartsWith("b3f026e6"));
            OrbitArrivalTurn.LandingPieceSwitchOffForTesting = true;
            Assert.Equal(OrbitArrivalTurn.ReasonPieceHasConic, OrbitArrivalTurn.DecideLandingEligibility(Inputs()));
        }

        // Every target conic of the two turned pieces against its neighbouring recorded body-fixed
        // samples (the last before its start, the first after its end), in windows 0..20: the conic
        // turned by psi_N and read at the held clock (recorded UT + psi_N / 360 of a Moho day) sits
        // where the recorded conic sat on the planet (under 1 m), so it meets the samples exactly as
        // the recording did (2.2 m, under 3 m); the unturned conic at the held clock misses them by
        // the turn's arc. The samples themselves are delegated, so the touchdown stands on its
        // recorded spot.
        [Fact]
        public void Moho2LandingStock_TurnedConicsMeetTheRecordedSamples_InEveryWindow()
        {
            MissionLoopUnitBuilder.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            List<Recording> committed = LoadMoho2(out Recording tm, out RecordingTree tree);
            LaterPieceSet set = IdentifyMoho2(committed, tm, tree);
            int seams = AssertTurnedConicsMeetTheRecordedSamples(committed, set, MohoRotation(), 3.0);
            Assert.True(seams >= 20 * 8, "seams " + seams);
            // The touchdown: the surface piece is not turned, its recorded spot is what plays.
            Recording surface = committed.Single(r => r.RecordingId == set.AcceptedIds[3]);
            Assert.Equal(TerminalState.Landed, surface.TerminalStateValue);
            Assert.DoesNotContain(surface.RecordingId, set.TurnedIds);
        }

        // The seam check itself, over windows 0..20 (psi -170..170), for every turned piece of a
        // landing set. Returns the number of conic / sample seams read.
        private static int AssertTurnedConicsMeetTheRecordedSamples(List<Recording> committed, LaterPieceSet set,
            TrajectoryMath.BoundaryFrame.BodyRotation target, double seamLimitMeters)
        {
            Vector3d BodyFixed(OrbitSegment conic, double ut, double clockUT)
            {
                Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    conic, target.GravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit));
                Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                    orbit.GetPositionAtUT(ut), target, clockUT, out double la, out double lo, out double al));
                return GhostCoastAttitudePlan.BodyLocalPosition(la, lo, al, target.Radius);
            }

            int seams = 0;
            for (int n = 0; n <= 20; n++)
            {
                double psi = -170.0 + 17.0 * n;
                if (psi == 0.0)
                    continue;
                double hold = Parsek.Reaim.LandingTurnHold.TurnSeconds(psi, target.RotationPeriod);
                Assert.Equal(0.0, OrbitArrivalTurn.PieceBodyFixedTurnDeg(psi, hold, target.RotationPeriod));
                foreach (string id in set.TurnedIds)
                {
                    Recording piece = committed.Single(r => r.RecordingId == id);
                    OrbitArrivalTurn.TurnedPieceSurface s = OrbitArrivalTurn.TurnPieceSurface(
                        piece.OrbitSegments, piece.TrackSections, piece.Points, target.BodyName, psi,
                        OrbitArrivalTurn.PieceBodyFixedTurnDeg(psi, hold, target.RotationPeriod));
                    var w = new ReaimedPieceTrajectory(piece, s, psi, target.BodyName);
                    Assert.Same(piece.Points, w.Points);
                    // The sections are a copy only because their on-rails checkpoints turn; every
                    // body-fixed frame list is the recorded one.
                    Assert.Equal(piece.TrackSections.Count, w.TrackSections.Count);
                    var conics = new List<(OrbitSegment rec, OrbitSegment turned)>();
                    for (int k = 0; k < piece.TrackSections.Count; k++)
                    {
                        TrackSection rs = piece.TrackSections[k], ts = w.TrackSections[k];
                        Assert.Same(rs.frames, ts.frames);
                        Assert.Same(rs.bodyFixedFrames, ts.bodyFixedFrames);
                        if (rs.checkpoints != null)
                            for (int c = 0; c < rs.checkpoints.Count; c++)
                                if (rs.checkpoints[c].bodyName == target.BodyName)
                                    conics.Add((rs.checkpoints[c], ts.checkpoints[c]));
                    }
                    for (int k = 0; k < piece.OrbitSegments.Count; k++)
                        if (piece.OrbitSegments[k].bodyName == target.BodyName)
                            conics.Add((piece.OrbitSegments[k], w.OrbitSegments[k]));
                    foreach ((OrbitSegment rec, OrbitSegment turned) in conics)
                    {
                        Assert.Equal(OrbitArrivalTurn.Wrap180(rec.longitudeOfAscendingNode + psi),
                            OrbitArrivalTurn.Wrap180(turned.longitudeOfAscendingNode), 6);
                        TrajectoryPoint? prev = piece.Points.Where(p => p.ut <= rec.startUT + 1e-6)
                            .Select(p => (TrajectoryPoint?)p).LastOrDefault();
                        TrajectoryPoint? next = piece.Points.Where(p => p.ut >= rec.endUT - 1e-6)
                            .Select(p => (TrajectoryPoint?)p).FirstOrDefault();
                        foreach (TrajectoryPoint? sample in new[] { prev, next })
                        {
                            Assert.True(sample.HasValue, "conic without a neighbouring sample in " + id);
                            TrajectoryPoint pt = sample.Value;
                            Assert.Equal(target.BodyName, pt.bodyName);
                            double live = pt.ut + hold;
                            Vector3d at = GhostCoastAttitudePlan.BodyLocalPosition(pt.latitude, pt.longitude, pt.altitude, target.Radius);
                            Vector3d recorded = BodyFixed(rec, pt.ut, pt.ut);
                            Vector3d turnedHeld = BodyFixed(turned, pt.ut, live);
                            double move = (turnedHeld - recorded).magnitude;
                            double seam = (turnedHeld - at).magnitude;
                            Assert.True(move < 1.0, $"{id} window {n} psi {psi}: turned conic moved {move} m");
                            Assert.True(seam < seamLimitMeters, $"{id} window {n} psi {psi}: seam gap {seam} m");
                            Assert.True((BodyFixed(rec, pt.ut, live) - at).magnitude > 1000.0,
                                $"{id} window {n}: the unturned conic should miss the held sample");
                            seams++;
                        }
                    }
                }
            }
            return seams;
        }

        // ================================================================== E2: duna-direct-landing-recorded

        private const string DunaLanding = "duna-direct-landing-recorded";

        // The recorded Duna landing (B17L 2026-12-21_2208) through the real builder: its deorbit row
        // holds two on-rails Duna conics between recorded samples. The unit is ELIGIBLE with that
        // row turned, and the turned conics meet the samples in every window (5 m: the recording's own
        // seam is 3.3 m); with the switch off
        // the same unit declines on the row's conics.
        [Fact]
        public void DunaDirectLanding_DeorbitRowIsTurned_AndItsConicsMeetTheRecordedSamples()
        {
            MissionLoopUnitBuilder.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(DunaLanding);
            LaterPieceSet set = u.Plan.LaterPieces;
            Assert.Equal(LaterPieceUse.Landing, set.Use);
            Assert.True(set.SwitchOn);
            Assert.True(u.Plan.LandingTurnEligible, u.Plan.LandingTurnDecline);
            Assert.NotNull(u.Unit.ArrivalTurnSource);
            Assert.Equal(new[] { "3d48ea63", "969581eb", "b0fe960c" },
                set.AcceptedIds.Select(id => id.Substring(0, 8)).ToArray());
            Assert.Equal(new[] { "3d48ea63" }, set.TurnedIds.Select(id => id.Substring(0, 8)).ToArray());

            List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
            var duna = new TrajectoryMath.BoundaryFrame.BodyRotation
            {
                BodyName = "Duna", Radius = 320000.0, GravParameter = 3.0136321e11,
                RotationPeriod = 65517.859, InitialRotationDeg = 90.0, Rotates = true,
            };
            Assert.True(AssertTurnedConicsMeetTheRecordedSamples(committed, set, duna, 5.0) >= 20 * 8);

            OrbitArrivalTurn.LandingPieceSwitchOffForTesting = true;
            OrbitArrivalTurnFixtureTests.LoadedUnit off = OrbitArrivalTurnFixtureTests.BuildUnit(DunaLanding);
            Assert.Equal(OrbitArrivalTurn.ReasonPieceHasConic, off.Plan.LandingTurnDecline);
        }

        // A long coast's on-rails section also holds frames, and the flight scene draws that kind
        // from its conic with the loop's planet turn. On a turned piece the conic already carries
        // psi, which is that planet turn over the held clock: both together draw the ghost at 2 psi.
        [Theory]
        [InlineData(-120.0)]
        [InlineData(-30.0)]
        [InlineData(45.0)]
        [InlineData(90.0)]
        public void ATurnedPiecesCheckpointConic_IsDrawnWhereItWasRecorded_TurnedOnce(double psi)
        {
            MissionLoopUnitBuilder.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            List<Recording> committed = LoadMoho2(out Recording tm, out RecordingTree tree);
            LaterPieceSet set = IdentifyMoho2(committed, tm, tree);
            double hold = Parsek.Reaim.LandingTurnHold.TurnSeconds(psi, MohoTrot);
            var coupled = new HashSet<string>(StringComparer.Ordinal);
            foreach (Recording r in committed)
                GhostPlaybackLogic.CollectSurfaceCoupledBodies(r, coupled, null);
            Assert.Contains("Moho", coupled);
            var bodies = new LoopTurnBackBodies(coupled, null, null);

            int checkedConics = 0;
            foreach (string id in set.TurnedIds)
            {
                Recording piece = committed.Single(r => r.RecordingId == id);
                var w = new ReaimedPieceTrajectory(piece, OrbitArrivalTurn.TurnPieceSurface(
                    piece.OrbitSegments, piece.TrackSections, piece.Points, "Moho", psi, 0.0), psi, "Moho");
                foreach (TrackSection sec in w.TrackSections.Where(s => s.checkpoints != null))
                    foreach (OrbitSegment turned in sec.checkpoints.Where(c => c.bodyName == "Moho"))
                    {
                        OrbitSegment rec = piece.TrackSections.Where(s => s.checkpoints != null)
                            .SelectMany(s => s.checkpoints).Single(c => c.startUT == turned.startUT && c.bodyName == "Moho");
                        double ut = turned.startUT;
                        // The engine's stamp, then both readers of it: the draw and the watch camera.
                        var state = new GhostPlaybackState();
                        GhostPlaybackLogic.StampLoopTurnBack(state, bodies, ut + hold,
                            ReaimedPieceTrajectory.TurnedConicBodiesOf(w));
                        LoopTurnBack draw = GhostPlaybackLogic.BeginLoopTurnBackPlacement(state, ut);
                        Assert.Equal(0.0, ParsekFlightGhostPositioner.ResolveCheckpointOrbitTurnSeconds(draw, "Moho"));
                        Assert.Equal(0.0, ParsekFlightGhostPositioner.ResolveCheckpointOrbitTurnSeconds(
                            ParsekFlightGhostPositioner.WorldPositionLoopTurnBack(state, ut), "Moho"));
                        // Over the ground: the conic's turn less the planet's own spin over the hold.
                        double shift = turned.longitudeOfAscendingNode - rec.longitudeOfAscendingNode
                            - 360.0 * hold / MohoTrot;
                        Assert.Equal(0.0, OrbitArrivalTurn.Wrap180(shift), 6);
                        // The body stamp is what does it: unstamped, the loop turn is still there,
                        // and another body of the same placement keeps it.
                        GhostPlaybackLogic.StampLoopTurnBack(state, bodies, ut + hold,
                            ReaimedPieceTrajectory.TurnedConicBodiesOf(piece));
                        Assert.Equal(-hold, ParsekFlightGhostPositioner.ResolveCheckpointOrbitTurnSeconds(
                            GhostPlaybackLogic.BeginLoopTurnBackPlacement(state, ut), "Moho").Seconds, 3);
                        checkedConics++;
                    }
            }
            Assert.True(checkedConics >= 4, "conics " + checkedConics);
        }
    }
}
