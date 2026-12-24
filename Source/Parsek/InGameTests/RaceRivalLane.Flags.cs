using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using KSP.UI.Screens.Flight.Dialogs;
using UnityEngine;
using UnityEngine.UI;

namespace Parsek.InGameTests
{
    public partial class RaceRivalLane
    {
        private const float FlagWaitSeconds = 5f;
        private const double FlagPlaceToleranceMeters = 0.1;

        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "The flags of a rival's shared file: written as a standing and read back, one that stands, one that was taken away and one on the launch pad give the store two flags with their dates, their cleaned text, who planted them, for which player and when, and none on the pad")]
        public void RivalFlagRecordsFromStanding()
        {
            string scratch = Path.Combine(Path.GetTempPath(), "parsek-rival-flags-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            try
            {
                var folder = new RaceFolder(scratch);
                if (!MakeRivalCache(scratch, folder, out string playerId, out _, out string why))
                {
                    InGameAssert.Skip(NeedsSharedMission + why);
                    return;
                }
                List<RivalStandingVerdict> verdicts = RivalCache.ReadVerdicts(folder);
                Standing shared = verdicts[0].Shared;
                string body = FlightGlobals.GetHomeBodyName();
                shared.Flags.Clear();
                shared.Flags.Add(FlagRow(shared, body, 20.0, 10.0, 100.0, null));
                shared.Flags.Add(FlagRow(shared, body, 21.0, 10.0, 200.0, 300.0));
                shared.Flags.Add(FlagRow(shared, body, RaceSitePad.x, RaceSitePad.y, 400.0, null));
                InGameAssert.IsTrue(StandingCodec.TryRead(StandingCodec.Write(shared, shared.RaceFormat), out Standing back, out string reason),
                    "The standing reads back, got " + reason);
                shared.Flags.Clear();
                shared.Flags.AddRange(back.Flags);

                IReadOnlyList<RivalFlag> flags = RivalStore.Build(verdicts, folder, CoastBridgePlayback.LiveBodies, GameCalendar.StockKerbin).Flags;

                InGameAssert.AreEqual(2, flags.Count, "The one on the pad is dropped");
                InGameAssert.IsTrue(!flags[0].StandsAt(99.0) && flags[0].StandsAt(100.0) && flags[0].StandsAt(1e9), "One that stands");
                InGameAssert.IsTrue(flags[1].StandsAt(299.0) && !flags[1].StandsAt(300.0), "One that was taken away");
                InGameAssert.AreEqual(playerId, flags[0].PlayerId, "Whose it is");
                InGameAssert.AreEqual("Rival Site", flags[0].SiteName, "Its name");
                InGameAssert.AreEqual("bFirst line/b\nSecond line\n\nPlanted by Jebediah Kerman\nPlayer: Rival\nDay 1, 0:01:40", flags[0].PlaqueText, "Its plaque");
                ParsekLog.Info(LandedTag, "RaceRivalLane flag records OK: flags=" + flags.Count);
            }
            finally
            {
                Directory.Delete(scratch, true);
            }
        }

        // The stock pad: site 0 of every race.
        private static readonly Vector2d RaceSitePad = new Vector2d(-0.0972, -74.5575);

        private static StandingFlag FlagRow(Standing of, string body, double lat, double lon, double ut, double? pickup)
        {
            return new StandingFlag
            {
                RecordingId = of.Recordings[0].Id, SiteName = "Rival Site", PlacedBy = "Jebediah Kerman",
                Plaque = "<b>First line</b>\nSecond line", FlagUrl = RivalFlags.DefaultFlagUrl, BodyName = body,
                Latitude = lat, Longitude = lon, Altitude = 70.0, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 }, UT = ut, PickupUT = pickup,
            };
        }

        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "A rival's flag 10 m from the active vessel, after a broken one that is left out, stands upright at its place with the picture its owner chose, and is no vessel: nothing of it runs or collides, the game's vessels and its save hold no more than before, no real flag is planted; it is gone at the date it was taken away, and with the lane")]
        public IEnumerator RivalFlagIsNotAVessel()
        {
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || !active.LandedOrSplashed)
            {
                InGameAssert.Skip("Needs a landed or splashed active vessel");
                yield break;
            }
            CelestialBody body = active.mainBody;
            double lat = active.latitude + 10.0 / body.Radius * (180.0 / Math.PI);
            double alt = Math.Max(0.0, body.TerrainAltitude(lat, active.longitude));
            double now = Planetarium.GetUniversalTime();
            RivalFlag flag = PlantedFlag(body, body.GetWorldSurfacePosition(lat, active.longitude, alt), now);
            int vessels = VesselsWithoutGhosts();
            int saved = SavedVessels();
            int planted = 0;
            string scratch = Path.Combine(Path.GetTempPath(), "parsek-rival-flag-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            ParsekFlightRivalLane lane = null;
            GhostPlaybackLogic.SetSpawnFlagOverrideForTesting(_ =>
            {
                planted++;
                return true;
            });
            try
            {
                RaceRuntime race = FlagRace(scratch);
                RivalFlag broken = PlantedFlag(body, body.GetWorldSurfacePosition(lat, active.longitude, alt), now);
                broken.Rotation = null;
                lane = ParsekFlightRivalLane.ForTesting(ParsekFlight.Instance, race, FlagStore(broken, flag));
                IEnumerator up = DriveFlag(lane, race, now, () => lane.Plaques.ObjectOf(flag) != null);
                while (up.MoveNext())
                    yield return up.Current;
                GameObject shown = lane.Plaques.ObjectOf(flag);
                InGameAssert.IsTrue(shown != null && shown.activeInHierarchy, "It is drawn");
                InGameAssert.AreEqual(1, lane.Plaques.Count, "A broken one before it is left out");

                Vector3d place = body.GetWorldSurfacePosition(flag.Latitude, flag.Longitude, flag.Altitude);
                double off = ((Vector3d)shown.transform.position - place).magnitude;
                InGameAssert.IsTrue(off < FlagPlaceToleranceMeters, "It is at its place, off by " + off.ToString("F3", CultureInfo.InvariantCulture));
                foreach (Component each in shown.GetComponentsInChildren<Component>(true))
                    InGameAssert.IsTrue(each is Transform || each is Renderer || each is MeshFilter || each is GhostAssetOwner,
                        "Nothing of it runs or collides, got " + each.GetType().Name);
                Vector3 upward = (place - body.position).normalized;
                Bounds box = BoundsOf(shown);
                float tall = 2f * (Mathf.Abs(upward.x) * box.extents.x + Mathf.Abs(upward.y) * box.extents.y + Mathf.Abs(upward.z) * box.extents.z);
                float middle = Vector3.Dot(box.center - (Vector3)place, upward);
                // Stock's flag is 1.4 m tall and about 1 m wide, and its foot is below its place.
                InGameAssert.IsTrue(middle > 0.1f && tall > 1.2f, string.Format(CultureInfo.InvariantCulture,
                    "It stands upright, got height {0:F2} middle {1:F2}", tall, middle));
                InGameAssert.IsTrue(shown.GetComponentsInChildren<Renderer>(true).Any(r =>
                    r.sharedMaterial != null && r.sharedMaterial.mainTexture == GameDatabase.Instance.GetTexture(flag.FlagUrl, false)), "It has its picture");
                InGameAssert.AreEqual(vessels, VesselsWithoutGhosts(), "It is no vessel");
                InGameAssert.AreEqual(saved, SavedVessels(), "It is not in the save");
                InGameAssert.AreEqual(0, planted, "No real flag is planted");

                IEnumerator gone = DriveFlag(lane, race, flag.UntilUT, () => lane.Plaques.Count == 0);
                while (gone.MoveNext())
                    yield return gone.Current;
                InGameAssert.AreEqual(0, lane.Plaques.Count, "It is gone when it was taken away");
                IEnumerator again = DriveFlag(lane, race, now, () => lane.Plaques.ObjectOf(flag) != null);
                while (again.MoveNext())
                    yield return again.Current;
                shown = lane.Plaques.ObjectOf(flag);
                InGameAssert.IsTrue(shown != null, "It is drawn again");
                lane.Dispose();
                yield return null;
                InGameAssert.IsTrue(shown == null, "It is gone with the lane");
                ParsekLog.Info(LandedTag, string.Format(CultureInfo.InvariantCulture, "RaceRivalLane flag OK: off={0:F3} height={1:F2} middle={2:F2}", off, tall, middle));
            }
            finally
            {
                GhostPlaybackLogic.SetSpawnFlagOverrideForTesting(null);
                lane?.Dispose();
                Directory.Delete(scratch, true);
            }
        }

        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "A rival's flag before the camera is found under the pointer and not beside it; its plaque opens in stock's own dialog with the rival's name for the place, the text, who planted it, for which player and when; the dialog's button closes it and gives the controls back, and one still open closes with the lane")]
        public IEnumerator RivalPlaqueOpensStockDialog()
        {
            Vessel active = FlightGlobals.ActiveVessel;
            Camera camera = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
            // In orbit the vessel leaves a flag, which turns with the planet, behind in a frame.
            if (active == null || !active.LandedOrSplashed || camera == null || MapView.MapIsEnabled)
            {
                InGameAssert.Skip("Needs a landed or splashed active vessel in the flight view");
                yield break;
            }
            CelestialBody body = active.mainBody;
            double now = Planetarium.GetUniversalTime();
            // Between the camera and the vessel, so that nothing solid is before it.
            Vector3 eye = camera.transform.position;
            float ahead = Mathf.Min(6f, 0.4f * (active.transform.position - eye).magnitude);
            Vector3 up = (eye - body.position).normalized;
            RivalFlag flag = PlantedFlag(body, eye + camera.transform.forward * ahead - up, now);
            string scratch = Path.Combine(Path.GetTempPath(), "parsek-rival-plaque-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            ParsekFlightRivalLane lane = null;
            try
            {
                RaceRuntime race = FlagRace(scratch);
                lane = ParsekFlightRivalLane.ForTesting(ParsekFlight.Instance, race, FlagStore(flag));
                IEnumerator drawn = DriveFlag(lane, race, now, () => lane.Plaques.ObjectOf(flag) != null);
                while (drawn.MoveNext())
                    yield return drawn.Current;
                InGameAssert.IsTrue(lane.Plaques.ObjectOf(flag) != null, "It is drawn");
                Bounds box = BoundsOf(lane.Plaques.ObjectOf(flag));
                InGameAssert.IsTrue(ReferenceEquals(flag, lane.Plaques.FindUnder(camera, camera.WorldToScreenPoint(box.center))), "The pointer over it finds it");
                Vector3 beside = box.center + camera.transform.right * (box.extents.magnitude + 2f);
                InGameAssert.IsNull(lane.Plaques.FindUnder(camera, camera.WorldToScreenPoint(beside)), "The pointer beside it does not");

                ulong locks = (ulong)InputLockManager.lockMask;
                lane.Plaques.OpenPlaque(flag);
                for (int frame = 0; frame < 5; frame++)
                    yield return null;
                FlagPlaqueDialog dialog = lane.Plaques.Dialog;
                InGameAssert.IsTrue(dialog != null, "Stock's dialog is open");
                string texts = string.Join(" | ", dialog.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true).Select(t => t.text).ToArray());
                InGameAssert.IsTrue(texts.Contains(flag.SiteName) && texts.Contains(flag.PlaqueText), "It says what the rival wrote, got " + texts);
                InGameAssert.IsTrue((ulong)InputLockManager.lockMask != locks, "The controls are held meanwhile");
                dialog.GetComponentsInChildren<Button>(true).First().onClick.Invoke();
                yield return null;
                InGameAssert.IsTrue(dialog == null && lane.Plaques.Dialog == null, "Its button closes it");
                InGameAssert.AreEqual(locks, (ulong)InputLockManager.lockMask, "The controls answer again");

                lane.Plaques.OpenPlaque(flag);
                yield return null;
                dialog = lane.Plaques.Dialog;
                lane.Dispose();
                yield return null;
                InGameAssert.IsTrue(dialog == null, "One still open closes with the lane");
                InGameAssert.AreEqual(locks, (ulong)InputLockManager.lockMask, "And gives the controls back");
                ParsekLog.Info(LandedTag, "RaceRivalLane plaque OK: " + texts.Replace("\n", "\\n"));
            }
            finally
            {
                lane?.Dispose();
                Directory.Delete(scratch, true);
            }
        }

        private static int SavedVessels()
        {
            return HighLogic.CurrentGame.Updated().flightState.protoVessels.Count(v => !GhostMapVessels.IsGhostMapVessel(v.persistentId));
        }

        private static Bounds BoundsOf(GameObject shown)
        {
            Renderer[] renderers = shown.GetComponentsInChildren<Renderer>().Where(r => r.enabled).ToArray();
            Bounds box = renderers[0].bounds;
            foreach (Renderer renderer in renderers)
                box.Encapsulate(renderer.bounds);
            return box;
        }

        private static RivalFlag PlantedFlag(CelestialBody body, Vector3d place, double now)
        {
            Vector3d up = (place - body.position).normalized;
            Quaternion turn = Quaternion.Inverse(body.bodyTransform.rotation) * Quaternion.FromToRotation(Vector3.up, up);
            return new RivalFlag
            {
                PlayerId = "rival-flag-test", RecordingId = "flag", SiteName = "Rival Site",
                PlaqueText = RivalFlag.PlaqueOf("First line", "Jebediah Kerman", "Rival", RaceDate.Of(now - 10.0, GameCalendar.StockKerbin)),
                FlagUrl = "Squad/Flags/orbs", BodyName = body.bodyName, Latitude = body.GetLatitude(place), Longitude = body.GetLongitude(place),
                Altitude = body.GetAltitude(place), Rotation = new double[] { turn.x, turn.y, turn.z, turn.w }, FromUT = now - 10.0, UntilUT = now + 1000.0,
            };
        }

        private static RaceRuntime FlagRace(string scratch)
        {
            var link = new RaceLink(1, RaceIds.NewRaceId(), RaceIds.NewPlayerId(), 0, "", "", "", "", false, "SANDBOX", "", new string[0]);
            return RaceSession.Open(link, new RaceFolder(scratch)).Runtime;
        }

        private static RivalStore FlagStore(params RivalFlag[] flags)
        {
            return RivalStore.ForTesting(flags[0].PlayerId, new StandingLook { DisplayName = "Rival", Look = 1 }, new RivalFlight[0], flags);
        }

        private static IEnumerator DriveFlag(ParsekFlightRivalLane lane, RaceRuntime race, double ut, Func<bool> until)
        {
            float giveUp = Time.realtimeSinceStartup + FlagWaitSeconds;
            while (!until() && Time.realtimeSinceStartup < giveUp)
            {
                ParsekFlightRivalLane.Drive(ref lane, ParsekFlight.Instance, race, ut, null);
                InGameAssert.IsFalse(lane.IsStopped, "The lane must not stop");
                yield return null;
            }
        }
    }
}
