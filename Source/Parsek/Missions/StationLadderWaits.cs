using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>One wait a ladder launch changes after its first dock: the laps it flies or stays
    /// docked for, more or fewer than recorded, at the place named by <see cref="Kind"/> and
    /// <see cref="AtUT"/> (never by an index: a rebuild that finds one more place must not shift
    /// it). What a route saves of a launch.</summary>
    internal struct LadderWait
    {
        public WaitKind Kind;
        /// <summary>The recorded start of the stretch the wait is in.</summary>
        public double AtUT;
        /// <summary>Laps against the recording, negative = left out; never 0.</summary>
        public long Steps;
        public double StepSeconds;
        /// <summary>True for a docked wait of a path that is turned at its station (<see cref="TurnedAfterDock"/>): one step of
        /// as many seconds as it takes, negative for docked time left out, at an instant inside the stay. A build that does not
        /// know it finds no place there and flies the stay as recorded.</summary>
        public bool Turned;

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return (Turned ? "Turned" : "") + Kind + "@" + AtUT.ToString("F2", ic) + " " + Steps.ToString("+0;-0;0", ic)
                + "x" + StepSeconds.ToString("F2", ic) + "s";
        }
    }

    /// <summary>A place after a ladder's first dock where a run can change its laps: the docked
    /// wait at the destination, or a coast on the leg after it.</summary>
    internal struct LadderPlace
    {
        public WaitKind Kind;
        public double StartUT;
        public double EndUT;
        public double LapSeconds;
        public long RecordedLaps;
        public long MinSteps, MaxSteps;
        /// <summary>Where the clock waits while a coast under one lap flies extra laps; not a
        /// number where a recorded lap is repeated.</summary>
        public double HoldUT;

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return Kind + " " + StartUT.ToString("F2", ic) + ".." + EndUT.ToString("F2", ic)
                + " lap=" + LapSeconds.ToString("F2", ic) + "s recorded=" + RecordedLaps.ToString(ic)
                + (double.IsNaN(HoldUT) ? "" : " hold=" + HoldUT.ToString("F2", ic));
        }
    }

    internal static partial class StationLadder
    {
        internal const string WaitPlaceGone = "no such place in the recording";
        internal const string WaitLapChanged = "its lap is another one";
        // Two pushes of the most a station may take apart, 5% of its speed each way, change its lap by less.
        private const double MostDockedLapChange = 0.35;
        internal const string WaitOutOfLimits = "more laps than the place takes";

        /// <summary>The changed laps of a launch as it saves them: one entry per place whose laps
        /// differ from the recording, then the circling of the leg after them; null for none. Pure.</summary>
        internal static LadderWait[] ToWaits(LadderPlace[] places, long[] steps, LadderCircling back = null, double[] laps = null)
        {
            List<LadderWait> waits = null;
            for (int i = 0; steps != null && i < places.Length; i++)
            {
                if (steps[i] == 0)
                    continue;
                waits = waits ?? new List<LadderWait>();
                waits.Add(new LadderWait
                {
                    Kind = places[i].Kind, AtUT = places[i].StartUT, Steps = steps[i], StepSeconds = laps?[i] ?? places[i].LapSeconds,
                });
            }
            if (back != null)
            {
                waits = waits ?? new List<LadderWait>();
                waits.Add(new LadderWait
                {
                    Kind = WaitKind.CirclingLaps, AtUT = back.AtUT, Steps = back.Laps, StepSeconds = back.LapSeconds,
                });
            }
            return waits?.ToArray();
        }

        /// <summary>The docked waits of a turned path as the launch saves them; null for none, which is a launch that
        /// stays docked as long as recorded. Pure.</summary>
        internal static LadderWait[] ToWaits(PathChange[] turned)
            => turned == null || turned.Length == 0 ? null : Array.ConvertAll(turned, w => new LadderWait
            {
                Kind = WaitKind.DockedLaps, AtUT = w.AtUT, Steps = 1, StepSeconds = w.Seconds, Turned = true,
            });

        /// <summary>The turned docked waits among saved <paramref name="waits"/>, in recorded order; null for none. Pure.</summary>
        internal static PathChange[] ReadTurned(IReadOnlyList<LadderWait> waits)
        {
            List<PathChange> turned = null;
            for (int w = 0; w < (waits?.Count ?? 0); w++)
                if (waits[w].Turned && IsFinite(waits[w].AtUT) && IsFinite(waits[w].StepSeconds))
                    (turned = turned ?? new List<PathChange>()).Add(new PathChange { AtUT = waits[w].AtUT, Seconds = waits[w].Steps * waits[w].StepSeconds });
            turned?.Sort((a, b) => a.AtUT.CompareTo(b.AtUT));
            return turned?.ToArray();
        }

        /// <summary>The circling of the leg after the docked wait among saved <paramref name="waits"/>,
        /// null for none; its orbit and fuel are found again from the recording. Pure.</summary>
        internal static LadderCircling ReadCirclingBack(IReadOnlyList<LadderWait> waits)
        {
            for (int w = 0; w < (waits?.Count ?? 0); w++)
                if (waits[w].Kind == WaitKind.CirclingLaps
                    && LadderCircling.IsValid(waits[w].AtUT, waits[w].Steps, waits[w].StepSeconds))
                    return new LadderCircling(waits[w].AtUT, waits[w].Steps, waits[w].StepSeconds, 0.0);
            return null;
        }

        /// <summary>
        /// The laps of saved <paramref name="waits"/> per place, 0 for a place none names. A wait
        /// that cannot be flown (its place is gone, its lap is another one, or it is outside the
        /// place's limits) leaves its place as recorded and is named in <paramref name="problem"/>,
        /// null when every wait was read. A circling is not
        /// asked here (<see cref="ReadCirclingBack"/>), nor is a turned one (<see cref="ReadTurned"/>). Pure.
        /// </summary>
        internal static long[] ReadWaits(LadderPlace[] places, IReadOnlyList<LadderWait> waits, out string problem)
            => ReadWaits(places, waits, out problem, out _);

        /// <summary>The same. A docked lap is the station's own (<see cref="StationLadderStay.WithLapOf"/>), which a push
        /// changes while a run is under way: such a run keeps the laps it was launched with, in
        /// <paramref name="laps"/> per place; null while every lap is its place's. Pure.</summary>
        internal static long[] ReadWaits(
            LadderPlace[] places, IReadOnlyList<LadderWait> waits, out string problem, out double[] laps)
        {
            problem = null;
            laps = null;
            var steps = new long[places.Length];
            for (int w = 0; w < (waits?.Count ?? 0); w++)
            {
                LadderWait wait = waits[w];
                if (wait.Kind == WaitKind.CirclingLaps || wait.Turned)
                    continue;
                string why = WaitPlaceGone;
                for (int i = 0; i < places.Length; i++)
                {
                    if (places[i].Kind != wait.Kind
                        || !(Math.Abs(places[i].StartUT - wait.AtUT) <= CommitmentMoveSlackSeconds))
                        continue;
                    bool sameLap = Math.Abs(places[i].LapSeconds - wait.StepSeconds) <= CommitmentMoveSlackSeconds;
                    if (!sameLap && !(wait.Kind == WaitKind.DockedLaps
                            && Math.Abs(places[i].LapSeconds - wait.StepSeconds) <= MostDockedLapChange * places[i].LapSeconds))
                        why = WaitLapChanged;
                    else if (wait.Steps < places[i].MinSteps || wait.Steps > places[i].MaxSteps)
                        why = WaitOutOfLimits;
                    else
                    {
                        why = null;
                        steps[i] = wait.Steps;
                        if (!sameLap)
                            (laps = laps ?? Array.ConvertAll(places, p => p.LapSeconds))[i] = wait.StepSeconds;
                    }
                    break;
                }
                if (why != null)
                    problem = (problem == null ? "" : problem + "; ") + wait + ": " + why;
            }
            return steps;
        }

        /// <summary>
        /// The one wait search's input for a whole run of <paramref name="ladder"/>: the launch on
        /// the start station's grid, the coast before the first dock, then every later place. Pure.
        /// </summary>
        internal static WaitPlanInput ToWaitPlan(StationLadderInput ladder)
        {
            var places = new List<WaitPlace>
            {
                StartGrid(ladder.OriginPeriodSeconds, ladder.OriginBiasSeconds),
            };
            StationLadderCoast coast = ladder.Coast;
            if (coast != null)
                places.Add(new WaitPlace
                {
                    Kind = WaitKind.CoastLaps, AtUT = coast.StartUT, EndUT = coast.EndUT, StepSeconds = coast.PeriodSeconds,
                    RecordedSteps = coast.RecordedLaps, MinSteps = coast.MinExtraLaps, MaxSteps = coast.MaxExtraLaps,
                });
            int first = places.Count - 1;
            AddLaterPlaces(ladder, places);
            var meetings = new List<WaitMeeting>();
            for (int j = 0; j < ladder.Strict.Length; j++)
                meetings.Add(ToMeeting(ladder.Strict[j], first + ladder.Strict[j].LaterPlaces, 0.0));
            return new WaitPlanInput
            {
                UT0 = ladder.UT0, Places = places, Meetings = meetings, CapSeconds = ladder.CapSeconds,
                Order = ladder.Rule == LadderLaunchRule.DocksSoonest ? WaitOrder.DocksSoonest : WaitOrder.FirstLaunchFewestLaps,
                FallsBackToDestinationGrid = true, Tag = ladder.Tag,
            };
        }

        /// <summary>
        /// The same for the waits after the first dock alone, of a launch that stays on its grid
        /// step (<paramref name="onDestinationGrid"/> says whose) and flies its first coast
        /// <paramref name="firstLegSeconds"/> longer than recorded: the launch meets the
        /// destination whatever its error is. <paramref name="launchOffsetSeconds"/> is that launch's UT
        /// less the recorded one, which a run from the ground is turned by. Pure.
        /// </summary>
        internal static WaitPlanInput ToLaterWaitPlan(
            StationLadderInput ladder, bool onDestinationGrid, double firstLegSeconds, double launchOffsetSeconds = 0.0)
        {
            var places = new List<WaitPlace>
            {
                onDestinationGrid
                    ? StartGrid(ladder.DestinationPeriodSeconds, ladder.DestinationBiasSeconds)
                    : StartGrid(ladder.OriginPeriodSeconds, ladder.OriginBiasSeconds),
            };
            AddLaterPlaces(ladder, places);
            WaitMeeting launch = ToMeeting(ladder.Strict[0], 0, firstLegSeconds);
            launch.ToleranceSeconds = launch.LateLimitSeconds = launch.PeriodSeconds;
            var meetings = new List<WaitMeeting> { launch };
            for (int j = 0; j < ladder.Strict.Length; j++)
            {
                StationLadderStrict s = ladder.Strict[j];
                if (s.LaterPlaces == 0)
                    continue;
                s.BiasSeconds = s.BiasAt(launchOffsetSeconds);
                meetings.Add(ToMeeting(s, s.LaterPlaces, firstLegSeconds));
            }
            return new WaitPlanInput
            {
                UT0 = ladder.UT0, Places = places, Meetings = meetings, CapSeconds = 0.0,
                Order = WaitOrder.DocksSoonest, Tag = ladder.Tag,
            };
        }

        private static WaitPlace StartGrid(double periodSeconds, double biasSeconds)
            => new WaitPlace { Kind = WaitKind.StartGrid, StepSeconds = periodSeconds, BiasSeconds = biasSeconds };

        // The places of the first later leg alone: the legs after it are timed once a launch is found.
        private static void AddLaterPlaces(StationLadderInput ladder, List<WaitPlace> places)
        {
            for (int i = 0; i < ladder.LegPlaces; i++)
            {
                LadderPlace p = ladder.Later[i];
                places.Add(new WaitPlace
                {
                    Kind = p.Kind, AtUT = p.StartUT, EndUT = p.EndUT, StepSeconds = p.LapSeconds,
                    RecordedSteps = p.RecordedLaps, MinSteps = p.MinSteps, MaxSteps = p.MaxSteps,
                });
            }
        }

        private static WaitMeeting ToMeeting(in StationLadderStrict s, int afterPlace, double shiftSeconds)
        {
            return new WaitMeeting
            {
                Kind = WaitObject.Station, Role = s.Role == StationRole.Return ? WaitRole.Return
                    : s.Role == StationRole.Next ? WaitRole.Next : WaitRole.Destination,
                Pid = s.StationPid, UT = s.DockUT, PeriodSeconds = s.PeriodSeconds,
                BiasSeconds = s.BiasSeconds + shiftSeconds, ToleranceSeconds = s.ToleranceSeconds,
                LateLimitSeconds = s.LateLimitSeconds,
                Strict = true, AfterPlace = afterPlace,
            };
        }

        /// <summary>True when two launches wait alike (null = nothing changed). Pure.</summary>
        internal static bool SameWaits(IReadOnlyList<LadderWait> a, IReadOnlyList<LadderWait> b)
        {
            int count = a?.Count ?? 0;
            if (count != (b?.Count ?? 0))
                return false;
            for (int i = 0; i < count; i++)
                if (a[i].Kind != b[i].Kind || a[i].AtUT != b[i].AtUT || a[i].Steps != b[i].Steps
                    || a[i].StepSeconds != b[i].StepSeconds || a[i].Turned != b[i].Turned)
                    return false;
            return true;
        }

        /// <summary>The waits for a log line, "none" when nothing changed.</summary>
        internal static string FormatWaits(IReadOnlyList<LadderWait> waits)
            => (waits?.Count ?? 0) == 0 ? "none" : string.Join(", ", waits);
    }
}
