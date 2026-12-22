using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Parsek.Logistics;
using UnityEngine;

namespace Parsek
{
    /// <summary>What a press of the Route Trim window's buttons asks for (the seam names
    /// them too).</summary>
    internal enum RouteTrimPress
    {
        Apply = 0,
        CreatePaused = 1,
        CreateAndActivate = 2,
        Cancel = 3,
    }

    /// <summary>
    /// The Route Trim window (plan-route-loop-start-choice.md 2.7, owner rulings 2026-12-12):
    /// the recorded flight of one supply route as a column of sections with a Use checkbox
    /// each, so the player chooses where the route's loop starts and ends. Two forms:
    /// <list type="bullet">
    ///   <item><description>Trim (<c>"Parsek - Trim Route: &lt;route&gt;"</c>), opened from a
    ///     Paused route's Trim... button: Apply / Cancel; Apply runs
    ///     <see cref="RouteTrimService.Apply(Route, RouteTrimChoice, double, Game.Modes, Func{RouteEndpoint, string})"/>.</description></item>
    ///   <item><description>Create (<c>"Parsek - Create Route: &lt;name&gt;"</c>), opened from a
    ///     candidate's Create route button: every section ticked but the tail (only the part
    ///     that can be a route when the whole flight cannot), Create Paused /
    ///     Create and Activate / Cancel; it replaces the Create Supply Route confirm
    ///     dialog.</description></item>
    /// </list>
    /// The rows come from <see cref="RouteTrimService.BuildSections(Route)"/> once per open;
    /// a click runs the tick rules and recomputes the preview, never per frame. The frame
    /// is the log-table windows' (<see cref="LogTableWindowFrame"/>): header row, body box,
    /// the single-line hover strip above the buttons. One instance: opening it again
    /// retargets it. The texts are <see cref="RouteTrimPresentation"/>'s.
    /// </summary>
    internal class RouteTrimWindowUI : IRouteTrimWindow
    {
        private readonly ParsekUI parentUI;
        private readonly LogTableWindowFrame frame;
        // The Logistics window's create path (interval, toasts, caches, the activate branch),
        // handed in by ParsekWindowSet so this window does not name the Logistics window.
        // Returns null on success, else the sentence to show.
        private readonly Func<RouteCandidate, RouteTrimChoice, bool, string> createRoute;
        // Dirties the Logistics window's caches after a trim.
        private readonly Action onRouteTrimmed;

        internal const string WindowIdKey = "ParsekRouteTrim";
        private const string InputLockId = "Parsek_RouteTrimWindow";
        private const string LogName = "Route Trim window";

        internal const float DefaultWindowWidth = 980f;
        internal const float DefaultWindowHeight = 400f;
        internal const float MinWindowHeight = 240f;
        internal const float CascadeOffset = 120f;

        internal const float ColW_Use = 44f;
        internal const float ColW_Starts = 150f;
        internal const float ColW_Takes = 90f;
        internal const float ColW_Cargo = 320f;
        internal const float ButtonWidth = 160f;

        /// <summary>The skin's horizontal button margin (KSP reports L4/R4 for button, label,
        /// box, toggle and text field alike).</summary>
        internal const int SkinButtonMarginPx = ParsekUI.DefaultTableCellHorizontalMarginPx;

        /// <summary>How far a row's first cell sits inside the opaque window's edge, its
        /// margin included, per side: 14 px, the census reading behind
        /// <c>KerbalsWindowUI.MinWindowWidth</c> (same window style).</summary>
        internal const float WindowEdgeInsetPx = 14f;

        /// <summary>The narrowest window the button row still fits in: the trim form's
        /// Apply and Cancel (each <see cref="TrimFormButtonWidth"/> at the skin margin)
        /// with the two facing margins the flexible space between them keeps apart, plus
        /// the window edge inset on both sides: 2 * 14 + 2 * (2 * 160 + 4) + 2 * 4 = 684.
        /// The create form's three single-width buttons need less. Narrower, Cancel clipped
        /// at the right edge.</summary>
        internal const float MinWindowWidth =
            2f * WindowEdgeInsetPx
            + 2f * (2f * ButtonWidth + SkinButtonMarginPx)
            + 2f * SkinButtonMarginPx;

