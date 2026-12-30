using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Pure rules shared by the Settings window edit fields and Defaults button.
    /// Keeps IMGUI code focused on layout, persistence, and logging.
    /// </summary>
    internal static class SettingsWindowPresentation
    {
        internal struct AutoLoopEditResolution
        {
            internal double RequestedSeconds;
            internal float AppliedSeconds;
            internal bool WasClamped;
        }

        /// <summary>
        /// The Defaults button's reset values, covering only the settings the window
        /// still draws (the 2026-08-27 settings simplification retired the Recording
        /// and Stock UI sections; hidden/hardwired settings are not reset here).
        /// <para>Deliberately ABSENT: <c>uiComplexityMode</c>. It is the one DRAWN setting
        /// Defaults leaves alone - resetting it would move an Advanced player back to Basic
        /// mid-click and hide most of the window the button sits in. The claim is scoped
        /// where the player reads it, in the button's own tooltip
        /// (<see cref="DefaultsButtonTooltip"/>).</para>
        /// </summary>
        internal struct SettingsDefaults
        {
            internal bool VerboseLogging;
            internal bool WriteReadableSidecarMirrors;
            internal SamplingDensity SamplingDensityLevel;
            internal float AutoLoopIntervalSeconds;
            internal LoopTimeUnit AutoLoopDisplayUnit;
            internal float GhostAudioVolume;
        }

        /// <summary>
        /// The Defaults button's hover help. The click resets every value in
        /// <see cref="SettingsDefaults"/>, including the Looping, Sample Density and
        /// Diagnostics settings Basic does not draw, and leaves only the interface mode
        /// alone, so the text says both. Budgeted by the Settings row of
        /// <c>TooltipEchoBudgetTests</c>.
        /// </summary>
        internal const string DefaultsButtonTooltip =
            "Resets all settings, Advanced-only ones too, except the interface mode.";

        internal static bool TryResolveAutoLoopEdit(
            string text,
            LoopTimeUnit unit,
            out AutoLoopEditResolution resolution)
        {
            resolution = default;

            if (!ParsekUI.TryParseLoopInput(text, unit, out double parsed) || parsed < 0)
                return false;

            double requestedSeconds = ParsekUI.ConvertToSeconds(parsed, unit);
            // The setting is a float, so a finite double can still be infinite there.
            if (float.IsInfinity((float)requestedSeconds))
                return false;
            bool wasClamped = requestedSeconds < LoopTiming.MinCycleDuration;

            resolution = new AutoLoopEditResolution
            {
                RequestedSeconds = requestedSeconds,
                AppliedSeconds = (float)(wasClamped ? LoopTiming.MinCycleDuration : requestedSeconds),
                WasClamped = wasClamped
            };
            return true;
        }

        internal static SettingsDefaults BuildDefaults()
        {
            return new SettingsDefaults
            {
                VerboseLogging = true,
                // OFF for players: the .txt copies are a debugging aid that costs disk.
                // Matches the ParsekSettings field initializer.
                WriteReadableSidecarMirrors = false,
                SamplingDensityLevel = SamplingDensity.Medium,
                AutoLoopIntervalSeconds = (float)LoopTiming.DefaultLoopIntervalSeconds,
                AutoLoopDisplayUnit = LoopTimeUnit.Sec,
                // The Ghosts section's only control, and drawn in BOTH modes: it belongs in
                // a reset that calls itself Defaults (finding P8). The value mirrors the
                // ParsekSettings.ghostAudioVolume field initializer.
                GhostAudioVolume = 0.7f
            };
        }

        /// <summary>
        /// Horizontal chrome of the Settings window (the opaque window style's left +
        /// right padding), the same allowance <c>TimelineWindowUI.ComputeFilterCellWidth</c>
        /// uses for the same style.
        /// </summary>
        private const float OptionRowChromePx = 22f;

        /// <summary>
        /// Horizontal margin of the Settings option toggle style. IMGUI collapses adjacent
        /// margins to the larger one, so a row of n cells spends this much outside each end
        /// plus once per gap.
        /// </summary>
        internal const int OptionToggleMarginPx = 4;

        /// <summary>
        /// Width of one cell of an n-option pressed-toggle row (Basic / Advanced, Low /
        /// Medium / High) so every option is the same width, the row spans the window, and
        /// nothing changes width when the selection moves. Floored at 1 cell and 30 px.
        /// </summary>
        internal static float OptionCellWidth(float windowWidth, int cells)
        {
            if (cells < 1) cells = 1;
            float marginBudget = OptionToggleMarginPx * (cells + 1);
            float avail = windowWidth - OptionRowChromePx - marginBudget;
            return Mathf.Max(30f, avail / cells);
        }

        /// <summary>The space a window that scrolls leaves above and below it.</summary>
        internal const float ScreenGap = 10f;

        /// <summary>The least the sections keep of a scrolling window, however low the screen.</summary>
        internal const float LeastScrollView = 60f;

        /// <summary>
        /// Whether the window's sections scroll, and what the last Repaint measured of them. All
        /// lengths are in scaled-root units.
        /// </summary>
        internal struct ScrollState
        {
            internal bool Scrolling;
            /// <summary>What the scroll bar added to the window's width.</summary>
            internal float BarWidth;
            /// <summary>The height the window needs to show everything; 0 before it was drawn.</summary>
            internal float FullHeight;
            /// <summary>The part of <see cref="FullHeight"/> that never scrolls: title, help strip, buttons.</summary>
            internal float Around;
        }

        internal struct ScrollStep
        {
            internal ScrollState State;
            internal Rect Window;
            /// <summary>The height has to be measured again, without the scroll area.</summary>
            internal bool Refit;
        }

        /// <summary>
        /// Decides, once per Layout pass, whether the sections scroll. They do only when the whole
        /// window is taller than the screen; a window that fits is returned as it is.
        ///
        /// <para>The scroll bar widens the window instead of narrowing the sections: they need the
        /// same width either way, so no text wraps differently, <see cref="ScrollState.FullHeight"/>
        /// reads the same in both states, and the decision cannot flip from frame to frame.</para>
        ///
        /// <para>A pending fit first draws one frame without the scroll area. Only a plain window
        /// grows to its content's width, which another interface mode can change.</para>
        /// </summary>
        internal static ScrollStep AdvanceScroll(
            ScrollState state, Rect window, bool fitPending, float barWidth, float screenWidth, float screenHeight)
        {
            var step = new ScrollStep { State = state, Window = window };
            bool tooTall = screenHeight > 0f && state.FullHeight > screenHeight;
            if (state.Scrolling && (fitPending || !tooTall))
            {
                step.State = default(ScrollState);
                step.Window.width -= state.BarWidth;
                step.Refit = true;
            }
            else if (tooTall && !fitPending)
            {
                step.Window.height = screenHeight - 2f * ScreenGap;
                if (!state.Scrolling)
                {
                    step.State.Scrolling = true;
                    step.State.BarWidth = barWidth;
                    step.Window.width += barWidth;
                    step.Window = ParsekUiScale.PullOntoScreen(step.Window, screenWidth, screenHeight);
                    step.Window.y = ScreenGap;
                }
            }
            return step;
        }

        /// <summary>
        /// What a Repaint pass measured. <paramref name="bottom"/> is where a plain window ends; a
        /// scrolling one ends at the screen, so there the part around the sections stays as it was.
        /// </summary>
        internal static ScrollState MeasureContent(ScrollState state, float sectionsTop, float sectionsBottom, float bottom)
        {
            float sections = sectionsBottom - sectionsTop;
            if (state.Scrolling)
                state.FullHeight = state.Around + sections;
            else
            {
                state.FullHeight = bottom;
                state.Around = bottom - sections;
            }
            return state;
        }

        internal static float ScrollViewHeight(float windowHeight, float around)
        {
            return Mathf.Max(LeastScrollView, windowHeight - around);
        }

        /// <summary>
        /// Whether a ghost-audio slider change that has not been persisted yet should be
        /// written now. Only once the drag is over (<paramref name="hotControl"/> is 0, no
        /// control holds the mouse): the slider reports a new value every frame while it
        /// moves, and each record is a settings-file write.
        /// </summary>
        internal static bool ShouldFlushGhostAudioVolume(bool pending, int hotControl)
        {
            return pending && hotControl == 0;
        }

        /// <summary>
        /// What the one-shot height-fit log should say this pass (see
        /// <c>SettingsWindowUI.DrawIfOpen</c>). The fitted height is applied by GUILayout
        /// AFTER the measuring call returns, so the fit can only be reported once a LATER
        /// pass has carried it back into the stored rect - never on the measuring pass
        /// itself, which is what the old log did (it printed the stale height and read as
        /// a success on a switch that had not resized anything).
        /// </summary>
        internal enum HeightFitLogOutcome
        {
            /// <summary>Nothing to say yet: no fit in flight, or still waiting for one.</summary>
            None,

            /// <summary>The fitted height landed and differs from the pre-fit height.</summary>
            Applied,

            /// <summary>The wait budget expired with the height unchanged.</summary>
            NoChange
        }

        /// <summary>
        /// The rect to hand <c>GUILayout</c> on a height-fit LAYOUT pass.
        ///
        /// <para>A GUILayout window resolves to <c>Max(passedHeight, contentMin)</c>, so it
        /// can only ever GROW - dropping the <c>GUILayout.Height</c> option does NOT make it
        /// shrink. Verified by decompiling Unity's IMGUI module: on a Layout pass
        /// <c>GUI.CallWindowDelegate</c> seeds the window's layout group with
        /// <c>Width</c>/<c>Height</c> taken from the window's CURRENT rect, and the caller's
        /// own options are applied over that - so omitting Height simply leaves the seeded
        /// <c>minHeight = maxHeight = passedHeight</c> standing. <c>GUILayoutGroup.CalcHeight</c>
        /// then raises it with <c>minHeight = Max(minHeight, childMin)</c>, and
        /// <c>GUILayoutUtility.LayoutSingleGroup</c> (the <c>isWindow</c> branch) finishes with
        /// <c>Mathf.Clamp(passedHeight, minHeight, maxHeight)</c>. Both bounds are
        /// <c>Max(passedHeight, contentMin)</c> by then, so an over-tall window clamps straight
        /// back to itself. This is true of EVERY GUILayout window, not a quirk of this one's
        /// content.</para>
        ///
        /// <para>Releasing the height to zero collapses that to <c>contentMin</c> - the true
        /// fit - in both directions. It is the same trick the main Parsek window uses
        /// (<see cref="ParsekUiScale.ContentSizedRequest"/> zeroes its height on every Layout
        /// pass); the difference is that this window is fixed-height the rest of the
        /// time, so it releases the height for ONE Layout pass rather than always.</para>
        ///
        /// <para>The zero is not entirely invisible: <c>ClickThruBlocker</c> passes
        /// <c>GUILayout.Window</c>'s RETURN to <c>CTBWin.PreventInFlightClickthrough</c>, and on
        /// a fit pass that return is the zero-height rect we handed in (see
        /// <see cref="KeepStoredHeightAcrossFitPass"/>), which it reads as "mouse not over the
        /// window" and frees its focus lock for that pass. The next pass returns the real rect
        /// and re-locks. Parsek's own CAMERACONTROLS lock is unaffected - it uses the stored
        /// rect, kept intact below.</para>
        /// </summary>
        internal static Rect BuildHeightFitLayoutRect(Rect stored, bool releaseHeight)
        {
            if (!releaseHeight)
                return stored;

            return new Rect(stored.x, stored.y, stored.width, 0f);
        }

        /// <summary>
        /// Keeps the caller's stored height across a fit pass.
        ///
        /// <para>A fit pass RETURNS the zero-height rect it was handed, not the fitted one.
        /// That is measured, not assumed: the pre-fix build logged this very return as
        /// <c>h=636</c> on a Layout pass whose content had already grown to 948, and the 948
        /// only appeared in the stored rect on a later pass. The fitted height therefore
        /// arrives on the NEXT event's return - in practice the same frame's Repaint - and
        /// that is the channel the whole scheme rides on.</para>
        ///
        /// <para>Handing the stale height back in the meantime is harmless because a Repaint
        /// never re-runs layout (<c>GUI.CallWindowDelegate</c> only calls
        /// <c>GUILayoutUtility.Layout</c> on a Layout event), so nothing re-forces the window
        /// before the fitted height has been stored. The same log proves the pickup beats the
        /// next Layout pass: that pass hands over <c>GUILayout.Height(stale)</c>, which WOULD
        /// force the window back - and the grown height stuck.</para>
        ///
        /// <para>What the stored rect must not become is zero, because it is not just a draw
        /// position: it is the hit rect behind the window's CAMERACONTROLS input lock and
        /// <c>ParsekUI.IsPointerOverOpenWindow</c>, which both require a positive height. x / y
        /// / width come from the RETURNED rect so nothing else the pass resolved is
        /// discarded.</para>
        /// </summary>
        internal static Rect KeepStoredHeightAcrossFitPass(Rect drawn, float storedHeight, bool releaseHeight)
        {
            if (!releaseHeight)
                return drawn;

            return new Rect(drawn.x, drawn.y, drawn.width, storedHeight);
        }

        /// <summary>
        /// Bookkeeping for the one-shot height-fit report: whether a fit is in flight, the
        /// height it started from, and how many passes are left to wait for it.
        /// </summary>
        internal struct HeightFitLogState
        {
            internal bool AwaitingFit;
            internal float HeightAtFitPass;
            internal int PassesRemaining;
        }

        /// <summary>The advanced state plus what to log for it.</summary>
        internal struct HeightFitLogStep
        {
            internal HeightFitLogState State;
            internal HeightFitLogOutcome Outcome;
        }

        /// <summary>
        /// Advances the height-fit report by one draw pass. Pure so the transition - not just
        /// the classification - is directly testable: getting the baseline captured a pass
        /// late would make every reported <c>was=</c> wrong, and dropping the awaiting guard
        /// would run the countdown forever.
        /// </summary>
        internal static HeightFitLogStep AdvanceHeightFitLog(
            HeightFitLogState state,
            bool fitPass,
            float currentHeight,
            int passBudget)
        {
            if (fitPass)
            {
                // The fit pass keeps the pre-fit height (see KeepStoredHeightAcrossFitPass),
                // so THIS height is the baseline the landed fit is compared against, and the
                // pass itself can never report anything.
                state.AwaitingFit = true;
                state.HeightAtFitPass = currentHeight;
                state.PassesRemaining = passBudget;
                return new HeightFitLogStep { State = state, Outcome = HeightFitLogOutcome.None };
            }

            if (!state.AwaitingFit)
                return new HeightFitLogStep { State = state, Outcome = HeightFitLogOutcome.None };

            state.PassesRemaining--;
            HeightFitLogOutcome outcome = ClassifyHeightFitLog(
                state.AwaitingFit, state.HeightAtFitPass, currentHeight, state.PassesRemaining);
            if (outcome != HeightFitLogOutcome.None)
                state.AwaitingFit = false;

            return new HeightFitLogStep { State = state, Outcome = outcome };
        }

        /// <summary>
        /// Decides what the pending height-fit should log this pass. <paramref name="passesRemaining"/>
        /// bounds the wait so a fit that changes nothing still reports once instead of
        /// leaving the request silently open.
        /// </summary>
        internal static HeightFitLogOutcome ClassifyHeightFitLog(
            bool awaitingFit,
            float heightAtFitPass,
            float currentHeight,
            int passesRemaining)
        {
            if (!awaitingFit)
                return HeightFitLogOutcome.None;

            if (!Mathf.Approximately(heightAtFitPass, currentHeight))
                return HeightFitLogOutcome.Applied;

            return passesRemaining <= 0
                ? HeightFitLogOutcome.NoChange
                : HeightFitLogOutcome.None;
        }
    }
}
