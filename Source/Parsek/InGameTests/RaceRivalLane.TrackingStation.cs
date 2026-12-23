using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using HarmonyLib;
using KSP.UI.Screens;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    public partial class RaceRivalLane
    {
        [InGameTest(Category = "RaceRivalLaneTrackingStation", Scene = GameScenes.TRACKSTATION,
            Description = "A rival's flight in the Tracking Station: at a moment inside it the station's lane opens the flight and builds one map vessel, which stock lists under the rival's name; a click on it selects nothing, Fly is refused and says whose ghost it is, the clean-up before stock flies a ship takes it out of the live list, the lane puts it back, and it is gone with the lane")]
        public IEnumerator TrackingStationListsARival()
        {
            string scratch = Path.Combine(Path.GetTempPath(), "parsek-rival-station-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            ParsekTrackingStationRivalLane lane = null;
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

                ParsekTrackingStationRivalLane.Drive(ref lane, race, -1e9);
                InGameAssert.IsFalse(lane.IsStopped, "The lane must be built");
                RivalFlight flight = null;
                foreach (RivalFlight each in race.Rivals.Flights)
                    if (flight == null && each.Playable && !each.Header.IsDebris)
                        flight = each;
                if (flight == null)
                {
                    InGameAssert.Skip("Needs a shared flight, not debris, that this install can play");
                    yield break;
                }

                Color stockIcon = ((UnityEngine.UI.Image)GhostTrackingRowColorPatch.IconImage.GetValue(
                    UnityEngine.Object.FindObjectOfType<SpaceTracking>().listItemPrefab.iconSprite)).color;
                double ut = flight.StartUT + 0.3 * (flight.FlightEndUT - flight.StartUT);
                double giveUp = Time.realtimeSinceStartup + 20.0;
                while (lane.Map.PidOf(flight) == 0u && Time.realtimeSinceStartup < giveUp)
                {
                    ParsekTrackingStationRivalLane.Drive(ref lane, race, ut);
                    InGameAssert.IsFalse(lane.IsStopped, "The lane must not stop");
                    if (flight.HasPayload && flight.IsNotDrawnAt(ut))
                        ut += 0.1 * (flight.FlightEndUT - ut);
                    yield return null;
                }
                uint pid = lane.Map.PidOf(flight);
                InGameAssert.IsTrue(pid != 0u, "The flight has a map vessel, " + flight.UnplayableReason);
                InGameAssert.IsTrue(FlightGlobals.FindVessel(pid, out Vessel ghost), "It is in stock's live list");
                InGameAssert.AreEqual("Rival: " + flight.VesselName, ghost.vesselName, "Its name");

                SpaceTracking station = UnityEngine.Object.FindObjectOfType<SpaceTracking>();
                Traverse stock = Traverse.Create(station);
                InGameAssert.IsTrue(stock.Field("trackedVessels").GetValue<List<Vessel>>().Contains(ghost), "The station lists it");
                Color color = new RivalStyleSource(race.Rivals.Looks).StyleOf(flight).Color;
                int ownRows = 0, rivalRows = 0;
                foreach (TrackingStationWidget row in stock.Field("vesselWidgets").GetValue<List<TrackingStationWidget>>())
                {
                    Color icon = ((UnityEngine.UI.Image)GhostTrackingRowColorPatch.IconImage.GetValue(row.iconSprite)).color;
                    bool rival = GhostMapVessels.TryGetForeignOwner(row.vessel.persistentId, out _);
                    InGameAssert.IsTrue(icon == (rival ? color : stockIcon), "The list icon of " + row.vessel.vesselName + ", got " + icon);
                    if (rival)
                        rivalRows++;
                    else
                        ownRows++;
                }
                InGameAssert.IsTrue(rivalRows > 0, "The rival has a row");

                stock.Method("SetVessel", ghost, false).GetValue();
                InGameAssert.IsTrue(stock.Field("selectedVessel").GetValue<Vessel>() == null, "A click selects no vessel");
                InGameAssert.IsFalse(station.FlyButton.interactable, "Fly is off");
                stock.Method("FlyVessel", ghost).GetValue();
                InGameAssert.IsTrue(IsOnScreen(ghost, "flown"), "The screen says whose ghost it is");
                yield return null;
                InGameAssert.AreEqual(GameScenes.TRACKSTATION, HighLogic.LoadedScene, "It is not flown");

                uint shipPid = pid;
                foreach (Vessel each in FlightGlobals.Vessels)
                    if (!GhostMapVessels.IsGhostMapVessel(each.persistentId))
                        shipPid = each.persistentId;
                GhostMapPresence.RemoveAllGhostVesselsBeforeStockFly(shipPid);
                foreach (Vessel each in FlightGlobals.Vessels)
                    InGameAssert.IsFalse(GhostMapVessels.IsGhostMapVessel(each.persistentId) || each.persistentId == pid,
                        "Stock finds a ship by its place in the live list, so no ghost may be in it");

                yield return null;
                giveUp = Time.realtimeSinceStartup + 5.0;
                while ((lane.Map.PidOf(flight) == 0u || lane.Map.PidOf(flight) == pid) && Time.realtimeSinceStartup < giveUp)
                {
                    ParsekTrackingStationRivalLane.Drive(ref lane, race, ut);
                    yield return null;
                }
                uint again = lane.Map.PidOf(flight);
                InGameAssert.IsTrue(again != 0u && again != pid && !lane.IsStopped, "The lane puts it back");

                lane.Dispose(sceneEnds: false);
                InGameAssert.IsFalse(GhostMapVessels.IsGhostMapVessel(again), "It is gone with its lane");
                lane = null;
                yield return null;
                InGameAssert.IsFalse(FlightGlobals.FindVessel(again, out _), "Its vessel is gone");

                ParsekLog.Info(LandedTag, string.Format(CultureInfo.InvariantCulture,
                    "RaceRivalLane station vessel OK: player={0} rec={1} pid={2} again={3} rows={4} ownRows={5}", playerId,
                    flight.Header.RecordingId, pid, again, rivalRows, ownRows));
            }
            finally
            {
                lane?.Dispose(sceneEnds: false);
                Directory.Delete(scratch, true);
            }
        }
    }
}
