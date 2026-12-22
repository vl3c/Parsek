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
    /// lock is a prefix on each funnel. The player cannot target a real vessel either (a part
    /// double-click, the map's Set as Target) and no part lights up under the mouse. A refused
    /// click is silent for the player (D5): it does nothing and writes one rate-limited log line,
    /// no screen message and no UI.
    /// </summary>
    // The patches reach the session only through RewatchHooks (installed by the rewatch session),
    // so they reference nothing in the type knot.
    internal static class RewatchInteractionGate
    {
        internal const string SurfacePartMenu = "part-menu";
        internal const string SurfaceCrewHatch = "crew-hatch";
        internal const string SurfaceTarget = "target";
        internal const string SurfacePartHighlight = "part-highlight";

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

        /// <summary>
        /// Pure: a navigation target change is refused in the visit when it names a real vessel
        /// (not a ghost map vessel, not the camera drone, which its own patch refuses) and the
        /// player made it. Clearing the target (null) and a celestial body always run, and so does
        /// Parsek's own hand-over of a ghost's target to the vessel its end spawn created
        /// (<see cref="ParsekNavTargetScope"/>).
        /// </summary>
        internal static bool ShouldRefuseTarget(bool blocks, bool targetIsNull, bool targetIsRealVessel,
            bool parsekOwnChange)
        {
            return blocks && !targetIsNull && targetIsRealVessel && !parsekOwnChange;
        }

        /// <summary>
        /// Pure: stock's mouse-over of a part (its green highlight and the part's mouse-enter
        /// callbacks) is skipped in the visit. Every part on screen that is not a ghost belongs to
        /// a real vessel (ghosts are not stock parts).
        /// </summary>
        internal static bool ShouldSkipPartHover(bool blocks, bool partIsNull)
        {
            return blocks && !partIsNull;
        }

        /// <summary>
        /// One line per refused click, rate-limited per surface and part (per vessel when the
        /// refusal names no part, a whole-vessel target). A hover is logged at Verbose: the camera
        /// sweeping over parts is not a click.
        /// </summary>
        internal static void LogRefused(string surface, uint partPid, string partName, uint vesselPid,
            string vesselName)
        {
            string rateKey = RewatchDecisions.InteractionRefusedRateKey(surface, partPid != 0u ? partPid : vesselPid);
            string line = RewatchDecisions.FormatInteractionRefused(surface, partPid, partName, vesselPid, vesselName);
            if (string.Equals(surface, SurfacePartHighlight, StringComparison.Ordinal))
                ParsekLog.VerboseRateLimited(RewatchDecisions.Tag, rateKey, line, 5.0);
            else
                ParsekLog.InfoRateLimited(RewatchDecisions.Tag, rateKey, line, 5.0);
        }

        /// <summary>
        /// The target change's vessel when it is a real one (not a ghost map vessel, not the
        /// drone), else null (in-game only).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Vessel ResolveRealTargetVessel(ITargetable target)
        {
            if (target == null)
                return null;
            try
            {
                Vessel v = target.GetVessel();
                if ((object)v == null || v == null)
                    return null;
                if (GhostMapPresence.IsGhostOrDroneVessel(v.persistentId))
                    return null;
                return v;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>The refused target's part (a docking port) or vessel (in-game only).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void LogRefusedTarget(ITargetable target, Vessel vessel)
        {
            Part part = null;
            try
            {
                PartModule module = target as PartModule;
                if ((object)module != null)
                    part = module.part;
            }
            catch (Exception)
            {
                part = null;
            }
            if ((object)part != null)
            {
                LogRefusedPart(SurfaceTarget, part);
                return;
            }
            uint vesselPid = 0u;
            string vesselName = null;
            try
            {
                vesselPid = vessel.persistentId;
                vesselName = vessel.vesselName;
            }
            catch (Exception ex)
            {
                vesselName = "(read failed: " + ex.GetType().Name + ")";
            }
            LogRefused(SurfaceTarget, 0u, "(vessel)", vesselPid, vesselName);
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

    /// <summary>
    /// Targeting a real vessel: stock's part double-click in flight (<c>Part</c>'s mouse update
    /// calls <c>FlightGlobals.fetch.SetVesselTarget(targetable)</c> with the part's
    /// <c>ITargetable</c> module or its vessel), the map's Set as Target and every other caller
    /// end in the public <c>SetVesselTarget(ITargetable, bool)</c> (KSP 1.12.5, decompiled). In the
    /// visit a player's target on a real vessel is refused; clearing the target, a body, a ghost
    /// and Parsek's own hand-over run. <c>CameraDroneTargetRefusalPatch</c> prefixes the same
    /// method for the drone; either prefix skipping the call refuses it, so their order does not
    /// matter.
    /// </summary>
    [HarmonyPatch(typeof(FlightGlobals), nameof(FlightGlobals.SetVesselTarget))]
    internal static class RewatchTargetBlockPatch
    {
        static bool Prefix(ITargetable tgt)
        {
            if (ParsekGameModeGate.CheckInert("RewatchTargetBlockPatch.Prefix")) return true; // S9 game-mode gate
            bool blocks = RewatchInteractionGate.Blocks();
            if (!blocks || tgt == null)
                return true;
            Vessel real = RewatchInteractionGate.ResolveRealTargetVessel(tgt);
            if (!RewatchInteractionGate.ShouldRefuseTarget(blocks, false, (object)real != null,
                    ParsekNavTargetScope.IsOpen))
                return true;
            RewatchInteractionGate.LogRefusedTarget(tgt, real);
            return false;
        }
    }

    /// <summary>
    /// The green highlight of a part under the mouse: stock's per-part mouse update calls the
    /// private <c>Part.OnMouseIsOver()</c> once when the mouse comes onto the part, which sets the
    /// highlight (<c>SetHighlight(true, ...)</c>, with the in-flight highlight setting on) and runs
    /// the part's <c>onMouseEnter</c> callbacks (KSP 1.12.5, decompiled). In the visit it is
    /// skipped, so no real part lights up; stock's exit (<c>OnMouseHasExited</c>) still runs and
    /// turns off a highlight shown before the lock began. Called on a mouse transition, never per
    /// frame.
    /// </summary>
    [HarmonyPatch(typeof(Part), "OnMouseIsOver")]
    internal static class RewatchPartHighlightBlockPatch
    {
        static bool Prefix(Part __instance)
        {
            if (ParsekGameModeGate.CheckInert("RewatchPartHighlightBlockPatch.Prefix")) return true; // S9 game-mode gate
            if (!RewatchInteractionGate.ShouldSkipPartHover(RewatchInteractionGate.Blocks(), (object)__instance == null))
                return true;
            RewatchInteractionGate.LogRefusedPart(RewatchInteractionGate.SurfacePartHighlight, __instance);
            return false;
        }
    }
}
