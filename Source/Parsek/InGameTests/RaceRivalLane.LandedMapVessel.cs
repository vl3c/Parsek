using System;
using System.Collections;
using System.Globalization;
using System.IO;
using Parsek.InGameTests.Helpers;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The rival-lane in-game cells (category <c>RaceRivalLane</c>, FLIGHT). This part holds the
    /// cell of a rival ghost standing on the ground: a map vessel built on a carrier orbit whose pose
    /// the lane's provider gives (<see cref="GhostMapVessels.RegisterForeignPoseProvider"/>), the way
    /// the rival map presence will do it. It is never a LANDED vessel: stock re-positions one from
    /// its own latitude and longitude and idles its orbit driver, so the lane's pose would not hold.
    /// </summary>
    public partial class RaceRivalLane
    {
        private const string LandedTag = "TestRunner";
        private const string LandedPartName = "sensorBarometer";
        private const string LandedSaveSlotPrefix = "parsek_landed_ghost_ingame_test_";

        // North of the active vessel by this many metres: inside the landed load and unpack
        // ranges of a stock vessel (unpack 200 m), where only GhostMapLoadPolicy (zeroed ranges
        // plus the refused Vessel.Load) keeps the marker unloaded.
        private const double LandedOffsetMeters = 40.0;
        // Frames to watch the marker stay unloaded.
        private const int LandedWatchFrames = 120;
        private const double LandedNearMeters = 200.0;

        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "A foreign lane's ghost standing on the ground 40 m from a landed active vessel: registered in the guard set at onVesselCreate, a one-part 'Ghost: ' marker placed at the pose its lane gives, never LANDED, never loaded and never unpacked while it stands there, absent from a real save, removed afterwards")]
        public IEnumerator LandedMapVesselIsInert()
        {
            if (HighLogic.CurrentGame == null || HighLogic.CurrentGame.flightState == null)
            {
                InGameAssert.Skip("No current game flight state");
                yield break;
            }
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || active.mainBody == null)
            {
                InGameAssert.Skip("No active vessel with a main body in FLIGHT");
                yield break;
            }
            if (!active.LandedOrSplashed)
            {
                InGameAssert.Skip(string.Format(CultureInfo.InvariantCulture,
                    "Needs the active vessel landed or splashed (for example on the pad) so a landed marker 40 m away is where KSP would load a stock vessel; situation={0}",
                    active.situation));
                yield break;
            }
            if (TimeWarp.CurrentRateIndex != 0)
            {
                InGameAssert.Skip("Needs time warp off (vessels do not load or unpack under warp)");
                yield break;
            }

            CelestialBody body = active.mainBody;
            string suffix = Guid.NewGuid().ToString("N").Substring(0, 8);
            string ghostName = GhostMapPresence.GhostVesselNamePrefix + "Parsek Landed Witness " + suffix;
            double lat = active.latitude + LandedOffsetMeters / body.Radius * (180.0 / Math.PI);
            double lon = active.longitude;
            double alt = active.altitude;
            var owner = new GhostMapVesselOwner("race-rival-lane-test", "landed-witness-" + suffix);
            var lane = new ForeignGhostPoseWitness(owner, body, lat, lon, alt);
            string saveSlot = LandedSaveSlotPrefix + suffix;

            int createFired = 0;
            bool registeredAtCreate = true;
            EventData<Vessel>.OnEvent onCreate = v =>
            {
                if (v == null || v.vesselName != ghostName) return;
                createFired++;
                if (!GhostMapVessels.IsGhostMapVessel(v.persistentId))
                    registeredAtCreate = false;
            };
            GameEvents.onVesselCreate.Add(onCreate);

            Vessel ghost = null;
            uint pid = 0u;
            IForeignGhostPose priorProvider = GhostMapVessels.RegisterForeignPoseProvider(lane);
            Action cleanUp = () => CleanUpLandedGhost(ghost, pid, onCreate, saveSlot, lane, priorProvider);
            try
            {
                // 1. Build: registered when onVesselCreate fires, a one-part marker, not LANDED.
                bool built = lane.TryBuildVessel(ghostName, Planetarium.GetUniversalTime(),
                    "RaceRivalLane.LandedMapVesselIsInert", out GhostMapVesselLoad load);
                InGameAssert.IsTrue(built, "The lane's map vessel must load next to the active vessel");
                ghost = load.Vessel;
                InGameAssert.IsNotNull(ghost, "The build must hand back the loaded vessel");
                pid = ghost.persistentId;
                InGameAssert.AreEqual(1, createFired, "ProtoVessel.Load must fire onVesselCreate exactly once for the landed ghost");
                InGameAssert.IsTrue(registeredAtCreate,
                    "The landed ghost pid must already be in the guard set when onVesselCreate fires");
                InGameAssert.IsTrue(GhostMapVessels.IsGhostMapVessel(pid), "The landed ghost pid must stay registered");
                InGameAssert.IsTrue(GhostMapVessels.TryGetForeignOwner(pid, out GhostMapVesselOwner recorded)
                    && recorded.LaneId == owner.LaneId && recorded.RecordingId == owner.RecordingId,
                    "The landed ghost must be registered under the owner it was built for");
                InGameAssert.AreEqual(ghostName, ghost.vesselName, "The landed ghost keeps the finished name it was handed");
                ProtoVessel pv = ghost.protoVessel;
                InGameAssert.IsNotNull(pv, "The landed ghost must keep its ProtoVessel");
                InGameAssert.AreEqual(1, pv.protoPartSnapshots != null ? pv.protoPartSnapshots.Count : 0,
                    "The landed ghost ProtoVessel must hold exactly one part");
                InGameAssert.AreEqual(LandedPartName, pv.protoPartSnapshots[0].partName,
                    "The landed ghost's one part must be the sensorBarometer marker");
                AssertHoldsNoSurfaceState(ghost, "at the build");
                InGameAssert.IsFalse(object.ReferenceEquals(FlightGlobals.ActiveVessel, ghost),
                    "Building the landed ghost must not change the active vessel");
            }
            catch
            {
                cleanUp();
                throw;
            }

            // 2. Near the active vessel: KSP never loads it, so it never unpacks either.
            bool everLoaded = false;
            bool everUnpacked = false;
            int frames = 0;
            while (frames < LandedWatchFrames)
            {
                yield return null;
                frames++;
                try
                {
                    InGameAssert.IsTrue(ghost != null && GhostMapVessels.IsGhostMapVessel(pid),
                        "The landed ghost must stay alive and registered while it sits near the active vessel");
                    if (ghost.loaded) everLoaded = true;
                    if (!ghost.packed) everUnpacked = true;
                }
                catch
                {
                    cleanUp();
                    throw;
                }
            }

            string savePath = Path.Combine(KSPUtil.ApplicationRootPath ?? string.Empty, "saves",
                HighLogic.SaveFolder ?? string.Empty, saveSlot + ".sfs");
            try
            {
                double distance = Vector3d.Distance(ghost.GetWorldPos3D(), FlightGlobals.ActiveVessel.GetWorldPos3D());
                InGameAssert.IsLessThan(distance, LandedNearMeters, string.Format(CultureInfo.InvariantCulture,
                    "The landed ghost must sit inside the unpack range of the active vessel (distance={0:F1} m)", distance));
                InGameAssert.IsFalse(everLoaded, string.Format(CultureInfo.InvariantCulture,
                    "KSP must never load the landed ghost (distance={0:F1} m, frames={1})", distance, frames));
                AssertHoldsNoSurfaceState(ghost, "after the watch");
                InGameAssert.IsTrue(lane.Asked > 0, "The placement pass must ask the lane where its ghost is");
                InGameAssert.IsTrue(GhostIconPlacement.TryGetLatest(pid, out GhostIconPlacement placement)
                        && placement.Mode == GhostIconMode.Placed,
                    "The ghost must be shown at the pose its lane gives (mode Placed)");
                InGameAssert.IsFalse(everUnpacked, "The landed ghost must never go off rails");
                InGameAssert.AreEqual(0, ghost.parts != null ? ghost.parts.Count : 0,
                    "An unloaded landed ghost must have no live part");
            }
            catch
            {
                cleanUp();
                throw;
            }

            // 3. A real save writes no VESSEL for it, and leaves the live registration alone.
            try
            {
                string saved = GamePersistence.SaveGame(saveSlot, HighLogic.SaveFolder, SaveMode.OVERWRITE);
                InGameAssert.IsTrue(!string.IsNullOrEmpty(saved),
                    "GamePersistence.SaveGame returned null/empty for slot '" + saveSlot + "'");
            }
            catch
            {
                cleanUp();
                throw;
            }
            yield return null;
            try
            {
                InGameAssert.IsTrue(File.Exists(savePath), "Expected the save at '" + savePath + "'");
                ConfigNode root = ConfigNode.Load(savePath);
                InGameAssert.IsNotNull(root, "ConfigNode.Load returned null for '" + savePath + "'");
                ConfigNode game = root.GetNode("GAME") ?? root;
                ConfigNode flightState = game.GetNode("FLIGHTSTATE");
                InGameAssert.IsNotNull(flightState, "The save must hold a FLIGHTSTATE node");
                ConfigNode[] vessels = flightState.GetNodes("VESSEL");
                InGameAssert.IsTrue(vessels.Length > 0, "The save must hold at least the active vessel (anti-vacuity)");
                string pidText = pid.ToString(CultureInfo.InvariantCulture);
                int leaked = 0;
                for (int i = 0; i < vessels.Length; i++)
                {
                    if (vessels[i].GetValue("persistentId") == pidText || vessels[i].GetValue("name") == ghostName)
                        leaked++;
                }
                InGameAssert.AreEqual(0, leaked, "The landed ghost must be absent from the saved FLIGHTSTATE");
                InGameAssert.IsTrue(GhostMapVessels.IsGhostMapVessel(pid),
                    "Saving must leave the live landed ghost registered");

                ParsekLog.Info(LandedTag, string.Format(CultureInfo.InvariantCulture,
                    "RaceRivalLane landed map vessel OK: pid={0} frames={1} loaded={2} packed={3} savedVessels={4}",
                    pid, frames, ghost.loaded, ghost.packed, vessels.Length));
            }
            finally
            {
                cleanUp();
            }

            // 4. The cleanup removed it.
            InGameAssert.IsFalse(GhostMapVessels.IsGhostMapVessel(pid), "The cleanup must unregister the landed ghost");
            InGameAssert.IsFalse(GhostMapVessels.TryGetForeignOwner(pid, out _), "The cleanup must drop the landed ghost's owner");
        }

        // A ghost standing on the ground holds no stock landed state: GhostMapSituationPolicy
        // answers from the orbit, so FLYING under an atmosphere and SUB_ORBITAL on an airless body.
        private static void AssertHoldsNoSurfaceState(Vessel ghost, string label)
        {
            InGameAssert.IsTrue(
                ghost.situation == Vessel.Situations.FLYING || ghost.situation == Vessel.Situations.SUB_ORBITAL,
                label + ": the ghost must be FLYING or SUB_ORBITAL, was " + ghost.situation);
            InGameAssert.IsFalse(ghost.LandedOrSplashed, label + ": the ghost must not be landed or splashed");
        }

        // Removes the test's ghost the way the ghost removers do, puts the pose provider slot back,
        // removes the event handler and deletes the scratch save slot. Never throws.
        private static void CleanUpLandedGhost(
            Vessel ghost, uint pid, EventData<Vessel>.OnEvent onCreate, string saveSlot,
            IForeignGhostPose lane, IForeignGhostPose priorProvider)
        {
            GameEvents.onVesselCreate.Remove(onCreate);
            ForeignGhostPoseWitness.RemoveVessel(ghost, pid, LandedTag);
            GhostMapVessels.UnregisterForeignPoseProvider(lane);
            if (priorProvider != null)
                GhostMapVessels.RegisterForeignPoseProvider(priorProvider);
            try
            {
                // SaveGame writes <slot>.sfs and <slot>.loadmeta; the helper deletes both.
                QuickloadResumeHelpers.TryDeleteSaveSlot(saveSlot);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(LandedTag, "RaceRivalLane landed ghost cleanup: save slot delete failed: " + ex.Message);
            }
            ParsekLog.Info(LandedTag, string.Format(CultureInfo.InvariantCulture,
                "RaceRivalLane landed ghost cleaned up: pid={0} registered={1}",
                pid, pid != 0u && GhostMapVessels.IsGhostMapVessel(pid)));
        }
    }
}
