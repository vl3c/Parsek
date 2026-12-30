using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Parsek.InGameTests.Helpers;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Ships built by a base in orbit (<see cref="ShipyardBuilds"/>), each through the mod's own methods:
    /// the ship's flight is recorded from the build and its tree holds the base. Konstruction's focus
    /// switch reloads the flight scene, and the cells go on in the new one.
    /// </summary>
    public class ShipyardBuildInGameTests
    {
        internal const string KonstructionCategory = "KonstructionShipyard";
        internal const string LaunchpadsCategory = "LaunchpadsDock";
        private const string Tag = "TestRunner";
        private const string YardPart = "Konstruction.Orbital.Shipyard.250";
        private const string DockPart = "ELOrbitalDock";
        private const string DockModule = "ELLaunchpad";
        private const string CraftName = "Settings Probe";
        // Konstruction refuses to build with a vessel within 200 m, and the test's host is one.
        private const double YardMeters = 600.0;
        private const float WaitSeconds = 60f;
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        [InGameTest(Category = KonstructionCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A base builds a ship with Konstruction's orbital shipyard: the ship's recording starts at once and the base joins its tree")]
        public IEnumerator AShipBuiltByAnIdleBaseIsLinkedToIt() => BuildWithKonstruction(recordBase: false);

        [InGameTest(Category = KonstructionCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "The same while the base is being recorded: the ship's recording starts in the base's tree, which needs no second link")]
        public IEnumerator AShipBuiltByARecordedBaseJoinsItsTree() => BuildWithKonstruction(recordBase: true);

        private static IEnumerator BuildWithKonstruction(bool recordBase)
        {
            if (PartLoader.getPartInfoByName(YardPart) == null) InGameAssert.Skip("Konstruction is not installed");
            Vessel yard = null;
            IEnumerator fly = FlyBase(YardPart, v => yard = v);
            while (fly.MoveNext()) yield return fly.Current;
            try
            {
                PartModule module = ModuleOf(yard, ShipyardMods.OrbitalYardType.Split('.').Last());
                if (recordBase)
                {
                    ParsekFlight.Instance.StartRecording();
                    IEnumerator started = QuickloadResumeHelpers.WaitForActiveRecording(WaitSeconds);
                    while (started.MoveNext()) yield return started.Current;
                    yield return new WaitForSeconds(2f);
                }
                InGameAssert.AreEqual(recordBase, ParsekFlight.Instance.IsRecording, "the base is recorded only when asked");

                uint yardPid = yard.persistentId;
                double builtAt = Planetarium.GetUniversalTime();
                int before = ParsekFlight.Instance.GetInstanceID();
                Call(module, "VesselSelected", CraftPath(), CraftBrowserDialogLoadNormal(module));
                Call(module, ShipyardMods.LaunchMethod);
                IEnumerator reload = QuickloadResumeHelpers.WaitForFlightReady(before, WaitSeconds);
                while (reload.MoveNext()) yield return reload.Current;
                IEnumerator check = CheckShip(yardPid, builtAt, recordBase ? "a recorded base" : "an idle base",
                    linked: !recordBase);
                while (check.MoveNext()) yield return check.Current;
            }
            finally
            {
                DropRecording();
            }
        }

        [InGameTest(Category = LaunchpadsCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A base builds a craft at an Extraplanetary Launchpads dock: joining the dock is no launch, and the ship let go is recorded in one tree with the base")]
        public IEnumerator ACraftBuiltAtADockIsNoLaunchUntilItIsLetGo()
        {
            if (PartLoader.getPartInfoByName(DockPart) == null)
                InGameAssert.Skip("Extraplanetary Launchpads is not installed");
            Vessel yard = null;
            IEnumerator fly = FlyBase(DockPart, v => yard = v);
            while (fly.MoveNext()) yield return fly.Current;
            try
            {
                uint yardPid = yard.persistentId;
                int ownParts = yard.parts.Count;
                object control = ModuleOf(yard, DockModule).GetType().GetProperty("control", Members)
                    .GetValue(ModuleOf(yard, DockModule), null);
                Call(control, "LoadCraft", CraftPath(), HighLogic.CurrentGame.flagURL, "");
                double builtAt = Planetarium.GetUniversalTime();
                Call(control, ShipyardMods.PadBuildMethod);
                InGameAssert.IsTrue(FlightGlobals.ActiveVessel != yard, "the mod gives the craft the focus for a moment");
                Func<bool> joined = () => yard.parts.Count > ownParts && FlightGlobals.ActiveVessel == yard;
                IEnumerator join = Until(joined, "the craft joins the dock");
                while (join.MoveNext()) yield return join.Current;
                yield return new WaitForSeconds(3f);
                RecordingTree tree = ParsekFlight.Instance.ActiveTreeForSerialization;
                string held = tree == null ? "no flight" : string.Join(",", tree.Recordings.Values
                    .Select(r => r.VesselPersistentId.ToString(IC)).ToArray());
                ParsekLog.Info(Tag, "ShipyardBuild at the dock: base pid=" + yardPid.ToString(IC) + " recorded=" + held);
                InGameAssert.IsTrue(tree == null || tree.Recordings.Values.All(r => r.VesselPersistentId == yardPid),
                    "the craft on its way to the dock has no flight of its own, recorded: " + held);

                Call(control, ShipyardMods.PadReleaseMethod, true);
                IEnumerator go = Until(() => FlightGlobals.ActiveVessel != null
                    && FlightGlobals.ActiveVessel.persistentId != yardPid, "the ship gets the focus");
                while (go.MoveNext()) yield return go.Current;
                IEnumerator check = CheckShip(yardPid, builtAt, "a dock", linked: null);
                while (check.MoveNext()) yield return check.Current;
            }
            finally
            {
                DropRecording();
            }
        }

        // ------------------------------------------------------------------ the rig

        /// <summary>A probe core with the shipyard part on it, in orbit away from the host, with the focus.</summary>
        private static IEnumerator FlyBase(string yardPart, Action<Vessel> onLive)
        {
            IEnumerator unpack = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpack.MoveNext()) yield return unpack.Current;
            DropRecording();
            InGameAssert.IsTrue(File.Exists(CraftPath()), "the save holds the craft to build, " + CraftName);
            var links = new[]
            {
                new JointTurnGhostTests.Link { part = JointTurnGhostTests.CorePart },
                new JointTurnGhostTests.Link { part = yardPart, ownNode = "bottom", parentNode = "top" },
            };
            Vessel host = FlightGlobals.ActiveVessel;
            uint pid = GhostCoOrbitalRig.SpawnCoOrbital(JointTurnGhostTests.Author(links, host, "parsektest-shipyard"),
                host, YardMeters, "shipyard", Tag);
            InGameAssert.IsTrue(pid != 0, "the base could be spawned");
            Vessel yard = null;
            // Too far from the host to leave rails before it has the focus.
            IEnumerator load = Until(() => (yard = FlightRecorder.FindVesselByPid(pid)) != null && yard.loaded,
                "the base loads");
            while (load.MoveNext()) yield return load.Current;
            // Stock refuses a switch while it would not save, and its smoothed G reading of the host is not
            // back at zero for a moment after a scene load.
            IEnumerator calm = Until(() => FlightGlobals.ClearToSave(logMsg: false) == ClearToSaveStatus.CLEAR,
                "stock allows leaving the host");
            while (calm.MoveNext()) yield return calm.Current;
            bool switched = FlightGlobals.SetActiveVessel(yard);
            InGameAssert.IsTrue(switched && FlightGlobals.ActiveVessel == yard, "the base has the focus");
            IEnumerator live = Until(() => FlightGlobals.ready && !yard.packed, "the base leaves rails");
            while (live.MoveNext()) yield return live.Current;
            yield return new WaitForSeconds(3f);
            onLive(yard);
        }

        /// <param name="linked">Whether the base joins as the ship's builder. Null at a dock: the base's own
        /// flight starts with the craft's undock, or ran before, and follows the ship in the background until
        /// its first change; if nothing recorded the undock, the ship starts its own flight, linked.</param>
        private static IEnumerator CheckShip(uint yardPid, double builtAt, string what, bool? linked)
        {
            Vessel ship = FlightGlobals.ActiveVessel;
            InGameAssert.IsTrue(ship != null && ship.persistentId != yardPid, what + ": the new ship has the focus");
            uint shipPid = ship.persistentId;
            Func<Recording> flown = () =>
            {
                ParsekFlight flight = ParsekFlight.Instance;
                RecordingTree active = flight != null && (flight.IsRecording || !linked.HasValue)
                    ? flight.ActiveTreeForSerialization : null;
                if (active != null && !linked.HasValue
                    && active.BackgroundMap.TryGetValue(shipPid, out string followed)) return active.Recordings[followed];
                return active?.ActiveRecordingId != null
                    && active.Recordings.TryGetValue(active.ActiveRecordingId, out Recording r)
                    && r.VesselPersistentId == shipPid ? r : null;
            };
            IEnumerator start = Until(() => flown() != null, what + ": the ship is recorded without being touched");
            while (start.MoveNext()) yield return start.Current;
            yield return new WaitForSeconds(1f);

            RecordingTree tree = ParsekFlight.Instance.ActiveTreeForSerialization;
            BranchPoint build = tree.BranchPoints.FirstOrDefault(b => b.IsShipyardBuild);
            bool held = tree.BackgroundMap.TryGetValue(yardPid, out string baseRec);
            ParsekLog.Info(Tag, "ShipyardBuild checked, " + what + ": linked=" + (build != null)
                + " base recorded=" + held + " flown=" + (tree.ActiveRecordingId == flown()?.RecordingId) + " recordings=" + tree.Recordings.Count.ToString(IC)
                + " after " + (Planetarium.GetUniversalTime() - builtAt).ToString("F1", IC) + " s");
            InGameAssert.IsTrue(held, what + ": the base is recorded in the ship's tree");
            if (linked.HasValue)
                InGameAssert.AreEqual(linked.Value, build != null, what + ": linked as the ship's builder");
            if (build == null) yield break;
            InGameAssert.IsTrue(build.ParentRecordingIds.Contains(flown().RecordingId)
                && build.ChildRecordingIds.Contains(baseRec), what + ": the link goes from the ship to the base");
            // A reload takes no game time and the craft at a dock is let go within the cell.
            InGameAssert.IsTrue(build.UT >= builtAt && build.UT - builtAt < 30.0, what + ": the link is at the build, off by "
                + (build.UT - builtAt).ToString("F1", IC) + " s");
        }

        private static string CraftPath() => Path.Combine(KSPUtil.ApplicationRootPath, "saves", HighLogic.SaveFolder,
            "Ships", "VAB", CraftName + ".craft");

        private static PartModule ModuleOf(Vessel v, string name)
        {
            PartModule module = v.parts.SelectMany(p => p.Modules.Cast<PartModule>())
                .FirstOrDefault(m => m.moduleName == name);
            InGameAssert.IsNotNull(module, "the base has " + name);
            return module;
        }

        /// <summary>What the craft browser hands its caller for a plain load.</summary>
        private static object CraftBrowserDialogLoadNormal(PartModule module)
            => Enum.ToObject(Method(module.GetType(), "VesselSelected").GetParameters()[1].ParameterType, 0);

        private static MethodInfo Method(Type type, string name)
        {
            MethodInfo method = type.GetMethod(name, Members);
            InGameAssert.IsNotNull(method, type.Name + " has " + name);
            return method;
        }

        private static void Call(object target, string name, params object[] arguments)
        {
            try
            {
                Method(target.GetType(), name).Invoke(target, arguments);
            }
            catch (TargetInvocationException ex)
            {
                InGameAssert.Fail(name + " threw " + ex.InnerException);
            }
        }

        internal static IEnumerator Until(Func<bool> done, string what)
        {
            for (float end = Time.realtimeSinceStartup + WaitSeconds; Time.realtimeSinceStartup < end;)
            {
                if (done()) yield break;
                yield return null;
            }
            InGameAssert.Fail("timed out: " + what);
        }

        /// <summary>Drops the running flight unsaved, as the batch restore after the cell expects.</summary>
        internal static void DropRecording()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null) return;
            if (!flight.HasActiveTree)
            {
                if (flight.IsRecording) flight.StopRecording();
                return;
            }
            Method(typeof(ParsekFlight), "DiscardActiveTreeForSuppressedSceneExit").Invoke(flight, new object[]
            {
                HighLogic.LoadedScene, Planetarium.GetUniversalTime(), "shipyard test: drop the flight", false
            });
        }
    }
}