        /// <summary>The trim form's Apply and Cancel width: the create form's Create Paused
        /// and Create and Activate side by side, with the layout gap between them (the larger
        /// of the facing button margins, as GUILayout spaces two buttons).</summary>
        internal static float TrimFormButtonWidth(int leftButtonMarginRight, int rightButtonMarginLeft)
        {
            return 2f * ButtonWidth + Math.Max(leftButtonMarginRight, rightButtonMarginLeft);
        }

        // How often (realtime seconds) an open window re-checks that its target can still
        // be trimmed or created.
        internal const float CloseCheckIntervalSeconds = 0.5f;

        private bool isOpen;
        private Vector2 scrollPos;
        private RouteTrimWindowMode mode;
        private string routeId;
        private RouteCandidate candidate;
        private RecordingTree tree;
        private string name = "";
        private int cadence = 1;
        private RouteTrimSectionSet sections = new RouteTrimSectionSet();
        private bool[] ticks = new bool[0];
        private RouteTrimChoice currentChoice;
        private List<RouteTrimRowView> rowViews = new List<RouteTrimRowView>();
        private RouteTrimSelection selection;
        private RouteTrimPreview preview;
        private string nowLine;
        private string resultLine;
        private bool resultRefused;
        private string warningLine;
        private string confirmReason;
        // A press the service refused, shown in place of the result line until the next tick.
        private string pressRefusal;
        private float nextCloseCheckRealtime;

        private readonly TooltipEchoBox tooltipEcho =
            new TooltipEchoBox(TooltipEchoBox.DefaultSpacing, TooltipEchoBox.SingleLine);

        private GUIStyle bodyCellLabel;
        private GUIStyle bodyCellLabelSource;
        private GUIStyle mutedCellLabel;
        // The Cargo column wraps: its text (every resource a stop loads or delivers) is the
        // one cell that outgrows its column, and a clipped cargo list hid part of the load.
        private GUIStyle cargoCellLabel;
        private GUIStyle mutedCargoCellLabel;
        private GUIStyle textLine;
        private GUIStyle mutedLine;
        private GUIStyle warningLineStyle;
        private GUIStyle refusalLineStyle;

        internal RouteTrimWindowUI(ParsekUI parentUI,
            Func<RouteCandidate, RouteTrimChoice, bool, string> createRoute, Action onRouteTrimmed)
        {
            this.parentUI = parentUI;
            this.createRoute = createRoute;
            this.onRouteTrimmed = onRouteTrimmed;
            frame = new LogTableWindowFrame(WindowIdKey, InputLockId, LogName, "RouteTrim",
                MinWindowWidth, MinWindowHeight);
        }

        public bool IsOpen
        {
            get { return isOpen; }
            set { isOpen = value; }
        }

        // ------------------------------------------------------------------ seam reads

        internal Rect WindowRectForTesting
        {
            get { return frame.WindowRect; }
            set { frame.WindowRect = value; }
        }

        internal RouteTrimWindowMode ModeForTesting => mode;
        internal string TargetIdForTesting => mode == RouteTrimWindowMode.Trim ? routeId
            : mode == RouteTrimWindowMode.Create ? tree?.Id : null;
        internal string TitleForTesting => RouteTrimPresentation.BuildTitle(mode, name);
        internal int RowCountForTesting => sections?.Rows != null ? sections.Rows.Count : 0;
        internal string TicksTokenForTesting => RouteTrimPresentation.TicksToken(ticks);
        internal string TickableTokenForTesting
        {
            get
            {
                var t = new bool[rowViews.Count];
                for (int i = 0; i < t.Length; i++) t[i] = rowViews[i].Tickable;
                return RouteTrimPresentation.TicksToken(t);
            }
        }
        internal bool ConfirmEnabledForTesting => confirmReason == null;
        internal string ConfirmReasonForTesting => confirmReason;
        internal string NowLineForTesting => nowLine;
        internal string ResultLineForTesting => pressRefusal ?? resultLine;
        internal string WarningLineForTesting => warningLine;
        internal string ChoiceForTesting => selection.Ok ? RouteTrimChoice.Describe(selection.Choice) : null;

