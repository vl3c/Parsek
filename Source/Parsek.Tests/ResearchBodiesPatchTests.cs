using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The ResearchBodies hooks resolve the mod's methods by name and shape, and do nothing when
    /// the mod is absent. The stand-in below carries the signatures of version 1.13.0.
    /// </summary>
    [Collection("Sequential")]
    public class ResearchBodiesPatchTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public ResearchBodiesPatchTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ResearchBodiesCompat.ResetForTesting();
        }

        public void Dispose()
        {
            ResearchBodiesCompat.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

#pragma warning disable IDE0051, IDE0060
        private class ControllerShape
        {
            private void ProcessVesselToSOI(CelestialBody toBody, Vessel vsl) { }
            public static bool FoundBody(int scienceReward, CelestialBody bodyFound, out bool withParent, out CelestialBody parentBody)
            { withParent = false; parentBody = null; return true; }
            public static bool Research(CelestialBody body, int researchToAdd) => true;
            public static void LaunchResearchPlan(CelestialBody cb) { }
            public static void StopResearchPlan(CelestialBody cb) { }
        }

        private class OtherShape
        {
            private void ProcessVesselToSOI(Vessel vsl) { }
            public static bool Research(string body) => true;
        }
#pragma warning restore IDE0051, IDE0060

        [Fact]
        public void ModAbsent_HooksAreSkipped_LoggedOnce()
        {
            Assert.False(ResearchBodiesCompat.IsLoaded("a"));
            Assert.False(ResearchBodiesCompat.IsLoaded("b"));
            Assert.Single(logLines, l => l.Contains("[ResearchBodies]") && l.Contains("not loaded"));
        }

        [Fact]
        public void EveryMethodResolves_OnTheModsShape()
        {
            Assert.NotNull(ResearchBodiesCompat.ResolveProcessVessel(typeof(ControllerShape)));
            var missing = new List<string>();
            List<MethodBase> first = ResearchBodiesCompat.FindMoneyMethods(
                typeof(ControllerShape), ResearchBodiesCompat.PlanetFirstMethods, 0, missing);
            List<MethodBase> second = ResearchBodiesCompat.FindMoneyMethods(
                typeof(ControllerShape), ResearchBodiesCompat.PlanetSecondMethods, 1, missing);
            Assert.Empty(missing);
            Assert.Equal(new[] { "ProcessVesselToSOI", "Research", "LaunchResearchPlan", "StopResearchPlan" },
                first.Select(m => m.Name).ToArray());
            Assert.Equal("FoundBody", Assert.Single(second).Name);
        }

        // catches: a changed signature patched with the wrong argument.
        [Fact]
        public void ChangedShape_ResolvesNothing_AndNamesWhatIsMissing()
        {
            Assert.Null(ResearchBodiesCompat.ResolveProcessVessel(typeof(OtherShape)));
            Assert.Null(ResearchBodiesCompat.ResolveProcessVessel(null));
            var missing = new List<string>();
            Assert.Empty(ResearchBodiesCompat.FindMoneyMethods(
                typeof(OtherShape), ResearchBodiesCompat.PlanetFirstMethods, 0, missing));
            Assert.Equal(ResearchBodiesCompat.PlanetFirstMethods, missing.ToArray());
        }

        [Fact]
        public void Reason_NamesThePlanet_AndOnlyAStoppedPlanIsARefund()
        {
            Assert.Equal("ResearchBodies: Duna", ResearchBodiesCompat.ReasonFor("Research", "Duna"));
            Assert.Equal("ResearchBodies: Duna", ResearchBodiesCompat.ReasonFor("ProcessVesselToSOI", "Duna"));
            Assert.Equal("ResearchBodies: Duna (refund)", ResearchBodiesCompat.ReasonFor("StopResearchPlan", "Duna"));
            Assert.Null(ResearchBodiesCompat.ReasonFor("Research", null));
        }

        [Theory]
        [InlineData(false, true, true)]
        [InlineData(false, false, false)]
        [InlineData(true, true, false)]
        public void OnlyAReplayVesselIsFenced_AndNotWhileParsekIsOff(bool inert, bool ghostOrDrone, bool fenced)
        {
            Assert.Equal(fenced, ResearchBodiesCompat.ShouldFenceDiscovery(inert, ghostOrDrone));
        }

        // catches: a prefix that opened nothing closing a scope another call holds.
        [Fact]
        public void ClosingAScopeThatWasNotOpened_LeavesTheOpenOne()
        {
            ModMoneyScope.ResetForTesting();
            int before = ModMoneyScope.Open("outer");
            ResearchBodiesCompat.CloseMoneyScope(0);
            Assert.Equal("outer", ModMoneyScope.CurrentReason);
            ModMoneyScope.CloseTo(before);
        }
    }
}
