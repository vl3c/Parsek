using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Parsek.InGameTests
{
    public partial class RaceRivalLane
    {
        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "The rival store over a rival cache on the real disk, made from what this save shares: every shared flight is there and playable while its trajectory and ghost files are locked, so none is opened, and the paths the store gives load a flight")]
        public void RivalStoreBuildsFromScratchCache()
        {
            string scratch = Path.Combine(Path.GetTempPath(), "parsek-rival-store-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            var locks = new List<FileStream>();
            try
            {
                var folder = new RaceFolder(scratch);
                if (!MakeRivalCache(scratch, folder, out string playerId, out string shortId, out string why))
                {
                    InGameAssert.Skip(NeedsSharedMission + why);
                    return;
                }
                int committed = RecordingStore.CommittedRecordings.Count;

                foreach (string file in Directory.GetFiles(Path.Combine(scratch, "rivals", shortId, "payload")))
                    locks.Add(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None));
                List<RivalStandingVerdict> verdicts = RivalCache.ReadVerdicts(folder);
                RivalStore store = RivalStore.Build(verdicts, folder, CoastBridgePlayback.LiveBodies, GameCalendar.StockKerbin);
                Release(locks);

                InGameAssert.AreEqual(1, verdicts.Count, "One rival");
                InGameAssert.AreEqual(RivalStandingOutcome.Applied, verdicts[0].Outcome, "The standing is in effect");
                InGameAssert.AreEqual(verdicts[0].FilesTotal, verdicts[0].FilesDone, "Every file it names is here");
                InGameAssert.AreEqual(verdicts[0].Shared.Recordings.Count, store.Flights.Count, "Every shared flight is in the store");
                foreach (RivalFlight each in store.Flights)
                    InGameAssert.IsTrue(each.Playable, each.Header.RecordingId + " is playable, got " + each.UnplayableReason);
                InGameAssert.AreEqual(committed, RecordingStore.CommittedRecordings.Count, "Nothing joins the own recordings");

                RivalFlight flight = store.Flights[0];
                InGameAssert.IsTrue(RivalFlightLoader.TryLoadPayload(flight, store.PathsOf(flight), CoastBridgePlayback.LiveBodies,
                    GhostVisualBuilder.IsPartInstalled, out string reason), "The first flight's files must load, got " + reason);

                ParsekLog.Info(LandedTag, string.Format(CultureInfo.InvariantCulture,
                    "RaceRivalLane rival store OK: flights={0} files={1}", store.Flights.Count, verdicts[0].FilesTotal));
            }
            finally
            {
                Release(locks);
                Directory.Delete(scratch, true);
            }
        }

        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "What a scene calls on the race: a session over a race folder of its own, with a rival made from what this save shares, has no rival store until the scene is ready, has every shared flight then and no store after the scene, and has none of that rival's flights once local.cfg hides him; the session that runs is not touched")]
        public void RaceRuntimeSceneCalls()
        {
            string scratch = Path.Combine(Path.GetTempPath(), "parsek-rival-scene-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            try
            {
                var folder = new RaceFolder(scratch);
                if (!MakeRivalCache(scratch, folder, out string playerId, out _, out string why))
                {
                    InGameAssert.Skip(NeedsSharedMission + why);
                    return;
                }
                RaceSession running = RaceSession.Current;
                var link = new RaceLink(1, RaceIds.NewRaceId(), RaceIds.NewPlayerId(), 0, "", "", "", "", false, "SANDBOX", "", new string[0]);
                RaceRuntime race = RaceSession.Open(link, folder).Runtime;
                InGameAssert.IsNull(race.Rivals, "No store before the scene is ready");
                race.SceneReady(GameScenes.FLIGHT, CoastBridgePlayback.LiveBodies);
                int flights = race.Rivals.Flights.Count;
                InGameAssert.IsTrue(flights > 0, "The shared flights are there");
                InGameAssert.AreEqual(playerId, race.Rivals.Flights[0].Header.PlayerId, "They are the rival's");
                race.SceneExit();
                InGameAssert.IsNull(race.Rivals, "No store after the scene");

                var show = new ConfigNode(RaceManifestCodec.NodeShow);
                ConfigNode row = show.AddNode(RaceManifestCodec.NodeShowRival);
                row.AddValue(RaceLinkCodec.KeyPlayerId, playerId);
                row.AddValue(RaceManifestCodec.KeyShow, "False");
                WriteText(folder, RaceManifestCodec.LocalFileName,
                    RaceCfgText.Text(RaceManifestCodec.WriteLocal(new RaceLocal { DisplayName = "Scene", Show = show }), "\n"));
                race = RaceSession.Open(link, folder).Runtime;
                race.SceneReady(GameScenes.FLIGHT, CoastBridgePlayback.LiveBodies);
                InGameAssert.IsFalse(race.IsRivalShown(playerId), "The rival local.cfg hides");
                InGameAssert.IsTrue(race.IsRivalShown(RaceIds.NewPlayerId()), "A rival it does not name");
                InGameAssert.AreEqual(0, race.Rivals.Flights.Count, "A hidden rival has no flight in the scene");
                race.SceneExit();
                InGameAssert.IsTrue(ReferenceEquals(running, RaceSession.Current), "The running session stays");

                ParsekLog.Info(LandedTag, string.Format(CultureInfo.InvariantCulture,
                    "RaceRivalLane scene calls OK: flights={0}", flights));
            }
            finally
            {
                Directory.Delete(scratch, true);
            }
        }

        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "A rival's flight flies as a ghost beside the player's own: a rival lane of its own over a rival made from what this save shares, at a moment inside one of that rival's flights, opens the flight and has its ghost in its own engine; the ghost has no working collider, is no vessel, is unknown to the player's own engine, and is gone with the lane")]
        public IEnumerator RivalFlightPlaysAsGhost()
        {
            string scratch = Path.Combine(Path.GetTempPath(), "parsek-rival-ghost-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            ParsekFlightRivalLane lane = null;
            RaceRuntime race = null;
            try
            {
                var folder = new RaceFolder(scratch);
                if (!MakeRivalCache(scratch, folder, out string playerId, out _, out string why))
                {
                    InGameAssert.Skip(NeedsSharedMission + why);
                    yield break;
                }
                var link = new RaceLink(1, RaceIds.NewRaceId(), RaceIds.NewPlayerId(), 0, "", "", "", "", false, "SANDBOX", "", new string[0]);
                race = RaceSession.Open(link, folder).Runtime;
                ParsekFlight host = ParsekFlight.Instance;
                int vessels = VesselsWithoutGhosts();
                int committed = RecordingStore.CommittedRecordings.Count;

                // Far before any flight: the lane is built and nothing is opened.
                ParsekFlightRivalLane.Drive(ref lane, host, race, -1e9, null);
                InGameAssert.IsFalse(lane.IsStopped, "The lane must be built");
                int slot = 0;
                while (slot < lane.Flights.Count && (!lane.Flights[slot].Playable || lane.Flights[slot].Header.IsDebris))
                    slot++;
                if (slot == lane.Flights.Count)
                {
                    InGameAssert.Skip("Needs a shared flight, not debris, that this install can play");
                    yield break;
                }
                RivalFlight flight = lane.Flights[slot];
                InGameAssert.IsFalse(flight.HasPayload, "Nothing is opened before its time");
                double ut = 0.5 * (flight.StartUT + flight.FlightEndUT);

                GhostPlaybackState state = null;
                for (int frame = 0; frame < 300 && state?.ghost == null; frame++)
                {
                    ParsekFlightRivalLane.Drive(ref lane, host, race, ut, null);
                    InGameAssert.IsFalse(lane.IsStopped, "The lane must not stop");
                    if (lane.VerdictOf(slot) == RivalLaneVerdict.NotDrawn)
                        ut += 0.1 * (flight.FlightEndUT - ut);
                    lane.Engine.TryGetGhostState(slot, out state);
                    yield return null;
                    lane.ReapplyAtLateUpdate();
                }
                InGameAssert.IsTrue(flight.HasPayload, "The flight is opened, verdict " + lane.VerdictOf(slot) + " " + flight.UnplayableReason);
                InGameAssert.IsNotNull(state, "The rival's engine has a ghost for it, verdict " + lane.VerdictOf(slot));
                InGameAssert.AreEqual(vessels, VesselsWithoutGhosts(), "No vessel but a ghost map vessel comes or goes");
                InGameAssert.AreEqual(committed, RecordingStore.CommittedRecordings.Count, "Nothing joins the own recordings");
                // A ghost too far away to be seen has no mesh.
                UnityEngine.GameObject ghost = state.ghost;
                bool mesh = ghost != null;
                if (mesh)
                {
                    foreach (UnityEngine.Collider collider in ghost.GetComponentsInChildren<UnityEngine.Collider>(true))
                        InGameAssert.IsFalse(collider.enabled, "No collider of a rival's ghost works, got " + collider.name);
                    InGameAssert.IsNull(ghost.GetComponentInChildren<Vessel>(true), "The ghost is no vessel");
                    InGameAssert.IsFalse(host.Engine.OwnsGhostGameObject(ghost), "The own engine does not know the ghost");
                }
                yield return CheckRivalLabel(lane, slot, ut, host, race, state);

                lane.Dispose();
                lane = null;
                InGameAssert.IsNull(race.Rivals, "The race gives its store back");
                yield return null;
                InGameAssert.IsTrue(ghost == null, "The ghost is gone with the lane");

                ParsekLog.Info(LandedTag, string.Format(CultureInfo.InvariantCulture,
                    "RaceRivalLane flight plays OK: player={0} rec={1} body={2} mesh={3}", playerId,
                    flight.Header.RecordingId, state.lastInterpolatedBodyName, mesh));
            }
            finally
            {
                lane?.Dispose();
                Directory.Delete(scratch, true);
            }
        }

        /// <summary>
        /// The lane under test is not the scene's, so its labels are drawn from an own <c>OnGUI</c>, with
        /// the camera turned at the ghost. A ghost past stock's label range or without a mesh has none.
        /// </summary>
        private static IEnumerator CheckRivalLabel(ParsekFlightRivalLane lane, int slot, double ut, ParsekFlight host,
            RaceRuntime race, GhostPlaybackState state)
        {
            float range = VesselLabels.Instance.ShipLabel.maxDrawDistance;
            bool labels = GameSettings.FLT_VESSEL_LABELS;
            FlightCamera camera = FlightCamera.fetch;
            float pitch = camera.camPitch, heading = camera.camHdg;
            var gui = new UnityEngine.GameObject("ParsekRivalLabelTest").AddComponent<RivalLabelGui>();
            float distance = -1f;
            try
            {
                gui.Lane = lane;
                foreach (bool on in new[] { true, false })
                {
                    GameSettings.FLT_VESSEL_LABELS = on;
                    int most = 0;
                    for (int frame = 0; frame < 24; frame++)
                    {
                        // Once around, tilted at the ghost's height over the horizon: it may stand anywhere.
                        camera.camHdg = heading + frame * (UnityEngine.Mathf.PI / 12f);
                        UnityEngine.Vector3 toGhost = state.ghost == null ? UnityEngine.Vector3.zero
                            : state.ghost.transform.position - FlightGlobals.ActiveVessel.transform.position;
                        camera.camPitch = -UnityEngine.Mathf.Asin(UnityEngine.Vector3.Dot(toGhost.normalized, FlightGlobals.upAxis));
                        ParsekFlightRivalLane.Drive(ref lane, host, race, ut, null);
                        yield return new UnityEngine.WaitForEndOfFrame();
                        most = Math.Max(most, lane.LabelsShown);
                    }
                    if (state.ghost != null)
                        distance = UnityEngine.Vector3.Distance(state.ghost.transform.position, FlightGlobals.ActiveVessel.transform.position);
                    bool expected = on && state.ghost != null && state.ghost.activeInHierarchy && distance <= range;
                    InGameAssert.IsTrue(expected ? most > 0 : on || most == 0, string.Format(CultureInfo.InvariantCulture,
                        "Labels on={0} distance={1:F0} range={2:F0}: drew {3}", on, distance, range, most));
                    ParsekLog.Info(LandedTag, string.Format(CultureInfo.InvariantCulture,
                        "RaceRivalLane label: on={0} slot={1} drawn={2} distance={3:F0} range={4:F0}", on, slot, most, distance, range));
                }
            }
            finally
            {
                GameSettings.FLT_VESSEL_LABELS = labels;
                camera.camPitch = pitch;
                camera.camHdg = heading;
                UnityEngine.Object.Destroy(gui.gameObject);
            }
        }

        private sealed class RivalLabelGui : UnityEngine.MonoBehaviour
        {
            internal ParsekFlightRivalLane Lane;

            private void OnGUI()
            {
                Lane.DrawLabels();
            }
        }

        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "A rival's flight is opened when its time nears, over some frames: long before every flight and just outside the lead the rival lane opens nothing, inside the lead it opens the flight before its start, in several frames and never two flights in one")]
        public IEnumerator LazyOpenAtWindow()
        {
            string scratch = Path.Combine(Path.GetTempPath(), "parsek-rival-open-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            ParsekFlightRivalLane lane = null;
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
                // The flight that starts first: before it there is no other to open.
                RivalFlight first = null;
                foreach (RivalFlight flight in lane.Flights)
                    if (flight.Playable && (first == null || flight.StartUT < first.StartUT))
                        first = flight;
                if (first == null)
                {
                    InGameAssert.Skip("Needs a shared flight that this install can play");
                    yield break;
                }
                double lead = RivalLaneFrame.OpenLeadSeconds(TimeWarp.CurrentRate);
                for (int frame = 0; frame < 40; frame++)
                {
                    ParsekFlightRivalLane.Drive(ref lane, host, race, frame < 20 ? -1e9 : first.StartUT - lead - 1.0, null);
                    InGameAssert.AreEqual(0, OpenFlights(lane), "Nothing is opened before its time");
                    yield return null;
                }

                int frames = 0;
                int open = 0;
                while (first.Playable && !first.HasPayload && frames < 600)
                {
                    ParsekFlightRivalLane.Drive(ref lane, host, race, first.StartUT - 0.5 * lead, null);
                    InGameAssert.IsFalse(lane.IsStopped, "The lane must not stop");
                    int now = OpenFlights(lane);
                    InGameAssert.IsTrue(now - open <= 1, "One flight a frame, got " + (now - open));
                    open = now;
                    frames++;
                    yield return null;
                }
                InGameAssert.IsTrue(first.HasPayload, "The flight is open before it starts, frames=" + frames + " " + first.UnplayableReason);
                InGameAssert.IsTrue(frames > 5, "Its opening is spread over frames, got " + frames);

                ParsekLog.Info(LandedTag, string.Format(CultureInfo.InvariantCulture,
                    "RaceRivalLane lazy open OK: player={0} rec={1} lead={2:F0} frames={3} open={4} of {5}", playerId,
                    first.Header.RecordingId, lead, frames, open, lane.Flights.Count));
            }
            finally
            {
                lane?.Dispose();
                Directory.Delete(scratch, true);
            }
        }

        private static int VesselsWithoutGhosts()
        {
            int count = 0;
            foreach (Vessel vessel in FlightGlobals.Vessels)
                count += GhostMapVessels.IsGhostMapVessel(vessel.persistentId) ? 0 : 1;
            return count;
        }

        private static int OpenFlights(ParsekFlightRivalLane lane)
        {
            int open = 0;
            foreach (RivalFlight flight in lane.Flights)
                open += flight.HasPayload ? 1 : 0;
            return open;
        }

        private const string NeedsSharedMission =
            "Needs a committed mission that can be shared (a flown and merged flight, saved since, and no open Re-Fly); the share said: ";

        /// <summary>What this save shares, laid out in <paramref name="scratch"/> as a rival's cache with its index.</summary>
        private static bool MakeRivalCache(string scratch, IRaceFolder folder, out string playerId, out string shortId, out string why)
        {
            bool made = MakeRivalCaches(scratch, folder, 1, out List<string> playerIds, out List<string> shortIds, out why);
            playerId = playerIds[0];
            shortId = shortIds[0];
            return made;
        }

        /// <summary>The same for some rivals, each with everything this save shares and with the next look.</summary>
        private static bool MakeRivalCaches(string scratch, IRaceFolder folder, int count, out List<string> playerIds,
            out List<string> shortIds, out string why)
        {
            playerIds = new List<string>();
            shortIds = new List<string>();
            why = null;
            Directory.CreateDirectory(Path.Combine(scratch, "rivals"));
            string index = RivalCache.KeyIndexVersion + " = " + RivalCache.IndexVersion.ToString(CultureInfo.InvariantCulture) + "\n";
            for (int i = 0; i < count; i++)
            {
                string playerId = RaceIds.NewPlayerId();
                string shortId = RaceIds.ShortId(playerId, shortIds);
                playerIds.Add(playerId);
                shortIds.Add(shortId);
                if (!ShareInto(folder, playerId, i % RaceLookTable.LookCount, out why))
                    return false;
                Directory.Move(Path.Combine(scratch, "own"), Path.Combine(scratch, "rivals", shortId));
                index += RivalCache.NodeRival + "\n{\n" + RaceLinkCodec.KeyPlayerId + " = " + playerId + "\n"
                    + RivalCache.KeyFolder + " = " + shortId + "\n}\n";
            }
            WriteText(folder, RacePaths.RivalIndex, index);
            return true;
        }

        private static void WriteText(IRaceFolder folder, string path, string text)
        {
            InGameAssert.IsTrue(folder.Replace(path, System.Text.Encoding.UTF8.GetBytes(text), out string reason),
                path + " must be written, got " + reason);
        }

        private static void Release(List<FileStream> locks)
        {
            locks.ForEach(l => l.Dispose());
            locks.Clear();
        }

        /// <summary>The real export of the loaded save, in one go, into another folder than the save's.</summary>
        private static bool ShareInto(IRaceFolder folder, string playerId, int look, out string why)
        {
            var memory = new SyncMemory();
            var source = new RaceExportSource(memory.Files, ParsekRaceBoot.GravParameterOf, ParsekRaceBoot.FlownTree, ParsekRaceBoot.HasOwnVessel);
            var ports = new SyncPorts { Local = folder, Clock = new RaceClock(), Own = source };
            var inputs = new SyncInputs
            {
                PlayerId = playerId, RaceFormat = RaceFormat.Current, Memory = memory, Mirror = OwnMirror.Scan(folder, playerId),
                Look = new StandingLook { DisplayName = "Rival", Look = look },
            };
            SyncResult result = RaceSync.Run(ports, inputs);
            if (result.Outcome == SyncOutcome.Deriving)
            {
                Func<bool> derive = source.Derive(result.PublicState, file => RaceSync.KeepPayload(folder, memory.Files, file));
                while (derive()) { }
                result = RaceSync.Run(ports, inputs);
            }
            why = result.Outcome + " " + result.Reason;
            return result.Outcome == SyncOutcome.Exported && inputs.Mirror.Latest.Recordings.Count > 0;
        }
    }
}
