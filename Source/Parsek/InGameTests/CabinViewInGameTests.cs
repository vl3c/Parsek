using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The cabin (IVA) view of a replayed ship (docs/dev/design-far-watch.md 7.9): every loaded
    /// interior builds without its scripts, and the built cabin is held against stock's own IVA of
    /// the flown ship: the eye's place, the head's turn and every moving part of the instruments.
    /// </summary>
    public class CabinViewInGameTests
    {
        private const string Category = "CabinView";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The interior of every loaded crew part builds with its crew and without a script, a collider or a live camera, and can be seen by its second kerbal too")]
        public IEnumerator EveryInteriorBuilds()
        {
            int built = 0, instruments = 0, switched = 0;
            var seen = new HashSet<string>();
            foreach (AvailablePart info in PartLoader.LoadedPartsList)
            {
                string interior = info != null && info.partPrefab != null ? GhostCabin.InteriorOfPart(info.name) : null;
                if (interior == null || !seen.Add(interior)) continue;
                var spec = new GhostCabinSpec { PartPid = 1, PartName = info.name, InteriorName = interior };
                for (int i = 0; i < Math.Max(1, info.partPrefab.CrewCapacity); i++) spec.Crew.Add("Cabin Test " + i);
                GhostCabin cabin = GhostCabin.Build(spec, out string reason);
                InGameAssert.IsTrue(cabin != null, info.name + " / " + interior + ": " + reason);
                try
                {
                    foreach (MonoBehaviour script in cabin.InteriorRoot.GetComponentsInChildren<MonoBehaviour>(true))
                        InGameAssert.IsTrue(script is TMPro.TMP_Text || script is InternalText,
                            interior + ": script left behind: " + script.GetType().Name);
                    InGameAssert.AreEqual(0, cabin.InteriorRoot.GetComponentsInChildren<Collider>(true).Length, interior + ": colliders");
                    foreach (Camera camera in cabin.InteriorRoot.GetComponentsInChildren<Camera>(true))
                        InGameAssert.IsTrue(!camera.enabled, interior + ": a camera is on");
                    if (cabin.HasFigureIn(0) && cabin.HasFigureIn(1))
                    {
                        SwitchEyes(cabin, spec);
                        switched++;
                    }
                    string shown = cabin.DescribeInstruments();
                    if (shown.Length > 0) instruments++;
                    built++;
                }
                finally
                {
                    cabin.Destroy("in-game test");
                }
                yield return null;
            }
            ParsekLog.Info("TestRunner", string.Format(IC, "CabinView interiors: built={0} withInstruments={1} eyesSwitched={2}", built, instruments, switched));
            InGameAssert.IsTrue(built >= 10, "interiors built: " + built);
            InGameAssert.IsTrue(instruments > 0, "no interior has an instrument");
            InGameAssert.IsTrue(switched > 0, "no interior has two kerbals to look from");
        }

        // V from one kerbal of a cabin to the next and back: the eye moves, and only the head looked from is missing.
        private static void SwitchEyes(GhostCabin cabin, GhostCabinSpec spec)
        {
            Transform part = cabin.InteriorRoot.parent;
            cabin.Place(part, Quaternion.identity, out Vector3 first, out _, out _, out _);
            InGameAssert.IsTrue(cabin.HeadHidden(0) && !cabin.HeadHidden(1), cabin.InteriorName + ": the first kerbal's head is the one left out");
            InGameAssert.IsTrue(cabin.TryUseEyesOf(spec.From(1)), cabin.InteriorName + ": the second kerbal has eyes");
            cabin.Place(part, Quaternion.identity, out Vector3 second, out _, out _, out _);
            InGameAssert.IsTrue(!cabin.HeadHidden(0) && cabin.HeadHidden(1), cabin.InteriorName + ": the second kerbal's head is the one left out");
            InGameAssert.IsTrue(Vector3.Distance(first, second) > 0.1f, cabin.InteriorName + ": the eye did not move");
            InGameAssert.IsTrue(cabin.TryUseEyesOf(spec) && cabin.HeadHidden(0) && !cabin.HeadHidden(1), cabin.InteriorName + ": back to the first kerbal");
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "On the flown ship, Parsek's cabin puts the eye where stock's IVA puts it and its instruments stand as stock's do")]
        public IEnumerator TheCabinStandsAsStocksOwn()
        {
            Vessel ship = FlightGlobals.ActiveVessel;
            if (ship == null || ship.packed || ship.isEVA) InGameAssert.Skip("needs a flown, unpacked ship");
            Part part = ship.parts.Find(p => p.internalModel != null && p.internalModel.seats.Count > 0
                && p.internalModel.seats.Exists(s => s.kerbalRef != null) && GhostCabin.InteriorOfPart(p.partInfo.name) != null);
            if (part == null) InGameAssert.Skip("the flown ship has no cabin with a kerbal in it");
            InternalModel stock = part.internalModel;
            int seated = stock.seats.FindIndex(s => s.kerbalRef != null);
            Kerbal viewer = stock.seats[seated].kerbalRef;
            // Stock's kerbal answers a few seconds after its start (Kerbal.Start, the portrait's static).
            for (float until = Time.realtimeSinceStartup + 20f; viewer != null && viewer.state != Kerbal.States.ALIVE && Time.realtimeSinceStartup < until;)
                yield return null;
            InGameAssert.IsTrue(viewer != null && viewer.state == Kerbal.States.ALIVE, "the kerbal in the seat is ready");
            var spec = new GhostCabinSpec { PartPid = part.persistentId, PartName = part.partInfo.name, InteriorName = GhostCabin.InteriorOfPart(part.partInfo.name), Viewer = seated };
            foreach (InternalSeat seat in stock.seats)
                spec.Crew.Add(seat.crew != null ? seat.crew.name : null);

            GhostCabin cabin = null;
            InGameAssert.IsTrue(CameraManager.Instance.SetCameraIVA(viewer, true), "stock's IVA opens");
            try
            {
                cabin = GhostCabin.Build(spec, out string reason);
                InGameAssert.IsTrue(cabin != null, "the cabin builds: " + reason);
                float eased = Time.realtimeSinceStartup + 3f; // stock's hands ease in
                while (Time.realtimeSinceStartup < eased) yield return null;
                yield return new WaitForEndOfFrame();
                GhostCabinReadings readings = WatchCabinView.ReadingsAt(ship.mainBody, part.transform.position, part.transform.rotation,
                    (Vector3)ship.srf_velocity, FlightInputHandler.state.mainThrottle);
                readings.OrbitSpeed = FlightGlobals.speedDisplayMode == FlightGlobals.SpeedDisplayModes.Orbit;
                cabin.ShowReadings(ref readings);
                cabin.Place(part.transform, Quaternion.identity, out _, out _, out Vector3 position, out Quaternion rotation);
                Transform seen = FlightCamera.fetch.transform;
                float offM = Vector3.Distance(seen.position, position);
                float turnDeg = Quaternion.Angle(seen.rotation, rotation);
                var differences = new List<string>();
                // Stock shakes the crew's portrait cameras (Kerbal.kerbalSeatCamUpdate); nobody sees them.
                var portraitCameras = new HashSet<Transform>();
                foreach (InternalSeat seat in stock.seats)
                    if (seat.portraitCamera != null) portraitCameras.Add(seat.portraitCamera.transform);
                int compared = Compare(stock.transform, cabin.InteriorRoot, "", portraitCameras, differences);
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "CabinView against stock: interior={0} offM={1:F4} turnDeg={2:F3} fov={3:F1} parts={4} differing={5} [{6}] {7}",
                    spec.InteriorName, offM, turnDeg, FlightCamera.fetch.mainCamera.fieldOfView, compared, differences.Count,
                    string.Join("; ", differences.ToArray()), cabin.DescribeInstruments()));
                InGameAssert.IsTrue(offM < 0.03f, string.Format(IC, "eye off by {0:F4} m", offM));
                InGameAssert.IsTrue(turnDeg < 2f, string.Format(IC, "eye turned by {0:F3} degrees", turnDeg));
                InGameAssert.IsTrue(compared > 10, "transforms compared: " + compared);
                InGameAssert.AreEqual(0, differences.Count, "parts of the cabin that differ from stock's: " + string.Join("; ", differences.ToArray()));
            }
            finally
            {
                if (cabin != null) cabin.Destroy("in-game test");
                CameraManager.Instance.SetCameraFlight();
            }
        }

        // Both cabins come from one prefab, so a child pairs with the child of its place and name.
        // The crew's figures are left out: stock's keep moving. So is what is switched off in both.
        private static int Compare(Transform stock, Transform ours, string path, HashSet<Transform> leftOut, List<string> differences)
        {
            int compared = 0;
            int children = Math.Min(stock.childCount, ours.childCount);
            for (int i = 0; i < children; i++)
            {
                Transform a = stock.GetChild(i), b = ours.GetChild(i);
                if (a.name != b.name || a.GetComponent<Kerbal>() != null || a.GetComponent<InternalText>() != null || leftOut.Contains(a)) continue;
                if (!a.gameObject.activeSelf && !b.gameObject.activeSelf) continue;
                string where = path + "/" + a.name;
                float turn = Quaternion.Angle(a.localRotation, b.localRotation);
                float off = Vector3.Distance(a.localPosition, b.localPosition);
                compared++;
                if (turn > 1.5f || off > 0.002f || a.gameObject.activeSelf != b.gameObject.activeSelf)
                    differences.Add(string.Format(IC, "{0} turnDeg={1:F2} offM={2:F4} on={3}/{4}", where, turn, off, a.gameObject.activeSelf, b.gameObject.activeSelf));
                compared += Compare(a, b, where, leftOut, differences);
            }
            return compared;
        }
    }
}