        internal static string BuildWindowTitle(RouteTrimWindowMode forMode, string targetName)
            => RouteTrimPresentation.BuildTitle(forMode, targetName);

        internal static Rect DefaultWindowRect(Rect mainWindowRect)
            => LogTableWindowFrame.DefaultRect(mainWindowRect, CascadeOffset, DefaultWindowWidth, DefaultWindowHeight);

        // ------------------------------------------------------------------ open

        /// <summary>
        /// Opens the trim form on a stored route (its Trim... button and the seam's
        /// <c>op=target window=routetrim route=</c>). Refuses, leaving the window as it was,
        /// with the route missing or any <see cref="RouteTrimService.ApplyGate"/> token or a
        /// sections refusal. Returns the refusal token, or null when it opened.
        /// </summary>
        internal string OpenForRoute(string targetRouteId)
        {
            if (!RouteStore.TryGetRoute(targetRouteId, out Route route) || route == null)
            {
                ParsekLog.Info("UI", $"Route Trim window open refused: route={targetRouteId ?? "<null>"} " +
                    $"reason={RouteTrimRefusals.RouteMissing}");
                return RouteTrimRefusals.RouteMissing;
            }
            string gate = RouteTrimService.LiveApplyGate(route);
            if (gate != null)
            {
                ParsekLog.Info("UI", $"Route Trim window open refused: route={route.Id} reason={gate}");
                return gate;
            }
            RouteTrimSectionSet built = RouteTrimService.BuildSections(route);
            if (built.Refusal != null)
            {
                ParsekLog.Info("UI", $"Route Trim window open refused: route={route.Id} reason={built.Refusal}");
                return built.Refusal;
            }
            ResetTarget();
            mode = RouteTrimWindowMode.Trim;
            routeId = route.Id;
            name = route.Name ?? "";
            tree = RouteTreeGuard.FindCommittedTree(route.BackingMissionTreeId);
            cadence = route.CadenceMultiplier > 0 ? route.CadenceMultiplier : 1;
            currentChoice = RouteTrimService.CurrentChoice(route);
            SetSections(built);
            RouteTrimPreview now = RouteTrimService.Preview(tree, currentChoice, cadence, EndpointName,
                RouteAnalysisLogMode.Quiet, CurrentMode());
            nowLine = RouteTrimPresentation.SummaryLine(RouteTrimPresentation.NowPrefix, now,
                StructureListWindowUI.ResolvePartTitle,
                RouteTrimPresentation.DockedClause(sections.Rows, now, EndpointName));
            Recompute();
            MarkOpen();
            ParsekLog.Info("UI", $"Route Trim window opened: mode=trim route={route.Id} name='{name}' " +
                $"rows={sections.Rows.Count} ticks={RouteTrimPresentation.TicksToken(ticks)} " +
                $"current=[{RouteTrimChoice.Describe(currentChoice)}]");
            return null;
        }

