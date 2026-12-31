using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // Step 5 of the looped station dock (todo LOOPED-DOCK-LIVE-STATION, plan section 2.4): a
    // station-locked mission loop draws the docking ship's recorded approach against the LIVE
    // station, per section, never through the whole-recording LoopAnchorVesselId contract.
    //
    // Three stretches, in loop time, for the one member that docks (the carrier):
    //   LEAD      the carrier is drawn from its own recorded track at loopUT + skew, the skew
    //             ramping with a smoothstep from 0 to the launch's stored leftover over the lead
    //             stretch (rate at most MaxApproachSkewRate);
    //   HAND-OVER the first part of the approach run (the foreign-anchored sections on the
    //             station that reach the dock, read as one: the recorder splits an approach at
    //             every environment change): lerp position / slerp attitude from the run's
    //             body-fixed sample to the live-anchored one (live station pose times the
    //             recorded offset), smoothstep weight, ending before the recorded range first
    //             falls under the docking-approach distance and never under 20 s;
    //   FINAL     pure live-anchored to the dock; the skew returns to 0 so the ship reaches the
    //             port at the recorded dock instant of the loop clock.
    // A recording with no foreign-anchored section (recorded before step 4) gets the LEAD skew
    // only, ending at the dock (timing only), and keeps its recorded approach path.
    // Every weight has zero slope at both ends, so position and velocity are continuous at every
    // seam. Everything here is pure; the live reads go through ILoopStationLiveLookup and
    // IStationApproachPositioner.

    /// <summary>Whether a foreign-anchored section is drawn against the live vessel in a loop.</summary>
    internal enum LoopStationAnchorDecision
    {
        /// <summary>Not a foreign-anchored Relative section: every existing path keeps it.</summary>
        NotForeignAnchored,
        /// <summary>No live vessel is the section's station: drawn from its body-fixed frames.</summary>
        NoLiveVessel,
        /// <summary>The live vessel with the pid is another launch (the guids conclusively
        /// differ, no link row joins them) and no live vessel carries the station's guid or a
        /// guid linked to it: drawn from its body-fixed frames.</summary>
        DifferentLaunch,
        /// <summary>The section's identity resolves to a live vessel: drawn against it.</summary>
        LiveAnchored,
    }

    /// <summary>How a station-locked loop draws its docking ship.</summary>
    internal enum StationApproachMode
    {
        /// <summary>A foreign-anchored section runs to the dock: lead, hand-over, final.</summary>
        LiveApproach,
        /// <summary>No foreign-anchored section reaches the dock (an older recording): the lead
        /// skew only, ending at the dock; the recorded approach path is kept.</summary>
        TimingOnly,
    }

    /// <summary>The stretch a station approach frame is in.</summary>
    internal enum StationApproachStretch
    {
        /// <summary>No approach this frame (no plan, not the carrier, no leftover, before the
        /// lead stretch): the member is drawn exactly as without the feature.</summary>
        None,
        Lead,
        HandOver,
        Final,
        /// <summary>Timing only, positive leftover: the skewed clock reached the dock before the
        /// loop clock did. The ship docked and is hidden for the rest of its window.</summary>
        Docked,
    }

    /// <summary>The live lookup the decision reads: the live vessel that IS a recorded identity.</summary>
    internal interface ILoopStationLiveLookup
    {
        /// <summary>Resolves <paramref name="station"/> against the live (real, not ghost)
        /// vessels through <see cref="LiveStationIdentity.Resolve{TSet}"/>: the recorded guid,
        /// else a guid linked to it, else the recorded pid with a guid unknown on one side.
        /// <paramref name="pidHeldByOtherLaunch"/> is true when nothing matched and the recorded
        /// pid is on another launch of the craft. Runs every carrier frame: no allocation.</summary>
        LiveStationMatch ResolveLiveStation(LiveStationIdentity station, out bool pidHeldByOtherLaunch);
    }

    /// <summary>
    /// What a station-locked loop unit carries for its docking ship (built once per unit build by
    /// <c>StationApproachPlanBuilder</c>; runtime only, never persisted).
    /// </summary>
    internal sealed class LoopStationApproachPlan
    {
        internal StationApproachMode Mode;
        internal uint StationPid;
        /// <summary>The station's launch guid from the recording, or null (pid only).</summary>
        internal string StationGuid;
        internal string StationName;
        /// <summary>The committed index of the member that docks (the carrier).</summary>
        internal int CarrierIndex = -1;
        internal string CarrierRecordingId;
        /// <summary>Where the lead skew starts ramping (recorded UT): the meeting instant less the
        /// lead stretch, never before the carrier's own window. The meeting instant itself when
        /// that window starts on the approach run: no skew, the hand-over takes the whole error.</summary>
        internal double RampStartUT = double.NaN;
        /// <summary>The meeting instant E: the start of the first foreign section of the approach
        /// run (live approach) or the dock (timing only). The skew is complete here.</summary>
        internal double MeetingUT = double.NaN;
        /// <summary>The hand-over end H (live approach only).</summary>
        internal double HandOverEndUT = double.NaN;
        /// <summary>The dock instant D: the carrier's window end at the Dock branch point.</summary>
        internal double DockUT = double.NaN;
        /// <summary>The first section of the approach run: the contiguous foreign-anchored
        /// Relative sections on the station that reach the dock (the recorder splits one approach
        /// at every environment change, a braking burn included). The meeting is its start.</summary>
        internal int SectionIndex = -1;
        /// <summary>The run's last section (the one that reaches the dock); -1 or below
        /// <see cref="SectionIndex"/> means the run is the one section <see cref="SectionIndex"/>.</summary>
        internal int LastSectionIndex = -1;
        /// <summary>The run's first section start.</summary>
        internal double SectionStartUT = double.NaN;
        /// <summary>The run's last section end.</summary>
        internal double SectionEndUT = double.NaN;
        internal string DockBranchPointId;

        /// <summary>
        /// A re-anchored approach (todo ROUTE-APPROACH-ANCHORED-TO-START-STATION): the carrier's
        /// approach run is recorded relative to ANOTHER vessel (the start station a route ship
        /// undocked from), so the plan carries the run's frames turned into the station's own
        /// anchor-local frame (<see cref="LoopStationAnchor.ReanchorFrames"/>), sorted by UT. The
        /// hand-over then blends the ordinary draw (relative to the other vessel) onto the live
        /// station through these frames. Null on every other plan (the run's own frames are
        /// anchored to the station).
        /// </summary>
        internal List<TrajectoryPoint> ReanchoredFrames;
        /// <summary>What the run was recorded against, for the log (re-anchored plans only).</summary>
        internal string ReanchoredFrom;
        /// <summary>The run was recorded the wrong way round, the station relative to the ship
        /// (<see cref="StationApproachInversion"/>): its sections are the ship's own Absolute ones, it may begin
        /// inside the first (<see cref="SectionStartUT"/>), and <see cref="ReanchoredFrames"/> are the station's
        /// samples turned round. The hand-over blends the ship's own path onto the live station.</summary>
        internal bool IsTurnedRound;

        /// <summary>The frames are along the station's own orbit (<see cref="OrbitAxes"/>), not its hull, for a
        /// recording that has no station beside the ship: <see cref="StationApproachGuide"/>.
        /// They carry a place and no attitude.</summary>
        internal bool FramesAlongOrbit;

        /// <summary>For such a plan whose recording does have the station beside the ship at the very end: those last
        /// samples, in the station's own frame up to the dock. They take over from the frames along the orbit
        /// (<see cref="LoopStationAnchor.TryResolveAlongOrbit"/>). Null without them.</summary>
        internal List<TrajectoryPoint> BesideFrames;

        /// <summary>Which dock after the timed station's this is: 1 for the one the ship's leg on from there
        /// ends at (the next station, or back at the start station), 2 and up for those after it, 0 for the
        /// timed station itself, also at a dock the ship comes back to it at. Its time error is that dock's own
        /// (<see cref="MissionRelaunchSchedule.TryGetLaterStationLeftoverSeconds"/>), and a launch
        /// that does not meet it draws it as recorded.</summary>
        internal int LaterDock;
        internal bool IsLaterDock => LaterDock > 0;

        /// <summary>The start station of a loop whose launches wait for it: the ship docks there first, or comes back
        /// to it, or begins docked there (then no member flies to it, and the plan only hides what is the station's).
        /// The launches stand on its laps, so its time error is 0.</summary>
        internal bool IsStartDock;

        /// <summary>The real station is not where the recordings left it (<see cref="StationsAsFlown"/>): the
        /// run is timed to the recorded one and drawn with recorded ghosts alone. No member is carried onto a
        /// live vessel, none is hidden for one, and the station's own recorded pieces are drawn.</summary>
        internal bool AsRecorded;

        /// <summary>The coasts before the approach, aimed for each launch at the place the station has
        /// then; null when they are flown as recorded.</summary>
        internal IStationCoast Coast;

        /// <summary>The coasts lead to a dock the launch is not timed by: how late it gets there is read off the station's orbit
        /// (<see cref="IStationCoast.ForLaunchAtLaterDock"/>).</summary>
        internal bool ReadsItsOwnTurn;

        /// <summary>The unit's approach at the ship's next dock with a live-read station, in
        /// recorded order; null on the last one. A dock ends the recording that flies to it, so
        /// no member is the carrier of two approaches (<see cref="ForCarrier"/>).</summary>
        internal LoopStationApproachPlan Next;

        /// <summary>The approach of the unit whose first one is <paramref name="first"/> that
        /// <paramref name="memberIndex"/> flies, from its window's start to its dock; null for
        /// every other member, and for one that docks with a recorded station
        /// (<see cref="AsRecorded"/>). Pure.</summary>
        internal static LoopStationApproachPlan ForCarrier(LoopStationApproachPlan first, int memberIndex)
        {
            for (LoopStationApproachPlan plan = first; plan != null; plan = plan.Next)
                if (plan.CarrierIndex == memberIndex && memberIndex >= 0)
                    return plan.AsRecorded ? null : plan;
            return null;
        }

        /// <summary>The approach whose ship is docked with a recorded station in member <paramref name="memberIndex"/>, which ends at
        /// recorded time <paramref name="memberEndUT"/>; null for every other member, and where the ship docks with the real one. A
        /// station docked with twice hides its later rows for the first dock too. Pure.</summary>
        internal static LoopStationApproachPlan DockedWithARecordedStation(LoopStationApproachPlan first, int memberIndex, double memberEndUT)
        {
            for (LoopStationApproachPlan plan = first; plan != null; plan = plan.Next)
                if (plan.AsRecorded && memberEndUT > plan.DockUT && memberEndUT <= plan.DockedHoldEndUT + 1.0
                    && plan.HiddenAfterDockMembers != null && Array.IndexOf(plan.HiddenAfterDockMembers, memberIndex) >= 0)
                    return plan;
            return null;
        }

        /// <summary>The approaches from <paramref name="first"/> on with <see cref="AsRecorded"/> as
        /// <paramref name="asRecorded"/> answers for each: the same objects when nothing changes, else
        /// copies. Pure.</summary>
        internal static LoopStationApproachPlan Marked(
            LoopStationApproachPlan first, Func<LoopStationApproachPlan, bool> asRecorded)
        {
            if (first == null)
                return null;
            LoopStationApproachPlan next = Marked(first.Next, asRecorded);
            bool recorded = asRecorded(first);
            if (recorded == first.AsRecorded && ReferenceEquals(next, first.Next))
                return first;
            var copy = (LoopStationApproachPlan)first.MemberwiseClone();
            copy.AsRecorded = recorded;
            copy.Next = next;
            return copy;
        }

        /// <summary>The approaches from <paramref name="first"/> on for rows that stand
        /// <paramref name="by"/> places later (<c>LoopUnit.WithRowsMoved</c>). Pure.</summary>
        internal static LoopStationApproachPlan WithRowsMoved(LoopStationApproachPlan first, int by)
        {
            if (first == null)
                return null;
            var copy = (LoopStationApproachPlan)first.MemberwiseClone();
            if (first.CarrierIndex >= 0)
                copy.CarrierIndex += by;
            if (first.DockedHoldNextIndex >= 0)
                copy.DockedHoldNextIndex += by;
            if (first.HiddenAfterDockMembers != null)
                copy.HiddenAfterDockMembers = Array.ConvertAll(first.HiddenAfterDockMembers, i => i + by);
            copy.Next = WithRowsMoved(first.Next, by);
            return copy;
        }

        /// <summary>True when the plan carries <see cref="ReanchoredFrames"/>.</summary>
        internal bool IsReanchored => ReanchoredFrames != null && ReanchoredFrames.Count > 0;

        /// <summary>The run's last section index (<see cref="SectionIndex"/> for a one-section run).</summary>
        internal int RunLastSectionIndex => LastSectionIndex >= SectionIndex ? LastSectionIndex : SectionIndex;
        /// <summary>The members after the dock left undrawn while the live station exists: the docked
        /// pair and the pieces that are the station, which would show it twice. While docked the ship is
        /// the carrier's ghost, held on the live station (<see cref="DockedHoldEndUT"/>); it is drawn
        /// again once it undocks (<c>StationApproachPlanBuilder.CollectAfterDockMembers</c>).</summary>
        internal int[] HiddenAfterDockMembers = Array.Empty<int>();

        /// <summary>The docked hold (StationDockedHoldBuilder): the recorded instant up to which the
        /// carrier stands on the live station's port after its dock, NaN for none.</summary>
        internal double DockedHoldEndUT = double.NaN;
        /// <summary>The committed index of the ship's own piece that starts where the hold ends; -1
        /// when none does (the hold then includes its end instant).</summary>
        internal int DockedHoldNextIndex = -1;

        /// <summary>The station's port the ship docks at, which the player may have turned since; null when the
        /// recording has no place beside the live station.</summary>
        internal StationDockPort Port;

        internal bool IsHiddenAfterDock(int committedIndex)
        {
            int[] hidden = HiddenAfterDockMembers;
            if (hidden == null || AsRecorded)
                return false;
            for (int i = 0; i < hidden.Length; i++)
                if (hidden[i] == committedIndex)
                    return true;
            return false;
        }

        /// <summary>
        /// True when <paramref name="other"/> draws the same approach: the same carrier, station,
        /// mode, dock branch point, section and recorded instants. A unit rebuild that keeps the
        /// approach keeps the carrier's stretch runtime (its stretch, the dock line, a station
        /// lost this cycle, the seam witness); committed indices are not compared (an insert below
        /// the carrier shifts them and moves nothing). Every instant is read from the recording
        /// except the ramp start, the meeting less at most one lap of the LIVE station, which gets
        /// <see cref="SameLeadFraction"/>. Pure.
        /// </summary>
        internal bool IsSameApproach(LoopStationApproachPlan other)
        {
            return FirstDifference(other) == null;
        }

        /// <summary>The first thing <paramref name="other"/> draws differently, named with both
        /// values for the log; null when it draws the same approach. Pure.</summary>
        internal string FirstDifference(LoopStationApproachPlan other)
        {
            if (other == null)
                return "no plan";
            if (ReferenceEquals(this, other))
                return null;
            var ic = CultureInfo.InvariantCulture;
            return Differ("mode", Mode == other.Mode, Mode, other.Mode)
                ?? Differ("asRecorded", AsRecorded == other.AsRecorded, AsRecorded, other.AsRecorded)
                ?? Differ("station", StationPid == other.StationPid, StationPid, other.StationPid)
                ?? DifferText("guid", StationGuid, other.StationGuid)
                ?? DifferText("carrierId", CarrierRecordingId, other.CarrierRecordingId)
                ?? DifferText("dockBp", DockBranchPointId, other.DockBranchPointId)
                ?? Differ("section", SectionIndex == other.SectionIndex, SectionIndex, other.SectionIndex)
                ?? Differ("runLastSection", RunLastSectionIndex == other.RunLastSectionIndex,
                    RunLastSectionIndex, other.RunLastSectionIndex)
                ?? (SameLead(this, other) ? null : DifferInstant("rampStart", RampStartUT, other.RampStartUT))
                ?? DifferInstant("meeting", MeetingUT, other.MeetingUT)
                ?? DifferInstant("handOverEnd", HandOverEndUT, other.HandOverEndUT)
                ?? DifferInstant("dock", DockUT, other.DockUT)
                ?? DifferInstant("sectionStart", SectionStartUT, other.SectionStartUT)
                ?? DifferInstant("sectionEnd", SectionEndUT, other.SectionEndUT)
                ?? Differ("reanchored", IsReanchored == other.IsReanchored, IsReanchored, other.IsReanchored)
                ?? Differ("framesAlongOrbit", FramesAlongOrbit == other.FramesAlongOrbit, FramesAlongOrbit, other.FramesAlongOrbit)
                ?? Differ("besideFrames", BesideFrames?.Count == other.BesideFrames?.Count, BesideFrames?.Count, other.BesideFrames?.Count)
                ?? (!IsReanchored ? null
                    : Differ("reanchoredFrames", ReanchoredFrames.Count == other.ReanchoredFrames.Count,
                        ReanchoredFrames.Count.ToString(ic), other.ReanchoredFrames.Count.ToString(ic))
                    ?? DifferText("reanchoredFrom", ReanchoredFrom, other.ReanchoredFrom)
                    ?? Differ("turnedRound", IsTurnedRound == other.IsTurnedRound, IsTurnedRound, other.IsTurnedRound))
                ?? DifferInstant("dockedHoldEnd", DockedHoldEndUT, other.DockedHoldEndUT)
                ?? Differ("dockedHoldNext", DockedHoldNextIndex >= 0 == other.DockedHoldNextIndex >= 0,
                    DockedHoldNextIndex, other.DockedHoldNextIndex);
        }

        private static string Differ<T>(string name, bool same, T before, T after)
            => same ? null : name + " " + before + " -> " + after;

        private static string DifferText(string name, string before, string after)
            => Differ(name, string.Equals(before, after, StringComparison.Ordinal), before ?? "-", after ?? "-");

        private static string DifferInstant(string name, double before, double after)
            => SameInstant(before, after) ? null
                : name + " " + before.ToString("R", CultureInfo.InvariantCulture)
                    + " -> " + after.ToString("R", CultureInfo.InvariantCulture);

        private const double SameInstantSeconds = 1e-6;

        /// <summary>
        /// How much of the lead stretch two builds of one approach may disagree about. A station
        /// that still matches passes the meeting point within 2 m/s of its recorded velocity
        /// (<c>StationOrbitMatch</c>), so one lap of it changes by at most 3 dv / v of itself (0.27
        /// percent in low Kerbin orbit, 1 percent at 600 m/s); a loaded station's physics moves it
        /// by hundredths of a second. The lead's smoothstep then moves by at most 0.89 of this
        /// fraction of the launch's leftover while the lead runs (under 0.15 s in low Kerbin orbit)
        /// and by nothing from the meeting instant on: 0 m at the dock.
        /// </summary>
        internal const double SameLeadFraction = 0.01;

        private static bool SameLead(LoopStationApproachPlan a, LoopStationApproachPlan b)
        {
            if (SameInstant(a.RampStartUT, b.RampStartUT))
                return true;
            double lead = Math.Min(a.MeetingUT - a.RampStartUT, b.MeetingUT - b.RampStartUT);
            return lead > 0.0 && Math.Abs(a.RampStartUT - b.RampStartUT) <= SameLeadFraction * lead;
        }

        private static bool SameInstant(double a, double b)
        {
            if (double.IsNaN(a) || double.IsNaN(b))
                return double.IsNaN(a) && double.IsNaN(b);
            return Math.Abs(a - b) <= SameInstantSeconds;
        }

        internal string Describe()
        {
            var ic = CultureInfo.InvariantCulture;
            return "mode=" + (AsRecorded ? "Recorded" : Mode.ToString())
                + " station=" + StationPid.ToString(ic)
                + " guid=" + (StationGuid ?? "-")
                + " carrier=#" + CarrierIndex.ToString(ic)
                + " carrierId=" + (CarrierRecordingId ?? "-")
                + " rampStart=" + Fmt(RampStartUT)
                + " meeting=" + Fmt(MeetingUT)
                + " handOverEnd=" + Fmt(HandOverEndUT)
                + " dock=" + Fmt(DockUT)
                + " section=" + SectionIndex.ToString(ic)
                + (RunLastSectionIndex > SectionIndex ? ".." + RunLastSectionIndex.ToString(ic) : "")
                + " dockBp=" + (DockBranchPointId ?? "-")
                + " hiddenAfterDock=[" + JoinIndices(HiddenAfterDockMembers) + "]"
                + (IsReanchored
                    ? " reanchoredFrom=" + (ReanchoredFrom ?? "?")
                        + " reanchoredFrames=" + ReanchoredFrames.Count.ToString(CultureInfo.InvariantCulture)
                    : "")
                + " dockedHold=" + (double.IsNaN(DockedHoldEndUT) ? "none"
                    : Fmt(DockUT) + ".." + Fmt(DockedHoldEndUT) + " next=#" + DockedHoldNextIndex.ToString(ic));
        }

        private static string Fmt(double v)
            => double.IsNaN(v) ? "n/a" : v.ToString("F2", CultureInfo.InvariantCulture);

        private static string JoinIndices(int[] values)
        {
            if (values == null || values.Length == 0)
                return "";
            var parts = new string[values.Length];
            for (int i = 0; i < values.Length; i++)
                parts[i] = values[i].ToString(CultureInfo.InvariantCulture);
            return string.Join(",", parts);
        }
    }

    /// <summary>One frame of a station approach: what the engine draws the carrier with.</summary>
    internal struct LoopStationApproachFrame
    {
        internal StationApproachStretch Stretch;
        /// <summary>The time the carrier's track is drawn at, minus the loop clock.</summary>
        internal double SkewSeconds;
        /// <summary>The live-anchored weight (0 = body-fixed, 1 = live): HandOver ramps it, Final is 1.</summary>
        internal double Weight;
        /// <summary>The recorded UT the carrier is drawn (and its events replayed) at.</summary>
        internal double PositionUT;
        /// <summary>How far ahead of <see cref="PositionUT"/> the place beside the station is read: 0, but for a late ship that
        /// makes its time up there and not on its own orbit (<see cref="LoopStationAnchor.CatchesUpBeside"/>).</summary>
        internal double AheadBesideSeconds;
        /// <summary>The recorded UT its place beside the station is read at.</summary>
        internal double BesideUT => PositionUT + AheadBesideSeconds;
        /// <summary>The launch's stored leftover (seconds).</summary>
        internal double LeftoverSeconds;
        /// <summary>The leftover the lead skew applies (the stored one, clamped to the rate limit).</summary>
        internal double AppliedLeftoverSeconds;
        internal bool LeftoverClamped;
        /// <summary>The knob's body-fixed shift for this member and frame (the engine fills it).</summary>
        internal double KnobShiftSeconds;
        /// <summary>PositionUT - loopUT - SkewSeconds: nonzero only when a loiter extension's
        /// wrapped rev puts the skewed instant on the other side of a wrap (a whole number of
        /// parking revs, GhostPlaybackLogic.LoopApproachTimeline).</summary>
        internal double WrapSeconds;
        /// <summary>The coast lead at the drawn instant (a direct hop's extra laps,
        /// GhostPlaybackLogic.LoopApproachTimeline.CoastLeadAt): inside the hold every instant has
        /// one PositionUT, and an orbit is read at PositionUT plus this. 0 outside a hold.</summary>
        internal double CoastLeadSeconds;
        /// <summary>While <see cref="SkewSeconds"/> grows or goes back: by how much in all, since when and for how long. 0 where it
        /// stays as it is.</summary>
        internal double RampSeconds, RampSinceSeconds, RampLastsSeconds;
        internal uint StationPid;
        internal string StationGuid;
        /// <summary>The approach run's first section (the plan's <see cref="LoopStationApproachPlan.SectionIndex"/>).</summary>
        internal int SectionIndex;
        /// <summary>The approach run's last section (the plan's run end); see
        /// <see cref="RunLastSectionIndex"/>.</summary>
        internal int LastSectionIndex;
        /// <summary>The plan's dock instant (recorded UT): a live frame past the section's end
        /// is still drawn against the station up to here.</summary>
        internal double DockUT;
        /// <summary>The plan's <see cref="LoopStationApproachPlan.ReanchoredFrames"/> (null on a
        /// plan whose run is anchored to the station itself).</summary>
        internal List<TrajectoryPoint> ReanchoredFrames;
        /// <summary><see cref="LoopStationApproachPlan.IsTurnedRound"/>.</summary>
        internal bool IsTurnedRound;
        /// <summary>The plan's <see cref="LoopStationApproachPlan.FramesAlongOrbit"/>.</summary>
        internal bool FramesAlongOrbit;
        /// <summary>The plan's <see cref="LoopStationApproachPlan.BesideFrames"/>.</summary>
        internal List<TrajectoryPoint> BesideFrames;
        /// <summary>The plan's <see cref="LoopStationApproachPlan.Port"/>.</summary>
        internal StationDockPort Port;

        internal bool IsActive => Stretch != StationApproachStretch.None;

        /// <summary>True when the frame carries re-anchored frames.</summary>
        internal bool IsReanchored => ReanchoredFrames != null && ReanchoredFrames.Count > 0;

        /// <summary>True when no section of the recording is the station's: a ship guided along its orbit, and that
        /// ship standing docked. It is drawn on its own path first and taken to the station from there.</summary>
        internal bool IsBesideNoSection => IsReanchored && SectionIndex < 0;

        /// <summary>The run's last section index (<see cref="SectionIndex"/> for a one-section run).</summary>
        internal int RunLastSectionIndex => LastSectionIndex >= SectionIndex ? LastSectionIndex : SectionIndex;

        /// <summary>True when the frame is drawn against the live station (hand-over or final).</summary>
        internal bool IsLiveStretch => Stretch == StationApproachStretch.HandOver
            || Stretch == StationApproachStretch.Final;

        /// <summary>True when the ship has reached the port and stands there until its clock gets to the dock (a launch
        /// that arrives early).</summary>
        internal bool StandsAtDock => IsLiveStretch && PositionUT >= DockUT;

        /// <summary>
        /// The body-fixed time shift the positioner derotates with: the knob's shift less the
        /// skew (and less a wrap, <see cref="WrapSeconds"/>), so a body-fixed sample drawn at
        /// <see cref="PositionUT"/> lands at its recorded INERTIAL position at that recorded UT
        /// (GhostPlaybackLogic.ComputeScheduledBodyFixedShiftSeconds at PositionUT).
        /// </summary>
        internal double BodyFixedShiftSeconds => KnobShiftSeconds - SkewSeconds - WrapSeconds;
    }

    /// <summary>What the positioner measured after drawing a station approach frame.</summary>
    internal struct StationApproachMeasure
    {
        /// <summary>True when the live station resolved this frame.</summary>
        internal bool StationLive;
        /// <summary>Ghost root to live station root (m); NaN when the station did not resolve.</summary>
        internal double DistanceMeters;
        /// <summary>The recorded offset length at the drawn UT (m); NaN outside the section.</summary>
        internal double RecordedOffsetMeters;
        /// <summary>True when <see cref="RecordedOffset"/> holds the section's recorded offset.</summary>
        internal bool HasRecordedOffset;
        /// <summary>The section's recorded anchor-local offset at the drawn UT (m).</summary>
        internal Vector3d RecordedOffset;
        /// <summary>The ghost relative to the station in the station's own axes (m), for the
        /// seam-continuity witness and the final stretch's step check.</summary>
        internal Vector3d RelativeToStation;
        /// <summary>The body-fixed to live-anchored gap the hand-over closes (m); NaN when not drawn.</summary>
        internal double HandOverGapMeters;
    }

    /// <summary>
    /// The flight positioner's station approach seam. The engine reaches it with an
    /// <c>as</c> cast, so a positioner without it (every test fake) keeps every existing path.
    /// </summary>
    internal interface IStationApproachPositioner
    {
        /// <summary>
        /// Draws the carrier for a hand-over or final frame: the section's body-fixed sample at
        /// <paramref name="frame"/>'s PositionUT (derotated by its BodyFixedShiftSeconds), blended
        /// toward the live-anchored pose by its Weight. False when the body-fixed sample cannot be
        /// drawn (the engine then takes its ordinary chain). When the station does not resolve the
        /// body-fixed sample stays drawn and <paramref name="measure"/>.StationLive is false.
        /// </summary>
        bool TryPositionStationApproach(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state,
            in LoopStationApproachFrame frame, int sectionIndex, TrackSection section,
            out StationApproachMeasure measure);

        /// <summary>
        /// A re-anchored plan's hand-over or final frame (todo
        /// ROUTE-APPROACH-ANCHORED-TO-START-STATION): the ghost is already drawn by the ordinary
        /// chain (against the vessel the run was recorded on); blends it toward the live station
        /// pose applied to <paramref name="frame"/>'s re-anchored frames at its PositionUT by its
        /// Weight. False when the frame carries no re-anchored frames. When the station does not
        /// resolve the ordinary draw stays and <paramref name="measure"/>.StationLive is false.
        /// </summary>
        bool TryBlendReanchoredStationApproach(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state,
            in LoopStationApproachFrame frame, out StationApproachMeasure measure);

        /// <summary>Measures the ghost against the live station (a lead or timing-only frame).
        /// False when the station does not resolve.</summary>
        bool TryMeasureStation(uint stationPid, string stationGuid, GhostPlaybackState state,
            out StationApproachMeasure measure);

        /// <summary>True when the station's identity resolves to a live vessel.</summary>
        bool IsStationLive(uint stationPid, string stationGuid);
    }

    internal static class LoopStationAnchor
    {
        internal const string Tag = "StationApproach";

        /// <summary>The lead skew's largest rate (plan 2.2, owner decision Q1): the ship is drawn
        /// at most 5 percent ahead of or behind its recorded clock. The same value as
        /// MissionPeriodicity.MaxApproachSkewRate (the schedule's admissible leftover), held here
        /// as a literal so this type stays out of the Missions type knot; LoopStationAnchorTests
        /// pins the two equal.</summary>
        internal const double MaxApproachSkewRate = 0.05;

        /// <summary>The hand-over never takes less than this (seconds).</summary>
        internal const double MinHandOverSeconds = 20.0;

        // A rival's ship is drawn on the line between two samples, its station on its orbit: so far may the one be from the other.
        private const double BesideSagMeters = 0.02;
        private const double LongestBesideStep = 1.0;
        /// <summary>The most samples a rival's ship is written with beside its stations in one launch: a lap, up to about
        /// 1,300 km over Kerbin. One that is docked for long needs none of them (RivalFlight.KeepNear).</summary>
        internal const int MostBesideSamples = 24000;

        /// <summary>How many seconds a sample beside a station lasts, so far from its body.</summary>
        internal static double BesideStepSeconds(double radiusMeters, double gravParameter)
            => Math.Min(LongestBesideStep, Math.Sqrt(8.0 * BesideSagMeters * radiusMeters * radiusMeters / gravParameter));

        /// <summary>The hand-over ends no later than the recorded range first falls under this.</summary>
        internal const double DockingApproachMeters = DistanceThresholds.RelativeFrame.DockingApproachMeters;

        /// <summary>The final stretch returns the skew to 0 only when the recorded relative
        /// timeline keeps moving forward at no less than 1 - this rate (a late ship then plays at most
        /// 1.9 times as fast).</summary>
        internal const double MaxFinalReturnRate = 0.9;

        /// <summary>The same limit for a late ship whose flight ends at the dock
        /// (<see cref="EarlierHandOverEndUT"/>): at most 2.5 times as fast.</summary>
        internal const double MaxLateReturnRateAtTheEnd = 1.5;

        /// <summary>The largest slope of the smoothstep 3x^2 - 2x^3 (at x = 0.5).</summary>
        internal const double SmoothstepPeakSlope = 1.5;

        /// <summary>A dock inside this many seconds of the section end counts as "the section
        /// runs to the dock".</summary>
        internal const double SectionReachesDockToleranceSeconds = 1.0;

        /// <summary>Two foreign-anchored sections on the station whose gap is at most this many
        /// seconds belong to one approach run (the recorder closes and reopens the Relative
        /// section at an environment change; the next one starts where the last ended).</summary>
        internal const double RunGapToleranceSeconds = 1.0;

        /// <summary>3x^2 - 2x^3 on [0,1], clamped outside; zero slope at both ends. Pure.</summary>
        internal static double Smoothstep(double x)
        {
            if (double.IsNaN(x) || x <= 0.0)
                return 0.0;
            if (x >= 1.0)
                return 1.0;
            return x * x * (3.0 - 2.0 * x);
        }


        /// <summary>
        /// The largest |leftover| the lead skew can apply over a <paramref name="leadSeconds"/>
        /// stretch at no more than <see cref="MaxApproachSkewRate"/>: the ramp ends at E - L, so it
        /// lasts lead - L, and its peak rate is 1.5 |L| / (lead - L); rate * lead / (1.5 + rate)
        /// keeps that peak under the limit for either sign. The one limit both the lead clamp
        /// (<see cref="ClampLeftoverToRate"/>) and the schedule's station tolerance
        /// (MissionPeriodicity.ComputeStationToleranceSeconds) read, so the schedule never accepts
        /// a launch whose leftover the skew cannot absorb. NaN on a NaN, infinite or non-positive
        /// lead. Pure.
        /// </summary>
        internal static double MaxAbsorbableLeftoverSeconds(double leadSeconds)
        {
            if (double.IsNaN(leadSeconds) || double.IsInfinity(leadSeconds) || leadSeconds <= 0.0)
                return double.NaN;
            return MaxApproachSkewRate * leadSeconds / (SmoothstepPeakSlope + MaxApproachSkewRate);
        }

        /// <summary>
        /// The leftover the lead skew can apply over a <paramref name="leadSeconds"/> stretch:
        /// clamped to <see cref="MaxAbsorbableLeftoverSeconds"/>. The rest is left to the
        /// hand-over. Pure.
        /// </summary>
        internal static double ClampLeftoverToRate(double leftoverSeconds, double leadSeconds, out bool clamped)
        {
            clamped = false;
            if (double.IsNaN(leftoverSeconds) || double.IsInfinity(leftoverSeconds)
                || double.IsNaN(leadSeconds) || leadSeconds <= 0.0)
                return double.NaN;
            double limit = MaxAbsorbableLeftoverSeconds(leadSeconds);
            if (Math.Abs(leftoverSeconds) <= limit)
                return leftoverSeconds;
            clamped = true;
            return leftoverSeconds > 0.0 ? limit : -limit;
        }

        /// <summary>
        /// The hand-over end: the first recorded instant the section's offset falls under
        /// <see cref="DockingApproachMeters"/> (the section end when it never does), never less
        /// than <see cref="MinHandOverSeconds"/> after <paramref name="meetingUT"/>, and never past
        /// <paramref name="dockUT"/>. Pure.
        /// </summary>
        internal static double ComputeHandOverEndUT(
            List<TrajectoryPoint> relativeFrames, double meetingUT, double sectionEndUT, double dockUT)
        {
            if (double.IsNaN(meetingUT))
                return double.NaN;
            double under = double.IsNaN(sectionEndUT) ? dockUT : sectionEndUT;
            if (relativeFrames != null)
            {
                for (int i = 0; i < relativeFrames.Count; i++)
                {
                    TrajectoryPoint p = relativeFrames[i];
                    if (p.ut < meetingUT)
                        continue;
                    double range = Math.Sqrt(p.latitude * p.latitude
                        + p.longitude * p.longitude + p.altitude * p.altitude);
                    if (range < DockingApproachMeters)
                    {
                        under = p.ut;
                        break;
                    }
                }
            }
            double end = Math.Max(under, meetingUT + MinHandOverSeconds);
            if (!double.IsNaN(dockUT) && end > dockUT)
                end = dockUT;
            return end;
        }

        /// <summary>
        /// Where the hand-over ends for a ship <paramref name="lateSeconds"/> late whose flight ends at the dock: early
        /// enough for the last stretch to make the time up within <see cref="MaxFinalReturnRate"/>, but never under
        /// <see cref="MinHandOverSeconds"/> after the meeting. The time is not made up during the hand-over: there the ship
        /// is still drawn partly on its own orbit, where a second is kilometres. When even that stretch would play faster
        /// than <see cref="MaxLateReturnRateAtTheEnd"/>, <paramref name="handOverEndUT"/> as it was. Pure.
        /// </summary>
        internal static double EarlierHandOverEndUT(
            double meetingUT, double handOverEndUT, double dockUT, double lateSeconds)
        {
            double needed = lateSeconds * (1.0 + SmoothstepPeakSlope / MaxFinalReturnRate);
            double end = Math.Min(handOverEndUT, Math.Max(meetingUT + MinHandOverSeconds, dockUT - needed));
            return LateReturnRate(dockUT - end, lateSeconds) <= MaxLateReturnRateAtTheEnd ? end : handOverEndUT;
        }

        // With a docked stay the rest of a late ship's approach runs into the stay at its own speed
        // (GhostPlaybackLogic.DockedHoldUT). A flight that ends at this dock has no stay, and would stop being
        // drawn short of the port.
        private static bool IsLateAtItsEnd(LoopStationApproachPlan plan, double appliedLeftoverSeconds)
            => appliedLeftoverSeconds < 0.0 && double.IsNaN(plan.DockedHoldEndUT);

        /// <summary>Where the hand-over of a launch ends whose ship is <paramref name="appliedLeftoverSeconds"/> early
        /// (negative: late), given the plan's own dates on any one axis. Pure.</summary>
        internal static double HandOverEndOf(
            LoopStationApproachPlan plan, double appliedLeftoverSeconds, double meetingUT, double handOverEndUT, double dockUT)
            => IsLateAtItsEnd(plan, appliedLeftoverSeconds)
                ? EarlierHandOverEndUT(meetingUT, handOverEndUT, dockUT, -appliedLeftoverSeconds) : handOverEndUT;

        /// <summary>The largest rate at which a last stretch of <paramref name="recordedSeconds"/> gives
        /// <paramref name="lateSeconds"/> back; infinite when it is no longer than they are. Pure.</summary>
        private static double LateReturnRate(double recordedSeconds, double lateSeconds) =>
            recordedSeconds > lateSeconds
                ? SmoothstepPeakSlope * lateSeconds / (recordedSeconds - lateSeconds) : double.PositiveInfinity;

        /// <summary>
        /// A re-anchored approach run (todo ROUTE-APPROACH-ANCHORED-TO-START-STATION) is split in
        /// three equal parts between its start (never before the carrier's window) and the dock:
        /// the first is drawn as recorded against the other vessel (the lead stretch), the second
        /// blends onto the live station (the hand-over, never under
        /// <see cref="MinHandOverSeconds"/>), the third is drawn on the live station (final). A
        /// route ship that undocks from one station and docks at another nearby flies its whole
        /// trip inside the docking-approach distance, so the range rule
        /// (<see cref="ComputeHandOverEndUT"/>) would leave it 20 s to cross the whole gap between
        /// where the two live stations are and where the recording had them.
        /// </summary>
        internal const double ReanchoredStretchFraction = 1.0 / 3.0;

        /// <summary>
        /// The meeting instant and hand-over end of a re-anchored run that starts at
        /// <paramref name="runStartUT"/> (clamped to <paramref name="windowStartUT"/>) and docks at
        /// <paramref name="dockUT"/> (<see cref="ReanchoredStretchFraction"/>). False when the run
        /// does not end after it starts or a time is not finite. Pure.
        /// </summary>
        internal static bool ComputeReanchoredStretches(
            double runStartUT, double windowStartUT, double dockUT,
            out double meetingUT, out double handOverEndUT)
        {
            meetingUT = double.NaN;
            handOverEndUT = double.NaN;
            if (double.IsNaN(runStartUT) || double.IsInfinity(runStartUT)
                || double.IsNaN(dockUT) || double.IsInfinity(dockUT))
                return false;
            double start = !double.IsNaN(windowStartUT) && windowStartUT > runStartUT ? windowStartUT : runStartUT;
            double span = dockUT - start;
            if (!(span > 0.0))
                return false;
            meetingUT = start + span * ReanchoredStretchFraction;
            handOverEndUT = Math.Min(dockUT, meetingUT + Math.Max(MinHandOverSeconds, span * ReanchoredStretchFraction));
            return true;
        }

        /// <summary>
        /// The approach run's anchor-local frames (recorded against another vessel X) turned into
        /// the station's anchor-local frame, given the station's pose in X's frame at the dock
        /// (<paramref name="stationOffset"/> = Inverse(X.rotation) * (station - X),
        /// <paramref name="stationRotation"/> = Inverse(X.rotation) * station.rotation): each
        /// offset becomes Inverse(stationRotation) * (offset - stationOffset) and each rotation
        /// Inverse(stationRotation) * rotation, the recorder's own frame contract with X standing
        /// in for the world. Exact at the dock; before it the station is taken to keep that pose
        /// in X's frame (two stations coasting side by side barely move against each other over
        /// one approach, and the error shrinks to nothing at the dock). Every other field of a
        /// frame is kept. Pure.
        /// </summary>
        internal static List<TrajectoryPoint> ReanchorFrames(
            List<TrajectoryPoint> runFrames, Vector3d stationOffset, Quaternion stationRotation)
        {
            var result = new List<TrajectoryPoint>(runFrames != null ? runFrames.Count : 0);
            if (runFrames == null)
                return result;
            Quaternion station = TrajectoryMath.PureNormalize(TrajectoryMath.SanitizeQuaternion(stationRotation));
            for (int i = 0; i < runFrames.Count; i++)
            {
                TrajectoryPoint p = runFrames[i];
                Vector3d local = TrajectoryMath.ComputeRelativeLocalOffset(
                    new Vector3d(p.latitude, p.longitude, p.altitude), stationOffset, station);
                Quaternion rot = TrajectoryMath.ComputeRelativeLocalRotation(
                    TrajectoryMath.SanitizeQuaternion(p.rotation), station);
                p.latitude = local.x;
                p.longitude = local.y;
                p.altitude = local.z;
                p.rotation = rot;
                result.Add(p);
            }
            return result;
        }

        /// <summary>
        /// Where a frame along the station's orbit (<see cref="LoopStationApproachFrame.FramesAlongOrbit"/>) puts the ship,
        /// in the live station's own frame. The ship keeps the attitude it is drawn with. With the station's samples for the
        /// last seconds (<see cref="LoopStationApproachPlan.BesideFrames"/>) the way in leads to the first of them, however the
        /// station is turned now, and from there on they place the ship and turn it. Pure.
        /// </summary>
        /// <param name="position">The live station from its planet, and <paramref name="velocity"/>, both in an orbit's own
        /// right-handed frame; <paramref name="hull"/> and <paramref name="shipFacing"/> are attitudes in the scene's.</param>
        internal static bool TryResolveAlongOrbit(
            in LoopStationApproachFrame frame, Vector3d position, Vector3d velocity, Quaternion hull, Quaternion shipFacing,
            out Vector3d offset, out Quaternion rotation)
        {
            rotation = TrajectoryMath.ComputeRelativeLocalRotation(shipFacing, hull);
            if (!TryPlaceAlongOrbit(frame, frame.BesideUT, position, velocity, hull, out offset))
                return false;
            List<TrajectoryPoint> beside = frame.BesideFrames;
            if (beside == null || beside.Count < 2)
                return true;
            double ut = frame.BesideUT, from = beside[0].ut;
            if (!TryInterpolateRelativeOffset(beside, Math.Max(ut, from), out Vector3d at, out Quaternion facing))
                return true;
            if (ut >= from)
            {
                double half = 0.5 * (beside[beside.Count - 1].ut - from);
                double turned = half > 0.0 ? Smoothstep((ut - from) / half) : 1.0;
                offset = at;
                rotation = turned >= 1.0 ? facing : TrajectoryMath.PureSlerp(rotation, facing, (float)turned);
                return true;
            }
            double first = frame.ReanchoredFrames[0].ut;
            if (from > first && TryPlaceAlongOrbit(frame, from, position, velocity, hull, out Vector3d ledTo))
                offset += (at - ledTo) * Smoothstep((ut - first) / (from - first));
            return true;
        }

        private static bool TryPlaceAlongOrbit(
            in LoopStationApproachFrame frame, double ut, Vector3d position, Vector3d velocity, Quaternion hull, out Vector3d offset)
        {
            if (!TryInterpolateRelativeOffset(frame.ReanchoredFrames, ut, out Vector3d along, out _)
                || !OrbitAxes.TryOutOf(position, velocity, along, out offset))
            {
                offset = Vector3d.zero;
                return false;
            }
            offset = TrajectoryMath.ComputeRelativeLocalOffset(offset.xzy, Vector3d.zero, hull);
            return true;
        }

        /// <summary>
        /// The frame at loop time <paramref name="loopUT"/> for a launch whose stored leftover is
        /// <paramref name="leftoverSeconds"/> (positive = the ghost is late: it is drawn ahead).
        /// <see cref="StationApproachStretch.None"/> (skew 0, PositionUT = loopUT) when there is no
        /// plan, no leftover, or the loop clock is before the lead ramp. Pure.
        /// </summary>
        internal static LoopStationApproachFrame ComputeFrame(
            LoopStationApproachPlan plan, double loopUT, double leftoverSeconds, bool onTurnedWay = false)
            => ComputeFrameOnAxis(plan, loopUT, leftoverSeconds,
                plan == null ? double.NaN : onTurnedWay ? TurnedWayRampStartUT(plan, leftoverSeconds) : plan.RampStartUT, plan?.MeetingUT ?? double.NaN,
                plan?.HandOverEndUT ?? double.NaN, plan?.DockUT ?? double.NaN, onTurnedWay);

        /// <summary>The shortest lead of a ship on a path turned after a dock (seconds).</summary>
        internal const double TurnedWayLeadSeconds = 600.0;

        /// <summary>
        /// Where the lead begins on a path turned after a dock: no sooner than the leftover needs. Such a way is flown on its
        /// own time, and only a station nudged since leaves one; the later the lead, the more of the way the ship is on
        /// where that nudge moves nothing. Pure.
        /// </summary>
        internal static double TurnedWayRampStartUT(LoopStationApproachPlan plan, double leftoverSeconds)
            => Math.Max(plan.RampStartUT, plan.MeetingUT
                - Math.Max(TurnedWayLeadSeconds, Math.Abs(leftoverSeconds) / MaxAbsorbableLeftoverSeconds(1.0)));

        /// <summary>
        /// Whether a ship <paramref name="lateSeconds"/> late makes its time up beside the station, from the meeting to the dock
        /// <paramref name="secondsToDock"/> after it: when the last stretch, <paramref name="finalSeconds"/> long, is too short
        /// for that and the whole approach is not (<see cref="MaxLateReturnRateAtTheEnd"/>). The ship leaves its own orbit at
        /// the time it is there meanwhile: a second on it is kilometres. Pure.
        /// </summary>
        internal static bool CatchesUpBeside(double lateSeconds, double finalSeconds, double secondsToDock)
            => lateSeconds > 0.0 && secondsToDock > 0.0
                && !(finalSeconds > 0.0 && SmoothstepPeakSlope * lateSeconds <= MaxFinalReturnRate * finalSeconds)
                && SmoothstepPeakSlope * lateSeconds <= MaxLateReturnRateAtTheEnd * secondsToDock;

        /// <summary>
        /// The frame on one time axis: <paramref name="loopUT"/> and the plan's instants
        /// <paramref name="rampStartUT"/>, <paramref name="meetingUT"/>,
        /// <paramref name="handOverEndUT"/> and <paramref name="dockUT"/> all read on it, and the
        /// returned PositionUT is on it too. The recorded axis (the plan's own instants and the
        /// loopUT) is <see cref="ComputeFrame"/>; a launch whose phasing knob replays a parking
        /// rev reads its own timeline (GhostPlaybackLogic.ComputeStationApproachFrame), so the
        /// approach runs once per cycle. <paramref name="onTurnedWay"/>: the ship comes on a path turned after its last dock,
        /// where a nudge of the station it left makes it late by more than a launch that waits for its stations ever is. Pure.
        /// </summary>
        internal static LoopStationApproachFrame ComputeFrameOnAxis(
            LoopStationApproachPlan plan, double loopUT, double leftoverSeconds,
            double rampStartUT, double meetingUT, double handOverEndUT, double dockUT, bool onTurnedWay = false)
        {
            double a = rampStartUT;
            double e = meetingUT;
            double h = handOverEndUT;
            double d = dockUT;
            var frame = new LoopStationApproachFrame
            {
                Stretch = StationApproachStretch.None,
                SkewSeconds = 0.0,
                Weight = 0.0,
                PositionUT = loopUT,
                LeftoverSeconds = leftoverSeconds,
                AppliedLeftoverSeconds = double.NaN,
                SectionIndex = -1,
                LastSectionIndex = -1,
                DockUT = double.NaN,
            };
            if (plan == null || double.IsNaN(loopUT))
                return frame;
            frame.StationPid = plan.StationPid;
            frame.StationGuid = plan.StationGuid;
            frame.SectionIndex = plan.SectionIndex;
            frame.LastSectionIndex = plan.RunLastSectionIndex;
            frame.DockUT = plan.DockUT;
            frame.ReanchoredFrames = plan.ReanchoredFrames;
            frame.IsTurnedRound = plan.IsTurnedRound;
            frame.FramesAlongOrbit = plan.FramesAlongOrbit;
            frame.BesideFrames = plan.BesideFrames;
            frame.Port = plan.Port;

            double lead = e - a;
            double l = 0.0;
            bool clamped = false;
            if (lead == 0.0 && plan.Mode == StationApproachMode.LiveApproach)
                clamped = Math.Abs(leftoverSeconds) > 0.0;
            else
                l = ClampLeftoverToRate(leftoverSeconds, lead, out clamped);
            if (double.IsNaN(l))
                return frame;
            frame.AppliedLeftoverSeconds = l;
            frame.LeftoverClamped = clamped;
            if (loopUT < a)
                return frame;

            double b = e - l;
            if (loopUT < b)
            {
                double s = Smoothstep((loopUT - a) / (b - a));
                frame.Stretch = StationApproachStretch.Lead;
                frame.SkewSeconds = l * s;
                frame.PositionUT = loopUT + frame.SkewSeconds;
                frame.RampSeconds = l;
                frame.RampSinceSeconds = loopUT - a;
                frame.RampLastsSeconds = b - a;
                return frame;
            }

            if (plan.Mode == StationApproachMode.TimingOnly)
            {
                frame.Stretch = StationApproachStretch.Lead;
                frame.SkewSeconds = l;
                frame.PositionUT = loopUT + l;
                if (!double.IsNaN(d) && l > 0.0 && frame.PositionUT >= d)
                {
                    frame.Stretch = StationApproachStretch.Docked;
                    frame.PositionUT = d;
                }
                return frame;
            }

            bool lateAtItsEnd = IsLateAtItsEnd(plan, l);
            h = HandOverEndOf(plan, l, e, h, d);

            double u = loopUT + l;
            if (onTurnedWay && !lateAtItsEnd && CatchesUpBeside(-l, d - (h - l), d - b))
            {
                double left = l * (1.0 - Smoothstep((loopUT - b) / (d - b)));
                double beside = Math.Min(d, loopUT + left);
                bool onOwnPath = beside < h;
                frame.Stretch = onOwnPath ? StationApproachStretch.HandOver : StationApproachStretch.Final;
                frame.Weight = onOwnPath && h > e ? Smoothstep((beside - e) / (h - e)) : 1.0;
                frame.SkewSeconds = onOwnPath ? l : left;
                frame.PositionUT = onOwnPath ? u : beside;
                frame.AheadBesideSeconds = beside - frame.PositionUT;
                return frame;
            }
            if (u < h)
            {
                frame.Stretch = StationApproachStretch.HandOver;
                frame.SkewSeconds = l;
                frame.PositionUT = u;
                double over = h > e ? (u - e) / (h - e) : 1.0;
                // Later than it can make up: it flies its last seconds into the stay, where it is drawn beside the station alone.
                if (onTurnedWay && l < 0.0 && !lateAtItsEnd && d > b)
                    over = Math.Max(over, (loopUT - b) / (d - b));
                frame.Weight = Smoothstep(over);
                return frame;
            }

            frame.Stretch = StationApproachStretch.Final;
            frame.Weight = 1.0;
            double c = h - l;
            double span = d - c;
            double maxRate = lateAtItsEnd ? MaxLateReturnRateAtTheEnd : MaxFinalReturnRate;
            if (span > 0.0 && SmoothstepPeakSlope * Math.Abs(l) / span <= maxRate)
            {
                double s = Smoothstep((loopUT - c) / span);
                frame.SkewSeconds = l * (1.0 - s);
                frame.PositionUT = loopUT + frame.SkewSeconds;
                frame.RampSeconds = -l;
                frame.RampSinceSeconds = loopUT - c;
                frame.RampLastsSeconds = span;
            }
            else
            {
                // A final stretch too short to return the skew without running the recorded
                // relative timeline backwards: keep it, holding the docked pose (positive) or
                // still short of the port at the dock (negative).
                frame.SkewSeconds = l;
                frame.PositionUT = double.IsNaN(d) ? u : Math.Min(u, d);
            }
            return frame;
        }

        /// <summary>
        /// The per-section decision (plan 2.4): a foreign-anchored Relative section whose
        /// identity (<paramref name="station"/>: the section pid plus the recorded station guid,
        /// the plan's, which the plan builder already matched against the recording's
        /// FOREIGN_ANCHOR guid for the section) resolves to a live vessel through
        /// <see cref="LiveStationIdentity"/> (guid, link row, or pid with an unknown guid) is
        /// drawn against it. <paramref name="loopAnchorVesselId"/> (the recording's
        /// whole-recording loop anchor) is read only for the shape test: a recording carrying it
        /// keeps that contract. Pure over the lookup.
        /// </summary>
        internal static LoopStationAnchorDecision Decide(
            TrackSection section, uint loopAnchorVesselId, LiveStationIdentity station,
            ILoopStationLiveLookup liveLookup)
        {
            if (!ForeignAnchorSection.IsForeignAnchored(section, loopAnchorVesselId))
                return LoopStationAnchorDecision.NotForeignAnchored;
            return DecideIdentity(station, liveLookup);
        }

        /// <summary>The identity half of <see cref="Decide"/>. Pure over the lookup.</summary>
        internal static LoopStationAnchorDecision DecideIdentity(
            LiveStationIdentity station, ILoopStationLiveLookup liveLookup)
        {
            if (station == null || liveLookup == null)
                return LoopStationAnchorDecision.NoLiveVessel;
            LiveStationMatch match = liveLookup.ResolveLiveStation(station, out bool otherLaunch);
            if (match != LiveStationMatch.None)
                return LoopStationAnchorDecision.LiveAnchored;
            return otherLaunch ? LoopStationAnchorDecision.DifferentLaunch : LoopStationAnchorDecision.NoLiveVessel;
        }

        /// <summary>
        /// The UT the section's body-fixed shadow is sampled at for a frame drawn at
        /// <paramref name="positionUT"/>: clamped into the shadow's recorded range, so a final
        /// frame past the section's end (up to the dock) still draws, its weight-1 live pose then
        /// replacing the sample. Unchanged when the shadow has under two samples. Pure.
        /// </summary>
        internal static double ResolveBodyFixedSampleUT(TrackSection section, double positionUT)
        {
            List<TrajectoryPoint> shadow = section.bodyFixedFrames;
            if (shadow == null || shadow.Count < 2 || double.IsNaN(positionUT))
                return positionUT;
            double first = shadow[0].ut;
            double last = shadow[shadow.Count - 1].ut;
            if (positionUT > last)
                return last;
            if (positionUT < first)
                return first;
            return positionUT;
        }

        /// <summary>
        /// The run piece a drawn UT belongs to: the latest section of
        /// [<paramref name="first"/>, <paramref name="last"/>] that starts at or before
        /// <paramref name="ut"/> (so a UT in a small gap between two pieces stays with the earlier
        /// one), <paramref name="first"/> before the run. -1 on a bad range. Pure.
        /// </summary>
        internal static int ResolveRunSectionAt(IReadOnlyList<TrackSection> sections, int first, int last, double ut)
        {
            if (sections == null || first < 0 || last < first || last >= sections.Count)
                return -1;
            int found = first;
            for (int k = first + 1; k <= last; k++)
            {
                if (sections[k].startUT <= ut)
                    found = k;
                else
                    break;
            }
            return found;
        }

        /// <summary>
        /// The body-fixed shadow sample a drawn UT reads across the approach run
        /// [<paramref name="first"/>, <paramref name="last"/>]: the latest piece with at least two
        /// shadow samples whose first sample is at or before <paramref name="positionUT"/>, the UT
        /// clamped into that piece's shadow (a UT past it, in a gap or past the run, holds its last
        /// sample); before every shadow, the first piece's first sample. The recorder starts a
        /// piece's samples at the previous piece's last one, so a piece whose own shadow is short
        /// is carried by its neighbour. False when no piece has two samples. Pure.
        /// </summary>
        internal static bool TryResolveRunBodyFixedSample(
            IReadOnlyList<TrackSection> sections, int first, int last, double positionUT,
            out int sectionIndex, out double sampleUT)
        {
            sectionIndex = -1;
            sampleUT = positionUT;
            if (sections == null || first < 0 || last < first || last >= sections.Count || double.IsNaN(positionUT))
                return false;
            int firstUsable = -1;
            for (int k = first; k <= last; k++)
            {
                List<TrajectoryPoint> shadow = sections[k].bodyFixedFrames;
                if (shadow == null || shadow.Count < 2)
                    continue;
                if (firstUsable < 0)
                    firstUsable = k;
                if (shadow[0].ut <= positionUT)
                    sectionIndex = k;
            }
            if (firstUsable < 0)
                return false;
            if (sectionIndex < 0)
            {
                sectionIndex = firstUsable;
                sampleUT = sections[firstUsable].bodyFixedFrames[0].ut;
                return true;
            }
            sampleUT = ResolveBodyFixedSampleUT(sections[sectionIndex], positionUT);
            return true;
        }

        /// <summary>
        /// The recorded anchor-local offset and rotation at <paramref name="ut"/> across the
        /// approach run [<paramref name="first"/>, <paramref name="last"/>]: inside a piece's
        /// frames, that piece's interpolation; between one piece's last frame and the next piece's
        /// first, linear between the two; clamped to the run's first / last frame. False when no
        /// piece has a frame. Pure.
        /// </summary>
        internal static bool TryInterpolateRunOffset(
            IReadOnlyList<TrackSection> sections, int first, int last, double ut,
            out Vector3d offset, out Quaternion rotation)
        {
            offset = Vector3d.zero;
            rotation = Quaternion.identity;
            if (sections == null || first < 0 || last < first || last >= sections.Count || double.IsNaN(ut))
                return false;
            int firstWithFrames = -1;
            int at = -1;
            for (int k = first; k <= last; k++)
            {
                List<TrajectoryPoint> frames = sections[k].frames;
                if (frames == null || frames.Count == 0)
                    continue;
                if (firstWithFrames < 0)
                    firstWithFrames = k;
                if (frames[0].ut <= ut)
                    at = k;
            }
            if (firstWithFrames < 0)
                return false;
            if (at < 0)
                return TryInterpolateRelativeOffset(sections[firstWithFrames].frames, ut, out offset, out rotation);
            List<TrajectoryPoint> own = sections[at].frames;
            TrajectoryPoint lastOwn = own[own.Count - 1];
            if (ut <= lastOwn.ut)
                return TryInterpolateRelativeOffset(own, ut, out offset, out rotation);
            for (int n = at + 1; n <= last; n++)
            {
                List<TrajectoryPoint> next = sections[n].frames;
                if (next == null || next.Count == 0)
                    continue;
                TrajectoryPoint firstNext = next[0];
                double dt = firstNext.ut - lastOwn.ut;
                double t = dt > 1e-9 ? (ut - lastOwn.ut) / dt : 1.0;
                if (t < 0.0) t = 0.0;
                else if (t > 1.0) t = 1.0;
                offset = new Vector3d(
                    lastOwn.latitude + (firstNext.latitude - lastOwn.latitude) * t,
                    lastOwn.longitude + (firstNext.longitude - lastOwn.longitude) * t,
                    lastOwn.altitude + (firstNext.altitude - lastOwn.altitude) * t);
                rotation = TrajectoryMath.PureSlerp(lastOwn.rotation, firstNext.rotation, (float)t);
                return true;
            }
            return TryInterpolateRelativeOffset(own, ut, out offset, out rotation);
        }

        /// <summary>The approach run's anchor-local frames in time order (each piece's frames, a
        /// sample a piece repeats from its predecessor dropped). Built once per plan build. Pure.</summary>
        internal static List<TrajectoryPoint> CollectRunFrames(IReadOnlyList<TrackSection> sections, int first, int last)
        {
            var result = new List<TrajectoryPoint>();
            if (sections == null || first < 0 || last < first || last >= sections.Count)
                return result;
            for (int k = first; k <= last; k++)
            {
                List<TrajectoryPoint> frames = sections[k].frames;
                if (frames == null)
                    continue;
                for (int i = 0; i < frames.Count; i++)
                {
                    if (result.Count > 0 && frames[i].ut <= result[result.Count - 1].ut)
                        continue;
                    result.Add(frames[i]);
                }
            }
            return result;
        }

        /// <summary>
        /// The section's recorded anchor-local offset (metres) and rotation at
        /// <paramref name="ut"/>: linear in the offset, slerp in the rotation, clamped to the
        /// first / last frame. False on no frames. Pure.
        /// </summary>
        internal static bool TryInterpolateRelativeOffset(
            List<TrajectoryPoint> frames, double ut, out Vector3d offset, out Quaternion rotation)
        {
            offset = Vector3d.zero;
            rotation = Quaternion.identity;
            if (frames == null || frames.Count == 0 || double.IsNaN(ut))
                return false;
            if (frames.Count == 1 || ut <= frames[0].ut)
            {
                TrajectoryPoint p = frames[0];
                offset = new Vector3d(p.latitude, p.longitude, p.altitude);
                rotation = TrajectoryMath.SanitizeQuaternion(p.rotation);
                return true;
            }
            int last = frames.Count - 1;
            if (ut >= frames[last].ut)
            {
                TrajectoryPoint p = frames[last];
                offset = new Vector3d(p.latitude, p.longitude, p.altitude);
                rotation = TrajectoryMath.SanitizeQuaternion(p.rotation);
                return true;
            }
            int lo = 0, hi = last;
            while (hi - lo > 1)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (frames[mid].ut <= ut) lo = mid;
                else hi = mid;
            }
            TrajectoryPoint before = frames[lo];
            TrajectoryPoint after = frames[hi];
            double dt = after.ut - before.ut;
            double t = dt > 1e-9 ? (ut - before.ut) / dt : 0.0;
            if (t < 0.0) t = 0.0;
            else if (t > 1.0) t = 1.0;
            offset = new Vector3d(
                before.latitude + (after.latitude - before.latitude) * t,
                before.longitude + (after.longitude - before.longitude) * t,
                before.altitude + (after.altitude - before.altitude) * t);
            rotation = TrajectoryMath.PureSlerp(before.rotation, after.rotation, (float)t);
            return true;
        }

        /// <summary>The live-anchored pose: the station's world pose applied to the recorded
        /// anchor-local offset and rotation (the recorder's frame). Pure.</summary>
        internal static void ResolveLiveAnchoredPose(
            Vector3d stationPosition, Quaternion stationRotation,
            Vector3d offset, Quaternion relativeRotation,
            out Vector3d position, out Quaternion rotation)
        {
            position = TrajectoryMath.ResolveRelativePlaybackPosition(
                stationPosition, stationRotation, offset.x, offset.y, offset.z);
            rotation = TrajectoryMath.ResolveRelativePlaybackRotation(stationRotation, relativeRotation);
        }

        /// <summary>Position blend: lerp from body-fixed to live by <paramref name="weight"/>. Pure.</summary>
        internal static Vector3d BlendPosition(Vector3d bodyFixed, Vector3d live, double weight)
        {
            if (weight <= 0.0) return bodyFixed;
            if (weight >= 1.0) return live;
            return bodyFixed + (live - bodyFixed) * weight;
        }

        /// <summary>Attitude blend: slerp from body-fixed to live by <paramref name="weight"/>. Pure.</summary>
        internal static Quaternion BlendRotation(Quaternion bodyFixed, Quaternion live, double weight)
        {
            if (weight <= 0.0) return bodyFixed;
            if (weight >= 1.0) return live;
            return TrajectoryMath.PureSlerp(bodyFixed, live, (float)weight);
        }

        /// <summary>
        /// The seam-continuity witness: how far <paramref name="current"/> lands from the
        /// constant-velocity extrapolation of the two previous samples (station-relative
        /// vectors at real times <paramref name="t0"/> &lt; <paramref name="t1"/> &lt;
        /// <paramref name="t2"/>). A continuous position and velocity give a jump of the order of
        /// the acceleration times dt squared. NaN on degenerate times. Pure.
        /// </summary>
        internal static double ExtrapolationJumpMeters(
            Vector3d r0, double t0, Vector3d r1, double t1, Vector3d current, double t2)
        {
            double dt01 = t1 - t0;
            double dt12 = t2 - t1;
            if (!(dt01 > 0.0) || !(dt12 >= 0.0))
                return double.NaN;
            Vector3d predicted = r1 + (r1 - r0) * (dt12 / dt01);
            return (current - predicted).magnitude;
        }
    }
}
