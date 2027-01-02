using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// S14-G1: a saved ship with parts this install lacks never reaches stock's load (whose answer
    /// is the "Vessel Loading Error" window and the whole crew marked missing). It stays away, with
    /// no attempt counted, nothing abandoned and no live vessel touched, in all three scenes; the
    /// player is told once per ship and game start.
    /// </summary>
    [Collection("Sequential")]
    public class MissingPartsSpawnHoldTests : IDisposable
    {
        private const string KnownPart = "mk1pod.v2";
        private const string LostPart = "modHabRing";
        private const uint ShipPid = 4242u;

        private readonly List<string> logLines = new List<string>();
        private readonly List<string> messages = new List<string>();
        private readonly List<string> spawnBodies = new List<string>();
        private bool modInstalled;

        public MissingPartsSpawnHoldTests()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            GhostMapPresence.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ChainTipStaleVessel.ResetForTesting();
            VesselSpawner.ResetMissingPartsAnnouncedForTesting();
            VesselSpawner.SetMaterializedSourceVesselExistsOverrideForTesting(pid => false);
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => false);
            ParsekScenario.SetInstanceForTesting(null);
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => messages.Add(text);
            RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting =
                name => name == KnownPart || modInstalled;

            // Each scene's spawn body, so a test sees whether the site went on to spawn.
            ParsekKSC.KscEndSpawnBodyOverrideForTesting = (rec, index, replacement) => Attempt(rec, "SPACECENTER");
            ParsekFlight.LeafSpawnOverrideForTesting = (rec, index, identity, duplicate) => Attempt(rec, "FLIGHT");
            GhostMapPresence.TrackingStationSpawnOverrideForTesting = (rec, index, identity) => Attempt(rec, "TRACKSTATION");
        }

        public void Dispose()
        {
            RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = null;
            ParsekKSC.KscEndSpawnBodyOverrideForTesting = null;
            ParsekFlight.LeafSpawnOverrideForTesting = null;
            GhostMapPresence.ResetForTesting();
            VesselSpawner.ResetMissingPartsAnnouncedForTesting();
            SettledSceneNotices.Clear();
            VesselSpawner.ResetMaterializedSourceVesselExistsOverrideForTesting();
            ChainTipStaleVessel.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.SuppressLogging = true;
        }

        // Stands in for what stock's failed load leaves behind: an attempt used up.
        private void Attempt(Recording rec, string scene)
        {
            spawnBodies.Add(scene);
            rec.SpawnAttempts++;
        }

        private static ConfigNode Ship(string name, params string[] parts)
        {
            var node = new ConfigNode("VESSEL");
            node.AddValue("name", name);
            node.AddValue("sit", "ORBITING");
            node.AddValue("type", "Ship");
            // What the snapshot validation asks for before a spawn.
            node.AddValue("lat", "0");
            node.AddValue("lon", "0");
            node.AddValue("alt", "100000");
            node.AddValue("nrm", "0,1,0");
            node.AddValue("rot", "0,0,0,1");
            node.AddValue("CoM", "0,0,0");
            ConfigNode orbit = node.AddNode("ORBIT");
            foreach (string key in new[] { "ECC", "INC", "LPE", "LAN", "MNA", "EPH" })
                orbit.AddValue(key, "0");
            orbit.AddValue("SMA", "700000");
            orbit.AddValue("REF", "1");
            foreach (string part in parts)
                node.AddNode("PART").AddValue("name", part);
            return node;
        }

        private static Recording Commit(string id, params string[] parts)
        {
            var rec = new Recording
            {
                RecordingId = id,
                TreeId = "tree-" + id,
                VesselName = "Duna Hauler",
                VesselPersistentId = ShipPid,
                RecordedVesselGuid = "9a7e11002b3c4d5e8f90a1b2c3d4e5f6",
                ExplicitStartUT = 1000,
                ExplicitEndUT = 1700,
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 700000,
                VesselSnapshot = Ship("Duna Hauler", parts),
                PlaybackEnabled = true,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 1000, bodyName = "Kerbin", altitude = 100000 },
                    new TrajectoryPoint { ut = 1700, bodyName = "Kerbin", altitude = 100000 }
                }
            };
            var tree = new RecordingTree { Id = rec.TreeId, TreeName = "Duna Hauler", RootRecordingId = id };
            tree.AddOrReplaceRecording(rec);
            RecordingStore.AddCommittedTreeForTesting(tree);
            return rec;
        }

        private static void RunFlightEndSpawn(Recording rec)
        {
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            MethodInfo spawn = typeof(ParsekFlightSpawnHost).GetMethod(
                "SpawnVesselOrChainTip", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(spawn);
            spawn.Invoke(host.SpawnHost, new object[] { rec, 0 });
        }

        private static void RunTrackingStationEndSpawn(Recording rec)
        {
            GhostMapPresence.TryRunTrackingStationSpawnHandoffForIndex(
                new List<Recording> { rec }, 0, rec.EndUT + 10);
        }

        private void AssertHeldEverywhere(Recording rec)
        {
            Assert.True(spawnBodies.Count == 0,
                "A ship with a missing part must not reach the spawn. Reached in: "
                + string.Join(", ", spawnBodies.ToArray()));
            Assert.Equal(0, rec.SpawnAttempts);
            Assert.False(rec.SpawnAbandoned);
            Assert.False(rec.VesselSpawned);
            Assert.Equal(0u, rec.SpawnedVesselPersistentId);
        }

        [Fact]
        public void MissingPart_ShipStaysAwayInEveryScene_AndComesBackWithTheMod()
        {
            Recording rec = Commit("lost-part", KnownPart, LostPart);

            ParsekKSC.RunKscEndSpawn(rec, 0);
            RunTrackingStationEndSpawn(rec);
            RunFlightEndSpawn(rec);
            ParsekKSC.RunKscEndSpawn(rec, 0);

            AssertHeldEverywhere(rec);
            Assert.Contains(logLines, l => l.Contains("[Spawner]")
                && l.Contains("End spawn held for missing parts (SPACECENTER) #0")
                && l.Contains("rec=lost-part") && l.Contains("missing=1 [" + LostPart + "]")
                && l.Contains("attempts=0") && l.Contains("playerTold=now"));

            // The mod is back (after a restart): the same ship goes to the ordinary spawn.
            modInstalled = true;
            ParsekKSC.RunKscEndSpawn(rec, 0);
            Assert.Equal(new List<string> { "SPACECENTER" }, spawnBodies);
        }

        [Fact]
        public void MissingPart_PlayerIsToldOncePerShip()
        {
            Recording first = Commit("told-once-a", KnownPart, LostPart);
            Recording second = Commit("told-once-b", LostPart);

            ParsekKSC.RunKscEndSpawn(first, 0);
            RunTrackingStationEndSpawn(first);
            ParsekKSC.RunKscEndSpawn(first, 0);
            Assert.Equal(
                new List<string> { "\"Duna Hauler\" stays away until its missing parts are installed: " + LostPart },
                messages);

            ParsekKSC.RunKscEndSpawn(second, 1);
            Assert.Equal(2, messages.Count);
        }

        [Fact]
        public void MissingPart_ChainTipLeavesThePreClaimVesselAlone()
        {
            // The ship the tip would replace is live in its earlier form. Nothing may remove it,
            // and the tip may not settle on it: it would then never appear once the mod is back.
            Recording rec = Commit("tip-lost-part", KnownPart, LostPart);
            VesselSpawner.SetMaterializedSourceVesselExistsOverrideForTesting(pid => pid == ShipPid);
            VesselSpawner.SetMaterializedSourceVesselGuidOverrideForTesting(pid => rec.RecordedVesselGuid);
            ParsekKSC.KscEndSpawnBodyOverrideForTesting = null;

            ParsekKSC.RunKscEndSpawn(rec, 0);

            Assert.False(rec.VesselSpawned, "the tip settled on the pre-claim vessel");
            Assert.Equal(0u, rec.SpawnedVesselPersistentId);
        }

        [Fact]
        public void AllPartsInstalled_NothingIsHeld()
        {
            Recording rec = Commit("whole", KnownPart);

            ParsekKSC.RunKscEndSpawn(rec, 0);

            Assert.Equal(new List<string> { "SPACECENTER" }, spawnBodies);
            Assert.Empty(messages);
        }

        [Fact]
        public void PartListNotReadable_NothingIsHeld()
        {
            // No override and no game: the installed parts cannot be asked, so no ship is called broken.
            RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = null;
            Recording rec = Commit("unknown-list", KnownPart, LostPart);

            Assert.False(VesselSpawner.TryHoldEndSpawnForMissingParts(rec, 0, "SPACECENTER"));
            Assert.Empty(messages);
        }

        [Fact]
        public void RespawnVessel_RefusesBeforeTheCrewRescueAndStock()
        {
            uint pid = VesselSpawner.RespawnVessel(Ship("Rescue Pod", KnownPart, LostPart));

            Assert.Equal(0u, pid);
            Assert.Contains(logLines, l => l.Contains("RespawnVessel: refused before stock's load")
                && l.Contains("vessel=\"Rescue Pod\"") && l.Contains("[" + LostPart + "]"));
            // The first line after the guard, printed before the crew rescue.
            Assert.DoesNotContain(logLines, l => l.Contains("RespawnVessel: excludeCrew="));

            // With every part installed the same call goes on (and fails later: no game here).
            modInstalled = true;
            VesselSpawner.RespawnVessel(Ship("Rescue Pod", KnownPart, LostPart));
            Assert.Contains(logLines, l => l.Contains("RespawnVessel: excludeCrew="));
        }

        [Fact]
        public void SpawnAtPosition_RefusesBeforeStock()
        {
            uint pid = VesselSpawner.SpawnAtPosition(
                Ship("Duna Hauler", KnownPart, LostPart), null, 0, 0, 0, Vector3d.zero, 0);

            Assert.Equal(0u, pid);
            Assert.Contains(logLines, l => l.Contains("SpawnAtPosition: refused before stock's load"));
            Assert.DoesNotContain(logLines, l => l.Contains("[ERROR]"));
        }

        [Fact]
        public void RealSpawnControl_DoesNotOfferAShipThatCannotCome()
        {
            Recording rec = Commit("nearby", KnownPart, LostPart);

            Assert.False(GhostPlaybackLogic.IsNearbySpawnCandidateEligible(rec, 1200, null));
            modInstalled = true;
            Assert.True(GhostPlaybackLogic.IsNearbySpawnCandidateEligible(rec, 1200, null));
        }

        // The Space Center and the Tracking Station ask in their first frame, when stock still drops
        // every message: the line must wait, not be used up.
        [Fact]
        public void Message_WhileTheSceneLoads_WaitsForTheSettledScene()
        {
            Recording rec = Commit("loading", KnownPart, LostPart);

            using (SettledSceneNotices.SceneChangeFollows())
                Assert.True(VesselSpawner.TryHoldEndSpawnForMissingParts(rec, 0, "SPACECENTER"));

            Assert.Empty(messages);
            Assert.Equal("\"Duna Hauler\" stays away until its missing parts are installed: " + LostPart,
                Assert.Single(SettledSceneNotices.TakePending()).Text);
        }

        [Fact]
        public void Message_NamesThreePartsAndCountsTheRest()
        {
            Assert.Equal(
                "\"Duna Hauler\" stays away until its missing parts are installed: a, b, c and 2 more",
                VesselSpawner.FormatMissingPartsMessage("Duna Hauler", new[] { "a", "b", "c", "d", "e" }));
            Assert.Equal(
                "A saved ship stays away until its missing parts are installed: a",
                VesselSpawner.FormatMissingPartsMessage(null, new[] { "a" }));
        }

        [Fact]
        public void EveryCallerOfTheSharedEndSpawnIsHeldFirst()
        {
            // The shared end spawn counts a failed attempt, so no production site may call it for
            // a ship that has not passed the hold.
            const string call = "VesselSpawner.SpawnOrRecoverIfTooClose(";
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek"));
            var calls = new Dictionary<string, int>
            {
                { Path.Combine("Controllers", "ParsekFlightSpawnHost.cs"), 3 },
                { Path.Combine("Ghost", "GhostMapPresence.TrackingStationLifecycle.cs"), 2 }
            };
            foreach (KeyValuePair<string, int> file in calls)
            {
                string[] pieces = SourceScanText.ReadCode(Path.Combine(root, file.Key))
                    .Split(new[] { call }, StringSplitOptions.None);
                Assert.Equal(file.Value, pieces.Length - 1);
                // The question for a chain tip's place and its spawn stand in one method, behind one hold.
                bool AfterTheQuestion(int i) => i > 0 && pieces[i - 1].Contains("askPlace: () =>")
                    && !pieces[i].Contains("\n        private ") && !pieces[i].Contains("\n        internal ");
                for (int i = 0; i < pieces.Length - 1; i++)
                    Assert.True(pieces[i].Contains("VesselSpawner.TryHoldEndSpawnForMissingParts(") || AfterTheQuestion(i),
                        file.Key + ": end spawn call " + (i + 1) + " has no missing-parts hold before it");
            }
        }
    }
}