        /// <summary>
        /// Opens the create form on a candidate (its Create route button and the seam's
        /// <c>op=target window=routetrim mission=</c>): every section ticked but the tail, or,
        /// for a flight only a part of which can be a route, that part.
        /// Refuses with the sections' refusal token; returns null when it opened.
        /// </summary>
        internal string OpenForCandidate(RouteCandidate target)
        {
            if (target?.Tree == null || target.Analysis == null)
            {
                ParsekLog.Warn("UI", "Route Trim window open refused: null candidate/analysis/tree");
                return RouteTrimRefusals.SourceMissing;
            }
            RouteAnalysisResult whole = target.OfferedTrim == null
                ? target.Analysis
                : RouteAnalysisEngine.AnalyzeTree(target.Tree, RouteAnalysisLogMode.Quiet);
            RouteTrimSectionSet built = RouteTrimService.BuildSections(target.Tree, whole, target.OfferedTrim);
            if (built.Refusal != null)
            {
                ParsekLog.Info("UI", $"Route Trim window open refused: tree={target.Tree.Id} reason={built.Refusal}");
                return built.Refusal;
            }
            ResetTarget();
            mode = RouteTrimWindowMode.Create;
            candidate = target;
            tree = target.Tree;
            cadence = 1;
            name = RouteCreationService.ResolveDefaultName(target, out _, out _) ?? "";
            SetSections(built);
            Recompute();
            MarkOpen();
            ParsekLog.Info("UI", $"Route Trim window opened: mode=create tree={tree.Id} name='{name}' " +
                $"rows={sections.Rows.Count} ticks={RouteTrimPresentation.TicksToken(ticks)} " +
                $"offered=[{(target.OfferedTrim == null ? "whole" : RouteTrimChoice.Describe(target.OfferedTrim))}]");
            return null;
        }

        private void ResetTarget()
        {
            mode = RouteTrimWindowMode.None;
            routeId = null;
            candidate = null;
            tree = null;
            name = "";
            cadence = 1;
            currentChoice = null;
            nowLine = null;
            pressRefusal = null;
            scrollPos = Vector2.zero;
        }

        private void SetSections(RouteTrimSectionSet built)
        {
            sections = built ?? new RouteTrimSectionSet();
            ticks = RouteTrimService.NormalizeTicks(sections.Rows, RouteTrimService.TicksOf(sections.Rows), -1);
        }

        private void MarkOpen()
        {
            isOpen = true;
            nextCloseCheckRealtime = 0f;
        }

        // ------------------------------------------------------------------ ticks

        /// <summary>
        /// A click on row <paramref name="index"/>'s box: refused (logged) when the box
        /// cannot be clicked, else flips it, runs the tick rules and recomputes the preview.
        /// Returns whether the ticks changed.
        /// </summary>
        internal bool ClickRow(int index)
        {
            if (!RouteTrimService.IsTickable(sections.Rows, ticks, index))
            {
                ParsekLog.Verbose("UI", $"Route Trim window: row={index} not tickable, click ignored");
                return false;
            }
            var next = (bool[])ticks.Clone();
            next[index] = !next[index];
            ticks = RouteTrimService.NormalizeTicks(sections.Rows, next, index);
            pressRefusal = null;
            Recompute();
            ParsekLog.Info("UI", $"Route Trim window tick: row={index} now={(ticks[index] ? "ticked" : "unticked")} " +
                $"ticks={RouteTrimPresentation.TicksToken(ticks)} " +
                $"{(selection.Ok ? "choice=[" + RouteTrimChoice.Describe(selection.Choice) + "]" : "refused=" + selection.Refusal)}");
            return true;
        }

        /// <summary>
        /// The seam's tick: sets row <paramref name="index"/> to <paramref name="state"/>
        /// the way a click does. A row already in that state is a no-op success; a box that
        /// cannot be clicked is refused with a reason token.
        /// </summary>
        internal bool TryTickRowForTesting(int index, bool state, out string refusal)
        {
            refusal = null;
            if (!isOpen || mode == RouteTrimWindowMode.None)
            {
                refusal = "routetrim-not-open";
                return false;
            }
            if (index < 0 || index >= ticks.Length)
            {
                refusal = "row-out-of-range";
                return false;
            }
            if (ticks[index] == state)
                return true;
            if (!ClickRow(index))
            {
                refusal = "row-not-tickable";
                return false;
            }
            return true;
        }

