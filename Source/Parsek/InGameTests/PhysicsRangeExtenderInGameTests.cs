using System;
using System.Collections;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The mod Physics Range Extender while a ship is recorded (todo PHYSICS-RANGE-EXTENDER-SUPPORT).
    /// Each cell switches the mod off and on the way its own window does, so that a landed ship
    /// kilometres away unloads and loads again: the mod then takes the focus for the ground under
    /// it and gives it back. Every cell skips without the mod or without such a ship.
    /// </summary>
    public class PhysicsRangeExtenderInGameTests
    {
        private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        /// <summary>The mod lets a lifted ship down at 0.4 m/s from one ship's size above its ground.</summary>
        private const float WaitSeconds = 150f;
        private const float MeasureSeconds = 3f;
        /// <summary>The mod queues a landed ship for its ground from this distance on.</summary>
        private const double FarMeters = 3000.0;
        private const double MostMeters = 90000.0;
        /// <summary>Room for the ship settling on its ground; the mod lifts it by far more.</summary>
        private const double GroundMeters = 3.0;

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        private static Type ModType(string name) => AccessTools.TypeByName(name);

        private static void RequireMod()
        {
            if (ModType(PhysicsRangeExtenderHold.MainTypeName) == null)
                InGameAssert.Skip("Physics Range Extender is not installed");
        }

        private static void SwitchMod(bool on)
        {
            ModType(PhysicsRangeExtenderHold.SettingsTypeName).GetProperty(PhysicsRangeExtenderHold.EnabledName, AnyStatic)
                .SetValue(null, on, null);
            Type main = ModType(PhysicsRangeExtenderHold.MainTypeName);
            if (on) main.GetMethod(PhysicsRangeExtenderHold.ApplyName, AnyStatic).Invoke(null, new object[] { true });
            else main.GetMethod(PhysicsRangeExtenderHold.RestoreName, AnyStatic).Invoke(null, new object[0]);
        }

        private static Vessel FindFarLandedShip(Vessel flown)
        {
            foreach (Vessel v in FlightGlobals.Vessels)
            {
                if (v == null || v == flown || !v.Landed || v.mainBody != flown.mainBody
                    || v.vesselType == VesselType.Debris || v.vesselType == VesselType.Flag
                    || v.vesselType == VesselType.SpaceObject || v.vesselType == VesselType.EVA
                    || GhostMapPresence.IsGhostOrDroneVessel(v.persistentId)) continue;
                double distance = (v.GetWorldPos3D() - flown.GetWorldPos3D()).magnitude;
                if (distance > FarMeters && distance < MostMeters) return v;
            }
            return null;
        }

        private static string Describe(Vessel far)
        {
            Vessel active = FlightGlobals.ActiveVessel;
            return "active=" + (active != null ? active.persistentId : 0u) + " lent=" + BorrowedFocus.IsLent
                + " held=" + BorrowedFocus.HoldsShips + " farLoaded=" + far.loaded + " farPacked=" + far.packed
                + " farSit=" + far.situation + " farAlt=" + far.altitude.ToString("F2", ic)
                + " recording=" + ParsekFlight.GetActiveRecordingIdForTagging();
        }

        private static IEnumerator WaitFor(Func<bool> done, string what, Vessel far)
        {
            float start = Time.realtimeSinceStartup;
            while (!done())
            {
                InGameAssert.IsTrue(Time.realtimeSinceStartup - start < WaitSeconds, what + " did not come: " + Describe(far));
                yield return null;
            }
            ParsekLog.Info("TestRunner", "Range extender: " + what + ": " + Describe(far));
        }

        /// <summary>Off, the far ship unloads; on, it loads and the mod borrows the focus for it and returns it.</summary>
        private static IEnumerator LoadFarShipAgain(Vessel flown, Vessel far)
        {
            SwitchMod(false);
            yield return WaitFor(() => !far.loaded, "far ship unloaded", far);
            yield return MeasureFrames("stock range");
            SwitchMod(true);
            yield return WaitFor(() => BorrowedFocus.IsLent, "focus lent", far);
            InGameAssert.IsTrue(FlightGlobals.ActiveVessel == far, "the mod focused another ship: " + Describe(far));
            InGameAssert.IsTrue(BorrowedFocus.FlownVessel() == flown, "the flown ship was lost: " + Describe(far));
            InGameAssert.IsTrue(BorrowedFocus.IsHeldByMod(far.persistentId), "the lifted ship is not held: " + Describe(far));
            yield return WaitFor(() => !BorrowedFocus.IsLent && !BorrowedFocus.HoldsShips, "focus back and far ship set down", far);
            InGameAssert.IsTrue(FlightGlobals.ActiveVessel == flown, "the focus did not come back: " + Describe(far));
            yield return MeasureFrames("long range");
        }

        /// <summary>Writes how many ships are loaded and what a frame takes with no frame limit; asserts nothing.</summary>
        private static IEnumerator MeasureFrames(string what)
        {
            int limit = Application.targetFrameRate, vSync = QualitySettings.vSyncCount;
            int frames = 0;
            float seconds = 0f, longest = 0f;
            try
            {
                Application.targetFrameRate = -1;
                QualitySettings.vSyncCount = 0;
                yield return null;
                yield return null;
                while (seconds < MeasureSeconds)
                {
                    yield return null;
                    frames++;
                    seconds += Time.unscaledDeltaTime;
                    longest = Math.Max(longest, Time.unscaledDeltaTime);
                }
            }
            finally
            {
                Application.targetFrameRate = limit;
                QualitySettings.vSyncCount = vSync;
            }
            int parts = 0;
            foreach (Vessel v in FlightGlobals.VesselsLoaded) parts += v.parts.Count;
            ParsekLog.Info("TestRunner", "Range extender: frames with " + what + ": loadedShips=" + FlightGlobals.VesselsLoaded.Count
                + " loadedParts=" + parts + " frames=" + frames + " meanMs=" + (1000f * seconds / frames).ToString("F2", ic)
                + " longestMs=" + (1000f * longest).ToString("F1", ic));
        }

        private static void RequireRestingFlight(out ParsekFlight flight, out Vessel flown, out Vessel far)
        {
            RequireMod();
            flight = ParsekFlight.Instance;
            flown = FlightGlobals.ActiveVessel;
            far = flown != null ? FindFarLandedShip(flown) : null;
            if (flight == null || far == null) InGameAssert.Skip("needs a landed ship 3 to 90 km away");
            if (!flown.LandedOrSplashed) InGameAssert.Skip("needs a flown ship at rest");
            if (flight.HasActiveTree || flight.HoldsFlightCameraForWatch) InGameAssert.Skip("needs no recording and no watch running");
        }

        private static void Discard(ParsekFlight flight)
        {
            if (ParsekFlight.HasLiveRecorderForTagging()) flight.StopRecording();
            if (flight.HasActiveTree)
                flight.AutoDiscardActiveTreeWithMessage("range-extender-test", null, "range-extender-test", false);
        }

        [InGameTest(Category = "RangeExtenderFocus", Scene = GameScenes.FLIGHT,
            Description = "Physics Range Extender takes the focus for a far landed ship and gives it back: the recording runs on, on the ship you fly, as the same recording")]
        public IEnumerator FarLandedShip_IsNoShipSwitch()
        {
            ParsekFlight flight;
            Vessel flown, far;
            RequireRestingFlight(out flight, out flown, out far);
            yield return WaitFor(() => far.loaded && !BorrowedFocus.IsLent && !BorrowedFocus.HoldsShips, "far ship at rest", far);
            double lat = flown.latitude, lon = flown.longitude;
            try
            {
                flight.StartRecording(suppressStartScreenMessage: true);
                InGameAssert.IsTrue(flight.HasActiveTree, "the recording did not start");
                string recording = ParsekFlight.GetActiveRecordingIdForTagging();
                yield return new WaitForSeconds(1f);

                yield return LoadFarShipAgain(flown, far);
                InGameAssert.IsTrue(ParsekFlight.HasLiveRecorderForTagging(), "the recorder stopped: " + Describe(far));
                InGameAssert.IsTrue(ParsekFlight.GetActiveRecordingIdForTagging() == recording,
                    "another recording took over from " + recording + ": " + Describe(far));
                InGameAssert.IsTrue(ParsekScenario.Instance.ActiveSwitchSegmentSession == null, "a switch segment began");
                RecordingTree tree = flight.ActiveTreeForSerialization;
                InGameAssert.IsTrue(tree.Recordings.Count == 1, "recordings=" + tree.Recordings.Count);
                yield return new WaitForSeconds(1f);

                flight.StopRecording();
                // The recorder hands its points to the tree at a commit or a switch, and this cell reaches neither.
                flight.FlushRecorderToTreeRecording(flight.ActiveRecorderForSerialization, tree);
                int points = 0;
                double worst = 0.0;
                foreach (TrajectoryPoint p in tree.Recordings[recording].Points)
                {
                    points++;
                    worst = Math.Max(worst, Math.Max(Math.Abs(p.latitude - lat), Math.Abs(p.longitude - lon)));
                }
                ParsekLog.Info("TestRunner", "Range extender: flown ship's recording points=" + points + " worstDeg="
                    + worst.ToString("F5", ic));
                InGameAssert.IsTrue(points > 1, "nothing was recorded");
                InGameAssert.IsTrue(worst < 0.01, "a recorded point is not at the flown ship: " + worst.ToString("F5", ic));
            }
            finally
            {
                SwitchMod(true);
                Discard(flight);
            }
        }

        [InGameTest(Category = "RangeExtenderFocus", Scene = GameScenes.FLIGHT,
            Description = "A recorded landed ship left far behind is lifted and set down by Physics Range Extender: its recording stays on the ground")]
        public IEnumerator FarRecordedShip_StaysOnItsGround()
        {
            ParsekFlight flight;
            Vessel flown, far;
            RequireRestingFlight(out flight, out flown, out far);
            yield return WaitFor(() => far.loaded && !far.packed && !BorrowedFocus.IsLent && !BorrowedFocus.HoldsShips,
                "far ship at rest", far);
            try
            {
                // Recorded, then left for the other ship: it goes on in the background.
                FlightGlobals.ForceSetActiveVessel(far);
                yield return new WaitForSeconds(2f);
                flight.StartRecording(suppressStartScreenMessage: true);
                InGameAssert.IsTrue(flight.HasActiveTree, "the recording did not start");
                yield return new WaitForSeconds(1f);
                double ground = far.altitude;
                FlightGlobals.ForceSetActiveVessel(flown);
                yield return new WaitForSeconds(2f);
                RecordingTree tree = flight.ActiveTreeForSerialization;
                string farRecording;
                InGameAssert.IsTrue(tree != null && tree.BackgroundMap.TryGetValue(far.persistentId, out farRecording),
                    "the ship left behind is not recorded: " + Describe(far));
                farRecording = tree.BackgroundMap[far.persistentId];
                int recordings = tree.Recordings.Count;

                yield return LoadFarShipAgain(flown, far);
                yield return new WaitForSeconds(3f);
                InGameAssert.IsTrue(flight.ActiveTreeForSerialization == tree && tree.Recordings.Count == recordings,
                    "the flight's recordings changed: " + Describe(far));
                double highest = ground, lowest = ground;
                Recording rec = tree.Recordings[farRecording];
                foreach (TrajectoryPoint p in rec.Points)
                {
                    highest = Math.Max(highest, p.altitude);
                    lowest = Math.Min(lowest, p.altitude);
                }
                ParsekLog.Info("TestRunner", "Range extender: far ship's recording points=" + rec.Points.Count
                    + " ground=" + ground.ToString("F2", ic) + " highest=" + highest.ToString("F2", ic)
                    + " lowest=" + lowest.ToString("F2", ic) + " now=" + far.altitude.ToString("F2", ic));
                InGameAssert.IsTrue(highest - ground < GroundMeters && ground - lowest < GroundMeters,
                    "the recording left the ground: ground=" + ground.ToString("F2", ic) + " highest="
                    + highest.ToString("F2", ic) + " lowest=" + lowest.ToString("F2", ic));
            }
            finally
            {
                SwitchMod(true);
                if (FlightGlobals.ActiveVessel != flown && !BorrowedFocus.IsLent) FlightGlobals.ForceSetActiveVessel(flown);
                Discard(flight);
            }
        }
    }
}
