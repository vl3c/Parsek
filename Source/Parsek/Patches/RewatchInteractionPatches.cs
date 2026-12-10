using System;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// The Mission Rewatch interaction lock (docs/dev/design-mission-rewatch.md 15; owner rulings
    /// 2026-12-10 D1, D5, items 8 and 9B): in the visit's flight no real vessel can be touched,
    /// the mission's own, another mission's or the launch save's, near or far. Stock opens a part
    /// menu and the crew hatch dialog on any loaded vessel without reading an input lock, so the
    /// lock is a prefix on each funnel. A refused click is silent for the player (D5): it opens
    /// nothing and writes one rate-limited log line, no screen message and no UI.
    /// </summary>
    // The patches reach the session only through RewatchHooks (installed by the rewatch session),
    // so they reference nothing in the type knot.
    internal static class RewatchInteractionGate
    {
        internal const string SurfacePartMenu = "part-menu";
        internal const string SurfaceCrewHatch = "crew-hatch";

        /// <summary>The visit's flight: every real vessel is locked.</summary>
        internal static bool Blocks()
        {
            return RewatchHooks.CallBlocksVesselInteraction();
        }

        /// <summary>
        /// Pure: a part menu selection is skipped in the visit. A null part is stock's own
        /// deselect (it closes the open menus) and always runs.
        /// </summary>
        internal static bool ShouldSkipSelectPart(bool blocks, bool partIsNull)
        {
            return blocks && !partIsNull;
        }

        /// <summary>Pure: the crew hatch dialog (EVA / Transfer) never opens in the visit.</summary>
        internal static bool ShouldSkipCrewDialog(bool blocks)
        {
            return blocks;
        }

        /// <summary>
        /// Pure: the hatch controller's frame (its hover tooltip and its click) is skipped in the
        /// visit; the skipped frame hides the tooltip and closes a dialog instead, so neither a
        /// tooltip shown the frame before nor an open dialog is left on screen.
        /// </summary>
        internal static bool ShouldSkipHatchFrame(bool blocks)
        {
            return blocks;
        }

        /// <summary>One line per refused click, rate-limited per part and surface.</summary>
        internal static void LogRefused(string surface, uint partPid, string partName, uint vesselPid,
            string vesselName)
        {
            ParsekLog.InfoRateLimited(RewatchDecisions.Tag,
                RewatchDecisions.InteractionRefusedRateKey(surface, partPid),
                RewatchDecisions.FormatInteractionRefused(surface, partPid, partName, vesselPid, vesselName),
                5.0);
        }

        /// <summary>The refused click's part and vessel, read off the live part (in-game only).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void LogRefusedPart(string surface, Part part)
        {
            uint partPid = 0u, vesselPid = 0u;
            string partName = null, vesselName = null;
            try
            {
                if ((object)part != null)
                {
                    partPid = part.persistentId;
                    partName = part.partInfo != null ? part.partInfo.name : null;
                    Vessel v = part.vessel;
                    if ((object)v != null)
                    {
                        vesselPid = v.persistentId;
                        vesselName = v.vesselName;
                    }
                }
            }
            catch (Exception ex)
            {
                partName = "(read failed: " + ex.GetType().Name + ")";
            }
            LogRefused(surface, partPid, partName, vesselPid, vesselName);
        }
    }

    /// <summary>
    /// The part right-click menu: stock's flight click (<c>UpdateFlight</c> -> <c>TrySelect</c>)
    /// and both public <c>SpawnPartActionWindow</c> overloads end in the private
    /// <c>SelectPart(Part, bool, bool)</c> (KSP 1.12.5, decompiled). In the visit a selection
    /// opens nothing; a null part (stock's deselect) still runs.
    /// </summary>
    [HarmonyPatch(typeof(UIPartActionController), "SelectPart",
        new[] { typeof(Part), typeof(bool), typeof(bool) })]
    internal static class RewatchPartMenuBlockPatch
    {
        static bool Prefix(Part part)
        {
            if (ParsekGameModeGate.CheckInert("RewatchPartMenuBlockPatch.Prefix")) return true; // S9 game-mode gate
            if (!RewatchInteractionGate.ShouldSkipSelectPart(RewatchInteractionGate.Blocks(), (object)part == null))
                return true;
            RewatchInteractionGate.LogRefusedPart(RewatchInteractionGate.SurfacePartMenu, part);
            return false;
        }
    }

    /// <summary>
    /// The crew hatch dialog (EVA / Transfer): stock's hatch click (<c>LateUpdate</c> ->
    /// <c>TooltipUpdate</c>) and any other caller end in the public <c>SpawnCrewDialog</c>.
    /// </summary>
    [HarmonyPatch(typeof(CrewHatchController), nameof(CrewHatchController.SpawnCrewDialog),
        new[] { typeof(Part), typeof(bool), typeof(bool) })]
    internal static class RewatchCrewHatchDialogBlockPatch
    {
        static bool Prefix(Part part)
        {
            if (ParsekGameModeGate.CheckInert("RewatchCrewHatchDialogBlockPatch.Prefix")) return true; // S9 game-mode gate
            if (!RewatchInteractionGate.ShouldSkipCrewDialog(RewatchInteractionGate.Blocks()))
                return true;
            RewatchInteractionGate.LogRefusedPart(RewatchInteractionGate.SurfaceCrewHatch, part);
            return false;
        }
    }

    /// <summary>
    /// The crew hatch controller's frame: the 300 m raycast from the camera for an airlock on any
    /// loaded vessel, the "EVA / Transfer" hover tooltip and the click. In the visit the frame is
    /// skipped, so no tooltip shows; the skipped frame runs stock's own <c>DespawnUIs</c> (hide the
    /// tooltip, close a dialog: a null check and an active-state check when nothing is up), so a
    /// tooltip shown on the frame before the lock began is not left standing. Stock's own
    /// <c>DisableInterface</c> is not used: stock re-enables it.
    /// </summary>
    [HarmonyPatch(typeof(CrewHatchController), "LateUpdate")]
    internal static class RewatchCrewHatchHoverBlockPatch
    {
        private static readonly Action<CrewHatchController> DespawnUIs =
            AccessTools.MethodDelegate<Action<CrewHatchController>>(
                AccessTools.Method(typeof(CrewHatchController), "DespawnUIs"));

        static bool Prefix(CrewHatchController __instance)
        {
            if (ParsekGameModeGate.CheckInert("RewatchCrewHatchHoverBlockPatch.Prefix")) return true; // S9 game-mode gate
            if (!RewatchInteractionGate.ShouldSkipHatchFrame(RewatchInteractionGate.Blocks()))
                return true;
            try
            {
                if ((object)__instance != null && DespawnUIs != null)
                    DespawnUIs(__instance);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(RewatchDecisions.Tag, "crew-hatch-despawn-failed",
                    "Interaction lock: crew hatch DespawnUIs threw " + ex.GetType().Name + ": " + ex.Message);
            }
            ParsekLog.VerboseRateLimited(RewatchDecisions.Tag, "crew-hatch-hover-off",
                "Interaction lock: crew hatch hover and click skipped in the rewatch flight", 60.0);
            return false;
        }
    }
}