        private void Recompute()
        {
            selection = RouteTrimService.SelectionToChoice(sections.Rows, ticks);
            preview = selection.Ok
                ? RouteTrimService.Preview(tree, selection.Choice, cadence, EndpointName,
                    RouteAnalysisLogMode.Quiet, CurrentMode())
                : null;
            resultLine = RouteTrimPresentation.ResultLine(mode, selection, preview,
                StructureListWindowUI.ResolvePartTitle, out resultRefused,
                RouteTrimPresentation.DockedClause(sections.Rows, preview, EndpointName));
            warningLine = resultRefused ? null : RouteTrimPresentation.WarningLine(selection.Choice, preview,
                MiningBodyName(), StructureListWindowUI.ResolvePartTitle)
                ?? RouteTrimPresentation.KeptStayLine(sections.Rows, preview, EndpointName);
            confirmReason = RouteTrimPresentation.ConfirmDisabledReason(mode, selection, preview, currentChoice);
            // After the preview: the start depot row reads what the previewed route takes.
            rowViews = RouteTrimPresentation.BuildRows(sections.Rows, ticks, EndpointName,
                StructureListWindowUI.ResolvePartTitle, MissionProfileWindowUI.FormatDate, preview);
        }

        private string MiningBodyName()
        {
            for (int i = 0; i < ticks.Length && i < sections.Rows.Count; i++)
            {
                if (!ticks[i])
                    continue;
                return sections.Rows[i].Kind == RouteTrimSectionKind.Mining ? sections.Rows[i].BodyName : null;
            }
            return null;
        }

        // ------------------------------------------------------------------ presses

        /// <summary>
        /// A press of one of the window's buttons (the IMGUI click and the seam). Cancel
        /// closes. Apply / Create are refused when the form is the other kind or the
        /// button is greyed; a service refusal keeps the window open with its sentence.
        /// Returns whether the press did what it names; <paramref name="refusal"/> says why
        /// not.
        /// </summary>
        internal bool Press(RouteTrimPress which, out string refusal)
        {
            refusal = null;
            if (!isOpen || mode == RouteTrimWindowMode.None)
            {
                refusal = "routetrim-not-open";
                return false;
            }
            if (which == RouteTrimPress.Cancel)
            {
                ParsekLog.Verbose("UI", $"Route Trim window cancelled: mode={mode} target={TargetIdForTesting ?? "<none>"}");
                Close();
                return true;
            }
            bool isApply = which == RouteTrimPress.Apply;
            if (isApply != (mode == RouteTrimWindowMode.Trim))
            {
                refusal = "press-wrong-mode";
                return false;
            }
            if (confirmReason != null)
            {
                refusal = "press-greyed";
                return false;
            }
            return isApply ? PressApply(out refusal) : PressCreate(which == RouteTrimPress.CreateAndActivate, out refusal);
        }

        private bool PressApply(out string refusal)
        {
            refusal = null;
            if (RewatchEditLock.RefuseEdit("route-trim-apply"))
            {
                refusal = "rewatch-locked";
                return false;
            }
            if (!RouteStore.TryGetRoute(routeId, out Route route) || route == null)
            {
                refusal = RouteTrimRefusals.RouteMissing;
                Close();
                return false;
            }
            RouteTrimApplyOutcome outcome = RouteTrimService.Apply(route, selection.Choice, CurrentUT(),
                CurrentMode(), EndpointName);
            if (!outcome.Applied)
            {
                refusal = outcome.RefusalDetail ?? outcome.Refusal ?? "trim-refused";
                pressRefusal = outcome.Sentence ?? RouteTrimRefusals.UnknownSentence;
                ParsekLog.Info("UI", $"Route Trim window Apply refused: route={route.Id} reason={refusal}");
                return false;
            }
            onRouteTrimmed?.Invoke();
            ParsekLog.Info("UI", $"Route Trim window Apply: route={route.Id} name='{route.Name}' " +
                $"choice=[{RouteTrimChoice.Describe(selection.Choice)}]");
            Close();
            return true;
        }

