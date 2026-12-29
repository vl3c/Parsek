using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The two-phase LoadGame completion outcome (F2). Distinguishes the success
    /// (a settled FLIGHT scene with a game loaded), the two terminal FAILURES a
    /// bad load can produce, and the still-in-progress case.
    /// </summary>
    /// <remarks>
    /// Pure decision + payload helpers for the two-phase <c>LoadGame</c> boot verb
    /// (P5.7). The Unity side realises the <c>.sfs</c> into a KSP <c>Game</c> via
    /// <c>GamePersistence.LoadGame</c> and hands the primitive shape of that result here:
    /// a null / incompatible game or an out-of-range active-vessel index cannot be
    /// focused, so the verb fails with <c>load-failed</c> rather than sending
    /// <c>FlightDriver.StartAndFocusVessel</c> a bad index (design edge case 27). Kept
    /// pure so the focusability decision + completion payload are xUnit-covered without
    /// a live KSP <c>Game</c>.
    /// </remarks>
    internal enum LoadCompletionDecision
    {
        /// <summary>The load has not settled yet: keep polling.</summary>
        StillWaiting,

        /// <summary>Settled FLIGHT scene with a game loaded: terminal OK.</summary>
        CompleteOk,

        /// <summary>The completion budget expired without a settled flight: terminal
        /// ERROR (msg=load-timeout). A never-settling load must not ride the harness
        /// run budget.</summary>
        LoadTimeout,

        /// <summary>The scene settled back at MAINMENU with no flight (a failed load,
        /// e.g. an NRE in FlightDriver.Start on an incompatible save): terminal ERROR
        /// (msg=load-failed-returned-to-menu).</summary>
        LoadFailedMenu,

        /// <summary>The FLIGHT route's scene has settled with a game loaded, but Parsek's
        /// onFlightReady has not run for this load yet, or the active vessel is still
        /// packed: keep polling, and count the wait (LOADGAME-COMPLETES-BEFORE-ONFLIGHTREADY).
        /// </summary>
        AwaitingFlightReady,

        /// <summary>The FLIGHT scene arrived but did not become flight-ready and unpacked
        /// within <see cref="TestCommandLoadGame.FlightReadyWaitMaxSeconds"/> (or the LoadGame
        /// budget ran out first): terminal ERROR (msg=load-flight-ready-timeout). Distinct
        /// from <see cref="LoadTimeout"/> because the scene DID arrive.</summary>
        FlightReadyTimeout,
    }

    /// <summary>
    /// Where a loaded game boots (the ledger-lane no-vessel extension). A
    /// FOCUSABLE game flies (<c>FlightDriver.StartAndFocusVessel</c>); a VALID
    /// game with no focusable vessel (a vessel-less clean-slate career, or
    /// <c>activeVessel = -1</c> with only parked vessels) resumes to SPACECENTER
    /// exactly like the stock Load menu; anything else is <c>load-failed</c>.
    /// The first live L-track run (2026-07-23) proved every career fixture is
    /// NECESSARILY vessel-less, so the old focusable-or-fail contract blocked
    /// the entire ledger lane.
    ///
    /// <para>R12 added <see cref="TrackingStation"/>: the boot channel is the only
    /// route into TRACKSTATION (nothing in Parsek ever entered that scene
    /// programmatically), and 7 in-game categories / 25 <c>Scene =
    /// GameScenes.TRACKSTATION</c> declarations were stranded behind its absence.
    /// The route is caller-REQUESTED (<c>scene=trackstation</c>), never derived:
    /// no property of a save says "this one wants the tracking station".</para>
    /// </summary>
    internal enum LoadRoute
    {
        /// <summary>Focusable active vessel: boot to FLIGHT (the original contract).</summary>
        Focusable,

        /// <summary>Valid game, no focusable vessel (or <c>scene=spacecenter</c>):
        /// resume to SPACECENTER.</summary>
        NoVesselSpaceCenter,

        /// <summary>Explicitly requested <c>scene=trackstation</c>: boot to TRACKSTATION
        /// through the same <c>Game.Start</c> -> <c>HighLogic.LoadScene</c> path the
        /// SPACECENTER route takes (R12).</summary>
        TrackingStation,

        /// <summary>Null / incompatible / no flight state: terminal ERROR load-failed.</summary>
        Failed,
    }

    /// <summary>
    /// The optional <c>scene=</c> boot-route override on <c>LoadGame</c> (R12).
    /// ABSENT is the pre-R12 contract verbatim: the SAVE's shape derives the route
    /// (focusable -> FLIGHT, otherwise SPACECENTER). A present value makes the route
    /// caller-chosen instead, which is the only way to reach TRACKSTATION at all.
    /// </summary>
    internal enum RequestedBootScene
    {
        /// <summary>No <c>scene=</c> arg: derive the route from the save (pre-R12 behavior).</summary>
        Unspecified,

        /// <summary><c>scene=spacecenter</c>: force the SPACECENTER resume even when the
        /// save carries a focusable vessel.</summary>
        SpaceCenter,

        /// <summary><c>scene=trackstation</c>: boot to TRACKSTATION regardless of vessels.</summary>
        TrackingStation,
    }

    /// <summary>The optional <c>allowLiveRecorder=</c> opt-in on <c>LoadGame</c>: which
    /// running-recorder state the load means to abandon.</summary>
    internal enum LiveRecorderOptIn
    {
        /// <summary>No arg: a running recorder refuses the load.</summary>
        None,

        /// <summary><c>refly</c>: a quickload during a live re-fly.</summary>
        ReFly,

        /// <summary><c>quickload</c>: the player's F9 during an ordinary recording.</summary>
        Quickload,
    }

    internal static class TestCommandLoadGame
    {
        /// <summary>Reject reason for a <c>scene</c> arg that is not one of the two
        /// accepted wire values.</summary>
        internal const string SceneArgInvalidReason = "scene-arg-invalid";

        /// <summary><c>allowLiveRecorder=refly</c> (RF-3/A1): <see cref="LiveRecorderOptIn.ReFly"/>.</summary>
        internal const string AllowLiveRecorderReFlyValue = "refly";

        /// <summary><c>allowLiveRecorder=quickload</c>: <see cref="LiveRecorderOptIn.Quickload"/>.</summary>
        internal const string AllowLiveRecorderQuickloadValue = "quickload";

        /// <summary>Reject reason for an <c>allowLiveRecorder=quickload</c> without
        /// <c>playerLoad=true</c>: only the player's own load abandons a running recording.</summary>
        internal const string AllowLiveRecorderNeedsPlayerLoadReason =
            "allow-live-recorder-needs-player-load";

        /// <summary>Reject reason for an <c>allowLiveRecorder</c> arg that is not one of the two
        /// accepted wire values.</summary>
        internal const string AllowLiveRecorderArgInvalidReason = "allow-live-recorder-arg-invalid";

        /// <summary>
        /// Parses the optional <c>allowLiveRecorder=</c> arg (RF-3/A1). FAIL-CLOSED and
        /// case-sensitive, exactly like <see cref="TryParseRequestedScene"/>: the ONLY
        /// accepted value is the literal <c>refly</c>; ABSENT is the pre-RF-3 contract
        /// verbatim, and an EMPTY value is a typo rather than an omission.
        ///
        /// <para>Returns false (invalid) rather than silently defaulting, because a
        /// silently-ignored opt-in would leave the caller believing it asked for the
        /// live-recorder load while the dispatcher refused <c>recording-active</c> - the
        /// same fail-open shape the <c>scene=</c> parse is strict against, arrived at from
        /// the opposite direction (there a wrong scene boots; here the asked-for load never
        /// happens and the refusal names a state the caller deliberately created).</para>
        ///
        /// <para>The out-param is a <c>bool</c> rather than the three-valued enum
        /// <see cref="TryParseRequestedScene"/> returns, because the accepted set has exactly
        /// one member. The harness mirror anticipates a second value carrying its own state
        /// term (<c>hlib.LOADGAME_ALLOW_LIVE_RECORDER_VALUES</c>); the day one arrives this
        /// becomes an enum and the single call site in
        /// <c>TestCommandDispatcher.DecideDispatch</c> moves with it.</para>
        ///
        /// <para>PARSING IS NOT PERMISSION. A parsed <c>refly</c> only makes the opt-in
        /// AVAILABLE; <c>TestCommandDispatcher.DecideDispatch</c> additionally requires a
        /// live re-fly session marker before it lets the load past the
        /// <c>recording-active</c> guard, so the guard is unchanged for every caller that
        /// is not mid-re-fly.</para>
        /// </summary>
        /// <summary>The optional <c>focusPid=</c> arg (vessel names, 2026-10-12): fly the save's
        /// vessel with this persistentId instead of the save's <c>activeVesselIdx</c>. Stock's
        /// Tracking Station Fly button is a persistent save plus
        /// <c>FlightDriver.StartAndFocusVessel(save, index of the selected vessel)</c>, and a save
        /// written outside FLIGHT always stores <c>activeVessel = 0</c>
        /// (<c>FlightState(Game)</c> reads <c>FlightGlobals.ready</c>, false off-flight), so a
        /// TS round trip cannot otherwise fly the vessel it renamed.</summary>
        internal const string FocusPidKey = "focusPid";

        /// <summary>Reject reason for a <c>focusPid=</c> that is not a positive decimal uint.</summary>
        internal const string FocusPidArgInvalidReason = "focus-pid-arg-invalid";

        /// <summary>Reject reason for a <c>focusPid=</c> beside a <c>scene=</c> (that route
        /// flies nothing).</summary>
        internal const string FocusPidSceneConflictReason = "focus-pid-scene-conflict";

        /// <summary>Reject reason for a <c>focusPid=</c> no proto vessel of the save carries.</summary>
        internal const string FocusPidNotFoundReason = "focus-pid-not-found";

        /// <summary>Reject reason for a <c>focusPid=</c> two proto vessels of the save carry
        /// (persistentIds are craft-baked; refusing beats flying the first one).</summary>
        internal const string FocusPidAmbiguousReason = "focus-pid-ambiguous";

        /// <summary>Parses the optional <c>focusPid=</c> (Recover's grammar: invariant decimal
        /// uint, nonzero). Absent is <paramref name="hasFocus"/> false; an empty value is a typo
        /// and invalid, like the other LoadGame args. Returns false when invalid.</summary>
        internal static bool TryParseFocusPid(string raw, out uint pid, out bool hasFocus)
        {
            pid = 0;
            hasFocus = false;
            if (raw == null) return true;
            if (!uint.TryParse(raw, System.Globalization.NumberStyles.None,
                    CultureInfo.InvariantCulture, out uint parsed) || parsed == 0)
                return false;
            pid = parsed;
            hasFocus = true;
            return true;
        }

        /// <summary>The proto-vessel index carrying <paramref name="pid"/>: the index when
        /// exactly one does, -1 when none (<paramref name="matches"/> 0) or several.</summary>
        internal static int ResolveFocusIndex(IList<uint> protoPids, uint pid, out int matches)
        {
            matches = 0;
            int index = -1;
            if (protoPids == null) return -1;
            for (int i = 0; i < protoPids.Count; i++)
            {
                if (protoPids[i] != pid) continue;
                matches++;
                if (index < 0) index = i;
            }
            return matches == 1 ? index : -1;
        }

        /// <summary>The focus refusal, in gate order, or null to proceed.</summary>
        internal static string DecideFocus(bool hasFocus, RequestedBootScene requestedScene, int matches)
        {
            if (!hasFocus) return null;
            if (requestedScene != RequestedBootScene.Unspecified) return FocusPidSceneConflictReason;
            if (matches == 0) return FocusPidNotFoundReason;
            if (matches > 1) return FocusPidAmbiguousReason;
            return null;
        }

        internal static bool TryParseAllowLiveRecorder(string raw, out LiveRecorderOptIn optIn)
        {
            optIn = LiveRecorderOptIn.None;
            if (raw == null)
                return true;
            if (raw == AllowLiveRecorderReFlyValue)
            {
                optIn = LiveRecorderOptIn.ReFly;
                return true;
            }
            if (raw == AllowLiveRecorderQuickloadValue)
            {
                optIn = LiveRecorderOptIn.Quickload;
                return true;
            }
            return false;
        }

        /// <summary>The refusal of a <c>quickload</c> opt-in on a load that is not the player's
        /// (<see cref="AllowLiveRecorderNeedsPlayerLoadReason"/>), or null to proceed.</summary>
        internal static string DecideLiveRecorderOptIn(LiveRecorderOptIn optIn, bool playerLoad) =>
            optIn == LiveRecorderOptIn.Quickload && !playerLoad
                ? AllowLiveRecorderNeedsPlayerLoadReason
                : null;

        /// <summary>Whether the opt-in admits a load over a running recorder. Each value names the
        /// state it excuses, so neither admits the other's: <c>refly</c> only while a re-fly
        /// session marker is live, <c>quickload</c> only while none is.</summary>
        internal static bool AdmitsLiveRecorder(LiveRecorderOptIn optIn, bool reFlyMarkerLive) =>
            optIn == LiveRecorderOptIn.ReFly ? reFlyMarkerLive
                : optIn == LiveRecorderOptIn.Quickload && !reFlyMarkerLive;

        /// <summary>The optional <c>playerLoad=</c> arg (design-load-restores-the-save.md 4.1):
        /// the load is the PLAYER's load of a save file (F9, the pause-menu Load, the main-menu
        /// Load), so the verb fires <c>GameEvents.onGameStatePostLoad</c> with the loaded game's
        /// node after <c>GamePersistence.LoadGame</c> succeeds and before the scene request, the
        /// point stock's <c>QuickSaveLoad</c> fires it. <c>GamePersistence.LoadGame</c> fires
        /// nothing, so without the arg the verb stays a fixture load (stage, pick a scene, focus a
        /// vessel) with its old semantics.</summary>
        internal const string PlayerLoadKey = "playerLoad";

        /// <summary>The ONE accepted <c>playerLoad=</c> wire value.</summary>
        internal const string PlayerLoadTrueValue = "true";

        /// <summary>Reject reason for a <c>playerLoad=</c> that is not the one accepted value.</summary>
        internal const string PlayerLoadArgInvalidReason = "player-load-arg-invalid";

        /// <summary>
        /// Parses the optional <c>playerLoad=</c> arg. FAIL-CLOSED and case-sensitive like
        /// <see cref="TryParseAllowLiveRecorder"/>: ABSENT is the fixture load, the lowercase
        /// literal <c>true</c> is the player load, and anything else (an EMPTY value,
        /// <c>True</c>, <c>false</c>, <c>1</c>) is invalid. A silently ignored opt-in would fly
        /// the old in-session load while the spec believes it pressed F9, and a lane whose
        /// subject is the load's classification would then read the wrong path. <c>false</c> is
        /// not a spelling: omit the arg.
        /// </summary>
        internal static bool TryParsePlayerLoad(string raw, out bool playerLoad)
        {
            playerLoad = false;
            if (raw == null)
                return true;
            if (raw == PlayerLoadTrueValue)
            {
                playerLoad = true;
                return true;
            }
            return false;
        }

        /// <summary>The optional <c>backupFault=</c> arg (todo PRE-PARSEK-BACKUP-HOLD): arms a
        /// one-shot fault in the pre-Parsek backup before the load, so the next backup attempt
        /// fails the way a full disk does and the save enters the backup hold. Automation-only;
        /// nothing in a player build arms it.</summary>
        internal const string BackupFaultKey = "backupFault";

        /// <summary>The ONE accepted <c>backupFault=</c> wire value.</summary>
        internal const string BackupFaultFailValue = "fail";

        /// <summary>Reject reason for a <c>backupFault=</c> that is not the one accepted value.</summary>
        internal const string BackupFaultArgInvalidReason = "backup-fault-arg-invalid";

        /// <summary>
        /// Parses the optional <c>backupFault=</c> arg, fail-closed and case-sensitive like
        /// <see cref="TryParsePlayerLoad"/>: ABSENT arms nothing, the lowercase literal
        /// <c>fail</c> arms the fault, and anything else (empty, <c>Fail</c>, <c>true</c>) is
        /// invalid, so a misspelled opt-in can never fly a normal backup while the spec
        /// believes it forced a failure.
        /// </summary>
        internal static bool TryParseBackupFault(string raw, out bool armFault)
        {
            armFault = false;
            if (raw == null)
                return true;
            if (raw == BackupFaultFailValue)
            {
                armFault = true;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Reject reason for a <c>unscoredConfirm=</c> that <see cref="TestCommandRaceSetup.TryParseUnscoredConfirm"/>
        /// does not read: the answer to a race save's warning that its flights will not score. Only the
        /// Space Center and Tracking Station routes ask it; the FLIGHT route does not go through
        /// <c>Game.Start</c>, like stock's own quickload.
        /// </summary>
        internal const string UnscoredConfirmArgInvalidReason = "unscored-confirm-arg-invalid";

        /// <summary>Reject reason for a main-menu load of a save that a crashed rewatch left and that
        /// is not put back yet (design-mission-rewatch.md 6.4): the player's own Load is refused too.</summary>
        internal const string RewatchPutBackWaitingReason = "rewatch-put-back-waiting";

        /// <summary>The optional <c>loadFault=</c> arg (todo COLD-LOAD-FAULT-SAVES-EMPTY-CAREER):
        /// arms a one-shot fault that makes the next <c>ParsekScenario.OnLoad</c> throw as it
        /// enters the named Cold-load phase, so the load-fault hold can be driven live.
        /// Automation-only: the arm is refused unless <c>PARSEK_TEST_COMMANDS=1</c> armed the
        /// seam.</summary>
        internal const string LoadFaultKey = "loadFault";

        /// <summary>
        /// The accepted <c>loadFault=</c> values: the Cold-only OnLoad phases that load a
        /// save-scoped store (each is assigned once, in <c>OnLoadFlowCold</c>, before the last
        /// store loaded), so the fault always lands where the hold must arm.
        /// </summary>
        internal static readonly string[] LoadFaultPhases =
        {
            "vessel-names", "recording-trees", "missions", "milestones", "ledger-load", "routes",
        };

        /// <summary>Reject reason for a <c>loadFault=</c> that is not one of <see cref="LoadFaultPhases"/>.</summary>
        internal const string LoadFaultArgInvalidReason = "load-fault-arg-invalid";

        /// <summary>
        /// Reject reason for a <c>loadFault=</c> on a load that does not start at the main menu:
        /// only a load from the main menu is Cold, and only a Cold load reaches the phases.
        /// </summary>
        internal const string LoadFaultNotFromMainMenuReason = "load-fault-not-from-main-menu";

        /// <summary>
        /// Parses the optional <c>loadFault=</c> arg, fail-closed and case-sensitive like
        /// <see cref="TryParseBackupFault"/>: ABSENT arms nothing, a value in
        /// <see cref="LoadFaultPhases"/> arms that phase, and anything else (empty, another
        /// phase, a different case) is invalid.
        /// </summary>
        internal static bool TryParseLoadFault(string raw, out string phase)
        {
            phase = null;
            if (raw == null)
                return true;
            for (int i = 0; i < LoadFaultPhases.Length; i++)
            {
                if (string.Equals(raw, LoadFaultPhases[i], System.StringComparison.Ordinal))
                {
                    phase = LoadFaultPhases[i];
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Pure: the refusal for a parsed <c>loadFault=</c> in <paramref name="scene"/>, or null
        /// when it may arm (no fault asked, or the load starts at the main menu).
        /// </summary>
        internal static string DecideLoadFaultScene(string phase, TestCommandScene scene)
        {
            if (phase == null)
                return null;
            return scene == TestCommandScene.MainMenu ? null : LoadFaultNotFromMainMenuReason;
        }

        /// <summary>
        /// Parses the optional <c>scene=</c> arg (R12). FAIL-CLOSED and case-sensitive,
        /// exactly like <c>RunTests</c>' <c>isolated=</c>: the value reaches the wire
        /// PERCENT-ENCODED by <c>run.py::encode_value</c> and is decoded before it gets
        /// here, so the comparison sees exactly what the spec wrote - a trailing space
        /// survives the round trip and fails closed. A lenient parse would silently
        /// accept a spelling the harness-side validator rejects, and
        /// a mis-spelled scene would boot the DEFAULT route while the spec believes it
        /// asked for another one - the B10-shaped fail-open (a silently-wrong-scene boot
        /// reads green through an all-skipped batch). An ABSENT arg is the pre-R12
        /// derived route; an EMPTY value is a typo, not an omission, so it is rejected.
        ///
        /// <para><c>flight</c> is deliberately NOT an accepted value. A forced FLIGHT
        /// boot is not expressible: the focusable route needs an in-range
        /// <c>activeVesselIdx</c> that only the save can supply, so <c>scene=flight</c>
        /// on a vessel-less save could only mean "fail", which <c>load-failed</c> already
        /// says. It also inherits known-gate 6 (the FLIGHT route deliberately does NOT run
        /// <c>UpdateScenarioModules</c>), a documented product asymmetry that must not be
        /// widened as a side effect of adding a scene argument.</para>
        /// </summary>
        internal static bool TryParseRequestedScene(string raw, out RequestedBootScene scene)
        {
            scene = RequestedBootScene.Unspecified;
            if (raw == null)
                return true;
            if (raw == "spacecenter")
            {
                scene = RequestedBootScene.SpaceCenter;
                return true;
            }
            if (raw == "trackstation")
            {
                scene = RequestedBootScene.TrackingStation;
                return true;
            }
            return false;
        }
        /// <summary>
        /// True when the loaded game can be focused: it exists, is version-COMPATIBLE
        /// (<c>Game.compatible</c>, the gate v0.5.4 <c>TestingTools.LoadSave</c> applied), has
        /// a flight state with a proto-vessel list, and its active-vessel index is in range.
        /// An incompatible game (a save from a mismatched KSP / mod version) must fail with
        /// <c>load-failed</c> rather than being flown into a broken scene.
        /// </summary>
        internal static bool IsLoadedGameFocusable(
            bool gamePresent, bool compatible, bool flightStatePresent, bool protoVesselsPresent,
            int activeVesselIdx, int protoVesselCount)
        {
            if (!gamePresent || !compatible || !flightStatePresent || !protoVesselsPresent)
                return false;
            return activeVesselIdx >= 0 && activeVesselIdx < protoVesselCount;
        }

        /// <summary>
        /// Route the loaded game: FLIGHT when focusable, SPACECENTER when the game
        /// is valid (present + compatible + flight state) but carries no focusable
        /// vessel, load-failed otherwise. The proto-vessel LIST being null is
        /// tolerated on the no-vessel route (KSP normalizes it at scene start);
        /// game/compatibility/flight-state absence is never tolerated.
        ///
        /// <para>R12 PRECEDENCE, in order: (1) game VALIDITY gates every route - a null /
        /// incompatible / flight-state-less game is <see cref="LoadRoute.Failed"/> no
        /// matter what scene the caller asked for, because a requested scene cannot
        /// rescue a save that did not parse; (2) an explicit
        /// <paramref name="requestedScene"/> then chooses the route outright; (3) only
        /// with no request does the SAVE's shape decide, verbatim as before R12. So
        /// <c>scene=spacecenter</c> forces the SPACECENTER resume even when the save
        /// carries a focusable vessel, and <c>scene=trackstation</c> boots to TRACKSTATION
        /// regardless of vessels.</para>
        ///
        /// <para><see cref="RequestedBootScene"/> is a THREE-valued enum with no invalid
        /// member: an unparseable <c>scene=</c> arg is REJECTED by the executor before the
        /// save is ever read (a bad ARG must not present as a bad SAVE), so this decision
        /// only ever sees the three legal values.</para>
        /// </summary>
        internal static LoadRoute DecideLoadRoute(
            bool gamePresent, bool compatible, bool flightStatePresent, bool protoVesselsPresent,
            int activeVesselIdx, int protoVesselCount,
            RequestedBootScene requestedScene = RequestedBootScene.Unspecified)
        {
            // (1) Validity first: identical to the pre-R12 predicate, just hoisted.
            // IsLoadedGameFocusable already requires all three of these, so hoisting
            // them cannot change the Unspecified outcome.
            if (!gamePresent || !compatible || !flightStatePresent)
                return LoadRoute.Failed;

            // (2) An explicit request wins over the derived route.
            if (requestedScene == RequestedBootScene.TrackingStation)
                return LoadRoute.TrackingStation;
            if (requestedScene == RequestedBootScene.SpaceCenter)
                return LoadRoute.NoVesselSpaceCenter;

            // (3) No request: the save's shape decides (pre-R12 contract).
            if (IsLoadedGameFocusable(gamePresent, compatible, flightStatePresent,
                                      protoVesselsPresent, activeVesselIdx, protoVesselCount))
                return LoadRoute.Focusable;
            return LoadRoute.NoVesselSpaceCenter;
        }

        /// <summary>
        /// The scene a given route must SETTLE in for its two-phase completion to read
        /// OK. Pairs with <see cref="DecideLoadCompletion"/>'s <c>expectedScene</c> so the
        /// route decision and the completion decision cannot drift apart: teaching a new
        /// route where it lands is one edit here, not two.
        ///
        /// <para><see cref="LoadRoute.Failed"/> never reaches two-phase (it is a
        /// single-phase terminal ERROR before any scene change), so its value is
        /// unreachable; FLIGHT is returned as the inert default rather than throwing,
        /// because a decision helper that throws inside a completion poll would convert a
        /// diagnosable failure into an exception terminal.</para>
        /// </summary>
        internal static TestCommandScene ExpectedSceneFor(LoadRoute route)
        {
            switch (route)
            {
                case LoadRoute.NoVesselSpaceCenter: return TestCommandScene.SpaceCenter;
                case LoadRoute.TrackingStation: return TestCommandScene.TrackingStation;
                default: return TestCommandScene.Flight;
            }
        }

        /// <summary>
        /// Decide the two-phase LoadGame completion (F2). The addon polls this only at
        /// SETTLED scenes (the pump gates off during LOADING / scene transition / settle).
        /// Stock requests the scene synchronously when the load is initiated, so the first
        /// settled observation is the destination scene. A mod may hold the request back and
        /// keep the old scene open meanwhile (Seamless), so nothing is read off the scene
        /// before <paramref name="sceneChangeSeen"/>. After it a MAINMENU observation is a
        /// reliable "the load bounced back to the menu" signal with no grace period needed.
        /// It defaults to true only for the callers whose expected scene is never the one they
        /// leave; a caller that can start at the main menu or reload its own scene passes it.
        ///
        /// Order: a settled EXPECTED scene with a game loaded is the success; a settle-back to
        /// MAINMENU is the fast failure (checked before the budget so it does not have to wait
        /// out the whole load budget); the budget expiry is the catch-all for a load that
        /// never settles anywhere. Any other settled scene keeps waiting until one of those
        /// three fires. Kept pure so every cell is xUnit-covered without a live KSP scene.
        /// </summary>
        /// <remarks>
        /// <paramref name="expectedScene"/> is the route's landing scene (R12; it
        /// replaced the pre-R12 two-valued <c>bool expectSpaceCenter</c> when the
        /// TRACKSTATION route made the destination three-valued). Supply it from
        /// <see cref="ExpectedSceneFor"/>. A settle-back to MAINMENU and the budget
        /// expiry keep their meanings on EVERY route; only the success scene moves.
        /// The default keeps FLIGHT, so every pre-R12 four-argument call site reads
        /// unchanged.
        ///
        /// <para>THE FLIGHT ROUTE ALSO WAITS FOR FLIGHT READINESS
        /// (LOADGAME-COMPLETES-BEFORE-ONFLIGHTREADY). A settled FLIGHT scene with a game is
        /// reached before stock fires <c>onFlightReady</c> and before the active vessel
        /// unpacks (about 1 s later), so a load that answered there handed the next step a
        /// scene whose <c>ParsekFlight.ResetFlightReadyState</c> had not run yet (EVA-6) and
        /// whose vessel was still on rails (CI-1 started recording on rails). The FLIGHT
        /// route therefore completes only when <paramref name="flightReadyObserved"/> (the
        /// NEW scene's ParsekFlight saw its event; <see cref="IsFlightReadyForThisLoad"/>)
        /// and <paramref name="activeVesselUnpacked"/> both hold; until then it answers
        /// <see cref="LoadCompletionDecision.AwaitingFlightReady"/>, and once
        /// <paramref name="flightReadyWaitSeconds"/> (wall seconds since the scene arrived)
        /// reaches <see cref="FlightReadyWaitMaxSeconds"/>, or the load budget runs out, it is
        /// <see cref="LoadCompletionDecision.FlightReadyTimeout"/>, never a silent OK. The
        /// SPACECENTER and TRACKSTATION routes ignore both inputs. The readiness defaults are
        /// true so the two other completions that reuse this decision
        /// (<c>ExitToSpaceCenter</c>, <c>LaunchFromEditor</c>) read unchanged; the LoadGame
        /// completion passes all three.</para>
        /// </remarks>
        internal static LoadCompletionDecision DecideLoadCompletion(
            double elapsedSeconds, TestCommandScene currentScene, bool currentGameNonNull,
            double budgetSeconds, TestCommandScene expectedScene = TestCommandScene.Flight,
            bool flightReadyObserved = true, bool activeVesselUnpacked = true,
            double flightReadyWaitSeconds = 0.0, bool sceneChangeSeen = true)
        {
            if (!sceneChangeSeen)
                return elapsedSeconds >= budgetSeconds
                    ? LoadCompletionDecision.LoadTimeout
                    : LoadCompletionDecision.StillWaiting;
            if (currentScene == expectedScene && currentGameNonNull)
            {
                if (expectedScene != TestCommandScene.Flight)
                    return LoadCompletionDecision.CompleteOk;
                if (flightReadyObserved && activeVesselUnpacked)
                    return LoadCompletionDecision.CompleteOk;
                if (flightReadyWaitSeconds >= FlightReadyWaitMaxSeconds
                    || elapsedSeconds >= budgetSeconds)
                    return LoadCompletionDecision.FlightReadyTimeout;
                return LoadCompletionDecision.AwaitingFlightReady;
            }
            if (currentScene == TestCommandScene.MainMenu)
                return LoadCompletionDecision.LoadFailedMenu;
            if (elapsedSeconds >= budgetSeconds)
                return LoadCompletionDecision.LoadTimeout;
            return LoadCompletionDecision.StillWaiting;
        }

        /// <summary>The bound on the FLIGHT route's flight-ready + unpack wait, in wall seconds
        /// from the first frame the FLIGHT scene settled with a game loaded. The measured wait
        /// is about 1-1.5 s (onFlightReady about 0.4 s after the settle, the unpack 1.0-1.2 s
        /// after onFlightReady), so 60 s is a hang detector, not a tuning knob.</summary>
        internal const double FlightReadyWaitMaxSeconds = 60.0;

        /// <summary>The ERROR msg of <see cref="LoadCompletionDecision.FlightReadyTimeout"/>.</summary>
        internal const string FlightReadyTimeoutReason = "load-flight-ready-timeout";

        /// <summary>
        /// True when the <c>ParsekFlight</c> instance now in the scene is NOT the one that was
        /// live when the load started, and it has seen its own <c>onFlightReady</c>. The
        /// instance check matters for a FLIGHT -> FLIGHT reload, where the previous scene's
        /// instance had already observed ITS event. Unity instance ids are non-zero for live
        /// objects, so 0 is the "no instance" sentinel on either side.
        /// </summary>
        internal static bool IsFlightReadyForThisLoad(
            int currentFlightInstanceId, int previousFlightInstanceId, bool flightReadyObserved)
        {
            if (currentFlightInstanceId == 0)
                return false;
            if (currentFlightInstanceId == previousFlightInstanceId)
                return false;
            return flightReadyObserved;
        }

        /// <summary>
        /// The flight-ready signal a FLIGHT load waits for. In a game Parsek is inert in (a
        /// mission game, a save under the pre-Parsek backup hold) ParsekFlight destroys itself
        /// before it subscribes, so the seam's own onFlightReady observation since the load
        /// began stands in for it; every other game reads ParsekFlight's.
        /// </summary>
        internal static bool ResolveFlightReady(bool inertGame, bool parsekFlightReady, bool seamObservedFlightReady)
            => inertGame ? seamObservedFlightReady : parsekFlightReady;

        /// <summary>The one Info line a FLIGHT load writes when its completion waited for
        /// flight readiness (frames and wall seconds after the scene settled).</summary>
        internal static string FormatFlightReadyWaitLine(int frames, double seconds, string save, string vesselName)
            => "loadgame flight-ready wait: waited frames=" + frames.ToString(CultureInfo.InvariantCulture)
               + " seconds=" + seconds.ToString("F2", CultureInfo.InvariantCulture)
               + " after the FLIGHT scene settled (onFlightReady observed, active vessel unpacked) save="
               + (save ?? string.Empty) + " vessel='" + (vesselName ?? string.Empty) + "'";

        /// <summary>Terminal completion payload once the new scene settles with a game loaded.</summary>
        internal static List<KeyValuePair<string, string>> BuildCompletePayload(string sceneName, string save)
            => new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("scene", sceneName ?? string.Empty),
                new KeyValuePair<string, string>("save", save ?? string.Empty),
            };
    }
}
