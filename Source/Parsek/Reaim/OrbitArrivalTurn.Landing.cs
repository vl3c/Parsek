using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// The LANDING half of the arrival turn (W1 landings PR E1, owner rulings 2026-12-19): a looped
    /// re-aimed DIRECT landing turns its arrival like an orbit arrival does (the window's leg ends
    /// on the target's SOI shell, the recorded arrival conics are turned by psi_N about the spin
    /// axis), and the clock waits psi_N / 360 of a target day longer at the SOI edge, so the planet
    /// turns by the same psi_N before the body-fixed descent replays and the ghost touches down on
    /// its recorded spot (<c>GhostPlaybackLogic.ApplyArrivalTurnToHold</c>). The turn and the wait
    /// come from ONE cached window answer (<see cref="ReaimPlaybackResolver.WindowDecision"/>
    /// <c>OrbitArrivalTurnDeg</c>), so a declined or failed window gives 0 to both.
    ///
    /// <para><see cref="DecideLandingEligibility"/> is the once-per-build structural gate. Every
    /// inertial piece the turn does not reach would replay unturned against a turned arrival, and
    /// every clock the turn does not move would land off the spot, so the gate admits only a unit
    /// whose arrival is wholly carried by the transfer member's conics and body-fixed data:
    /// a direct transfer about the system root; the vessel line ending Landed or Splashed on the
    /// target; a single-period rotation hold at the SOI edge (the only hold the turn moves); no
    /// descent trigger; room in the cadence for a whole extra target day; no moon pass; later
    /// pieces of the line body-fixed only; nothing else of the unit (another member, or a dropped
    /// stage still in orbit) at the target after the arrival. Pure.</para>
    /// </summary>
    internal static partial class OrbitArrivalTurn
    {
        // ---- landing-turn eligibility reasons (DecideLandingEligibility, fixed order; the shared
        // ones are the orbit turn's constants) ----
        internal const string ReasonNotLanding = "not-landing";
        internal const string ReasonNoRotationHold = "no-rotation-hold";
        internal const string ReasonDescentTrigger = "descent-trigger";
        internal const string ReasonNoRoom = "no-room";
        internal const string ReasonMoonPass = "moon-pass";
        internal const string ReasonPieceHasConic = "piece-has-conic";
        internal const string ReasonDebrisInOrbitAtTarget = "debris-in-orbit-at-target";
        internal const string ReasonPredictedGroundTail = "predicted-ground-tail";

        /// <summary>The rotation hold must sit at the recorded SOI entry (the turn's wait is added
        /// there, before any turned or body-fixed data replays).</summary>
        internal const double HoldAtArrivalToleranceSeconds = 1e-6;

        internal struct LandingEligibilityInputs
        {
            public string TargetBody;
            public string CommonAncestor;
            public double RecordedArrivalUT;
            public bool DepartedFromHeliocentricPark;
            /// <summary>The descent trigger engaged or the S4 landing restitch was stamped.</summary>
            public bool DescentTriggerEngaged;
            public bool HasStation;
            public int ConstrainedMoonCount;
            public bool DropMode;
            /// <summary>The unit's final arrival hold: applied, a plain rotation hold (not station,
            /// joint or moon configuration), its align period and where it sits.</summary>
            public bool HoldApplied;
            public bool HoldIsPlainRotation;
            public double HoldSeconds;
            public double HoldAlignPeriodSeconds;
            public double HoldAtUT;
            /// <summary>The target's rotation period (T_rot).</summary>
            public double TargetRotationPeriodSeconds;
            /// <summary>The loop's active span after the loiter cuts, its cadence, and the launch
            /// body's rotation period when the launch hold is engaged (NaN otherwise).</summary>
            public double CompressedSpanSeconds;
            public double CadenceSeconds;
            public double LaunchHoldPeriodSeconds;
            public Recording TransferMember;
            public IReadOnlyList<Recording> Members;
            public IReadOnlyList<Recording> LoopRiders;
            public Func<string, string> ReferenceBodyOf;
        }

        /// <summary>
        /// Null when the looped landing may be turned, else the FIRST failing reason in this fixed
        /// order: no transfer member; a transfer not about the system root; a solar parking
        /// departure (the parking path keeps today's look); the vessel line (the transfer member
        /// and its later pieces of the same vessel) not ending Landed or Splashed on the target; a
        /// destination station; Drop mode; a loop anchor on any member; no plain single-period
        /// rotation hold of the target's day at the recorded SOI entry; the descent trigger;
        /// no room for a whole extra target day (<c>compressedSpan + T_rot (+ T_launch) &gt;
        /// cadence</c>); a moon pass (a constrained moon, or line data on a moon of the target after
        /// the arrival); line data after the arrival off the destination system; a later piece of
        /// the line holding inertial data (an orbit segment, a section checkpoint, a terminal orbit
        /// in flight, a Relative section: the turn reaches only the transfer member's conics); a
        /// Relative section on the transfer member after the arrival; a predicted segment of the
        /// transfer member after the arrival that ends on the ground (the assembler turns it by
        /// psi with the other target conics, and the flight, Space Center and map playback turn a
        /// looped ground-ending predicted tail with the planet by the whole replay offset, owner
        /// ruling R4b, an offset that already holds the turned wait, so the two turns would add
        /// and the ghost would come down psi east of its recorded spot); another member holding any
        /// data in the destination system after the arrival; a loop rider (a dropped stage or
        /// debris) holding inertial data there (body-fixed debris rides the clock unchanged and
        /// stays on its recorded ground track). Pure.
        /// </summary>
        internal static string DecideLandingEligibility(in LandingEligibilityInputs i)
        {
            Recording tm = i.TransferMember;
            if (tm == null || string.IsNullOrEmpty(i.TargetBody))
                return ReasonNoTransferMember;
            if (!IsSystemRoot(i.CommonAncestor, i.ReferenceBodyOf))
                return ReasonNotHeliocentric;
            if (i.DepartedFromHeliocentricPark)
                return ReasonSolarPark;

            string target = i.TargetBody;
            double arr = i.RecordedArrivalUT;
            List<Recording> pieces = LaterLinePieces(tm, i.Members, arr);
            if (!LineEndsOnTargetSurface(tm, pieces, target))
                return ReasonNotLanding;
            if (i.HasStation)
                return ReasonStation;
            if (i.DropMode)
                return ReasonDropMode;
            if (i.Members != null)
            {
                for (int m = 0; m < i.Members.Count; m++)
                {
                    if (i.Members[m] != null && i.Members[m].LoopAnchorVesselId != 0)
                        return ReasonLoopAnchor;
                }
            }
            if (!HoldIsTargetDayAtArrival(i))
                return ReasonNoRotationHold;
            if (i.DescentTriggerEngaged)
                return ReasonDescentTrigger;
            if (!HasRoomForATargetDay(i))
                return ReasonNoRoom;

            if (i.ConstrainedMoonCount > 0
                || LineHasDataOnMoon(tm, pieces, target, arr, i.ReferenceBodyOf))
                return ReasonMoonPass;
            if (LineLeavesDestination(tm, pieces, target, arr, i.ReferenceBodyOf))
                return ReasonLeavesTarget;
            for (int p = 0; p < pieces.Count; p++)
            {
                if (HoldsInertialDataAfter(pieces[p], target, arr, i.ReferenceBodyOf))
                    return ReasonPieceHasConic;
            }
            if (tm.TrackSections != null)
            {
                for (int t = 0; t < tm.TrackSections.Count; t++)
                {
                    TrackSection sec = tm.TrackSections[t];
                    if (sec.endUT > arr && sec.referenceFrame == ReferenceFrame.Relative)
                        return ReasonRelativeSection;
                }
            }
            if (HasGroundEndingPredictedTailAfter(tm, arr))
                return ReasonPredictedGroundTail;
            if (i.Members != null)
            {
                for (int m = 0; m < i.Members.Count; m++)
                {
                    Recording other = i.Members[m];
                    if (other == null || ReferenceEquals(other, tm) || ContainsReference(pieces, other))
                        continue;
                    if (HoldsDestinationDataAfter(other, target, arr, i.ReferenceBodyOf))
                        return ReasonMemberAtTarget;
                }
            }
            if (i.LoopRiders != null)
            {
                for (int r = 0; r < i.LoopRiders.Count; r++)
                {
                    Recording rider = i.LoopRiders[r];
                    if (rider == null || ReferenceEquals(rider, tm))
                        continue;
                    if (HoldsInertialDataAfter(rider, target, arr, i.ReferenceBodyOf))
                        return ReasonDebrisInOrbitAtTarget;
                }
            }
            return null;
        }

        /// <summary>True when <paramref name="tm"/> holds a predicted orbit segment ending after
        /// <paramref name="arrivalUT"/> that the playback turns with the planet (owner ruling R4b):
        /// the recording ends Destroyed, Landed or Splashed and its final orbit segment is a
        /// predicted one about the segment's body. The same rule as
        /// <c>GhostPlaybackLogic.IsGroundEndingPredictedTail</c>, which the flight, Space Center
        /// and map tail turns read on the re-aimed window (it delegates the ending); kept here as
        /// a copy so the re-aim rules do not call into the playback type, and held equal to it by
        /// <c>LandingTurnTests</c>. Pure.</summary>
        internal static bool HasGroundEndingPredictedTailAfter(Recording tm, double arrivalUT)
        {
            List<OrbitSegment> segs = tm?.OrbitSegments;
            if (segs == null || segs.Count == 0)
                return false;
            TerminalState? terminal = tm.TerminalStateValue;
            if (terminal != TerminalState.Destroyed
                && terminal != TerminalState.Landed
                && terminal != TerminalState.Splashed)
                return false;
            int finalIdx = 0;
            for (int s = 1; s < segs.Count; s++)
            {
                if (segs[s].endUT >= segs[finalIdx].endUT)
                    finalIdx = s;
            }
            OrbitSegment final = segs[finalIdx];
            if (!final.isPredicted)
                return false;
            for (int s = 0; s < segs.Count; s++)
            {
                OrbitSegment seg = segs[s];
                if (seg.isPredicted && seg.endUT > arrivalUT
                    && string.Equals(seg.bodyName, final.bodyName, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        /// <summary>The members other than <paramref name="tm"/> that continue its vessel line past
        /// the arrival: the same recorded vessel guid (or, with no guid, the same chain), with data
        /// after <paramref name="arrivalUT"/>. Pure.</summary>
        internal static List<Recording> LaterLinePieces(
            Recording tm, IReadOnlyList<Recording> members, double arrivalUT)
        {
            var pieces = new List<Recording>();
            if (tm == null || members == null)
                return pieces;
            for (int m = 0; m < members.Count; m++)
            {
                Recording r = members[m];
                if (r == null || ReferenceEquals(r, tm) || !SameVesselLine(tm, r))
                    continue;
                if (LastDataUT(r) > arrivalUT)
                    pieces.Add(r);
            }
            return pieces;
        }

        private static bool SameVesselLine(Recording a, Recording b)
        {
            if (!string.IsNullOrEmpty(a.RecordedVesselGuid) || !string.IsNullOrEmpty(b.RecordedVesselGuid))
                return string.Equals(a.RecordedVesselGuid, b.RecordedVesselGuid, StringComparison.Ordinal);
            return !string.IsNullOrEmpty(a.ChainId)
                && string.Equals(a.ChainId, b.ChainId, StringComparison.Ordinal)
                && a.ChainBranch == b.ChainBranch;
        }

        private static bool ContainsReference(List<Recording> list, Recording r)
        {
            for (int k = 0; k < list.Count; k++)
                if (ReferenceEquals(list[k], r))
                    return true;
            return false;
        }

        /// <summary>True when the line's last piece (the latest data) ends Landed or Splashed on
        /// <paramref name="target"/>. Pure.</summary>
        internal static bool LineEndsOnTargetSurface(Recording tm, IReadOnlyList<Recording> pieces, string target)
        {
            Recording last = tm;
            double lastUT = LastDataUT(tm);
            if (pieces != null)
            {
                for (int p = 0; p < pieces.Count; p++)
                {
                    double ut = LastDataUT(pieces[p]);
                    if (ut > lastUT)
                    {
                        lastUT = ut;
                        last = pieces[p];
                    }
                }
            }
            if (last.TerminalStateValue != TerminalState.Landed && last.TerminalStateValue != TerminalState.Splashed)
                return false;
            return string.Equals(EndBodyOf(last), target, StringComparison.Ordinal);
        }

        private static string EndBodyOf(Recording rec)
        {
            if (rec.TerminalPosition.HasValue && !string.IsNullOrEmpty(rec.TerminalPosition.Value.body))
                return rec.TerminalPosition.Value.body;
            string body = null;
            double best = double.NegativeInfinity;
            if (rec.Points != null && rec.Points.Count > 0)
            {
                TrajectoryPoint p = rec.Points[rec.Points.Count - 1];
                best = p.ut;
                body = p.bodyName;
            }
            if (rec.TrackSections != null)
            {
                for (int t = 0; t < rec.TrackSections.Count; t++)
                {
                    List<TrajectoryPoint> f = rec.TrackSections[t].frames;
                    if (rec.TrackSections[t].referenceFrame == ReferenceFrame.Absolute
                        && f != null && f.Count > 0 && f[f.Count - 1].ut > best)
                    {
                        best = f[f.Count - 1].ut;
                        body = f[f.Count - 1].bodyName;
                    }
                }
            }
            return body;
        }

        private static bool HoldIsTargetDayAtArrival(in LandingEligibilityInputs i)
        {
            double t = i.TargetRotationPeriodSeconds;
            if (!i.HoldApplied || !i.HoldIsPlainRotation)
                return false;
            if (!(i.HoldSeconds > 0.0) || double.IsInfinity(i.HoldSeconds))
                return false;
            if (double.IsNaN(t) || double.IsInfinity(t) || t <= 0.0)
                return false;
            if (i.HoldAlignPeriodSeconds != t)
                return false;
            return !double.IsNaN(i.HoldAtUT)
                && Math.Abs(i.HoldAtUT - i.RecordedArrivalUT) <= HoldAtArrivalToleranceSeconds;
        }

        /// <summary>Room for the longest turned wait: <c>compressedSpan + T_rot + T_launch &lt;=
        /// cadence</c> (T_launch when the launch hold is engaged), the same fence the direct-path
        /// descent trigger uses, so the span clock never clamps a turned hold. Pure.</summary>
        private static bool HasRoomForATargetDay(in LandingEligibilityInputs i)
        {
            double tLaunch = double.IsNaN(i.LaunchHoldPeriodSeconds) || double.IsInfinity(i.LaunchHoldPeriodSeconds)
                || i.LaunchHoldPeriodSeconds <= 0.0
                ? 0.0 : i.LaunchHoldPeriodSeconds;
            if (double.IsNaN(i.CompressedSpanSeconds) || double.IsNaN(i.CadenceSeconds)
                || double.IsInfinity(i.CadenceSeconds) || i.CadenceSeconds <= 0.0)
                return false;
            return i.CompressedSpanSeconds + i.TargetRotationPeriodSeconds + tLaunch <= i.CadenceSeconds;
        }

        private static bool IsMoonOf(string body, string target, Func<string, string> referenceBodyOf)
        {
            if (string.IsNullOrEmpty(body) || string.Equals(body, target, StringComparison.Ordinal))
                return false;
            return referenceBodyOf != null
                && string.Equals(referenceBodyOf(body), target, StringComparison.Ordinal);
        }

        private static bool LineHasDataOnMoon(Recording tm, List<Recording> pieces, string target,
            double arrivalUT, Func<string, string> referenceBodyOf)
        {
            if (AnyBodyAfter(tm, arrivalUT, b => IsMoonOf(b, target, referenceBodyOf)))
                return true;
            for (int p = 0; p < pieces.Count; p++)
                if (AnyBodyAfter(pieces[p], arrivalUT, b => IsMoonOf(b, target, referenceBodyOf)))
                    return true;
            return false;
        }

        private static bool LineLeavesDestination(Recording tm, List<Recording> pieces, string target,
            double arrivalUT, Func<string, string> referenceBodyOf)
        {
            Func<string, bool> outside = b => !string.IsNullOrEmpty(b)
                && !InDestinationSystem(b, target, referenceBodyOf);
            if (AnyBodyAfter(tm, arrivalUT, outside, segmentStartSlack: 1.0))
                return true;
            for (int p = 0; p < pieces.Count; p++)
                if (AnyBodyAfter(pieces[p], arrivalUT, outside, segmentStartSlack: 1.0))
                    return true;
            return false;
        }

        // True when any data of rec after arrivalUT lies on a body the predicate accepts: orbit
        // segments (predicted included; for the transfer member the segment must START after the
        // arrival less the slack, so the heliocentric leg that ends at the arrival does not count),
        // points, section frames and checkpoints, and a terminal orbit.
        private static bool AnyBodyAfter(Recording rec, double arrivalUT, Func<string, bool> accept,
            double segmentStartSlack = double.NaN)
        {
            if (rec == null)
                return false;
            if (rec.OrbitSegments != null)
            {
                for (int s = 0; s < rec.OrbitSegments.Count; s++)
                {
                    OrbitSegment seg = rec.OrbitSegments[s];
                    bool after = double.IsNaN(segmentStartSlack)
                        ? seg.endUT > arrivalUT
                        : seg.startUT >= arrivalUT - segmentStartSlack;
                    if (after && accept(seg.bodyName))
                        return true;
                }
            }
            if (rec.Points != null)
            {
                for (int p = 0; p < rec.Points.Count; p++)
                    if (rec.Points[p].ut > arrivalUT + 1.0 && accept(rec.Points[p].bodyName))
                        return true;
            }
            if (rec.TrackSections != null)
            {
                for (int t = 0; t < rec.TrackSections.Count; t++)
                {
                    TrackSection sec = rec.TrackSections[t];
                    if (sec.endUT <= arrivalUT)
                        continue;
                    if (AnyPointAfter(sec.frames, arrivalUT, accept)
                        || AnyPointAfter(sec.bodyFixedFrames, arrivalUT, accept))
                        return true;
                    if (sec.checkpoints != null)
                        for (int c = 0; c < sec.checkpoints.Count; c++)
                            if (sec.checkpoints[c].endUT > arrivalUT && accept(sec.checkpoints[c].bodyName))
                                return true;
                }
            }
            if (!string.IsNullOrEmpty(rec.TerminalOrbitBody) && LastDataUT(rec) > arrivalUT
                && TerminalOrbitIsFlown(rec) && accept(rec.TerminalOrbitBody))
                return true;
            return false;
        }

        private static bool AnyPointAfter(List<TrajectoryPoint> pts, double arrivalUT, Func<string, bool> accept)
        {
            if (pts == null)
                return false;
            for (int p = 0; p < pts.Count; p++)
                if (pts[p].ut > arrivalUT + 1.0 && accept(pts[p].bodyName))
                    return true;
            return false;
        }

        // A terminal orbit is drawn only for a recording that ends in flight; a Landed / Splashed
        // (or destroyed / recovered) ending replays at its surface position.
        private static bool TerminalOrbitIsFlown(Recording rec)
        {
            TerminalState? s = rec.TerminalStateValue;
            return !s.HasValue || s.Value == TerminalState.Orbiting || s.Value == TerminalState.SubOrbital;
        }

        /// <summary>True when <paramref name="rec"/> holds INERTIAL data in the destination system
        /// after <paramref name="arrivalUT"/>: an orbit segment (predicted included), a section
        /// checkpoint or OrbitalCheckpoint section, a Relative section (drawn against its anchor),
        /// or a terminal orbit the recording ends flying. Body-fixed points and frames are not
        /// inertial: they turn with the planet. Pure.</summary>
        internal static bool HoldsInertialDataAfter(
            Recording rec, string target, double arrivalUT, Func<string, string> referenceBodyOf)
        {
            if (rec == null)
                return false;
            if (rec.OrbitSegments != null)
            {
                for (int s = 0; s < rec.OrbitSegments.Count; s++)
                {
                    OrbitSegment seg = rec.OrbitSegments[s];
                    if (seg.endUT > arrivalUT && InDestinationSystem(seg.bodyName, target, referenceBodyOf))
                        return true;
                }
            }
            if (rec.TrackSections != null)
            {
                for (int t = 0; t < rec.TrackSections.Count; t++)
                {
                    TrackSection sec = rec.TrackSections[t];
                    if (sec.endUT <= arrivalUT)
                        continue;
                    if (sec.referenceFrame == ReferenceFrame.Relative)
                        return true;
                    if (sec.checkpoints != null)
                    {
                        for (int c = 0; c < sec.checkpoints.Count; c++)
                        {
                            if (sec.checkpoints[c].endUT > arrivalUT
                                && InDestinationSystem(sec.checkpoints[c].bodyName, target, referenceBodyOf))
                                return true;
                        }
                    }
                    if (sec.referenceFrame == ReferenceFrame.OrbitalCheckpoint
                        && (sec.checkpoints == null || sec.checkpoints.Count == 0)
                        && AnyPointAfter(sec.frames, arrivalUT,
                            b => InDestinationSystem(b, target, referenceBodyOf)))
                        return true;
                }
            }
            if (TerminalOrbitIsFlown(rec)
                && InDestinationSystem(rec.TerminalOrbitBody, target, referenceBodyOf)
                && LastDataUT(rec) > arrivalUT)
                return true;
            return false;
        }
    }
}
