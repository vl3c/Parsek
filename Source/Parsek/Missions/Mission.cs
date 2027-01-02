using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // A Mission is a saved, named selection over one mission tree (layer 5 of
    // docs/dev/design-mission-abstractions.md). Multiple Missions may target the same
    // tree with different selections. The selection is stored as the set of EXCLUDED
    // composition-interval keys (ExcludedIntervalKeys below) plus the included cross-tree
    // dock links; empty sets mean "everything included" (the default Mission).
    internal sealed class Mission
    {
        public string Id;
        public string TreeId;
        public string Name;

        // The flight the loop and the selection below are for, where that is a flight saved as several
        // missions and not this mission's tree alone: the joined id (JoinedFlight). Set by a change made
        // on that flight's one row (MissionFlight.BeforeSettingChange), cleared when the loop is off and
        // the selection whole. Null = TreeId; saved sparse as "flightTreeId". Read it through
        // MissionFlight.FlownTreeId, which falls back to TreeId when the join no longer holds.
        public string FlightTreeId;
        // Interval-level start/end trim selection: the
        // set of EXCLUDED composition-interval keys (a MissionCompositionNode.HeadLegId). Dropping
        // a vessel's leading interval start-trims it (e.g. show the pod only after the decouple,
        // not the launch); dropping a peeled branch's interval drops that branch. Empty = nothing
        // trimmed. Consumed by MissionIntervalSelection to derive per-vessel render windows.
        // M-MIS-8: when a foreign dock link is included (IncludedForeignDockLinkIds), this set
        // also holds excluded FOREIGN partner-journey interval keys - the keys are
        // recording-GUID-rooted, hence globally unique across trees, so one set serves both
        // sides of the seam.
        public readonly HashSet<string> ExcludedIntervalKeys = new HashSet<string>();

        // M-MIS-8 (design: docs/dev/design-mission-crosstree-dock.md): the set of INCLUDED
        // cross-tree foreign dock links - each id is the claiming Dock/Board BranchPoint's GUID
        // in the FOREIGN (controller's) tree whose TargetVesselPersistentId matches a vessel of
        // this mission's tree. Including a link pulls the derived PARTNER JOURNEY (the docked
        // stretch + the partner's post-undock offshoot in the foreign tree) into this mission's
        // selection and loop unit. Everything about the link beyond its id is DERIVED live via
        // PID + launch-guid matching (MissionCrossTreeDock, walker parity). Default OFF (empty);
        // the codec writes the key only when non-empty so pre-existing missions round-trip
        // byte-identically.
        public readonly HashSet<string> IncludedForeignDockLinkIds = new HashSet<string>();

        // Mission-level loop configuration. Multiple Missions may loop concurrently, but at
        // most one per recording tree: MissionStore.SetLoopEnabled clears only looping
        // siblings that share this Mission's TreeId (same-tree variants share trunk legs, so
        // their committed indices overlap; different trees are disjoint and loop together).
        // LoopIntervalSeconds is the launch-to-launch period in seconds; the default is the
        // same "untouched" sentinel the per-recording codec uses. Unlike the per-recording
        // codec (which drops the unit), the Mission persists its display unit explicitly so
        // it reads back as set.
        public bool LoopPlayback;
        public double LoopIntervalSeconds = LoopTiming.UntouchedLoopIntervalSentinel;
        public LoopTimeUnit LoopTimeUnit = LoopTimeUnit.Sec;

        // The UT the loop was last enabled at (NaN = unset). The span clock phases relative
        // to this anchor (elapsed = currentUT - LoopAnchorUT) so re-enabling the loop restarts
        // playback from the recording's start instead of resuming mid-mission.
        public double LoopAnchorUT = double.NaN;

        // The UT today's launch timing counts from. MissionStore.SetLoopEnabled stamps the switch-on; a
        // running loop without it, from a save older than the key, gets the clock of the load that first
        // reads it, and a rewind before it takes it back to the clock (MissionStore.RestampLoopsAheadOfClock).
        // Later than LoopAnchorUT means the loop ran before: the run under way then is finished as it was
        // started (MissionLoopUnitBuilder.HandOver). NaN = unset, today's timing from the start; saved sparse
        // as "loopTrueWindowsFromUT". A route's backing mission takes it from its route, never saved.
        public double LoopTrueWindowsFromUT = double.NaN;

        // The UT from which on the timing rules that came with 1.0.7 hold for this loop: whole laps before a landing are left
        // out (MissionLoopUnitBuilder.FirstPassLanding), docked time in orbit is (TurnedStationsLaunch), and a big burn far from
        // any planet is flown (Reaim.TourKeptBurn); an interval nobody set flies one ship at a time, and the flight's own ships
        // are no stations (LaunchSettings), and the limits that are speeds grow with the home planet (Reaim.SpeedLimits). One date for all of them, stamped and moved as the one above. Later than LoopAnchorUT means the loop ran before: what is under way
        // then is finished by the timing of 1.0.6 (UnitTiming.AsOf106). NaN = unset, the rules hold from the start; saved
        // sparse as "loopRules107FromUT". A route's backing mission has the route's date (Route.LoopRules107FromUT), where NaN
        // means that they do not hold yet (LaunchSettings.TurnsPastMoons).
        public double LoopRules107FromUT = double.NaN;

        // A route's backing mission only, never saved: the clock its delivery cursors were counted on when
        // it was saved, where the save says. It names the clock a run under way was started with.
        internal double EarlierCadenceSeconds = double.NaN;
        internal double EarlierPhaseAnchorUT = double.NaN;
        internal bool HasEarlierClock => !double.IsNaN(EarlierCadenceSeconds) && !double.IsNaN(EarlierPhaseAnchorUT);

        // A route's backing mission only, never saved (Route.ShipsFromUT): the UT from which the further ships of
        // a flight between planets leave, for a route that counts the launches of all its ships; the earlier
        // clock above is then the whole flight's. NaN on every other mission.
        internal double RouteShipsFromUT = double.NaN;

        // True on a supply route's backing mission (RouteBackingMission.BuildMission; never saved):
        // the route plans its own docked time (DockedStayCuts), so the loop-unit build plans none.
        public bool IsRouteOwned;

        // The docked time on the ground the loop of a player's mission leaves out, as the last
        // loop-unit build planned it (MissionLoopUnitBuilder.ResolveStayCuts). A cache only: checked
        // against its inputs at every build, never saved, copied or shown.
        internal MissionStayCutPlan StayCutPlan;

        // Route-owned backing missions only (RouteBackingMission.BuildMission; never saved,
        // never in MissionStore): recording id -> part persistentIds the loop ghost of that
        // recording hides. A multi-stop route's docked stretch at a middle stop draws only
        // the transporter, not the station it docked to. Null = hide nothing.
        public Dictionary<string, HashSet<uint>> RouteHiddenPartPidsByRecordingId;

        // Route-owned backing missions only (never saved): recordings the loop does not hold
        // although their vessel's window covers them. A station the ship docks at twice keeps one
        // vessel line over both docked stretches, and its own leg between them is not drawn
        // (RouteBackingMission.ComputeIntermediateStopRender). Null = none.
        public HashSet<string> RouteHiddenRecordingIds;

        // Route-owned backing missions only (never saved): the stations the route knows from its
        // cargo (RouteBackingMission.KnownTripFor). The loop-unit build takes its stations from the
        // trip it reads from the recording and from this one only when that cannot be read
        // (TripTiming.Deciding); the identity a station is followed by is this one's. Null = the
        // route meets no orbital station.
        public MissionTrip KnownTrip;

        // Route-owned backing missions only (never saved): the base of the route's station ladder
        // chain (docs/dev/plans/plan-route-destination-lock.md 4.6 item 4), copied from the route
        // or, on the first ladder build of a route that has none, derived from its cursors
        // (RouteLadderChain.ResolveForBuild), and the launch the route announced after it, which
        // seeds the schedule's commitment when no build of this session published one (after a
        // load). RouteLadderBaseDeferred: the route's cursors need a base that cannot be derived
        // yet (no usable UT), so the build keeps the unit off the ladder until it can.
        // RouteCarriesLaunchChain: these fields are filled in; false on every player's mission.
        public bool RouteCarriesLaunchChain;
        public StationLadderBase RouteLadderBase;
        public StationCommittedLaunch RouteLadderNext;
        public bool RouteLadderNextSet;
        public bool RouteLadderBaseDeferred;
        // The game UT the route's backing mission was made at (each tick makes it anew); NaN
        // without a usable one. The ladder build re-derives no launch before it.
        public double RouteLadderBuildUT = double.NaN;

        // Route-owned backing missions only (never saved): the route launches from the ground and
        // docks at one orbiting station, so its launches are counted from the chain base above when
        // they follow the station's passes (MissionLoopUnitBuilder.TimeByStationOverhead).
        public bool RouteLaunchesFromGround;

        // Route-owned backing missions only (RouteBackingMission.BuildMission; never saved):
        // the route's span floor (Route.SpanStartFloorUT), the UT a mining-site start's loop
        // begins at inside a recording. MissionLoopUnitBuilder clips every member window to
        // start at or after it and drops a member that ends before it. -1 = no floor; a
        // player mission never sets it.
        public double SpanStartFloorUT = -1.0;

        // Route-owned backing missions only (never saved): the docked time a supply route's loop
        // leaves out, sorted by start (Logistics/RouteStayCuts, plan-route-instant-docks.md). The
        // loop-unit build puts them on a flat unit or into every launch of a relaunch schedule and
        // refuses them on any other (MissionLoopUnitBuilder.RefuseRouteStayCuts). Null = the loop plays every second.
        // RouteBackingMission.BuildMission sets it while the route runs the cut run
        // (Route.RunLengthSeconds).
        public IReadOnlyList<GhostPlaybackLogic.LoopCut> DockedStayCuts;

        // How many of DockedStayCuts, from the first on, lie before the run leaves the ground
        // (RouteStayCutPlan.LeadCuts): the loop starts that much later. Never saved; 0 = none.
        public int DockedStayLeadCuts;

        // Route-owned backing missions only (never saved): the run goes back to its start station
        // after the destination (Logistics/RouteStayCuts), so every launch picks how long it stays
        // docked and how many laps it coasts back. RouteLadderStay is the docked wait whose laps
        // may change; unset when it holds no whole one.
        public bool RouteGoesBack;
        public StationLadderStay RouteLadderStay;

        // Route-owned backing missions only (never saved): the recorded dock at the station the run flies
        // on to. Every launch waits docked at the destination (RouteLadderStay) until that station lines
        // up (Logistics/RouteStayCuts, only while StationLadder.NextStationWaitsEnabled). NaN = the run
        // flies on as recorded.
        public double RouteNextDockUT = double.NaN;

        // The run comes down after its last station: it flies on as recorded unless that landing waits for its place.
        public bool RouteLandsAfterNext;

        // Set anew on every selection of the drawn missions, never saved: this mission's ship did not
        // leave at its last launch, so the scenes leave its loop unit out of the set they publish
        // (MissionLoopUnitBuilder.ResolveLiveUnits). Nothing Build reads: the unit stays built and
        // BuildSignature must not carry it, or every held launch would rebuild all units twice.
        internal bool WaitsForLaunch;

        /// <summary>The launches that stayed home by their <see cref="LaunchTimings.WindowUT"/> (null = none), and that of
        /// the launch from which on every one does (NaN = none): what a flight with several ships under way reads instead of
        /// <see cref="WaitsForLaunch"/>, ship by ship. Set and lost with it.</summary>
        internal List<double> HeldLaunchUTs;
        internal double HeldFromUT = double.NaN;

        /// <summary>Every launch that stayed home and whose ship would still be drawn had it left, by its
        /// <see cref="LaunchTimings.WindowUT"/>, oldest first (null = none): what keeps an older launch of the route
        /// from being drawn. Set with <see cref="WaitsForLaunch"/>.</summary>
        internal List<double> LaunchesAtHome;

        /// <summary>Whether the ship of the launch known by <paramref name="windowUT"/> stayed home, give or take
        /// <paramref name="toleranceSeconds"/>.</summary>
        internal bool StayedHome(double windowUT, double toleranceSeconds)
        {
            if (windowUT >= HeldFromUT - toleranceSeconds)
                return true;
            for (int i = 0; HeldLaunchUTs != null && i < HeldLaunchUTs.Count; i++)
                if (Math.Abs(HeldLaunchUTs[i] - windowUT) <= toleranceSeconds)
                    return true;
            return false;
        }

        // Collapsed = the Missions tab draws only this mission's two-line bar (title, values,
        // summary, buttons) and hides the rows below it (vessel, interval detail, chapter and
        // Docked partner rows). Missions-tab view state only: it does not change looping or ghost
        // playback. Saved as "collapsed".
        public bool Collapsed;

        // The interval-key schema generation written with every mission ("selectionSchemaGeneration"):
        // dock/board sub-intervals key as "<parentKey>@dockM" and are selected independently.
        // A newer value is warned once per load (MissionStore.Load) and read best effort: a
        // mission is presentation state over its tree.
        internal const int CurrentSelectionSchemaGeneration = 1;

        // Values and child nodes of the MISSION node this build does not know (a newer build's
        // keys), written back verbatim after the known keys so an older build's save loses none.
        public readonly List<KeyValuePair<string, string>> UnknownValues = new List<KeyValuePair<string, string>>();
        public readonly List<ConfigNode> UnknownNodes = new List<ConfigNode>();

        // A selectionSchemaGeneration above CurrentSelectionSchemaGeneration as loaded, written back
        // instead of the current one so the newer build still reads its own keys under its rules.
        public int? NewerSelectionSchemaGeneration;

        internal static readonly HashSet<string> KnownKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "id", "treeId", "flightTreeId", "name", "loopPlayback", "loopIntervalSeconds", "loopTimeUnit", "loopAnchorUT",
            "loopTrueWindowsFromUT", "loopRules107FromUT",
            "collapsed", "selectionSchemaGeneration", "excludedInterval", "foreignDockLink",
            // Retired 2026-11-06 (todo GUI-D6): the coarse per-through-line exclusion nothing ever
            // wrote. Listed so an old save's value is consumed and dropped on the next save rather
            // than preserved verbatim as an unknown key; nothing reads it.
            "excludedHead",
        };

        public Mission() { }

        public Mission(string id, string treeId, string name)
        {
            Id = id;
            TreeId = treeId;
            Name = name;
        }

        // Duplicates the definition (same tree + selection), not any recording data: a faithful
        // copy including LoopPlayback. Never inserted into MissionStore (a tree keeps one
        // mission); used for transient probes that must not touch the store's mission
        // (RealSaveMissionFinder's loop-unit probes).
        public Mission Clone(string newId)
        {
            var copy = new Mission(newId, TreeId, (Name ?? "Mission") + " copy");
            foreach (string k in ExcludedIntervalKeys)
                copy.ExcludedIntervalKeys.Add(k);
            foreach (string l in IncludedForeignDockLinkIds)
                copy.IncludedForeignDockLinkIds.Add(l);
            copy.FlightTreeId = FlightTreeId;
            copy.LoopPlayback = LoopPlayback;
            copy.LoopIntervalSeconds = LoopIntervalSeconds;
            copy.LoopTimeUnit = LoopTimeUnit;
            copy.LoopAnchorUT = LoopAnchorUT;
            copy.LoopTrueWindowsFromUT = LoopTrueWindowsFromUT;
            copy.LoopRules107FromUT = LoopRules107FromUT;
            copy.EarlierCadenceSeconds = EarlierCadenceSeconds;
            copy.EarlierPhaseAnchorUT = EarlierPhaseAnchorUT;
            copy.Collapsed = Collapsed;
            return copy;
        }

        /// <summary>For one unit build of a further ship of a tour (<see cref="ForShip"/>): the launches of all its ships and which
        /// one this is. Empty on every other mission. Never stored.</summary>
        internal (Reaim.TourLaunches Flight, int Ship) FurtherShipOf;

        /// <summary>What the launches of this flight are counted by since an earlier build
        /// (<see cref="StationLaunchCommitment.WindowsOf"/>), set anew at every build. Never stored with the mission.</summary>
        internal Reaim.KeptWindows KeptWindows;

        /// <summary>The launches of the loop as 1.0.6 flew it, while a build waits for them, and the date it needs them up to: known,
        /// they change the signature the loop is built again by. Never stored.</summary>
        internal (MissionRelaunchSchedule Launches, double UntilUT) AwaitsRunOf106;

        /// <summary>The same for the launches a ship of a loaded save left by.</summary>
        internal (MissionRelaunchSchedule Launches, double UntilUT) AwaitsSavedRun;

        /// <summary>This mission over the rows of its ship <paramref name="ship"/>
        /// (<see cref="PlaybackRows"/>), for one unit build: the same flight, looked up in
        /// <paramref name="trees"/>, clock and selection. Never stored.</summary>
        internal Mission ForShip(int ship, IReadOnlyList<RecordingTree> trees = null)
        {
            Mission of = Clone(ShipRowId.Of(Id, ship));
            of.Name = Name;
            of.KeptWindows = KeptWindows;
            // The rows of a further ship have ids no supersede row names: the flight is settled here.
            of.TreeId = MissionFlight.FlownTreeId(this, trees);
            of.FlightTreeId = null;
            CopyRouteFieldsForShip(of, ship);
            of.ExcludedIntervalKeys.Clear();
            foreach (string key in ExcludedIntervalKeys)
            {
                // An interval key starts with the id of its recording.
                int end = key == null ? -1 : key.IndexOfAny(IntervalKeyMarks);
                of.ExcludedIntervalKeys.Add(end < 0
                    ? ShipRowId.Of(key, ship) : ShipRowId.Of(key.Substring(0, end), ship) + key.Substring(end));
            }
            return of;
        }

        private void CopyRouteFieldsForShip(Mission of, int ship)
        {
            of.IsRouteOwned = IsRouteOwned;
            of.RouteShipsFromUT = RouteShipsFromUT;
            if (RouteHiddenPartPidsByRecordingId != null)
            {
                of.RouteHiddenPartPidsByRecordingId = new Dictionary<string, HashSet<uint>>();
                foreach (var hidden in RouteHiddenPartPidsByRecordingId)
                    of.RouteHiddenPartPidsByRecordingId[ShipRowId.Of(hidden.Key, ship)] = hidden.Value;
            }
            if (RouteHiddenRecordingIds != null)
            {
                of.RouteHiddenRecordingIds = new HashSet<string>();
                foreach (string id in RouteHiddenRecordingIds)
                    of.RouteHiddenRecordingIds.Add(ShipRowId.Of(id, ship));
            }
            of.KnownTrip = KnownTrip;
            of.RouteCarriesLaunchChain = RouteCarriesLaunchChain;
            of.RouteLadderBase = RouteLadderBase;
            of.RouteLadderNext = RouteLadderNext;
            of.RouteLadderNextSet = RouteLadderNextSet;
            of.RouteLadderBaseDeferred = RouteLadderBaseDeferred;
            of.RouteLadderBuildUT = RouteLadderBuildUT;
            of.RouteLaunchesFromGround = RouteLaunchesFromGround;
            of.SpanStartFloorUT = SpanStartFloorUT;
            of.DockedStayCuts = DockedStayCuts;
            of.DockedStayLeadCuts = DockedStayLeadCuts;
            of.RouteGoesBack = RouteGoesBack;
            of.RouteLadderStay = RouteLadderStay;
            of.RouteNextDockUT = RouteNextDockUT;
            of.RouteLandsAfterNext = RouteLandsAfterNext;
        }

        private static readonly char[] IntervalKeyMarks = { '/', '@' };

        public void Save(ConfigNode node)
        {
            node.AddValue("id", Id ?? "");
            node.AddValue("treeId", TreeId ?? "");
            if (!string.IsNullOrEmpty(FlightTreeId))
                node.AddValue("flightTreeId", FlightTreeId);
            node.AddValue("name", Name ?? "");
            node.AddValue("loopPlayback", LoopPlayback);
            node.AddValue("loopIntervalSeconds",
                LoopIntervalSeconds.ToString("R", CultureInfo.InvariantCulture));
            node.AddValue("loopTimeUnit", LoopTimeUnit.ToString());
            node.AddValue("loopAnchorUT",
                LoopAnchorUT.ToString("R", CultureInfo.InvariantCulture));
            if (!double.IsNaN(LoopTrueWindowsFromUT))
                node.AddValue("loopTrueWindowsFromUT",
                    LoopTrueWindowsFromUT.ToString("R", CultureInfo.InvariantCulture));
            if (!double.IsNaN(LoopRules107FromUT))
                node.AddValue("loopRules107FromUT",
                    LoopRules107FromUT.ToString("R", CultureInfo.InvariantCulture));
            node.AddValue("collapsed", Collapsed);
            node.AddValue("selectionSchemaGeneration",
                (NewerSelectionSchemaGeneration ?? CurrentSelectionSchemaGeneration).ToString(CultureInfo.InvariantCulture));
            foreach (string k in ExcludedIntervalKeys)
                node.AddValue("excludedInterval", k ?? "");
            // M-MIS-8: SPARSE - written only when a link is included, so every pre-existing
            // (link-free) mission's save output is byte-identical to pre-feature builds.
            // Sorted: HashSet enumeration order is nondeterministic, and an unsorted write
            // would churn the save bytes of a LINKED mission across sessions with no logical
            // change.
            if (IncludedForeignDockLinkIds.Count > 0)
            {
                var links = new List<string>(IncludedForeignDockLinkIds);
                links.Sort(StringComparer.Ordinal);
                for (int i = 0; i < links.Count; i++)
                    if (!string.IsNullOrEmpty(links[i]))
                        node.AddValue("foreignDockLink", links[i]);
            }
            for (int i = 0; i < UnknownValues.Count; i++)
                node.AddValue(UnknownValues[i].Key, UnknownValues[i].Value);
            for (int i = 0; i < UnknownNodes.Count; i++)
                node.AddNode(UnknownNodes[i].CreateCopy());
        }

        public static Mission Load(ConfigNode node)
        {
            var m = new Mission
            {
                Id = node.GetValue("id"),
                TreeId = node.GetValue("treeId") ?? "",
                Name = Recording.ResolveLocalizedName(node.GetValue("name") ?? "")
            };
            string flight = node.GetValue("flightTreeId");
            m.FlightTreeId = string.IsNullOrEmpty(flight) ? null : flight;
            if (string.IsNullOrEmpty(m.Id))
                m.Id = Guid.NewGuid().ToString("N");

            // Loop fields: parse each with a safe fallback that keeps the field default
            // when the value is missing or malformed (older saves, hand edits).
            if (bool.TryParse(node.GetValue("loopPlayback"), out bool loopPlayback))
                m.LoopPlayback = loopPlayback;
            if (double.TryParse(node.GetValue("loopIntervalSeconds"),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out double loopInterval))
                m.LoopIntervalSeconds = loopInterval;
            if (Enum.TryParse(node.GetValue("loopTimeUnit"), out LoopTimeUnit loopUnit))
                m.LoopTimeUnit = loopUnit;
            // Keep the NaN (unset) default when the value is missing or malformed.
            if (double.TryParse(node.GetValue("loopAnchorUT"),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out double loopAnchor))
                m.LoopAnchorUT = loopAnchor;
            if (double.TryParse(node.GetValue("loopTrueWindowsFromUT"),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out double trueWindowsFrom))
                m.LoopTrueWindowsFromUT = trueWindowsFrom;
            if (double.TryParse(node.GetValue("loopRules107FromUT"),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out double rules107From))
                m.LoopRules107FromUT = rules107From;
            if (bool.TryParse(node.GetValue("collapsed"), out bool collapsed))
                m.Collapsed = collapsed;

            string[] intervals = node.GetValues("excludedInterval");
            for (int i = 0; i < intervals.Length; i++)
                if (!string.IsNullOrEmpty(intervals[i]))
                    m.ExcludedIntervalKeys.Add(intervals[i]);
            string[] foreignLinks = node.GetValues("foreignDockLink");
            for (int i = 0; i < foreignLinks.Length; i++)
                if (!string.IsNullOrEmpty(foreignLinks[i]))
                    m.IncludedForeignDockLinkIds.Add(foreignLinks[i]);
            int? selectionGeneration = SaveFormat.ParseStored(node.GetValue("selectionSchemaGeneration"));
            if (SaveFormat.MissionSelection.Classify(selectionGeneration) == SaveFormatClass.Newer)
                m.NewerSelectionSchemaGeneration = selectionGeneration;
            for (int i = 0; i < node.values.Count; i++)
            {
                ConfigNode.Value v = node.values[i];
                if (!KnownKeys.Contains(v.name))
                    m.UnknownValues.Add(new KeyValuePair<string, string>(v.name, v.value));
            }
            for (int i = 0; i < node.nodes.Count; i++)
                m.UnknownNodes.Add(node.nodes[i].CreateCopy());
            return m;
        }
    }
}
