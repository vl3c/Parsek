using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Parsek.Patches;
using Xunit;
using DrawIcons = OrbitRendererBase.DrawIcons;
using Kind = Parsek.Patches.GhostMapStockCost.OrbitNodeKind;

namespace Parsek.Tests
{
    /// <summary>
    /// A ghost's orbit in the map view and the Tracking Station shows the vessel icon alone, as
    /// stock draws a vessel nobody selected: no Ap / Pe and no AN / DN markers (owner request
    /// 2026-12-17). Pins the icon set and that no production file hands a ghost renderer more.
    /// </summary>
    public class GhostConicDrawIconsTests
    {
        [Fact]
        public void GhostConicDrawIcons_IsTheVesselIconAlone()
        {
            Assert.Equal(DrawIcons.OBJ, GhostMapPresence.GhostConicDrawIcons);
        }

        [Fact]
        public void GhostConicDrawIcons_HidesApPeAndAscDescNodes()
        {
            // The hidden-node skip reads the same thresholds stock's node callbacks do
            // (Ap / Pe need OBJ_PE_AP, AN / DN need ALL), so with the ghost icon set every
            // orbit node of a ghost stays hidden and is skipped.
            foreach (Kind kind in new[] { Kind.ApPe, Kind.AscDesc })
            {
                Assert.True(GhostMapStockCost.CanSkipHiddenOrbitNode(
                    kind,
                    mapEnabled: true,
                    drawNodes: true,
                    drawIcons: GhostMapPresence.GhostConicDrawIcons,
                    landedOrSplashed: false,
                    nodeActive: false,
                    nodeLastVisible: false,
                    hover: false,
                    pinned: false));
            }
        }

        [Fact]
        public void NoProductionFile_GivesARendererTheOrbitNodeIconSets()
        {
            string root = Path.Combine(OptimizerRepeatPassSweepTests.RepoRoot(), "Source", "Parsek");
            // An assignment of ALL or OBJ_PE_AP to a renderer or to a line decision's icon set.
            var write = new Regex(
                @"(drawIcons|Icons)\s*=\s*OrbitRendererBase\.DrawIcons\.(ALL|OBJ_PE_AP)\b");
            var hits = new List<string>();
            foreach (string path in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                if (!SourceScanText.HoldsAny(SourceTextCache.ReadAllText(path), "OrbitRendererBase.DrawIcons.")) continue;
                string[] lines = SourceTextCache.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    int comment = line.IndexOf("//", System.StringComparison.Ordinal);
                    string code = comment >= 0 ? line.Substring(0, comment) : line;
                    if (write.IsMatch(code))
                        hits.Add(path.Substring(root.Length + 1) + ":" + (i + 1) + ": " + line.Trim());
                }
            }
            Assert.True(hits.Count == 0,
                "a ghost orbit must show the vessel icon alone (GhostMapPresence.GhostConicDrawIcons): "
                + string.Join("; ", hits));
        }
    }
}
