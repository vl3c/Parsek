using System;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using KSP.UI.Screens.Mapview.MapContextMenuOptions;

namespace Parsek.Patches
{
    /// <summary>
    /// Arms a <see cref="StockActionIntentMarker"/> when the player clicks the
    /// "Switch To" item in the map-view context menu on an owned vessel. The marker
    /// authorizes immediate switch-segment start when the same-frame in-FLIGHT
    /// <c>OnVesselSwitchComplete</c> consumes it in Phase C.
    ///
    /// Decompiled MapContextMenuOptions.FocusObject.OnSelect()
    /// (KSP 1.12.5 Assembly-CSharp.dll, load-bearing excerpts):
    /// <code>
    /// protected override void OnSelect() {
    ///   switch (GetMode()) {
    ///     case FocusMode.OwnedVessel:
    ///       if (HighLogic.CurrentGame.Parameters.Flight.CanSwitchVesselsFar) {
    ///         FlightGlobals.SetActiveVessel(vessel);
    ///         MapView.ExitMapView();
    ///       }
    ///       break;
    ///     case FocusMode.UnownedVessel:
    ///       SpaceTracking.GoToAndFocusVessel(vessel);  // out-of-scope: routes to TS
    ///       break;
    ///     case FocusMode.CelestialBody:
    ///       PlanetariumCamera.fetch.SetTarget(...);     // out-of-scope: camera only
    ///       break;
    ///   }
    /// }
    /// </code>
    ///
    /// FlightGlobals.SetActiveVessel(Vessel) fires <c>onVesselSwitching</c> →
    /// <c>v.MakeActive()</c> → <c>onVesselChange</c> synchronously inside the method
    /// body before returning. Parsek's <c>OnVesselSwitchComplete</c> listener
    /// therefore runs *inside* SetActiveVessel — BEFORE this Postfix would run. Arming
    /// in the Postfix is too late; the consume site has already missed it. The
    /// correct shape is Prefix-arms / Postfix-cleans-up-on-refusal, with the Prefix's
    /// IntentId passed through <c>__state</c> so the Postfix only clears a marker it
    /// armed (not a subsequent click's marker).
    ///
    /// Refused early-return paths (decompile of FlightGlobals.setActiveVessel — all
    /// return <c>false</c> without firing onVesselSwitching / onVesselChange): vessel
    /// is null, vessel is already active, <c>ClearToSave()</c> fails for any of six
    /// reasons (not in atmosphere, under acceleration, moving over surface, about to
    /// crash, on a ladder, throttled up), or target's DiscoveryInfo.Level != Owned.
    /// The Postfix clears the marker with reason <c>refused-no-switch</c> in all of
    /// these.
    ///
    /// Unloaded target: setActiveVessel fires <c>onVesselSwitchingToUnloaded</c>,
    /// runs <c>GamePersistence.SaveGame</c> and <c>Game.Updated()</c> (both call
    /// <c>ParsekScenario.OnSave</c>) and then <c>FlightDriver.StartAndFocusVessel</c>,
    /// all before it returns, so anything armed at that point is saved into the
    /// reloaded FLIGHT scene and a Postfix clear comes too late. A Switch-To to an
    /// unloaded vessel must not start a segment, so the arm sites arm NO intent for an
    /// unloaded target (<see cref="ShouldArmIntentForSwitchTarget"/>); the Postfix then
    /// receives an empty intent id and does nothing.
    /// </summary>
    [HarmonyPatch]
    internal static class MapFocusObjectOnSelectPatch
    {
        // FocusObject lives in NAMESPACE KSP.UI.Screens.Mapview.MapContextMenuOptions
        // (a namespace, not a class) and FocusMode is a nested enum inside it.
        // Resolved at type-load via the FocusObject type's nested types. If a future
        // KSP drop renames anything, TargetMethod() returns null and Harmony skips
        // the patch instead of throwing.
        private static readonly Type FocusObjectType = typeof(FocusObject);
        private static readonly Type FocusModeType =
            FocusObjectType.GetNestedType("FocusMode", BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly object FocusModeOwnedVessel =
            FocusModeType != null && Enum.IsDefined(FocusModeType, "OwnedVessel")
                ? Enum.Parse(FocusModeType, "OwnedVessel")
                : null;

        // LOW 12 (PR #876 review): once-protection for TargetMethod miss Warns.
        // Harmony's patch-resolution machinery may call TargetMethod multiple
        // times across patcher passes; without this flag, a real KSP-version
        // mismatch (FocusObject renamed, OnSelect override moved) would spam
        // identical Warns at every retry. The flag is per-AppDomain one-shot
        // and intentionally never resets — same lifetime as
        // ParsekProcess.ProcessSessionId.
        private static bool _missLogged;

        // Harmony invokes TargetMethod() to resolve the target. The explicit
        // MethodInfo lookup (non-public override) sidesteps any attribute-time
        // resolution surprise that could throw if the override is materialized on
        // an unexpected derived class.
        static MethodBase TargetMethod()
        {
            if (FocusObjectType == null)
            {
                if (!_missLogged)
                {
                    ParsekLog.Warn("SwitchIntentPatch",
                        "MapFocusObjectOnSelectPatch: FocusObject type not found; patch will not be applied");
                    _missLogged = true;
                }
                return null;
            }
            MethodInfo method = FocusObjectType.GetMethod(
                "OnSelect",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (method == null)
            {
                if (!_missLogged)
                {
                    ParsekLog.Warn("SwitchIntentPatch",
                        $"MapFocusObjectOnSelectPatch: OnSelect method not found on {FocusObjectType.FullName}; patch will not be applied");
                    _missLogged = true;
                }
                return null;
            }
            return method;
        }

        static bool Prefix(object __instance, out Guid __state)
        {
            __state = default(Guid);
            if (ParsekGameModeGate.CheckInert("MapFocusObjectOnSelectPatch.Prefix")) return true; // S9 game-mode gate

            if (__instance == null)
                return true;

            // Mission Rewatch (design-mission-rewatch.md 2): the click-block paired with
            // RewatchFocusObjectMarkPatch's greyed entry, on the same predicate. No switch, no
            // Tracking Station, no focus off the mission.
            if (__instance is FocusObject focusOption
                && RewatchMapFocusGate.RefusesFocusObject(focusOption, out string rewatchTarget))
            {
                ParsekLog.Info(RewatchDecisions.Tag,
                    $"Map menu Focus refused target={rewatchTarget}: {CameraDroneIdentity.NotWhileRewatchingText}");
                return false;
            }

            // GetMode() — defensive Traverse so we don't crash if the method is
            // renamed in a future KSP drop.
            object modeValue;
            try
            {
                modeValue = Traverse.Create(__instance).Method("GetMode").GetValue();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("SwitchIntentPatch",
                    $"Map Switch-To intent not armed: GetMode() failed: {ex.GetType().Name}: {ex.Message}");
                return true;
            }

            if (FocusModeOwnedVessel == null || modeValue == null || !modeValue.Equals(FocusModeOwnedVessel))
            {
                // UnownedVessel routes to TRACKSTATION (handled by the TS Fly
                // patch); CelestialBody is camera-only. Neither is in scope.
                ParsekLog.Verbose("SwitchIntentPatch",
                    $"Map Switch-To intent not armed: focusMode={(modeValue != null ? modeValue.ToString() : "<null>")} (not OwnedVessel)");
                return true;
            }

            // Defensive Traverse on the private 'vessel' field. If KSP renames
            // the field we log a Warn and bail without arming (instead of arming
            // with PID 0).
            Vessel vessel;
            try
            {
                vessel = Traverse.Create(__instance).Field("vessel").GetValue<Vessel>();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("SwitchIntentPatch",
                    $"Map Switch-To intent not armed: vessel field Traverse failed: {ex.GetType().Name}: {ex.Message}");
                return true;
            }
            if (vessel == null)
            {
                ParsekLog.Warn("SwitchIntentPatch",
                    "Map Switch-To intent not armed: FocusObject.vessel is null (Traverse may have failed)");
                return true;
            }

            return PrepareOwnedVesselSwitch(
                vessel, ReFlySwitchGate.PathMapSwitchTo, "Map Switch-To", out __state);
        }

        /// <summary>
        /// The Switch-To gates that run once the target vessel is known, shared with the stock
        /// alarm dialog's Jump in FLIGHT (<see cref="AlarmJumpSwitchPatch"/>), which switches
        /// through the same <c>FlightGlobals.SetActiveVessel</c>: the Re-Fly switch block, the
        /// pre-switch Merge / Discard dialog (Cases A / B / C) and the intent arm. Returns false
        /// when stock must not run (a refused switch, or a dialog whose buttons now own the
        /// switch). <paramref name="armedIntentId"/> is the intent armed for stock's own switch,
        /// or empty; the caller's Postfix hands it to <see cref="ClearUnconsumedIntent"/>.
        /// <paramref name="stockFarSwitchRule"/> says whether the stock control behind the
        /// switch reads the game's CanSwitchVesselsFar rule; null derives it from the path
        /// (<see cref="StockReadsFarSwitchRule"/>). A replay passes its own: an outside switch
        /// the far-watch token refused replays on the map path but never read the rule.
        /// </summary>
        internal static bool PrepareOwnedVesselSwitch(
            Vessel vessel, string reFlyPath, string label, out Guid armedIntentId,
            bool? stockFarSwitchRule = null)
        {
            armedIntentId = default(Guid);
            if (vessel == null)
                return true;
            bool readsFarSwitchRule = stockFarSwitchRule ?? StockReadsFarSwitchRule(reFlyPath);

            // A far watch runs (design-far-watch.md 8.5, ruled): the drone holds focus, so no
            // gate below may read it as the active vessel. Hand back first; the same gates and
            // switch run once the ship is active again (ReplayOwnedVesselSwitch).
            if (TryDeferSwitchUntilFarWatchEnds(vessel, reFlyPath, label, readsFarSwitchRule))
                return false;

            // Design section 2.12 Rule 3: during a Re-Fly session only the re-flown vessel
            // and its own EVA crew can be flown. The refusal runs before the pre-switch
            // dialog decision, so only a switch between the re-flown vessel and its own crew
            // reaches it during a session (TryAutoResolvePreSwitch then presses no button);
            // skipping OnSelect leaves the map open and the active vessel unchanged.
            if (ReFlySwitchGate.IsRefused(vessel.persistentId, reFlyPath))
                return false;

            // Stock's map Switch To refuses the switch when CanSwitchVesselsFar is off (the
            // OwnedVessel branch is gated on it): do not arm, stock posts its own refusal.
            // The alarm Jump and the console /switch never read the rule (they call
            // SetActiveVessel / ForceSetActiveVessel directly), nor does an outside switch the
            // far-watch token refused and replays, so for them the gates below always run
            // (todo CHEAT-CONSOLE-SWITCH-EDGES).
            if (readsFarSwitchRule)
            {
                bool canSwitchVesselsFar = true;
                try
                {
                    if (HighLogic.CurrentGame != null
                        && HighLogic.CurrentGame.Parameters != null
                        && HighLogic.CurrentGame.Parameters.Flight != null)
                    {
                        canSwitchVesselsFar = HighLogic.CurrentGame.Parameters.Flight.CanSwitchVesselsFar;
                    }
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn("SwitchIntentPatch",
                        $"{label} intent not armed: CanSwitchVesselsFar read failed: {ex.GetType().Name}: {ex.Message}");
                    return true;
                }
                if (!ReplayMaySwitch(true, canSwitchVesselsFar))
                {
                    ParsekLog.Verbose("SwitchIntentPatch",
                        $"{label} intent not armed: CanSwitchVesselsFar=false targetPid={vessel.persistentId}");
                    return true;
                }
            }

            var scenario = ParsekScenario.Instance;
            if (scenario == null)
            {
                ParsekLog.Warn("SwitchIntentPatch",
                    $"{label} intent not armed: ParsekScenario.Instance is null targetPid={vessel.persistentId}");
                return true;
            }

            // The pre-switch Merge / Discard handling (Cases A / B / C), shared with the
            // stock vessel cycle (VesselCycleReFlySwitchPatch).
            if (TryTakePreSwitch(vessel, cycleSwitch: false) != PreSwitchTake.NotTaken)
                return false;

            // A target outside the physics bubble reloads FLIGHT, and stock saves the
            // scenario before that reload, so an armed intent would cross it. Arm none:
            // stock still switches, and no segment starts on the far side.
            if (DeclineArmForUnloadedTarget(vessel.loaded, vessel.persistentId, label))
                return true;

            Guid intentId = Guid.NewGuid();
            var marker = new StockActionIntentMarker
            {
                IntentId = intentId,
                Action = StockActionType.MapSwitchTo,
                TargetVesselPersistentId = vessel.persistentId,
                SourceScene = StockActionSourceScene.Flight,
                CapturedRealtime = ReadRealtimeSinceStartupCore(),
                CapturedUT = Planetarium.fetch != null ? Planetarium.GetUniversalTime() : 0.0,
                ProcessSessionId = ParsekProcess.ProcessSessionId,
            };

            // Prefix-on-Prefix race log: ParsekScenario.ArmStockActionIntent
            // already emits a `stale-intent-superseded` Info log when it overwrites
            // a still-armed marker, but we also tag the SwitchIntentPatch subsystem
            // so a grep of `[SwitchIntentPatch]` catches it.
            var existing = scenario.CurrentStockActionIntent;
            if (existing != null && existing.IntentId != intentId)
            {
                ParsekLog.Info("SwitchIntentPatch",
                    $"{label} intent stale-intent-superseded: prior intentId={existing.IntentId:D} " +
                    $"action={existing.Action} new intentId={intentId:D}");
            }

            scenario.ArmStockActionIntent(marker);
            armedIntentId = intentId;
            ParsekLog.Info("SwitchIntentPatch",
                $"{label} intent armed: intentId={marker.IntentId:D} action={marker.Action} " +
                $"targetPid={marker.TargetVesselPersistentId} sourceScene={marker.SourceScene} " +
                $"capturedUT={marker.CapturedUT.ToString("R", CultureInfo.InvariantCulture)}");
            return true;
        }

        /// <summary>
        /// The far-watch step of <see cref="PrepareOwnedVesselSwitch"/>: true when a far watch
        /// runs and took the switch as "end the watch, then switch" (8.5).
        /// </summary>
        private static bool TryDeferSwitchUntilFarWatchEnds(
            Vessel vessel, string reFlyPath, string label, bool stockFarSwitchRule)
        {
            ParsekFlight flight = ParsekFlight.Instance;
            FarWatchController fw = flight != null ? flight.FarWatch : null;
            bool running = FarWatchRunningForTesting != null
                ? FarWatchRunningForTesting()
                : fw != null && fw.IsRunning;
            if (FarWatchDecisions.DecideOwnedVesselSwitch(running) != FarWatchSwitchRoute.EndWatchThenReplay)
                return false;
            ParsekLog.Info("SwitchIntentPatch",
                $"{label} during a far watch targetPid={vessel.persistentId}: ending the watch first, the switch runs after the hand-back");
            if (fw != null)
                fw.RequestEndThenSwitch(vessel, label,
                    target => ReplayOwnedVesselSwitch(target, reFlyPath, label, stockFarSwitchRule));
            return true;
        }

        /// <summary>Test seam: whether a far watch runs, in place of the live controller.</summary>
        internal static Func<bool> FarWatchRunningForTesting;

        /// <summary>
        /// Pure: whether a replayed switch may switch. Stock's map Switch To refuses an owned
        /// vessel when the game's CanSwitchVesselsFar rule is off (FocusObject.OnSelect posts
        /// #autoLOC_465647 and switches nothing); stock's alarm Jump in FLIGHT has no such check
        /// (AlarmClockMessageDialog.OnJump calls SetActiveVessel directly), and neither has a
        /// switch the drone's token refused, so their replays do not read it.
        /// </summary>
        internal static bool ReplayMaySwitch(bool stockFarSwitchRule, bool canSwitchVesselsFar)
        {
            return canSwitchVesselsFar || !stockFarSwitchRule;
        }

        /// <summary>
        /// Pure: whether the stock control behind a switch path reads the game's
        /// CanSwitchVesselsFar rule. Only the map's Switch To does (FocusObject.OnSelect);
        /// the alarm Jump (AlarmClockMessageDialog.OnJump: SetActiveVessel) and the console
        /// /switch (ConsoleCommands.OnSwitchCommand: ForceSetActiveVessel) switch with the
        /// rule off too, so the Switch-To gates must not stand aside for them on it.
        /// </summary>
        internal static bool StockReadsFarSwitchRule(string reFlyPath)
        {
            return string.Equals(reFlyPath, ReFlySwitchGate.PathMapSwitchTo, StringComparison.Ordinal);
        }

        /// <summary>The game's CanSwitchVesselsFar rule; true when it cannot be read (stock's default).</summary>
        private static bool ReadCanSwitchVesselsFar()
        {
            try
            {
                if (HighLogic.CurrentGame != null
                    && HighLogic.CurrentGame.Parameters != null
                    && HighLogic.CurrentGame.Parameters.Flight != null)
                    return HighLogic.CurrentGame.Parameters.Flight.CanSwitchVesselsFar;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("SwitchIntentPatch",
                    $"replay: CanSwitchVesselsFar read failed: {ex.GetType().Name}: {ex.Message}");
            }
            return true;
        }

        // Kept out of the intent-arming bodies: the Windows .NET test host refuses to compile a
        // method that names a Unity internal call, and the switch-gate tests call those bodies.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float ReadRealtimeSinceStartupCore() => UnityEngine.Time.realtimeSinceStartup;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostStockFarSwitchRefusal()
        {
            ScreenMessages.PostScreenMessage(KSP.Localization.Localizer.Format("#autoLOC_465647"), 5f,
                ScreenMessageStyle.UPPER_CENTER);
        }

        /// <summary>
        /// A switch taken during a far watch, run after the hand-back (8.5): the same gates as the
        /// click (<see cref="PrepareOwnedVesselSwitch"/>: the Re-Fly refusal, the pre-switch
        /// dialog, the intent arm), then stock's own <c>SetActiveVessel</c> when they let it run,
        /// and the unconsumed intent cleared as the stock click's Postfix would.
        /// </summary>
        internal static void ReplayOwnedVesselSwitch(Vessel target, string reFlyPath, string label, bool stockFarSwitchRule)
        {
            Guid intentId;
            bool runStock = PrepareOwnedVesselSwitch(
                target, reFlyPath, label + " (after far watch)", out intentId, stockFarSwitchRule);
            ParsekLog.Info("SwitchIntentPatch",
                $"{label} replayed after the far watch targetPid={(target != null ? target.persistentId : 0u)} runStock={runStock}");
            if (!runStock || target == null)
                return;
            // Stock's own refusal, at the point stock's OnSelect makes it: the rule is read on
            // the replay, after the gates, exactly where the click would have read it.
            if (!ReplayMaySwitch(stockFarSwitchRule, stockFarSwitchRule && ReadCanSwitchVesselsFar()))
            {
                ParsekLog.Info("SwitchIntentPatch",
                    $"{label} replay refused: CanSwitchVesselsFar=false targetPid={target.persistentId} (stock's message)");
                try { PostStockFarSwitchRefusal(); }
                catch (Exception ex)
                {
                    ParsekLog.Warn("SwitchIntentPatch", $"{label} replay: stock's refusal message threw {ex.GetType().Name}");
                }
                ClearUnconsumedIntent(intentId, label);
                return;
            }
            try
            {
                // Stock's OnSelect: on a switch, leave the map and neutralise the controls.
                if (FlightGlobals.SetActiveVessel(target) && reFlyPath == ReFlySwitchGate.PathMapSwitchTo)
                {
                    if (MapView.MapIsEnabled)
                        MapView.ExitMapView();
                    FlightInputHandler.SetNeutralControls();
                }
            }
            catch (Exception ex)
            {
                ParsekLog.Error("SwitchIntentPatch",
                    $"{label} replay: FlightGlobals.SetActiveVessel threw {ex.GetType().Name}: {ex.Message}");
            }
            ClearUnconsumedIntent(intentId, label);
        }

        /// <summary>What <see cref="TryTakePreSwitch"/> did with a switch.</summary>
        internal enum PreSwitchTake
        {
            /// <summary>No pre-switch case applies (or the dialog could not open): the caller
            /// switches its own way.</summary>
            NotTaken = 0,
            /// <summary>The Merge / Discard decision was taken without asking and its handler
            /// ran, which also arms the intent and switches.</summary>
            AutoResolved = 1,
            /// <summary>The Merge / Discard dialog is open; its buttons switch.</summary>
            DialogOpened = 2,
            /// <summary>A vessel cycle press that needs a case while stock is not clear to save:
            /// refused like the map Switch-To, with no commit and no switch.</summary>
            RefusedNotClearToSave = 3,
        }

        /// <summary>
        /// The pre-switch Merge / Discard handling for a switch to <paramref name="vessel"/>
        /// (Case A: an armed switch segment and another target; Case B: a live recording and an
        /// unloaded target; Case C: a live recording and a loaded, separately committed target),
        /// shared by the map Switch-To, the alarm Jump in FLIGHT (both through
        /// <see cref="PrepareOwnedVesselSwitch"/>) and the stock <c>[</c> / <c>]</c> vessel cycle
        /// (<see cref="VesselCycleReFlySwitchPatch"/>). <paramref name="cycleSwitch"/> names the
        /// cycle's own switch call (<c>ForceSetActiveVessel</c>, which skips stock's
        /// <c>ClearToSave</c> refusal for an unpacked target), used by the handlers and the
        /// stock-will-refuse rule. Anything but <see cref="PreSwitchTake.NotTaken"/> means the
        /// caller must not switch.
        /// </summary>
        internal static PreSwitchTake TryTakePreSwitch(Vessel vessel, bool cycleSwitch)
        {
            if (vessel == null)
                return PreSwitchTake.NotTaken;
            var scenario = ParsekScenario.Instance;
            if (scenario == null)
                return PreSwitchTake.NotTaken;

            // A crashed flight waits and the player picks another ship: that flight is settled
            // first (Case D), and with it any switch segment it was flying. A plain vessel cycle
            // press is only a look at the other ship and settles nothing.
            if (!cycleSwitch)
            {
                WaitingFlightSwitchStep step = SettleWaitingFlightBeforeSwitch(vessel);
                if (step == WaitingFlightSwitchStep.Settled)
                    return PreSwitchTake.NotTaken;
                // A crashed switch segment is Case A below, whose Discard ends the segment too.
                if (step == WaitingFlightSwitchStep.AskFirst && scenario.ActiveSwitchSegmentSession == null
                    && TryOpenWaitingFlightDialog(vessel))
                    return PreSwitchTake.DialogOpened;
            }
            else if (CycleOnlyLooks(ParsekFlight.Instance))
            {
                // With a crashed switch segment Case A would save it here, for a look.
                ParsekLog.Info("SwitchIntentPatch",
                    $"vessel cycle press is only a look: targetPid={vessel.persistentId} " +
                    $"tree={PendingTreeSlot.PendingTree?.Id ?? "<none>"} " +
                    $"switchSession={scenario.ActiveSwitchSegmentSession != null} - a crashed flight waits");
                return PreSwitchTake.NotTaken;
            }

            // Rapid-switch interception (post-#876 playtest 2026-05-17):
            // when a SwitchSegmentSession is already armed and the new target
            // is a different vessel, open a pre-switch Merge/Discard dialog
            // BEFORE stock OnSelect runs. This prevents the silent supersede
            // path from orphaning the prior session's tree (Bug A/B) and
            // turning the post-transition deferred dialog into a wrong-tree
            // prompt (Bug C). The Postfix is skipped (Prefix returns false)
            // because the dialog button handlers will arm the new intent and
            // call SetActiveVessel themselves.
            //
            // Case B (no-session unloaded-target, 2026-05-17 follow-up):
            // when no SwitchSegmentSession is armed but an in-flight
            // recording exists AND the target is unloaded, the stock path
            // would silently scene-reload (FLIGHT→FLIGHT transitions skip
            // the SceneExit Esc-to-Space-Center dialog filter). Open the
            // same Merge/Discard dialog so the player makes a deliberate
            // call before the reload, matching the Esc-to-SC UX.
            //
            // Case C (no-session loaded separate-committed target, the
            // in-bubble committed-clone Bounded fix): when no session is
            // armed but an in-flight recording exists AND the loaded target
            // is a SEPARATE previously-committed vessel (a committed tree
            // whose id differs from the live active tree id), the in-bubble
            // consume would run with activeTree still set and skip the
            // committed-clone restore (which requires activeTree == null),
            // wrongly routing the target to standalone / BG-member instead
            // of continuing its committed history. Open the same dialog so
            // the live tree is committed/discarded first; the target then
            // restores through the existing committed-clone Path B.
            //
            // Same-target Switch-To (player double-clicks the active session's
            // own vessel) bypasses the dialog: the consume helper's existing
            // `duplicate-intent-same-target` branch handles it. Re-selecting
            // the vessel you are already flying (its own committed clone) is
            // filtered by targetIsSeparateCommittedVessel below (matched tree
            // id == active tree id -> not separate -> no dialog).
            //
            // Re-entry guard: if a merge/dialog popup is already open (this
            // dialog or any other), defer to the existing one so the player
            // resolves it first.
            var existingSession = scenario.ActiveSwitchSegmentSession;
            var flightForGate = ParsekFlight.Instance;
            bool hasActiveRecording = flightForGate != null && flightForGate.HasActiveTree;
            // Vessel.loaded == false signals the target is out-of-bubble.
            // FlightGlobals.setActiveVessel detects this and routes through
            // onVesselSwitchingToUnloaded + FlightDriver.StartAndFocusVessel,
            // which is a scene reload — the load-bearing condition for
            // Case B. A null vessel.loaded read is treated as "loaded" so
            // we don't spuriously trigger the dialog on the in-bubble path;
            // an in-bubble switch with no session is the existing
            // continuation-recording flow and stays unchanged.
            bool targetIsUnloaded = !vessel.loaded;

            // Case C (in-bubble committed-clone Bounded fix): the loaded
            // target is a SEPARATE previously-committed vessel when there is
            // an active recording, the target is in the physics bubble
            // (loaded), and it matches a committed tree whose id differs from
            // the live active tree id. The live active tree id guard makes
            // re-selecting the vessel you are already flying (its own
            // committed clone) NOT open a dialog. Any lookup failure (null
            // flight, Traverse/store hiccup) falls back to false so we keep
            // today's in-bubble behavior; logged Verbose.
            bool targetIsSeparateCommittedVessel = false;
            if (hasActiveRecording && !targetIsUnloaded)
            {
                try
                {
                    // Guid "N" form is culture-invariant by definition (hex
                    // digits only); matches the ParsekFlight consume call site.
                    string liveGuid = vessel.id != Guid.Empty
                        ? vessel.id.ToString("N")
                        : null;
                    RecordingTree matchedTree;
                    bool matched = ParsekFlight.TryFindCommittedTreeMatchingVessel(
                        vessel.persistentId, liveGuid, out matchedTree);
                    RecordingTree liveTree = ParsekFlight.Instance?.ActiveTreeForDisplay;
                    string activeTreeId = liveTree?.Id;
                    bool targetInLiveTree = IsLiveTreeBackgroundMember(liveTree, vessel.persistentId);
                    if (IsSeparateCommittedTarget(
                        matched, matchedTree?.Id, activeTreeId, targetInLiveTree))
                    {
                        targetIsSeparateCommittedVessel = true;
                        ParsekLog.Verbose("SwitchIntentPatch",
                            $"pre-switch Case C: loaded target is separate committed vessel " +
                            $"targetPid={vessel.persistentId} matchedTreeId={matchedTree.Id ?? "<null>"} " +
                            $"activeTreeId={activeTreeId ?? "<null>"}");
                    }
                    else if (matched && targetInLiveTree)
                    {
                        ParsekLog.Verbose("SwitchIntentPatch",
                            $"pre-switch Case C skipped: target is a background member of the live tree " +
                            $"targetPid={vessel.persistentId} matchedTreeId={matchedTree?.Id ?? "<null>"} " +
                            $"activeTreeId={activeTreeId ?? "<null>"}");
                    }
                }
                catch (Exception ex)
                {
                    targetIsSeparateCommittedVessel = false;
                    ParsekLog.Verbose("SwitchIntentPatch",
                        $"pre-switch Case C lookup failed: {ex.GetType().Name}: {ex.Message} " +
                        $"targetPid={vessel.persistentId} - treating as not-separate (today's behavior)");
                }
            }

            var decision = DecidePreSwitchDialogAction(
                hasActiveSession: existingSession != null,
                priorFocusedPid: existingSession?.FocusedVesselPersistentId ?? 0u,
                newTargetPid: vessel.persistentId,
                anotherDialogOpen: ParsekScenario.MergeDialogPending,
                hasActiveRecording: hasActiveRecording,
                targetIsUnloaded: targetIsUnloaded,
                targetIsSeparateCommittedVessel: targetIsSeparateCommittedVessel);
            switch (decision)
            {
                case PreSwitchDialogDecision.OpenDialog:
                    {
                        // The recording the player is leaving is decided without asking
                        // (design section 5.4, "Switching vessels in flight"): a prior
                        // recording that changed nothing is discarded, anything else is
                        // merged. The dialog below stays only for auto-merge off (an
                        // automation hook). A switch stock is about to refuse decides
                        // nothing: it takes the plain arm path, stock refuses it with its
                        // own message, and the Postfix clears the marker.
                        if (TryAutoResolvePreSwitch(vessel, existingSession,
                                targetIsSeparateCommittedVessel,
                                out PreSwitchAutoResolution autoResolution, cycleSwitch))
                            return PreSwitchTake.AutoResolved;
                        if (autoResolution == PreSwitchAutoResolution.StockWillRefuse)
                        {
                            PreSwitchTake refusedTake = TakeForStockWillRefuse(cycleSwitch);
                            if (refusedTake == PreSwitchTake.RefusedNotClearToSave)
                            {
                                RefuseCycleSwitchLikeStock(vessel, existingSession != null
                                    ? "A-session"
                                    : (targetIsSeparateCommittedVessel ? "C-loaded-separate-committed"
                                                                       : "B-unloaded"));
                                return refusedTake;
                            }
                            break;
                        }

                        // Distinguish the three OpenDialog routes in KSP.log so
                        // a reader can tell Case A (session) from the two
                        // no-session sub-cases: Case B (unloaded target, scene
                        // reload) vs Case C (loaded separate-committed target,
                        // in-bubble committed-clone). The no-session handlers
                        // are the same for B and C; only the trigger differs.
                        string openCase = existingSession != null
                            ? "A-session"
                            : (targetIsSeparateCommittedVessel ? "C-loaded-separate-committed"
                                                               : "B-unloaded");
                        ParsekLog.Info("SwitchIntentPatch",
                            $"pre-switch-dialog opening case={openCase} " +
                            $"targetPid={vessel.persistentId} " +
                            $"hasActiveRecording={hasActiveRecording} " +
                            $"targetIsUnloaded={targetIsUnloaded} " +
                            $"targetIsSeparateCommittedVessel={targetIsSeparateCommittedVessel} " +
                            $"priorSessionId={existingSession?.SessionId.ToString("D", CultureInfo.InvariantCulture) ?? "<no-session>"}");

                        // Branch on whether a session is armed. Case A keeps
                        // the existing session-aware handlers; Case B / Case C
                        // route through the new no-session handlers that commit
                        // / discard the live active tree directly.
                        bool dialogOpened = existingSession != null
                            ? TryOpenPreSwitchDecisionDialog(vessel, existingSession, cycleSwitch)
                            : TryOpenPreSwitchDecisionDialogNoSession(vessel, cycleSwitch);
                        if (dialogOpened)
                        {
                            // Skip the caller's switch; the dialog button handlers arm
                            // the new intent and switch.
                            return PreSwitchTake.DialogOpened;
                        }
                        // Dialog spawn failed — fall through to the original
                        // arm-and-skip flow. For Case A the existing
                        // `superseded-by-new-switch` defensive path in the
                        // consume helper still logs the orphan as a documented
                        // degradation. For Case B the prior recording silently
                        // survives the scene reload as it did before this
                        // change; for Case C the in-bubble consume runs with
                        // activeTree still set and routes the target to
                        // standalone — both are the pre-extension behavior, no
                        // regression. Already Warn-logged by
                        // ShowPreSwitchDecisionDialog.
                        break;
                    }
                case PreSwitchDialogDecision.SkipDialogSameTarget:
                    ParsekLog.Verbose("SwitchIntentPatch",
                        $"pre-switch-dialog skipped: same-target Switch-To " +
                        $"priorSessionId={existingSession.SessionId:D} " +
                        $"targetPid={vessel.persistentId} - duplicate-intent-same-target consume path will handle");
                    break;
                case PreSwitchDialogDecision.SkipDialogReEntry:
                    ParsekLog.Verbose("SwitchIntentPatch",
                        $"pre-switch-dialog skipped: another merge dialog is open " +
                        $"priorSessionId={existingSession?.SessionId.ToString("D", CultureInfo.InvariantCulture) ?? "<no-session>"} " +
                        $"hasActiveRecording={hasActiveRecording} targetIsUnloaded={targetIsUnloaded} " +
                        $"targetIsSeparateCommittedVessel={targetIsSeparateCommittedVessel} " +
                        $"targetPid={vessel.persistentId} - re-entry guard");
                    break;
                case PreSwitchDialogDecision.NoPriorSession:
                default:
                    break;
            }

            return PreSwitchTake.NotTaken;
        }

        /// <summary>A crashed flight waits and no flight is live: a cycle press decides nothing, also
        /// when the crashed flight is a switch segment whose session is still armed.</summary>
        internal static bool CycleOnlyLooks(ParsekFlight flight) =>
            flight != null && !flight.HasActiveTree
            && ParsekFlightMergeFlow.IsUndecided(flight.ReadWaitingFlightSave());

        /// <summary>What a deliberate switch does about a crashed flight that waits.</summary>
        internal enum WaitingFlightSwitchStep
        {
            /// <summary>Nothing waits, or the switch settles nothing: the other cases go on.</summary>
            None = 0,
            /// <summary>It is on the timeline now; the switch goes on by the plain path.</summary>
            Settled = 1,
            /// <summary>Auto-merge is off: the pre-switch question decides.</summary>
            AskFirst = 2,
        }

        /// <summary>
        /// Pure: Case D, a crashed flight waits (<c>ParsekFlightMergeFlow.TrySaveWaitingFlight</c>)
        /// and the player deliberately switches. A switch to the ship already flown, one stock is
        /// about to refuse, and any switch while a Re-Fly, a live flight or an open question owns
        /// the decision settle nothing.
        /// </summary>
        internal static WaitingFlightSwitchStep DecideWaitingFlightSwitch(
            ParsekFlightMergeFlow.WaitingFlightSave save, bool targetIsFlownShip, bool stockWillRefuse)
        {
            if (targetIsFlownShip || stockWillRefuse)
                return WaitingFlightSwitchStep.None;
            if (save == ParsekFlightMergeFlow.WaitingFlightSave.Save)
                return WaitingFlightSwitchStep.Settled;
            return save == ParsekFlightMergeFlow.WaitingFlightSave.AutoMergeOff
                ? WaitingFlightSwitchStep.AskFirst
                : WaitingFlightSwitchStep.None;
        }

        /// <summary>
        /// Case D of the pre-switch handling: saves the crashed flight that waits, before the
        /// switch. Before, because the ship then continues its own mission at once, and because a
        /// far switch reloads the scene, where the flight would come back undecided. Shared with
        /// the <c>SimulateStockSwitchClick</c> seam verb.
        /// </summary>
        internal static WaitingFlightSwitchStep SettleWaitingFlightBeforeSwitch(Vessel target)
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (target == null || flight == null || !PendingTreeSlot.HasPendingTree)
                return WaitingFlightSwitchStep.None;
            Vessel flown = FarWatchPlayerVessel.Resolve();
            string clearToSave = ReadClearToSaveStatus();
            ParsekFlightMergeFlow.WaitingFlightSave save = flight.ReadWaitingFlightSave();
            WaitingFlightSwitchStep step = DecideWaitingFlightSwitch(
                save,
                targetIsFlownShip: flown != null && flown.persistentId == target.persistentId,
                stockWillRefuse: SwitchWillBeRefused(false, target.packed, clearToSave));
            if (save != ParsekFlightMergeFlow.WaitingFlightSave.NothingWaits)
                ParsekLog.Info("SwitchIntentPatch",
                    $"pre-switch case=D-waiting-flight step={step} save={save} targetPid={target.persistentId} " +
                    $"targetLoaded={target.loaded} clearToSave={clearToSave ?? "<unread>"} " +
                    $"tree={PendingTreeSlot.PendingTree?.Id ?? "<none>"}");
            if (step == WaitingFlightSwitchStep.Settled
                && !flight.TrySaveWaitingFlight("switch to another ship",
                    leavesFlightScene: PreSwitchMergeLeavesFlightScene(target.loaded), playerChoseMerge: false))
                return WaitingFlightSwitchStep.None;
            return step;
        }

        private static bool TryOpenWaitingFlightDialog(Vessel target)
        {
            return MergeDialog.ShowPreSwitchDecisionDialog(
                target,
                mergeAction: () =>
                {
                    ParsekFlight.Instance?.TrySaveWaitingFlight("pre-switch question: merge",
                        leavesFlightScene: PreSwitchMergeLeavesFlightScene(target != null && target.loaded),
                        playerChoseMerge: true);
                    ArmIntentAndSwitchTo(target, cycleSwitch: false);
                },
                discardAction: () =>
                {
                    ParsekScenario.DiscardPendingTreeAndRecalculate("pre-switch question: waiting flight discarded");
                    ArmIntentAndSwitchTo(target, cycleSwitch: false);
                },
                priorTreeOverride: PendingTreeSlot.PendingTree);
        }

        /// <summary>
        /// What the pre-switch hook does about the recording the player is leaving,
        /// in place of the Merge / Discard dialog (design section 5.4, "Switching
        /// vessels in flight").
        /// </summary>
        internal enum PreSwitchAutoResolution
        {
            /// <summary>Show the dialog: auto-merge is off (an automation hook) and the
            /// prior recording is not a no-op the dialog never asked about, or a Re-Fly
            /// session or merge journal is live (the Re-Fly owns how its tree is merged, so
            /// the switch presses no button for it).</summary>
            Dialog = 0,

            /// <summary>The prior recording changed nothing: press Discard.</summary>
            Discard = 1,

            /// <summary>The prior recording changed something, or its no-op check could
            /// not run (a restore in progress, a throw): press Merge, which keeps the
            /// data.</summary>
            Merge = 2,

            /// <summary>Stock is about to refuse the switch (<c>FlightGlobals.ClearToSave</c>
            /// is not CLEAR: under acceleration, in atmosphere, throttled up, ...): decide
            /// nothing, so the recording is not committed for a switch that never
            /// happens.</summary>
            StockWillRefuse = 3,
        }

        /// <summary>
        /// Pure: the button the switch presses for the player. <paramref name="priorIsNoOp"/>
        /// is the session segment's no-op verdict when <paramref name="hasSession"/>, else the
        /// no-session committed-resume verdict; <paramref name="activeTreeIdleOnPad"/> is the
        /// scene exit's idle-on-pad verdict for a no-session tree. A switch stock will refuse
        /// decides nothing, a live Re-Fly session or merge journal keeps the dialog, and a
        /// prior recording that could not be judged is merged. With
        /// auto-merge off the
        /// result is today's behavior: only the Standalone / committed-clone segment and the
        /// no-session resume no-ops skip the dialog. A merge never lowers a ledger pool and a
        /// discard re-homes the irreversible earnings, so neither outcome takes value away.
        /// </summary>
        internal static PreSwitchAutoResolution DecidePreSwitchAutoResolution(
            bool stockWillRefuse,
            bool reFlyOrJournalActive,
            bool isAutoMerge,
            bool hasSession,
            bool evaluable,
            bool priorIsNoOp,
            SwitchSegmentDisposition disposition,
            bool activeTreeIdleOnPad)
        {
            if (stockWillRefuse)
                return PreSwitchAutoResolution.StockWillRefuse;
            if (reFlyOrJournalActive)
                return PreSwitchAutoResolution.Dialog;
            if (!evaluable)
                return isAutoMerge ? PreSwitchAutoResolution.Merge : PreSwitchAutoResolution.Dialog;

            if (hasSession)
            {
                if (priorIsNoOp)
                {
                    if (disposition == SwitchSegmentDisposition.Standalone
                        || disposition == SwitchSegmentDisposition.CommittedRestoreClone)
                        return PreSwitchAutoResolution.Discard;
                    // A no-op segment of a background member: Discard drops only the
                    // segment and the vessel goes back to background recording in the
                    // still-live tree.
                    if (disposition == SwitchSegmentDisposition.BgMemberOrMixed)
                        return isAutoMerge
                            ? PreSwitchAutoResolution.Discard
                            : PreSwitchAutoResolution.Dialog;
                }
                return isAutoMerge ? PreSwitchAutoResolution.Merge : PreSwitchAutoResolution.Dialog;
            }

            if (priorIsNoOp)
                return PreSwitchAutoResolution.Discard;
            if (isAutoMerge && activeTreeIdleOnPad)
                return PreSwitchAutoResolution.Discard;
            return isAutoMerge ? PreSwitchAutoResolution.Merge : PreSwitchAutoResolution.Dialog;
        }

        /// <summary>
        /// True when a no-op check's reason says it never ran to a verdict (a restore
        /// coroutine owns the tree, or the check threw), so the prior recording is merged
        /// rather than discarded on a guess.
        /// </summary>
        internal static bool IsUnevaluatedNoOpReason(string reason)
        {
            if (string.IsNullOrEmpty(reason))
                return false;
            return string.Equals(reason, "restoring-active-tree", StringComparison.Ordinal)
                || reason.StartsWith("exception:", StringComparison.Ordinal);
        }

        /// <summary>
        /// Case C's input: the loaded target matches a committed tree other than the live
        /// one AND the live tree is not already recording it. A vessel the live tree records
        /// in the background (the craft a kerbal just left on EVA, when the live tree was
        /// started on a vessel an earlier committed flight also recorded) is a member of the
        /// live recording, so switching to it is a background-member continuation, not a
        /// switch to a separate committed vessel.
        /// </summary>
        internal static bool IsSeparateCommittedTarget(
            bool matched, string matchedTreeId, string activeTreeId, bool targetIsLiveTreeBackgroundMember)
        {
            if (!matched || matchedTreeId == null)
                return false;
            if (string.Equals(matchedTreeId, activeTreeId, StringComparison.Ordinal))
                return false;
            return !targetIsLiveTreeBackgroundMember;
        }

        /// <summary>True when the live tree records <paramref name="pid"/> as a background member.</summary>
        internal static bool IsLiveTreeBackgroundMember(RecordingTree liveTree, uint pid)
        {
            if (liveTree == null || pid == 0u || liveTree.BackgroundMap == null)
                return false;
            return liveTree.BackgroundMap.ContainsKey(pid);
        }

        /// <summary>
        /// Decides the prior recording for a switch the dialog would otherwise ask about,
        /// and when the decision is Merge or Discard runs that button's handler, which also
        /// arms the new intent and switches. Returns false (nothing done) when the dialog
        /// must still show (auto-merge off) or, with <paramref name="resolution"/>
        /// <see cref="PreSwitchAutoResolution.StockWillRefuse"/>, when stock is about to
        /// refuse the switch and the caller takes its plain path. Shared by the map Prefix, the alarm Jump and the
        /// <c>SimulateStockSwitchClick</c> seam verb, so the verb drives this exact path.
        /// </summary>
        internal static bool TryAutoResolvePreSwitch(
            Vessel target,
            SwitchSegmentSession existingSession,
            bool targetIsSeparateCommittedVessel,
            out PreSwitchAutoResolution resolution,
            bool cycleSwitch = false)
        {
            resolution = PreSwitchAutoResolution.Dialog;
            if (target == null)
                return false;

            var flight = ParsekFlight.Instance;
            bool isAutoMerge = ParsekScenario.IsAutoMerge;
            bool hasSession = existingSession != null;
            var scenario = ParsekScenario.Instance;
            bool reFlyOrJournalActive = !object.ReferenceEquals(null, scenario)
                && (scenario.ActiveReFlySessionMarker != null || scenario.ActiveMergeJournal != null);
            string clearToSave = ReadClearToSaveStatus();
            bool stockWillRefuse = SwitchWillBeRefused(cycleSwitch, target.packed, clearToSave);
            bool evaluable = !stockWillRefuse && !reFlyOrJournalActive
                && flight != null && !ParsekFlight.restoringActiveTree;
            bool priorIsNoOp = false;
            bool idleOnPad = false;
            string reason = stockWillRefuse
                ? "stock-not-clear-to-save:" + clearToSave
                : reFlyOrJournalActive
                    ? "refly-or-merge-journal-active"
                    : (evaluable ? null : (flight == null ? "no-flight" : "restoring-active-tree"));
            SwitchSegmentDisposition disposition = SwitchSegmentDisposition.None;

            if (evaluable)
            {
                if (hasSession)
                    priorIsNoOp = flight.TryEvaluateActiveSwitchSegmentNoOp(out reason, out disposition);
                else
                    priorIsNoOp = flight.TryEvaluateNoSessionCommittedResumeNoOp(out reason);
                if (!priorIsNoOp && IsUnevaluatedNoOpReason(reason))
                    evaluable = false;
                else if (!hasSession && !priorIsNoOp && isAutoMerge)
                    idleOnPad = flight.IsActiveTreeIdleOnPad();
            }

            resolution = DecidePreSwitchAutoResolution(
                stockWillRefuse, reFlyOrJournalActive, isAutoMerge, hasSession, evaluable,
                priorIsNoOp, disposition, idleOnPad);

            string caseToken = hasSession
                ? "A-session"
                : (targetIsSeparateCommittedVessel ? "C-loaded-separate-committed" : "B-unloaded");
            ParsekLog.Info("SwitchIntentPatch",
                $"pre-switch auto-resolve: resolution={resolution} case={caseToken} " +
                $"autoMerge={isAutoMerge} evaluable={evaluable} priorIsNoOp={priorIsNoOp} " +
                $"disposition={disposition} idleOnPad={idleOnPad} reason={reason ?? "<none>"} " +
                $"priorSessionId={existingSession?.SessionId.ToString("D", CultureInfo.InvariantCulture) ?? "<no-session>"} " +
                $"targetPid={target.persistentId}");

            switch (resolution)
            {
                case PreSwitchAutoResolution.Discard:
                    if (hasSession)
                        DiscardPriorAndSwitchTo(target, existingSession, cycleSwitch);
                    else
                        DiscardActiveRecordingAndSwitchTo(target, cycleSwitch);
                    return true;
                case PreSwitchAutoResolution.Merge:
                    if (hasSession)
                        MergePriorAndSwitchTo(target, existingSession, cycleSwitch);
                    else
                        MergeActiveTreeAndSwitchTo(target, cycleSwitch);
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Pure: whether a switch that needs a pre-switch case is refused, from stock's
        /// <c>FlightGlobals.ClearToSave()</c> status name (null: unread, not refused). The map
        /// Switch-To and the alarm Jump switch with <c>SetActiveVessel</c>, which refuses
        /// whenever the status is not CLEAR, so no recording is committed under acceleration, in
        /// atmosphere, driving or on a ladder. The vessel cycle (<paramref name="cycleSwitch"/>)
        /// would switch an unpacked target with <c>ForceSetActiveVessel</c>, which skips the
        /// check, but a press that needs a case behaves exactly like the map Switch-To (owner
        /// ruling Q16) and is refused the same way, packed target or not
        /// (<paramref name="targetPacked"/> does not change the answer). A cycle press that needs
        /// no case never reaches this and keeps stock's own switch.
        /// </summary>
        internal static bool SwitchWillBeRefused(bool cycleSwitch, bool targetPacked, string clearToSaveStatus)
        {
            return clearToSaveStatus != null
                && !string.Equals(clearToSaveStatus, "CLEAR", StringComparison.Ordinal);
        }

        /// <summary>
        /// Pure: what <see cref="TryTakePreSwitch"/> answers when a pre-switch case applies and
        /// stock is not clear to save. The map Switch-To / alarm Jump take their plain path and
        /// stock's own <c>SetActiveVessel</c> refuses it (<see cref="PreSwitchTake.NotTaken"/>);
        /// the vessel cycle would otherwise switch with <c>ForceSetActiveVessel</c> without the
        /// case, so the press is refused here
        /// (<see cref="PreSwitchTake.RefusedNotClearToSave"/>).
        /// </summary>
        internal static PreSwitchTake TakeForStockWillRefuse(bool cycleSwitch)
        {
            return cycleSwitch ? PreSwitchTake.RefusedNotClearToSave : PreSwitchTake.NotTaken;
        }

        /// <summary>
        /// Refuses a vessel cycle press that needs a pre-switch case while stock is not clear to
        /// save, the way stock refuses the map Switch-To: nothing is committed and the active
        /// vessel stays; stock's own <c>SetActiveVessel</c> refusal posts its not-clear-to-save
        /// message (decompiled <c>FlightGlobals.setActiveVessel</c> checks <c>ClearToSave</c>
        /// before switching). The status is re-read first; a status that became CLEAR in between
        /// switches nothing here.
        /// </summary>
        private static void RefuseCycleSwitchLikeStock(Vessel target, string caseToken)
        {
            string status = ReadClearToSaveStatus();
            bool stillRefused = SwitchWillBeRefused(true, target.packed, status);
            ParsekLog.Info("SwitchIntentPatch",
                $"pre-switch refused: vessel cycle press needs case={caseToken} and stock is not " +
                $"clear to save status={status ?? "<unread>"} targetPid={target.persistentId} " +
                $"stockRefusalShown={stillRefused} - no commit, no switch");
            if (!stillRefused)
                return;
            try
            {
                FlightGlobals.SetActiveVessel(target);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("SwitchIntentPatch",
                    $"pre-switch refused: stock refusal call threw {ex.GetType().Name}: {ex.Message} " +
                    $"targetPid={target.persistentId}");
            }
        }

        /// <summary>
        /// Stock's <c>FlightGlobals.ClearToSave()</c> status name, which
        /// <c>setActiveVessel</c> reads first and refuses the switch on when it is not
        /// CLEAR. Null when it cannot be read (no active vessel, a headless host), which
        /// leaves the decision to the no-op check.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadClearToSaveStatus()
        {
            try
            {
                if (FlightGlobals.ActiveVessel == null)
                    return null;
                return FlightGlobals.ClearToSave().ToString();
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Opens the pre-switch Merge / Discard decision dialog for the
        /// given <paramref name="target"/> vessel. The Merge handler commits
        /// the prior active tree in-flight and then arms a fresh intent +
        /// invokes <see cref="FlightGlobals.SetActiveVessel"/>; the Discard
        /// handler scoped-discards the prior session and does the same
        /// arm-then-switch. Returns true when the dialog was spawned (caller
        /// returns false from the Prefix); false on spawn failure (caller
        /// falls back to the original arm-and-skip flow).
        ///
        /// <para>Defensive note: this method does NOT arm an intent before
        /// the dialog opens. The button handlers own arming + SetActiveVessel
        /// so a Discard cleanly disposes of the prior session before the new
        /// switch routes through <c>OnVesselSwitchComplete</c>. If the
        /// player dismisses the dialog without clicking either button (e.g.
        /// Esc), no intent is left armed.</para>
        /// </summary>
        private static bool TryOpenPreSwitchDecisionDialog(
            Vessel target,
            SwitchSegmentSession priorSession,
            bool cycleSwitch)
        {
            return MergeDialog.ShowPreSwitchDecisionDialog(
                target,
                mergeAction: () => MergePriorAndSwitchTo(target, priorSession, cycleSwitch),
                discardAction: () => DiscardPriorAndSwitchTo(target, priorSession, cycleSwitch));
        }

        /// <summary>
        /// No-session Case B / Case C: open the pre-switch Merge / Discard
        /// dialog when an in-flight recording exists but no
        /// <see cref="SwitchSegmentSession"/> is armed and either the new
        /// target vessel is unloaded (Case B, out-of-bubble) or it is a
        /// loaded separate previously-committed vessel (Case C, in-bubble
        /// committed-clone). For Case B the Map Switch-To stock path would
        /// otherwise scene-reload (FLIGHT→FLIGHT) and skip the SceneExit
        /// Esc-to-Space-Center dialog filter; for Case C the in-bubble
        /// consume would skip the committed-clone restore (which requires
        /// <c>activeTree == null</c>) and wrongly route the target to a
        /// standalone / BG-member segment. Either way the player would
        /// never get a deliberate Merge/Discard prompt for the prior
        /// recording today.
        ///
        /// <para>The handlers commit-in-flight (Merge) or
        /// active-tree-discard (Discard) the live tree, then arm a fresh
        /// intent + call <see cref="FlightGlobals.SetActiveVessel"/>
        /// like the session-armed path. There is no scoped-discard
        /// subtree helper to call here because no segment marker exists.
        /// </para>
        ///
        /// <para>Returns true when the dialog was spawned; false when
        /// the live active tree is missing (degenerate state — the
        /// outer Prefix already gated on
        /// <c>HasActiveTree</c>) or the dialog spawn fails.</para>
        /// </summary>
        private static bool TryOpenPreSwitchDecisionDialogNoSession(Vessel target, bool cycleSwitch)
        {
            var flight = ParsekFlight.Instance;
            var activeTree = flight?.ActiveTreeForDisplay;
            if (activeTree == null)
            {
                ParsekLog.Warn("SwitchIntentPatch",
                    "pre-switch-dialog-no-session: no active tree at dialog spawn time " +
                    "(race with recorder teardown) - falling through to stock OnSelect");
                return false;
            }
            return MergeDialog.ShowPreSwitchDecisionDialog(
                target,
                mergeAction: () => MergeActiveTreeAndSwitchTo(target, cycleSwitch),
                discardAction: () => DiscardActiveRecordingAndSwitchTo(target, cycleSwitch),
                priorTreeOverride: activeTree);
        }

        /// <summary>
        /// Merge handler: commits the prior session's active tree using
        /// <see cref="ParsekFlight.CommitTreeFlight"/> (in-flight commit
        /// path that finalizes recordings, spawns committed leaves where
        /// needed, and tears down the live recorder / activeTree). After
        /// <c>CommitTreeFlight</c> succeeds and <c>OnTreeCommitted</c>
        /// fires, this handler explicitly clears the prior
        /// <see cref="ParsekScenario.ActiveSwitchSegmentSession"/> marker
        /// before arming the new intent. The defensive
        /// <c>superseded-by-new-switch</c> branch in
        /// <see cref="ParsekFlight.TryConsumeStockActionIntent"/> is now
        /// a backstop only — the marker should already be cleared by the
        /// time consume fires for the new target. Without the explicit
        /// clear here the marker survived <c>OnSave</c> / <c>OnLoad</c>
        /// for any save-on-switch routine (Bug B, post-#876 playtest
        /// 2026-05-17) and the next switch only collected it through the
        /// defensive fallback, which logged as an orphan.
        ///
        /// <para>Then arms a fresh Map Switch-To intent and calls
        /// <c>FlightGlobals.SetActiveVessel(target)</c> so the consume
        /// helper picks up the marker on the inline
        /// <c>onVesselChange</c> firing.</para>
        /// </summary>
        private static void MergePriorAndSwitchTo(
            Vessel target, SwitchSegmentSession priorSession, bool cycleSwitch)
        {
            var scenario = ParsekScenario.Instance;
            string priorSessionIdStr = priorSession != null
                ? priorSession.SessionId.ToString("D", CultureInfo.InvariantCulture)
                : "<none>";

            // L8 (PR #876 round-5 review): refuse if a Re-Fly merge journal
            // is concurrently active. CommitTreeFlight could race the
            // journal finisher (mirrors MergeDialog.MergeDiscardRanToCompletion
            // and TryDiscardActiveReFlyAttempt's existing guards). Player
            // retries after the journal completes.
            if (scenario != null && scenario.ActiveMergeJournal != null)
            {
                ParsekLog.Warn("SwitchIntentPatch",
                    $"merge-refused-active-merge-journal " +
                    $"priorSessionId={priorSessionIdStr} " +
                    $"journal={scenario.ActiveMergeJournal.JournalId ?? "<no-id>"}");
                ParsekLog.ScreenMessage(
                    "Switch-to merge: re-fly merge in progress - retry in a moment", 3f);
                return;
            }

            // Step 1: in-flight commit of the prior tree. CommitTreeFlight
            // commits the tree to storage but does not itself touch the
            // session marker (unlike MergeCommit, which fires
            // OnTreeCommitted and clears via scoped-merge-success). Bug B
            // fix (post-#876 playtest 2026-05-17): clear the prior session
            // marker synchronously below, AFTER OnTreeCommitted, so a
            // save/load round-trip cannot resurrect it and the next switch
            // does not have to lean on the `superseded-by-new-switch`
            // defensive branch in TryConsumeStockActionIntent (which is
            // now a backstop only).
            //
            // Defensive: if the prior tree is gone, log, clear the marker,
            // and continue with the switch anyway.
            var flight = ParsekFlight.Instance;
            if (flight != null && flight.HasActiveTree)
            {
                // Capture the active tree reference BEFORE CommitTreeFlight so
                // we can pass it to OnTreeCommitted (signature changed to
                // Action<RecordingTree> on the logistics branch — the route-
                // creation post-commit hook needs the committed tree's id).
                RecordingTree committedTreeRef = flight.ActiveTreeForSerialization;
                try
                {
                    bool leavesFlightScene = PreSwitchMergeLeavesFlightScene(target != null && target.loaded);
                    flight.CommitTreeFlightAbandoningActiveVessel(leavesFlightScene);
                    ParsekLog.Info("SwitchIntentPatch",
                        $"pre-switch-dialog committed-prior-segment " +
                        $"priorSessionId={priorSessionIdStr} leavesFlightScene={leavesFlightScene}");
                }
                catch (Exception ex)
                {
                    // L2 (PR #876 round-5 review): on CommitTreeFlight
                    // exception, activeTree may be left half-finalized.
                    // Aborting the switch is safer than letting
                    // ArmIntentAndSwitchTo proceed and consume against a
                    // partial tree. The player sees a screen message,
                    // stays on the prior vessel, and can retry; normal
                    // recorder lifecycle or the next merge dialog will
                    // sweep the half-finalized state.
                    ParsekLog.Error("SwitchIntentPatch",
                        $"pre-switch-dialog merge: CommitTreeFlight threw " +
                        $"{ex.GetType().Name}: {ex.Message} - aborting switch");
                    ParsekLog.Warn("SwitchIntentPatch",
                        $"pre-switch-dialog merge abort: priorSessionId={priorSessionIdStr} " +
                        $"newTargetPid={(target != null ? target.persistentId : 0u)} - " +
                        "player remains on prior vessel; retry the Switch-To click");
                    ParsekLog.ScreenMessage(
                        "Switch-to canceled: failed to commit prior recording", 4f);
                    return;
                }

                // L3 (PR #876 round-5 review): MergeDialog.OnTreeCommitted is
                // only fired by MergeCommit (not CommitTreeFlight), so the
                // ParsekFlight subscriber that runs EvaluateAndApplyGhostChains
                // doesn't fire on this path. Invoke it directly so newly
                // committed recordings get picked up by ghost-chain
                // evaluation immediately instead of waiting for the next
                // scene-load.
                try
                {
                    MergeDialog.OnTreeCommitted?.Invoke(committedTreeRef);
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn("SwitchIntentPatch",
                        $"pre-switch-dialog merge: OnTreeCommitted invoker threw " +
                        $"{ex.GetType().Name}: {ex.Message} - continuing with switch");
                }

                // Bug B fix (post-#876 playtest 2026-05-17): explicitly
                // clear the prior session marker now that CommitTreeFlight
                // and OnTreeCommitted have completed. Without this clear,
                // the marker survived OnSave / OnLoad and the next switch
                // only collected it through the defensive
                // `superseded-by-new-switch` branch in
                // TryConsumeStockActionIntent — logging an orphan every
                // time. Must run BEFORE ArmIntentAndSwitchTo so the
                // synchronous onVesselChange consume for the new target
                // sees a clean slate.
                if (scenario != null && scenario.ActiveSwitchSegmentSession != null)
                {
                    var clearedSessionId = scenario.ActiveSwitchSegmentSession.SessionId;
                    scenario.ClearSwitchSegmentSession("merge-committed");
                    ParsekLog.Info("SwitchIntentPatch",
                        $"pre-switch-dialog-session-cleared " +
                        $"sessionId={clearedSessionId:D} reason=merge-committed");
                }
            }
            else
            {
                ParsekLog.Info("SwitchIntentPatch",
                    $"pre-switch-dialog merge: no active tree to commit " +
                    $"priorSessionId={priorSessionIdStr} - clearing session and switching");
                // The segment's ship was destroyed: its flight waits in the pending slot.
                flight?.TrySaveWaitingFlight("switch away from a crashed switch segment",
                    leavesFlightScene: PreSwitchMergeLeavesFlightScene(target != null && target.loaded),
                    playerChoseMerge: true);
                // Defensive clear in case the active tree disappeared but the
                // session marker is still armed (degenerate state).
                if (scenario != null && scenario.ActiveSwitchSegmentSession != null)
                    scenario.ClearSwitchSegmentSession("pre-switch-dialog-merge-no-active-tree");
            }

            ArmIntentAndSwitchTo(target, cycleSwitch);
        }

        /// <summary>
        /// Discard handler: scoped-discards the prior session and, for an
        /// IN-FLIGHT committed-restore clone, tears the live clone down so it
        /// reverts to the committed original instead of stranding (the data-loss
        /// fix — see
        /// <see cref="ParsekFlight.DiscardActiveSwitchSegmentAttemptRevertingLiveClone"/>),
        /// then arms a fresh Map Switch-To intent and calls
        /// <c>FlightGlobals.SetActiveVessel(target)</c>.
        /// </summary>
        private static void DiscardPriorAndSwitchTo(
            Vessel target, SwitchSegmentSession priorSession, bool cycleSwitch)
        {
            string priorSessionIdStr = priorSession != null
                ? priorSession.SessionId.ToString("D", CultureInfo.InvariantCulture)
                : "<none>";

            // Mirror MergePriorAndSwitchTo's guard: the revert-clone teardown runs
            // a ledger recalc (AutoDiscardActiveTreeCore) that must not race a
            // Re-Fly merge journal finisher. Player retries after it completes.
            var scenario = ParsekScenario.Instance;
            if (!object.ReferenceEquals(null, scenario) && scenario.ActiveMergeJournal != null)
            {
                ParsekLog.Warn("SwitchIntentPatch",
                    $"discard-refused-active-merge-journal " +
                    $"priorSessionId={priorSessionIdStr} " +
                    $"journal={scenario.ActiveMergeJournal.JournalId ?? "<no-id>"}");
                ParsekLog.ScreenMessage(
                    "Switch-to discard: re-fly merge in progress - retry in a moment", 3f);
                return;
            }

            try
            {
                var flight = ParsekFlight.Instance;
                if (flight != null)
                {
                    string reason;
                    var disposition = flight.DiscardActiveSwitchSegmentAttemptRevertingLiveClone(
                        reason: "pre-switch-dialog discard",
                        screenMessage: "Recording discarded - vessel unchanged after switch",
                        ledgerRecalcReason: "pre-switch-dialog-discard-revert-clone",
                        out reason);
                    ParsekLog.Info("SwitchIntentPatch",
                        $"pre-switch-dialog scoped-discard-success " +
                        $"priorSessionId={priorSessionIdStr} " +
                        $"disposition={disposition} reason={reason ?? "<none>"}");
                }
                else
                {
                    // Degenerate (no flight controller): fall back to the bare
                    // scoped discard so the session is still cleared.
                    string reason;
                    var disposition = SwitchSegmentAttempts.TryDiscardActiveSwitchSegmentAttempt(
                        LedgerOrchestrator.PreserveIrreversibleLiveGameplayOnDiscard,
                        LedgerOrchestrator.PreserveIrreversibleRestoreAttemptTailsOnDiscard,
                        VesselNameStore.ForgetLegsOfScopedDiscard,
                        out reason);
                    ParsekLog.Warn("SwitchIntentPatch",
                        $"pre-switch-dialog scoped-discard (no flight controller) " +
                        $"priorSessionId={priorSessionIdStr} " +
                        $"disposition={disposition} reason={reason ?? "<none>"}");
                }
            }
            catch (Exception ex)
            {
                ParsekLog.Error("SwitchIntentPatch",
                    $"pre-switch-dialog discard: revert-clone discard threw " +
                    $"{ex.GetType().Name}: {ex.Message} - continuing with switch anyway");
            }

            ArmIntentAndSwitchTo(target, cycleSwitch);
        }

        /// <summary>
        /// No-session Case B Merge handler: commits the live active tree
        /// via <see cref="ParsekFlight.CommitTreeFlight"/> (which is
        /// session-agnostic — it operates on <c>activeTree</c>
        /// directly), invokes <see cref="MergeDialog.OnTreeCommitted"/>
        /// so ghost-chain evaluation picks up the newly committed
        /// recordings, then arms a fresh intent and calls
        /// <see cref="FlightGlobals.SetActiveVessel"/>.
        ///
        /// <para>No <c>ClearSwitchSegmentSession</c> call (no session
        /// armed). Mirrors the active-merge-journal guard from the
        /// session-armed Merge handler so a Re-Fly merge journal
        /// finisher cannot race the commit.</para>
        /// </summary>
        private static void MergeActiveTreeAndSwitchTo(Vessel target, bool cycleSwitch)
        {
            var scenario = ParsekScenario.Instance;
            var flight = ParsekFlight.Instance;
            string priorTreeIdStr = flight?.ActiveTreeForDisplay?.Id ?? "<no-tree>";

            // Mirror the session-armed guard (L8 PR #876 round-5
            // review): refuse if a Re-Fly merge journal is concurrently
            // active. CommitTreeFlight could race the journal finisher.
            if (scenario != null && scenario.ActiveMergeJournal != null)
            {
                ParsekLog.Warn("SwitchIntentPatch",
                    $"merge-refused-active-merge-journal-no-session " +
                    $"priorTreeId={priorTreeIdStr} " +
                    $"journal={scenario.ActiveMergeJournal.JournalId ?? "<no-id>"}");
                ParsekLog.ScreenMessage(
                    "Switch-to merge: re-fly merge in progress - retry in a moment", 3f);
                return;
            }

            if (flight != null && flight.HasActiveTree)
            {
                // Capture the active tree reference BEFORE CommitTreeFlight so
                // we can pass it to OnTreeCommitted (signature changed to
                // Action<RecordingTree> on the logistics branch).
                RecordingTree committedTreeRef = flight.ActiveTreeForSerialization;
                try
                {
                    bool leavesFlightScene = PreSwitchMergeLeavesFlightScene(target != null && target.loaded);
                    flight.CommitTreeFlightAbandoningActiveVessel(leavesFlightScene);
                    ParsekLog.Info("SwitchIntentPatch",
                        $"pre-switch-dialog-merge-chosen-no-session " +
                        $"priorTreeId={priorTreeIdStr} " +
                        $"newTargetPid={(target != null ? target.persistentId : 0u)} " +
                        $"leavesFlightScene={leavesFlightScene}");
                }
                catch (Exception ex)
                {
                    // Defensive on CommitTreeFlight exception: abort the
                    // switch rather than letting ArmIntentAndSwitchTo
                    // proceed against a half-finalized tree (mirrors L2
                    // in MergePriorAndSwitchTo).
                    ParsekLog.Error("SwitchIntentPatch",
                        $"pre-switch-dialog merge (no-session): CommitTreeFlight threw " +
                        $"{ex.GetType().Name}: {ex.Message} - aborting switch");
                    ParsekLog.Warn("SwitchIntentPatch",
                        $"pre-switch-dialog merge abort (no-session): priorTreeId={priorTreeIdStr} " +
                        $"newTargetPid={(target != null ? target.persistentId : 0u)} - " +
                        "player remains on prior vessel; retry the Switch-To click");
                    ParsekLog.ScreenMessage(
                        "Switch-to canceled: failed to commit prior recording", 4f);
                    return;
                }

                // L3 PR #876 round-5 review: CommitTreeFlight does not
                // fire MergeDialog.OnTreeCommitted, so the
                // EvaluateAndApplyGhostChains subscriber on
                // ParsekFlight wouldn't run on this path. Invoke
                // directly so newly committed recordings get picked
                // up immediately.
                try
                {
                    MergeDialog.OnTreeCommitted?.Invoke(committedTreeRef);
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn("SwitchIntentPatch",
                        $"pre-switch-dialog merge (no-session): OnTreeCommitted invoker threw " +
                        $"{ex.GetType().Name}: {ex.Message} - continuing with switch");
                }
            }
            else
            {
                ParsekLog.Info("SwitchIntentPatch",
                    $"pre-switch-dialog merge (no-session): no active tree to commit " +
                    $"priorTreeId={priorTreeIdStr} - proceeding with switch");
            }

            ArmIntentAndSwitchTo(target, cycleSwitch);
        }

        /// <summary>
        /// No-session Case B Discard handler: drops the live active
        /// tree without committing it via
        /// <see cref="ParsekFlight.AutoDiscardActiveTreeWithMessage"/>
        /// (the reason-aware overload of
        /// <see cref="ParsekFlight.AutoDiscardIdleActiveTree"/> — same
        /// teardown body: stops continuations, ForceStops
        /// the recorder, discards the background recorder, nulls
        /// <c>activeTree</c>, and rolls back any future-time ledger
        /// entries via
        /// <c>LedgerOrchestrator.RecalculateAndPatchForCurrentTimelineIfFutureActions</c>).
        /// Then arms a fresh intent and calls
        /// <see cref="FlightGlobals.SetActiveVessel"/>.
        ///
        /// <para>Round-6 review: passes a context-aware screen message
        /// ("Recording discarded - switching vessels") and ledger
        /// reason ("pre-switch-dialog-discard-no-session"). The default
        /// "idle on pad" toast is wrong-context here because this handler
        /// now covers both Case B (target out-of-bubble / unloaded, scene
        /// reload) and Case C (loaded separate-committed target,
        /// in-bubble), with <c>HasActiveTree</c> required in either, i.e.
        /// the player has been actively flying; the neutral "switching
        /// vessels" wording fits both. The default
        /// "suppressed-scene-exit-discard" ledger reason is
        /// similarly wrong-context.</para>
        ///
        /// <para>Mirrors the active-merge-journal guard so the journal
        /// finisher cannot race the discard.</para>
        /// </summary>
        private static void DiscardActiveRecordingAndSwitchTo(Vessel target, bool cycleSwitch)
        {
            var scenario = ParsekScenario.Instance;
            var flight = ParsekFlight.Instance;
            string priorTreeIdStr = flight?.ActiveTreeForDisplay?.Id ?? "<no-tree>";

            // Mirror the session-armed merge guard for symmetry: refuse
            // if a Re-Fly merge journal is concurrently active.
            // AutoDiscardActiveTreeWithMessage calls
            // LedgerOrchestrator.RecalculateAndPatchForCurrentTimelineIfFutureActions,
            // which would race the journal's rollback.
            if (scenario != null && scenario.ActiveMergeJournal != null)
            {
                ParsekLog.Warn("SwitchIntentPatch",
                    $"discard-refused-active-merge-journal-no-session " +
                    $"priorTreeId={priorTreeIdStr} " +
                    $"journal={scenario.ActiveMergeJournal.JournalId ?? "<no-id>"}");
                ParsekLog.ScreenMessage(
                    "Switch-to discard: re-fly merge in progress - retry in a moment", 3f);
                return;
            }

            if (flight != null && flight.HasActiveTree)
            {
                try
                {
                    // If the prior tree is a committed-restore clone (no-session
                    // resume), discard its restore attempt before the teardown:
                    // purge the attempt's same-id post-cutoff event tails, then
                    // clear it. Id-matched against the tree being torn down, so an
                    // attempt armed for another tree (a parked pending clone) keeps
                    // its tails. No-op when none armed or the ids differ.
                    CommittedTreeRestoreAttempt.ClearCommittedTreeRestoreAttemptForDroppedTree(
                        flight.ActiveTreeForDisplay?.Id,
                        "pre-switch-dialog discard (no-session)",
                        preserveIrreversibleTails: LedgerOrchestrator.PreserveIrreversibleRestoreAttemptTailsOnDiscard);
                    flight.AutoDiscardActiveTreeWithMessage(
                        reason: "pre-switch-dialog discard (no-session)",
                        screenMessage: "Recording discarded - switching vessels",
                        ledgerRecalcReason: "pre-switch-dialog-discard-no-session");
                    ParsekLog.Info("SwitchIntentPatch",
                        $"pre-switch-dialog-discard-chosen-no-session " +
                        $"priorTreeId={priorTreeIdStr} " +
                        $"newTargetPid={(target != null ? target.persistentId : 0u)}");
                }
                catch (Exception ex)
                {
                    // Defensive on discard exception: log + proceed with
                    // the switch. The live tree may be in an
                    // intermediate state, but the next scene-load /
                    // OnSave will sweep it.
                    ParsekLog.Error("SwitchIntentPatch",
                        $"pre-switch-dialog discard (no-session): AutoDiscardActiveTreeWithMessage threw " +
                        $"{ex.GetType().Name}: {ex.Message} - continuing with switch anyway");
                }
            }
            else
            {
                ParsekLog.Info("SwitchIntentPatch",
                    $"pre-switch-dialog discard (no-session): no active tree to discard " +
                    $"priorTreeId={priorTreeIdStr} - proceeding with switch");
            }

            ArmIntentAndSwitchTo(target, cycleSwitch);
        }

        /// <summary>
        /// Shared arm-then-switch finisher for the dialog button handlers and the
        /// pre-switch auto-resolve. Arms a fresh Map Switch-To intent for a LOADED
        /// target and invokes <c>FlightGlobals.SetActiveVessel(target)</c>; the consume
        /// helper picks the marker up on the synchronous <c>onVesselChange</c> firing
        /// inside <c>SetActiveVessel</c>. An unloaded target is switched with no intent
        /// armed (<see cref="DeclineArmForUnloadedTarget"/>).
        /// </summary>
        private static void ArmIntentAndSwitchTo(Vessel target, bool cycleSwitch)
        {
            if (target == null)
            {
                ParsekLog.Warn("SwitchIntentPatch",
                    "pre-switch-dialog: target vessel is null - cannot arm intent or switch");
                return;
            }
            var scenario = ParsekScenario.Instance;
            if (scenario == null)
            {
                ParsekLog.Warn("SwitchIntentPatch",
                    $"pre-switch-dialog: scenario is null - cannot arm intent (targetPid={target.persistentId})");
                return;
            }

            if (!DeclineArmForUnloadedTarget(target.loaded, target.persistentId, "pre-switch-dialog"))
            {
                Guid intentId = Guid.NewGuid();
                var marker = new StockActionIntentMarker
                {
                    IntentId = intentId,
                    Action = StockActionType.MapSwitchTo,
                    TargetVesselPersistentId = target.persistentId,
                    SourceScene = StockActionSourceScene.Flight,
                    CapturedRealtime = ReadRealtimeSinceStartupCore(),
                    CapturedUT = Planetarium.fetch != null ? Planetarium.GetUniversalTime() : 0.0,
                    ProcessSessionId = ParsekProcess.ProcessSessionId,
                };
                scenario.ArmStockActionIntent(marker);
                ParsekLog.Info("SwitchIntentPatch",
                    $"pre-switch-dialog re-armed intent: intentId={marker.IntentId:D} action={marker.Action} " +
                    $"targetPid={marker.TargetVesselPersistentId} " +
                    $"capturedUT={marker.CapturedUT.ToString("R", CultureInfo.InvariantCulture)}");
            }

            try
            {
                if (cycleSwitch)
                    SwitchLikeTheVesselCycle(target);
                else if (FlightGlobals.SetActiveVessel(target))
                {
                    // As stock's OnSelect: the input state is global, so the old ship's throttle
                    // and trim would go to the new one. A refused switch leaves the map open.
                    if (MapView.MapIsEnabled)
                        MapView.ExitMapView();
                    FlightInputHandler.SetNeutralControls();
                }
            }
            catch (Exception ex)
            {
                ParsekLog.Error("SwitchIntentPatch",
                    $"pre-switch-dialog: FlightGlobals.SetActiveVessel threw " +
                    $"{ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// The stock vessel cycle's own final switch (decompiled <c>VesselSwitching.Update</c>),
        /// re-read at switch time because a dialog button can run frames after the press: an
        /// unpacked target, or any target when the game is clear to save, through
        /// <c>ForceSetActiveVessel</c> + <c>FlightInputHandler.ResumeVesselCtrlState</c>;
        /// otherwise stock's <c>SetActiveVessel</c> fallback, which posts stock's refusal.
        /// </summary>
        private static void SwitchLikeTheVesselCycle(Vessel target)
        {
            if (CameraManager.Instance != null)
                CameraManager.Instance.SetCameraFlight();
            bool clear = FlightGlobals.ClearToSave() == ClearToSaveStatus.CLEAR;
            bool forced = !target.packed || clear;
            ParsekLog.Info("SwitchIntentPatch",
                $"pre-switch-dialog: vessel cycle switch targetPid={target.persistentId} " +
                $"packed={target.packed} clearToSave={clear} call={(forced ? "ForceSetActiveVessel" : "SetActiveVessel")}");
            if (forced)
            {
                FlightGlobals.ForceSetActiveVessel(target);
                FlightInputHandler.ResumeVesselCtrlState(target);
            }
            else
                FlightGlobals.SetActiveVessel(target);
        }

        static void Postfix(Guid __state)
        {
            ClearUnconsumedIntent(__state, "Map Switch-To");
        }

        /// <summary>
        /// Clears the intent a Switch-To armed for stock's own switch when no consume fired
        /// (stock's <c>SetActiveVessel</c> took an early return). Shared with
        /// <see cref="AlarmJumpSwitchPatch"/>.
        /// </summary>
        internal static void ClearUnconsumedIntent(Guid __state, string label)
        {
            // Contract: this Postfix uses "marker still armed under my IntentId"
            // as a proxy for "Phase C's TryConsumeStockActionIntent didn't fire
            // for this click, so SetActiveVessel took an early-return path."
            // For that proxy to be reliable, the contract is:
            //
            //   Every refusal branch inside ParsekFlight.TryConsumeStockActionIntent
            //   MUST call scenario.ClearStockActionIntent before returning,
            //   regardless of route (NoIntent excepted - no marker was armed).
            //
            // Verified for all current refusal paths (ParsekFlight.cs around
            // lines 7843, 7881-7882 - the `consume-null-vessel` early-return
            // and the FormatRefusalDiagnostic + ClearStockActionIntent pair).
            // If a future refusal path is added without clearing, this Postfix
            // would mis-attribute it as "no consume fired" and clear with
            // refused-no-switch - masking the real refusal reason in logs.
            // Search for "scenario.ClearStockActionIntent" inside that method
            // before adding any new refusal branch.

            // Prefix didn't arm (gate failed) — nothing to clean up.
            if (__state == Guid.Empty)
                return;

            var scenario = ParsekScenario.Instance;
            if (scenario == null)
                return;

            var current = scenario.CurrentStockActionIntent;
            if (current == null)
            {
                // Either Phase C's OnVesselSwitchComplete consumed it (success
                // path) or a refusal cleared it (per Contract above). Either
                // way, nothing to do.
                return;
            }
            if (current.IntentId != __state)
            {
                // Subsequent click's marker (stale-intent-superseded path); leave
                // it armed for the new Prefix's lifecycle.
                ParsekLog.Verbose("SwitchIntentPatch",
                    $"{label} Postfix: marker IntentId mismatch (mine={__state:D} current={current.IntentId:D}) — leaving armed");
                return;
            }

            // Marker is still armed under our IntentId — consume site (Phase C
            // OnVesselSwitchComplete) didn't fire, meaning SetActiveVessel took an
            // early-return path (vessel null, already active, ClearToSave failed,
            // DiscoveryLevel != Owned). Clear with refused-no-switch. An unloaded
            // target never gets here: no intent is armed for it
            // (DeclineArmForUnloadedTarget), so __state is empty and the guard above
            // returned. (Per Contract above, a
            // refusal inside TryConsumeStockActionIntent would already have
            // cleared the marker and we would have taken the `current == null`
            // branch earlier.)
            scenario.ClearStockActionIntent("refused-no-switch");
            ParsekLog.Info("SwitchIntentPatch",
                $"{label} Postfix: cleared own marker intentId={__state:D} reason=refused-no-switch");
        }

        /// <summary>Reason token of the line logged when a Switch-To to an unloaded
        /// target arms no intent.</summary>
        internal const string FarSwitchNotArmedReason = "far-switch-target-unloaded";

        /// <summary>
        /// Pure: whether a Map Switch-To (or the alarm Jump in FLIGHT, or a pre-switch
        /// dialog finisher) arms a <c>MapSwitchTo</c> intent for its target. Only a LOADED
        /// target does. Stock's <c>FlightGlobals.setActiveVessel</c> sends an unloaded one
        /// through <c>GamePersistence.SaveGame</c>, <c>Game.Updated()</c> and
        /// <c>FlightDriver.StartAndFocusVessel</c> before it returns, and both saves run
        /// <c>ParsekScenario.OnSave</c>, so an intent armed for it would be written into the
        /// reloaded scene and consumed there whenever the reload beat its 2 s TTL. The
        /// design outcome for that switch is no segment, so nothing is armed.
        /// </summary>
        internal static bool ShouldArmIntentForSwitchTarget(bool targetLoaded)
        {
            return targetLoaded;
        }

        /// <summary>
        /// Pure: whether the pre-switch dialog's Merge takes the player out of the flight scene.
        /// A switch to an unloaded target reloads FLIGHT (<c>FlightDriver.StartAndFocusVessel</c>),
        /// so the commit finalizes like a scene exit (owner ruling Q14: a chuted craft still in
        /// the air is lost); a loaded target keeps the player in this scene.
        /// </summary>
        internal static bool PreSwitchMergeLeavesFlightScene(bool targetLoaded)
        {
            return !targetLoaded;
        }

        /// <summary>
        /// Reads <see cref="ShouldArmIntentForSwitchTarget"/> for one arm site. Returns
        /// true (and logs one Info line naming the target and
        /// <see cref="FarSwitchNotArmedReason"/>) when the site must NOT arm; the caller
        /// still lets the switch happen.
        /// </summary>
        internal static bool DeclineArmForUnloadedTarget(bool targetLoaded, uint targetPid, string label)
        {
            if (ShouldArmIntentForSwitchTarget(targetLoaded))
                return false;
            ParsekLog.Info("SwitchIntentPatch",
                $"{label} intent not armed: reason={FarSwitchNotArmedReason} " +
                $"targetPid={targetPid.ToString(CultureInfo.InvariantCulture)} - the switch reloads FLIGHT " +
                "and starts no switch segment; recording resumes only through the far scene's own " +
                "restore and watch paths");
            return true;
        }

        /// <summary>
        /// Pure gate predicate exposed for unit tests. Mirrors the three Prefix
        /// gates: FocusMode == OwnedVessel, CanSwitchVesselsFar, and vessel
        /// non-null. Returns true only when all three gates pass.
        /// </summary>
        internal static bool ShouldArmMapSwitchTo(
            bool isOwnedVesselMode,
            bool canSwitchVesselsFar,
            bool vesselNotNull)
        {
            if (!vesselNotNull) return false;
            if (!isOwnedVesselMode) return false;
            if (!canSwitchVesselsFar) return false;
            return true;
        }

        /// <summary>
        /// Pre-switch decision branch selector exposed for unit tests. The
        /// Prefix opens the pre-switch Merge / Discard dialog in two
        /// independent cases (predicate priority: session always beats
        /// no-session):
        ///
        /// <para><b>Case A — switch-segment session armed.</b> A prior
        /// session exists with a different focused PID; the dialog opens
        /// and stock OnSelect is skipped. Same-target re-click defers to
        /// the consume helper's <c>duplicate-intent-same-target</c> path
        /// without opening a dialog.</para>
        ///
        /// <para><b>Case B — no session, active in-flight recording,
        /// target out-of-bubble (unloaded), OR a loaded separate
        /// previously-committed vessel.</b> Two sub-cases share the same
        /// no-session Merge/Discard handlers:
        /// <list type="bullet">
        /// <item><b>Unloaded target</b> — Map Switch-To to an unloaded
        ///     target triggers stock's <c>FlightDriver.StartAndFocusVessel</c>
        ///     scene reload. The existing SceneExit dialog filter explicitly
        ///     skips FLIGHT→FLIGHT transitions (see
        ///     <see cref="SceneExitInterceptor"/>), so the prior recording
        ///     silently survives the reload without a player decision today.</item>
        /// <item><b>Loaded separate-committed target</b>
        ///     (<paramref name="targetIsSeparateCommittedVessel"/>) — the
        ///     target is in the physics bubble but is a SEPARATE vessel with
        ///     its own committed history (a different tree than the live
        ///     active one). Without the dialog the in-bubble consume runs with
        ///     the live <c>activeTree</c> still set, so the committed-clone
        ///     restore (which requires <c>activeTree == null</c>) is skipped
        ///     and the target wrongly routes to a standalone / BG-member
        ///     segment instead of continuing its committed history. Committing
        ///     or discarding the live tree first clears <c>activeTree</c> so
        ///     the existing committed-clone restore path fires.</item>
        /// </list>
        /// Both surface the same Merge/Discard dialog the Esc-to-Space-Center
        /// flow uses, before the switch runs.</para>
        ///
        /// <para>Returns:
        /// <list type="bullet">
        /// <item><c>OpenDialog</c>: dialog should be opened, stock OnSelect
        ///     skipped (either Case A or Case B).</item>
        /// <item><c>SkipDialogSameTarget</c>: Case A only — the prior
        ///     session targets the same vessel; consume helper's
        ///     <c>duplicate-intent-same-target</c> branch handles.</item>
        /// <item><c>SkipDialogReEntry</c>: another merge/dialog popup is
        ///     already open; defer to that one regardless of case.</item>
        /// <item><c>NoPriorSession</c>: neither case applies; the regular
        ///     arm-and-skip flow runs unchanged.</item>
        /// </list>
        /// </para>
        /// </summary>
        internal enum PreSwitchDialogDecision
        {
            NoPriorSession = 0,
            OpenDialog = 1,
            SkipDialogSameTarget = 2,
            SkipDialogReEntry = 3,
        }

        /// <summary>
        /// Pure helper for unit-testing the pre-switch dialog gate. See
        /// <see cref="PreSwitchDialogDecision"/> for the full truth table.
        /// Case A (active session) ALWAYS takes priority over Case B
        /// (no session, active recording, unloaded OR loaded-separate-committed
        /// target): a live session is a stronger signal than a passive
        /// recording, and the existing session-aware Merge path keeps its
        /// session-specific bookkeeping (clear marker, scoped discard).
        /// </summary>
        /// <param name="targetIsSeparateCommittedVessel">
        /// True when the switch target is a LOADED (in-bubble) vessel that is a
        /// SEPARATE previously-committed vessel — i.e. it matches a committed
        /// tree whose id differs from the live active tree id. Computed by the
        /// Prefix via <see cref="ParsekFlight.TryFindCommittedTreeMatchingVessel(uint,string,out RecordingTree)"/>.
        /// When true (and no session is armed), the no-session Merge/Discard
        /// dialog opens so the live tree is committed/discarded first and the
        /// target's committed-clone restore can fire (it requires
        /// <c>activeTree == null</c>). False for the active vessel's own
        /// committed clone (same tree), non-committed loaded targets, and on
        /// any lookup failure (falls back to today's in-bubble behavior).
        /// </param>
        internal static PreSwitchDialogDecision DecidePreSwitchDialogAction(
            bool hasActiveSession,
            uint priorFocusedPid,
            uint newTargetPid,
            bool anotherDialogOpen,
            bool hasActiveRecording,
            bool targetIsUnloaded,
            bool targetIsSeparateCommittedVessel)
        {
            if (hasActiveSession)
            {
                if (priorFocusedPid == newTargetPid)
                    return PreSwitchDialogDecision.SkipDialogSameTarget;
                if (anotherDialogOpen)
                    return PreSwitchDialogDecision.SkipDialogReEntry;
                return PreSwitchDialogDecision.OpenDialog;
            }
            // Case B: no session armed, but a recording is in flight AND
            // either (1) the target is unloaded — stock would scene-reload
            // silently and skip the Esc-to-SC dialog filter; or (2) the
            // target is a loaded separate previously-committed vessel —
            // the in-bubble consume would otherwise skip the committed-clone
            // restore (which needs activeTree == null) and wrongly route the
            // target to standalone / BG-member. Either way, surface the
            // choice so the live tree is resolved before the switch.
            if (hasActiveRecording && (targetIsUnloaded || targetIsSeparateCommittedVessel))
            {
                if (anotherDialogOpen)
                    return PreSwitchDialogDecision.SkipDialogReEntry;
                return PreSwitchDialogDecision.OpenDialog;
            }
            return PreSwitchDialogDecision.NoPriorSession;
        }
    }

    /// <summary>
    /// The mark paired with the Re-Fly click-block of <see cref="MapFocusObjectOnSelectPatch"/>
    /// (rewind design 6.11, "Switching during a session"): the map menu's Switch To on a ship the
    /// live Re-Fly refuses is greyed through stock's own enabled condition
    /// (<c>MapContextMenuOption.OnCheckEnabled</c>) with the reason on the entry's own tooltip,
    /// from the gate the block reads. The re-flown ship and its own kerbals stay live. So does
    /// the entry of an unowned object: it opens the Tracking Station and switches nothing.
    /// </summary>
    [HarmonyPatch(typeof(FocusObject), "OnCheckEnabled")]
    internal static class MapFocusObjectReFlyMarkPatch
    {
        private static readonly AccessTools.FieldRef<FocusObject, Vessel> FocusVesselRef =
            AccessTools.FieldRefAccess<FocusObject, Vessel>("vessel");

        static void Postfix(FocusObject __instance, ref bool __result)
        {
            if (ParsekGameModeGate.CheckInert("MapFocusObjectReFlyMarkPatch.Postfix")) return; // S9 game-mode gate
            if (__instance == null)
                return;
            Vessel v = FocusVesselRef(__instance);
            string why = v != null && v.DiscoveryInfo.Level == DiscoveryLevels.Owned
                ? ReFlySwitchGate.GreyReason(v.persistentId, ReFlySwitchGate.PathMapSwitchTo)
                : null;
            if (why != null)
            {
                __result = false;
                __instance.tooltipText = why;
            }
            else if (string.Equals(__instance.tooltipText, ReFlySwitchGate.GreyedHoverText, StringComparison.Ordinal))
            {
                __instance.tooltipText = string.Empty;
            }
        }
    }
}
