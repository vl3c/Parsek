using System;
using System.Collections;
using System.Globalization;
using System.IO;
using Parsek.InGameTests.Helpers;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    public partial class RaceRivalLane
    {
        private static bool IsOnScreen(Vessel ghost, string action)
        {
            string text = ForeignLaneGhostRefusal.RefusedText(ghost.persistentId, ghost.vesselName, action, null);
            return ScreenMessages.Instance.ActiveMessages.Exists(m => m.message == text);
        }

        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "A rival's flight on the map: at a moment inside it the rival lane builds one map vessel, named after the rival and the craft and in the rival's color, whose icon the placement pass shows at the flight's place; it is a guarded ghost, no node of the network, may be targeted but not flown, renamed or watched, is in no save, and is gone once the clock is past the flight and with the lane")]
        public IEnumerator RivalMapVesselIsGuarded()
        {
            string suffix = Guid.NewGuid().ToString("N");
            string scratch = Path.Combine(Path.GetTempPath(), "parsek-rival-map-" + suffix);
            string saveSlot = "parsek_rival_map_ingame_test_" + suffix.Substring(0, 8);
            Directory.CreateDirectory(scratch);
            ParsekFlightRivalLane lane = null;
            ITargetable target = FlightGlobals.fetch.VesselTarget;
            try
            {
                var folder = new RaceFolder(scratch);
                if (!MakeRivalCache(scratch, folder, out string playerId, out _, out string why))
                {
                    InGameAssert.Skip(NeedsSharedMission + why);
                    yield break;
                }
                var link = new RaceLink(1, RaceIds.NewRaceId(), RaceIds.NewPlayerId(), 0, "", "", "", "", false, "SANDBOX", "", new string[0]);
                RaceRuntime race = RaceSession.Open(link, folder).Runtime;
                ParsekFlight host = ParsekFlight.Instance;

                ParsekFlightRivalLane.Drive(ref lane, host, race, -1e9, null);
                InGameAssert.IsFalse(lane.IsStopped, "The lane must be built");
                RivalFlight flight = null;
                foreach (RivalFlight each in lane.Flights)
                    if (flight == null && each.Playable && !each.Header.IsDebris)
                        flight = each;
                if (flight == null)
                {
                    InGameAssert.Skip("Needs a shared flight, not debris, that this install can play");
                    yield break;
                }
                InGameAssert.AreEqual(0, lane.Map.Count, "No rival is on the map before its flight");

                double ut = flight.StartUT + 0.3 * (flight.FlightEndUT - flight.StartUT);
                double giveUp = Time.realtimeSinceStartup + 20.0;
                while (lane.Map.PidOf(flight) == 0u && Time.realtimeSinceStartup < giveUp)
                {
                    ParsekFlightRivalLane.Drive(ref lane, host, race, ut, null);
                    InGameAssert.IsFalse(lane.IsStopped, "The lane must not stop");
                    if (flight.HasPayload && flight.IsNotDrawnAt(ut))
                        ut += 0.1 * (flight.FlightEndUT - ut);
                    yield return null;
                }
                uint pid = lane.Map.PidOf(flight);
                InGameAssert.IsTrue(pid != 0u, "The flight has a map vessel, " + flight.UnplayableReason);
                InGameAssert.IsTrue(FlightGlobals.FindVessel(pid, out Vessel ghost), "It is in stock's list");

                InGameAssert.IsTrue(GhostMapVessels.IsGhostMapVessel(pid), "It is a guarded ghost");
                InGameAssert.IsTrue(GhostMapVessels.TryGetForeignOwner(pid, out GhostMapVesselOwner owner)
                    && owner.LaneId == playerId && owner.RecordingId == flight.RecordingId, "It is the rival's");
                InGameAssert.AreEqual("Rival: " + flight.VesselName, ghost.vesselName, "Its name");
                InGameAssert.IsTrue(ghost.connection == null || ghost.connection.Comm == null || ghost.connection.Comm.Net == null,
                    "It is no node of the network");

                // Stock colors a renderer in its first frame; the lane's next tick gives the color back.
                Color color = new RivalStyleSource(race.Rivals.Looks).StyleOf(flight).Color;
                giveUp = Time.realtimeSinceStartup + 5.0;
                float settled = Time.realtimeSinceStartup + 1f;
                while ((Time.realtimeSinceStartup < settled || ghost.orbitRenderer.nodeColor != color) && Time.realtimeSinceStartup < giveUp)
                {
                    ParsekFlightRivalLane.Drive(ref lane, host, race, ut, null);
                    yield return null;
                }
                InGameAssert.IsTrue(ghost.orbitRenderer.nodeColor == color, "Its color, got " + ghost.orbitRenderer.nodeColor);

                InGameAssert.IsTrue(GhostMapVessels.TryGetForeignPose(pid, ut, out ForeignGhostPose pose)
                    && (pose.Kind == GhostIconPoseKind.Recorded || pose.Kind == GhostIconPoseKind.Tail), "Its place is known, got " + pose.Kind);
                InGameAssert.IsTrue(GhostIconPlacementPass.TryPlaceOneForTesting(ghost, ut, out GhostIconMode mode),
                    "The placement pass must be running");
                InGameAssert.IsTrue(mode == GhostIconMode.Placed || mode == GhostIconMode.Conic, "Its icon is shown, got " + mode);

                FlightGlobals.fetch.SetVesselTarget(ghost);
                yield return null;
                InGameAssert.IsTrue(ReferenceEquals(FlightGlobals.fetch.VesselTarget as Vessel, ghost), "It may be targeted");
                FlightGlobals.fetch.SetVesselTarget(target);

                int entries = GhostIconClickPatch.OpenGhostIconMenu(ghost, "in-game test").Length;
                bool hasWatch = GhostIconClickPatch.CurrentGhostMenuWatchButton != null;
                GhostIconClickPatch.DismissCurrentMenu();
                InGameAssert.AreEqual(2, entries, "Its menu is Focus and Set As Target");
                InGameAssert.IsFalse(hasWatch, "It cannot be watched");

                Vessel active = FlightGlobals.ActiveVessel;
                FlightGlobals.SetActiveVessel(ghost);
                InGameAssert.IsTrue(ReferenceEquals(FlightGlobals.ActiveVessel, active), "It cannot be flown");
                InGameAssert.IsTrue(IsOnScreen(ghost, "flown"), "The screen says whose ghost it is");
                string name = ghost.vesselName;
                HarmonyLib.AccessTools.Method(typeof(Vessel), "onVesselRenameAccept").Invoke(ghost, new object[] { "Mine", VesselType.Ship });
                InGameAssert.AreEqual(name, ghost.vesselName, "It cannot be renamed");
                InGameAssert.IsTrue(IsOnScreen(ghost, "renamed"), "The screen says so");

                string saved = GamePersistence.SaveGame(saveSlot, HighLogic.SaveFolder, SaveMode.OVERWRITE);
                InGameAssert.IsFalse(string.IsNullOrEmpty(saved), "The game must save");
                ConfigNode root = ConfigNode.Load(Path.Combine(KSPUtil.ApplicationRootPath, "saves", HighLogic.SaveFolder, saveSlot + ".sfs"));
                ConfigNode[] inSave = (root.GetNode("GAME") ?? root).GetNode("FLIGHTSTATE").GetNodes("VESSEL");
                InGameAssert.IsTrue(inSave.Length > 0, "The save holds the flown vessel");
                foreach (ConfigNode vessel in inSave)
                    InGameAssert.IsFalse(vessel.GetValue("persistentId") == pid.ToString(CultureInfo.InvariantCulture), "It is in no save");

                giveUp = Time.realtimeSinceStartup + 5.0;
                while (lane.Map.PidOf(flight) != 0u && Time.realtimeSinceStartup < giveUp)
                {
                    ParsekFlightRivalLane.Drive(ref lane, host, race, flight.EndUT + 1.0, null);
                    yield return null;
                }
                InGameAssert.IsFalse(GhostMapVessels.IsGhostMapVessel(pid), "It leaves the map when the flight is over");
                yield return null;
                InGameAssert.IsTrue(ghost == null, "Its vessel is gone");

                lane.Dispose();
                InGameAssert.AreEqual(0, lane.Map.Count, "No rival stays on the map without its lane");
                lane = null;

                ParsekLog.Info(LandedTag, string.Format(CultureInfo.InvariantCulture,
                    "RaceRivalLane map vessel OK: player={0} rec={1} pid={2} pose={3} mode={4} type={5} savedVessels={6}", playerId,
                    flight.Header.RecordingId, pid, pose.Kind, mode, RivalMapPresence.TypeOf(flight.GhostVisualSnapshot), inSave.Length));
            }
            finally
            {
                lane?.Dispose();
                FlightGlobals.fetch.SetVesselTarget(target);
                QuickloadResumeHelpers.TryDeleteSaveSlot(saveSlot);
                Directory.Delete(scratch, true);
            }
        }
    }
}
