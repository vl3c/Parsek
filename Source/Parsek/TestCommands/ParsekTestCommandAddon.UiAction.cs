using System;
using System.Collections.Generic;
using Parsek.InGameTests;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>
    /// One driveable window's live state, reached through the ONE resolver below rather
    /// than through a per-axis switch.
    ///
    /// <para>WHY A HANDLE AND NOT FOUR SWITCHES. The first draft had four parallel switches
    /// over the same eleven window names - read/write open, read/write tab, read/write rect
    /// - so a mapping error (the kerbals arm reaching another window's field) lived in
    /// ONE of eight arms while the other seven stayed right, and the whole xUnit suite
    /// passed either way: the pure half never touches a live window, so nothing could
    /// witness it. Collapsing them into one row per window makes that class of error a
    /// single site, which is the only defence a headless suite can offer here.</para>
    ///
    /// <para><see cref="GetTab"/> / <see cref="SetTab"/> are NULL for a window with no tab
    /// selector, which is the same fact <c>TestCommandUiAction.TryResolveTab</c> reports as
    /// <c>window-has-no-tabs</c>. The null is never dereferenced through the verb (that
    /// REJECTED fires first) and describe asks only where the table declares tabs.</para>
    /// </summary>
    internal struct UiWindowHandle
    {
        internal Func<bool> GetOpen;
        internal Action<bool> SetOpen;
        internal Func<Rect> GetRect;
        internal Action<Rect> SetRect;
        internal Func<int> GetTab;
        internal Action<int> SetTab;

        /// <summary>The window class's OWN minimum width, or 0 for a window with no resize
        /// handle. Read from the class's constant through this ONE row rather than copied
        /// into the seam, for the reason the struct exists: a per-window number duplicated
        /// in the seam would drift the first time the window class moved its floor, and the
        /// headless suite could not witness it.</summary>
        internal float MinW;

        /// <summary>The window class's own minimum height, or 0.</summary>
        internal float MinH;

        /// <summary>The IMGUI window id this window is drawn with, so
        /// <c>op=find</c> can scope a captured tree to its subtree.</summary>
        internal Func<int> GetWindowId;
    }

    /// <summary>
    /// GUI-census partial: the thin Unity applier for the <c>UiAction</c> verb. Every
    /// decision - the op / window / tab / mode / rect vocabulary, the scene availability
    /// rule, the settle rule, the read-back tolerance and every payload shape - is
    /// delegated to the pure sibling <see cref="TestCommandUiAction"/>. This file only
    /// reaches live <c>ParsekUI</c> state and reads it back.
    ///
    /// <para>
    /// WHY IT DRIVES INTERNAL STATE RATHER THAN SYNTHESISING CLICKS. Each window's open flag
    /// is a plain field behind a property (<c>IsOpen</c>) that the main window's own buttons
    /// write; the tab selectors are equally plain ints. Faking a click would need an IMGUI
    /// event injected into a specific window's layout at a specific rect, which is neither
    /// reproducible nor a better proof of anything - the button handler's whole body IS the
    /// field write. So the seam writes the same fields and READS THEM BACK, and adds no
    /// player-facing surface: no new window, no new button, nothing reachable in a normal
    /// game.
    /// </para>
    ///
    /// <para>
    /// TWO OPS HOLD THE HEAD FOR A FRAME. <c>open</c> and <c>rect</c> are TWO-PHASE
    /// (<c>TestCommandUiAction.OpIsTwoPhase</c>) because their read-back is only a
    /// statement about the game AFTER an OnGUI pass has run: a window can force-close
    /// itself on its first draw, and a <c>GUILayout</c> window's rect is resolved during
    /// the draw. Everything else is a synchronous write-then-read.
    /// </para>
    ///
    /// <para>
    /// THE COMPLEXITY MODE is deliberately NOT a field write: it goes through the
    /// production <c>ParsekUI.SetUiComplexityMode</c> so the whole documented chain runs
    /// (persist, then the Advanced -&gt; Basic gated-window close set, then the Missions tab
    /// clamp). That setter only QUEUES the draw-visible value, so the applier then calls
    /// <c>ApplyPendingUiComplexityModeIfAny</c> - which is contractually an <c>Update</c>-only
    /// call, and the seam pump runs in <c>Update</c>. That is what keeps the op
    /// single-phase without a second owner of the latch.
    /// </para>
    ///
    /// <para>
    /// WHY THE MAIN WINDOW IS IN THE TABLE AT ALL. Every sub-window draw in both hosts sits
    /// inside the host's <c>showUI</c> gate, so with the toolbar never clicked an unattended
    /// run draws NOTHING - a sub-window with <c>IsOpen = true</c> and the main window hidden
    /// is invisible. <c>UiAction op=open window=main</c> is therefore the first step of any
    /// census, and it is the only window whose handle reaches the scene host rather than
    /// <c>ParsekUI</c>.
    /// </para>
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        // Two-phase state for an in-flight op, as ONE struct rather than a field per op.
        //
        // WHY A STRUCT. The original six fields were re-armed wholesale by
        // ArmUiActionSettle, which is what kept a stale value from being read across
        // commands (the TimeJump field contract). Seven two-phase ops need twenty-odd
        // fields, and "wholesale" stops being checkable the moment an arm sets some of them
        // beside a call that resets the rest. A struct assignment re-arms every field by
        // construction: there is no ordering in which a settle can read a previous
        // command's key, target or pointer coordinate.
        private struct UiActionPending
        {
            internal UiActionOp Op;
            internal string Window;
            internal int StartFrame;

            // open / rect
            internal UiActionRect CommandedRect;
            internal bool Already;
            internal bool SizeHostControlled;
            internal bool Clamped;
            internal float MinW;
            internal float MinH;

            // run
            internal string RunCategory;
            internal int RunTests;

            // pointer
            internal float PointerX;
            internal float PointerY;
            internal bool PointerPark;
            internal int PointerScreenX;
            internal int PointerScreenY;
            internal string PointerVia;

            // find
            internal string FindText;
            internal string FindCtrl;
            internal int FindIndex;
            internal int FindWindowId;
            internal int FindCaptureSeqAtArm;

            // expand
            internal string ExpandKey;
            internal bool ExpandState;
            internal int ExpandChanged;

            // target
            internal UiTargetKind TargetKind;
            internal string TargetId;
            internal string TargetTitle;
            internal int TargetSteps;

            // picker
            internal UiPickerMode PickerMode;
            internal string PickerTarget;

            // playback
            /// <summary>What the payload and the log line echo: the named RecordingId, or
            /// the literal `all`.</summary>
            internal string PlaybackRecordingToken;

            /// <summary>The named RecordingId, or NULL for an all-recordings flip. Carried
            /// as the ID rather than as the Recording references so the settle re-resolves
            /// against the live set.</summary>
            internal string PlaybackRecordingId;

            internal bool PlaybackState;
            internal int PlaybackChanged;

            // pointer flags (op=pointer focus= / nudge=)
            internal bool PointerFocus;
            internal bool PointerNudge;
            internal UiPointerFocusOutcome PointerFocusOutcome;
            internal bool PointerForegroundIsGame;

            // raise / dismiss
            /// <summary>The <c>popup=</c> wire token, re-resolved against the table by the
            /// settle rather than carried as the spec struct: the table is the authority
            /// and a copied row could not drift, but re-resolving keeps the settle's read
            /// of PopupName on exactly one source.</summary>
            internal string RaiseDialogName;

            /// <summary>The button <c>op=dismiss</c> pressed, or null for a plain
            /// dismissal.</summary>
            internal string DismissPressButton;

            // state (op=state): the resolved key, the requested value as the wire spells it,
            // and whether the pre-settle write moved anything. The OBSERVED value is read
            // again by the settle rather than carried, because for `scrollY` the drawn frame
            // is what clamps it.
            internal string StateKey;
            internal string StateWant;
            internal bool StateChanged;

            // sort (op=sort)
            internal string SortColumn;
            internal bool SortAscending;
            internal string SortTab;
            internal bool SortChanged;

            // select (op=select)
            internal string SelectKey;
            internal bool SelectInclude;
            internal int SelectChanged;
            internal string SelectMissionId;

            // edit (op=edit)
            internal string EditField;
            internal string EditRowKey;
            internal string EditDraft;
            internal bool EditCommitted;

            // mock (op=mock). The WITNESS list is carried rather than re-derived by the
            // settle, and that is deliberate: re-deriving would mean rebuilding the
            // payload, and a second Build() call could produce a different object from
            // the one the window is actually drawing - which would make the read-back a
            // statement about a model nothing drew.
            internal string MockStateId;
            internal List<string> MockWitnesses;
            internal bool MockBasicMode;
            internal int MockCovers;
            internal string MockLabel;

            // THREE-PHASE, unlike every other op here. Phase 1 applies the window's
            // CHROME and captures it WITHOUT the mock; phase 2 installs the data and
            // captures again; the witness check then requires every witness to be present
            // in the second capture AND absent from the first. The pre-apply baseline is
            // what turns "this string was on screen" into "only the mock put it there".
            internal bool MockAwaitingBaseline;
            internal List<string> MockBaseline;

            // Carried across the two phases: the built payload (built ONCE, at execute,
            // so the model the window draws is the model the witnesses came from) and the
            // chrome restore closure.
            internal Parsek.UI.Gallery.GuiMockPayload MockPayload;
            internal Action MockRestoreChrome;
        }

        private UiActionPending uiActionPending;

        private void UiActionImpl(ParsedCommand cmd)
        {
            // (1) The op. A missing / unknown op is terminal-with-no-side-effect.
            if (!TestCommandUiAction.TryParseOp(
                    ArgOrNull(cmd, "op"), out UiActionOp op, out string opReject))
            {
                string raw = ArgOrNull(cmd, "op") ?? string.Empty;
                ParsekLog.Warn(Tag, $"uiaction rejected reason={opReject} op={raw}");
                SetExecResult("REJECTED", null,
                    opReject == TestCommandUiAction.OpArgInvalidReason
                        ? $"{opReject} op={raw} valid={TestCommandUiAction.ValidOpNames}"
                        : opReject);
                return;
            }

            // `dismiss` presses a button on a live PopupDialog (uGUI, drawn outside either
            // Parsek host), so it needs no host: a stock-control block refused in the editor
            // raises the same Action Blocked dialog there, and it must be dismissable.
            // `setup` drives stock popups too, most of them at the main menu.
            if (op == UiActionOp.Dismiss || op == UiActionOp.Setup)
            {
                try
                {
                    if (op == UiActionOp.Setup)
                        UiActionSetupOp(cmd);
                    else
                        UiActionDismissOp(cmd);
                }
                catch (Exception ex)
                {
                    ParsekLog.Error(Tag, $"uiaction op={TestCommandUiAction.OpToken(op)} threw "
                        + $"{ex.GetType().Name}: {ex.Message}");
                    SetExecResult("ERROR", null, TestCommandUiAction.ThrewReason);
                }
                return;
            }

            // (2) The host. A PRE-CALL gate, so REJECTED (the map-view-unavailable class):
            // the Tracking Station and the editor host no Parsek UI at all, and the
            // dispatcher has already waited for a loaded game, so waiting longer could not
            // turn this into a success.
            ParsekUI ui = ParsekUI.ActiveInstance;
            TestCommandScene scene = MapScene(HighLogic.LoadedScene);
            if (ui == null)
            {
                ParsekLog.Warn(Tag, "uiaction rejected reason="
                    + TestCommandUiAction.HostUnavailableReason
                    + $" op={TestCommandUiAction.OpToken(op)} "
                    + $"scene={TestCommandUiAction.SceneToken(scene)}");
                SetExecResult("REJECTED", null,
                    $"{TestCommandUiAction.HostUnavailableReason} "
                    + $"scene={TestCommandUiAction.SceneToken(scene)}");
                return;
            }

            try
            {
                // Routed through the PURE predicate rather than a switch over the same
                // set, so this dispatch and the harness's own per-op arg validation
                // (hlib.UIACTION_OPS_NEEDING_WINDOW) cannot disagree about which ops name
                // a window. The branches below are exhaustive over every parseable op, with
                // `describe` as the fall-through tail; UiActionOp.None is unreachable
                // (TryParseOp returned). COUNT DELIBERATELY UNSTATED: an earlier version of
                // this comment said "three branches over the five parseable ops" and was
                // wrong by the time two more ops landed, which is exactly the drift a
                // hand-kept number invites here.
                if (TestCommandUiAction.OpNeedsWindow(op))
                {
                    UiActionWindowOp(cmd, ui, scene, op);
                    return;
                }
                if (op == UiActionOp.Complexity)
                {
                    UiActionComplexity(cmd);
                    return;
                }
                if (op == UiActionOp.Pointer)
                {
                    UiActionPointerOp(cmd);
                    return;
                }
                if (op == UiActionOp.Dialog)
                {
                    UiActionDialogOp();
                    return;
                }
                if (op == UiActionOp.Playback)
                {
                    UiActionPlaybackOp(cmd);
                    return;
                }
                if (op == UiActionOp.Raise)
                {
                    UiActionRaiseOp(cmd);
                    return;
                }
                if (op == UiActionOp.Dismiss)
                {
                    UiActionDismissOp(cmd);
                    return;
                }
                if (op == UiActionOp.Mock)
                {
                    // Outside OpNeedsWindow on purpose: the describe form names no
                    // window, so the requirement is per-INTENT and the applier checks it.
                    UiActionMockOp(cmd, ui, scene);
                    return;
                }
                UiActionDescribe(ui, scene);
                return;
            }
            catch (Exception ex)
            {
                // The read-back cannot describe a throw, and the pump's own containment
                // would report a bare `exception=` with no verb context. Keep the named
                // token (the SimulateStockSwitchClick switch-threw discipline).
                ParsekLog.Error(Tag, $"uiaction op={TestCommandUiAction.OpToken(op)} threw "
                    + $"{ex.GetType().Name}: {ex.Message}");
                SetExecResult("ERROR", null, TestCommandUiAction.ThrewReason);
            }
        }

        // ----- op=open / close / tab / rect (everything that names a window) -----

        private void UiActionWindowOp(ParsedCommand cmd, ParsekUI ui,
                                      TestCommandScene scene, UiActionOp op)
        {
            if (!TestCommandUiAction.TryResolveWindow(
                    ArgOrNull(cmd, "window"), out UiWindowSpec spec, out string winReject))
            {
                string raw = ArgOrNull(cmd, "window") ?? string.Empty;
                ParsekLog.Warn(Tag, $"uiaction rejected reason={winReject} window={raw}");
                SetExecResult("REJECTED", null,
                    winReject == TestCommandUiAction.WindowUnknownReason
                        ? $"{winReject} window={raw} valid={TestCommandUiAction.ValidWindowNames}"
                        : winReject);
                return;
            }

            if (!TestCommandUiAction.IsAvailableInScene(spec, scene))
            {
                // Named, not silent: an "opened" flight-only window at the Space Center
                // would produce a capture of the scene WITHOUT it, which reads as a render
                // defect rather than as a spec that asked for the wrong scene.
                ParsekLog.Warn(Tag, "uiaction rejected reason="
                    + TestCommandUiAction.WindowNotInSceneReason
                    + $" window={spec.Name} scene={TestCommandUiAction.SceneToken(scene)}");
                SetExecResult("REJECTED", null,
                    $"{TestCommandUiAction.WindowNotInSceneReason} window={spec.Name} "
                    + $"scene={TestCommandUiAction.SceneToken(scene)}");
                return;
            }

            if (op == UiActionOp.Open && spec.Name == TestCommandUiAction.SpaceRaceWindow && !SpaceRaceWindowUI.HasRace)
            {
                ParsekLog.Warn(Tag, "uiaction rejected reason="
                    + TestCommandUiAction.WindowRaceOnlyReason + $" window={spec.Name}");
                SetExecResult("REJECTED", null, $"{TestCommandUiAction.WindowRaceOnlyReason} window={spec.Name}");
                return;
            }

            UiWindowHandle handle = ResolveWindowHandle(ui, spec.Name);

            // D2: the three ops that exist to produce a PICTURE refuse over a window whose
            // own open flag is down. PRE-CALL, so a refused step leaves nothing written:
            // the alternative was a write whose read-back agreed with itself and a capture
            // beside it showing no window - `op=edit` answering armed=true over a plain
            // label being the case the review found. `expand` and `playback` are
            // deliberately outside the set (see OpRequiresWindowOpen): arranging model
            // state now and photographing it later is a legitimate lane.
            if (TestCommandUiAction.OpRequiresWindowOpen(op) && !handle.GetOpen())
            {
                ParsekLog.Warn(Tag, "uiaction rejected reason="
                    + TestCommandUiAction.WindowNotOpenReason
                    + $" op={TestCommandUiAction.OpToken(op)} window={spec.Name}");
                SetExecResult("REJECTED", null,
                    $"{TestCommandUiAction.WindowNotOpenReason} window={spec.Name} "
                    + $"op={TestCommandUiAction.OpToken(op)} "
                    + "(open it first: this op photographs a drawn surface)");
                return;
            }

            switch (op)
            {
                case UiActionOp.Open:
                case UiActionOp.Close:
                    UiActionToggle(handle, spec, op);
                    return;
                case UiActionOp.Tab:
                    UiActionTab(cmd, handle, spec);
                    return;
                case UiActionOp.Find:
                    UiActionFindOp(cmd, handle, spec);
                    return;
                case UiActionOp.Expand:
                    UiActionExpandOp(cmd, ui, spec);
                    return;
                case UiActionOp.Target:
                    UiActionTargetOp(cmd, ui, spec);
                    return;
                case UiActionOp.Picker:
                    UiActionPickerOp(cmd, ui, spec);
                    return;
                case UiActionOp.Run:
                    UiActionRunOp(cmd, ui, spec);
                    return;
                case UiActionOp.State:
                    UiActionStateOp(cmd, ui, spec);
                    return;
                case UiActionOp.Sort:
                    UiActionSortOp(cmd, ui, spec);
                    return;
                case UiActionOp.Select:
                    UiActionSelectOp(cmd, ui, spec);
                    return;
                case UiActionOp.Edit:
                    UiActionEditOp(cmd, ui, spec);
                    return;
                case UiActionOp.Warp:
                    UiActionWarpOp(cmd, ui, spec);
                    return;
                case UiActionOp.Trim:
                    UiActionTrimOp(cmd, ui, spec);
                    return;
                default:
                    UiActionRectOp(cmd, handle, spec);
                    return;
            }
        }

        private void UiActionToggle(UiWindowHandle handle, UiWindowSpec spec, UiActionOp op)
        {
            bool want = op == UiActionOp.Open;
            bool before = handle.GetOpen();
            bool already = before == want;
            if (!already)
                handle.SetOpen(want);
            bool after = handle.GetOpen();

            if (after != want)
            {
                // Only reachable if a window's own setter declines the value outright, with
                // no draw in between. ERROR, not REJECTED: we acted and the game did not
                // follow - the map-not-entered line.
                ParsekLog.Error(Tag, "uiaction error reason="
                    + TestCommandUiAction.WindowNotToggledReason
                    + $" window={spec.Name} want={Bool(want)} after={Bool(after)}");
                SetExecResult("ERROR", null,
                    $"{TestCommandUiAction.WindowNotToggledReason} window={spec.Name}");
                return;
            }

            if (!TestCommandUiAction.OpIsTwoPhase(op))
            {
                // `close` terminates here. The mirror direction was checked before this
                // asymmetry was accepted: a drawing window can LOWER its own flag
                // UNPROMPTED (SpawnControlUI.DrawIfOpen), while nothing raises one WITHOUT
                // A PLAYER CLICK. Draw paths do raise open flags - ParsekUI.cs:781's
                // RouteRunPrompt "Open Logistics" banner button,
                // RecordingsTableUI.cs:467/:521 (the Missions and Timeline GoTo buttons),
                // StructureListWindowUI.cs:89/:100 (the Missions / Logistics "Log"
                // buttons) - but every one of those sites is a GUILayout.Button handler,
                // and this seam synthesises no clicks. So no drawn frame in an unattended
                // run raises a flag the seam just lowered: there is no self-opening window
                // a settled close read-back could catch, and holding the head for it would
                // buy a frame of nothing.
                // A window closed under the pointer leaves ClickThroughBlocker's lock (time
                // warp included) until the next draw sweep; free it now so the next verb
                // (a rails WarpToUT) does not read `warp-locked` (nightly VN-3 2026-12-13).
                bool ctbReleased = false;
                if (op == UiActionOp.Close && handle.GetWindowId != null)
                    ctbReleased = ParsekUiScale.ReleaseClickThroughLock(handle.GetWindowId(), "seam-close");
                ParsekLog.Info(Tag, $"uiaction {TestCommandUiAction.OpToken(op)} "
                    + $"window={spec.Name} open={Bool(after)} already={Bool(already)}"
                    + (op == UiActionOp.Close ? $" clickThroughLockReleased={Bool(ctbReleased)}" : ""));
                SetExecResult("OK",
                    TestCommandUiAction.BuildTogglePayload(op, spec.Name, after, already),
                    null);
                return;
            }

            uiActionPending = new UiActionPending
            {
                Op = op,
                Window = spec.Name,
                StartFrame = Time.frameCount,
                Already = already,
            };
            ParsekLog.Info(Tag, $"uiaction open initiated window={spec.Name} "
                + $"already={Bool(already)} (awaiting one drawn frame)");
            SetExecResult(PendingVerdict, null, null);
        }

        private void UiActionTab(ParsedCommand cmd, UiWindowHandle handle, UiWindowSpec spec)
        {
            if (!TestCommandUiAction.TryResolveTab(
                    spec, ArgOrNull(cmd, "tab"), out int index, out string tabReject))
            {
                string raw = ArgOrNull(cmd, "tab") ?? string.Empty;
                ParsekLog.Warn(Tag, $"uiaction rejected reason={tabReject} "
                    + $"window={spec.Name} tab={raw}");
                SetExecResult("REJECTED", null,
                    tabReject == TestCommandUiAction.TabUnknownReason
                        ? $"{tabReject} window={spec.Name} tab={raw} "
                          + $"valid={TestCommandUiAction.TabNamesOf(spec)}"
                        : $"{tabReject} window={spec.Name}");
                return;
            }

            if (spec.Name == TestCommandUiAction.TimelineWindow)
            {
                Game.Modes? gameMode = ReadCurrentGameModeForTimeline();
                if (!TimelineWindowUI.IsViewIndexAvailableInMode(index, gameMode))
                {
                    string modeToken = TimelineCareerCategories.ModeToken(gameMode);
                    string tabToken = TestCommandUiAction.TabTokenAt(spec, index) ?? string.Empty;
                    ParsekLog.Warn(Tag, "uiaction rejected reason="
                        + TestCommandUiAction.TabHiddenInGameModeReason
                        + $" window={spec.Name} tab={tabToken} gameMode={modeToken}");
                    SetExecResult("REJECTED", null,
                        TestCommandUiAction.BuildTabHiddenInGameModeMessage(
                            spec.Name, tabToken, modeToken));
                    return;
                }
            }

            int before = handle.GetTab();
            bool already = before == index;
            if (!already)
                handle.SetTab(index);
            int after = handle.GetTab();

            if (after != index)
            {
                // The one live cause: Basic mode clamps the Missions window's tab back to
                // index 0 (RecordingsTableUI.ApplyTabClamp), so `tab=recordings` cannot
                // hold there. Reported rather than silently accepted - a census that
                // believes it photographed the Recordings tab in Basic photographed
                // Missions. Single-phase is right here: that clamp runs from the
                // complexity LATCH (which the applier drives in Update), not from a draw.
                ParsekLog.Error(Tag, "uiaction error reason="
                    + TestCommandUiAction.TabNotAppliedReason
                    + $" window={spec.Name} want={Int(index)} after={Int(after)}");
                SetExecResult("ERROR", null,
                    $"{TestCommandUiAction.TabNotAppliedReason} window={spec.Name} "
                    + $"tab={TestCommandUiAction.TabTokenAt(spec, index) ?? string.Empty}");
                return;
            }

            string token = TestCommandUiAction.TabTokenAt(spec, index);
            ParsekLog.Info(Tag, $"uiaction tab window={spec.Name} tab={token} "
                + $"index={Int(index)} already={Bool(already)}");
            SetExecResult("OK",
                TestCommandUiAction.BuildTabPayload(spec.Name, token, index, already), null);
        }

        /// <summary>The loaded game's mode, or null with no game (the Timeline's category
        /// gate treats null as ungated, the same as its own draw).</summary>
        private static Game.Modes? ReadCurrentGameModeForTimeline()
        {
            Game game = HighLogic.CurrentGame;
            return game != null ? game.Mode : (Game.Modes?)null;
        }

        private void UiActionRectOp(ParsedCommand cmd, UiWindowHandle handle,
                                    UiWindowSpec spec)
        {
            if (!TestCommandUiAction.TryParseRect(
                    ArgOrNull(cmd, "x"), ArgOrNull(cmd, "y"),
                    ArgOrNull(cmd, "w"), ArgOrNull(cmd, "h"),
                    out UiActionRect want, out string rectReject))
            {
                ParsekLog.Warn(Tag, $"uiaction rejected reason={rectReject} "
                    + $"window={spec.Name}");
                SetExecResult("REJECTED", null, $"{rectReject} window={spec.Name}");
                return;
            }

            // CLAMP to the window class's own resize floor before the write. Nothing else
            // does: ParsekUI.HandleResizeDrag is the only clamp in the program and it runs
            // only during a drag, so a rect written straight into the field could be
            // narrower than any player can make it - which is exactly what the census did
            // to the Logistics window (commanded 1280 against a 1410 floor) and photographed
            // as a layout that does not exist. The CLAMPED rect is what the read-back is
            // then measured against, because it is what was written.
            bool clamped;
            UiActionRect applied = TestCommandUiAction.ClampRectToMinimums(
                want, handle.MinW, handle.MinH, out clamped);
            // Then the SCREEN fit a resizable window takes before its own draw when it
            // cannot fit the screen (ParsekUI.FitWindowToScreen): capped to the screen
            // width and moved fully on-screen; a window that fits is left alone. Applied here too so the read-back is measured against the rect the
            // window will actually draw at, not one the next draw pulls back.
            // Window rects are in UI-scale scaled-root units (ParsekUiScale), so the
            // screen they fit is the physical screen divided by the current scale.
            bool fitted;
            float uiScale = ParsekUiScale.CurrentSettingScale();
            applied = TestCommandUiAction.FitRectToScreen(
                applied, handle.MinW, handle.MinH,
                ParsekUiScale.ToScaled(Screen.width, uiScale),
                ParsekUiScale.ToScaled(Screen.height, uiScale), out fitted);
            clamped = clamped || fitted;
            handle.SetRect(new Rect(applied.X, applied.Y, applied.W, applied.H));

            // TWO-PHASE, and this is the whole reason: a GUILayout window's rect is
            // resolved during the DRAW (GUILayout.Window returns the resolved rect and the
            // window class assigns it back), so reading it back in the same Update compares
            // the field with the value just written to it - which is what the first draft
            // did, leaving RectAppliedWithinTolerance unable to fire on any input.
            uiActionPending = new UiActionPending
            {
                Op = UiActionOp.Rect,
                Window = spec.Name,
                StartFrame = Time.frameCount,
                CommandedRect = applied,
                SizeHostControlled = TestCommandUiAction.SizeIsHostControlled(spec.Name),
                Clamped = clamped,
                MinW = handle.MinW,
                MinH = handle.MinH,
            };
            ParsekLog.Info(Tag, $"uiaction rect initiated window={spec.Name} "
                + $"want={TestCommandUiAction.FormatRect(want)} "
                + $"applied={TestCommandUiAction.FormatRect(applied)} "
                + $"clamped={Bool(clamped)} "
                + $"min={TestCommandUiAction.FormatMinSize(handle.MinW, handle.MinH)} "
                + "(awaiting one drawn frame)");
            SetExecResult(PendingVerdict, null, null);
        }

        // Bounded, observable completion (the LoadGame contract): wait for ONE drawn frame,
        // then read the live state back. Unity runs Update (where this pump lives) before
        // OnGUI, so a single advanced frame guarantees a full IMGUI pass has happened -
        // the pass in which a self-closing window closes itself and in which GUILayout
        // resolves a window rect.
        /// <summary>Everything a per-op settle completion needs besides the pending
        /// struct: the response envelope, the frame count it settled on, and the two live
        /// readings the common preamble already took.</summary>
        private struct UiActionSettleContext
        {
            internal string Id;
            internal long Seq;
            internal string Verb;
            internal int Frames;
            internal bool HostShowUi;
            internal ParsekUI Ui;
        }

        private void TryCompleteUiAction(double now)
        {
            // `find` has its own poll, and it must: its completion signal is a CAPTURE
            // arriving (the recorder flushes from LateUpdate, so the tree is not assembled
            // until the frame AFTER the one that drew it), not a frame having been drawn.
            // Routed here rather than inside the shared poll so the shared poll keeps
            // meaning exactly "one frame was drawn".
            if (uiActionPending.Op == UiActionOp.Find)
            {
                TryCompleteUiActionFind(now);
                return;
            }

            // `pointer` likewise. Its completion signal is Unity's input state AGREEING
            // with the OS cursor move, which is a different pipeline from the renderer:
            // a frame having been drawn says nothing about when Unity next sampled the
            // mouse. Under the shared poll the read-back was taken ONCE, one frame after
            // the write, so a one-frame input lag was a hard `pointer-not-applied` over a
            // move that was about to be correct. See TestCommandUiPointer.DecidePoll.
            //
            // It also needs neither of the shared preamble's two guards: the ParsekUI
            // lookup (this op touches no window) and the host-showUI refusal
            // (SettleChecksHostShowUi is open/rect only - a hidden host is exactly the
            // hover-free capture a `park` step wants).
            if (uiActionPending.Op == UiActionOp.Pointer)
            {
                TryCompleteUiActionPointer(now);
                return;
            }

            // `run` likewise. Its completion signal is a BATCH ENDING, which takes as
            // many frames as the tests take, so counting one drawn frame would report a
            // result while the runner was still writing one. See TryCompleteUiActionRun.
            if (uiActionPending.Op == UiActionOp.Run)
            {
                TryCompleteUiActionRun(now);
                return;
            }

            // `mock` likewise, and for `find`'s exact reason: its completion signal is a
            // CAPTURE arriving, because the capture IS its read-back - the only thing
            // that can witness a data swap is the draw (see
            // TestCommandUiMock.NotAppliedReason).
            if (uiActionPending.Op == UiActionOp.Mock)
            {
                TryCompleteUiActionMock(now);
                return;
            }

            // `setup` waits for a page, or for the game its step starts.
            if (uiActionPending.Op == UiActionOp.Setup)
            {
                TryCompleteUiActionSetup(now);
                return;
            }

            int framesElapsed = Time.frameCount - uiActionPending.StartFrame;
            double budget = DeferralBudget.BudgetSeconds("UiAction");
            bool expired = DeferralBudget.ShouldTimeout(completionStartedAt, now, budget);
            UiActionSettleOutcome outcome =
                TestCommandUiAction.DecideSettlePoll(framesElapsed, expired);
            if (outcome == UiActionSettleOutcome.NotYet)
                return;

            string id = completionId;
            long seq = completionSeq;
            string verb = completionVerb;
            UiActionPending pending = uiActionPending;
            UiActionOp op = pending.Op;
            string window = pending.Window;
            ClearTwoPhase();

            if (outcome == UiActionSettleOutcome.TimedOut)
            {
                // Not a refusal: the budget ran out before the game drew a single frame,
                // which means the renderer stopped or the pump never reached another safe
                // point. Named separately so it cannot be read as "the window said no".
                ParsekLog.Error(Tag, "uiaction error reason="
                    + TestCommandUiAction.NotSettledReason
                    + $" op={TestCommandUiAction.OpToken(op)} window={window} "
                    + $"frames={Int(framesElapsed)}");
                EmitExecutedTerminal(id, seq, verb, "ERROR", null,
                    $"{TestCommandUiAction.NotSettledReason} window={window}",
                    dequeueHead: true);
                return;
            }

            // `dismiss` reads the live PopupDialog set and runs with no Parsek host (the
            // execute path admits it in the editor), so it settles before the host lookup.
            if (op == UiActionOp.Dismiss)
            {
                CompleteUiActionDismiss(id, seq, verb, pending);
                return;
            }

            ParsekUI ui = ParsekUI.ActiveInstance;
            if (ui == null)
            {
                // The scene lost its host between the write and the settle. Treat it as the
                // same pre-call class the execute path answers, rather than dereferencing.
                ParsekLog.Error(Tag, "uiaction error reason="
                    + TestCommandUiAction.NotSettledReason
                    + $" op={TestCommandUiAction.OpToken(op)} window={window} "
                    + "(ui host gone between write and settle)");
                EmitExecutedTerminal(id, seq, verb, "ERROR", null,
                    $"{TestCommandUiAction.NotSettledReason} window={window}",
                    dequeueHead: true);
                return;
            }

            // The frame count says a frame HAPPENED, not that this window was in it: every
            // sub-window draw in both hosts sits inside the host's showUI gate
            // (ParsekKSC.OnGUI's `if (!showUI) return;`, ParsekFlight.OnGUI's
            // `if (showUI)` block), so with `main` closed the read-back below would compare
            // the written value with itself - the very defect the settle exists to remove.
            // `main` is exempt because its own open flag IS that showUI (see
            // TestCommandUiAction.WindowHostHiddenReason).
            //
            // ReadHostShowUi answers false when NEITHER host object can be found, which
            // would report this reason where `ui-action-not-settled` reads better. The
            // ui == null check above already covers a lost host (ParsekUI.ActiveInstance is
            // set by those same hosts), so that combination is not reachable - and if it
            // ever were, "nothing was drawing" is still the true statement.
            // The host-visibility gate applies to `open` and `rect` ALONE
            // (TestCommandUiAction.SettleChecksHostShowUi): those two read back a FIELD, so
            // a frame that never reached the window compares the written value with itself.
            // The later ops read a captured tree, the OS cursor, or a collection, none of
            // which a hidden host can fake - and a `pointer park` with the surface
            // deliberately hidden is exactly the hover-free capture a census wants.
            bool hostShowUi = ReadHostShowUi();
            if (TestCommandUiAction.SettleChecksHostShowUi(op)
                && TestCommandUiAction.SettleRefusedForHiddenHost(window, hostShowUi))
            {
                ParsekLog.Error(Tag, "uiaction error reason="
                    + TestCommandUiAction.WindowHostHiddenReason
                    + $" op={TestCommandUiAction.OpToken(op)} window={window} "
                    + $"hostShowUi={Bool(hostShowUi)} frames={Int(framesElapsed)}");
                EmitExecutedTerminal(id, seq, verb, "ERROR", null,
                    $"{TestCommandUiAction.WindowHostHiddenReason} window={window}",
                    dequeueHead: true);
                return;
            }

            var ctx = new UiActionSettleContext
            {
                Id = id,
                Seq = seq,
                Verb = verb,
                Frames = framesElapsed,
                HostShowUi = hostShowUi,
                Ui = ui,
            };
            switch (op)
            {
                // Pointer is absent on purpose: it is routed to its own poll at the top of
                // this method, the way `find` is, so it never reaches the shared preamble.
                case UiActionOp.Expand:
                    CompleteUiActionExpand(ctx, pending);
                    return;
                case UiActionOp.Target:
                    CompleteUiActionTarget(ctx, pending);
                    return;
                case UiActionOp.Picker:
                    CompleteUiActionPicker(ctx, pending);
                    return;
                case UiActionOp.Playback:
                    CompleteUiActionPlayback(ctx, pending);
                    return;
                case UiActionOp.State:
                    CompleteUiActionState(ctx, pending);
                    return;
                case UiActionOp.Sort:
                    CompleteUiActionSort(ctx, pending);
                    return;
                case UiActionOp.Select:
                    CompleteUiActionSelect(ctx, pending);
                    return;
                case UiActionOp.Edit:
                    CompleteUiActionEdit(ctx, pending);
                    return;
                // Both dialog ops read the live PopupDialog set, which is uGUI and drawn
                // outside either host's showUI gate - so they pass the preamble's
                // host-visibility check by not being in SettleChecksHostShowUi, and they
                // take no window handle at all.
                case UiActionOp.Raise:
                    CompleteUiActionRaise(id, seq, verb, pending);
                    return;
                case UiActionOp.Dismiss:
                    CompleteUiActionDismiss(id, seq, verb, pending);
                    return;
            }

            UiWindowHandle handle = ResolveWindowHandle(ui, window);
            bool already = pending.Already;
            UiActionRect commanded = pending.CommandedRect;
            bool hostControlled = pending.SizeHostControlled;

            if (op == UiActionOp.Open)
            {
                bool after = handle.GetOpen();
                if (!after)
                {
                    // The flag WAS raised (the execute path verified that) and a window
                    // that drew itself put it back down - SpawnControlUI.DrawIfOpen's
                    // zero-candidates auto-close being the live case. Without this the
                    // census would report OK and then photograph a scene with no window.
                    ParsekLog.Error(Tag, "uiaction error reason="
                        + TestCommandUiAction.WindowSelfClosedReason
                        + $" window={window} frames={Int(framesElapsed)}");
                    EmitExecutedTerminal(id, seq, verb, "ERROR", null,
                        $"{TestCommandUiAction.WindowSelfClosedReason} window={window}",
                        dequeueHead: true);
                    return;
                }
                ParsekLog.Info(Tag, $"uiaction open window={window} open=true "
                    + $"already={Bool(already)} frames={Int(framesElapsed)} "
                    + $"hostShowUi={Bool(hostShowUi)}");
                EmitExecutedTerminal(id, seq, verb, "OK",
                    TestCommandUiAction.BuildTogglePayload(
                        UiActionOp.Open, window, true, already),
                    null, dequeueHead: true);
                return;
            }

            UiActionRect settled = ToRect(handle.GetRect());
            if (!TestCommandUiAction.RectAppliedWithinTolerance(
                    commanded, settled, hostControlled))
            {
                ParsekLog.Error(Tag, "uiaction error reason="
                    + TestCommandUiAction.RectNotAppliedReason
                    + $" window={window} want={TestCommandUiAction.FormatRect(commanded)} "
                    + $"after={TestCommandUiAction.FormatRect(settled)}");
                EmitExecutedTerminal(id, seq, verb, "ERROR", null,
                    $"{TestCommandUiAction.RectNotAppliedReason} window={window}",
                    dequeueHead: true);
                return;
            }

            ParsekLog.Info(Tag, $"uiaction rect window={window} "
                + $"rect={TestCommandUiAction.FormatRect(settled)} "
                + $"clamped={Bool(pending.Clamped)} "
                + $"min={TestCommandUiAction.FormatMinSize(pending.MinW, pending.MinH)} "
                + $"frames={Int(framesElapsed)} hostShowUi={Bool(hostShowUi)}");
            EmitExecutedTerminal(id, seq, verb, "OK",
                TestCommandUiAction.BuildRectPayload(
                    window, settled, pending.Clamped, pending.MinW, pending.MinH),
                null, dequeueHead: true);
        }

        // ----- op=complexity -----

        private void UiActionComplexity(ParsedCommand cmd)
        {
            if (!TestCommandUiAction.TryParseMode(
                    ArgOrNull(cmd, "mode"), out bool basic, out string modeReject))
            {
                string raw = ArgOrNull(cmd, "mode") ?? string.Empty;
                ParsekLog.Warn(Tag, $"uiaction rejected reason={modeReject} mode={raw}");
                SetExecResult("REJECTED", null,
                    modeReject == TestCommandUiAction.ModeArgInvalidReason
                        ? $"{modeReject} mode={raw} valid="
                          + $"{TestCommandUiAction.BasicModeToken},"
                          + $"{TestCommandUiAction.AdvancedModeToken}"
                        : modeReject);
                return;
            }

            UiComplexityMode want = basic ? UiComplexityMode.Basic : UiComplexityMode.Advanced;
            // BOTH the latch AND the persisted setting have to agree before this is a
            // no-op, because SetUiComplexityMode no-ops on the SETTING: with a save that
            // persisted Basic under a fail-open Advanced latch, checking only the latch
            // called a setter that queued nothing and then ERRORed complexity-not-applied
            // on the mode the save actually carried.
            bool already = TestCommandUiAction.IsComplexityAlreadySatisfied(
                ParsekUI.AppliedUiComplexityMode, ParsekUI.PersistedUiComplexityMode, want);

            if (!already)
            {
                // The production setter (persist + queue when the SETTING differs), then
                // the production re-queue for the case it does not (setting already right,
                // latch drifted), then the production latch. All three are ParsekUI's own;
                // the seam adds no fourth writer of the pending value.
                ParsekUI.SetUiComplexityMode(want);
                ParsekUI.TryRequeuePersistedUiComplexityMode();
                ParsekUI.ApplyPendingUiComplexityModeIfAny();
            }

            UiComplexityMode after = ParsekUI.AppliedUiComplexityMode;
            if (after != want)
            {
                ParsekLog.Error(Tag, "uiaction error reason="
                    + TestCommandUiAction.ComplexityNotAppliedReason
                    + $" want={TestCommandUiAction.ModeToken(basic)} after={after} "
                    + $"persisted={ParsekUI.PersistedUiComplexityMode}");
                SetExecResult("ERROR", null,
                    TestCommandUiAction.ComplexityNotAppliedReason);
                return;
            }

            ParsekLog.Info(Tag, $"uiaction complexity mode="
                + $"{TestCommandUiAction.ModeToken(basic)} already={Bool(already)}");
            SetExecResult("OK",
                TestCommandUiAction.BuildComplexityPayload(basic, already), null);
        }

        // ----- op=describe -----

        private void UiActionDescribe(ParsekUI ui, TestCommandScene scene)
        {
            var rows = new List<UiWindowState>(TestCommandUiAction.Windows.Count);
            foreach (UiWindowSpec spec in TestCommandUiAction.Windows)
            {
                bool available = TestCommandUiAction.IsAvailableInScene(spec, scene);
                var row = new UiWindowState { Name = spec.Name, Available = available };
                if (available)
                {
                    UiWindowHandle handle = ResolveWindowHandle(ui, spec.Name);
                    row.Open = handle.GetOpen();
                    UiActionRect rect = ToRect(handle.GetRect());
                    // A rect field is all-zero until the window's first draw seeds its
                    // default from the main window's position. Reporting that zero as a
                    // position would send a reader hunting an off-screen window, so an
                    // unmeasured rect is reported ABSENT (rect=-) instead. Width is the
                    // discriminator because every seed site tests `width < 1`.
                    row.RectKnown = rect.W >= 1f;
                    row.Rect = rect;
                    // Read from the window class's own constant through the handle, so the
                    // number a spec author sizes a capture against cannot disagree with the
                    // floor the resize drag enforces.
                    row.MinW = handle.MinW;
                    row.MinH = handle.MinH;
                    if (spec.Tabs != null && spec.Tabs.Length > 0)
                        row.Tab = TestCommandUiAction.TabTokenAt(spec, handle.GetTab());
                }
                rows.Add(row);
            }

            bool basic = ParsekUI.AppliedUiComplexityMode == UiComplexityMode.Basic;
            int openCount = 0;
            foreach (UiWindowState row in rows) if (row.Open) openCount++;
            // `openWindows=` is on the LOG line and not only in the payload, because the
            // payload never reaches KSP.log: a census spec's [expectations.logContracts]
            // can only assert what is written here. Paired with `open=<n>` it is an EXACT
            // claim - `open=2 openWindows=main,missions` cannot match a scene with a third
            // window open - which is the in-run check a describe-after-open step buys.
            ParsekLog.Info(Tag, $"uiaction describe scene="
                + $"{TestCommandUiAction.SceneToken(scene)} "
                + $"complexity={TestCommandUiAction.ModeToken(basic)} "
                + $"windows={Int(rows.Count)} open={Int(openCount)} "
                + $"openWindows={TestCommandUiAction.FormatOpenWindowList(rows)}");
            SetExecResult("OK", TestCommandUiAction.BuildDescribePayload(
                TestCommandUiAction.SceneToken(scene), basic, rows), null);
        }

        // ----- live-state plumbing: ONE resolver, one row per window -----
        //
        // It cannot live on the pure side: that half must stay free of UnityEngine /
        // ParsekUI references, which is what lets xUnit exercise it without KSP. So the
        // mapping from a wire token to live fields lives here - but as ONE row per window
        // rather than as four parallel switches, so a mis-wired window is a single site.
        // A name the table has but this resolver does not fails loudly at the default
        // rather than silently reading false.

        private static UiWindowHandle ResolveWindowHandle(ParsekUI ui, string window)
        {
            switch (window)
            {
                case TestCommandUiAction.MainWindow:
                    // The only row that reaches the SCENE HOST rather than ParsekUI - see
                    // the host accessors at the bottom of this file. NO minimum: both hosts
                    // pass a fixed GUILayout.Width(250) and zero the height every frame, so
                    // its size is host-owned and there is no resize handle to have a floor.
                    return Handle(ReadHostShowUi, WriteHostShowUi,
                                  ReadHostMainRect, WriteHostMainRect,
                                  windowId: ReadHostMainWindowId);
                case TestCommandUiAction.MissionsWindow:
                {
                    RecordingsTableUI w = ParsekWindowSet.Of(ui).GetRecordingsTableUI();
                    return Handle(() => w.IsOpen, v => w.IsOpen = v,
                                  () => w.WindowRectForTesting, r => w.WindowRectForTesting = r,
                                  () => w.SelectedTabForTesting, i => w.SelectedTabForTesting = i,
                                  RecordingsTableUI.MinWindowWidth,
                                  RecordingsTableUI.MinWindowHeight,
                                  () => RecordingsTableUI.WindowIdKey.GetHashCode());
                }
                case TestCommandUiAction.TimelineWindow:
                {
                    TimelineWindowUI w = ParsekWindowSet.Of(ui).GetTimelineUI();
                    return Handle(() => w.IsOpen, v => w.IsOpen = v,
                                  () => w.WindowRectForTesting, r => w.WindowRectForTesting = r,
                                  () => w.TierFilterModeIndexForTesting,
                                  i => w.TierFilterModeIndexForTesting = i,
                                  TimelineWindowUI.MinWindowWidth,
                                  TimelineWindowUI.MinWindowHeight,
                                  () => TimelineWindowUI.WindowIdKey.GetHashCode());
                }
                case TestCommandUiAction.KerbalsWindow:
                {
                    KerbalsWindowUI w = ParsekWindowSet.Of(ui).GetKerbalsUI();
                    return Handle(() => w.IsOpen, v => w.IsOpen = v,
                                  () => w.WindowRectForTesting, r => w.WindowRectForTesting = r,
                                  () => w.SelectedTabForTesting, i => w.SelectedTabForTesting = i,
                                  KerbalsWindowUI.MinWindowWidth,
                                  KerbalsWindowUI.MinWindowHeight,
                                  () => KerbalsWindowUI.WindowIdKey.GetHashCode());
                }
                case TestCommandUiAction.LogisticsWindow:
                {
                    LogisticsWindowUI w = ParsekWindowSet.Of(ui).GetLogisticsUI();
                    return Handle(() => w.IsOpen, v => w.IsOpen = v,
                                  () => w.WindowRectForTesting, r => w.WindowRectForTesting = r,
                                  minW: LogisticsWindowUI.MinWindowWidth,
                                  minH: LogisticsWindowUI.MinWindowHeight,
                                  windowId: () => LogisticsWindowUI.WindowIdKey.GetHashCode());
                }
                case TestCommandUiAction.StructureWindow:
                {
                    StructureListWindowUI w = ParsekWindowSet.Of(ui).GetStructureListUI();
                    return Handle(() => w.IsOpen, v => w.IsOpen = v,
                                  () => w.WindowRectForTesting, r => w.WindowRectForTesting = r,
                                  minW: StructureListWindowUI.MinWindowWidth,
                                  minH: StructureListWindowUI.MinWindowHeight,
                                  windowId: () => StructureListWindowUI.WindowIdKey.GetHashCode());
                }
                case TestCommandUiAction.RouteHistoryWindow:
                {
                    StructureListWindowUI w = ParsekWindowSet.Of(ui).GetRouteHistoryUI();
                    return Handle(() => w.IsOpen, v => w.IsOpen = v,
                                  () => w.WindowRectForTesting, r => w.WindowRectForTesting = r,
                                  minW: StructureListWindowUI.MinWindowWidth,
                                  minH: StructureListWindowUI.MinWindowHeight,
                                  windowId: () => StructureListWindowUI.RouteHistoryWindowIdKey.GetHashCode());
                }
                case TestCommandUiAction.ProfileWindow:
                {
                    MissionProfileWindowUI w = ParsekWindowSet.Of(ui).GetMissionProfileUI();
                    return Handle(() => w.IsOpen, v => w.IsOpen = v,
                                  () => w.WindowRectForTesting, r => w.WindowRectForTesting = r,
                                  minW: MissionProfileWindowUI.MinWindowWidth,
                                  minH: MissionProfileWindowUI.MinWindowHeight,
                                  windowId: () => MissionProfileWindowUI.WindowIdKey.GetHashCode());
                }
                case TestCommandUiAction.RouteTrimWindow:
                {
                    RouteTrimWindowUI w = ParsekWindowSet.Of(ui).GetRouteTrimUI();
                    return Handle(() => w.IsOpen, v => w.IsOpen = v,
                                  () => w.WindowRectForTesting, r => w.WindowRectForTesting = r,
                                  minW: RouteTrimWindowUI.MinWindowWidth,
                                  minH: RouteTrimWindowUI.MinWindowHeight,
                                  windowId: () => RouteTrimWindowUI.WindowIdKey.GetHashCode());
                }
                case TestCommandUiAction.SpaceRaceWindow:
                {
                    SpaceRaceWindowUI w = ParsekWindowSet.Of(ui).GetSpaceRaceUI();
                    return Handle(() => w.IsOpen, v => w.IsOpen = v,
                                  () => w.WindowRectForTesting, r => w.WindowRectForTesting = r,
                                  () => w.SelectedTabForTesting, i => w.SelectedTabForTesting = i,
                                  SpaceRaceWindowUI.MinWindowWidth,
                                  SpaceRaceWindowUI.MinWindowHeight,
                                  () => SpaceRaceWindowUI.WindowIdKey.GetHashCode());
                }
                case TestCommandUiAction.SettingsWindow:
                {
                    SettingsWindowUI w = ParsekWindowSet.Of(ui).GetSettingsWindowUI();
                    // NO minimum: this window has no resize handle at all, so there is no
                    // drag floor to reproduce. It still GROWS to its own content minimum
                    // during the layout pass, which is what the rect read-back's size
                    // floors already tolerate.
                    return Handle(() => w.IsOpen, v => w.IsOpen = v,
                                  () => w.WindowRectForTesting, r => w.WindowRectForTesting = r,
                                  windowId: () => SettingsWindowUI.WindowIdKey.GetHashCode());
                }
                case TestCommandUiAction.SpawnControlWindow:
                {
                    SpawnControlUI w = ParsekWindowSet.Of(ui).GetSpawnControlUI();
                    return Handle(() => w.IsOpen, v => w.IsOpen = v,
                                  () => w.WindowRectForTesting, r => w.WindowRectForTesting = r,
                                  minW: SpawnControlUI.MinWindowWidth,
                                  minH: SpawnControlUI.MinWindowHeight,
                                  windowId: () => SpawnControlUI.WindowIdKey.GetHashCode());
                }
                case TestCommandUiAction.TestRunnerWindow:
                {
                    TestRunnerUI w = ParsekWindowSet.Of(ui).GetTestRunnerUI();
                    return Handle(() => w.IsOpen, v => w.IsOpen = v,
                                  () => w.WindowRectForTesting, r => w.WindowRectForTesting = r,
                                  minW: TestRunnerUI.MinWindowWidth,
                                  minH: TestRunnerUI.MinWindowHeight,
                                  windowId: () => TestRunnerUI.WindowIdKey.GetHashCode());
                }
                case TestCommandUiAction.TestRunnerGlobalWindow:
                {
                    // The SECOND row that does not reach ParsekUI (the main window is the
                    // other): this window belongs to the Ctrl+Shift+T MonoBehaviour, which
                    // publishes a singleton. Null-safe rather than throwing - the addon is
                    // Instantly+DontDestroyOnLoad like this one, so a null Instance means
                    // the process has no shortcut object at all, and then an `open` reads
                    // back false and terminates `window-not-toggled`, which is the honest
                    // report. Minimums come from that class's own constants, the row rule.
                    TestRunnerShortcut w = TestRunnerShortcut.Instance;
                    return Handle(() => w != null && w.IsOpenForTesting,
                                  v => { if (w != null) w.IsOpenForTesting = v; },
                                  () => w != null ? w.WindowRectForTesting : default(Rect),
                                  r => { if (w != null) w.WindowRectForTesting = r; },
                                  minW: TestRunnerShortcut.MinWindowWidth,
                                  minH: TestRunnerShortcut.MinWindowHeight,
                                  windowId: () => TestRunnerShortcut.WindowIdKey.GetHashCode());
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(window), window);
            }
        }

        private static UiWindowHandle Handle(Func<bool> getOpen, Action<bool> setOpen,
                                             Func<Rect> getRect, Action<Rect> setRect,
                                             Func<int> getTab = null,
                                             Action<int> setTab = null,
                                             float minW = 0f, float minH = 0f,
                                             Func<int> windowId = null)
            => new UiWindowHandle
            {
                GetOpen = getOpen,
                SetOpen = setOpen,
                GetRect = getRect,
                SetRect = setRect,
                GetTab = getTab,
                SetTab = setTab,
                MinW = minW,
                MinH = minH,
                GetWindowId = windowId,
            };

        private static UiActionRect ToRect(Rect r)
            => new UiActionRect { X = r.x, Y = r.y, W = r.width, H = r.height };

        // ONE KNOWN COSMETIC SIDE EFFECT, recorded rather than fixed: writing the host's
        // showUI flag directly does NOT move the toolbar button, which the player's own
        // path keeps in step (the ON/OFF callbacks set the flag, and ParsekUI.CloseMainWindow
        // calls toolbarControl.SetFalse()). So a driven open leaves the toolbar icon reading
        // "off" over an open window. It is invisible in a capture of the Parsek window
        // itself, it changes nothing about what draws, and reaching into ToolbarControl from
        // the seam would add a second owner of a two-way binding for a screenshot's benefit.
        //
        // The main window belongs to the SCENE HOST, not to ParsekUI, and the two hosts are
        // different MonoBehaviours. ParsekFlight publishes a static Instance; ParsekKSC does
        // not, so it is found by type. FindObjectOfType is acceptable here for the reason it
        // is not in a per-frame path: a UiAction step runs at most a few times per run, and
        // adding a static Instance + lifecycle to ParsekKSC would be a bigger change (and a
        // new stale-reference risk across scene loads) than this caller justifies.
        private static bool ReadHostShowUi()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight != null) return flight.ShowUIForTesting;
            ParsekKSC ksc = UnityEngine.Object.FindObjectOfType<ParsekKSC>();
            return ksc != null && ksc.ShowUIForTesting;
        }

        private static void WriteHostShowUi(bool show)
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight != null) { flight.ShowUIForTesting = show; return; }
            ParsekKSC ksc = UnityEngine.Object.FindObjectOfType<ParsekKSC>();
            if (ksc != null) ksc.ShowUIForTesting = show;
        }

        private static int ReadHostMainWindowId()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight != null) return flight.MainWindowIdForTesting;
            ParsekKSC ksc = UnityEngine.Object.FindObjectOfType<ParsekKSC>();
            return ksc != null ? ksc.MainWindowIdForTesting : 0;
        }

        private static Rect ReadHostMainRect()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight != null) return flight.MainWindowRectForTesting;
            ParsekKSC ksc = UnityEngine.Object.FindObjectOfType<ParsekKSC>();
            return ksc != null ? ksc.MainWindowRectForTesting : default(Rect);
        }

        private static void WriteHostMainRect(Rect rect)
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight != null) { flight.MainWindowRectForTesting = rect; return; }
            ParsekKSC ksc = UnityEngine.Object.FindObjectOfType<ParsekKSC>();
            if (ksc != null) ksc.MainWindowRectForTesting = rect;
        }
    }
}