        private bool PressCreate(bool activate, out string refusal)
        {
            refusal = null;
            RouteCandidate cand = candidate;
            RouteTrimChoice trim = RouteTrimChoice.IsDefaultChoice(selection.Choice) ? null : selection.Choice;
            string sentence = createRoute != null
                ? createRoute(cand, trim, activate)
                : RouteTrimRefusals.UnknownSentence;
            if (sentence != null)
            {
                refusal = "create-refused";
                pressRefusal = sentence;
                ParsekLog.Info("UI", $"Route Trim window Create refused: tree={cand?.Tree?.Id ?? "<null>"} " +
                    $"activate={activate} sentence='{sentence}'");
                return false;
            }
            ParsekLog.Info("UI", $"Route Trim window Create: tree={cand?.Tree?.Id ?? "<null>"} activate={activate} " +
                $"choice=[{RouteTrimChoice.Describe(trim)}]");
            Close();
            return true;
        }

        // ------------------------------------------------------------------ close

        private void Close()
        {
            isOpen = false;
            ReleaseInputLock();
            ParsekLog.Verbose("UI", $"Route Trim window closed: mode={mode} target={TargetIdForTesting ?? "<none>"}");
        }

        /// <summary>Closes an open form whose target can no longer be trimmed or created:
        /// a trim form on any <see cref="RouteTrimService.LiveApplyGate"/> token (deleted,
        /// dormant, left Paused, a run under way, mission gone), a create form whose mission
        /// is gone. Throttled to <see cref="CloseCheckIntervalSeconds"/>.</summary>
        private void CloseIfTargetGone()
        {
            float now = Time.realtimeSinceStartup;
            if (now < nextCloseCheckRealtime)
                return;
            nextCloseCheckRealtime = now + CloseCheckIntervalSeconds;
            string why = null;
            if (mode == RouteTrimWindowMode.Trim)
            {
                RouteStore.TryGetRoute(routeId, out Route route);
                string gate = route == null ? RouteTrimRefusals.RouteMissing : RouteTrimService.LiveApplyGate(route);
                if (RouteTrimPresentation.ShouldCloseTrimForm(gate))
                    why = gate;
            }
            else if (mode == RouteTrimWindowMode.Create)
            {
                if (tree == null || RouteTreeGuard.FindCommittedTree(tree.Id) == null)
                    why = RouteTrimRefusals.SourceMissing;
            }
            if (why == null)
                return;
            ParsekLog.Info("UI", $"Route Trim window closed: mode={mode} target={TargetIdForTesting ?? "<none>"} reason={why}");
            Close();
        }

        // ------------------------------------------------------------------ draw

        public void DrawIfOpen(Rect mainWindowRect)
        {
            if (!isOpen)
            {
                ReleaseInputLock();
                return;
            }
            if (Event.current != null && Event.current.type == EventType.Layout)
                CloseIfTargetGone();
            if (!isOpen)
                return;
            frame.Draw(parentUI, DefaultWindowRect(mainWindowRect), BuildWindowTitle(mode, name), DrawWindow);
        }

        public void ReleaseInputLock()
        {
            frame.ReleaseInputLock();
        }

        private void EnsureStyles()
        {
            GUIStyle sharedCell = parentUI.GetTableCellStyle();
            if (bodyCellLabel != null && ReferenceEquals(bodyCellLabelSource, sharedCell))
                return;
            bodyCellLabel = new GUIStyle(sharedCell)
            {
                padding = new RectOffset(sharedCell.padding.left, sharedCell.padding.right, 0, 0),
                wordWrap = false,
                clipping = TextClipping.Clip,
            };
            bodyCellLabelSource = sharedCell;
            mutedCellLabel = new GUIStyle(bodyCellLabel) { normal = { textColor = ParsekUI.MutedTextColor } };
            cargoCellLabel = new GUIStyle(bodyCellLabel) { wordWrap = true };
            mutedCargoCellLabel = new GUIStyle(mutedCellLabel) { wordWrap = true };
            textLine = new GUIStyle(GUI.skin.label) { wordWrap = true };
            mutedLine = new GUIStyle(textLine) { normal = { textColor = ParsekUI.MutedTextColor } };
            warningLineStyle = new GUIStyle(textLine) { normal = { textColor = ParsekUI.CountdownTextColor } };
            refusalLineStyle = new GUIStyle(textLine)
            {
                normal = { textColor = ParsekUI.StatusColor(ParsekUI.StatusColorKind.Yellow) }
            };
        }

