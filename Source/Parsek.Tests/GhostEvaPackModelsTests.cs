using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The packs a kerbal's ghost wears (todo PART-ACTION: EVA ghosts have no backpack, jetpack or
    /// parachute pack): the transcription of stock <c>KerbalEVA.UpdatePackModels</c> and the read
    /// of the snapshot inventory it runs on.
    /// </summary>
    public class GhostEvaPackModelsTests
    {
        [Theory]
        // An empty inventory shows nothing at all.
        [InlineData("", true, "None")]
        // One item: its own standalone look; any other single item is the standalone backpack.
        [InlineData("evaJetpack", true, "Jetpack")]
        [InlineData("evaChute", true, "ChuteSt")]
        [InlineData("evaChute", false, "BackpackSt")]
        [InlineData("evaRepairKit", true, "BackpackSt")]
        // The default loadout, with and without the parachute skill, in either slot order.
        [InlineData("evaChute,evaJetpack", true, "Jetpack, ChuteJetpack")]
        [InlineData("evaJetpack,evaChute", true, "Jetpack, ChuteJetpack")]
        [InlineData("evaChute,evaJetpack", false, "Jetpack, Backpack")]
        // Jetpack plus cargo; chute plus cargo; cargo alone.
        [InlineData("evaJetpack,evaRepairKit", true, "Jetpack, Backpack")]
        [InlineData("evaChute,evaRepairKit", true, "StorageSlim, ChuteContainer")]
        [InlineData("evaChute,evaRepairKit", false, "Storage")]
        [InlineData("evaRepairKit,evaScienceKit", true, "Storage")]
        // Two jetpacks fill two slots, so the single-item branch is not taken.
        [InlineData("evaJetpack,evaJetpack", true, "Jetpack, Backpack")]
        public void ResolveEvaPackModels_FollowsStock(string stored, bool canUseChute, string expected)
        {
            string[] names = stored.Length == 0 ? new string[0] : stored.Split(',');
            Assert.Equal(expected, GhostVisualBuilder.ResolveEvaPackModels(names, canUseChute).ToString());
        }

        [Fact]
        public void ReadEvaStoredPartNames_NoInventoryModule_IsNull()
        {
            var part = new ConfigNode("PART");
            part.AddNode("MODULE").AddValue("name", "KerbalEVA");
            Assert.Null(GhostVisualBuilder.ReadEvaStoredPartNames(part));
            Assert.Null(GhostVisualBuilder.ReadEvaStoredPartNames(null));
        }

        [Fact]
        public void ReadEvaStoredPartNames_EmptyInventory_IsEmpty()
        {
            var part = new ConfigNode("PART");
            ConfigNode module = part.AddNode("MODULE");
            module.AddValue("name", "ModuleInventoryPart");
            Assert.Empty(GhostVisualBuilder.ReadEvaStoredPartNames(part));
            module.AddNode("STOREDPARTS");
            Assert.Empty(GhostVisualBuilder.ReadEvaStoredPartNames(part));
        }

        /// <summary>A recorded kerbal's own ghost sidecar already holds what the packs need.</summary>
        [Theory]
        [InlineData("duna-one-recorded", "f9caa140787248f3b67d48dfcf494c7b", "kerbalEVAfemale")]
        [InlineData("duna-park-recorded", "2f724cbd0030407f884e125e89f0add0", "kerbalEVA")]
        public void CommittedEvaRecording_WearsJetpackAndChute(string fixture, string recordingId, string partName)
        {
            string dir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture, "Parsek", "Recordings");
            var rec = new Recording { RecordingId = recordingId };
            FixtureCorpus.LoadSnapshotSidecars(rec,
                Path.Combine(dir, recordingId + "_vessel.craft"), Path.Combine(dir, recordingId + "_ghost.craft"));

            ConfigNode part = rec.GhostVisualSnapshot.GetNode("PART");
            Assert.Equal(partName, part.GetValue("name"));
            List<string> stored = GhostVisualBuilder.ReadEvaStoredPartNames(part);
            Assert.Equal(new[] { "evaChute", "evaJetpack" }, stored.ToArray());
            Assert.Equal(EvaPackModels.Jetpack | EvaPackModels.ChuteJetpack,
                GhostVisualBuilder.ResolveEvaPackModels(stored, true));
        }

        /// <summary>
        /// The packs are cloned before the flags (stock looks a flag quad up under "model", where
        /// the packs hang, then on the body) and before the parachute, whose canopy joins the same "model" node.
        /// </summary>
        [Fact]
        public void PartBuild_ClonesThePacksBeforeFlagsAndParachute()
        {
            string source = SourceTextCache.ReadAllText(Path.Combine(FixtureCorpus.RepoRoot(),
                "Source", "Parsek", "Ghost", "GhostVisualBuilder.cs"));
            int packs = source.IndexOf("AddEvaPackModels(prefab, partNode", StringComparison.Ordinal);
            int flags = source.IndexOf("ApplyFlagDecals(partConfig, partNode, prefab.transform.Find(\"model\"), modelRoot", StringComparison.Ordinal);
            int chute = source.IndexOf("TryBuildParachuteInfo(prefab, partName, persistentId", StringComparison.Ordinal);
            Assert.True(packs > 0 && packs < flags && flags < chute,
                $"packs={packs} flags={flags} chute={chute}");
        }
    }
}
