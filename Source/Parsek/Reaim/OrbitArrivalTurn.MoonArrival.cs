using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// A flight round the Sun that ends at a moon of its target, in orbit or on the ground there (todo
    /// REAIM-LANDING-ARRIVAL-TURN). It is timed like a landing, with the moon's way round the planet in the
    /// place of the target's day: every window turns the whole recorded arrival by its own angle psi, the
    /// orbits round the planet and those round the moon alike, and the clock lets psi / 360 of the moon's
    /// orbit go by, so the moon stands where the turned arrival meets it. The ground of a moon that always
    /// shows its planet the same side has turned by psi with it, so a landing comes down on its spot. On a moon
    /// that turns by itself each window takes a turn its ground has made too
    /// (<see cref="LandingTurnHold.Terms.TurnsOntoItsGround"/>), and at a station round the moon one that has the
    /// station there, with the part at the moon not turned at all: a station's orbit keeps its direction.
    /// <para>One angle carries a moon that goes round evenly, near the plane of the planet's equator. At any
    /// other the ships' last coast is aimed at the moon again in every window (<see cref="IMoonAim"/>).
    /// So are those of a flight that ends at a moon of a moon, at both of them.
    /// Several moons of the planet go round at their own pace each, so no one angle and no one wait carries them: there every
    /// coast between two of them is aimed again and the clock waits for a moment that has all of them in reach
    /// (<see cref="MoonArrivalInputs.AimAtAll"/>).
    /// This file says which flights and which moons those are. Stored data and plain numbers only, pure.</para>
    /// </summary>
    internal static partial class OrbitArrivalTurn
    {
        /// <summary>The arrival hold is not one for a single moon's orbit at the recorded arrival.</summary>
        internal const string ReasonNoMoonHold = "no-moon-hold";
        /// <summary>More than one moon of the target was flown to, they are not a moon and its own moon, and the ships
        /// cannot be aimed at them all.</summary>
        internal const string ReasonSeveralMoons = "several-moons";
        /// <summary>The moon's orbit is stretched or tilted, so after a turn it stands beside the arrival, and
        /// the ships cannot be aimed at it.</summary>
        internal const string ReasonMoonOffTheTurn = "moon-off-the-turn";
        /// <summary>The flight touches the ground of a moon that neither keeps one side to its planet nor turns
        /// often enough for every launch to find its landing place (<see cref="LandingTurnHold.GroundComesRound"/>).</summary>
        internal const string ReasonMoonSpins = "moon-spins";
        /// <summary>The flight meets a station round the moon and touches the moon's ground too: the station
        /// keeps its direction among the stars and the ground does not.</summary>
        internal const string ReasonStationAndGround = "station-and-ground";
        /// <summary>The station goes round the moon too slowly for every launch to find it there
        /// (<see cref="LandingTurnHold.GroundComesRound"/>).</summary>
        internal const string ReasonStationTooSlow = "station-too-slow";
        /// <summary>The planet or the moon does not turn, so what a turn does to samples over its ground is
        /// not known.</summary>
        internal const string ReasonBodyStandsStill = "body-stands-still";
        /// <summary>The flight touches the target's own air or ground, which turns by its day.</summary>
        internal const string ReasonTouchesTarget = "touches-target";
        /// <summary>The flight touches the moon that the moon it ends at goes round, and that one is only near its
        /// place.</summary>
        internal const string ReasonTouchesOuterMoon = "touches-outer-moon";

        /// <summary>How far a moon may stand from where a turn puts it, as a share of its sphere of influence:
        /// the step the ship is drawn to make at the edge of that sphere. Tylo's tilt gives 0.55%.</summary>
        internal const double MoonOffTheTurnSoiFraction = 0.01;

        /// <summary>How far the ground of a moon may turn past or short of the moon's own way round in half an
        /// orbit, degrees: a body that keeps one side to its planet has none.</summary>
        internal const double MoonGroundDriftDeg = 0.05;

        internal struct MoonArrivalInputs
        {
            /// <summary>The unit's own facts, as the landing rule reads them.</summary>
            public LandingEligibilityInputs Unit;
            /// <summary>The arrival hold is one for a single moon's orbit.</summary>
            public bool HoldIsForOneMoon;
            public Func<string, double> OrbitPeriodOf;
            public Func<string, double> RotationPeriodOf;
            /// <summary>How far, at most, the named moon stands from where turning it about the target's pole
            /// puts it, as a share of its sphere of influence; NaN when that cannot be read.</summary>
            public Func<string, double> OffTheTurnOf;
            /// <summary>For a moon further off than a turn may leave it: aims the ships at it on the way. Null
            /// when that works, else why it does not. The second name is the moon that one goes round, on a flight
            /// to a moon of a moon, which is always aimed: at both.</summary>
            public Func<string, string, string> AimAt;
            /// <summary>For a flight to several moons whose hold leaves time for them: aims the ships at every one.
            /// Null when that works, else why it does not. No delegate: only one moon is asked for.</summary>
            public Func<IReadOnlyList<string>, string> AimAtAll;
            /// <summary>The bodies whose air or ground the replayed recordings touch.</summary>
            public ICollection<string> Touched;
            /// <summary>The lap of the station round the moon that has to be there as well; 0 for none.</summary>
            public double StationLapSeconds;
        }

        /// <summary>
        /// Null when every window of the unit may turn its arrival at a moon of its target
        /// (<paramref name="moon"/>, the last one of several), else the first failing reason: the landing rule's own conditions
        /// (<see cref="DecideLandingEligibility(in LandingEligibilityInputs)"/>) with the moon's orbit (that of
        /// <paramref name="outerMoon"/>, the one it goes round, on a flight to a moon of a moon) in the
        /// place of the target's day, no other moon unless the ships are aimed at them all, nothing in the target's own air or on its ground, a moon
        /// a turn carries. The other recordings with orbits there turn along
        /// (<see cref="ClassifyLandingCompanion"/>, into <paramref name="outcome"/>). Pure.
        /// </summary>
        internal static string DecideMoonArrival(
            in MoonArrivalInputs m, LandingRiderOutcome outcome, out string moon, out string outerMoon)
        {
            LandingEligibilityInputs i = m.Unit;
            moon = outerMoon = null;
            Recording tm = i.TransferMember;
            if (tm == null || string.IsNullOrEmpty(i.TargetBody))
                return ReasonNoTransferMember;
            if (!IsSystemRoot(i.CommonAncestor, i.ReferenceBodyOf))
                return ReasonNotHeliocentric;
            if (i.DepartedFromHeliocentricPark)
                return ReasonSolarPark;
            if (i.HasStation)
                return ReasonStation;
            for (int k = 0; i.Members != null && k < i.Members.Count; k++)
                if (i.Members[k] != null && i.Members[k].LoopAnchorVesselId != 0)
                    return ReasonLoopAnchor;

            string target = i.TargetBody;
            double arr = i.RecordedArrivalUT;
            List<string> moons = MoonsAfterArrival(i);
            if (moons.Count == 0)
                return ReasonNoMoonHold;
            bool several = !TryFindMoon(i, moons, out moon, out outerMoon);
            // A moon of one of several goes its own way round.
            if (several && (m.AimAtAll == null || moons.Exists(b => !IsMoonOf(b, target, i.ReferenceBodyOf))))
                return ReasonSeveralMoons;
            if (several)
                moon = moons[moons.Count - 1];
            // The landing rule's clock facts, with the moon's way round as the day; the hold for several has a
            // length of its own.
            i.TargetRotationPeriodSeconds = several ? i.HoldAlignPeriodSeconds : m.OrbitPeriodOf(outerMoon ?? moon);
            i.HoldIsPlainRotation = several || m.HoldIsForOneMoon;
            if (!HoldIsTargetDayAtArrival(i))
                return ReasonNoMoonHold;
            if (i.DescentTriggerEngaged)
                return ReasonDescentTrigger;
            if (AnyCutEndsAfter(i.LoiterCutEndUTs, arr))
                return ReasonCutAtTarget;
            if (!HasRoomForATargetDay(i))
                return ReasonNoRoom;

            string ground = DeclineOfTheGround(m, target, moon, outerMoon, moons);
            if (ground != null)
                return ground;

            List<Recording> pieces = LaterLinePieces(tm, i.Members, arr);
            if (LineLeavesDestination(tm, pieces, target, arr, i.ReferenceBodyOf))
                return ReasonLeavesTarget;
            for (int t = 0; tm.TrackSections != null && t < tm.TrackSections.Count; t++)
                if (tm.TrackSections[t].endUT > arr && tm.TrackSections[t].referenceFrame == ReferenceFrame.Relative
                    && !(m.StationLapSeconds != 0.0 && StandsAt(tm.TrackSections[t], moon)))
                    return ReasonRelativeSection;
            if (HasGroundEndingPredictedTailAfter(tm, arr))
                return ReasonPredictedGroundTail;
            i.ArrivalMoons = moons;
            for (int k = 0; i.Members != null && k < i.Members.Count; k++)
                if (i.Members[k] != null && !ReferenceEquals(i.Members[k], tm)
                    && !TakeCompanion(i.Members[k], i, outcome, out string why))
                    return ReasonMemberAtTarget + (why == null ? string.Empty : ":" + why);
            // A dropped stage with orbits there turns like any other ship, off the clock of the ship it fell from.
            for (int r = 0; i.LoopRiders != null && r < i.LoopRiders.Count; r++)
            {
                Recording rider = i.LoopRiders[r];
                if (rider == null || ReferenceEquals(rider, tm)
                    || !HoldsInertialDataAfter(rider, target, arr, i.ReferenceBodyOf))
                    continue;
                string why = null;
                if (RidesUnitClock(rider, i.MemberIndices) && TakeCompanion(rider, i, outcome, out why))
                    continue;
                if (outcome != null)
                    outcome.DeclinedRiderId = rider.RecordingId;
                return why == null ? ReasonDebrisUnlinked : ReasonDebrisAtTarget + ":" + why;
            }
            return DeclineOfTheAim(m, moon, outerMoon, several ? moons : null);
        }

        // Why the ships cannot be aimed at the moon, or at all of `several` (null for one); null when they can.
        private static string DeclineOfTheAim(
            in MoonArrivalInputs m, string moon, string outerMoon, IReadOnlyList<string> several)
        {
            if (several != null)
            {
                string notMet = m.AimAtAll(several);
                return notMet == null ? null : ReasonSeveralMoons + ":" + notMet;
            }
            if (m.StationLapSeconds == 0.0 && outerMoon == null && m.OffTheTurnOf(moon) <= MoonOffTheTurnSoiFraction)
                return null;
            string notAimed = m.AimAt == null ? string.Empty : m.AimAt(moon, outerMoon);
            return notAimed == null ? null : ReasonMoonOffTheTurn + (notAimed.Length == 0 ? notAimed : ":" + notAimed);
        }

        // The last way to a station the turn has in place: nothing turns there, so it stands beside the station as recorded.
        private static bool StandsAt(in TrackSection section, string body)
        {
            List<TrajectoryPoint> frames = section.bodyFixedFrames ?? section.frames;
            return frames != null && frames.Count > 0 && string.Equals(frames[0].bodyName, body, StringComparison.Ordinal);
        }

        /// <summary>Whether a moon always shows the body it goes round the same side, so its ground turns with its
        /// lap.</summary>
        internal static bool KeepsItsSide(double lapSeconds, double daySeconds)
            => Math.Abs(lapSeconds / daySeconds - 1.0) * 180.0 <= MoonGroundDriftDeg;

        // Why what the flight touched after the arrival, or how the bodies there turn, keeps it from turning; else null.
        private static string DeclineOfTheGround(
            in MoonArrivalInputs m, string target, string moon, string outerMoon, List<string> moons)
        {
            if (m.Touched == null || m.Touched.Contains(target))
                return ReasonTouchesTarget;
            if (outerMoon != null && m.Touched.Contains(outerMoon))
                return ReasonTouchesOuterMoon;
            Func<string, double> rotationOf = m.RotationPeriodOf;
            if (!Turns(rotationOf(target)) || moons.Exists(b => !Turns(rotationOf(b))))
                return ReasonBodyStandsStill;
            bool several = moons.Count > 1 && outerMoon == null;
            double day = rotationOf(moon), lap = m.OrbitPeriodOf(moon);
            if (m.StationLapSeconds != 0.0)
                return outerMoon != null || several ? ReasonStation
                    : m.Touched.Contains(moon) ? ReasonStationAndGround
                    : !LandingTurnHold.GroundComesRound(lap, m.StationLapSeconds) ? ReasonStationTooSlow : null;
            // Of several, the part at each turns with its own ground. The turns that have the ground of a moon that
            // turns by itself in place are read off the clock of the moon itself, which a moon of a moon does not give.
            if (!several && m.Touched.Contains(moon) && !KeepsItsSide(lap, day)
                && (outerMoon != null || !LandingTurnHold.GroundComesRound(lap, day)))
                return ReasonMoonSpins;
            return null;
        }

        private static bool Turns(double periodSeconds)
            => periodSeconds != 0.0 && !double.IsNaN(periodSeconds) && !double.IsInfinity(periodSeconds);

        /// <summary>The one moon of the target the unit has data at after the arrival, or the moon of a moon it ends
        /// at with <paramref name="outerMoon"/>, the one that goes round, which it passes on the way. False with a
        /// name for several others, and with a null one for none. Pure.</summary>
        internal static bool TryFindMoon(in LandingEligibilityInputs i, out string moon, out string outerMoon)
            => TryFindMoon(i, MoonsAfterArrival(i), out moon, out outerMoon);

        private static bool TryFindMoon(
            in LandingEligibilityInputs i, List<string> found, out string moon, out string outerMoon)
        {
            Func<string, string> refOf = i.ReferenceBodyOf;
            moon = found.Count > 0 ? found[0] : null;
            outerMoon = null;
            if (found.Count != 2)
                return found.Count == 1;
            int last = string.Equals(refOf(found[0]), found[1], StringComparison.Ordinal) ? 0 : 1;
            if (!string.Equals(refOf(found[last]), found[1 - last], StringComparison.Ordinal)
                || !string.Equals(refOf(found[1 - last]), i.TargetBody, StringComparison.Ordinal))
                return false;
            moon = found[last];
            outerMoon = found[1 - last];
            return true;
        }

        /// <summary>The bodies near the target, but for itself, that the unit has data at after the arrival, as they
        /// come. Pure.</summary>
        internal static List<string> MoonsAfterArrival(in LandingEligibilityInputs i)
        {
            string target = i.TargetBody;
            Func<string, string> refOf = i.ReferenceBodyOf;
            var found = new List<string>();
            Func<string, bool> look = b =>
            {
                if (!string.Equals(b, target, StringComparison.Ordinal) && InDestinationSystem(b, target, refOf)
                    && !found.Contains(b))
                    found.Add(b);
                return false;
            };
            AnyBodyAfter(i.TransferMember, i.RecordedArrivalUT, look);
            for (int k = 0; i.Members != null && k < i.Members.Count; k++)
                AnyBodyAfter(i.Members[k], i.RecordedArrivalUT, look);
            for (int r = 0; i.LoopRiders != null && r < i.LoopRiders.Count; r++)
                AnyBodyAfter(i.LoopRiders[r], i.RecordedArrivalUT, look);
            return found;
        }
    }
}