        private void DrawWindow(int windowID)
        {
            EnsureStyles();
            GUILayout.Space(ParsekUI.WindowContentTopGapPx);
            DrawTable();
            DrawResultLines();
            // After the rows and the buttons' hovers are known, directly above the buttons.
            tooltipEcho.Draw();
            DrawButtons();
            frame.DrawResizeHandleAndDrag();
        }

        private void DrawTable()
        {
            GUILayout.BeginVertical(parentUI.GetTableBodyBoxStyle(), GUILayout.ExpandHeight(true));
            GUIStyle header = parentUI.GetColumnHeaderStyle();
            GUILayout.BeginHorizontal(parentUI.GetTableHeaderRowStyle());
            GUILayout.Label(RouteTrimPresentation.UseHeader, header, GUILayout.Width(ColW_Use));
            GUILayout.Label(RouteTrimPresentation.SectionHeader, header, GUILayout.ExpandWidth(true));
            GUILayout.Label(RouteTrimPresentation.StartsHeader, header, GUILayout.Width(ColW_Starts));
            GUILayout.Label(RouteTrimPresentation.TakesHeader, header, GUILayout.Width(ColW_Takes));
            GUILayout.Label(RouteTrimPresentation.CargoHeader, header, GUILayout.Width(ColW_Cargo));
            GUILayout.EndHorizontal();
            scrollPos = GUILayout.BeginScrollView(scrollPos, false, true,
                GUI.skin.horizontalScrollbar, GUI.skin.verticalScrollbar,
                parentUI.GetTableScrollViewStyle(), GUILayout.ExpandHeight(true));
            if (rowViews.Count == 0)
            {
                GUILayout.BeginHorizontal(parentUI.GetTableRowStyle());
                GUILayout.Label(LogTableWindowFrame.EmptyNoTargetText, mutedCellLabel);
                GUILayout.EndHorizontal();
            }
            int clicked = -1;
            for (int i = 0; i < rowViews.Count; i++)
            {
                if (DrawRow(rowViews[i]))
                    clicked = i;
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
            // Applied after the rows, so one frame's Layout and Repaint draw the same rows.
            if (clicked >= 0 && !RewatchEditLock.RefuseEdit("route-trim-tick"))
                ClickRow(clicked);
        }

        private bool DrawRow(RouteTrimRowView row)
        {
            GUIStyle cell = row.Greyed ? mutedCellLabel : bodyCellLabel;
            GUILayout.BeginHorizontal(parentUI.GetTableRowStyle());
            bool rewatchLocked = RewatchEditLock.IsLocked;
            bool live = row.HasBox && row.Tickable && !rewatchLocked;
            bool now = row.Ticked;
            if (row.HasBox)
            {
                bool prev = GUI.enabled;
                GUI.enabled = prev && live;
                now = GUILayout.Toggle(row.Ticked, new GUIContent("", live ? row.Hover : null),
                    GUILayout.Width(ColW_Use));
                GUI.enabled = prev;
                DisabledHoverEcho.CarryLastControl(live,
                    RewatchEditLock.ReasonFirst(rewatchLocked, row.DisabledReason ?? row.Hover));
            }
            else
            {
                // A grey line (docked time, the tail) has no box at all (R15), only its hover.
                GUILayout.Label(new GUIContent("", row.Hover), cell, GUILayout.Width(ColW_Use));
            }
            GUILayout.Label(new GUIContent(row.Label ?? "", row.Hover), cell,
                GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true));
            GUILayout.Label(new GUIContent(row.Starts ?? "", row.Hover), cell, GUILayout.Width(ColW_Starts));
            GUILayout.Label(new GUIContent(row.Takes ?? "", row.Hover), cell, GUILayout.Width(ColW_Takes));
            GUILayout.Label(new GUIContent(row.Cargo ?? "", row.Hover),
                row.Greyed ? mutedCargoCellLabel : cargoCellLabel, GUILayout.Width(ColW_Cargo));
            GUILayout.EndHorizontal();
            return live && now != row.Ticked;
        }

