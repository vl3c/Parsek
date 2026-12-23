using System;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The race's block on stock's suit window (multiplayer R5-14, design 7.4).</summary>
    [Collection("Sequential")]
    public class RaceSuitPickerPatchTests
    {
        [Theory]
        [InlineData(false, "slim_male_2", "default_male_2", false)]
        [InlineData(true, "slim_male_2", "slim_male_2", false)]
        [InlineData(true, "slim_male_2", "default_male_2", true)]
        [InlineData(true, null, "default_male_2", true)]
        public void OnlyAnotherSuitInARaceSaveIsRefused(bool blocked, string worn, string chosen, bool refused)
        {
            Assert.Equal(refused, RaceSuitPicker.Refuses(blocked, worn, chosen));
        }

        [Fact]
        public void EveryStockMemberTheBlockNeedsIsThere()
        {
            Assert.NotNull(RaceSuitPickerSetupPatch.TargetMethod());
            Assert.NotNull(RaceSuitPickerInitPatch.TargetMethod());
            Assert.NotNull(RaceSuitPickerChoicePatch.TargetMethod());
            Assert.NotNull(RaceSuitPickerLabelPatch.TargetMethod());
            Assert.NotNull(AccessTools.Method(typeof(HelmetSuitPickerWindow), "InitFromProtoCrewData", Type.EmptyTypes));
            Assert.Equal(typeof(ProtoCrewMember), AccessTools.Field(typeof(HelmetSuitPickerWindow), "crew").FieldType);
            foreach (var pair in new[]
            {
                (typeof(SuitButton), RaceSuitPicker.SuitButtonFields),
                (typeof(ComboSelector), RaceSuitPicker.SelectorButtonFields),
                (typeof(ComboButton), RaceSuitPicker.ComboButtonFields),
            })
            foreach (string field in pair.Item2)
                Assert.Equal("Button", AccessTools.Field(pair.Item1, field)?.FieldType.Name);
        }

        /// <summary>The mark and the block read one answer: a grey button on a live choice misleads, and a
        /// refused choice with no mark is a surprise.</summary>
        [Fact]
        public void EveryPatchAsksTheOnePredicate()
        {
            Type[] patches = typeof(RaceSuitPicker).Assembly.GetTypes()
                .Where(t => t.Name.StartsWith("RaceSuitPicker") && t.GetCustomAttribute<HarmonyPatch>() != null).ToArray();
            Assert.Equal(4, patches.Length);
            string source = SourceTextCache.ReadAllText(Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Patches", "RaceSuitPickerPatches.cs")));
            foreach (string body in source.Split(new[] { "[HarmonyPatch]" }, StringSplitOptions.None).Skip(1))
                Assert.Equal(1, body.Split(new[] { "RaceLooks.SuitChoiceBlocked" }, StringSplitOptions.None).Length - 1);
            Assert.DoesNotContain("RaceGate.", source);
        }
    }
}
