using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek.Logistics
{
    /// <summary>What a supply route's run does after it leaves a docked stop
    /// (plan-route-instant-docks.md 4, the middle column).</summary>
    internal enum RouteDockedStayRest
    {
        /// <summary>No recorded flight after the undock could be read.</summary>
        Unknown = 0,

        /// <summary>Body-fixed to the end of the run: driving, hopping in the air, landed.</summary>
        Ground = 1,

        /// <summary>Reaches space or orbit on the same body, and no later stop is in orbit.</summary>
        Orbit = 2,

        /// <summary>A later stop of the run is in orbit on the same body.</summary>
        MeetsOrbitStop = 3,

        /// <summary>The run reaches another body (a later stop or recorded flight there).</summary>
        LeavesBody = 4
    }

    /// <summary>What a supply route's run did from its start to a docked stop.</summary>
    internal enum RouteDockedStayBefore
    {
        /// <summary>It could not be read.</summary>
        Unknown = 0,

        /// <summary>Body-fixed all the way, round the stay's own body: driving, hopping in the
        /// air, landed.</summary>
        Ground = 1,

        /// <summary>It was in space, in orbit or at another body.</summary>
        Flight = 2
    }

    /// <summary>The one other station a run flies on to after a docked stay in orbit
    /// (plan-one-wait-schedule.md 4.4), or why it cannot be told.</summary>
    internal sealed class RouteDockedNext
    {
        public uint StationPid;
        public string StationGuid;
        /// <summary>The run's recorded dock there.</summary>
        public double DockUT = double.NaN;
        /// <summary>A <see cref="RouteDockedStays"/> <c>Next*</c> or <c>Reason*</c> token; null when
        /// the station is told.</summary>
        public string Reason;
        /// <summary>The run docks again after it. Those docks are not timed: they are flown the recorded
        /// time after the dock here.</summary>
        public bool MoreStopsAfter;

        public bool IsTold => Reason == null;
    }

    /// <summary>One docked stay inside a supply route's run (step 1a of
    /// plan-route-instant-docks.md): what the reader found, which <see cref="RouteStayCuts"/>
    /// plans the left-out stretches from.</summary>
    internal sealed class RouteDockedStay
    {
        /// <summary>Index of the stop (the visit) in the route's stops, also for a later dock
        /// folded into that visit; -1 when the route keeps no stop for the window (a visit
        /// whose net cargo is nothing, or an empty claw grab, dropped by the analysis).</summary>
        public int StopIndex = -1;

        /// <summary>The stop on the ground this dock belongs to, for the pause it keeps
        /// (<see cref="GroundDockPause.SecondsPerStop"/>): the docks of one stop share a number.
        /// Unlike <see cref="StopIndex"/> it also tells the docks where the route moves nothing.
        /// Read for a stored route.</summary>
        public int GroundStop;

        /// <summary>The cargo window's id as the analysis and the Trim window name it.</summary>
        public string WindowId;

        public double DockUT = double.NaN;
        public double UndockUT = double.NaN;
        public double StaySeconds = double.NaN;

        /// <summary>The endpoint was on the surface at the dock.</summary>
        public bool Landed;

        public string BodyName;

        /// <summary>The vessel the ship docked to; 0 when the window does not name it.</summary>
        public uint StationPid;

        /// <summary>The docked combined vessel's orbit period from its recorded orbit
        /// segments; NaN when landed or when it cannot be read.</summary>
        public double OrbitPeriodSeconds = double.NaN;

        /// <summary>The longest unbroken stretch of the stay recorded on rails on one orbit
        /// (<see cref="RouteDockedStays.OneOrbitRelTolerance"/>), NaN when there is none.
        /// Whole laps may only be left out inside it, by its own measured lap.</summary>
        public double OnRailsStartUT = double.NaN;
        public double OnRailsEndUT = double.NaN;

        /// <summary>One lap of that stretch from its longest recorded piece, NaN when unknown.</summary>
        public double OnRailsLapSeconds = double.NaN;

        /// <summary>The route loads or delivers something at this stop (the visit's net cargo).</summary>
        public bool CargoMoved;

        public RouteDockedStayRest Rest;

        /// <summary>What the run did before the dock; read for a landed stay only.</summary>
        public RouteDockedStayBefore Before;

        /// <summary>A landed stay the run flies away from (<see cref="Rest"/> is not on the ground).</summary>
        public bool FliesOn => Landed && (Rest == RouteDockedStayRest.Orbit
            || Rest == RouteDockedStayRest.MeetsOrbitStop || Rest == RouteDockedStayRest.LeavesBody);

        /// <summary>The run lands on the stay's body after the undock (a later surface stop
        /// or recorded surface time).</summary>
        public bool RestLands;

        /// <summary>A later stop of the run docks in orbit, on the stay's body, at a vessel
        /// that is not (or cannot be shown to be) the one the stay docked to.</summary>
        public bool RestMeetsOtherOrbitVessel;

        /// <summary>The rest of the run goes back to the route's start station and ends there: it
        /// stays in space round the stay's body, docks at no vessel but the one the stay docked to
        /// and then the start station, and never leaves for another one again.</summary>
        public bool ReturnsToStart;

        /// <summary>For a stay in orbit whose next dock at another vessel is not at the route's
        /// start station: that station, told only when the run ends there and stays in space round
        /// the stay's body until then. Null for every other stay. Recording data only.</summary>
        public RouteDockedNext NextStation;

        /// <summary>The middle of the longest recorded piece of the on-rails stretch, where the
        /// docked pair follows one stored orbit; NaN when there is none.</summary>
        public double OnRailsHoldUT = double.NaN;

        /// <summary>Whole laps of the on-rails stretch, 0 when it has none.</summary>
        public long WholeLaps
        {
            get
            {
                double laps = Math.Floor((OnRailsEndUT - OnRailsStartUT) / OnRailsLapSeconds + 1e-9);
                return laps >= 1.0 && laps < 1e9 ? (long)laps : 0;
            }
        }

        /// <summary>How far the docked pair got from where it docked during a landed stay, in
        /// metres (<see cref="RouteDockedStays.MeasureMovement"/>); NaN when it was not or could
        /// not be measured.</summary>
        public double MovedMeters = double.NaN;

        /// <summary>How far the docked pair turned from its heading and attitude at the dock during
        /// a landed stay, in degrees; NaN when it was not or could not be measured.</summary>
        public double TurnedDegrees = double.NaN;

        /// <summary>Another event (an EVA, another ship leaving) split a landed stay into several
        /// recordings (<see cref="RouteSplitStay"/>). Its movement is not measured.</summary>
        public bool Split;

        /// <summary>The section 4 row the stay falls in (a <c>Row*</c> token), "-" when none.</summary>
        public string Row = "-";

        /// <summary>What the row would keep of the stay, in seconds; NaN when it cannot tell.</summary>
        public double KeptSeconds = double.NaN;

        /// <summary>Why it cannot tell (a <c>Reason*</c> token); null when it can.</summary>
        public string Reason;

        public bool IsTold => Reason == null;
    }

    /// <summary>A stretch of one recording that the run's loop draws: what a stored route's
    /// backing mission selects (<see cref="RouteDockedStays.ReadStored"/>).</summary>
    internal struct RouteDrawnStretch
    {
        public Recording Recording;
        public double StartUT;
        public double EndUT;
    }

    /// <summary>
    /// The docked-stay reader (plan-route-instant-docks.md step 1a). Lists every docked stay
    /// INSIDE a supply route's run: a cargo window (docking port or claw) on the transport's
    /// path whose dock lies at or after the run's start and whose undock lies before the run's
    /// end. The last stop (its dock ends the run) and a start depot (its undock starts the run)
    /// are outside. Per stay it reads where the ship waited, the docked combined vessel's orbit
    /// period, whether cargo moved, what the rest of the run does, and what each row of the
    /// plan's section 4 table would keep, or a reason it cannot tell. Fail closed: any doubt is
    /// "cannot tell", which leaves the stay whole. Pure (the body lookups are injected);
    /// its consumers are the route build's log lines (<c>RouteBuilder.LogDockedStays</c>) and the
    /// stay plan (<see cref="RouteStayCuts"/>). It names no store, analysis or live type, so it
    /// stays out of the type knot.
    ///
    /// <para>Where the tree holds a stay: the window is captured on the dock-merged child, the
    /// combined vessel's recording, which runs from the dock to the undock (an optimizer cut
    /// inside the stay leaves the earlier part on a chain sibling and moves the window to the
    /// later one), so the stay's pieces are the window's carrier and its chain siblings. An EVA or
    /// another ship leaving ends that recording before the undock; the later legs are not read:
    /// a landed stay is then kept as recorded (<see cref="RouteDockedStay.Split"/>), and in orbit
    /// the lap and the laps on rails come from the first leg alone.</para>
    /// </summary>
    internal static class RouteDockedStays
    {
        private const string Tag = "Route";

        /// <summary>UT slack for the run's ends: the last stop's dock and a start depot's
        /// undock are the run's ends to the bit, a physics frame is 0.02 s.</summary>
        internal const double BoundaryEpsilonSeconds = 1e-3;

        /// <summary>Two orbit pieces of one stay agree when their semi-major axes differ by
        /// at most this fraction (the re-aim loiter compressor's same-orbit tolerance).</summary>
        internal const double SameOrbitRelTolerance = 0.001;

        /// <summary>Two on-rails pieces are one orbit when their semi-major axes differ by at
        /// most this fraction. Tighter than <see cref="SameOrbitRelTolerance"/> because the lap
        /// is multiplied by the number of laps left out: 1e-5 is about 0.03 s a lap in low
        /// Kerbin orbit.</summary>
        internal const double OneOrbitRelTolerance = 1e-5;

        /// <summary>Two on-rails pieces are one stretch when at most this many seconds lie
        /// between them (the recorder closes and reopens a segment at a save or a checkpoint).</summary>
        internal const double OnRailsJoinSeconds = 1.0;

        /// <summary>A landed stay may hold at most this many seconds recorded off the ground (a
        /// bounce, a graze at the dock or the undock) and still read as landed. Recorded orbit
        /// inside a landed stay is never a graze.</summary>
        internal const double GrazeToleranceSeconds = GroundDockPause.GrazeToleranceSeconds;

        /// <summary>At most this many stays are written on the log line; the rest are counted.</summary>
        internal const int MaxLoggedStays = 8;

        /// <summary>A landed stay's movement is only known when its recorded places start and end
        /// within this many seconds of the dock and the undock: half the pause of a stop.</summary>
        internal const double MovementEdgeSeconds = 5.0;

        /// <summary>A stay whose recordings end at least this many seconds before its undock went on
        /// in other recordings; a sampling gap at the undock is shorter.</summary>
        internal const double SplitStayGapSeconds = 1.0;

        internal const string RowNone = "-";
        internal const string RowLandedGround = "landed-ground";

        /// <summary>The run was on the ground up to this stop and flies away after it: leaving docked
        /// time out only moves the start (plan-one-wait-schedule.md 4.5).</summary>
        internal const string RowLandedLead = "landed-lead";
        internal const string RowLandedOrbit = "landed-orbit";
        internal const string RowLandedStation = "landed-station";
        internal const string RowStation = "station";
        internal const string RowStationReturn = "station-return";
        internal const string RowTransfer = "transfer";

        internal const string ReasonWindowNonFinite = "window-non-finite";
        internal const string ReasonStraddlesRunStart = "straddles-run-start";
        internal const string ReasonStraddlesRunEnd = "straddles-run-end";
        internal const string ReasonBodyUnknown = "body-unknown";
        internal const string ReasonPiecesDisagree = "pieces-disagree";
        internal const string ReasonNoOrbitData = "no-orbit-data";
        internal const string ReasonOrbitNotClosed = "orbit-not-closed";
        internal const string ReasonPeriodUnknown = "period-unknown";
        internal const string ReasonLookupFailed = "body-lookup-failed";
        internal const string ReasonRestUnread = "rest-unread";
        internal const string ReasonStationSearch = "station-search-not-built";
        internal const string ReasonOtherStationSearch = "other-station-search-not-built";
        internal const string ReasonLandingAfterOrbit = "landing-after-orbit";
        internal const string ReasonTransferWindow = "transfer-window";

        // Why the station a run flies on to is not told (RouteDockedNext.Reason), beside
        // ReasonTransferWindow, ReasonLandingAfterOrbit and ReasonRestUnread for the flight to it.
        internal const string NextStopUnread = "next-stop-unread";
        internal const string NextStopOtherBody = "next-stop-other-body";
        internal const string NextStopOnSurface = "next-stop-on-surface";
        internal const string NextStopInDoubt = "next-stop-may-be-the-same-vessel";
        internal const string NextStationUnnamed = "next-station-unnamed";
        internal const string NextStopThenBack = "comes-back-after-the-next-station";

        // Beside a next station that is told: the docks after it are flown as recorded.
        internal const string LaterStopsNotTimed = "later-stops-not-timed";

        private struct WindowEntry
        {
            public RouteConnectionWindow Window;
            public Recording Carrier;
        }

        // ---------------------------------------------------------------------
        // Reader
        // ---------------------------------------------------------------------

        /// <summary>
        /// The docked stays inside the run [<paramref name="spanStartUT"/>,
        /// <paramref name="spanEndUT"/>] of a route built from an eligible analysis whose
        /// stops are <paramref name="stops"/>, in dock order. <paramref name="recordings"/> are
        /// the source tree's recordings and <paramref name="sourcePathIds"/> the analysis'
        /// source path through them (either may be null). <paramref name="bodyGravParameter"/>
        /// and <paramref name="bodyRotationPeriod"/> name a body's GM and sidereal day (NaN
        /// when unknown); a lookup that throws reads as <see cref="ReasonLookupFailed"/>.
        /// <paramref name="isStartStation"/> tells the station the route starts at (null: none).
        /// Never null. The tree-level entry is <c>RouteBuilder.ReadDockedStays</c>; this one
        /// takes the pieces so the reader depends on no store or analysis code.
        /// </summary>
        internal static List<RouteDockedStay> Read(
            List<RouteAnalysisStop> stops,
            IDictionary<string, Recording> recordings,
            ICollection<string> sourcePathIds,
            double spanStartUT,
            double spanEndUT,
            Func<string, double> bodyGravParameter,
            Func<string, double> bodyRotationPeriod,
            Func<string, double> bodyRadius = null,
            Func<RouteEndpoint, bool> isStartStation = null)
        {
            var stays = new List<RouteDockedStay>();
            if (stops == null || stops.Count == 0)
                return stays;

            List<WindowEntry> windows = CollectWindows(recordings, sourcePathIds, stops);
            List<RouteDrawnStretch> rest = CollectRestRecordings(recordings, sourcePathIds, stops);
            for (int i = 0; i < windows.Count; i++)
            {
                if (!IsInsideRun(windows[i].Window, spanStartUT, spanEndUT, out string placement))
                    continue;
                RouteDockedStay stay = Describe(windows[i], stops);
                stay.Reason = placement;
                if (placement == null)
                    Classify(stay, windows[i], recordings, windows, rest, spanStartUT, spanEndUT,
                        bodyGravParameter, bodyRotationPeriod, bodyRadius, isStartStation);
                stays.Add(stay);
            }
            return stays;
        }

        /// <summary>
        /// The same for a STORED route, which keeps its stops but not the analysis: the windows
        /// are those on the transport's own recordings <paramref name="transportRecordingIds"/>,
        /// told to a stop by its recorded dock (a later dock at the same vessel with no other
        /// stop between belongs to the visit before it), and the rest of the run is read from
        /// what the loop draws, <paramref name="drawn"/>, clipped to it, so a stage the route
        /// leaves out never turns a drive into a flight. The tree-level entry is
        /// <c>RouteBackingMission.ReadDockedStays</c>. Never null.
        /// </summary>
        internal static List<RouteDockedStay> ReadStored(
            IList<RouteStop> stops,
            IDictionary<string, Recording> recordings,
            ICollection<string> transportRecordingIds,
            List<RouteDrawnStretch> drawn,
            double spanStartUT,
            double spanEndUT,
            Func<string, double> bodyGravParameter,
            Func<string, double> bodyRotationPeriod,
            Func<string, double> bodyRadius = null,
            Func<RouteEndpoint, bool> isStartStation = null)
        {
            var stays = new List<RouteDockedStay>();
            if (stops == null || stops.Count == 0 || drawn == null)
                return stays;
            List<WindowEntry> windows = CollectWindows(recordings, transportRecordingIds, NoAnalysisStops);
            int visit = -1;
            int groundStop = 0;
            for (int i = 0; i < windows.Count; i++)
            {
                RouteConnectionWindow w = windows[i].Window;
                if (i > 0 && !ContinuesGroundStop(windows[i - 1].Window, w, recordings, transportRecordingIds, bodyRadius))
                    groundStop = i;
                int stop = FindStoredStop(stops, w.DockUT);
                if (stop >= 0)
                    visit = stop;
                else if (i == 0 || RouteVisits.MatchVessel(windows[i - 1].Window, w) != RouteVisits.VesselMatch.Same)
                    visit = -1;
                if (!IsInsideRun(w, spanStartUT, spanEndUT, out string placement))
                    continue;
                RouteDockedStay stay = Describe(windows[i], NoAnalysisStops);
                stay.StopIndex = visit;
                stay.GroundStop = groundStop;
                stay.CargoMoved = visit >= 0 && MovesCargo(stops[visit]);
                stay.Reason = placement;
                if (placement == null)
                    Classify(stay, windows[i], recordings, windows, drawn, spanStartUT, spanEndUT,
                        bodyGravParameter, bodyRotationPeriod, bodyRadius, isStartStation);
                stays.Add(stay);
            }
            return stays;
        }

        private static readonly List<RouteAnalysisStop> NoAnalysisStops = new List<RouteAnalysisStop>();

        private static bool ContinuesGroundStop(RouteConnectionWindow before, RouteConnectionWindow w,
            IDictionary<string, Recording> recordings, ICollection<string> transportRecordingIds,
            Func<string, double> bodyRadius)
        {
            if (!RouteVisits.IsSameStop(before, w,
                    body => TryLookup(bodyRadius, body, out double radius) ? radius : double.NaN))
                return false;
            foreach (string id in transportRecordingIds)
            {
                if (id != null && recordings.TryGetValue(id, out Recording rec) && rec != null
                    && rec.MinedBetween(before.UndockUT, w.DockUT))
                    return false;
            }
            return true;
        }

        // The stop recorded at this dock; a one-stop route keeps no dock on its stop, and that
        // stop's dock ends the run, so it has no stay to name.
        private static int FindStoredStop(IList<RouteStop> stops, double dockUT)
        {
            for (int i = 0; i < stops.Count; i++)
            {
                if (stops[i] != null && stops[i].RecordedDockUT >= 0.0
                    && Math.Abs(stops[i].RecordedDockUT - dockUT) <= BoundaryEpsilonSeconds)
                    return i;
            }
            return -1;
        }

        /// <summary>
        /// True when <paramref name="window"/> is docked time inside the run.
        /// <paramref name="reason"/> is set for a window the reader lists but cannot place
        /// (non-finite, or reaching across one end of the run). False for the last stop and
        /// later windows (dock at or after the run's end) and for a start depot and earlier
        /// windows (undock at or before the run's start), whatever the window's other end.
        /// </summary>
        internal static bool IsInsideRun(
            RouteConnectionWindow window, double spanStartUT, double spanEndUT, out string reason)
        {
            reason = null;
            if (window == null)
                return false;
            double dock = window.DockUT;
            double undock = window.UndockUT;
            if (!IsFinite(spanStartUT) || !IsFinite(spanEndUT))
            {
                reason = ReasonWindowNonFinite;
                return true;
            }
            // Each finite end is tested against the run first, so a window that docks after
            // the run (or undocks before it) is outside even when its other end is unknown.
            if (IsFinite(dock) && dock >= spanEndUT - BoundaryEpsilonSeconds)
                return false;
            if (IsFinite(undock) && undock <= spanStartUT + BoundaryEpsilonSeconds)
                return false;
            if (!IsFinite(dock) || !IsFinite(undock) || undock < dock)
            {
                reason = ReasonWindowNonFinite;
                return true;
            }
            if (dock < spanStartUT - BoundaryEpsilonSeconds)
                reason = ReasonStraddlesRunStart;
            else if (undock > spanEndUT + BoundaryEpsilonSeconds)
                reason = ReasonStraddlesRunEnd;
            return true;
        }

        /// <summary>The whole-period remainder of a stay: <paramref name="staySeconds"/> less
        /// every whole <paramref name="periodSeconds"/> it holds (a stay of exactly k periods,
        /// within 1e-6 of one, keeps 0). NaN for a non-finite or non-positive period or stay.</summary>
        internal static double KeptAfterWholePeriods(double staySeconds, double periodSeconds)
        {
            if (!IsFinite(staySeconds) || staySeconds < 0.0
                || !IsFinite(periodSeconds) || periodSeconds <= 0.0)
                return double.NaN;
            double whole = Math.Floor(staySeconds / periodSeconds + 1e-6);
            double kept = staySeconds - whole * periodSeconds;
            return kept < 0.0 ? 0.0 : kept;
        }

        // The two-body period 2 pi sqrt(a^3 / mu), the re-aim loiter compressor's formula,
        // kept local so this reader names no type of the re-aim module. NaN when either input
        // is non-finite or non-positive.
        internal static double OrbitalPeriod(double semiMajorAxis, double mu)
        {
            if (!IsFinite(semiMajorAxis) || semiMajorAxis <= 0.0 || !IsFinite(mu) || mu <= 0.0)
                return double.NaN;
            return 2.0 * Math.PI * Math.Sqrt(semiMajorAxis * semiMajorAxis * semiMajorAxis / mu);
        }

        // The analysis' own source path windows plus every dock of every stop's visit,
        // deduplicated, in dock order (a visit whose net cargo is nothing is no stop, and an
        // empty claw window is dropped by the analysis, so both are listed from the path only).
        private static List<WindowEntry> CollectWindows(
            IDictionary<string, Recording> recordings, ICollection<string> path, List<RouteAnalysisStop> stops)
        {
            var entries = new List<WindowEntry>();
            var seen = new HashSet<RouteConnectionWindow>();
            if (path != null && recordings != null)
            {
                foreach (string id in path)
                {
                    if (id == null || !recordings.TryGetValue(id, out Recording rec) || rec?.RouteConnectionWindows == null)
                        continue;
                    for (int i = 0; i < rec.RouteConnectionWindows.Count; i++)
                        AddWindow(entries, seen, rec.RouteConnectionWindows[i], rec);
                }
            }
            for (int i = 0; i < stops.Count; i++)
            {
                RouteAnalysisStop stop = stops[i];
                if (stop == null)
                    continue;
                AddWindow(entries, seen, stop.ConnectionWindow, stop.SourceRecording);
                if (stop.MemberWindows == null)
                    continue;
                for (int m = 0; m < stop.MemberWindows.Count; m++)
                {
                    Recording source = stop.MemberSources != null && m < stop.MemberSources.Count
                        ? stop.MemberSources[m]
                        : null;
                    AddWindow(entries, seen, stop.MemberWindows[m], source ?? stop.SourceRecording);
                }
            }
            entries.Sort((a, b) => a.Window.DockUT.CompareTo(b.Window.DockUT));
            return entries;
        }

        private static void AddWindow(List<WindowEntry> entries, HashSet<RouteConnectionWindow> seen,
            RouteConnectionWindow window, Recording carrier)
        {
            if (window == null || !seen.Add(window))
                return;
            for (int i = 0; i < entries.Count; i++)
            {
                if (!string.IsNullOrEmpty(window.WindowId)
                    && string.Equals(entries[i].Window.WindowId, window.WindowId, StringComparison.Ordinal))
                    return;
            }
            entries.Add(new WindowEntry { Window = window, Carrier = carrier });
        }

        private static RouteDockedStay Describe(WindowEntry entry, List<RouteAnalysisStop> stops)
        {
            RouteConnectionWindow w = entry.Window;
            var stay = new RouteDockedStay
            {
                WindowId = w.WindowId,
                DockUT = w.DockUT,
                UndockUT = w.UndockUT,
                StaySeconds = w.UndockUT - w.DockUT
            };
            if (w.EndpointAtDock.HasValue)
            {
                stay.Landed = w.EndpointAtDock.Value.IsSurface;
                stay.BodyName = w.EndpointAtDock.Value.BodyName;
                stay.StationPid = w.EndpointAtDock.Value.VesselPersistentId;
            }
            for (int i = 0; i < stops.Count; i++)
            {
                if (stops[i] == null || !IsDockOfStop(stops[i], w))
                    continue;
                stay.StopIndex = i;
                stay.CargoMoved = MovesCargo(stops[i]);
                break;
            }
            return stay;
        }

        // A stop is a visit: its first dock and every later dock folded into it (todo A7).
        // The cargo of a folded dock is the visit's net cargo.
        private static bool IsDockOfStop(RouteAnalysisStop stop, RouteConnectionWindow w)
        {
            if (stop.ConnectionWindow != null && SameWindow(stop.ConnectionWindow, w))
                return true;
            if (stop.MemberWindows == null)
                return false;
            for (int m = 0; m < stop.MemberWindows.Count; m++)
            {
                if (stop.MemberWindows[m] != null && SameWindow(stop.MemberWindows[m], w))
                    return true;
            }
            return false;
        }

        private static bool SameWindow(RouteConnectionWindow a, RouteConnectionWindow b)
        {
            if (ReferenceEquals(a, b))
                return true;
            return !string.IsNullOrEmpty(a.WindowId)
                && string.Equals(a.WindowId, b.WindowId, StringComparison.Ordinal);
        }

        private static bool MovesCargo(RouteAnalysisStop stop)
        {
            return HasAmount(stop.ResourceDeliveryManifest)
                || HasAmount(stop.ResourceLoadManifest)
                || (stop.InventoryDeliveryManifest != null && stop.InventoryDeliveryManifest.Count > 0)
                || (stop.InventoryLoadManifest != null && stop.InventoryLoadManifest.Count > 0);
        }

        private static bool MovesCargo(RouteStop stop)
        {
            return HasAmount(stop.DeliveryManifest)
                || HasAmount(stop.PickupManifest)
                || (stop.InventoryDeliveryManifest != null && stop.InventoryDeliveryManifest.Count > 0)
                || (stop.InventoryPickupManifest != null && stop.InventoryPickupManifest.Count > 0);
        }

        private static bool HasAmount(Dictionary<string, double> manifest)
        {
            if (manifest == null)
                return false;
            foreach (KeyValuePair<string, double> kv in manifest)
            {
                if (kv.Value > 0.0)
                    return true;
            }
            return false;
        }

        // ---------------------------------------------------------------------
        // Classification
        // ---------------------------------------------------------------------

        private static void Classify(
            RouteDockedStay stay, WindowEntry entry, IDictionary<string, Recording> recordings, List<WindowEntry> windows,
            List<RouteDrawnStretch> drawn, double spanStartUT, double spanEndUT,
            Func<string, double> bodyGravParameter, Func<string, double> bodyRotationPeriod,
            Func<string, double> bodyRadius, Func<RouteEndpoint, bool> isStartStation)
        {
            if (string.IsNullOrEmpty(stay.BodyName))
            {
                stay.Reason = ReasonBodyUnknown;
                return;
            }
            List<Recording> pieces = CollectStayPieces(recordings, entry.Carrier);
            if (PiecesContradictPlace(pieces, stay))
            {
                stay.Reason = ReasonPiecesDisagree;
                return;
            }
            string periodReason = null;
            if (stay.Landed)
            {
                MeasureMovement(pieces, stay, bodyRadius);
                stay.Before = ClassifyBefore(stay, windows, drawn, spanStartUT);
            }
            else
                periodReason = ReadOrbitPeriod(pieces, stay, bodyGravParameter);

            stay.Rest = ClassifyRest(stay, entry.Window, windows, drawn, spanEndUT, isStartStation,
                out bool restLands, out bool otherOrbitVessel, out bool returnsToStart);
            stay.RestLands = restLands;
            stay.RestMeetsOtherOrbitVessel = otherOrbitVessel;
            stay.ReturnsToStart = !stay.Landed && returnsToStart
                && stay.Rest == RouteDockedStayRest.MeetsOrbitStop && !restLands;
            if (!stay.Landed && !stay.ReturnsToStart)
                stay.NextStation = ReadNextStation(stay, entry.Window, windows, spanEndUT, isStartStation);
            ApplyRow(stay, periodReason, bodyRotationPeriod);
        }

        // The stay's own facts first (its orbit), then what the rest of the run allows.
        private static void ApplyRow(RouteDockedStay stay, string periodReason, Func<string, double> bodyRotationPeriod)
        {
            if (!stay.Landed && periodReason != null)
            {
                stay.Row = RowStation;
                stay.Reason = periodReason;
                return;
            }
            if (stay.FliesOn && stay.Before == RouteDockedStayBefore.Ground)
            {
                stay.Row = RowLandedLead;
                stay.KeptSeconds = 0.0;
                return;
            }
            if (stay.Rest == RouteDockedStayRest.LeavesBody)
            {
                stay.Row = RowTransfer;
                stay.Reason = ReasonTransferWindow;
                return;
            }
            if (stay.Rest == RouteDockedStayRest.Unknown)
            {
                stay.Reason = ReasonRestUnread;
                return;
            }
            if (stay.Landed)
            {
                ApplyLandedRow(stay, bodyRotationPeriod);
                return;
            }
            stay.Row = RowStation;
            if (stay.RestLands || stay.Rest == RouteDockedStayRest.Ground)
            {
                stay.Reason = ReasonLandingAfterOrbit;
                return;
            }
            // Whole station orbits keep the ship in phase with the station it waited at, not
            // with another one the run meets later. On the way back to the start station every
            // launch picks its own laps (the station ladder), so the least it keeps is told here.
            if (stay.ReturnsToStart)
            {
                stay.Row = RowStationReturn;
                long laps = stay.WholeLaps;
                stay.KeptSeconds = laps > 0 ? stay.StaySeconds - laps * stay.OnRailsLapSeconds : stay.StaySeconds;
                return;
            }
            if (stay.RestMeetsOtherOrbitVessel)
            {
                stay.Reason = ReasonOtherStationSearch;
                return;
            }
            stay.KeptSeconds = KeptAfterWholePeriods(stay.StaySeconds, stay.OrbitPeriodSeconds);
            if (double.IsNaN(stay.KeptSeconds))
                stay.Reason = ReasonPeriodUnknown;
        }

        private static void ApplyLandedRow(RouteDockedStay stay, Func<string, double> bodyRotationPeriod)
        {
            switch (stay.Rest)
            {
                case RouteDockedStayRest.Ground:
                    stay.Row = RowLandedGround;
                    stay.KeptSeconds = 0.0;
                    return;
                case RouteDockedStayRest.MeetsOrbitStop:
                    stay.Row = RowLandedStation;
                    stay.Reason = ReasonStationSearch;
                    return;
                default:
                    stay.Row = RowLandedOrbit;
                    break;
            }
            if (!TryLookup(bodyRotationPeriod, stay.BodyName, out double day))
            {
                stay.Reason = ReasonLookupFailed;
                return;
            }
            stay.KeptSeconds = KeptAfterWholePeriods(stay.StaySeconds, Math.Abs(day));
            if (double.IsNaN(stay.KeptSeconds))
                stay.Reason = ReasonPeriodUnknown;
        }

        // The window's carrier and its chain siblings (same chain, same branch): the
        // combined vessel's recording, cut by the optimizer or not.
        private static List<Recording> CollectStayPieces(IDictionary<string, Recording> recordings, Recording carrier)
        {
            var pieces = new List<Recording>();
            if (carrier == null)
                return pieces;
            pieces.Add(carrier);
            if (recordings == null || string.IsNullOrEmpty(carrier.ChainId))
                return pieces;
            foreach (Recording rec in recordings.Values)
            {
                if (rec == null || ReferenceEquals(rec, carrier) || rec.ChainBranch != carrier.ChainBranch
                    || !string.Equals(rec.ChainId, carrier.ChainId, StringComparison.Ordinal))
                    continue;
                pieces.Add(rec);
            }
            return pieces;
        }

        // A landed stay whose pieces hold more than a graze of flight, or any recorded orbit,
        // inside the stay, or an orbiting stay whose pieces hold surface sections: the endpoint
        // and the recording disagree about where the ship waited.
        private static bool PiecesContradictPlace(List<Recording> pieces, RouteDockedStay stay)
        {
            double from = stay.DockUT + BoundaryEpsilonSeconds;
            double to = stay.UndockUT - BoundaryEpsilonSeconds;
            double offGround = 0.0;
            for (int p = 0; p < pieces.Count; p++)
            {
                List<TrackSection> sections = pieces[p].TrackSections;
                if (sections == null)
                    continue;
                for (int i = 0; i < sections.Count; i++)
                {
                    TrackSection s = sections[i];
                    if (!Overlaps(s.startUT, s.endUT, from, to))
                        continue;
                    bool surface = IsSurfaceEnvironment(s.environment)
                        && s.referenceFrame != ReferenceFrame.OrbitalCheckpoint;
                    if (stay.Landed == surface)
                        continue;
                    if (!stay.Landed || s.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                        return true;
                    offGround += Math.Min(s.endUT, to) - Math.Max(s.startUT, from);
                    if (offGround > GrazeToleranceSeconds)
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Sets how far the recorded docked pair got from its first recorded place during a landed
        /// stay (<see cref="RouteDockedStay.MovedMeters"/>, over the ground and in height) and how
        /// far it turned from its first recorded rotation there
        /// (<see cref="RouteDockedStay.TurnedDegrees"/>; both are relative to the body). Both stay
        /// NaN, which keeps the stay, when the body's radius is unknown, when the recorded places
        /// do not reach from near the dock to near the undock (<see cref="MovementEdgeSeconds"/>),
        /// when a stretch holds only offsets from another vessel, which say nothing about the
        /// ground, when a place or a rotation is no number, or when the stay is split.
        /// </summary>
        private static void MeasureMovement(
            List<Recording> pieces, RouteDockedStay stay, Func<string, double> bodyRadius)
        {
            double lastEndUT = double.NegativeInfinity;
            for (int p = 0; p < pieces.Count; p++)
                lastEndUT = Math.Max(lastEndUT, pieces[p].EndUT);
            stay.Split = lastEndUT > stay.DockUT && lastEndUT < stay.UndockUT - SplitStayGapSeconds;
            if (stay.Split)
                return;
            if (!TryLookup(bodyRadius, stay.BodyName, out double radius) || !(radius > 0.0))
                return;
            var places = new List<TrajectoryPoint>();
            for (int p = 0; p < pieces.Count; p++)
            {
                List<TrackSection> sections = pieces[p].TrackSections;
                for (int i = 0; sections != null && i < sections.Count; i++)
                {
                    TrackSection s = sections[i];
                    if (!Overlaps(s.startUT, s.endUT, stay.DockUT, stay.UndockUT))
                        continue;
                    List<TrajectoryPoint> fixedPoints =
                        s.referenceFrame == ReferenceFrame.Absolute ? s.frames : s.bodyFixedFrames;
                    if (fixedPoints == null || fixedPoints.Count == 0)
                        return;
                    for (int k = 0; k < fixedPoints.Count; k++)
                    {
                        if (fixedPoints[k].ut >= stay.DockUT && fixedPoints[k].ut <= stay.UndockUT)
                            places.Add(fixedPoints[k]);
                    }
                }
            }
            if (places.Count < 2)
                return;
            places.Sort((a, b) => a.ut.CompareTo(b.ut));
            if (places[0].ut > stay.DockUT + MovementEdgeSeconds
                || places[places.Count - 1].ut < stay.UndockUT - MovementEdgeSeconds)
                return;
            double farthest = 0.0;
            double turned = 0.0;
            for (int i = 1; i < places.Count; i++)
            {
                double ground = RouteVisits.SurfaceDistanceMeters(places[0].latitude, places[0].longitude,
                    places[i].latitude, places[i].longitude, radius);
                double height = places[i].altitude - places[0].altitude;
                double metres = Math.Sqrt(ground * ground + height * height);
                double degrees = GroundDockPause.AngleDegrees(places[0].rotation, places[i].rotation);
                if (!IsFinite(metres) || !IsFinite(degrees))
                    return;
                farthest = Math.Max(farthest, metres);
                turned = Math.Max(turned, degrees);
            }
            stay.MovedMeters = farthest;
            stay.TurnedDegrees = turned;
        }

        // The docked combined vessel's period from its recorded orbit segments inside the
        // stay (the flat list and the checkpoint sections, never point velocities). Null on
        // success with OrbitPeriodSeconds set, else the reason.
        private static string ReadOrbitPeriod(
            List<Recording> pieces, RouteDockedStay stay, Func<string, double> bodyGravParameter)
        {
            var segments = new List<OrbitSegment>();
            for (int p = 0; p < pieces.Count; p++)
                CollectSegmentsInside(pieces[p], stay.DockUT, stay.UndockUT, segments);
            if (segments.Count == 0)
                return ReasonNoOrbitData;
            if (!TryLookup(bodyGravParameter, stay.BodyName, out double mu))
                return ReasonLookupFailed;
            double firstA = double.NaN;
            double period = double.NaN;
            for (int i = 0; i < segments.Count; i++)
            {
                OrbitSegment seg = segments[i];
                if (!string.Equals(seg.bodyName, stay.BodyName, StringComparison.Ordinal))
                    return ReasonPiecesDisagree;
                if (!IsFinite(mu) || mu <= 0.0)
                    return ReasonPeriodUnknown;
                double segPeriod = OrbitalPeriod(seg.semiMajorAxis, mu);
                if (double.IsNaN(segPeriod) || !(seg.eccentricity < 1.0))
                    return ReasonOrbitNotClosed;
                if (double.IsNaN(firstA))
                {
                    firstA = seg.semiMajorAxis;
                    period = segPeriod;
                }
                else if (Math.Abs(seg.semiMajorAxis - firstA) / Math.Max(1.0, Math.Abs(firstA)) > SameOrbitRelTolerance)
                {
                    return ReasonPiecesDisagree;
                }
            }
            stay.OrbitPeriodSeconds = period;
            ReadOnRailsStretch(segments, stay, mu);
            return null;
        }

        // The longest unbroken stretch on one orbit among the stay's recorded segments (the
        // flat list and the checkpoint sections may hold the same piece twice), clipped to the
        // stay. Its lap comes from its longest piece.
        private static void ReadOnRailsStretch(List<OrbitSegment> segments, RouteDockedStay stay, double mu)
        {
            segments.Sort((a, b) => a.startUT.CompareTo(b.startUT));
            double best = 0.0;
            int i = 0;
            while (i < segments.Count)
            {
                double start = Math.Max(segments[i].startUT, stay.DockUT);
                double end = Math.Min(segments[i].endUT, stay.UndockUT);
                double sma = segments[i].semiMajorAxis;
                double longestPiece = end - start;
                double holdUT = start + longestPiece / 2.0;
                double lapSma = sma;
                int j = i + 1;
                for (; j < segments.Count; j++)
                {
                    if (segments[j].startUT > end + OnRailsJoinSeconds
                        || Math.Abs(segments[j].semiMajorAxis - sma) > OneOrbitRelTolerance * Math.Abs(sma))
                        break;
                    double pieceEnd = Math.Min(segments[j].endUT, stay.UndockUT);
                    double piece = pieceEnd - segments[j].startUT;
                    if (piece > longestPiece)
                    {
                        longestPiece = piece;
                        holdUT = segments[j].startUT + piece / 2.0;
                        lapSma = segments[j].semiMajorAxis;
                    }
                    end = Math.Max(end, pieceEnd);
                }
                if (end - start > best)
                {
                    best = end - start;
                    stay.OnRailsStartUT = start;
                    stay.OnRailsEndUT = end;
                    stay.OnRailsLapSeconds = OrbitalPeriod(lapSma, mu);
                    stay.OnRailsHoldUT = holdUT;
                }
                i = j;
            }
        }

        private static void CollectSegmentsInside(Recording rec, double dockUT, double undockUT, List<OrbitSegment> into)
        {
            double from = dockUT + BoundaryEpsilonSeconds;
            double to = undockUT - BoundaryEpsilonSeconds;
            if (rec.OrbitSegments != null)
            {
                for (int i = 0; i < rec.OrbitSegments.Count; i++)
                {
                    OrbitSegment seg = rec.OrbitSegments[i];
                    if (!seg.isPredicted && Overlaps(seg.startUT, seg.endUT, from, to))
                        into.Add(seg);
                }
            }
            if (rec.TrackSections == null)
                return;
            for (int s = 0; s < rec.TrackSections.Count; s++)
            {
                List<OrbitSegment> checkpoints = rec.TrackSections[s].checkpoints;
                if (checkpoints == null)
                    continue;
                for (int i = 0; i < checkpoints.Count; i++)
                {
                    if (!checkpoints[i].isPredicted && Overlaps(checkpoints[i].startUT, checkpoints[i].endUT, from, to))
                        into.Add(checkpoints[i]);
                }
            }
        }

        // ---------------------------------------------------------------------
        // The rest of the run
        // ---------------------------------------------------------------------

        // The transport's path the analysis reads (leaf to root, every recording when the
        // tree has no active leaf), each stop's carrier, and their chain siblings. Wider than
        // the transport alone, never narrower: an extra line can only make the rest read as
        // more than ground, which keeps more of a stay.
        private static List<RouteDrawnStretch> CollectRestRecordings(
            IDictionary<string, Recording> recordings, ICollection<string> path, List<RouteAnalysisStop> stops)
        {
            var result = new List<RouteDrawnStretch>();
            var seen = new HashSet<Recording>();
            var chains = new HashSet<string>(StringComparer.Ordinal);
            if (path != null && recordings != null)
            {
                foreach (string id in path)
                {
                    if (id != null && recordings.TryGetValue(id, out Recording rec))
                        AddRest(result, seen, chains, rec);
                }
            }
            for (int i = 0; i < stops.Count; i++)
                AddRest(result, seen, chains, stops[i]?.SourceRecording);
            if (recordings == null || chains.Count == 0)
                return result;
            foreach (Recording rec in recordings.Values)
            {
                if (rec != null && !string.IsNullOrEmpty(rec.ChainId) && chains.Contains(rec.ChainId))
                    AddRest(result, seen, chains, rec);
            }
            return result;
        }

        private static void AddRest(List<RouteDrawnStretch> result, HashSet<Recording> seen, HashSet<string> chains, Recording rec)
        {
            if (rec == null || !seen.Add(rec))
                return;
            result.Add(new RouteDrawnStretch
            {
                Recording = rec,
                StartUT = double.NegativeInfinity,
                EndUT = double.PositiveInfinity
            });
            if (!string.IsNullOrEmpty(rec.ChainId))
                chains.Add(rec.ChainId);
        }

        private struct RestSignals
        {
            public bool AnyData;
            public bool Space;
            public bool Surface;
            public bool OtherBody;
            public bool LaterOrbitStop;
            public bool LaterOrbitStopOtherVessel;
            public bool StartStationStop;
            public bool StopAfterOrBesideReturn;
            public bool LaterSurfaceStop;
            public bool LaterStopUnknown;
        }

        private static RouteDockedStayRest ClassifyRest(
            RouteDockedStay stay, RouteConnectionWindow stayWindow, List<WindowEntry> windows,
            List<RouteDrawnStretch> drawn, double spanEndUT, Func<RouteEndpoint, bool> isStartStation,
            out bool restLands, out bool otherOrbitVessel, out bool returnsToStart)
        {
            var signals = new RestSignals();
            double from = stay.UndockUT + BoundaryEpsilonSeconds;
            ReadLaterStops(stay, stayWindow, windows, from, spanEndUT, isStartStation, ref signals);
            for (int i = 0; i < drawn.Count; i++)
            {
                double pieceFrom = Math.Max(from, drawn[i].StartUT);
                double pieceTo = Math.Min(spanEndUT, drawn[i].EndUT);
                if (drawn[i].Recording != null && pieceTo > pieceFrom)
                    ReadRecordingRest(drawn[i].Recording, stay.BodyName, pieceFrom, pieceTo, ref signals);
            }

            restLands = signals.LaterSurfaceStop || signals.Surface;
            otherOrbitVessel = signals.LaterOrbitStopOtherVessel;
            returnsToStart = signals.StartStationStop && !signals.StopAfterOrBesideReturn;
            if (signals.OtherBody)
                return RouteDockedStayRest.LeavesBody;
            if (signals.LaterStopUnknown || !signals.AnyData)
                return RouteDockedStayRest.Unknown;
            if (signals.LaterOrbitStop)
                return RouteDockedStayRest.MeetsOrbitStop;
            if (signals.Space)
                return RouteDockedStayRest.Orbit;
            return RouteDockedStayRest.Ground;
        }

        // The run from its start to this dock. On the ground only when recorded surface time says so
        // and nothing recorded there was in space, in orbit or at another body.
        private static RouteDockedStayBefore ClassifyBefore(
            RouteDockedStay stay, List<WindowEntry> windows, List<RouteDrawnStretch> drawn, double spanStartUT)
        {
            var signals = new RestSignals();
            double from = spanStartUT + BoundaryEpsilonSeconds;
            double to = stay.DockUT - BoundaryEpsilonSeconds;
            for (int i = 0; i < drawn.Count; i++)
            {
                double pieceFrom = Math.Max(from, drawn[i].StartUT);
                double pieceTo = Math.Min(to, drawn[i].EndUT);
                if (drawn[i].Recording != null && pieceTo > pieceFrom)
                    ReadRecordingRest(drawn[i].Recording, stay.BodyName, pieceFrom, pieceTo, ref signals);
            }
            ReadEarlierStops(stay, windows, from, to, ref signals);
            if (signals.OtherBody || signals.Space)
                return RouteDockedStayBefore.Flight;
            return signals.Surface && !signals.LaterStopUnknown
                ? RouteDockedStayBefore.Ground
                : RouteDockedStayBefore.Unknown;
        }

        private static void ReadEarlierStops(
            RouteDockedStay stay, List<WindowEntry> windows, double fromUT, double toUT, ref RestSignals signals)
        {
            for (int i = 0; i < windows.Count; i++)
            {
                RouteConnectionWindow w = windows[i].Window;
                if (w.DockUT >= toUT || w.UndockUT <= fromUT)
                    continue;
                if (!IsFinite(w.DockUT) || !IsFinite(w.UndockUT)
                    || !w.EndpointAtDock.HasValue || string.IsNullOrEmpty(w.EndpointAtDock.Value.BodyName))
                    signals.LaterStopUnknown = true;
                else if (!w.EndpointAtDock.Value.IsSurface
                    || !string.Equals(w.EndpointAtDock.Value.BodyName, stay.BodyName, StringComparison.Ordinal))
                    signals.Space = true;
            }
        }

        private static void ReadLaterStops(
            RouteDockedStay stay, RouteConnectionWindow stayWindow, List<WindowEntry> windows,
            double fromUT, double spanEndUT, Func<RouteEndpoint, bool> isStartStation, ref RestSignals signals)
        {
            for (int i = 0; i < windows.Count; i++)
            {
                RouteConnectionWindow w = windows[i].Window;
                if (!IsFinite(w.DockUT) || w.DockUT < fromUT || w.DockUT > spanEndUT + BoundaryEpsilonSeconds)
                    continue;
                if (!w.EndpointAtDock.HasValue || string.IsNullOrEmpty(w.EndpointAtDock.Value.BodyName))
                {
                    signals.LaterStopUnknown = true;
                    continue;
                }
                RouteEndpoint e = w.EndpointAtDock.Value;
                if (!string.Equals(e.BodyName, stay.BodyName, StringComparison.Ordinal))
                    signals.OtherBody = true;
                else if (e.IsSurface)
                    signals.LaterSurfaceStop = true;
                else
                {
                    signals.LaterOrbitStop = true;
                    bool sameVessel = RouteVisits.MatchVessel(stayWindow, w) == RouteVisits.VesselMatch.Same;
                    if (!sameVessel)
                        signals.LaterOrbitStopOtherVessel = true;
                    // The windows come in dock order: the vessel of the stay again, then the start.
                    if (!sameVessel && isStartStation != null && isStartStation(e))
                        signals.StartStationStop = true;
                    else if (!sameVessel || signals.StartStationStop)
                        signals.StopAfterOrBesideReturn = true;
                }
            }
        }

        /// <summary>
        /// The station the run flies on to after a stay in orbit: the first later dock that is not
        /// at the stay's own vessel. Null when there is none, or it is the start station (a way
        /// back). Told only when it is a named vessel in orbit round the stay's body and the run flies
        /// to it through space round that body; every doubt gives a reason, and the stay is then flown
        /// as recorded. Docks after it are marked, not timed, and one back at a station the run was at
        /// before is a reason too. Pure, from the recording alone.
        /// </summary>
        private static RouteDockedNext ReadNextStation(
            RouteDockedStay stay, RouteConnectionWindow stayWindow, List<WindowEntry> windows,
            double spanEndUT, Func<RouteEndpoint, bool> isStartStation)
        {
            RouteDockedNext next = null;
            for (int i = 0; i < windows.Count; i++)
            {
                RouteConnectionWindow w = windows[i].Window;
                if (ReferenceEquals(w, stayWindow) || w.DockUT > spanEndUT + BoundaryEpsilonSeconds
                    || w.DockUT < stay.UndockUT + BoundaryEpsilonSeconds)
                    continue;
                if (next != null)
                {
                    next.MoreStopsAfter = true;
                    // Waiting for the next station gives up the phase the run keeps with those it was at.
                    if (!w.EndpointAtDock.HasValue || RouteVisits.MatchVessel(stayWindow, w) != RouteVisits.VesselMatch.Different
                        || (isStartStation != null && isStartStation(w.EndpointAtDock.Value)))
                    {
                        next.Reason = next.Reason ?? NextStopThenBack;
                        return next;
                    }
                    continue;
                }
                if (!IsFinite(w.DockUT) || !w.EndpointAtDock.HasValue || string.IsNullOrEmpty(w.EndpointAtDock.Value.BodyName))
                    return new RouteDockedNext { Reason = NextStopUnread };
                RouteEndpoint e = w.EndpointAtDock.Value;
                next = new RouteDockedNext { StationPid = e.VesselPersistentId, StationGuid = e.LaunchGuid, DockUT = w.DockUT };
                if (!string.Equals(e.BodyName, stay.BodyName, StringComparison.Ordinal))
                    next.Reason = NextStopOtherBody;
                else if (e.IsSurface)
                    next.Reason = NextStopOnSurface;
                else
                {
                    RouteVisits.VesselMatch vessel = RouteVisits.MatchVessel(stayWindow, w);
                    if (vessel == RouteVisits.VesselMatch.Same)
                    {
                        next = null; // docked at the stay's own station again
                        continue;
                    }
                    if (isStartStation != null && isStartStation(e))
                        return null;
                    if (vessel == RouteVisits.VesselMatch.InDoubt)
                        next.Reason = NextStopInDoubt;
                    else if (e.VesselPersistentId == 0 || string.IsNullOrEmpty(e.LaunchGuid))
                        next.Reason = NextStationUnnamed;
                }
            }
            if (next == null || !next.IsTold)
                return next;
            if (stay.Rest == RouteDockedStayRest.LeavesBody)
                next.Reason = ReasonTransferWindow;
            else if (stay.RestLands)
                next.Reason = ReasonLandingAfterOrbit;
            else if (stay.Rest != RouteDockedStayRest.MeetsOrbitStop)
                next.Reason = ReasonRestUnread;
            return next;
        }

        private static void ReadRecordingRest(
            Recording rec, string bodyName, double fromUT, double toUT, ref RestSignals signals)
        {
            if (rec.OrbitSegments != null)
            {
                for (int i = 0; i < rec.OrbitSegments.Count; i++)
                    ReadSegmentRest(rec.OrbitSegments[i], bodyName, fromUT, toUT, ref signals);
            }
            if (rec.TrackSections != null)
            {
                for (int i = 0; i < rec.TrackSections.Count; i++)
                    ReadSectionRest(rec.TrackSections[i], bodyName, fromUT, toUT, ref signals);
            }
            if (rec.Points == null)
                return;
            for (int i = 0; i < rec.Points.Count; i++)
            {
                TrajectoryPoint pt = rec.Points[i];
                if (pt.ut <= fromUT || pt.ut > toUT)
                    continue;
                signals.AnyData = true;
                if (!string.IsNullOrEmpty(pt.bodyName)
                    && !string.Equals(pt.bodyName, bodyName, StringComparison.Ordinal))
                    signals.OtherBody = true;
            }
        }

        private static void ReadSegmentRest(
            OrbitSegment seg, string bodyName, double fromUT, double toUT, ref RestSignals signals)
        {
            if (seg.isPredicted || !Overlaps(seg.startUT, seg.endUT, fromUT, toUT))
                return;
            signals.AnyData = true;
            signals.Space = true;
            if (!string.IsNullOrEmpty(seg.bodyName)
                && !string.Equals(seg.bodyName, bodyName, StringComparison.Ordinal))
                signals.OtherBody = true;
        }

        private static void ReadSectionRest(
            TrackSection section, string bodyName, double fromUT, double toUT, ref RestSignals signals)
        {
            if (!Overlaps(section.startUT, section.endUT, fromUT, toUT))
                return;
            signals.AnyData = true;
            if (section.referenceFrame == ReferenceFrame.OrbitalCheckpoint
                || section.environment == SegmentEnvironment.ExoBallistic
                || section.environment == SegmentEnvironment.ExoPropulsive)
                signals.Space = true;
            if (IsSurfaceEnvironment(section.environment))
                signals.Surface = true;
            if (section.checkpoints == null)
                return;
            for (int i = 0; i < section.checkpoints.Count; i++)
                ReadSegmentRest(section.checkpoints[i], bodyName, fromUT, toUT, ref signals);
        }

        // ---------------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------------

        private static bool IsSurfaceEnvironment(SegmentEnvironment env)
        {
            return env == SegmentEnvironment.SurfaceMobile || env == SegmentEnvironment.SurfaceStationary;
        }

        private static bool Overlaps(double aStart, double aEnd, double bStart, double bEnd)
        {
            return aEnd > bStart && aStart < bEnd;
        }

        private static bool IsFinite(double v)
        {
            return !double.IsNaN(v) && !double.IsInfinity(v);
        }

        // A lookup that throws (no live game) is no answer; NaN is "unknown", left to the caller.
        private static bool TryLookup(Func<string, double> lookup, string bodyName, out double value)
        {
            value = double.NaN;
            if (lookup == null)
                return true;
            try
            {
                value = lookup(bodyName);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ---------------------------------------------------------------------
        // Log line
        // ---------------------------------------------------------------------

        /// <summary>
        /// The build's one line: <c>Docked stays: id=... spanStartUT=... spanEndUT=...
        /// stays=N told=T cannotTell=C</c> then, for at most <see cref="MaxLoggedStays"/>
        /// stays, a bracketed field list, then <c>more=K</c> when some were left out. Every
        /// number is InvariantCulture.
        /// </summary>
        internal static string FormatLogLine(string routeId, double spanStartUT, double spanEndUT,
            List<RouteDockedStay> stays)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            int count = stays != null ? stays.Count : 0;
            int told = 0;
            for (int i = 0; i < count; i++)
            {
                if (stays[i].IsTold)
                    told++;
            }
            var sb = new StringBuilder();
            sb.Append("Docked stays: id=").Append(routeId ?? "<none>")
                .Append(" spanStartUT=").Append(spanStartUT.ToString("R", ic))
                .Append(" spanEndUT=").Append(spanEndUT.ToString("R", ic))
                .Append(" stays=").Append(count.ToString(ic))
                .Append(" told=").Append(told.ToString(ic))
                .Append(" cannotTell=").Append((count - told).ToString(ic));
            int shown = Math.Min(count, MaxLoggedStays);
            for (int i = 0; i < shown; i++)
                AppendStay(sb, stays[i], ic);
            if (count > shown)
                sb.Append(" more=").Append((count - shown).ToString(ic));
            return sb.ToString();
        }

        private static void AppendStay(StringBuilder sb, RouteDockedStay s, CultureInfo ic)
        {
            sb.Append(" [stop=").Append(s.StopIndex.ToString(ic))
                .Append(" window=").Append(s.WindowId ?? "<none>")
                .Append(" dock=").Append(FormatNumber(s.DockUT, ic))
                .Append(" undock=").Append(FormatNumber(s.UndockUT, ic))
                .Append(" stay=").Append(FormatNumber(s.StaySeconds, ic))
                .Append(" at=").Append(s.Landed ? "landed" : "orbit")
                .Append(" body=").Append(string.IsNullOrEmpty(s.BodyName) ? "<none>" : s.BodyName)
                .Append(" period=").Append(FormatNumber(s.OrbitPeriodSeconds, ic))
                .Append(FormatOnRails(s, ic))
                .Append(" cargo=").Append(s.CargoMoved ? "yes" : "no")
                .Append(" rest=").Append(RestToken(s.Rest))
                .Append(" lands=").Append(s.RestLands ? "yes" : "no")
                .Append(s.FliesOn ? " before=" + s.Before.ToString().ToLowerInvariant() : "")
                .Append(" row=").Append(s.Row ?? RowNone)
                .Append(" kept=").Append(s.IsTold ? FormatNumber(s.KeptSeconds, ic) : "cannot-tell:" + s.Reason)
                .Append(FormatNext(s.NextStation, ic))
                .Append(']');
        }

        // " next=<pid>@<dock>" or " next=cannot-tell:<reason>", only for a stay the run flies on to
        // another station from.
        private static string FormatNext(RouteDockedNext next, CultureInfo ic)
        {
            return next == null ? ""
                : " next=" + (next.IsTold
                    ? next.StationPid.ToString(ic) + "@" + FormatNumber(next.DockUT, ic)
                        + (next.MoreStopsAfter ? " " + LaterStopsNotTimed : "")
                    : "cannot-tell:" + next.Reason);
        }

        // " onRails=<start>..<end> lap=<s>", only for a stay that has such a stretch.
        private static string FormatOnRails(RouteDockedStay s, CultureInfo ic)
        {
            return double.IsNaN(s.OnRailsStartUT)
                ? ""
                : " onRails=" + FormatNumber(s.OnRailsStartUT, ic) + ".." + FormatNumber(s.OnRailsEndUT, ic)
                    + " lap=" + FormatNumber(s.OnRailsLapSeconds, ic);
        }

        internal static string RestToken(RouteDockedStayRest rest)
        {
            switch (rest)
            {
                case RouteDockedStayRest.Ground: return "ground";
                case RouteDockedStayRest.Orbit: return "orbit";
                case RouteDockedStayRest.MeetsOrbitStop: return "meets-orbit-stop";
                case RouteDockedStayRest.LeavesBody: return "leaves-body";
                default: return "unknown";
            }
        }

        private static string FormatNumber(double v, CultureInfo ic)
        {
            return IsFinite(v) ? v.ToString("0.###", ic) : "-";
        }
    }
}
