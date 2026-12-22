using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A name the player types is refused when it holds "//": stock's ConfigNode reader starts a
    /// comment there, so "Mun // 1", "Mun // 1 / Debris" and "Mun // 1 / Crew" would all come
    /// back as "Mun" on the next load (todo FOLDER-NAME-DOUBLE-SLASH). Accepted names survive
    /// the trip through a save file.
    /// </summary>
    [Collection("Sequential")]
    public class ConfigNodeNameDoubleSlashTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly bool priorMissionSuppress;

        public ConfigNodeNameDoubleSlashTests()
        {
            priorMissionSuppress = MissionStore.SuppressLogging;
            MissionStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            MissionStore.SuppressLogging = priorMissionSuppress;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        [Theory]
        [InlineData("Mun // 1")]
        [InlineData("//Mun")]
        [InlineData("Mun//")]
        [InlineData("http://mun")]
        public void FolderName_WithDoubleSlash_IsRefused(string name)
        {
            Assert.True(RecordingGroupStore.IsInvalidGroupName(name));
        }

        // A name the rename accepts must survive a save file, with its derived subfolders.
        [Theory]
        [InlineData("Mun - 1")]
        [InlineData("Mun / 1")]
        [InlineData("Mun \\ 1")]
        [InlineData("Mun: 1 (a/b)")]
        public void AcceptedFolderNames_SurviveSaveAndLoad(string root)
        {
            Assert.False(RecordingGroupStore.IsInvalidGroupName(root));
            string[] names =
            {
                root,
                root + RecordingGroupStore.DebrisSubgroupSuffix,
                root + RecordingGroupStore.CrewSubgroupSuffix,
            };
            var folders = new List<GroupHierarchyStore.FolderRecord>();
            for (int i = 0; i < names.Length; i++)
                folders.Add(new GroupHierarchyStore.FolderRecord { Id = "f" + i, Name = names[i] });

            var file = new ConfigNode();
            file.AddNode(GroupHierarchyStore.BuildFoldersNode(folders, true));
            string path = Path.GetTempFileName();
            try
            {
                file.Save(path);
                ConfigNode loaded = ConfigNode.Load(path).GetNode("FOLDERS");
                string[] back = GroupHierarchyStore.ParseFoldersNode(loaded, out _).Select(f => f.Name).ToArray();
                Assert.Equal(names, back);
            }
            finally { File.Delete(path); }
        }

        // The cut this guards against, read through the real ConfigNode reader.
        [Fact]
        public void DoubleSlashName_IsCutBySaveAndLoad()
        {
            var file = new ConfigNode();
            file.AddValue("name", "Mun // 1");
            string path = Path.GetTempFileName();
            try
            {
                file.Save(path);
                Assert.Equal("Mun", ConfigNode.Load(path).GetValue("name").Trim());
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void MissionRename_WithDoubleSlash_IsRefused()
        {
            var mission = new Mission { TreeId = "tree_m", Name = "Mun Landing" };
            MissionStore.RenameMission(mission, "Mun // 1");
            Assert.Equal("Mun Landing", mission.Name);
            Assert.Contains(logLines, l => l.Contains("[Mission]") && l.Contains("refused") && l.Contains("//"));

            MissionStore.RenameMission(mission, "Mun / 1");
            Assert.Equal("Mun / 1", mission.Name);
        }

        [Fact]
        public void RouteRename_WithDoubleSlash_IsRefused()
        {
            Assert.False(LogisticsRenamePresentation.ComputeRouteRename("Fuel Run", "Fuel // Run", out _));
            Assert.True(LogisticsRenamePresentation.ComputeRouteRename("Fuel Run", "Fuel / Run", out string committed));
            Assert.Equal("Fuel / Run", committed);
        }

        // A Parsek rename is refused; a stock rename capture is not refused for it (stock's own
        // save cuts the live vessel's name the same way, so refusing would make them disagree).
        [Fact]
        public void VesselNameDecision_ParsekRenameWithDoubleSlash_IsRefused()
        {
            var rec = new Recording { RecordingId = "rec_v", VesselName = "Mun Lander" };

            Assert.False(VesselNameStore.TryRecordDecision(null, rec, "Mun // Lander",
                VesselNameSource.ParsekRename, 0.0, out _, out string parsekRefusal));
            Assert.Equal(VesselNameStore.RefusalConfigNodeComment, parsekRefusal);

            Assert.False(VesselNameStore.TryRecordDecision(null, rec, "Mun // Lander",
                VesselNameSource.StockDialog, 0.0, out _, out string stockRefusal));
            Assert.NotEqual(VesselNameStore.RefusalConfigNodeComment, stockRefusal);
        }
    }
}
