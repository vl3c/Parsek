using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The check at startup that names what a mod's update took from Parsek (todo
    /// MOD-UPDATE-CHECK-AT-START). The real DLLs are checked by hand and by the modded lanes; here
    /// stand-in modules carry the mods' member names.
    /// </summary>
    [Collection("Sequential")]
    public class ModUpdateCheckTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public ModUpdateCheckTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

#pragma warning disable CS0649, CS0169, IDE0044, IDE0051
        private class HabitatModule : PartModule
        {
            public bool Deployed;
            public string DeployAnimationName;
        }

        private sealed class CentrifugeModule : HabitatModule
        {
            public bool Rotating;
        }

        private sealed class CentrifugeWithoutSpin : HabitatModule { }

        private sealed class RescaledScale : PartModule { public float currentScaleFactor; }

        private sealed class OriginalScale : PartModule { public float currentScale, defaultScale; }

        private sealed class RenamedScale : PartModule { public float currentScale, theDefault; }

        private sealed class GlowModule : PartModule { }

        private class SharedParts
        {
            private static bool flag;
            private short[,] Map { get; set; }
            private void Act(int a) { }
            private void Act(string a) { }
        }

        private sealed class DerivedParts : SharedParts { }
#pragma warning restore CS0649, CS0169, IDE0044, IDE0051

        private static SupportedMod Real(string name) => SupportedMods.All.Single(m => m.name == name);

        private static SupportedMod Only(string mod, params string[] types)
        {
            SupportedMod real = Real(mod);
            return new SupportedMod
            {
                name = real.name, assemblies = real.assemblies,
                types = real.types.Where(t => types.Contains(t.name)).ToArray(),
            };
        }

        private void Run(SupportedMod mod, string loadedAs, params (string name, Type type)[] modules)
        {
            logLines.Clear();
            var loaded = new List<LoadedMod>
            {
                new LoadedMod { name = loadedAs, dllName = loadedAs, assembly = typeof(ModUpdateCheckTests).Assembly },
            };
            ModUpdateCheck.Run(new[] { mod }, loaded, n => modules.FirstOrDefault(m => m.name == n).type);
        }

        private string[] Warnings => logLines.Where(l => l.Contains("[WARN]")).ToArray();

        // -------------------------------------------------------------- the check

        [Fact]
        public void AModAsParsekKnowsIt_IsOneInfoLine()
        {
            Run(Only("Station Parts Expansion Redux", "ModuleDeployableHabitat", "ModuleDeployableCentrifuge"), "HabUtils",
                ("ModuleDeployableHabitat", typeof(HabitatModule)), ("ModuleDeployableCentrifuge", typeof(CentrifugeModule)));
            Assert.Contains("[INFO][Mods] Supported mods found: 1, changed by an update: 0 [Station Parts Expansion Redux ",
                Assert.Single(logLines));
        }

        // catches: an optional member (the spin), which the recorder drops with no line.
        [Fact]
        public void AGoneOptionalMember_AndARenamedModule_AreNamedInOneWarning()
        {
            Run(Only("Station Parts Expansion Redux", "ModuleDeployableHabitat", "ModuleDeployableCentrifuge"), "HabUtils",
                ("ModuleDeployableCentrifuge", typeof(CentrifugeWithoutSpin)));
            string warning = Assert.Single(Warnings);
            Assert.Contains("not found: ModuleDeployableHabitat, ModuleDeployableCentrifuge.Rotating - ", warning);
            Assert.Contains("found: 1, changed by an update: 1", logLines.Last());
        }

        [Fact]
        public void AModThatIsNotInstalled_IsNotMentioned()
        {
            Run(Real("Near Future Solar"), "SomethingElse");
            Assert.Contains("Supported mods found: 0, changed by an update: 0", Assert.Single(logLines));
        }

        // catches: a mod that renamed its DLL being taken for one that is not installed.
        [Fact]
        public void ARenamedDll_IsFoundByItsModules()
        {
            Run(Only("Station Parts Expansion Redux", "ModuleDeployableHabitat", "ModuleDeployableCentrifuge"), "HabUtilsTwo",
                ("ModuleDeployableCentrifuge", typeof(CentrifugeModule)));
            Assert.Contains("not found: ModuleDeployableHabitat - ", Assert.Single(Warnings));
        }

        [Fact]
        public void TweakScale_OfEitherAuthor_IsKnown_AndRenamedKeysAreNot()
        {
            Run(Real("TweakScale"), "Scale", ("TweakScale", typeof(RescaledScale)));
            Assert.Empty(Warnings);
            Run(Real("TweakScale"), "Scale", ("TweakScale", typeof(OriginalScale)));
            Assert.Empty(Warnings);
            Run(Real("TweakScale"), "Scale", ("TweakScale", typeof(RenamedScale)));
            Assert.Contains("not found: TweakScale.currentScaleFactor|defaultScale - ", Assert.Single(Warnings));
        }

        [Fact]
        public void AGlowModuleThatIsNoScalarModule_IsNamed()
        {
            Run(Only("SystemHeat", "ModuleSystemHeatColorAnimator"), "SystemHeat",
                ("ModuleSystemHeatColorAnimator", typeof(GlowModule)));
            Assert.Contains("not found: ModuleSystemHeatColorAnimator as IScalarModule - ", Assert.Single(Warnings));
        }

        // catches: a throw in one mod's types taking the others, or the start of KSP, with it.
        [Fact]
        public void AThrow_IsOneWarning_AndTheOthersAreStillChecked()
        {
            var loaded = new List<LoadedMod>
            {
                new LoadedMod { name = "NearFutureSolar", assembly = typeof(ModUpdateCheckTests).Assembly },
                new LoadedMod { name = "Scale", assembly = typeof(ModUpdateCheckTests).Assembly },
            };
            ModUpdateCheck.Run(new[] { Real("Near Future Solar"), Real("TweakScale") }, loaded,
                n => n == "TweakScale" ? typeof(RescaledScale) : throw new TypeLoadException("broken"));
            Assert.Contains("Mod check of Near Future Solar failed: TypeLoadException: broken", Assert.Single(Warnings));
            Assert.Contains("TweakScale", logLines.Last());
        }

        [Theory]
        [InlineData("flag", null, true)]
        [InlineData("flag", "Boolean", true)]
        [InlineData("flag", "Int32", false)]
        [InlineData("Map", "Int16[,]", true)]
        [InlineData("Map", "Int32[,]", false)]
        [InlineData("Act", null, true)]
        [InlineData("Act", "Void", false)]
        [InlineData("act", null, false)]
        public void AMember_IsFoundOnABaseType_WithItsType(string name, string valueType, bool expected)
            => Assert.Equal(expected, ModUpdateCheck.HasMember(typeof(DerivedParts), name, valueType));

        // --------------------------------------------------------------- the table

        // catches: a new row, or a module read elsewhere, that the check does not look at.
        [Fact]
        public void EveryModuleParsekKnowsByName_IsInTheTable()
        {
            var checkedModules = new HashSet<string>(
                SupportedMods.All.SelectMany(m => m.types).Where(t => t.isPartModule).Select(t => t.name));
            IEnumerable<string> known = ModPartModuleTable.Rows.Where(r => r.lampPartName == null).Select(r => r.moduleName)
                .Concat(ModPartModuleTable.Rows.Where(r => r.requiresModule != null).SelectMany(r => r.requiresModule.Split('|')))
                .Concat(ModPartModuleTable.EngineClipRows.Select(r => r.moduleName))
                .Concat(ModPartModuleTable.FillClipModuleNames).Concat(GhostMeshSwitches.ModuleNames);
            Assert.Empty(known.Where(n => !checkedModules.Contains(n)).Distinct());
        }

        // catches: a new column of a row, or of its clips and poses, left out of MembersOf.
        [Fact]
        public void EveryColumnThatNamesAMember_IsChecked()
        {
            int columns = 0;
            foreach (ModPartModuleRow row in ModPartModuleTable.Rows)
            {
                List<string> members = ModPartModuleTable.MembersOf(row.moduleName);
                IEnumerable<object> holders = new object[] { row }.Concat(row.clips ?? new ModClipRow[0])
                    .Concat(row.poses ?? new ModPoseRow[0]);
                foreach (object holder in holders)
                    foreach (FieldInfo column in holder.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
                    {
                        if (column.FieldType != typeof(string) || !Regex.IsMatch(column.Name, "(Field|Flag|Gate)$")
                            || !(column.GetValue(holder) is string member)) continue;
                        columns++;
                        Assert.True(members.Contains(member), row.moduleName + ": " + column.Name + "=" + member);
                    }
            }
            Assert.True(columns > 200, "columns read: " + columns);
        }

        [Fact]
        public void NoModOrTypeIsListedTwice()
        {
            Assert.Equal(SupportedMods.All.Length, SupportedMods.All.Select(m => m.name).Distinct().Count());
            string[] types = SupportedMods.All.SelectMany(m => m.types).Select(t => t.name).ToArray();
            Assert.Equal(types.Length, types.Distinct().Count());
        }

        // catches: a name typed wrong here, or left behind when the code that reads it changed.
        [Fact]
        public void EveryNameInTheTable_IsReadByOtherCode()
        {
            string root = Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek");
            string code = string.Join("\n", Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains("InGameTests") && !f.Contains("TestCommands")
                    && Path.GetFileName(f) != "SupportedMods.cs")
                .Select(SourceScanText.ReadCode));
            var literals = new HashSet<string>(Regex.Matches(code, "\"([A-Za-z_][A-Za-z0-9_.+]*)\"").Cast<Match>()
                .Select(m => m.Groups[1].Value));
            // The property B9 Part Switch saves as "currentSubtype", and the classes of a RealChute canopy and
            // of a Bureaucracy kerbal, which are reached through a list and an argument.
            literals.Add("CurrentSubtypeName");
            literals.Add("RealChute.Parachute");
            literals.Add("Bureaucracy.CrewMember");
            // The base class of the Orbital Material Science labs, whose two fields are read on the lab's own class.
            literals.Add("NE_Science.Lab");
            // Strategia's classes have one name in two namespaces, so the code joins the two.
            foreach (string space in Patches.StrategiaCompat.Namespaces)
                foreach (string name in literals.Where(l => !l.Contains(".")).ToArray())
                    literals.Add(space + "." + name);
            var unread = new List<string>();
            foreach (SupportedModType type in SupportedMods.All.SelectMany(m => m.types))
            {
                if (!literals.Contains(type.name)) unread.Add(type.name);
                foreach (string member in type.members.SelectMany(m => m.Split('|')).Select(m => m.Split(':')[0]))
                    if (!literals.Contains(member)) unread.Add(type.name + "." + member);
            }
            Assert.Empty(unread);
        }

        // catches: the check that never runs. MainMenu is after the session's first line, where the log
        // validator looks, and after every mod has loaded.
        [Fact]
        public void TheFirstMainMenu_RunsIt()
        {
            string source = SourceScanText.ReadCode(Path.Combine(
                FixtureCorpus.RepoRoot(), "Source", "Parsek", "Controllers", "ModUpdateCheck.cs"));
            int addon = source.IndexOf("[KSPAddon(KSPAddon.Startup.MainMenu, true)]", StringComparison.Ordinal);
            int call = source.IndexOf("ModUpdateCheck.Run();", StringComparison.Ordinal);
            int check = source.IndexOf("static class ModUpdateCheck", StringComparison.Ordinal);
            Assert.True(addon > 0 && call > addon && call < check);
        }
    }
}
