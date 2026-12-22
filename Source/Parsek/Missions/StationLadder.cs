using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The station ladder of a supply route between two orbiting stations
    // (docs/dev/plans/plan-route-destination-lock.md section 4, step 2b; owner rulings of
    // 2026-12-19, R-1 and R-2). Per run, the ship leaves the live start station S at its
    // recorded undock phase (S is the exact anchor, launches on S's grid UT0 - biasS + k * T_S)
    // and docks at the live destination D; rung 1 takes the earliest S-grid launch in
    // [due, due + cap] at which every strict station is inside its tolerance (D, and on a
    // round trip the start station at the return, R-3); with none, rung 4 flies at once on D's
    // own grid (UT0 - biasD + k * T_D, D exact, S drawn where the recording had it). Rung 2 (free
    // extra laps on a recorded coast, step 4) and rung 3 (a solver near-copy, after 1.0.6) are
    // not built: the chain records the laps of every launch (0 here) so they slot in.
    //
    // Pure: no Unity, no live reads, no shared state. The route builder marks the constraint
    // set with station roles (TryApplyLadderRoles); MissionPeriodicity.TryBuildRelaunchSchedule
    // then builds the ladder mode of MissionRelaunchSchedule (MissionRelaunchSchedule.Ladder.cs).

    /// <summary>Which grid a ladder launch sits on.</summary>
    internal enum StationLadderGrid : byte
    {
        /// <summary>Not resolved.</summary>
        None = 0,
        /// <summary>The start station's grid (rungs 1 and 2): S exact.</summary>
        Origin = 1,
        /// <summary>The destination's grid (rung 4): D exact.</summary>
        Destination = 2,
    }

    /// <summary>Where a ladder launch came from.</summary>
    internal enum LadderLaunchSource : byte
    {
        /// <summary>Derived by this build's rung scan.</summary>
        Scan = 0,
        /// <summary>Kept from the previous build's announced launch (4.6 item 3).</summary>
        Commitment = 1,
        /// <summary>The chain's base, installed as the route recorded it (4.6 item 4).</summary>
        Base = 2,
    }

    /// <summary>One strict station of a ladder: every rung-1 (and rung-2) launch has it inside
    /// its tolerance. Scored in the schedule's convention: at a launch on a grid with origin
    /// bias <c>b_g</c> and period <c>T_g</c>, step k, the station's error is
    /// <c>SignedPhaseWrap(k * T_g + (Bias - b_g), Period)</c>, positive = the ship reaches the
    /// meeting point after the live station passed it.</summary>
    internal struct StationLadderStrict
    {
        public StationRole Role;
        public uint StationPid;
        public double PeriodSeconds;
        public double BiasSeconds;
        public double ToleranceSeconds;
    }

    /// <summary>
    /// The ladder a <see cref="MissionRelaunchSchedule"/> solves with: the two grids, the strict
    /// list (index 0 is the destination), the lookahead cap and a log tag (the mission). Built by
    /// <see cref="StationLadder.TryBuildInput"/>.
    /// </summary>
    internal sealed class StationLadderInput
    {
        public double UT0;
        public uint OriginPid;
        public double OriginPeriodSeconds;
        public double OriginBiasSeconds;
        public uint DestinationPid;
        public double DestinationPeriodSeconds;
        public double DestinationBiasSeconds;
        public StationLadderStrict[] Strict;
        public double CapSeconds;
        public string Tag;

        /// <summary>The start station's grid origin: launch k of rung 1 is at
        /// <c>OriginGridUT0 + k * OriginPeriodSeconds</c>.</summary>
        public double OriginGridUT0 => UT0 - OriginBiasSeconds;

        /// <summary>The destination's grid origin: launch k of rung 4 is at
        /// <c>DestinationGridUT0 + k * DestinationPeriodSeconds</c>.</summary>
        public double DestinationGridUT0 => UT0 - DestinationBiasSeconds;
    }

    /// <summary>
    /// The base a ladder chain starts at (lock plan 4.6 item 4): the route's newest passed launch,
    /// installed verbatim (<see cref="Rung"/> 1, 2 or 4), or a virtual base (<see cref="Rung"/> 0:
    /// <see cref="Cycle"/> is the last cycle the route consumed and <see cref="LaunchUT"/> the UT
    /// the first ladder launch may not precede, NaN for none). Unset (<see cref="Set"/> false):
    /// the chain starts at cycle 0 from the first-play floor.
    /// </summary>
    internal struct StationLadderBase
    {
        public bool Set;
        public long Cycle;
        public double LaunchUT;
        public byte Rung;
        public long Laps;

        /// <summary>True for a virtual base (no launch of its own).</summary>
        public bool IsVirtual => Set && Rung == 0;

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            if (!Set)
                return "none";
            return "cycle=" + Cycle.ToString(ic) + " rung=" + Rung.ToString(ic)
                + " laps=" + Laps.ToString(ic) + " ut=" + LaunchUT.ToString("R", ic);
        }
    }

    /// <summary>
    /// One launch of a ladder chain (lock plan 4.6 item 2): derived, never stored in the save
    /// (the route stores its base and its next launch). Index-aligned with the chain's launches,
    /// read through <see cref="MissionRelaunchSchedule.TryGetLadderLaunch"/>.
    /// </summary>
    internal struct LadderLaunch
    {
        /// <summary>The absolute cycle (the route's cursor numbering).</summary>
        public long Cycle;
        public double LaunchUT;
        /// <summary>When the run came due: the previous launch plus the spacing, at least the
        /// floor. NaN for the base.</summary>
        public double DueUT;
        /// <summary>1 (as recorded), 2 (free laps) or 4 (timed to the destination only).</summary>
        public byte Rung;
        /// <summary>Extra laps of the recorded coast (rung 2); 0 on rungs 1 and 4.</summary>
        public long Laps;
        public StationLadderGrid Grid;
        public long GridK;
        public double GridOriginUT;
        /// <summary>The destination's signed error at the dock (seconds, positive = the ship is
        /// late): within the tolerance on rung 1, 0 on rung 4.</summary>
        public double DestinationErrorSeconds;
        /// <summary>The start station's signed error at a round trip's return dock; NaN when the
        /// ladder has no return constraint.</summary>
        public double ReturnErrorSeconds;
        public LadderLaunchSource Source;
    }

    internal static class StationLadder
    {
        /// <summary>The lookahead cap of rungs 1 and 2: 2 Kerbin days (2 x 6 h), independent of
        /// the calendar setting (lock plan 4.3; R-1: a lookahead, the run flies at once on rung 4
        /// when no earlier rung has a launch in it).</summary>
        internal const double WaitCapSeconds = 43200.0;

        /// <summary>The route's base token changes every this many cycles (lock plan 4.6 item 5),
        /// so the unit is rebuilt from near now and no chain grows with the route's age.</summary>
        internal const long BaseRebuildLaunches = 4096;

        /// <summary>The CPU valve of one ladder chain, counted from its base: past it the chain
        /// parks with one Warn until the next rebuild re-bases it. A route rebuilds every
        /// <see cref="BaseRebuildLaunches"/> cycles, so only one tick spanning this many runs
        /// reaches it.</summary>
        internal const int MaxLaunchesFromBase = 1 << 16;

        /// <summary>A launch kept from the previous build may move by its grid's bias change plus
        /// this much (seconds) and stay the same launch (4.6 item 3).</summary>
        internal const double CommitmentMoveSlackSeconds = 1e-3;

        // Grid rounding slack, in grid steps: a launch exactly at a bound is on the bound.
        private const double GridEpsilon = 1e-9;

        /// <summary>The first grid step whose UT is at or after <paramref name="ut"/>
        /// (<c>origin + k * period &gt;= ut</c>, to rounding). The one ceiling both grids and both
        /// rungs use. Pure.</summary>
        internal static long GridCeil(double ut, double origin, double period)
        {
            return (long)Math.Ceiling((ut - origin) / period - GridEpsilon);
        }

        /// <summary>The last grid step whose UT is at or before <paramref name="ut"/>. Pure.</summary>
        internal static long GridFloor(double ut, double origin, double period)
        {
            return (long)Math.Floor((ut - origin) / period + GridEpsilon);
        }

        /// <summary>The route's base token (lock plan 4.6 item 5): <c>floor(baseCycle / 4096)</c>,
        /// "-" without a base. Pure.</summary>
        internal static string BaseToken(long baseCycle)
        {
            if (baseCycle < 0)
                return "-";
            return (baseCycle / BaseRebuildLaunches).ToString(CultureInfo.InvariantCulture);
        }

        private static bool IsValidLadderStation(PhaseConstraint c)
        {
            if (c.Kind != ConstraintKind.VesselOrbital || !c.StationLocked)
                return false;
            double p = c.PeriodSeconds;
            if (double.IsNaN(p) || double.IsInfinity(p) || p <= 0.0)
                return false;
            double b = c.LivePhaseBiasSeconds;
            return !double.IsNaN(b) && !double.IsInfinity(b);
        }

        /// <summary>
        /// True when <paramref name="constraints"/> is a station ladder: every constraint a locked
        /// station with a role, exactly one <see cref="StationRole.Origin"/>, at least one
        /// <see cref="StationRole.Destination"/>, any number of <see cref="StationRole.Return"/>.
        /// Only the route builder sets roles, so no other mission matches. Pure.
        /// </summary>
        internal static bool IsLadderConstraintSet(IReadOnlyList<PhaseConstraint> constraints)
        {
            int count = constraints?.Count ?? 0;
            if (count < 2)
                return false;
            int origins = 0, destinations = 0;
            for (int i = 0; i < count; i++)
            {
                PhaseConstraint c = constraints[i];
                if (c.Role == StationRole.None || !IsValidLadderStation(c))
                    return false;
                if (c.Role == StationRole.Origin)
                    origins++;
                else if (c.Role == StationRole.Destination)
                    destinations++;
            }
            return origins == 1 && destinations >= 1;
        }

        /// <summary>
        /// The ladder input of a ladder constraint set (<see cref="IsLadderConstraintSet"/>): S
        /// is the origin, the strict list the destination first, then the other destinations and
        /// return docks in constraint order. Tolerances are the stations' own
        /// (<see cref="MissionPeriodicity.ToleranceSecondsFor"/>). False on any other set. Pure.
        /// </summary>
        internal static bool TryBuildInput(
            IReadOnlyList<PhaseConstraint> constraints, double ut0, string tag,
            out StationLadderInput input)
        {
            input = null;
            if (!IsLadderConstraintSet(constraints) || double.IsNaN(ut0) || double.IsInfinity(ut0))
                return false;
            int originIdx = MissionPeriodicity.FindOriginStationIndex(constraints);
            int destIdx = -1;
            for (int i = 0; i < constraints.Count; i++)
            {
                if (constraints[i].Role == StationRole.Destination)
                {
                    destIdx = i;
                    break;
                }
            }
            if (originIdx < 0 || destIdx < 0)
                return false;
            var strict = new List<StationLadderStrict>(constraints.Count - 1);
            strict.Add(ToStrict(constraints[destIdx]));
            for (int i = 0; i < constraints.Count; i++)
            {
                if (i == originIdx || i == destIdx)
                    continue;
                strict.Add(ToStrict(constraints[i]));
            }
            PhaseConstraint s = constraints[originIdx];
            PhaseConstraint d = constraints[destIdx];
            input = new StationLadderInput
            {
                UT0 = ut0,
                OriginPid = s.AnchorVesselPid,
                OriginPeriodSeconds = s.PeriodSeconds,
                OriginBiasSeconds = s.LivePhaseBiasSeconds,
                DestinationPid = d.AnchorVesselPid,
                DestinationPeriodSeconds = d.PeriodSeconds,
                DestinationBiasSeconds = d.LivePhaseBiasSeconds,
                Strict = strict.ToArray(),
                CapSeconds = WaitCapSeconds,
                Tag = string.IsNullOrEmpty(tag) ? "?" : tag,
            };
            return true;
        }

        private static StationLadderStrict ToStrict(PhaseConstraint c)
        {
            return new StationLadderStrict
            {
                Role = c.Role,
                StationPid = c.AnchorVesselPid,
                PeriodSeconds = c.PeriodSeconds,
                BiasSeconds = c.LivePhaseBiasSeconds,
                ToleranceSeconds = MissionPeriodicity.ToleranceSecondsFor(c, null),
            };
        }

        /// <summary>
        /// Builds the ladder schedule of a ladder constraint set (called by
        /// <see cref="MissionPeriodicity.TryBuildRelaunchSchedule"/>). <paramref name="floorUT"/>
        /// is the first-play floor; <paramref name="ladderBase"/> the route's chain base;
        /// <paramref name="committedLaunches"/> the previous build's announced launches. False
        /// when the input is degenerate. Pure apart from one Verbose line.
        /// </summary>
        internal static bool TryBuildSchedule(
            IReadOnlyList<PhaseConstraint> constraints, double ut0, double floorUT,
            out MissionRelaunchSchedule schedule, double minSpacingSeconds,
            IReadOnlyList<StationCommittedLaunch> committedLaunches,
            StationLadderBase ladderBase, string tag)
        {
            schedule = null;
            if (double.IsNaN(floorUT) || double.IsInfinity(floorUT))
                return false;
            if (!TryBuildInput(constraints, ut0, tag, out StationLadderInput input))
                return false;
            var candidate = new MissionRelaunchSchedule(
                input, floorUT, minSpacingSeconds, ladderBase, committedLaunches);
            if (double.IsNaN(candidate.FirstLaunchUT))
                return false;
            schedule = candidate;
            if (!MissionPeriodicity.SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                candidate.TryGetLadderLaunch(candidate.LadderFirstCycle, out LadderLaunch first);
                ParsekLog.Verbose("MissionPeriodicity",
                    $"station ladder schedule: mission={input.Tag} origin={input.OriginPid.ToString(ic)} " +
                    $"T_S={input.OriginPeriodSeconds.ToString("F2", ic)}s biasS={input.OriginBiasSeconds.ToString("F2", ic)}s " +
                    $"dest={input.DestinationPid.ToString(ic)} T_D={input.DestinationPeriodSeconds.ToString("F2", ic)}s " +
                    $"biasD={input.DestinationBiasSeconds.ToString("F2", ic)}s " +
                    $"tolD={input.Strict[0].ToleranceSeconds.ToString("F2", ic)}s strict={input.Strict.Length.ToString(ic)} " +
                    $"cap={input.CapSeconds.ToString("F0", ic)}s floor={floorUT.ToString("F2", ic)} " +
                    $"minSpacing={candidate.MinSpacingSeconds.ToString("F2", ic)}s base=[{ladderBase}] " +
                    $"firstCycle={first.Cycle.ToString(ic)} firstLaunch={first.LaunchUT.ToString("F2", ic)} " +
                    $"firstRung={first.Rung.ToString(ic)} kept={candidate.CommittedLaunchesKept.ToString(ic)}");
            }
            return true;
        }

        /// <summary>
        /// The start station's timing constraint (lock plan gap 1): on a reading of the origin
        /// station that matches (<see cref="StationOriginLock.Read"/>, live read, class Match), a
        /// locked VesselOrbital constraint with the live period, the reading's bias, the phase
        /// offset of the recorded undock from <paramref name="ut0"/> and the origin role. False
        /// on any other reading. Pure.
        /// </summary>
        internal static bool TryBuildOriginConstraint(
            in StationLockResult originLock, double ut0, out PhaseConstraint origin)
        {
            origin = default;
            if (!originLock.LiveRead || originLock.Match.Class != StationOrbitClass.Match)
                return false;
            if (double.IsNaN(ut0) || double.IsInfinity(ut0))
                return false;
            double period = originLock.Match.PeriodSeconds;
            double bias = originLock.Match.BiasSeconds;
            double undockUT = originLock.Candidate.UT;
            if (double.IsNaN(period) || double.IsInfinity(period) || period <= 0.0
                || double.IsNaN(bias) || double.IsInfinity(bias)
                || double.IsNaN(undockUT) || double.IsInfinity(undockUT))
                return false;
            origin = new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital,
                BodyName = originLock.HaveMeeting ? originLock.Meeting.BodyName : null,
                PeriodSeconds = period,
                PhaseOffsetSeconds = undockUT - ut0,
                RelativeToParent = false,
                AnchorVesselPid = originLock.Candidate.StationPid,
                LivePhaseBiasSeconds = bias,
                StationLocked = true,
                StationToleranceSeconds = MissionPeriodicity.ComputeStationToleranceSeconds(period, double.NaN),
                Role = StationRole.Origin,
            };
            return true;
        }

        /// <summary>
        /// Turns a supply route's focused extraction into a ladder constraint set (lock plan 4.1):
        /// when the extraction is supported, focused on the route's destination, and holds that
        /// one locked station alone, and <paramref name="originLock"/> gives a start-station
        /// constraint (<see cref="TryBuildOriginConstraint"/>), the destination is marked
        /// <see cref="StationRole.Destination"/> and the origin appended. Every other shape (a pad
        /// or surface start, a cross-parent route, a moon on the way, a destination that does not
        /// match, an origin not read) is left untouched and <paramref name="reason"/> says why.
        /// Pure.
        /// </summary>
        internal static bool TryApplyLadderRoles(
            ref ConstraintExtraction extraction, in StationLockResult originLock, out string reason)
        {
            reason = null;
            if (extraction.Support != Support.Supported)
            {
                reason = "extraction not supported (" + extraction.Support + ")";
                return false;
            }
            if (!extraction.RendezvousFocusApplied)
            {
                reason = "no destination focus";
                return false;
            }
            if (extraction.Constraints == null || extraction.Constraints.Count != 1)
            {
                reason = "constraints=" + (extraction.Constraints?.Count ?? 0).ToString(CultureInfo.InvariantCulture)
                    + " (the ladder needs the destination station alone)";
                return false;
            }
            PhaseConstraint d = extraction.Constraints[0];
            if (!IsValidLadderStation(d))
            {
                reason = "destination station not locked";
                return false;
            }
            if (!TryBuildOriginConstraint(originLock, extraction.UT0, out PhaseConstraint origin))
            {
                reason = "start station gives no timing (state=" + originLock.State + ")";
                return false;
            }
            d.Role = StationRole.Destination;
            extraction.Constraints[0] = d;
            extraction.Constraints.Add(origin);
            return true;
        }
    }
}
