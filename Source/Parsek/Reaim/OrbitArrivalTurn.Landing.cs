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
    /// target, or in orbit there after an air pass (<c>OrbitArrivalTurn.AirPass.cs</c>); a
    /// single-period rotation hold at the SOI edge (the only hold the turn moves); no
    /// descent trigger; room in the cadence for a whole extra target day; later
    /// pieces of the line body-fixed only; no other member at the target after the arrival, and
    /// every dropped stage there either body-fixed or one the planet turn carries
    /// (<see cref="ClassifyLandingRider"/>). Pure.</para>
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
        internal const string ReasonPredictedGroundTail = "predicted-ground-tail";

        // ---- loop rider (dropped stage, debris) reasons (ClassifyLandingRider, fixed order). A
        // rider is classified only when it holds inertial data in the destination system after the
        // arrival (HoldsInertialDataAfter, the rule that alone declined before); every other rider
        // rides the clock unchanged and is not listed. Each reason names a stage the turn cannot
        // carry, so the landing keeps today's look. ----
        /// <summary>The rider is not drawn on this unit's clock (its loop-sync parent is not a member
        /// of this unit): nothing would turn it.</summary>
        internal const string ReasonDebrisUnlinked = "debris-unlinked";
        /// <summary>The rider is loop-anchored to a live vessel.</summary>
        internal const string ReasonDebrisLoopAnchor = "debris-loop-anchor";
        /// <summary>The rider separated at or before the SOI entry and still has data at the
        /// target: its approach is its own recorded, un-re-aimed path.</summary>
        internal const string ReasonDebrisReleasedBeforeArrival = "debris-released-before-arrival";
        /// <summary>The rider has data before the end of a loiter cut that ends after the arrival
        /// (a destination parking stretch the clock excises): until that cut the planet stands
        /// short of the window's turn by the cut's rotation, so the planet turn would not meet the
        /// ship's turned conics there.</summary>
        internal const string ReasonDebrisBeforeLoiterCut = "debris-before-loiter-cut";
        /// <summary>The rider has data on a moon of the target after the arrival (the moon is not
        /// turned).</summary>
        internal const string ReasonDebrisMoon = "debris-moon";
        /// <summary>A Relative section of the rider after the arrival is not covered by its
        /// body-fixed frames and its anchor's data over it is not body-fixed (the anchor-local
        /// fallback resolves the raw recorded anchor, which the planet turn does not reach).</summary>
        internal const string ReasonDebrisRelativeAnchor = "debris-relative-anchor";
        /// <summary>Any other rider the accept rule does not admit (no datum to place).</summary>
        internal const string ReasonDebrisNotTurnable = "debris-not-turnable";

        /// <summary>The longest stretch of a Relative section its body-fixed frames may leave
        /// uncovered at either end and still count as covering it: one debris sample interval, the
        /// seam the flat points draw across through the body-fixed shadow
        /// (<c>DebrisRelativePlaybackPolicy</c>).</summary>
        internal const double RiderBodyFixedCoverSlackSeconds = 0.5;

        /// <summary>A rider is released after the arrival when its first datum is later than the
        /// recorded SOI entry by more than this (the recorder starts a debris recording at the
        /// split, so the first datum is the separation).</summary>
        internal const double RiderReleaseAfterArrivalSlackSeconds = 1.0;

        /// <summary>The per-rider outcome of <see cref="ClassifyLandingRider"/>.</summary>
        internal enum LandingRiderKind
        {
            /// <summary>No inertial data in the destination system after the arrival: rides the
            /// clock unchanged (body-fixed data turns with the planet), not listed.</summary>
            Untouched,
            /// <summary>Follows the ship: its orbit pieces on the target take the planet turn.</summary>
            Turned,
            /// <summary>The turn cannot carry it: the landing keeps today's look.</summary>
            Declined,
        }

        /// <summary>The riders a landing-turn decision accepted (turned, in rider order) and the
        /// one that declined the unit.</summary>
        internal sealed class LandingRiderOutcome
        {
            internal readonly List<string> TurnedRiderIds = new List<string>();
            internal string DeclinedRiderId;

            /// <summary>The other ships that turn with the ship, in member order, and the one that
            /// declined the unit.</summary>
            internal readonly List<Recording> TurnedCompanions = new List<Recording>();
            internal string DeclinedCompanionId;

            /// <summary>One of them turns only by what came with 1.0.7 (<see cref="LandingEligibilityInputs.FollowsAnchorsThroughSplits"/>,
            /// <see cref="LandingEligibilityInputs.StagesMayLeaveFromUT"/>), so a loop under way at the update did not turn.</summary>
            internal bool NeedsRulesOf107;
        }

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
            /// <summary>The moons of the target the flight ends at, or passes on its way down
            /// (<see cref="TurnsPastMoons"/>), whose orbits turn with the target's; null for a flight to the target
            /// itself.</summary>
            public ICollection<string> ArrivalMoons;
            /// <summary>A landing that passes a moon of the target on its way in turns too; false keeps it as it is
            /// recorded (the timing of 1.0.6).</summary>
            public bool TurnsPastMoons;
            /// <summary>What was recorded against a ship is asked about the recording that ship flew at that time, as it
            /// is drawn (<see cref="RelativeSectionIsBodyFixed"/>); false asks the recording named alone (the timing of
            /// 1.0.6).</summary>
            public bool FollowsAnchorsThroughSplits;
            /// <summary>The recorded time at which the flight is over. A dropped stage whose predicted path leaves the
            /// target's space only after it turns with the ship and ends at the edge
            /// (<see cref="EndsWhereItLeaves"/>). Null: it keeps the ship from being turned (the timing of 1.0.6).</summary>
            public double? StagesMayLeaveFromUT;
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
            /// <summary>The committed indices of the unit's members: a rider rides this unit's
            /// clock when its <see cref="Recording.LoopSyncParentIdx"/> names one (the engine's
            /// clock test). Null: no rider rides it.</summary>
            public IReadOnlyCollection<int> MemberIndices;
            public Func<string, string> ReferenceBodyOf;
            /// <summary>The end UT of each of the unit's loiter cuts (the clock's own list, as
            /// recorded UTs; plain numbers so the re-aim rules name no playback type). A rider needs
            /// the live minus recorded offset to be the window's turn wherever it is drawn, which
            /// holds only after the last cut that ends after the arrival. Null: no cut.</summary>
            public IReadOnlyList<double> LoiterCutEndUTs;
            /// <summary>The later line pieces the landing piece switch turns with the landing
            /// (<see cref="LaterPieceSet.TurnedIds"/> of an accepted identification), given only
            /// while that switch is on; null otherwise. A listed piece is not a
            /// <see cref="ReasonPieceHasConic"/> blocker.</summary>
            public IReadOnlyList<Recording> TurnedLinePieces;
            /// <summary>The other ships of the unit turn with the landing
            /// (<see cref="ClassifyLandingCompanion"/>); false keeps the landing of a unit that has any at
            /// the target as it is recorded.</summary>
            public bool TurnsCompanions;
            /// <summary>True for a recording whose samples before the end of a cut parking orbit at the
            /// target the clock shifts back onto their orbit. Null: for none.</summary>
            public Func<Recording, bool> CutIsTakenBackFor;
            /// <summary>True for a section recorded against the real station the flight docks with, which is
            /// drawn against that station and not against a recorded orbit. Null: for none.</summary>
            public Func<TrackSection, bool> IsBesideItsStation;
        }

        /// <summary>
        /// Null when the looped landing may be turned, else the FIRST failing reason in this fixed
        /// order: no transfer member; a transfer not about the system root; a solar parking
        /// departure (the parking path keeps today's look); the vessel line (the transfer member
        /// and its later pieces of the same vessel) not ending Landed, Splashed or docked at a base on the target nor in
        /// orbit there after an air pass (<see cref="LineEndsInOrbitAfterAirPass"/>); a
        /// destination station; Drop mode; a loop anchor on any member; no plain single-period
        /// rotation hold of the target's day at the recorded SOI entry; the descent trigger; for the
        /// line that ends in orbit, a loiter cut that ends after the arrival;
        /// no room for a whole extra target day (<c>compressedSpan + T_rot (+ T_launch) &gt;
        /// cadence</c>); a moon pass (a constrained moon, or line data on a moon of the target after
        /// the arrival) on a unit that keeps the timing of 1.0.6
        /// (<see cref="LandingEligibilityInputs.TurnsPastMoons"/>); line data after the arrival off the destination system; a later piece of
        /// the line holding inertial data (an orbit segment, a section checkpoint, a terminal orbit
        /// in flight, a Relative section: the turn reaches only the transfer member's conics); a
        /// Relative section on the transfer member after the arrival; a predicted segment of the
        /// transfer member after the arrival that ends on the ground (the assembler turns it by
        /// psi with the other target conics, and the flight, Space Center and map playback turn a
        /// looped ground-ending predicted tail with the planet by the whole replay offset, owner
        /// ruling R4b, an offset that already holds the turned wait, so the two turns would add
        /// and the ghost would come down psi east of its recorded spot); another member holding any
        /// data in the destination system after the arrival; a loop rider (a dropped stage or
        /// debris) holding inertial data there that the turn cannot carry
        /// (<see cref="ClassifyLandingRider"/>; body-fixed debris rides the clock unchanged and
        /// stays on its recorded ground track, and a stage released at the target on this unit's
        /// clock follows the ship). Pure.
        /// </summary>
        internal static string DecideLandingEligibility(in LandingEligibilityInputs i)
            => DecideLandingEligibility(i, null);

        /// <summary>
        /// <see cref="DecideLandingEligibility(in LandingEligibilityInputs)"/>, filling
        /// <paramref name="riders"/> (when given) with the turned riders' ids on an eligible unit,
        /// or with the declining rider's id when a rider declines it (the turned list is left
        /// empty on any decline). Pure.
        /// </summary>
        internal static string DecideLandingEligibility(in LandingEligibilityInputs i, LandingRiderOutcome riders)
        {
            string reason = DecideLandingEligibilityCore(i, riders);
            if (reason != null && riders != null)
            {
                riders.TurnedRiderIds.Clear();
                riders.TurnedCompanions.Clear();
                riders.NeedsRulesOf107 = false;
            }
            return reason;
        }

        private static string DecideLandingEligibilityCore(LandingEligibilityInputs i, LandingRiderOutcome riders)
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
            if (!SomethingComesDown(i, pieces, out double noCutAfterUT))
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
            if (AnyCutEndsAfter(i.LoiterCutEndUTs, noCutAfterUT))
                return ReasonCutAtTarget;
            if (!HasRoomForATargetDay(i) && !(i.TargetRotationPeriodSeconds > LandingTurnHold.SlowTargetDaySeconds))
                return ReasonNoRoom;

            if (i.TurnsPastMoons)
                i.ArrivalMoons = MoonsAfterArrival(i);
            else if (i.ConstrainedMoonCount > 0
                || LineHasDataOnMoon(tm, pieces, target, arr, i.ReferenceBodyOf))
                return ReasonMoonPass;
            if (LineLeavesDestination(tm, pieces, target, arr, i.ReferenceBodyOf))
                return ReasonLeavesTarget;
            for (int p = 0; p < pieces.Count; p++)
            {
                if (HoldsInertialDataAfter(pieces[p], target, arr, i.ReferenceBodyOf)
                    && !ListHolds(i.TurnedLinePieces, pieces[p])
                    && !TakeCompanion(pieces[p], i, riders, out _))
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
                    if (!TakeCompanion(other, i, riders, out string why))
                        return why == null ? ReasonMemberAtTarget : ReasonMemberAtTarget + ":" + why;
                }
            }
            if (i.LoopRiders != null)
            {
                for (int r = 0; r < i.LoopRiders.Count; r++)
                {
                    Recording rider = i.LoopRiders[r];
                    if (rider == null || ReferenceEquals(rider, tm))
                        continue;
                    LandingRiderKind kind = ClassifyLandingRider(rider, i, out string riderReason);
                    // The planet turn reaches no orbit round a moon: such a stage turns like another ship.
                    if (kind == LandingRiderKind.Declined && riderReason == ReasonDebrisMoon && i.TurnsPastMoons
                        && TakeCompanion(rider, i, riders, out _))
                        continue;
                    if (kind == LandingRiderKind.Declined)
                    {
                        if (riders != null)
                            riders.DeclinedRiderId = rider.RecordingId;
                        return riderReason;
                    }
                    if (kind == LandingRiderKind.Turned && riders != null)
                    {
                        riders.TurnedRiderIds.Add(rider.RecordingId);
                        riders.NeedsRulesOf107 |= ClassifyLandingRider(rider, AsOf106(i), out _) == LandingRiderKind.Declined;
                    }
                }
            }
            return null;
        }

        // One other recording of the unit: true when the landing may turn with it, listed in outcome when it
        // turns too.
        private static bool TakeCompanion(
            Recording other, in LandingEligibilityInputs i, LandingRiderOutcome outcome, out string reason)
        {
            reason = null;
            if (!i.TurnsCompanions)
                return !HoldsDestinationDataAfter(other, i.TargetBody, i.RecordedArrivalUT, i.ReferenceBodyOf);
            reason = ClassifyLandingCompanion(other, i, out bool turned);
            if (reason != null && outcome != null)
                outcome.DeclinedCompanionId = other.RecordingId;
            if (turned && outcome != null)
            {
                outcome.TurnedCompanions.Add(other);
                outcome.NeedsRulesOf107 |= ClassifyLandingCompanion(other, AsOf106(i), out _) != null;
            }
            return reason == null;
        }

        // The probes and stages asked as 1.0.6 asked them.
        private static LandingEligibilityInputs AsOf106(LandingEligibilityInputs i)
        {
            i.FollowsAnchorsThroughSplits = false;
            i.StagesMayLeaveFromUT = null;
            return i;
        }

        /// <summary>
        /// One loop rider of a landing-turn candidate (todo REAIM-LANDING-DROPPED-STAGE-TURN, owner
        /// ruling 2026-12-20 "Turn the stages with the ship"). After the arrival hold the turned
        /// landing replays the recorded scene carried round by the planet (recorded-to-live time is
        /// one constant offset after the SOI entry), so a dropped stage looks right exactly when it
        /// is drawn surface-congruent: its body-fixed data needs nothing, and its inertial pieces on
        /// the target take the planet turn by the replay offset (owner ruling R4b's rule, applied
        /// by the flight positioner to every orbit placement of a marked rider). This rule is the
        /// landing turn's only: an orbit arrival has no hold, so the same turn would not meet its
        /// LAN-turned conics there, and its riders keep <c>debris-at-target</c>.
        ///
        /// <para>A rider with no inertial data in the destination system after the arrival
        /// (<see cref="HoldsInertialDataAfter"/>) is <see cref="LandingRiderKind.Untouched"/>, so no
        /// landing that turned before is declined here. Every other rider is
        /// <see cref="LandingRiderKind.Turned"/> when the engine draws it on this unit's clock (its
        /// loop-sync parent is a member), it is not loop-anchored, its first datum is after the
        /// arrival and after the end of every loiter cut that ends after the arrival, all its data
        /// after the arrival is on the target, and each of its Relative
        /// sections after the arrival is covered by its body-fixed frames or anchored on a
        /// recording whose data over the section is body-fixed; a stage left in orbit while the
        /// ship lands is turned too (decision D2). Otherwise <see cref="LandingRiderKind.Declined"/>
        /// with the first failing reason in that order (<paramref name="reason"/>). Pure.</para>
        /// </summary>
        internal static LandingRiderKind ClassifyLandingRider(
            Recording rider, in LandingEligibilityInputs i, out string reason)
        {
            reason = null;
            string target = i.TargetBody;
            double arr = i.RecordedArrivalUT;
            Func<string, string> refOf = i.ReferenceBodyOf;
            if (rider == null || !HoldsInertialDataAfter(rider, target, arr, refOf))
                return LandingRiderKind.Untouched;

            if (!RidesUnitClock(rider, i.MemberIndices))
                reason = ReasonDebrisUnlinked;
            else if (rider.LoopAnchorVesselId != 0)
                reason = ReasonDebrisLoopAnchor;
            else
            {
                double first = FirstDataUT(rider);
                if (double.IsNaN(first))
                    reason = ReasonDebrisNotTurnable;
                else if (first <= arr + RiderReleaseAfterArrivalSlackSeconds)
                    reason = ReasonDebrisReleasedBeforeArrival;
                else if (StartsBeforeDestinationCutEnds(first, arr, i.LoiterCutEndUTs)
                    && (i.CutIsTakenBackFor == null || !i.CutIsTakenBackFor(rider)))
                    reason = ReasonDebrisBeforeLoiterCut;
                else if (AnyBodyAfter(rider, arr, b => IsMoonOf(b, target, refOf)))
                    reason = ReasonDebrisMoon;
                else if (!RelativeSectionsAreBodyFixed(rider, arr, i.Members, i.LoopRiders, i.FollowsAnchorsThroughSplits))
                    reason = ReasonDebrisRelativeAnchor;
            }
            return reason == null ? LandingRiderKind.Turned : LandingRiderKind.Declined;
        }

        // True when a loiter cut ending after the arrival ends after the rider's first datum.
        private static bool StartsBeforeDestinationCutEnds(
            double first, double arr, IReadOnlyList<double> cutEndUTs)
        {
            if (cutEndUTs == null)
                return false;
            for (int c = 0; c < cutEndUTs.Count; c++)
                if (cutEndUTs[c] > arr && cutEndUTs[c] > first)
                    return true;
            return false;
        }

        internal static bool RidesUnitClock(Recording rider, IReadOnlyCollection<int> memberIndices)
        {
            if (memberIndices == null || rider.LoopSyncParentIdx < 0)
                return false;
            foreach (int m in memberIndices)
                if (m == rider.LoopSyncParentIdx)
                    return true;
            return false;
        }

        /// <summary>The earliest UT of any datum of <paramref name="rec"/>: points, section frames,
        /// body-fixed frames and checkpoints, and orbit segments. NaN when it has none. Pure.</summary>
        internal static double FirstDataUT(Recording rec)
        {
            if (rec == null)
                return double.NaN;
            double first = double.PositiveInfinity;
            if (rec.Points != null && rec.Points.Count > 0)
                first = Math.Min(first, rec.Points[0].ut);
            if (rec.OrbitSegments != null)
                for (int s = 0; s < rec.OrbitSegments.Count; s++)
                    first = Math.Min(first, rec.OrbitSegments[s].startUT);
            if (rec.TrackSections != null)
            {
                for (int t = 0; t < rec.TrackSections.Count; t++)
                {
                    TrackSection sec = rec.TrackSections[t];
                    if (sec.frames != null && sec.frames.Count > 0)
                        first = Math.Min(first, sec.frames[0].ut);
                    if (sec.bodyFixedFrames != null && sec.bodyFixedFrames.Count > 0)
                        first = Math.Min(first, sec.bodyFixedFrames[0].ut);
                    if (sec.checkpoints != null)
                        for (int c = 0; c < sec.checkpoints.Count; c++)
                            first = Math.Min(first, sec.checkpoints[c].startUT);
                }
            }
            return double.IsPositiveInfinity(first) || double.IsNaN(first) ? double.NaN : first;
        }

        // Every Relative section of the rider ending after the arrival is drawn body-fixed: its
        // body-fixed frames cover it (the primary surface of parent-anchored data), or its anchor
        // recording (found by the section's own anchor id among the unit's members and riders)
        // holds only body-fixed data over the section, so the anchor-local fallback is placed on a
        // pose the planet carries.
        private static bool RelativeSectionsAreBodyFixed(Recording rider, double arr,
            IReadOnlyList<Recording> members, IReadOnlyList<Recording> riders, bool throughSplits,
            Func<TrackSection, bool> placedOtherwise = null)
        {
            if (rider.TrackSections == null)
                return true;
            for (int t = 0; t < rider.TrackSections.Count; t++)
            {
                TrackSection sec = rider.TrackSections[t];
                if (sec.endUT <= arr || sec.referenceFrame != ReferenceFrame.Relative
                    || placedOtherwise?.Invoke(sec) == true)
                    continue;
                if (!RelativeSectionIsBodyFixed(sec, rider, members, riders, throughSplits))
                    return false;
            }
            return true;
        }

        /// <summary>One Relative section of <see cref="RelativeSectionsAreBodyFixed"/>. The section names its anchor by
        /// the first recording of that ship. Where the ship's flight is stored in several, the pose comes from the one
        /// that covers the time (<c>RelativeAnchorResolver</c>, the same chain), which <paramref name="throughSplits"/>
        /// asks about too. Pure.</summary>
        internal static bool RelativeSectionIsBodyFixed(TrackSection sec, Recording owner,
            IReadOnlyList<Recording> members, IReadOnlyList<Recording> riders, bool throughSplits = false)
        {
            if (BodyFixedFramesCoverSection(sec))
                return true;
            Recording anchor = FindRecordingById(sec.anchorRecordingId, members, riders);
            if (anchor == null || ReferenceEquals(anchor, owner))
                return false;
            if (!throughSplits || string.IsNullOrEmpty(anchor.ChainId) || anchor.ChainIndex < 0)
                return IsBodyFixedOver(anchor, sec.startUT, sec.endUT);
            bool fixedThere = false;
            foreach (IReadOnlyList<Recording> list in new[] { members, riders })
                for (int r = 0; list != null && r < list.Count; r++)
                {
                    Recording piece = list[r];
                    if (piece == null || piece.ChainIndex < anchor.ChainIndex || piece.ChainBranch != anchor.ChainBranch
                        || !string.Equals(piece.ChainId, anchor.ChainId, StringComparison.Ordinal)
                        || !HoldsDataOver(piece, sec.startUT, sec.endUT))
                        continue;
                    if (ReferenceEquals(piece, owner) || !IsBodyFixedOver(piece, sec.startUT, sec.endUT))
                        return false;
                    fixedThere = true;
                }
            return fixedThere;
        }

        private static bool BodyFixedFramesCoverSection(TrackSection sec)
        {
            List<TrajectoryPoint> bff = sec.bodyFixedFrames;
            if (bff == null || bff.Count < 2)
                return false;
            return bff[0].ut <= sec.startUT + RiderBodyFixedCoverSlackSeconds
                && bff[bff.Count - 1].ut >= sec.endUT - RiderBodyFixedCoverSlackSeconds;
        }

        /// <summary>The member or rider that flies the recording <paramref name="id"/>. A section names its
        /// anchor by the recorded id, also when the flight planned is a further ship's (ShipRowId). Pure.</summary>
        internal static Recording FindRecordingById(
            string id, IReadOnlyList<Recording> members, IReadOnlyList<Recording> riders)
        {
            if (string.IsNullOrWhiteSpace(id))
                return null;
            string key = ShipRowId.Recorded(id.Trim());
            if (members != null)
                for (int m = 0; m < members.Count; m++)
                    if (members[m] != null
                        && string.Equals(ShipRowId.Recorded(members[m].RecordingId), key, StringComparison.Ordinal))
                        return members[m];
            if (riders != null)
                for (int r = 0; r < riders.Count; r++)
                    if (riders[r] != null
                        && string.Equals(ShipRowId.Recorded(riders[r].RecordingId), key, StringComparison.Ordinal))
                        return riders[r];
            return null;
        }

        // True when an orbit or a section of rec overlaps [startUT, endUT].
        private static bool HoldsDataOver(Recording rec, double startUT, double endUT)
            => (rec.OrbitSegments != null && rec.OrbitSegments.Exists(s => s.startUT < endUT && s.endUT > startUT))
                || (rec.TrackSections != null && rec.TrackSections.Exists(s => s.startUT < endUT && s.endUT > startUT));

        // True when rec has Absolute (body-fixed) section data overlapping [startUT, endUT] and
        // nothing inertial or anchor-relative there: no orbit segment, no checkpoint or
        // OrbitalCheckpoint section, no Relative section.
        private static bool IsBodyFixedOver(Recording rec, double startUT, double endUT)
        {
            if (rec.OrbitSegments != null)
                for (int s = 0; s < rec.OrbitSegments.Count; s++)
                    if (rec.OrbitSegments[s].startUT < endUT && rec.OrbitSegments[s].endUT > startUT)
                        return false;
            bool absolute = false;
            if (rec.TrackSections != null)
            {
                for (int t = 0; t < rec.TrackSections.Count; t++)
                {
                    TrackSection sec = rec.TrackSections[t];
                    if (!(sec.startUT < endUT && sec.endUT > startUT))
                        continue;
                    if (sec.referenceFrame != ReferenceFrame.Absolute
                        || (sec.checkpoints != null && sec.checkpoints.Count > 0))
                        return false;
                    absolute = true;
                }
            }
            return absolute;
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
            string tailBody = GroundTailBody(tm?.TerminalStateValue, segs);
            if (tailBody == null)
                return false;
            for (int s = 0; s < segs.Count; s++)
                if (segs[s].endUT > arrivalUT && IsGroundTailSegment(segs[s], tailBody))
                    return true;
            return false;
        }

        /// <summary>The body whose ground a predicted path of these segments ends on, or null: the
        /// recording ended Destroyed, Landed or Splashed and its final orbit segment is a predicted
        /// one. Pure.</summary>
        internal static string GroundTailBody(TerminalState? terminal, IReadOnlyList<OrbitSegment> segs)
        {
            if (segs == null || segs.Count == 0)
                return null;
            if (terminal != TerminalState.Destroyed
                && terminal != TerminalState.Landed
                && terminal != TerminalState.Splashed)
                return null;
            int finalIdx = 0;
            for (int s = 1; s < segs.Count; s++)
            {
                if (segs[s].endUT >= segs[finalIdx].endUT)
                    finalIdx = s;
            }
            OrbitSegment final = segs[finalIdx];
            return final.isPredicted ? final.bodyName : null;
        }

        /// <summary>True for a segment of the predicted path that ends on
        /// <paramref name="groundTailBody"/> (<see cref="GroundTailBody"/>). Pure.</summary>
        internal static bool IsGroundTailSegment(OrbitSegment seg, string groundTailBody)
            => seg.isPredicted && string.Equals(seg.bodyName, groundTailBody, StringComparison.Ordinal);

        /// <summary>The members other than <paramref name="tm"/> that continue its vessel line past
        /// the arrival: the same vessel line as later-piece identification reads it
        /// (<see cref="IsSameVesselLine"/>, the one definition both use), with data after
        /// <paramref name="arrivalUT"/>. Pure.</summary>
        internal static List<Recording> LaterLinePieces(
            Recording tm, IReadOnlyList<Recording> members, double arrivalUT)
        {
            var pieces = new List<Recording>();
            if (tm == null || members == null)
                return pieces;
            for (int m = 0; m < members.Count; m++)
            {
                Recording r = members[m];
                if (r == null || ReferenceEquals(r, tm) || !IsSameVesselLine(tm, r))
                    continue;
                if (LastDataUT(r) > arrivalUT)
                    pieces.Add(r);
            }
            return pieces;
        }

        private static bool ContainsReference(List<Recording> list, Recording r)
        {
            for (int k = 0; k < list.Count; k++)
                if (ReferenceEquals(list[k], r))
                    return true;
            return false;
        }

        /// <summary>True when the line's last piece (the latest data) ends Landed or Splashed on
        /// <paramref name="target"/>, or docks there with a base (<see cref="EndsDockedAtABase"/>). Pure.</summary>
        internal static bool LineEndsOnTargetSurface(Recording tm, IReadOnlyList<Recording> pieces, string target)
        {
            Recording last = LastOfLine(tm, pieces);
            if (last.TerminalStateValue == TerminalState.Docked)
                return EndsDockedAtABase(last, target);
            if (last.TerminalStateValue != TerminalState.Landed && last.TerminalStateValue != TerminalState.Splashed)
                return false;
            return string.Equals(EndBodyOf(last), target, StringComparison.Ordinal);
        }

        // A run that ends at a dock is never Landed. Docked while landed, or while still coming down (the
        // environments under an orbit) straight onto the port, it met a vessel on the ground: a station in
        // orbit is met in one of the in-space environments.
        private static bool EndsDockedAtABase(Recording rec, string target)
        {
            if (rec.TrackSections == null || rec.TrackSections.Count == 0)
                return false;
            TrackSection end = rec.TrackSections[0];
            for (int t = 1; t < rec.TrackSections.Count; t++)
                if (rec.TrackSections[t].endUT >= end.endUT)
                    end = rec.TrackSections[t];
            // Coasting after that section, it was back in orbit when it docked.
            for (int o = 0; rec.OrbitSegments != null && o < rec.OrbitSegments.Count; o++)
                if (rec.OrbitSegments[o].endUT > end.endUT)
                    return false;
            return end.environment != SegmentEnvironment.ExoBallistic
                && end.environment != SegmentEnvironment.ExoPropulsive
                && IsRecordedOver(end, target);
        }

        // The line's last piece: the latest data.
        private static Recording LastOfLine(Recording tm, IReadOnlyList<Recording> pieces)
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
            return last;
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
            double launchWait = LaunchWaitSeconds(i);
            return !double.IsNaN(RoomToWaitSeconds(i))
                && i.CompressedSpanSeconds + i.TargetRotationPeriodSeconds + launchWait <= i.CadenceSeconds;
        }

        private static double LaunchWaitSeconds(in LandingEligibilityInputs i)
            => double.IsNaN(i.LaunchHoldPeriodSeconds) || double.IsInfinity(i.LaunchHoldPeriodSeconds)
                || i.LaunchHoldPeriodSeconds <= 0.0
                ? 0.0 : i.LaunchHoldPeriodSeconds;

        /// <summary>How long a launch may wait at the target before the next one needs the ghost; NaN when that cannot be
        /// read. Pure.</summary>
        internal static double RoomToWaitSeconds(in LandingEligibilityInputs i)
        {
            if (double.IsNaN(i.CompressedSpanSeconds) || double.IsNaN(i.CadenceSeconds)
                || double.IsInfinity(i.CadenceSeconds) || i.CadenceSeconds <= 0.0)
                return double.NaN;
            return i.CadenceSeconds - i.CompressedSpanSeconds - LaunchWaitSeconds(i);
        }

        internal static bool IsMoonOf(string body, string target, Func<string, string> referenceBodyOf)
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
        // An orbit that starts at untilUT or later does not count, and neither does the ending of a rec that goes on past it.
        internal static bool AnyBodyAfter(Recording rec, double arrivalUT, Func<string, bool> accept,
            double segmentStartSlack = double.NaN, double untilUT = double.PositiveInfinity)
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
                    if (after && seg.startUT < untilUT && accept(seg.bodyName))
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
            if (!string.IsNullOrEmpty(rec.TerminalOrbitBody) && LastDataUT(rec) > arrivalUT && LastDataUT(rec) <= untilUT
                && TerminalOrbitIsFlown(rec) && accept(rec.TerminalOrbitBody))
                return true;
            return false;
        }

        internal static bool AnyPointAfter(List<TrajectoryPoint> pts, double arrivalUT, Func<string, bool> accept)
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
        /// an unrecorded coast (playback bridges it with a conic, <see cref="HasUnrecordedCoastAfter"/>)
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
            return HasUnrecordedCoastAfter(rec, target, arrivalUT, referenceBodyOf);
        }
    }
}
