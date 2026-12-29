using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using Parsek.InGameTests.Helpers;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The mod Haystack and its list, Go and Terminate (todo HAYSTACK-LIST-SKIPS-THE-RULES), on
    /// the mod's own window of the scene. A press is what the window's button starts: Go is its
    /// coroutine <c>SwitchToVessel</c>, Terminate the confirm dialog's <c>TerminateVessel</c>.
    /// Lane PP-132.
    /// </summary>
    public class HaystackInGameTests
    {
        private const float WaitSeconds = 20f;
        private const float LoadSeconds = 90f;
        private const int HoldFrames = 30;
        private const string SessionId = "haystack-ingame-test";
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>The mod's window of this scene and its parts.</summary>
        private sealed class HaystackWindow
        {
            private readonly MonoBehaviour window;
            private readonly object grouped, plain;
            internal readonly object List, ShipInfo;

            internal HaystackWindow(MonoBehaviour window)
            {
                this.window = window;
                List = Part("vesselListController");
                ShipInfo = Part("expandedVesselInfo");
                grouped = Part("groupedScrollerView");
                plain = Part("defaultScrollerView");
            }

            private object Part(string name)
            {
                object part = AccessTools.Field(window.GetType(), name)?.GetValue(window);
                InGameAssert.IsTrue(part != null, "the mod's window has no " + name);
                return part;
            }

            private static PropertyInfo Property(object of, string name)
            {
                PropertyInfo property = of.GetType().GetProperty(name, Members);
                InGameAssert.IsTrue(property != null, of.GetType().Name + " has no " + name);
                return property;
            }

            internal void Select(Vessel ship)
            {
                Property(grouped, "SelectedVessel").SetValue(grouped, ship, null);
                Property(plain, "SelectedVessel").SetValue(plain, ship, null);
            }

            /// <summary>Opens the window and its side panel, or closes both.</summary>
            internal void Show(bool open)
            {
                AccessTools.Field(window.GetType(), "WinVisible").SetValue(window, open);
                Property(ShipInfo, "IsExpanded").SetValue(ShipInfo, open, null);
            }

            internal void PressGo(Vessel ship)
                => window.StartCoroutine((IEnumerator)Haystack.Shape.Switch.Invoke(null, new object[] { ship }));

            internal void ConfirmTerminate() => Haystack.Shape.Terminate.Invoke(ShipInfo, null);

            internal List<Vessel> Fetch()
            {
                Haystack.Shape.Fetch.Invoke(List, null);
                return new List<Vessel>((List<Vessel>)Property(List, "DisplayVessels").GetValue(List, null));
            }

            internal int CountOf(VesselType type)
                => Haystack.Shape.CountsOf(List).TryGetValue(type.ToString(), out int count) ? count : 0;
        }

        /// <summary>A live Re-Fly that owns none of the ships here.</summary>
        private sealed class ForeignReFly : IDisposable
        {
            internal ForeignReFly()
            {
                ReFlySwitchGate.LiveSessionProviderForTesting = () => new ReFlySwitchGate.LiveSession
                {
                    Marker = new ReFlySessionMarker { SessionId = SessionId },
                };
            }

            public void Dispose() => ReFlySwitchGate.LiveSessionProviderForTesting = null;
        }

        /// <summary>The Parsek log lines written while it lives.</summary>
        private sealed class LogLines : IDisposable
        {
            private readonly Action<string> before = ParsekLog.TestObserverForTesting;
            private readonly List<string> lines = new List<string>();

            internal LogLines()
            {
                ParsekLog.TestObserverForTesting = line =>
                {
                    lines.Add(line);
                    before?.Invoke(line);
                };
            }

            internal bool Has(string text) => lines.Exists(l => l != null && l.Contains(text));
            public void Dispose() => ParsekLog.TestObserverForTesting = before;
        }

        private static HaystackWindow RequireWindow()
        {
            if (Haystack.Shape == null) InGameAssert.Skip("Haystack is not installed");
            var window = UnityEngine.Object.FindObjectOfType(AccessTools.TypeByName(HaystackShape.WindowTypeName)) as MonoBehaviour;
            InGameAssert.IsTrue(window != null, "Haystack has no window in " + HighLogic.LoadedScene);
            return new HaystackWindow(window);
        }

        private static bool IsShip(Vessel v)
            => v != null && !v.isEVA && v.vesselType > VesselType.SpaceObject
               && !GhostMapPresence.IsGhostOrDroneVessel(v.persistentId);

        private static Vessel FindShipBeside(Vessel ship)
        {
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
                if (IsShip(v) && v != ship && !v.packed)
                    return v;
            return null;
        }

        private static SwitchSegmentSession Session()
            => ParsekScenario.Instance != null ? ParsekScenario.Instance.ActiveSwitchSegmentSession : null;

        private static string Describe()
        {
            SwitchSegmentSession session = Session();
            ParsekFlight flight = ParsekFlight.Instance;
            return "scene=" + HighLogic.LoadedScene
                + " active=" + (FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.persistentId : 0u)
                + " recording=" + (flight != null && flight.HasActiveTree)
                + " session=" + (session != null ? session.FocusedVesselPersistentId : 0u)
                + " intent=" + (ParsekScenario.Instance != null && ParsekScenario.Instance.CurrentStockActionIntent != null);
        }

        private static void Log(string text) => ParsekLog.Info("TestRunner", "Haystack " + text);

        private static IEnumerator WaitUntil(Func<bool> met, string what, float seconds = WaitSeconds)
        {
            float start = Time.realtimeSinceStartup;
            while (!met())
            {
                InGameAssert.IsTrue(Time.realtimeSinceStartup - start < seconds, what + " did not come: " + Describe());
                yield return null;
            }
        }

        private static IEnumerator HoldFor(Func<bool> kept, string what)
        {
            for (int i = 0; i < HoldFrames; i++)
            {
                yield return null;
                InGameAssert.IsTrue(kept(), what + ": " + Describe());
            }
        }

        private static void DropRecording()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null) return;
            if (ParsekFlight.HasLiveRecorderForTagging()) flight.StopRecording();
            if (flight.HasActiveTree)
                flight.AutoDiscardActiveTreeWithMessage(SessionId, null, SessionId, false);
        }

        [InGameTest(Category = "HaystackSpaceCenter", Scene = GameScenes.SPACECENTER, RunLast = true,
            Description = "Haystack's Go at the Space Center: refused in a Re-Fly for another ship, else it flies the chosen crewed ship and the flight takes it over with a segment, as the stock Fly controls do")]
        public IEnumerator GoAtTheSpaceCenter_FliesByTheRules()
        {
            HaystackWindow window = RequireWindow();
            Vessel ship = FlightGlobals.Vessels.Find(v => IsShip(v) && v.GetVesselCrew().Count > 0);
            if (ship == null) InGameAssert.Skip("needs a crewed ship");
            uint pid = ship.persistentId;

            using (new ForeignReFly())
            {
                window.PressGo(ship);
                yield return HoldFor(() => HighLogic.LoadedScene == GameScenes.SPACECENTER, "the press left in a Re-Fly");
            }
            Log("Go at the Space Center refused in a Re-Fly: " + Describe());

            window.PressGo(ship);
            yield return QuickloadResumeHelpers.WaitForFlightReady(0, LoadSeconds);
            yield return WaitUntil(() => FlightGlobals.ActiveVessel != null && !FlightGlobals.ActiveVessel.packed, "the flight");
            try
            {
                InGameAssert.AreEqual(pid, FlightGlobals.ActiveVessel.persistentId, "another ship is flown: " + Describe());
                yield return WaitUntil(() => Session() != null && Session().FocusedVesselPersistentId == pid,
                    "the segment on the ship flown");
                Log("Go at the Space Center flies: " + Describe());
            }
            finally
            {
                DropRecording();
            }
        }

        [InGameTest(Category = "Haystack", Scene = GameScenes.FLIGHT,
            Description = "Haystack's list holds a shown replay with every real ship, and neither the row nor the count of a replay the Tracking Station's list leaves out")]
        public void List_HoldsTheReplaysTheTrackingStationShows()
        {
            HaystackWindow window = RequireWindow();
            CelestialBody home = Planetarium.fetch.Home;
            double now = Planetarium.GetUniversalTime();
            var orbit = new OrbitSegment
            {
                startUT = now - 600.0,
                endUT = now + 3000.0,
                semiMajorAxis = home.Radius + 250000.0,
                epoch = now,
                bodyName = home.bodyName,
                orbitalFrameRotation = Quaternion.identity,
            };
            var recording = new Recording
            {
                RecordingId = "haystack-" + Guid.NewGuid().ToString("N"),
                VesselName = "Parsek Haystack Replay",
                TerminalStateValue = TerminalState.Orbiting,
                EndpointPhase = RecordingEndpointPhase.OrbitSegment,
                EndpointBodyName = home.bodyName,
                TerminalOrbitBody = home.bodyName,
                TerminalOrbitSemiMajorAxis = orbit.semiMajorAxis,
                TerminalOrbitEpoch = now,
                ExplicitStartUT = orbit.startUT,
                ExplicitEndUT = orbit.endUT,
                PlaybackEnabled = true,
            };
            recording.OrbitSegments.Add(orbit);

            Func<double> clock = GhostMapPresence.CurrentUTNow;
            var recordings = new List<Recording>(RecordingStore.CommittedRecordings);
            var trees = new List<RecordingTree>(RecordingStore.CommittedTrees);
            RecordingStore.ClearCommittedInternal();
            RecordingStore.ClearCommittedTreesInternal();
            uint pid = 0u;
            try
            {
                RecordingStore.AddCommittedInternal(recording);
                GhostMapPresence.CurrentUTNow = () => now;
                Vessel replay = GhostMapPresence.CreateGhostVesselFromSource(
                    0, recording, GhostMapPresence.TrackingStationGhostSource.Segment,
                    orbit, default(TrajectoryPoint), now, loopEpochShiftSeconds: 0.0);
                InGameAssert.IsTrue(replay != null, "the replay got no map vessel");
                pid = replay.persistentId;
                int inGame = FlightGlobals.Vessels.Count;

                GhostIconPlacement.Forget(pid);
                List<Vessel> shown = window.Fetch();
                int shownCount = window.CountOf(replay.vesselType);
                InGameAssert.IsTrue(shown.Contains(replay), "a shown replay is not in the list");

                GhostIconPlacement.Record(new GhostIconPlacement
                {
                    Pid = pid,
                    Frame = Time.frameCount,
                    Mode = GhostIconMode.Hidden,
                    Visibility = GhostIconGroupVisibility.LoopHidden,
                });
                List<Vessel> hidden = window.Fetch();
                int hiddenCount = window.CountOf(replay.vesselType);
                InGameAssert.IsFalse(hidden.Contains(replay), "a replay outside its loop is in the list");
                InGameAssert.AreEqual(shown.Count - 1, hidden.Count, "the rows of the other ships changed");
                InGameAssert.AreEqual(shownCount - 1, hiddenCount, "the count beside the type filter");
                InGameAssert.AreEqual(inGame, FlightGlobals.Vessels.Count, "the game's own vessel list changed");
                foreach (Vessel v in FlightGlobals.Vessels)
                    if (IsShip(v))
                        InGameAssert.IsTrue(hidden.Contains(v), "the list lost the ship " + v.vesselName);
                Log(string.Format(CultureInfo.InvariantCulture, "list: rows={0} replayHidden={1} count={2} countHidden={3}",
                    shown.Count, hidden.Count, shownCount, hiddenCount));
            }
            finally
            {
                if (pid != 0u) GhostIconPlacement.Forget(pid);
                GhostMapPresence.RemoveAllGhostVessels("haystack-ingame-test");
                GhostMapPresence.CurrentUTNow = clock;
                RecordingStore.ClearCommittedInternal();
                RecordingStore.ClearCommittedTreesInternal();
                foreach (Recording r in recordings) RecordingStore.AddCommittedInternal(r);
                foreach (RecordingTree t in trees) RecordingStore.AddCommittedTreeInternal(t);
                window.Fetch();
            }
        }

        [InGameTest(Category = "Haystack", Scene = GameScenes.FLIGHT,
            Description = "Haystack's Go in flight takes the switch rules: grey and refused in a Re-Fly for another ship, else it switches with a new segment, and back after the segment left behind is decided")]
        public IEnumerator GoInFlight_TakesTheSwitchRules()
        {
            HaystackWindow window = RequireWindow();
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel first = FlightGlobals.ActiveVessel;
            Vessel second = first != null ? FindShipBeside(first) : null;
            if (flight == null || second == null) InGameAssert.Skip("needs a second real ship in physics range");
            if (flight.HasActiveTree || flight.HoldsFlightCameraForWatch) InGameAssert.Skip("needs no recording and no watch running");

            try
            {
                window.Select(second);
                window.Show(true);
                using (var log = new LogLines())
                using (new ForeignReFly())
                {
                    // Written by the mod's window as it draws its two buttons.
                    yield return WaitUntil(() => log.Has("Haystack Go grey=True")
                        && log.Has("Haystack Terminate button shown=False"), "the marks in a Re-Fly");
                    window.PressGo(second);
                    yield return HoldFor(() => FlightGlobals.ActiveVessel == first, "the press switched in a Re-Fly");
                }
                Log("Go refused in a Re-Fly: " + Describe());

                flight.StartRecording(suppressStartScreenMessage: true);
                InGameAssert.IsTrue(flight.HasActiveTree, "the recording did not start");
                yield return new WaitForSeconds(2f);
                window.PressGo(second);
                yield return WaitUntil(() => FlightGlobals.ActiveVessel == second
                    && Session() != null && Session().FocusedVesselPersistentId == second.persistentId,
                    "the switch with its segment");
                Log("Go while recording: " + Describe());

                yield return new WaitForSeconds(2f);
                Guid left = Session().SessionId;
                window.PressGo(first);
                yield return WaitUntil(() => FlightGlobals.ActiveVessel == first, "the switch back");
                InGameAssert.IsTrue(Session() == null || Session().SessionId != left,
                    "the segment of the ship left was not decided: " + Describe());
                Log("Go back: " + Describe());
            }
            finally
            {
                window.Show(false);
                DropRecording();
            }
        }

        [InGameTest(Category = "Haystack", Scene = GameScenes.FLIGHT, RunLast = true,
            Description = "Haystack's Terminate in flight: refused in a Re-Fly for another ship; else the crewed ship the flight records in the background ends as one terminated in the Tracking Station does (Destroyed, no snapshot, at that moment, its crew lost) and the flight records on")]
        public IEnumerator TerminateInFlight_EndsTheRecordingAsTheTrackingStationDoes()
        {
            HaystackWindow window = RequireWindow();
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel lost = FlightGlobals.ActiveVessel;
            Vessel flown = lost != null ? FindShipBeside(lost) : null;
            if (flight == null || flown == null || lost.GetVesselCrew().Count == 0)
                InGameAssert.Skip("needs a crewed ship flown and a second real ship in physics range");
            if (flight.HasActiveTree || flight.HoldsFlightCameraForWatch) InGameAssert.Skip("needs no recording and no watch running");
            uint pid = lost.persistentId;

            try
            {
                flight.StartRecording(suppressStartScreenMessage: true);
                yield return new WaitForSeconds(2f);
                window.PressGo(flown);
                yield return WaitUntil(() => FlightGlobals.ActiveVessel == flown, "the switch");
                yield return new WaitForSeconds(2f);
                RecordingTree tree = flight.ActiveTreeForSerialization;
                InGameAssert.IsTrue(tree != null && tree.BackgroundMap.TryGetValue(pid, out string id) && id != null,
                    "the ship left is not recorded in the background: " + Describe());
                Recording ended = tree.Recordings[tree.BackgroundMap[pid]];

                window.Select(lost);
                using (new ForeignReFly())
                    window.ConfirmTerminate();
                yield return HoldFor(() => lost != null && tree.BackgroundMap.ContainsKey(pid), "a refused Terminate ran");
                Log("Terminate refused in a Re-Fly: " + Describe());

                List<ProtoCrewMember> crew = lost.GetVesselCrew();
                double at = Planetarium.GetUniversalTime();
                window.ConfirmTerminate();
                InGameAssert.IsTrue(lost == null, "the ship is still there");
                yield return new WaitForSeconds(2f);

                InGameAssert.IsTrue(FlightGlobals.ActiveVessel == flown && flight.HasActiveTree && flight.IsRecording
                    && ReferenceEquals(flight.ActiveTreeForSerialization, tree), "the flight did not go on: " + Describe());
                InGameAssert.IsFalse(FlightGlobals.Vessels.Exists(v => v != null && v.persistentId == pid), "the ship came back");
                InGameAssert.IsFalse(tree.BackgroundMap.ContainsKey(pid), "the ship is still a background member");
                InGameAssert.IsTrue(ended.TerminalStateValue == TerminalState.Destroyed,
                    "the recording ended " + ended.TerminalStateValue);
                InGameAssert.IsNull(ended.VesselSnapshot, "the recording kept its ship");
                InGameAssert.ApproxEqual(at, ended.EndUT, 0.5, "the recording ends at another moment");
                foreach (ProtoCrewMember kerbal in crew)
                    InGameAssert.IsTrue(kerbal.rosterStatus == ProtoCrewMember.RosterStatus.Missing
                        || kerbal.rosterStatus == ProtoCrewMember.RosterStatus.Dead, kerbal.name + " is " + kerbal.rosterStatus);
                Log(string.Format(CultureInfo.InvariantCulture,
                    "Terminate: pid={0} terminal={1} snapshot=none endsAfter={2:F2}s crew={3} crewStatus={4} {5}",
                    pid, ended.TerminalStateValue, ended.EndUT - at, crew.Count,
                    crew[0].rosterStatus, Describe()));
            }
            finally
            {
                DropRecording();
            }
        }
    }
}