        private void DrawResultLines()
        {
            if (!string.IsNullOrEmpty(nowLine))
                GUILayout.Label(nowLine, textLine);
            if (pressRefusal != null)
                GUILayout.Label(pressRefusal, refusalLineStyle);
            else if (!string.IsNullOrEmpty(resultLine))
                GUILayout.Label(resultLine, resultRefused ? refusalLineStyle : textLine);
            if (pressRefusal == null && !string.IsNullOrEmpty(warningLine))
                GUILayout.Label(warningLine, warningLineStyle);
            string hint = RouteTrimPresentation.HintLine(mode);
            if (!string.IsNullOrEmpty(hint))
                GUILayout.Label(hint, mutedLine);
        }

        private void DrawButtons()
        {
            RectOffset margin = GUI.skin.button.margin;
            float cancelWidth = ButtonWidth;
            GUILayout.BeginHorizontal();
            if (mode == RouteTrimWindowMode.Trim)
            {
                cancelWidth = TrimFormButtonWidth(margin.right, margin.left);
                DrawConfirmButton(RouteTrimPress.Apply, RouteTrimPresentation.ApplyLabel,
                    RouteTrimPresentation.ApplyTooltip, cancelWidth);
            }
            else if (mode == RouteTrimWindowMode.Create)
            {
                DrawConfirmButton(RouteTrimPress.CreatePaused, RouteTrimPresentation.CreatePausedLabel,
                    RouteTrimPresentation.CreatePausedTooltip, ButtonWidth);
                DrawConfirmButton(RouteTrimPress.CreateAndActivate, RouteTrimPresentation.CreateActivateLabel,
                    RouteTrimPresentation.CreateActivateTooltip, ButtonWidth);
            }
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(new GUIContent(RouteTrimPresentation.CancelLabel,
                    RouteTrimPresentation.CancelTooltip), GUILayout.Width(cancelWidth)))
                Press(RouteTrimPress.Cancel, out _);
            GUILayout.EndHorizontal();
        }

        private void DrawConfirmButton(RouteTrimPress which, string label, string tooltip, float width)
        {
            bool rewatchLocked = RewatchEditLock.IsLocked;
            bool live = confirmReason == null && !rewatchLocked;
            bool prev = GUI.enabled;
            GUI.enabled = prev && live;
            bool clicked = GUILayout.Button(new GUIContent(label, live ? tooltip : null),
                GUILayout.Width(width));
            GUI.enabled = prev;
            DisabledHoverEcho.CarryLastControl(live, RewatchEditLock.ReasonFirst(rewatchLocked, confirmReason));
            if (clicked && live)
                Press(which, out _);
        }

        // ------------------------------------------------------------------ live reads

        /// <summary>A stop's name: the live vessel's name when it is loaded or on rails,
        /// else null (the presentation then names its place).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string EndpointName(RouteEndpoint endpoint)
        {
            if (endpoint.VesselPersistentId == 0u)
                return null;
            try
            {
                if (FlightGlobals.fetch != null
                    && FlightGlobals.FindVessel(endpoint.VesselPersistentId, out Vessel found)
                    && found != null)
                    return found.vesselName;
            }
            catch
            {
                // Best-effort name only; the place covers a miss.
            }
            return null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double CurrentUT()
        {
            try { return Planetarium.GetUniversalTime(); }
            catch { return 0.0; }
        }

        private static Game.Modes CurrentMode()
        {
            return HighLogic.CurrentGame != null ? HighLogic.CurrentGame.Mode : Game.Modes.SANDBOX;
        }
    }
}
