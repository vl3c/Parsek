using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using Parsek.Patches;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Fly past the debris limit of a race save (design 7.12), on stock's own save and live list: the
    /// oldest vessel becomes debris and the limit leaves it out of a real <c>persistent</c> save, so
    /// every later vessel's place in the live list is one too high. The scene is not left: the cell
    /// asks for the number <c>FlightDriver.StartAndFocusVessel</c> would get. Types, settings, the
    /// race gate and the save are put back.
    /// </summary>
    public class RaceVesselFocusInGameTest
    {
        [InGameTest(Category = "RaceRivalLaneTrackingStation", Scene = GameScenes.TRACKSTATION,
            Description = "Past the debris limit of a multiplayer game, Fly gets the place of the asked vessel in the save "
                + "and not in the live list, and Fly on a debris piece the limit left out saves it after all, still as debris")]
        public void FlyReachesItsVesselPastTheDebrisLimit()
        {
            RequirePatched(typeof(string), typeof(RaceVesselFocusSavedFilePatch));
            RequirePatched(typeof(Game), typeof(RaceVesselFocusGamePatch));

            List<Vessel> live = FlightGlobals.Vessels;
            Vessel oldest = null, last = null;
            foreach (Vessel vessel in live)
            {
                if (vessel == null || vessel.state == Vessel.State.DEAD || vessel.isPersistent
                    || GhostMapPresence.IsGhostOrDroneVessel(vessel.persistentId))
                    continue;
                if (oldest == null)
                    oldest = vessel;
                else if (vessel.vesselType != VesselType.Debris)
                    last = vessel;
            }
            if (last == null)
            {
                InGameAssert.Skip("Needs two vessels of the player's own, the later one not debris");
                return;
            }

            VesselType type = oldest.vesselType;
            int budget = GameSettings.MAX_VESSELS_BUDGET;
            bool declutter = GameSettings.DECLUTTER_KSC;
            var link = new RaceLink(1, RaceIds.NewRaceId(), RaceIds.NewPlayerId(), 0, "", "", "", "", false, "SANDBOX", "", new string[0]);
            RaceGate.Apply(new RaceGateDecision(link, false, RaceGate.ReasonRace), out RaceGateDecision before);
            try
            {
                GameSettings.DECLUTTER_KSC = false;
                GameSettings.MAX_VESSELS_BUDGET = 1;
                oldest.vesselType = VesselType.Debris;

                Save();
                int stockNumber = live.IndexOf(last);
                int savedCount = Saved.Count;
                InGameAssert.IsTrue(PlaceOf(oldest) < 0, "The limit leaves the debris out of the save");
                InGameAssert.IsTrue(PlaceOf(last) >= 0 && PlaceOf(last) < stockNumber,
                    "Stock's number is past the vessel's place in the save");

                int number = RaceVesselFocus.Correct(HighLogic.CurrentGame, stockNumber);
                InGameAssert.AreEqual(PlaceOf(last), number, "Fly gets the vessel's place in the save");
                InGameAssert.AreEqual(savedCount, Saved.Count, "No second save for a vessel that is in the first");

                int debrisNumber = RaceVesselFocus.Correct(HighLogic.CurrentGame, live.IndexOf(oldest));
                InGameAssert.IsTrue(debrisNumber >= 0 && debrisNumber < Saved.Count
                    && Saved[debrisNumber].vesselID == oldest.id, "The debris to fly is saved after all");
                InGameAssert.AreEqual(VesselType.Debris, Saved[debrisNumber].vesselType, "Saved as debris");
                InGameAssert.AreEqual(VesselType.Debris, oldest.vesselType, "Still debris in the scene");
                InGameAssert.AreEqual(savedCount + 1, Saved.Count, "The limit still holds for every other piece");

                ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                    "RaceVesselFocus OK: live={0} saved={1} fly {2} -> {3} debris -> {4}",
                    live.Count, savedCount, stockNumber, number, debrisNumber));
            }
            finally
            {
                oldest.vesselType = type;
                GameSettings.MAX_VESSELS_BUDGET = budget;
                GameSettings.DECLUTTER_KSC = declutter;
                RaceGate.Apply(before, out _);
                Save();
            }
        }

        private static List<ProtoVessel> Saved => HighLogic.CurrentGame.flightState.protoVessels;

        private static int PlaceOf(Vessel vessel) => Saved.FindIndex(p => p.vesselID == vessel.id);

        private static void Save()
        {
            GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
        }

        private static void RequirePatched(Type first, Type patch)
        {
            var info = Harmony.GetPatchInfo(AccessTools.DeclaredMethod(typeof(FlightDriver),
                nameof(FlightDriver.StartAndFocusVessel), new[] { first, typeof(int) }));
            bool found = false;
            if (info != null)
                foreach (Patch prefix in info.Prefixes)
                    found |= prefix.PatchMethod.DeclaringType == patch;
            InGameAssert.IsTrue(found, patch.Name + " is on stock's StartAndFocusVessel");
        }
    }
}
