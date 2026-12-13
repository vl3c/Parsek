using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The sub-windows of one scene's <see cref="ParsekUI"/>: built once, in one fixed
    /// order, from inside the ParsekUI constructor (through its build callback, at the point
    /// where the constructor used to build them itself), and held here with their concrete
    /// types. ParsekUI reaches each one through the interface in
    /// <c>ParsekUIWindowContracts.cs</c> that lists what ParsekUI calls on it; everything
    /// that needs the concrete window (a sibling window, the automation seam, a test) asks
    /// this set for it by name.
    /// </summary>
    internal sealed class ParsekWindowSet : IParsekUIWindows
    {
        private readonly RecordingsTableUI recordingsTableUI;
        private readonly MissionsWindowUI missionsUI;
        private readonly SpawnControlUI spawnControlUI;
        private readonly TimelineWindowUI timelineUI;
        private readonly KerbalsWindowUI kerbalsUI;
        private readonly TestRunnerUI testRunnerUI;
        private readonly SettingsWindowUI settingsUI;
        private readonly LogisticsWindowUI logisticsUI;
        // One reusable log-table instance, retargeted per mission (the Mission Log).
        private readonly StructureListWindowUI structureListUI;
        // A second instance of the same window, opened from a supply route's Log button
        // (its own id, rect, lock and open state).
        private readonly StructureListWindowUI routeHistoryUI;
        // The Mission Profile, opened from a mission's Profile button (one instance,
        // retargeted per mission, beside an open Log).
        private readonly MissionProfileWindowUI missionProfileUI;
        // The Route Trim window: a route's trim form or a candidate's create form. Built
        // with the Logistics window's create path and cache dirtying as delegates, so it
        // names neither the Logistics window nor its caches.
        private readonly RouteTrimWindowUI routeTrimUI;

        private ParsekWindowSet(ParsekUI ui)
        {
            recordingsTableUI = new RecordingsTableUI(ui);
            missionsUI = new MissionsWindowUI(ui);
            spawnControlUI = new SpawnControlUI(ui);
            timelineUI = new TimelineWindowUI(ui);
            kerbalsUI = new KerbalsWindowUI(ui);
            testRunnerUI = new TestRunnerUI(ui);
            settingsUI = new SettingsWindowUI(ui);
            logisticsUI = new LogisticsWindowUI(ui);
            structureListUI = new StructureListWindowUI(ui);
            routeHistoryUI = new StructureListWindowUI(ui, routeHistory: true);
            missionProfileUI = new MissionProfileWindowUI(ui, StructureListWindowUI.BuildProfileRequest);
            routeTrimUI = new RouteTrimWindowUI(ui, logisticsUI.CreateRouteFromTrimWindow, logisticsUI.OnRouteTrimmed);
        }

        /// <summary>The FLIGHT scene's ParsekUI with its windows.</summary>
        internal static ParsekUI BuildUI(ParsekFlight flight)
        {
            return new ParsekUI(flight, ui => new ParsekWindowSet(ui));
        }

        /// <summary>A ParsekUI for a scene without a flight host (the Space Center).</summary>
        internal static ParsekUI BuildUI(UIMode mode)
        {
            return new ParsekUI(mode, ui => new ParsekWindowSet(ui));
        }

        /// <summary>
        /// The window set of <paramref name="ui"/>, or null for a null ui. Every ParsekUI is
        /// built through <see cref="BuildUI(UIMode)"/> or <see cref="BuildUI(ParsekFlight)"/>,
        /// so a ui whose windows are not this type is a wiring defect: logged at Warn, and
        /// null, as the old accessors were before construction.
        /// </summary>
        internal static ParsekWindowSet Of(ParsekUI ui)
        {
            if (ui == null)
                return null;
            ParsekWindowSet set = ui.Windows as ParsekWindowSet;
            if (set == null)
                ParsekLog.Warn("UI", "ParsekWindowSet.Of: the ParsekUI was not built with a ParsekWindowSet");
            return set;
        }

        internal RecordingsTableUI GetRecordingsTableUI() => recordingsTableUI;
        // The Missions view is drawn as a tab inside the Recordings window
        // (RecordingsTableUI dispatches to it); it is not a standalone window.
        internal MissionsWindowUI GetMissionsUI() => missionsUI;
        internal SpawnControlUI GetSpawnControlUI() => spawnControlUI;
        internal TimelineWindowUI GetTimelineUI() => timelineUI;
        internal KerbalsWindowUI GetKerbalsUI() => kerbalsUI;
        internal TestRunnerUI GetTestRunnerUI() => testRunnerUI;
        internal SettingsWindowUI GetSettingsWindowUI() => settingsUI;
        internal LogisticsWindowUI GetLogisticsUI() => logisticsUI;
        internal StructureListWindowUI GetStructureListUI() => structureListUI;
        internal StructureListWindowUI GetRouteHistoryUI() => routeHistoryUI;
        internal MissionProfileWindowUI GetMissionProfileUI() => missionProfileUI;
        internal RouteTrimWindowUI GetRouteTrimUI() => routeTrimUI;

        private List<EscClosableWindow> escClosable;

        /// <summary>
        /// Every sub-window and picker the Esc key can close, each closed the way its own
        /// Close (or Cancel) button closes it. The main window is not here: ParsekUI adds
        /// it, because its id and its close belong to the scene host.
        /// </summary>
        IList<EscClosableWindow> IParsekUIWindows.EscClosableSubWindows
        {
            get
            {
                if (escClosable == null)
                    escClosable = BuildEscClosableSubWindows();
                return escClosable;
            }
        }

        private List<EscClosableWindow> BuildEscClosableSubWindows()
        {
            return new List<EscClosableWindow>
            {
                new EscClosableWindow("recordings",
                    () => RecordingsTableUI.WindowIdKey.GetHashCode(),
                    () => recordingsTableUI.IsOpen,
                    () =>
                    {
                        // The window's Close button: hide it.
                        recordingsTableUI.IsOpen = false;
                        recordingsTableUI.ReleaseInputLock();
                    }),
                new EscClosableWindow("timeline",
                    () => TimelineWindowUI.WindowIdKey.GetHashCode(),
                    () => timelineUI.IsOpen,
                    () => { timelineUI.IsOpen = false; timelineUI.ReleaseInputLock(); }),
                new EscClosableWindow("kerbals",
                    () => KerbalsWindowUI.WindowIdKey.GetHashCode(),
                    () => kerbalsUI.IsOpen,
                    () => { kerbalsUI.IsOpen = false; kerbalsUI.ReleaseInputLock(); }),
                new EscClosableWindow("logistics",
                    () => LogisticsWindowUI.WindowIdKey.GetHashCode(),
                    () => logisticsUI.IsOpen,
                    () => { logisticsUI.IsOpen = false; logisticsUI.ReleaseInputLock(); }),
                new EscClosableWindow("link-picker",
                    () => LogisticsWindowUI.LinkPickerWindowIdKey.GetHashCode(),
                    () => logisticsUI.IsOpen && logisticsUI.IsLinkPickerOpen,
                    () => logisticsUI.CloseLinkPicker("escape"),
                    parentName: "logistics"),
                new EscClosableWindow("mission-log",
                    () => StructureListWindowUI.WindowIdKey.GetHashCode(),
                    () => structureListUI.IsOpen,
                    () => { structureListUI.IsOpen = false; structureListUI.ReleaseInputLock(); }),
                new EscClosableWindow("route-history",
                    () => StructureListWindowUI.RouteHistoryWindowIdKey.GetHashCode(),
                    () => routeHistoryUI.IsOpen,
                    () => { routeHistoryUI.IsOpen = false; routeHistoryUI.ReleaseInputLock(); }),
                new EscClosableWindow("profile",
                    () => MissionProfileWindowUI.WindowIdKey.GetHashCode(),
                    () => missionProfileUI.IsOpen,
                    () => { missionProfileUI.IsOpen = false; missionProfileUI.ReleaseInputLock(); }),
                new EscClosableWindow("route-trim",
                    () => RouteTrimWindowUI.WindowIdKey.GetHashCode(),
                    () => routeTrimUI.IsOpen,
                    () => routeTrimUI.Press(RouteTrimPress.Cancel, out _)),
                new EscClosableWindow("settings",
                    () => SettingsWindowUI.WindowIdKey.GetHashCode(),
                    () => settingsUI.IsOpen,
                    () => { settingsUI.IsOpen = false; settingsUI.ReleaseInputLock(); }),
                new EscClosableWindow("spawn-control",
                    () => SpawnControlUI.WindowIdKey.GetHashCode(),
                    () => spawnControlUI.IsOpen,
                    () => { spawnControlUI.IsOpen = false; spawnControlUI.ReleaseInputLock(); }),
                new EscClosableWindow("test-runner",
                    () => TestRunnerUI.WindowIdKey.GetHashCode(),
                    () => testRunnerUI.IsOpen,
                    () => { testRunnerUI.IsOpen = false; testRunnerUI.ReleaseInputLock(); }),
            };
        }

        IRecordingsTableWindow IParsekUIWindows.RecordingsTable => recordingsTableUI;
        ISpawnControlWindow IParsekUIWindows.SpawnControl => spawnControlUI;
        ITimelineWindow IParsekUIWindows.Timeline => timelineUI;
        IKerbalsWindow IParsekUIWindows.Kerbals => kerbalsUI;
        ITestRunnerWindow IParsekUIWindows.TestRunner => testRunnerUI;
        ISettingsWindow IParsekUIWindows.Settings => settingsUI;
        ILogisticsWindow IParsekUIWindows.Logistics => logisticsUI;
        IStructureLogWindow IParsekUIWindows.StructureList => structureListUI;
        IStructureLogWindow IParsekUIWindows.RouteHistory => routeHistoryUI;
        IMissionProfileWindow IParsekUIWindows.MissionProfile => missionProfileUI;
        IRouteTrimWindow IParsekUIWindows.RouteTrim => routeTrimUI;
    }
}
