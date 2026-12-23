using System.Runtime.CompilerServices;
using HarmonyLib;
using KSP.UI.Screens.Mapview;

namespace Parsek.Patches
{
    /// <summary>
    /// Postfix on <c>OrbitRendererBase.RefreshMapObject</c>: map nodes stock creates while the
    /// flight view is up are hidden at once (todo REWATCH-MARKER-OVER-KERBAL).
    ///
    /// <para>Stock facts (KSP 1.12.5, decompiled). A <c>MapNode</c> is instantiated active, at the
    /// middle of the screen, showing its prefab's own sprite (<c>OrbitIcons_Pe</c>, a grey
    /// pentagon); its first <c>NodeUpdate</c>, from <c>OrbitRendererBase.LateUpdate</c>, hides it
    /// while the map is closed. KSPCommunityFixes' <c>DisableMapUpdateInFlight</c> skips that
    /// LateUpdate while the map is closed and hides the nodes itself in a Start postfix only, so a
    /// node <c>RefreshMapObject</c> creates later stays on screen until the map is opened. Stock
    /// calls it when a placed science part changes between its own marker and its station's
    /// (<c>ModuleGroundSciencePart.OnStart</c>, <c>ModuleGroundExpControl</c>,
    /// <c>DeployedScience</c>), which every part a Parsek spawn makes before its station does.</para>
    ///
    /// <para>Nothing is lost by hiding: opening the map runs <c>NodeUpdate</c> again, which
    /// activates every node its own visibility handler wants.</para>
    /// </summary>
    [HarmonyPatch(typeof(OrbitRendererBase), nameof(OrbitRendererBase.RefreshMapObject))]
    internal static class MapNodeRefreshHidePatch
    {
        private const string Tag = "MapNodes";

        /// <summary>PURE: hide the nodes a refresh left active? Only in FLIGHT with the map closed.</summary>
        internal static bool ShouldHideRefreshedNodes(bool sceneIsFlight, bool mapEnabled)
        {
            return sceneIsFlight && !mapEnabled;
        }

        static void Postfix(
            OrbitRendererBase __instance,
            MapNode ___objectNode,
            MapNode ___ascNode,
            MapNode ___descNode,
            MapNode ___apNode,
            MapNode ___peNode)
        {
            if (!ShouldHideRefreshedNodes(HighLogic.LoadedSceneIsFlight, MapView.MapIsEnabled))
                return;
            int hidden = HideIfActive(___objectNode) + HideIfActive(___ascNode) + HideIfActive(___descNode)
                + HideIfActive(___apNode) + HideIfActive(___peNode);
            if (hidden == 0)
                return;
            Vessel v = __instance.vessel;
            ParsekLog.Verbose(Tag, string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Map nodes made in the flight view hidden: vessel='{0}' pid={1} type={2} hidden={3}",
                v != null ? v.vesselName : "(none)", v != null ? v.persistentId : 0u,
                v != null ? v.vesselType.ToString() : "(none)", hidden));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int HideIfActive(MapNode node)
        {
            if (node == null || !node.gameObject.activeSelf)
                return 0;
            node.gameObject.SetActive(false);
            return 1;
        }
    }
}
