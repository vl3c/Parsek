using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The mod Kerbal Engineer Redux and its "Switch to Target" button (todo
    /// KER-SWITCH-TO-TARGET-SKIPS-GATES), pressed as its window presses it: the mod's own
    /// <c>SwitchToVessel(target, active)</c>, which the mod's next <c>Update</c> carries out.
    /// </summary>
    public class KerbalEngineerInGameTests
    {
        private const float WaitSeconds = 20f;
        private const int HoldFrames = 30;

        private static MethodInfo RequireButton()
        {
            Type core = AccessTools.TypeByName(KerbalEngineerSwitch.CoreTypeName);
            if (core == null) InGameAssert.Skip("Kerbal Engineer is not installed");
            MethodInfo press = core.GetMethod("SwitchToVessel", BindingFlags.Static | BindingFlags.Public);
            InGameAssert.IsTrue(press != null, "the mod has no SwitchToVessel");
            return press;
        }

        private static Vessel FindShipBeside(Vessel ship)
        {
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
                if (v != null && v != ship && !v.packed && !v.isEVA && v.vesselType > VesselType.SpaceObject
                    && !GhostMapPresence.IsGhostOrDroneVessel(v.persistentId))
                    return v;
            return null;
        }

        private static uint TargetPid()
        {
            Vessel t = FlightGlobals.fetch.VesselTarget != null ? FlightGlobals.fetch.VesselTarget.GetVessel() : null;
            return t != null ? t.persistentId : 0u;
        }

        private static string Describe()
        {
            SwitchSegmentSession session = ParsekScenario.Instance != null
                ? ParsekScenario.Instance.ActiveSwitchSegmentSession : null;
            return "active=" + FlightGlobals.ActiveVessel.persistentId + " target=" + TargetPid()
                + " recording=" + ParsekFlight.Instance.HasActiveTree
                + " session=" + (session != null ? session.FocusedVesselPersistentId : 0u)
                + " intent=" + (ParsekScenario.Instance != null && ParsekScenario.Instance.CurrentStockActionIntent != null);
        }

        private static IEnumerator WaitForSwitch(Vessel to, Vessel from, string what)
        {
            float start = Time.realtimeSinceStartup;
            while (FlightGlobals.ActiveVessel != to || TargetPid() != from.persistentId)
            {
                InGameAssert.IsTrue(Time.realtimeSinceStartup - start < WaitSeconds, what + " did not come: " + Describe());
                yield return null;
            }
            ParsekLog.Info("TestRunner", "Kerbal Engineer " + what + ": " + Describe());
        }

        [InGameTest(Category = "KerbalEngineerSwitch", Scene = GameScenes.FLIGHT,
            Description = "Kerbal Engineer's Switch to Target takes the switch rules: refused in a Re-Fly for another ship, else it switches with the intent armed, decides the recording left behind and hands the old ship over as the target")]
        public IEnumerator SwitchToTarget_TakesTheSwitchRules()
        {
            MethodInfo press = RequireButton();
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel first = FlightGlobals.ActiveVessel;
            Vessel second = first != null ? FindShipBeside(first) : null;
            if (flight == null || second == null) InGameAssert.Skip("needs a second real ship in physics range");
            if (flight.HasActiveTree || flight.HoldsFlightCameraForWatch) InGameAssert.Skip("needs no recording and no watch running");

            // A Re-Fly that owns neither ship: the press does nothing and is not kept for later.
            try
            {
                ReFlySwitchGate.LiveSessionProviderForTesting = () => new ReFlySwitchGate.LiveSession
                {
                    Marker = new ReFlySessionMarker { SessionId = "ker-ingame-test" },
                };
                press.Invoke(null, new object[] { second, first });
                for (int i = 0; i < HoldFrames; i++)
                {
                    yield return null;
                    InGameAssert.IsTrue(FlightGlobals.ActiveVessel == first, "the press switched in a Re-Fly: " + Describe());
                }
            }
            finally
            {
                ReFlySwitchGate.LiveSessionProviderForTesting = null;
            }
            for (int i = 0; i < HoldFrames; i++) yield return null;
            InGameAssert.IsTrue(FlightGlobals.ActiveVessel == first, "the refused press was carried out later: " + Describe());
            ParsekLog.Info("TestRunner", "Kerbal Engineer refused in a Re-Fly: " + Describe());

            try
            {
                // Recording, no switch segment yet: the mod's own switch with the intent armed.
                flight.StartRecording(suppressStartScreenMessage: true);
                InGameAssert.IsTrue(flight.HasActiveTree, "the recording did not start");
                yield return new WaitForSeconds(2f);
                press.Invoke(null, new object[] { second, first });
                yield return WaitForSwitch(second, first, "switch while recording");
                SwitchSegmentSession session = ParsekScenario.Instance.ActiveSwitchSegmentSession;
                InGameAssert.IsTrue(session != null && session.FocusedVesselPersistentId == second.persistentId,
                    "the switch started no segment on the ship switched to: " + Describe());

                // A segment runs on the ship left: it is decided first, and that step switches.
                yield return new WaitForSeconds(2f);
                Guid left = session.SessionId;
                press.Invoke(null, new object[] { first, second });
                yield return WaitForSwitch(first, second, "switch back");
                session = ParsekScenario.Instance.ActiveSwitchSegmentSession;
                InGameAssert.IsTrue(session == null || session.SessionId != left,
                    "the segment of the ship left was not decided: " + Describe());
            }
            finally
            {
                if (ParsekFlight.HasLiveRecorderForTagging()) flight.StopRecording();
                if (flight.HasActiveTree)
                    flight.AutoDiscardActiveTreeWithMessage("ker-ingame-test", null, "ker-ingame-test", false);
            }
        }

        // ---- the readouts in a far watch and a Mission Rewatch (todo KER-NUMBERS-OF-THE-CAMERA) ----

        private const string CaptureId = "parsek.ingame.kerbal-engineer";
        private const string ReadoutPrefix = "KerbalEngineer.Flight.Readouts.";
        private const int CaptureFrames = 60;

        // The lines the mod drew since the last clear, by readout type.
        private static readonly Dictionary<string, string> drawn = new Dictionary<string, string>();
        private static double worstAltitudeError;

        private static void CaptureLine(object __instance, string value)
        {
            drawn[__instance.GetType().FullName.Replace(ReadoutPrefix, "")] = value;
            if (CameraDrone.IsActive() && KerbalEngineerWatch.TryReadWatchedShip(out WatchedShipReadings ship))
                worstAltitudeError = Math.Max(worstAltitudeError, Math.Abs(FlightGlobals.ActiveVessel.altitude - ship.Altitude));
        }

        /// <summary>
        /// The mod's docked VESSEL section on screen with readouts of each kind, and the player's own
        /// section back on <see cref="Restore"/>. The mod writes its sections to its settings file at a
        /// scene change.
        /// </summary>
        private sealed class Panels
        {
            private static readonly string[] Shown =
            {
                "Vessel.Name", "Surface.Situation", "Surface.AltitudeSeaLevel", "Surface.AltitudeTerrain",
                "Surface.VerticalSpeed", "Surface.HorizontalSpeed", "Vessel.Heading", "Orbital.ApoapsisHeight",
                "Surface.GeeForce", "Vessel.Throttle", "Vessel.Mass", "Vessel.PartCount", "Vessel.ElectricCharge",
                "Vessel.DeltaVTotal", "Vessel.ThrustToWeight", "Thermal.HottestPart", "Body.BodyName",
            };

            private readonly bool hidden, visible;
            private readonly IList readouts;

            private static object Section()
            {
                foreach (object section in (IList)Get(ModType("Flight.Sections.SectionLibrary"), null, "StockSections"))
                    if ((string)Get(section.GetType(), section, "Name") == "VESSEL") return section;
                InGameAssert.Fail("the mod has no VESSEL section");
                return null;
            }

            internal Panels()
            {
                object stack = Get(ModType("Flight.DisplayStack"), null, "Instance");
                object section = Section();
                hidden = (bool)Get(stack.GetType(), stack, "Hidden");
                visible = (bool)Get(section.GetType(), section, "IsVisible");
                readouts = (IList)Get(section.GetType(), section, "ReadoutModules");

                var chosen = (IList)Activator.CreateInstance(readouts.GetType());
                foreach (string name in Shown)
                    foreach (object readout in (IList)Get(ModType("Flight.Readouts.ReadoutLibrary"), null, "Readouts"))
                        if (readout.GetType().FullName == ReadoutPrefix + name) chosen.Add(readout);
                InGameAssert.AreEqual(Shown.Length, chosen.Count, "the mod lacks one of the readouts");
                Set(section, "ReadoutModules", chosen);
                Set(section, "IsVisible", true);
                Set(stack, "Hidden", false);
            }

            internal void Restore()
            {
                object stack = Get(ModType("Flight.DisplayStack"), null, "Instance");
                object section = Section();
                Set(section, "ReadoutModules", readouts);
                Set(section, "IsVisible", visible);
                Set(stack, "Hidden", hidden);
            }
        }

        // What the player had before KerbalEngineerPanelsOn; KerbalEngineerPanelsBack puts it back.
        private static Panels panelsLeftOn;

        private static Type ModType(string name)
        {
            Type type = AccessTools.TypeByName("KerbalEngineer." + name);
            InGameAssert.IsTrue(type != null, "the mod has no type " + name);
            return type;
        }

        private static object Get(Type type, object of, string name) => AccessTools.Property(type, name).GetValue(of, null);

        private static void Set(object of, string name, object value)
            => AccessTools.Property(of.GetType(), name).SetValue(of, value, null);

        private static string Drawn(string readout) => drawn.TryGetValue(readout, out string text) ? text : null;

        private static string DescribeDrawn()
        {
            var parts = new List<string>();
            foreach (KeyValuePair<string, string> line in drawn) parts.Add(line.Key + "='" + line.Value + "'");
            parts.Sort(StringComparer.Ordinal);
            return string.Join(" ", parts.ToArray());
        }

        private static IEnumerator Capture()
        {
            drawn.Clear();
            for (int i = 0; i < CaptureFrames; i++) yield return null;
        }

        private static void AssertShowsTheShipFlown(Vessel ship, string when)
        {
            InGameAssert.AreEqual(ship.vesselName, Drawn("Vessel.Name"), when + ": the name; " + DescribeDrawn());
            InGameAssert.IsTrue(Drawn("Surface.GeeForce") == null, when + ": the G-Force line is not the mod's own");
            InGameAssert.IsTrue(Drawn("Vessel.ElectricCharge") != null && Drawn("Vessel.ElectricCharge") != KerbalEngineerWatch.NoNumber,
                when + ": the electric charge is blank; " + DescribeDrawn());
            ParsekLog.Info("TestRunner", "Kerbal Engineer " + when + ": " + DescribeDrawn());
        }

        [InGameTest(Category = "KerbalEngineerWatch", Scene = GameScenes.FLIGHT,
            Description = "In a far watch Kerbal Engineer shows the watched ship's name, altitude and speeds and '--' for what needs the real ship; before and after it shows the ship flown")]
        public IEnumerator FarWatch_ShowsTheWatchedShipOrNothing()
        {
            RequireButton();
            InGameAssert.IsTrue(KerbalEngineerWatch.Live.Known, "the mod has another shape than the version read");
            FarWatchInGameFixture fx = FarWatchInGameFixture.RequireScene();
            yield return fx.WaitForFarGhost();
            int ghost = fx.GhostIndex;
            if (ghost < 0) InGameAssert.Skip("needs a non-debris ghost past 200 km from the ship or at another body");

            var harmony = new Harmony(CaptureId);
            Panels panels = null;
            try
            {
                panels = new Panels();
                foreach (MethodBase line in KerbalEngineerWatch.Live.TextLines)
                    harmony.Patch(line, postfix: new HarmonyMethod(
                        AccessTools.Method(typeof(KerbalEngineerInGameTests), nameof(CaptureLine))));
                yield return Capture();
                AssertShowsTheShipFlown(fx.Ship, "before the far watch");

                yield return fx.Start(ghost, follow: true);
                yield return fx.WaitFollowing();
                yield return Capture();
                worstAltitudeError = 0.0;
                yield return Capture();
                fx.SkipIfFollowEndedByTheScene();
                string shown = DescribeDrawn();
                InGameAssert.AreEqual(fx.Watch.WatchedRecording.VesselName, Drawn("Vessel.Name"), "the name; " + shown);
                InGameAssert.AreEqual(KerbalEngineerWatch.NoNumber, Drawn("Surface.GeeForce"), "the G-Force; " + shown);
                InGameAssert.AreEqual(KerbalEngineerWatch.NoNumber, Drawn("Vessel.ElectricCharge"), "the electric charge; " + shown);
                foreach (string part in new[] { "Vessel.Mass", "Vessel.PartCount", "Vessel.DeltaVTotal",
                    "Vessel.ThrustToWeight", "Thermal.HottestPart" })
                    InGameAssert.IsTrue(Drawn(part) == null || Drawn(part) == KerbalEngineerWatch.NoNumber,
                        "a number of the camera: " + part + "; " + shown);
                foreach (string path in new[] { "Surface.AltitudeSeaLevel", "Surface.AltitudeTerrain", "Surface.VerticalSpeed",
                    "Surface.HorizontalSpeed", "Surface.Situation", "Vessel.Heading", "Orbital.ApoapsisHeight", "Body.BodyName" })
                    InGameAssert.IsTrue(Drawn(path) != null && Drawn(path) != KerbalEngineerWatch.NoNumber,
                        "no number of the watched ship: " + path + "; " + shown);
                InGameAssert.IsLessThan(worstAltitudeError, 0.001, "the altitude read is not the watched ship's");
                Vessel drone = FarWatchInGameFixture.FindDrone();
                InGameAssert.AreEqual(CameraDroneIdentity.DroneVesselName, drone.vesselName, "the camera kept a lent name");
                ParsekLog.Info("TestRunner", "Kerbal Engineer in the far watch: " + shown);

                yield return fx.Stop();
                yield return Capture();
                AssertShowsTheShipFlown(fx.Ship, "after the far watch");
            }
            finally
            {
                harmony.UnpatchAll(CaptureId);
                if (panels != null) panels.Restore();
                fx.EndNow("kerbal-engineer");
            }
        }

        [InGameTest(Category = "KerbalEngineerPanelsOn", Scene = GameScenes.FLIGHT,
            Description = "Kerbal Engineer's VESSEL section is put on screen and stays for the pictures of a Mission Rewatch; KerbalEngineerPanelsBack gives the player's own back")]
        public IEnumerator Panels_PutOnScreen()
        {
            RequireButton();
            if (panelsLeftOn == null) panelsLeftOn = new Panels();
            yield return null;
        }

        [InGameTest(Category = "KerbalEngineerPanelsBack", Scene = GameScenes.FLIGHT,
            Description = "The section Kerbal Engineer had before KerbalEngineerPanelsOn is back")]
        public IEnumerator Panels_GivenBack()
        {
            RequireButton();
            if (panelsLeftOn == null) InGameAssert.Skip("needs KerbalEngineerPanelsOn run before it");
            panelsLeftOn.Restore();
            panelsLeftOn = null;
            yield return null;
        }
    }
}
