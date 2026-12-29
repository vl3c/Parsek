using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Loop turn-back (owner ruling 2026-12-09, "Burn stays with its orbit"; todo
    // LOOP-BODY-FIXED-PHASE-MISMATCH; design-mission-periodicity.md, dead end 3's exception).
    //
    // A looped replay draws a recorded on-rails conic where it was in space at the recorded
    // UT, and an off-rails (Absolute, body-fixed lat/lon/alt) stretch against the body's
    // CURRENT rotation. Unless the body turned whole days over the replay offset the two sit
    // apart. For a body the replayed set never lands on and never flies through the air or a
    // low (Approach) pass of, the body-fixed stretch is turned back by the body's rotation over
    // the replay offset (live UT minus the drawn UT), so it is drawn where it was relative to its
    // orbit; only the ground passing below differs from the original flight. Every other body
    // keeps today's rules (body-fixed, with the M4b phasing knob's own derotation).
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>Below this replay offset no turn-back applies (float dust).</summary>
        internal const double LoopTurnBackMinSeconds = LoopTurnBack.MinSeconds;



        private static bool IsUsableTurnBackOffset(double offsetSeconds)
            => LoopTurnBack.IsUsableOffset(offsetSeconds);

        /// <summary>
        /// The state's turn-back for an Absolute point on <paramref name="bodyName"/>
        /// (<see cref="LoopTurnBack.BodyFixedShiftFor"/> over the fields the engine stamps).
        /// The knob shift for a null state's 0. Pure.
        /// </summary>
        internal static BodyFixedTurn ResolveStateBodyFixedShiftSeconds(GhostPlaybackState state, string bodyName)
        {
            if (state == null)
                return 0.0;
            return StateLoopTurnBack(state).BodyFixedShiftFor(bodyName);
        }

        /// <summary>
        /// A positioner entry drawing <paramref name="state"/> at <paramref name="drawnUT"/>:
        /// writes the placement's replay offset (the engine-stamped live UT minus the drawn UT;
        /// 0 outside a loop, where the engine stamps no bodies) on the state and returns the
        /// turn-back inputs. Pure over the state.
        /// </summary>
        internal static LoopTurnBack BeginLoopTurnBackPlacement(GhostPlaybackState state, double drawnUT)
        {
            if (state == null)
                return default(LoopTurnBack);
            double offset = 0.0;
            if (state.loopTurnBackBodies != null
                && !double.IsNaN(drawnUT) && !double.IsInfinity(drawnUT))
                offset = state.loopTurnBackLiveUT - drawnUT;
            state.loopReplayOffsetSeconds = offset;
            return new LoopTurnBack(offset, state.loopTurnBackBodies, drawnUT)
            {
                KnobShiftSeconds = state.bodyFixedShiftSeconds,
                StartStation = state.startStationPhase,
                CoastLeadSeconds = state.coastLeadSeconds,
                Circling = state.circling,
                ShadowSections = state.shadowSections,
                TurnedConicBodies = TurnedConicBodiesOf(state),
            }.WithLaunchTurn(state.launchCut, drawnUT);
        }

        /// <summary>
        /// The engine's stamp of one driven ghost: the loop's surface-coupled bodies (null for a
        /// ghost that is not looping this frame), the frame's live UT, and the body whose conics its
        /// trajectory already hands out turned (null for all but a turned later piece). A null state
        /// is a no-op.
        /// </summary>
        internal static void StampLoopTurnBack(GhostPlaybackState state, LoopTurnBackBodies bodies, double liveUT,
            TurnedBodies turnedConicBodies = default(TurnedBodies))
        {
            if (state == null)
                return;
            state.loopTurnBackBodies = bodies;
            state.loopTurnBackLiveUT = liveUT;
            state.turnedConicBodies = turnedConicBodies;
            state.startStationPhase = default(StartStationPhase);
            state.coastLeadSeconds = 0.0;
            state.circling = null;
            state.shadowSections = false;
            state.dockedHold = null;
            state.launchCut = null;
            if (bodies == null)
                state.loopReplayOffsetSeconds = 0.0;
        }

        /// <summary>The state's stamped turn-back inputs (default for a null state). Pure.</summary>
        internal static LoopTurnBack StateLoopTurnBack(GhostPlaybackState state)
        {
            return state == null
                ? default(LoopTurnBack)
                : new LoopTurnBack(state.loopReplayOffsetSeconds, state.loopTurnBackBodies,
                    state.loopTurnBackLiveUT - state.loopReplayOffsetSeconds)
                {
                    KnobShiftSeconds = state.bodyFixedShiftSeconds,
                    StartStation = state.startStationPhase,
                    CoastLeadSeconds = state.coastLeadSeconds,
                    Circling = state.circling,
                    ShadowSections = state.shadowSections,
                    TurnedConicBodies = TurnedConicBodiesOf(state),
                }.WithLaunchTurn(state.launchCut, state.loopTurnBackLiveUT - state.loopReplayOffsetSeconds);
        }

        /// <summary>
        /// Environments that can keep a body-fixed stretch on its ground:
        /// surface (mobile or stationary), atmospheric, and an airless-body Approach pass. Pure.
        /// </summary>
        internal static bool IsSurfaceCoupledEnvironment(SegmentEnvironment env)
        {
            return env == SegmentEnvironment.Atmospheric
                || env == SegmentEnvironment.SurfaceMobile
                || env == SegmentEnvironment.SurfaceStationary
                || env == SegmentEnvironment.Approach;
        }

        /// <summary>A re-aim window carries no sections; its recorded data is its inner trajectory's.</summary>
        internal static IPlaybackTrajectory UnwrapForTurnBack(IPlaybackTrajectory traj)
            => LoopTurnBackBodies.Unwrap(traj);

        /// <summary>
        /// Adds to <paramref name="into"/> every body <paramref name="traj"/> is surface-coupled
        /// to: the body of each section that meets the ground (<see cref="MeetsTheGround"/>; its body-fixed frames,
        /// its frames, or its checkpoints name it), the body it ended Landed, Splashed or
        /// Destroyed on, and, for a trajectory with points but no sections (nothing classifies
        /// them), every body its points name. Conservative: an unknown reads as coupled.
        /// <paramref name="among"/>: the list the recording stands in, for the pieces it was cut from. Only
        /// what it did after <paramref name="afterUT"/> and before <paramref name="beforeUT"/> counts.
        /// <paramref name="turnsInTheAirOf"/>: a body whose air belongs to the path and not to the ground under it, on
        /// a recording that does not come down there (<see cref="UnitAirOfThePath"/>); null for none. Pure.
        /// </summary>
        internal static void CollectSurfaceCoupledBodies(
            IPlaybackTrajectory traj, HashSet<string> into, IReadOnlyList<IPlaybackTrajectory> among,
            double afterUT = double.NegativeInfinity, double beforeUT = double.PositiveInfinity, string turnsInTheAirOf = null)
        {
            traj = UnwrapForTurnBack(traj);
            if (traj == null || into == null || !(traj.EndUT > afterUT) || !(traj.StartUT < beforeUT))
                return;

            List<TrackSection> sections = traj.TrackSections;
            if (sections != null && sections.Count > 0)
            {
                ReadGroundEnds(traj, among, out int risesTo, out int fallsFrom);
                for (int s = 0; s < sections.Count; s++)
                {
                    TrackSection section = sections[s];
                    bool fromOrToGround = s < risesTo || s >= fallsFrom;
                    if (!(section.endUT > afterUT) || !(section.startUT < beforeUT)
                        || !MeetsTheGround(section.environment, fromOrToGround)
                        || (!fromOrToGround && section.environment == SegmentEnvironment.Atmospheric
                            && turnsInTheAirOf != null && SectionBody(section) == turnsInTheAirOf))
                        continue;
                    AddFrameBodies(section.bodyFixedFrames, into);
                    AddFrameBodies(section.frames, into);
                    if (section.checkpoints != null)
                        for (int c = 0; c < section.checkpoints.Count; c++)
                            AddBody(section.checkpoints[c].bodyName, into);
                }
            }
            else if (traj.Points != null)
            {
                for (int p = 0; p < traj.Points.Count; p++)
                    if (traj.Points[p].ut > afterUT && traj.Points[p].ut < beforeUT)
                        AddBody(traj.Points[p].bodyName, into);
            }

            TerminalState? terminal = traj.EndUT < beforeUT ? traj.TerminalStateValue : null;
            if (terminal == TerminalState.Landed
                || terminal == TerminalState.Splashed
                || terminal == TerminalState.Destroyed)
            {
                AddBody(traj.EndpointBodyName, into);
                if (traj.SurfacePos.HasValue)
                    AddBody(traj.SurfacePos.Value.body, into);
                if (string.IsNullOrEmpty(traj.EndpointBodyName)
                    && traj.Points != null && traj.Points.Count > 0)
                    AddBody(traj.Points[traj.Points.Count - 1].bodyName, into);
            }
        }

        private static string SectionBody(TrackSection section)
            => section.bodyFixedFrames?.Count > 0 ? section.bodyFixedFrames[0].bodyName
                : section.frames?.Count > 0 ? section.frames[0].bodyName
                : section.checkpoints?.Count > 0 ? section.checkpoints[0].bodyName : null;

        // A section's frames are single-body in practice; reading the first and the last keeps
        // the scan O(sections) and still catches a boundary sample on the other side.
        private static void AddFrameBodies(List<TrajectoryPoint> frames, HashSet<string> into)
        {
            if (frames == null || frames.Count == 0)
                return;
            AddBody(frames[0].bodyName, into);
            AddBody(frames[frames.Count - 1].bodyName, into);
        }

        private static void AddBody(string bodyName, HashSet<string> into)
        {
            if (!string.IsNullOrEmpty(bodyName))
                into.Add(bodyName);
        }

        /// <summary>
        /// The committed indices that loop together with <paramref name="index"/>: the members
        /// of its loop unit (a mission loop, the scheduler's included set), or the recording
        /// alone for a standalone (Recordings-tab) loop; plus every loop-synced debris riding one
        /// of them. A loop-synced debris resolves through its parent, so a parent and its debris
        /// always read the same set (a debris that crashes on a body keeps the parent's stretches
        /// near it on the ground too, and the separation point stays shared). The loop-synced
        /// children are read from <paramref name="childrenByParent"/> (parent index -> the
        /// indices whose LoopSyncParentIdx names it, built over the same list) instead of a scan
        /// of the whole list; null scans. Pure.
        /// </summary>
        internal static void CollectLoopReplayedSet(
            int index, IReadOnlyList<IPlaybackTrajectory> trajectories, LoopUnitSet units, List<int> into,
            Dictionary<int, List<int>> childrenByParent)
        {
            if (into == null)
                return;
            into.Clear();
            if (trajectories == null || index < 0 || index >= trajectories.Count)
                return;

            int root = index;
            IPlaybackTrajectory self = trajectories[index];
            if (self != null && self.LoopSyncParentIdx >= 0 && self.LoopSyncParentIdx < trajectories.Count)
                root = self.LoopSyncParentIdx;

            if (units != null && units.TryGetUnitForMember(root, out LoopUnit unit)
                && unit.MemberIndices != null && unit.MemberIndices.Length > 0)
            {
                for (int m = 0; m < unit.MemberIndices.Length; m++)
                {
                    int idx = unit.MemberIndices[m];
                    if (idx >= 0 && idx < trajectories.Count && !into.Contains(idx))
                        into.Add(idx);
                }
                if (!into.Contains(root))
                    into.Add(root);
            }
            else
            {
                into.Add(root);
            }

            int baseCount = into.Count;
            if (childrenByParent != null)
            {
                for (int k = 0; k < baseCount; k++)
                {
                    if (!childrenByParent.TryGetValue(into[k], out List<int> children))
                        continue;
                    for (int c = 0; c < children.Count; c++)
                        if (!into.Contains(children[c]))
                            into.Add(children[c]);
                }
                return;
            }
            for (int j = 0; j < trajectories.Count; j++)
            {
                IPlaybackTrajectory t = trajectories[j];
                if (t == null || t.LoopSyncParentIdx < 0)
                    continue;
                bool ridesMember = false;
                for (int k = 0; k < baseCount; k++)
                {
                    if (into[k] == t.LoopSyncParentIdx) { ridesMember = true; break; }
                }
                if (ridesMember && !into.Contains(j))
                    into.Add(j);
            }
        }

        /// <summary>
        /// Builds the surface-coupled body set of the replay set <paramref name="members"/>
        /// (indices into <paramref name="trajectories"/>), with <paramref name="timedToTheGroundOf"/>: a
        /// body whose ground the unit's clock waits for (<see cref="UnitGroundTarget"/>), and
        /// <paramref name="turnsInTheAirOf"/> (<see cref="UnitAirOfThePath"/>). <paramref name="landsAfterItsWaitOn"/>: a
        /// planet whose ground the set comes down to and is not tied to (<see cref="UnitLandsAfterItsWaitOn"/>). Pure.
        /// </summary>
        internal static LoopTurnBackBodies BuildLoopTurnBackBodies(
            IReadOnlyList<int> members, IReadOnlyList<IPlaybackTrajectory> trajectories, string timedToTheGroundOf = null,
            string turnsInTheAirOf = null, string landsAfterItsWaitOn = null)
        {
            var coupled = new HashSet<string>(StringComparer.Ordinal);
            AddBody(timedToTheGroundOf, coupled);
            int count = members != null ? members.Count : 0;
            var ids = new string[count];
            var sections = new object[count];
            for (int k = 0; k < count; k++)
            {
                int idx = members[k];
                IPlaybackTrajectory t = trajectories != null && idx >= 0 && idx < trajectories.Count
                    ? UnwrapForTurnBack(trajectories[idx])
                    : null;
                ids[k] = t?.RecordingId;
                sections[k] = t?.TrackSections;
                CollectSurfaceCoupledBodies(t, coupled, trajectories, turnsInTheAirOf: turnsInTheAirOf);
            }
            if (landsAfterItsWaitOn != null)
                coupled.Remove(landsAfterItsWaitOn);
            return new LoopTurnBackBodies(coupled, ids, sections);
        }

        /// <summary>
        /// The turn-back bodies of the loop replay set <paramref name="index"/> belongs to
        /// (<see cref="CollectLoopReplayedSet"/>),
        /// read through <paramref name="cache"/>: an entry is re-validated against its set's ids
        /// and section lists on every read and rebuilt when a member changed; the cache is
        /// cleared when the list or the unit set changes. Null for an index outside the list or
        /// a null cache. <paramref name="liveUT"/> names the launch it is drawn on, which may be flown where it was recorded
        /// (<see cref="LoopTurnBackBodies.AsRecorded"/>).
        /// </summary>
        internal static LoopTurnBackBodies ResolveLoopTurnBackBodies(
            LoopTurnBackBodiesCache cache, int index,
            IReadOnlyList<IPlaybackTrajectory> trajectories, LoopUnitSet units, double liveUT)
        {
            LoopTurnBackBodies bodies = ResolveLoopTurnBackBodies(cache, index, trajectories, units);
            return bodies?.PathTurn != null && UnitPathTurn(index, trajectories, units, liveUT) == null ? bodies.AsRecorded : bodies;
        }

        /// <summary>The same for a launch that turns its path, on a unit that has any.</summary>
        internal static LoopTurnBackBodies ResolveLoopTurnBackBodies(
            LoopTurnBackBodiesCache cache, int index,
            IReadOnlyList<IPlaybackTrajectory> trajectories, LoopUnitSet units)
        {
            if (cache == null || trajectories == null || index < 0 || index >= trajectories.Count)
                return null;
            cache.Validate(trajectories, units);
            Dictionary<int, List<int>> children = cache.ChildrenByParent(trajectories);
            List<int> scratch = cache.Scratch;
            CollectLoopReplayedSet(index, trajectories, units, scratch, children);
            if (cache.TryGet(index, out LoopTurnBackBodies cached) && cached.Matches(scratch, trajectories))
                return cached;
            LoopTurnBackBodies built = BuildLoopTurnBackBodies(
                scratch, trajectories, UnitGroundTarget(index, trajectories, units),
                UnitAirOfThePath(index, trajectories, units), UnitLandsAfterItsWaitOn(index, trajectories, units));
            built.PathTurn = UnitPathTurn(index, trajectories, units);
            built.DrawnInSpace = UnitDrawsEachLaunch(index, trajectories, units);
            built.ConicsTurnFromUT = UnitConicsTurnFromUT(index, trajectories, units);
            int[] members = scratch.ToArray();
            // Stored before the anchors resolve, so an anchor whose own set names this one back
            // (two vessels recorded relative to each other) reads it instead of recursing.
            cache.Store(index, built);
            FillLoopTurnBackDrawnWith(built, members, cache, trajectories, units);
            return built;
        }

        /// <summary>
        /// The planet whose ground the clock of <paramref name="index"/>'s loop unit waits for, each window's orbits
        /// there turned by that wait (the landing turn, which also takes a low pass that goes back to space): what was
        /// flown low there is drawn over the ground, which has turned as far as the orbits. Null on every other unit.
        /// Pure.
        /// </summary>
        private static string UnitGroundTarget(
            int index, IReadOnlyList<IPlaybackTrajectory> trajectories, LoopUnitSet units)
        {
            return units != null
                && units.TryGetUnitForMember(ResolveKnobClockIndex(index, trajectories, units), out LoopUnit unit)
                && unit.ReaimPlan.HasValue && unit.ReaimPlan.Value.LandingTurnEligible
                && !unit.ReaimPlan.Value.ArrivesOffTheGround
                ? unit.ReaimPlan.Value.TargetBody : null;
        }

        /// <summary>
        /// The planet whose air a flight timed to a real station there brakes in on its way: the station decides how far
        /// the whole arrival turns, the ground under the pass does not, so what was flown in the air turns with the
        /// orbits before and after it. Null on every other unit. Pure.
        /// </summary>
        private static string UnitAirOfThePath(
            int index, IReadOnlyList<IPlaybackTrajectory> trajectories, LoopUnitSet units)
        {
            return units != null
                && units.TryGetUnitForMember(ResolveKnobClockIndex(index, trajectories, units), out LoopUnit unit)
                && unit.ReaimPlan.HasValue && unit.ReaimPlan.Value.LandingTurnEligible
                && unit.ReaimPlan.Value.ArrivalStationPid != 0
                ? unit.ReaimPlan.Value.TargetBody : null;
        }

        /// <summary>
        /// The planet a flight comes down to after it waited docked at its station there for that ground
        /// (<see cref="Parsek.Reaim.ReaimMissionPlan.LandsFromUT"/>): up to there it turns with the station, and from there on
        /// the window's own turn says that it stands over the ground (<see cref="LaunchSideTurn.StandingFrom"/>). Null on
        /// every other unit. Pure.
        /// </summary>
        private static string UnitLandsAfterItsWaitOn(
            int index, IReadOnlyList<IPlaybackTrajectory> trajectories, LoopUnitSet units)
        {
            return units != null
                && units.TryGetUnitForMember(ResolveKnobClockIndex(index, trajectories, units), out LoopUnit unit)
                && unit.ReaimPlan.HasValue && unit.ReaimPlan.Value.LandingTurnEligible
                && unit.ReaimPlan.Value.LandsFromUT.HasValue
                ? unit.ReaimPlan.Value.TargetBody : null;
        }

        /// <summary>
        /// How the path turns when the loop unit that times <paramref name="index"/> (its own, or the one of the
        /// member it rides as loop-synced debris) flies every launch turned with the planet
        /// (<see cref="LoopTurnBackBodies.PathTurn"/>); null when it does not, or when the launch in the air at
        /// <paramref name="liveUT"/> is one that does not (not a number: whichever launch does). Pure.
        /// </summary>
        internal static LoopPathTurn UnitPathTurn(
            int index, IReadOnlyList<IPlaybackTrajectory> trajectories, LoopUnitSet units, double liveUT = double.NaN)
        {
            return units != null
                && units.TryGetUnitForMember(ResolveKnobClockIndex(index, trajectories, units), out LoopUnit unit)
                && (double.IsNaN(liveUT) || unit.Launches.TurnsItsPathAt(liveUT))
                ? unit.Launches.PathTurnOf(trajectories != null && index >= 0 && index < trajectories.Count
                    ? trajectories[index]?.RecordingId : null) : null;
        }

        /// <summary>The wait of the launch that index <paramref name="clockIndex"/> times, with its head at
        /// <paramref name="sampleUT"/> (<see cref="LaunchTimings.PathWait"/>). Pure.</summary>
        internal static LoopPathTurn.Wait UnitPathWait(int clockIndex, double liveUT, double sampleUT, LoopUnitSet units)
        {
            if (units == null || !units.TryGetUnitForMember(clockIndex, out LoopUnit unit))
                return default(LoopPathTurn.Wait);
            AskTheLaunchDrawn(unit, clockIndex, ref liveUT, ref sampleUT);
            return unit.Launches.PathWait(liveUT, sampleUT, clockIndex);
        }

        /// <summary>The same question for a tour (<see cref="LoopTurnBackBodies.DrawnInSpace"/>). Pure.</summary>
        internal static bool UnitDrawsEachLaunch(
            int index, IReadOnlyList<IPlaybackTrajectory> trajectories, LoopUnitSet units)
        {
            return units != null
                && units.TryGetUnitForMember(ResolveKnobClockIndex(index, trajectories, units), out LoopUnit unit)
                && unit.DrawsEachLaunch;
        }

        /// <summary><see cref="LoopTurnBackBodies.ConicsTurnFromUT"/> of <paramref name="index"/>, or of the
        /// member it rides as loop-synced debris. Null for a stage that stays in orbit when the ship comes
        /// down (<see cref="LaunchTimings.PlaysOnAfterWait"/>): it goes on round its own orbit. Pure.</summary>
        internal static double? UnitConicsTurnFromUT(
            int index, IReadOnlyList<IPlaybackTrajectory> trajectories, LoopUnitSet units)
        {
            int member = ResolveKnobClockIndex(index, trajectories, units);
            if (units == null || !units.TryGetUnitForMember(member, out LoopUnit unit)
                || (member != index && unit.Launches.PlaysOnAfterWait(trajectories[index].RecordingId, out _)))
                return null;
            return unit.Launches.ConicsTurnFromUT(member);
        }

        /// <summary>
        /// True when index <paramref name="i"/> is drawn on a loop clock: a Mission loop unit
        /// member, a standalone (Recordings-tab) loop, or a loop-synced debris whose parent loops
        /// either way. The engine's own dispatch gates (GhostPlaybackEngine.IsLoopDrivenIndex);
        /// the map, Tracking Station and Space Center sample a recording onto a loop clock under
        /// the same rules. Pure.
        /// </summary>
        internal static bool IsLoopDrawnIndex(
            int i, IReadOnlyList<IPlaybackTrajectory> trajectories, LoopUnitSet units)
        {
            if (trajectories == null || i < 0 || i >= trajectories.Count)
                return false;
            IPlaybackTrajectory traj = trajectories[i];
            if (traj == null)
                return false;
            if ((units != null && units.IsMember(i)) || GhostPlaybackEngine.ShouldLoopPlayback(traj))
                return true;
            int parentIdx = traj.LoopSyncParentIdx;
            if (parentIdx < 0 || parentIdx >= trajectories.Count)
                return false;
            return GhostPlaybackEngine.ShouldLoopPlayback(trajectories[parentIdx])
                || (units != null && units.OwnerByIndex.ContainsKey(parentIdx));
        }

        /// <summary>
        /// Fills <paramref name="built"/>'s recording id -> drawn-with map (owner ruling 2026-12-09,
        /// "a Relative placement turns iff its anchor is drawn turned"): every member maps to the
        /// set, a further ship's under its recorded id too; every recording a member's Relative
        /// section names as its anchor maps to the set
        /// that anchor is itself drawn with (its own replay set when it is drawn on a loop clock,
        /// <see cref="IsLoopDrawnIndex"/>; null when it plays on the live clock or is not in the
        /// list), and that set's members and its own drawn-with entries map as it maps them (a
        /// continuation an anchor pose walks into, and the recording below a Relative anchor a
        /// chained pose names). Build time only (the answer is cached with the set).
        /// </summary>
        internal static void FillLoopTurnBackDrawnWith(
            LoopTurnBackBodies built, int[] members, LoopTurnBackBodiesCache cache,
            IReadOnlyList<IPlaybackTrajectory> trajectories, LoopUnitSet units)
        {
            if (built == null)
                return;
            var map = new Dictionary<string, LoopTurnBackBodies>(StringComparer.Ordinal);
            IReadOnlyList<string> ids = built.MemberIds;
            for (int k = 0; k < ids.Count; k++)
            {
                if (string.IsNullOrEmpty(ids[k]))
                    continue;
                map[ids[k]] = built;
                // An anchor is named by its recorded id, also on the rows of a further ship.
                map[ShipRowId.Recorded(ids[k])] = built;
            }
            built.SetDrawnWith(map);
            if (members == null || trajectories == null)
                return;
            MapLockedStations(built, members, trajectories, units, map);
            for (int k = 0; k < members.Length; k++)
            {
                int idx = members[k];
                if (idx < 0 || idx >= trajectories.Count)
                    continue;
                IPlaybackTrajectory t = UnwrapForTurnBack(trajectories[idx]);
                List<TrackSection> sections = t?.TrackSections;
                if (sections == null)
                    continue;
                for (int s = 0; s < sections.Count; s++)
                {
                    if (sections[s].referenceFrame != ReferenceFrame.Relative)
                        continue;
                    // Another mission's station the loop keeps no time with: the ship is drawn on its own
                    // body-fixed samples there, which stay with the coast before and after them.
                    if (t.ParentAnchorRecordingId == null
                        && ForeignAnchorSection.IsForeignAnchored(sections[s], t.LoopAnchorVesselId))
                        MapLockedStation(sections[s].anchorVesselId, built, map);
                    string anchorId = NormalizeTurnBackAnchorId(sections[s].anchorRecordingId);
                    if (anchorId.Length == 0 || map.ContainsKey(anchorId))
                        continue;
                    LoopTurnBackBodies anchorBodies = null;
                    int anchorIdx = cache != null ? cache.IndexOfRecording(anchorId, trajectories) : -1;
                    if (anchorIdx >= 0 && IsLoopDrawnIndex(anchorIdx, trajectories, units))
                        anchorBodies = ResolveLoopTurnBackBodies(cache, anchorIdx, trajectories, units);
                    if (anchorBodies == null && anchorIdx >= 0 && IsLockedStation(trajectories[anchorIdx], map))
                        anchorBodies = built;
                    map[anchorId] = anchorBodies;
                    if (anchorBodies == null || ReferenceEquals(anchorBodies, built))
                        continue;
                    IReadOnlyList<string> anchorMembers = anchorBodies.MemberIds;
                    for (int a = 0; a < anchorMembers.Count; a++)
                        if (!string.IsNullOrEmpty(anchorMembers[a]) && !map.ContainsKey(anchorMembers[a]))
                            map[anchorMembers[a]] = anchorBodies;
                    anchorBodies.CopyDrawnWithInto(map);
                }
            }
        }

        /// <summary>
        /// Maps the live stations a loop unit is timed to meet to <paramref name="built"/>: the
        /// station of each of its approaches (its pid and the pid each section of the approach run
        /// names) and its station ladder's start station. The unit launches when such a station
        /// stands where the recording had it in space, so a stretch recorded beside it is drawn
        /// where it was in space, like the coast before it, and not over the ground it flew over.
        /// A loop's live anchor (<see cref="IPlaybackTrajectory.LoopAnchorVesselId"/>) stays unmapped: never turned.
        /// </summary>
        private static void MapLockedStations(
            LoopTurnBackBodies built, int[] members, IReadOnlyList<IPlaybackTrajectory> trajectories,
            LoopUnitSet units, Dictionary<string, LoopTurnBackBodies> map)
        {
            if (units == null)
                return;
            for (int k = 0; k < members.Length; k++)
            {
                if (!units.TryGetUnitForMember(members[k], out LoopUnit unit))
                    continue;
                if (unit.StationApproach == null)
                    continue;
                if (unit.Launches.TryGetStartStation(out uint startPid, out _, out _))
                    MapLockedStation(startPid, built, map);
                for (LoopStationApproachPlan plan = unit.StationApproach; plan != null; plan = plan.Next)
                    MapApproachStation(plan, built, trajectories, map);
                return;
            }
        }

        private static void MapApproachStation(
            LoopStationApproachPlan plan, LoopTurnBackBodies built, IReadOnlyList<IPlaybackTrajectory> trajectories,
            Dictionary<string, LoopTurnBackBodies> map)
        {
            MapLockedStation(plan.StationPid, built, map);
            if (plan.IsReanchored || plan.CarrierIndex < 0 || plan.CarrierIndex >= trajectories.Count)
                return;
            List<TrackSection> run = UnwrapForTurnBack(trajectories[plan.CarrierIndex])?.TrackSections;
            if (run == null)
                return;
            for (int s = Math.Max(0, plan.SectionIndex); s <= plan.RunLastSectionIndex && s < run.Count; s++)
                if (run[s].referenceFrame == ReferenceFrame.Relative)
                    MapLockedStation(run[s].anchorVesselId, built, map);
        }

        // A station of the flight's own tree is named by its recording, not by its pid. Its recording is
        // drawn on no loop clock, but the live station stands where that recording had it in space.
        private static bool IsLockedStation(
            IPlaybackTrajectory anchor, Dictionary<string, LoopTurnBackBodies> map)
            => UnwrapForTurnBack(anchor) is Recording rec && rec.VesselPersistentId != 0u
                && map.ContainsKey(LoopTurnBack.LiveAnchorKey(rec.VesselPersistentId));

        private static void MapLockedStation(
            uint pid, LoopTurnBackBodies built, Dictionary<string, LoopTurnBackBodies> map)
        {
            if (pid != 0u)
                map[LoopTurnBack.LiveAnchorKey(pid)] = built;
        }

        /// <summary>
        /// The key a Relative section's body-fixed samples look their anchor up with
        /// (<see cref="LoopTurnBack.AnchoredShiftFor"/>): the anchor's recording id, or, for a
        /// section anchored to a live vessel with no recording, that vessel's
        /// <see cref="LoopTurnBack.LiveAnchorKey"/>; "" for neither.
        /// </summary>
        internal static string TurnBackAnchorKey(TrackSection section)
        {
            string id = NormalizeTurnBackAnchorId(section.anchorRecordingId);
            return id.Length > 0 || section.anchorVesselId == 0u
                ? id
                : LoopTurnBack.LiveAnchorKey(section.anchorVesselId);
        }

        /// <summary>A Relative section's anchor recording id as the turn-back keys it: trimmed,
        /// "" for none (a live loop anchor). Pure.</summary>
        internal static string NormalizeTurnBackAnchorId(string anchorRecordingId)
        {
            if (string.IsNullOrWhiteSpace(anchorRecordingId))
                return string.Empty;
            return anchorRecordingId.Trim();
        }

        /// <summary>
        /// The turn-back of a map / Tracking Station / KSC sample
        /// (<see cref="ResolveSampleReplayTurnBack"/>) with the phasing knob's shift of the
        /// sample's loop unit in <see cref="LoopTurnBack.KnobShiftSeconds"/>, the value the flight
        /// engine stamps on the ghost at the same loop time. Debris on a unit member's clock takes
        /// the member's. <paramref name="clock"/> is the one <paramref name="sampleUT"/> was read on
        /// (the coast lead of a station approach's carrier). Pure apart from the cache.
        /// </summary>
        internal static LoopTurnBack ResolveSampleLoopTurnBack(
            int index, double liveUT, double sampleUT,
            IReadOnlyList<IPlaybackTrajectory> trajectories, LoopUnitSet units,
            LoopTurnBackBodiesCache cache, CoastLeadClock clock = CoastLeadClock.Map)
        {
            LoopTurnBack turnBack = ResolveSampleReplayTurnBack(
                index, liveUT, sampleUT, trajectories, units, cache, clock);
            // No bodies: the sample is not on a loop clock, so its unit's launch says nothing of it.
            if (turnBack.Bodies != null)
            {
                int clockIndex = ResolveKnobClockIndex(index, trajectories, units);
                turnBack.KnobShiftSeconds = ComputeUnitMemberBodyFixedShiftSeconds(
                    clockIndex, liveUT, sampleUT, units, index);
                turnBack.PathWait = UnitPathWait(clockIndex, liveUT, sampleUT, units);
                if (units != null && units.TryGetUnitForMember(clockIndex, out LoopUnit unit)
                    && unit.LaunchCutVariesByCycle)
                    turnBack = turnBack.WithLaunchTurn(
                        unit.LaunchCutAt(LiveUTOfTheLaunchDrawn(clockIndex, units, liveUT, sampleUT)), sampleUT);
            }
            return turnBack;
        }

        /// <summary>
        /// When the map reads a piece of <paramref name="index"/>'s path that begins at
        /// <paramref name="pieceUT"/>, ahead of the head at <paramref name="headUT"/>: at the head, or,
        /// for a way down that a wait brings back over its place
        /// (<see cref="LaunchTimings.ExtraSecondsToGroundPiece"/>), at its own start. Before that wait
        /// ends the head's own shift is not the one the piece is flown with, so the line would stand
        /// beside its place and jump when the wait is over. Pure.
        /// </summary>
        internal static PieceClock ResolvePieceClock(
            int index, double liveUT, double headUT, double pieceUT,
            IReadOnlyList<IPlaybackTrajectory> trajectories, LoopUnitSet units)
        {
            int clockIndex = ResolveKnobClockIndex(index, trajectories, units);
            double? extra = pieceUT > headUT && units != null && units.TryGetUnitForMember(clockIndex, out LoopUnit unit)
                ? unit.Launches.ExtraSecondsToGroundPiece(liveUT, headUT, clockIndex, pieceUT) : null;
            return extra.HasValue
                ? new PieceClock
                {
                    LiveUT = liveUT + (pieceUT - headUT) + extra.Value, DrawnUT = pieceUT, ExtraSeconds = extra.Value,
                }
                : new PieceClock { LiveUT = liveUT, DrawnUT = headUT };
        }

        /// <summary>The live and the recorded instant a piece of a drawn path is read at
        /// (<see cref="ResolvePieceClock"/>), and how much longer than recorded the ship still takes to
        /// it.</summary>
        internal struct PieceClock
        {
            public double LiveUT;
            public double DrawnUT;
            public double ExtraSeconds;

            /// <summary><paramref name="spinSeconds"/>, the planet's turn until the ship is there as
            /// recorded, with the wait; none stays none. Pure.</summary>
            internal double Spin(double spinSeconds) => spinSeconds == 0.0 ? 0.0 : spinSeconds + ExtraSeconds;
        }

        /// <summary>The index whose loop unit times <paramref name="index"/>: itself for a unit
        /// member, the member it rides for loop-synced debris. Pure.</summary>
        private static int ResolveKnobClockIndex(
            int index, IReadOnlyList<IPlaybackTrajectory> trajectories, LoopUnitSet units)
        {
            if (units == null || units.IsMember(index)
                || trajectories == null || index < 0 || index >= trajectories.Count)
                return index;
            int parentIdx = trajectories[index]?.LoopSyncParentIdx ?? -1;
            return parentIdx >= 0 ? parentIdx : index;
        }

        /// <summary>
        /// The turn-back of a map / Tracking Station / KSC sample, without the knob: a recording the sample seam
        /// mapped onto a loop clock (<paramref name="sampleUT"/> differs from
        /// <paramref name="liveUT"/>, ResolveTrackingStationSampleUT) replays with offset
        /// <c>liveUT - sampleUT</c> over its replay set's bodies; every other recording is
        /// sampled at the live UT and gets the default (nothing turned). It also carries the
        /// sample's coast lead (<see cref="ComputeUnitMemberCoastLeadSeconds"/>), so every plain
        /// marker, icon pose and Space Center ghost reads a direct hop's orbit where the flight
        /// ghost is. Pure apart from the cache.
        /// </summary>
        private static LoopTurnBack ResolveSampleReplayTurnBack(
            int index, double liveUT, double sampleUT,
            IReadOnlyList<IPlaybackTrajectory> trajectories, LoopUnitSet units,
            LoopTurnBackBodiesCache cache, CoastLeadClock clock)
        {
            double offset = liveUT - sampleUT;
            LoopTurnBackBodies bodies = cache == null || !IsUsableTurnBackOffset(offset)
                ? null : ResolveLoopTurnBackBodies(cache, index, trajectories, units,
                    LiveUTOfTheLaunchDrawn(index, units, liveUT, sampleUT));
            LoopTurnBack turnBack = bodies == null
                ? default(LoopTurnBack) : new LoopTurnBack(offset, bodies, sampleUT);
            if (trajectories != null && index >= 0 && index < trajectories.Count)
            {
                turnBack.CoastLeadSeconds = ComputeUnitMemberCoastLeadSeconds(
                    index, liveUT, sampleUT, units, trajectories[index], clock);
                TryGetCirclingOrbit(
                    index, trajectories[index], liveUT, sampleUT, units, out turnBack.Circling, clock);
                turnBack.ShadowSections = DrawsFromOwnSamples(
                    index, trajectories[index], liveUT, sampleUT, units);
            }
            return turnBack;
        }

        /// <summary>
        /// The turn-back angle in degrees within [0, 360) for <paramref name="shiftSeconds"/> of
        /// a body turning once per <paramref name="rotationPeriodSeconds"/>; NaN for a degenerate
        /// period. For logs and tests. Pure.
        /// </summary>
        internal static double LoopTurnBackDegrees(double shiftSeconds, double rotationPeriodSeconds)
        {
            if (double.IsNaN(rotationPeriodSeconds) || double.IsInfinity(rotationPeriodSeconds)
                || Math.Abs(rotationPeriodSeconds) <= double.Epsilon
                || double.IsNaN(shiftSeconds) || double.IsInfinity(shiftSeconds))
                return double.NaN;
            double deg = (shiftSeconds * 360.0 / rotationPeriodSeconds) % 360.0;
            if (deg < 0.0) deg += 360.0;
            return deg;
        }

        private struct LoopTurnBackLog
        {
            public string Surface;
            public string RecordingId;
            public string BodyName;
            public double ShiftSeconds;
            public double Degrees;
        }

        private static readonly Func<LoopTurnBackLog, string> LoopTurnBackFormatter = FormatLoopTurnBackLine;

        private static string FormatLoopTurnBackLine(LoopTurnBackLog s)
        {
            var ic = CultureInfo.InvariantCulture;
            return "Loop turn-back: rec=" + (s.RecordingId ?? "(none)")
                + " body=" + (s.BodyName ?? "(none)")
                + " surface=" + (s.Surface ?? "?")
                + " shiftSeconds=" + s.ShiftSeconds.ToString("F1", ic)
                + " deg=" + s.Degrees.ToString("F1", ic)
                + " (the body-fixed stretch is drawn with its orbit)";
        }

        /// <summary>
        /// One Verbose line (rate-limited per surface, recording and body) when a loop placement
        /// turns a body-fixed stretch back: the recording, the body, the shift in seconds and in
        /// degrees. The composed keys are cached on <paramref name="bodies"/> (bounded by its
        /// members x bodies x surfaces), so a call that does not emit allocates nothing after the
        /// first per triple. No-op for a null set.
        /// </summary>
        internal static void LogLoopTurnBackApplied(LoopTurnBackBodies bodies,
            string surface, string recordingId, string bodyName, double shiftSeconds, double degrees)
        {
            if (bodies == null || !ParsekLog.IsVerboseEnabled)
                return;
            ParsekLog.VerboseRateLimitedComposed("Playback",
                bodies.LogKey(surface, recordingId, bodyName),
                new LoopTurnBackLog
                {
                    Surface = surface,
                    RecordingId = recordingId,
                    BodyName = bodyName,
                    ShiftSeconds = shiftSeconds,
                    Degrees = degrees,
                },
                LoopTurnBackFormatter,
                5.0);
        }
    }
}
