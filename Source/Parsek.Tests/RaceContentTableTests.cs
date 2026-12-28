using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Parsek.InGameTests;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The race content table end to end (multiplayer R1-19): the dump tool's text, the table
    /// <c>scripts/race/build_content_table.py</c> makes of it (its own test pins that half on the same
    /// files) and what an install's part reads as. The last cells hold for every table this build
    /// ships, none until the dumps are made.
    /// </summary>
    [Collection("Sequential")]
    public class RaceContentTableTests : IDisposable
    {
        public RaceContentTableTests()
        {
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static readonly string[] NoChange = new string[0];

        private static RaceContentTable Synthetic()
        {
            return Parse(File.ReadAllText(Path.Combine(SyntheticRaceContent.Folder, "synthetic", "table.cfg")));
        }

        private static RaceContentTable Parse(string text)
        {
            RaceContentTable table;
            string reason;
            Assert.True(RaceContentTable.TryParse(Encoding.UTF8.GetBytes(text), out table, out reason), reason);
            return table;
        }

        private static RacePartMatch Match(RaceContentTable table, SyntheticRaceContent.Part part)
        {
            return table.Parts[part.Name].Match(part.Values, part.Node, part.EntryCost, NoChange);
        }

        private static SyntheticRaceContent.Part Part(string source, string name)
        {
            return SyntheticRaceContent.Parts(source).Single(p => p.Name == name);
        }

        /// <summary>The part's values with another module text put in or taken out.</summary>
        private static RacePartMatch MatchChanged(string source, string name, Action<ConfigNode> change, string node = null)
        {
            SyntheticRaceContent.Part part = Part(source, name);
            change(part.Config);
            return Synthetic().Parts[name].Match(GameplayFingerprint.Read(part.Config, part.Cost), node, null, NoChange);
        }

        [Fact]
        public void TheDumpToolWritesTheCommittedDumps()
        {
            foreach (string source in SyntheticRaceContent.Sources)
            {
                string path = SyntheticRaceContent.DumpPath("synthetic", source);
                if (Environment.GetEnvironmentVariable("PARSEK_WRITE_RACE_CONTENT") == "1")
                    File.WriteAllText(path, SyntheticRaceContent.Dump(source));
                Assert.Equal(File.ReadAllText(path), SyntheticRaceContent.Dump(source));
            }
        }

        [Fact]
        public void EveryPartOfEveryInstallIsKnown()
        {
            RaceContentTable table = Synthetic();
            foreach (string source in SyntheticRaceContent.Sources)
            {
                foreach (SyntheticRaceContent.Part part in SyntheticRaceContent.Parts(source).Where(p => p.Name != "mumech.box"))
                {
                    RacePartMatch match = Match(table, part);
                    Assert.True(match.Changes.Count == 0 && match.ChangedVariants.Count == 0, source + " " + part.Name);
                    Assert.Contains(source, match.Sources);
                    Assert.Empty(match.ExtraModules);
                }
            }
            Assert.False(table.Parts.ContainsKey("mumech.box"));
        }

        [Fact]
        public void EachInstallsVersionIsTagged()
        {
            RaceContentTable table = Synthetic();
            Assert.Equal(new[] { "stock", "restock" }, Match(table, Part("restock", "miniFuelTank")).Sources);
            Assert.Equal(new[] { "restock-plus" }, Match(table, Part("restock-plus", "miniFuelTank")).Sources);
            Assert.Equal(new[] { "stock" }, Match(table, Part("stock", "InflatableAirlock")).Sources);
            Assert.Equal(new[] { "restock", "restock-plus" }, Match(table, Part("restock", "Clydesdale")).Sources);
            Assert.Equal(new[] { "restock-plus" }, Match(table, Part("restock-plus", "LaunchEscapeSystem")).Sources);
            Assert.Equal(new[] { "stock", "restock" }, Match(table, Part("stock", "liquidEngineT91")).Sources);
            Assert.Equal(new[] { "restock-plus" }, Match(table, Part("restock-plus", "liquidEngineT91")).Sources);
        }

        [Fact]
        public void AModuleOfAnotherKindIsNamedAndNoChange()
        {
            RacePartMatch match = MatchChanged("stock", "probeCore", p =>
            {
                p.AddNode(SyntheticRaceContent.Cfg("name = MechJebCore")).name = "MODULE";
                p.AddNode(SyntheticRaceContent.Cfg("name = ModuleGenerator; OUTPUT_RESOURCE { name = ElectricCharge; rate = 9 }")).name = "MODULE";
            });
            Assert.Empty(match.Changes);
            Assert.Equal(new[] { "ModKrpcHook", "MechJebCore", "ModuleGenerator" }, match.ExtraModules);
        }

        [Fact]
        public void OneMoreOfAKindThePartHasIsAChange()
        {
            RacePartMatch match = MatchChanged("stock", "probeCore",
                p => p.AddNode(SyntheticRaceContent.Cfg("name = ModuleReactionWheel; PitchTorque = 999")).name = "MODULE");
            Assert.Equal(new[] { "added:ModuleReactionWheel" }, match.Changes);
            // Equal to the one it has, or of a kind with no listed value: one more all the same.
            Assert.Equal(new[] { "added:ModuleGenerator" }, MatchChanged("stock", "rtg",
                p => p.AddNode(p.GetNode("MODULE").CreateCopy()).name = "MODULE").Changes);
            Assert.Equal(new[] { "added:ModuleCommand" }, MatchChanged("stock", "probeCore",
                p => p.AddNode(SyntheticRaceContent.Cfg("name = ModuleCommand")).name = "MODULE").Changes);
        }

        // ReStock's second gimbal is in ReStock's version. With another range the part is nobody's.
        [Fact]
        public void TheGimbalReStockAddsCountsAsReStockHasIt()
        {
            RacePartMatch match = MatchChanged("restock", "Clydesdale", p => { });
            Assert.Empty(match.Changes);
            Assert.Equal(new[] { "restock", "restock-plus" }, match.Sources);
            Assert.Single(MatchChanged("restock", "Clydesdale", p => p.GetNodes("MODULE")[2].SetValue("gimbalRange", "15")).Changes,
                c => c.EndsWith(":ModuleGimbal"));
        }

        [Fact]
        public void AModuleLessIsAChange()
        {
            RacePartMatch match = MatchChanged("stock", "probeCore", p => p.RemoveNode(p.GetNode("MODULE")));
            Assert.Equal(new[] { "missing:ModuleCommand" }, match.Changes);
        }

        [Fact]
        public void OtherValuesAreAChange()
        {
            Assert.Equal(new[] { "changed:ModuleEngines" }, MatchChanged("restock", "Clydesdale",
                p => p.GetNode("MODULE").SetValue("maxThrust", "9999")).Changes);
            Assert.Equal(new[] { "values" }, MatchChanged("stock", "rtg", p => p.SetValue("mass", "0.01")).Changes);
            Assert.Equal(new[] { "changed:ModuleEngines" }, MatchChanged("restock-plus", "liquidEngineT91",
                p => p.GetNode("MODULE").GetNodes("PROPELLANT")[1].SetValue("name", "MonoPropellant")).Changes);
            Assert.Equal(new[] { "changed:ModuleGimbal" }, MatchChanged("restock", "Clydesdale",
                p => p.GetNodes("MODULE")[1].SetValue("gimbalRange", "15")).Changes);
            Assert.Equal(new[] { "changed:ModuleEngines" }, MatchChanged("stock", "liquidEngineT91",
                p => p.GetNode("MODULE").GetNode("UPGRADES").GetNode("UPGRADE").SetValue("maxThrust", "900")).Changes);
            Assert.Equal(new[] { "changed:ModuleParachute", "changed:ModuleAblator" }, MatchChanged("stock", "chutePod", p =>
            {
                p.GetNodes("MODULE")[0].SetValue("fullyDeployedDrag", "5000");
                p.GetNodes("MODULE")[1].SetValue("lossConst", "0");
            }).Changes.OrderByDescending(c => c, StringComparer.Ordinal));
        }

        [Fact]
        public void AnotherResourceChangesThePartsThatHoldOrUseIt()
        {
            RaceContentTable table = Synthetic();
            Dictionary<string, string> here = SyntheticRaceContent.Resources();
            Assert.Empty(table.ChangedResources(here));
            // One more is a mod's own: no part of the table uses it.
            here["Karbonite"] = RaceContentTable.ResourceValues(1, 1, 1, "ALL_VESSEL", "PUMP");
            Assert.Empty(table.ChangedResources(here));

            here["LiquidFuel"] = RaceContentTable.ResourceValues(0.001f, 0.7f, 2000, "STAGE_STACK_FLOW", "PUMP");
            here.Remove("Ablator");
            HashSet<string> changed = table.ChangedResources(here);
            Assert.Equal(new[] { "Ablator", "LiquidFuel" }, changed.OrderBy(r => r, StringComparer.Ordinal));
            Func<string, IEnumerable<string>> changesOf = name =>
            {
                SyntheticRaceContent.Part part = Part("stock", name);
                return table.Parts[name].Match(part.Values, part.Node, part.EntryCost, changed).Changes;
            };
            Assert.Equal(new[] { "resource:LiquidFuel" }, changesOf("miniFuelTank"));
            Assert.Equal(new[] { "resource:LiquidFuel" }, changesOf("LaunchEscapeSystem"));
            Assert.Equal(new[] { "resource:Ablator" }, changesOf("chutePod"));
            Assert.Empty(changesOf("rtg"));
            Assert.Empty(changesOf("adapter"));
        }

        [Theory]
        [InlineData(0.005f, 0.7f, 2000f, "STAGE_STACK_FLOW", "PUMP")]
        [InlineData(0.004f, 0.8f, 2000f, "STAGE_STACK_FLOW", "PUMP")]
        [InlineData(0.004f, 0.7f, 2001f, "STAGE_STACK_FLOW", "PUMP")]
        [InlineData(0.004f, 0.7f, 2000f, "ALL_VESSEL", "PUMP")]
        [InlineData(0.004f, 0.7f, 2000f, "STAGE_STACK_FLOW", "NONE")]
        public void EachValueOfAResourceCounts(float density, float unitCost, float specificHeat, string flow, string transfer)
        {
            Dictionary<string, string> here = SyntheticRaceContent.Resources();
            here["LiquidFuel"] = RaceContentTable.ResourceValues(density, unitCost, specificHeat, flow, transfer);
            Assert.Equal(new[] { "LiquidFuel" }, Synthetic().ChangedResources(here));
        }

        // Only the renamed module plays an EFFECTS flame, so a visual mod may do this to an older engine.
        [Fact]
        public void AVisualModsEngineModuleIsTheSameEngine()
        {
            Assert.Empty(MatchChanged("stock", "LaunchEscapeSystem", p => p.GetNode("MODULE").SetValue("name", "ModuleEnginesFX")).Changes);
        }

        // Values of one version with modules of another are nobody's part.
        [Fact]
        public void AVersionIsTakenWhole()
        {
            RacePartMatch match = MatchChanged("restock-plus", "miniFuelTank", p => p.SetValue("mass", "0.025"));
            Assert.Equal(new[] { "values" }, match.Changes);
        }

        [Fact]
        public void ALooksModuleMayGo()
        {
            Assert.Empty(MatchChanged("stock", "Clydesdale", p => p.RemoveNode(p.GetNodes("MODULE")[2])).Changes);
            Assert.Equal(new[] { "missing:ModuleGimbal" },
                MatchChanged("stock", "Clydesdale", p => p.RemoveNode(p.GetNodes("MODULE")[1])).Changes);
        }

        [Fact]
        public void TheNodeAndTheEntryCostAreComparedWhenGiven()
        {
            RaceContentPart part = Synthetic().Parts["rtg"];
            GameplayValues values = Part("stock", "rtg").Values;
            Assert.Equal(new[] { "node" }, part.Match(values, "start", null, NoChange).Changes);
            Assert.Equal(new[] { "entry-cost" }, part.Match(values, "heavy", 1, NoChange).Changes);
            Assert.Empty(part.Match(values, null, null, NoChange).Changes);
        }

        [Fact]
        public void AVariantIsJudgedOnItsOwn()
        {
            RacePartMatch match = MatchChanged("restock-plus", "adapter", p =>
            {
                ConfigNode variants = p.GetNode("MODULE");
                variants.GetNodes("VARIANT")[2].SetValue("mass", "-0.09");
                variants.AddNode(SyntheticRaceContent.Cfg("name = Ghostly; mass = -0.1")).name = "VARIANT";
                variants.AddNode(SyntheticRaceContent.Cfg("name = Pink")).name = "VARIANT";
            });
            Assert.Empty(match.Changes);
            Assert.Equal(new[] { "Solid", "Ghostly" }, match.ChangedVariants);
            // Fewer shapes than the table lists: less choice, no change.
            Assert.Empty(MatchChanged("restock-plus", "adapter", p => p.GetNode("MODULE").RemoveNodes("VARIANT")).ChangedVariants);
        }

        // ReStock+ lists the variant Medium of five tubes twice. The table has it once.
        [Fact]
        public void AVariantListedTwiceIsTheTablesOne()
        {
            SyntheticRaceContent.Part part = Part("restock-plus", "adapter");
            Assert.Equal(2, part.Values.Variants.Count(v => v.Name == "Truss"));
            Assert.Single(Synthetic().Parts["adapter"].Versions.Single(v => v.Sources.Contains("restock-plus")).Variants.Keys, "Truss");
            RacePartMatch match = Match(Synthetic(), part);
            Assert.Empty(match.Changes);
            Assert.Empty(match.ChangedVariants);

            RaceContentDiff diff = RaceContentCheck.Compare(Synthetic(), SyntheticRaceContent.Seen("restock-plus"), "CAREER", false, RacePartSets.All);
            Assert.False(diff.Any);

            // One of the two with other values: the game may fly either, so the variant is changed.
            Assert.Equal(new[] { "Truss" }, MatchChanged("restock-plus", "adapter",
                p => p.GetNode("MODULE").GetNodes("VARIANT")[4].SetValue("mass", "-0.09")).ChangedVariants);
        }

        [Fact]
        public void TheTreeReads()
        {
            RaceContentTable table = Synthetic();
            Assert.Equal(SyntheticRaceContent.TableId, table.Id);
            Assert.Equal(new[] { "general", "start" }, table.Nodes["heavy"].Parents);
            Assert.Equal("heavy|90|True|True|general,start", table.Nodes["heavy"].AsLine);
            Assert.Equal("20", table.Nodes["general"].Cost);
            Assert.Equal("heavy|500", table.Upgrades["moreThrust"]);
            Assert.Equal("3|6|1", table.Experiments["look"]);
            Assert.StartsWith("0.30000001192092896|", table.Bodies["Kerbin"]);
            Assert.Equal("0|0|0|STAGE_PRIORITY_FLOW|PUMP", table.Resources["ElectricCharge"]);
            Assert.Equal(new[] { 8.0 }, table.World.Physics["DragMultiplier"]);
            Assert.Equal(0.166, table.World.Planets["Mun"][1]);
            Assert.Equal("base", table.Parts["kerbalEVAVintage"].Set);
            Assert.Equal("restock-plus", table.Parts["restock.tank"].Set);

            var dump = new RaceContentDump();
            dump.Lines.AddRange(File.ReadAllLines(SyntheticRaceContent.DumpPath("synthetic", "stock")));
            Assert.Empty(dump.CompareTree(table));
            Assert.Equal(2, new RaceContentDump().CompareTree(table).Count(l => l.StartsWith("world = ", StringComparison.Ordinal)));
            dump.Lines.Remove("node = general|20|False|False|start");
            dump.Add("node", "general|2|False|False|start");
            Assert.Equal(new[] { "node = general|20|False|False|start", "node = general|2|False|False|start" }.OrderBy(l => l, StringComparer.Ordinal),
                dump.CompareTree(table));
        }

        [Theory]
        [InlineData("id = race-content-999\n", "incomplete")]
        [InlineData("id = a\nnode = s|0|False|False|\nnode = s|0|False|False|\n", "bad:node=s|0|False|False|")]
        [InlineData("values = stock|s|0|ab|\n", "bad:values=stock|s|0|ab|")]
        [InlineData("part = a|near-future\n", "bad:part=a|near-future")]
        [InlineData("part = a|base\nvariant = b|c\n", "bad:variant=b|c")]
        [InlineData("part = a|base\nvalues = stock|s|x|ab|\n", "bad:values=stock|s|x|ab|")]
        [InlineData("id = a\nnode = s|0|False|False|\npart = a|base\n", "incomplete")]
        [InlineData("id = a\nnode = s|0|False|False|\npart = a|base\nvalues = stock|s|0|ab|\n", "incomplete")]
        [InlineData("resource = a|1\nresource = a|1\n", "bad:resource=a|1")]
        [InlineData("physics = DragMultiplier|1|2\n", "bad:physics=DragMultiplier|1|2")]
        [InlineData("physics = DragMultiplier|x\n", "bad:physics=DragMultiplier|x")]
        [InlineData("physics = BuoyancyScalar|1\n", "bad:physics=BuoyancyScalar|1")]
        [InlineData("physics = DragMultiplier|1\nphysics = DragMultiplier|1\n", "bad:physics=DragMultiplier|1")]
        [InlineData("world = Mun|1|2|3\n", "bad:world=Mun|1|2|3")]
        [InlineData("what = a\n", "bad:what=a")]
        [InlineData("id = a", "truncated")]
        public void ADamagedTableIsRefused(string text, string reason)
        {
            RaceContentTable table;
            string got;
            Assert.False(RaceContentTable.TryParse(Encoding.UTF8.GetBytes(text), out table, out got));
            Assert.Null(table);
            Assert.Equal(reason, got);
        }

        [Theory]
        [InlineData("physics = DragCurveTip|")]
        [InlineData("physics = PerSeatReduction|")]
        [InlineData("world = Mun|")]
        public void ATableWithoutOnePhysicsOrWorldLineIsRefused(string line)
        {
            string[] lines = File.ReadAllLines(Path.Combine(SyntheticRaceContent.Folder, "synthetic", "table.cfg"));
            string[] left = lines.Where(l => !l.StartsWith(line, StringComparison.Ordinal)).ToArray();
            Assert.Equal(lines.Length - 1, left.Length);
            string reason;
            Assert.False(RaceContentTable.TryParse(Encoding.UTF8.GetBytes(string.Join("\n", left) + "\n"), out _, out reason));
            Assert.Equal("incomplete", reason);
        }

        [Fact]
        public void TheNewestTableIsTheHighestNumber()
        {
            Assert.Equal(new[] { "race-content-2", "race-content-10" }, RaceContentTables.SortIds(
                new[] { "RaceContent.race-content-10.cfg", "Parsek.other", "RaceContent.race-content-2.cfg" }));
            Assert.False(RaceContentTables.IsKnown("race-content-0"));
            Assert.False(RaceContentTables.IsKnown(null));
        }

        // ---- every table this build ships, and the dumps it was built from

        [Fact]
        public void ATableAndItsDumpsComeTogether()
        {
            string[] dumped = Directory.GetDirectories(SyntheticRaceContent.Folder).Select(Path.GetFileName)
                .Where(d => d != "synthetic").OrderBy(d => d, StringComparer.Ordinal).ToArray();
            Assert.Equal(RaceContentTables.Ids.OrderBy(d => d, StringComparer.Ordinal), dumped);
        }

        [Fact]
        public void EveryHashIsItsLinesAndEveryDumpedPartIsKnown()
        {
            CheckDumps("synthetic", Synthetic());
            foreach (string id in RaceContentTables.Ids)
            {
                RaceContentTable table;
                Assert.True(RaceContentTables.TryGet(id, out table));
                CheckDumps(id, table);
            }
        }

        private static void CheckDumps(string folder, RaceContentTable table)
        {
            Assert.All(table.Parts.Keys, name => Assert.DoesNotContain("_", name));
            foreach (string source in SyntheticRaceContent.Sources)
            {
                string[] lines = File.ReadAllLines(SyntheticRaceContent.DumpPath(folder, source));
                int known = 0;
                for (int i = Array.FindIndex(lines, l => l.StartsWith("part = ", StringComparison.Ordinal)); i < lines.Length;)
                {
                    string[] cells = lines[i++].Substring("part = ".Length).Split('|');
                    var values = new GameplayValues();
                    var hashes = new List<string> { cells[4] };
                    for (; i < lines.Length && !lines[i].StartsWith("part = ", StringComparison.Ordinal); i++)
                    {
                        string key = lines[i].Substring(0, lines[i].IndexOf(" = ", StringComparison.Ordinal));
                        string value = lines[i].Substring(key.Length + 3);
                        if (key == "value")
                            values.Part.Add(value);
                        else if (key == "module")
                        {
                            values.Modules.Add(new GameplayValues.ValueGroup(value.Split('/')[0]));
                            hashes.Add(value);
                        }
                        else if (key == "variant")
                        {
                            values.Variants.Add(new GameplayValues.ValueGroup(value.Split('|')[0]));
                            hashes.Add(value.Replace('|', '/'));
                        }
                        else
                            (key == "moduleValue" ? values.Modules : values.Variants).Last().Lines.Add(value);
                    }
                    Assert.Equal(hashes, new[] { values.Hash }.Concat(values.Modules.Select(m => m.Entry)).Concat(values.Variants.Select(v => v.Entry)));
                    RaceContentPart part;
                    if (!table.Parts.TryGetValue(cells[0], out part))
                        continue;
                    RacePartMatch match = part.Match(values, cells[2], int.Parse(cells[3]), NoChange);
                    Assert.True(match.Changes.Count + match.ChangedVariants.Count + match.ExtraModules.Count == 0, folder + " " + source + " " + cells[0]);
                    known++;
                }
                Assert.True(known >= 11, folder + " " + source);
            }
        }
    }
}
