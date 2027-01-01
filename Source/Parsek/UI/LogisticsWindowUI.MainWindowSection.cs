using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using UnityEngine;

namespace Parsek
{
    // The Logistics window's part of the MAIN Parsek window: the Logistics launcher, or the
    // Supply Route candidate banner in its place while one is pending, drawn by
    // ParsekUI.DrawWindow between the Missions and Kerbals launchers. It lives here because the window owns the route prompt and the
    // route store reads it draws. Its tooltips echo in the MAIN window's strip, so
    // TooltipEchoBudgetTests budgets this file at the main window's width, not this window's.
    internal partial class LogisticsWindowUI
    {
        public void DrawMainWindowSection(UiComplexityMode complexity)
        {
            // The button that opens the window tints red when any route is hard-broken
            // (EndpointLost / MissingSourceRecording / SourceChanged) or a running route has
            // lost an end (its status stays Active), so a problem is visible without opening
            // the window. The route count is only for the broken-tint diagnostic log.
            IReadOnlyList<Route> logisticsRoutes = RouteStore.CommittedRoutes;
            int logisticsRouteCount = logisticsRoutes != null ? logisticsRoutes.Count : 0;
            bool anyLogisticsBroken = LogisticsButtonState.AnyRouteHardBroken(
                logisticsRoutes != null
                    ? logisticsRoutes.Select(r => r.Status)
                    : Enumerable.Empty<RouteStatus>())
                || RouteLostEnd.Any(logisticsRoutes, TryGetCurrentUT());
            if (anyLogisticsBroken)
            {
                ParsekLog.VerboseRateLimited("UI", "logistics-button-broken-tint",
                    string.Format(CultureInfo.InvariantCulture,
                        "Logistics button broken-state tint applied (routeCount={0})",
                        logisticsRouteCount));
            }

            // --- M6 Record-Supply-Run helper banner ---
            // Non-blocking prompt armed by RouteRunPrompt at commit time when an
            // eligible route candidate landed. Drawn here (the main window)
            // rather than as a modal so it never interrupts gameplay - the
            // commit-time ScreenMessage announces it while the window is
            // closed, and this banner carries the Open / Dismiss actions.
            // Its Open Logistics stands in for the launcher below, which is not drawn while
            // the banner is (owner, 2027-01-01). Latched before the buttons: both clear the
            // prompt in the pass that handles the click, and that pass must go on drawing the
            // controls its Layout laid out.
            bool bannerDrawn = false;
            if (RouteRunPrompt.HasPendingPrompt)
            {
                // Staleness guard (cheap id-membership only): dismissed
                // elsewhere (Logistics window row button) drops the banner.
                // Cleared ONLY on the Layout event so the same frame's Repaint
                // pass sees the identical control count (IMGUI stability).
                if (Event.current.type == EventType.Layout
                    && RouteStore.IsCandidateDismissed(RouteRunPrompt.PendingPromptTreeId))
                {
                    RouteRunPrompt.ClearPendingPrompt("dismissed-elsewhere");
                }
                bannerDrawn = RouteRunPrompt.HasPendingPrompt;
                if (bannerDrawn)
                {
                    GUILayout.Label(
                        $"Supply Route candidate:\n'{RouteRunPrompt.PendingPromptLabel ?? "<unnamed>"}'",
                        GUI.skin.box, GUILayout.ExpandWidth(true));
                    GUILayout.BeginHorizontal();
                    if (DrawOpenButton("Open Logistics", anyLogisticsBroken))
                    {
                        IsOpen = true;
                        ParsekLog.Info("UI",
                            $"RouteRunPrompt banner: Open Logistics clicked tree={RouteRunPrompt.PendingPromptTreeId}");
                        RouteRunPrompt.ClearPendingPrompt("opened-logistics");
                    }
                    if (RewatchEditLock.Button("logistics-banner-dismiss", new GUIContent(
                        "Dismiss",
                        "Hides it; undo in Logistics > Hidden missions.")))
                    {
                        // Dismiss here also dismisses the candidate (the tree
                        // leaves the Logistics Candidates section; reversible
                        // from its "Hidden missions (N)" subsection).
                        RouteStore.DismissCandidateTree(
                            RouteRunPrompt.PendingPromptTreeId, RouteRunPrompt.PendingPromptLabel);
                        RouteRunPrompt.ClearPendingPrompt("dismissed-from-banner");
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.Space(ParsekUI.SpacingSmall);
                }
            }

            // --- Logistics (v0, available in both Flight and KSC) ---
            // Grouped with Timeline + Recordings as the primary navigation set.
            // The label is just "Logistics" (no live count).
            if (!bannerDrawn
                && UiSurfaceVisibility.IsVisible(UiSurface.MainButtonLogistics, complexity)
                && DrawOpenButton("Logistics", anyLogisticsBroken))
            {
                IsOpen = !IsOpen;
                ParsekLog.Verbose("UI",
                    $"Logistics window toggled: {(IsOpen ? "open" : "closed")}");
            }
        }

        // The main window's one button for this window, red with the reason in its hover while
        // a route is broken.
        private static bool DrawOpenButton(string label, bool anyRouteBroken)
        {
            Color prevColor = GUI.color;
            if (anyRouteBroken)
                GUI.color = ParsekUI.StatusColor(ParsekUI.StatusColorKind.Red);
            try
            {
                return GUILayout.Button(new GUIContent(
                    label, LogisticsButtonState.Tooltip(anyRouteBroken)));
            }
            finally
            {
                GUI.color = prevColor;
            }
        }
    }
}
