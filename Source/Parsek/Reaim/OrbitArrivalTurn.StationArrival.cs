using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// A flight round the Sun that docks with a real station round its target. It is timed like a landing, with the
    /// station's lap in the place of the target's day: every window turns the whole recorded arrival by its own angle
    /// psi, and the ship comes up to one lap later, when the station has gone round by psi (<see cref="StationLap"/>)
    /// and stands where the turned arrival meets it. This file says which flights those are. Stored data and plain numbers
    /// only, pure.
    /// </summary>
    internal static partial class OrbitArrivalTurn
    {
        /// <summary>The arrival hold is not one for the lap of the station.</summary>
        internal const string ReasonNoStationHold = "no-station-hold";
        /// <summary>The station's orbit is so stretched that a turned arrival misses it.</summary>
        internal const string ReasonStationOffTheTurn = "station-off-the-turn";

        internal struct StationArrivalInputs
        {
            /// <summary>The unit's own facts, as the landing rule reads them; its stay beside the station
            /// (<see cref="LandingEligibilityInputs.IsBesideItsStation"/>) is drawn against the live one.</summary>
            public LandingEligibilityInputs Unit;
            /// <summary>The arrival hold is one for the station alone.</summary>
            public bool HoldIsForTheStation;
            public double LapSeconds;
            /// <summary>How far, at worst, the station stands from where the turn puts it, as a share of its distance;
            /// NaN when that cannot be read.</summary>
            public double MissShare;
            /// <summary>The bodies whose air or ground the replayed recordings touch.</summary>
            public ICollection<string> Touched;
            /// <summary>Every launch finds a turn that has the station and the target's ground in place
            /// (<see cref="StationAndGround"/>), and the hold is one for that.</summary>
            public bool MeetsTheGroundToo;
            /// <summary>Where the flown part ends: a stage dropped later belongs to a part nothing draws.</summary>
            public double FlownUntilUT;
        }

        /// <summary>
        /// Null when every window of the unit may turn its arrival at a station round its target, else the first
        /// failing reason: the landing rule's own conditions
        /// (<see cref="DecideLandingEligibility(in LandingEligibilityInputs)"/>) with the station's lap in the place of
        /// the target's day, no moon, nothing in the target's air or on its ground, a station a turn carries. The other
        /// recordings with orbits there turn along (<see cref="ClassifyLandingCompanion"/>, into
        /// <paramref name="outcome"/>). Pure.
        /// </summary>
        internal static string DecideStationArrival(in StationArrivalInputs s, LandingRiderOutcome outcome)
        {
            LandingEligibilityInputs i = s.Unit;
            Recording tm = i.TransferMember;
            if (tm == null || string.IsNullOrEmpty(i.TargetBody))
                return ReasonNoTransferMember;
            if (!IsSystemRoot(i.CommonAncestor, i.ReferenceBodyOf))
                return ReasonNotHeliocentric;
            if (i.DepartedFromHeliocentricPark)
                return ReasonSolarPark;
            for (int k = 0; i.Members != null && k < i.Members.Count; k++)
                if (i.Members[k] != null && i.Members[k].LoopAnchorVesselId != 0)
                    return ReasonLoopAnchor;

            string target = i.TargetBody;
            double arr = i.RecordedArrivalUT;
            i.TargetRotationPeriodSeconds = s.LapSeconds;
            i.HoldIsPlainRotation = s.HoldIsForTheStation;
            if (!HoldIsTargetDayAtArrival(i))
                return ReasonNoStationHold;
            if (i.DescentTriggerEngaged)
                return ReasonDescentTrigger;
            if (AnyCutEndsAfter(i.LoiterCutEndUTs, arr))
                return ReasonCutAtTarget;
            if (!HasRoomForATargetDay(i))
                return ReasonNoRoom;
            if (s.Touched == null || (s.Touched.Contains(target) && !s.MeetsTheGroundToo))
                return ReasonTouchesTarget;
            if (!(s.MissShare <= StationLap.MaxMissShare))
                return ReasonStationOffTheTurn;

            List<Recording> pieces = LaterLinePieces(tm, i.Members, arr);
            if (i.ConstrainedMoonCount > 0 || LineHasDataOnMoon(tm, pieces, target, arr, i.ReferenceBodyOf))
                return ReasonMoonPass;
            if (LineLeavesDestination(tm, pieces, target, arr, i.ReferenceBodyOf))
                return ReasonLeavesTarget;
            for (int t = 0; tm.TrackSections != null && t < tm.TrackSections.Count; t++)
                if (tm.TrackSections[t].endUT > arr && tm.TrackSections[t].referenceFrame == ReferenceFrame.Relative
                    && i.IsBesideItsStation?.Invoke(tm.TrackSections[t]) != true)
                    return ReasonRelativeSection;
            if (HasGroundEndingPredictedTailAfter(tm, arr))
                return ReasonPredictedGroundTail;
            for (int k = 0; i.Members != null && k < i.Members.Count; k++)
                if (i.Members[k] != null && !ReferenceEquals(i.Members[k], tm)
                    && !TakeCompanion(i.Members[k], i, outcome, out string why))
                    return ReasonMemberAtTarget + (why == null ? string.Empty : ":" + why);
            return DeclineOfTheRiders(i, outcome, s.FlownUntilUT);
        }

        // A dropped stage with orbits there turns like any other ship, off the clock of the ship it fell from. Null
        // when every one does.
        private static string DeclineOfTheRiders(
            in LandingEligibilityInputs i, LandingRiderOutcome outcome, double flownUntilUT = double.PositiveInfinity)
        {
            for (int r = 0; i.LoopRiders != null && r < i.LoopRiders.Count; r++)
            {
                Recording rider = i.LoopRiders[r];
                if (rider == null || rider.StartUT >= flownUntilUT || ReferenceEquals(rider, i.TransferMember)
                    || !HoldsInertialDataAfter(rider, i.TargetBody, i.RecordedArrivalUT, i.ReferenceBodyOf))
                    continue;
                string why = null;
                if (RidesUnitClock(rider, i.MemberIndices) && TakeCompanion(rider, i, outcome, out why))
                    continue;
                if (outcome != null)
                    outcome.DeclinedRiderId = rider.RecordingId;
                return why == null ? ReasonDebrisUnlinked : ReasonDebrisAtTarget + ":" + why;
            }
            return null;
        }
    }
}
