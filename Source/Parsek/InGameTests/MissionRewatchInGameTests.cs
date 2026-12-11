using System.Collections.Generic;
using HarmonyLib;
using KSP.UI.Screens.Flight.Dialogs;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The <c>MissionRewatch</c> in-game category (docs/dev/design-mission-rewatch.md 15): the
    /// interaction lock on real vessels, live in a rewatch visit's flight. Every test needs a
    /// running visit (Entering, Watching or Ending) and a loaded real vessel (not the camera drone,
    /// not a ghost) near the camera, and skips naming what is missing otherwise. Run it from the
    /// test runner's plain Run inside a visit (the isolated runs are greyed in a rewatch).
    /// </summary>
    public class MissionRewatchInGameTests
    {
        private const string Category = "MissionRewatch";
        private const string Tag = "MissionRewatchTest";

        private static readonly AccessTools.FieldRef<CrewHatchController, CrewHatchDialog> CrewDialogRef =
            AccessTools.FieldRefAccess<CrewHatchController, CrewHatchDialog>("crewDialog");

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "In a rewatch visit, stock's SpawnPartActionWindow on a part of a loaded real vessel opens no part menu (the part is not in the menu list)")]
        public void PartMenu_OnARealVessel_OpensNothingInTheVisit()
        {
            Part part = RequireVisitAndRealPart(out Vessel owner);
            UIPartActionController upac = UIPartActionController.Instance;
            if (upac == null)
                InGameAssert.Skip("needs the flight's UIPartActionController");
            bool before = upac.ItemListContains(part, false);
            upac.SpawnPartActionWindow(part);
            bool after = upac.ItemListContains(part, false);
            if (after && !before)
                upac.Deselect(false);
            InGameAssert.IsFalse(after, "a part menu opened in the rewatch visit on " + Describe(owner, part)
                + " (listedBefore=" + before + ")");
            ParsekLog.Info(Tag, "PartMenu_OnARealVessel_OpensNothingInTheVisit ok vessel=" + Describe(owner, part)
                + " listedBefore=" + before);
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "In a rewatch visit, stock's SpawnCrewDialog on a part of a loaded real vessel opens no crew hatch dialog (no EVA, no Transfer)")]
        public void CrewHatchDialog_OnARealVessel_OpensNothingInTheVisit()
        {
            Part part = RequireVisitAndRealPart(out Vessel owner);
            CrewHatchController hatch = CrewHatchController.fetch;
            if (hatch == null)
                InGameAssert.Skip("needs the flight's CrewHatchController");
            bool openBefore = CrewDialogRef(hatch) != null;
            hatch.SpawnCrewDialog(part, true, true);
            CrewHatchDialog dialog = CrewDialogRef(hatch);
            bool opened = dialog != null && !openBefore;
            if (opened)
                dialog.Terminate();
            InGameAssert.IsFalse(opened, "a crew hatch dialog opened in the rewatch visit on " + Describe(owner, part));
            ParsekLog.Info(Tag, "CrewHatchDialog_OnARealVessel_OpensNothingInTheVisit ok vessel=" + Describe(owner, part)
                + " openBefore=" + openBefore);
        }

        private static Part RequireVisitAndRealPart(out Vessel owner)
        {
            owner = null;
            if (!RewatchSession.IsInVisitFlight)
                InGameAssert.Skip("needs a Mission Rewatch visit's flight (Entering, Watching or Ending); state="
                    + RewatchSession.State);
            InGameAssert.IsTrue(RewatchHooks.CallBlocksVesselInteraction(),
                "the interaction lock must be on in the visit's flight; state=" + RewatchSession.State);
            Part part = FindLoadedRealVesselPart(out owner);
            if (part == null)
                InGameAssert.Skip("needs a loaded real vessel (not the camera drone, not a ghost) near the camera");
            return part;
        }

        private static Part FindLoadedRealVesselPart(out Vessel owner)
        {
            owner = null;
            List<Vessel> all = FlightGlobals.Vessels;
            for (int i = 0; all != null && i < all.Count; i++)
            {
                Vessel v = all[i];
                if (v == null || !v.loaded || CameraDroneIdentity.IsDrone(v.persistentId, v.id))
                    continue;
                if (GhostMapPresence.IsGhostOrDroneVessel(v.persistentId))
                    continue;
                Part part = v.rootPart != null ? v.rootPart : (v.parts != null && v.parts.Count > 0 ? v.parts[0] : null);
                if (part == null)
                    continue;
                owner = v;
                return part;
            }
            return null;
        }

        private static string Describe(Vessel v, Part p)
        {
            return (v != null ? v.vesselName + " pid=" + v.persistentId : "(none)")
                + " part=" + (p != null && p.partInfo != null ? p.partInfo.name : "(unknown)");
        }
    }
}
