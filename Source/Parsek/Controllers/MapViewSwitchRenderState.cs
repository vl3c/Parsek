using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>What the map-view switch refresh does to the new active vessel's orbit renderer.</summary>
    internal enum MapViewSwitchRendererAction
    {
        None,
        Restore,
    }

    /// <summary>
    /// The new active vessel's map icon after a vessel switch made while the map view is open
    /// (todo SPAWNED-VESSEL-NO-MAP-ICON-AFTER-SWITCH). Stock <c>Vessel.MakeActive</c> runs
    /// <c>AttachPatchedConicsSolver</c>; below the Tracking Station level that unlocks patched
    /// conics (a level-0 career, `GetOrbitDisplayMode` = AllOrbits) it sets the renderer's
    /// <c>drawNodes</c> false, and <c>OrbitRendererBase.CanDrawAnyIcons</c> then hides the vessel
    /// icon and its Ap / Pe. Only map entry (<c>MapView.enterMapView</c>) sets <c>drawNodes</c>
    /// true again, so after a switch made in map view the vessel had no icon until the player
    /// left and re-entered the map. Parsek switches in map view on the player's behalf (the far
    /// watch's end-spawn switch and hand-back, the watch end's deferred switch), so on every
    /// <c>onVesselChange</c> made in map view the new active vessel gets the state stock's map
    /// entry gives it: <c>drawNodes</c> true, and a renderer left OFF without patched conics
    /// back on <c>REDRAW_AND_RECALCULATE</c>. With patched conics attached stock already set
    /// <c>drawNodes</c> true and its conic renderer draws the line, so nothing changes.
    /// </summary>
    internal static class MapViewSwitchRenderState
    {
        private const string Tag = "Flight";
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>
        /// Pure: what the switch refresh does. <paramref name="drawModeOff"/> is the renderer's
        /// <c>drawMode == OFF</c>; <paramref name="restoreDrawNodes"/> and
        /// <paramref name="restoreDrawMode"/> name the fields to set, <paramref name="reason"/>
        /// the outcome.
        /// </summary>
        internal static MapViewSwitchRendererAction Decide(bool mapEnabled, bool hasRenderer,
            bool ghostOrDrone, bool patchedConicsAttached, bool drawNodes, bool drawModeOff,
            out bool restoreDrawNodes, out bool restoreDrawMode, out string reason)
        {
            restoreDrawNodes = false;
            restoreDrawMode = false;
            if (!mapEnabled) { reason = "map-off"; return MapViewSwitchRendererAction.None; }
            if (ghostOrDrone) { reason = "ghost-or-drone"; return MapViewSwitchRendererAction.None; }
            if (!hasRenderer) { reason = "no-renderer"; return MapViewSwitchRendererAction.None; }
            if (patchedConicsAttached) { reason = "patched-conics"; return MapViewSwitchRendererAction.None; }
            restoreDrawNodes = !drawNodes;
            restoreDrawMode = drawModeOff;
            if (!restoreDrawNodes && !restoreDrawMode)
            {
                reason = "already-drawn";
                return MapViewSwitchRendererAction.None;
            }
            reason = restoreDrawNodes ? "nodes-hidden-by-switch" : "line-off";
            return MapViewSwitchRendererAction.Restore;
        }

        /// <summary>The one line a switch made in map view writes (positive, greppable).</summary>
        internal static string FormatLine(uint pid, string vesselName, MapViewSwitchRendererAction action,
            string reason, bool drawNodesBefore, bool drawNodesAfter, string drawModeBefore, string drawModeAfter,
            bool patchedConicsAttached, string drawIcons, string context)
        {
            return string.Format(ic,
                "Map view switch: active vessel map state pid={0} vessel='{1}' action={2} reason={3} " +
                "drawNodes={4}->{5} drawMode={6}->{7} patchedConics={8} drawIcons={9} context={10}",
                pid, vesselName ?? "(null)", action, reason ?? "(none)", drawNodesBefore, drawNodesAfter,
                drawModeBefore ?? "(none)", drawModeAfter ?? "(none)", patchedConicsAttached,
                drawIcons ?? "(none)", context ?? "(none)");
        }

        /// <summary>
        /// Live: runs from <c>ParsekFlight.OnVesselSwitchComplete</c> (stock fires
        /// <c>onVesselChange</c> right after <c>MakeActive</c>), which passes whether the vessel
        /// is a ghost map vessel or the far-watch drone (this type reads no Parsek store, so it
        /// stays out of the type knot). Writes nothing outside map view.
        /// </summary>
        internal static void ApplyAfterVesselChange(Vessel newVessel, bool ghostOrDrone, string context)
        {
            if (ReferenceEquals(newVessel, null))
                return;
            try
            {
                ApplyAfterVesselChangeCore(newVessel, ghostOrDrone, context);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Map view switch: refresh threw " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ApplyAfterVesselChangeCore(Vessel v, bool ghostOrDrone, string context)
        {
            bool mapEnabled = MapView.MapIsEnabled;
            if (!mapEnabled)
                return;
            OrbitRenderer renderer = v.orbitRenderer;
            bool hasRenderer = renderer != null;
            bool patched = v.PatchedConicsAttached;
            bool drawNodesBefore = hasRenderer && renderer.drawNodes;
            OrbitRendererBase.DrawMode modeBefore = hasRenderer
                ? renderer.drawMode
                : OrbitRendererBase.DrawMode.OFF;
            MapViewSwitchRendererAction action = Decide(mapEnabled, hasRenderer, ghostOrDrone, patched,
                drawNodesBefore, modeBefore == OrbitRendererBase.DrawMode.OFF,
                out bool restoreNodes, out bool restoreMode, out string reason);
            if (ghostOrDrone)
                return;
            if (action == MapViewSwitchRendererAction.Restore)
            {
                if (restoreNodes)
                    renderer.drawNodes = true;
                if (restoreMode)
                    renderer.drawMode = OrbitRendererBase.DrawMode.REDRAW_AND_RECALCULATE;
            }
            ParsekLog.Info(Tag, FormatLine(v.persistentId, v.vesselName, action, reason, drawNodesBefore,
                hasRenderer && renderer.drawNodes, hasRenderer ? modeBefore.ToString() : null,
                hasRenderer ? renderer.drawMode.ToString() : null, patched,
                hasRenderer ? renderer.drawIcons.ToString() : null, context));
        }
    }
}
