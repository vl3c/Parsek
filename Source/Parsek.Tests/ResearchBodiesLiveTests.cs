using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Reading and raising ResearchBodies' own data, against stand-ins with the member names and
    /// kinds of version 1.13.0. The real mod is flown by lane RBD-1.
    /// </summary>
    [Collection("Sequential")]
    public class ResearchBodiesLiveTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly Database.InfoMap bodies = new Database.InfoMap();
        private readonly Controller controller = new Controller();

        public ResearchBodiesLiveTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            Scenario.APIReady = true;
            Scenario.Instance = new Scenario();
            Scenario.IsEnabled = true;
            Database.instance = new Database { CelestialBodies = bodies };
            Controller.instance = controller;
            Controller.WeightCalls = 0;
        }

        public void Dispose()
        {
            ModProgressKeeper.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            Scenario.Instance = null;
            Database.instance = null;
            Controller.instance = null;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

#pragma warning disable CS0649
        private class Scenario
        {
            public static Scenario Instance;
            public static bool APIReady;
            internal static bool IsEnabled;
            // The mod's own getter reads through Instance.
            public static bool Enabled { get { return Instance.Self() && IsEnabled; } }
            private bool Self() { return true; }
        }

        private class Info
        {
            public bool isResearched;
            public int researchState;
            public bool ignore;
        }

        private class Database
        {
            public static Database instance;
            public InfoMap CelestialBodies;

            internal class InfoMap : Dictionary<CelestialBody, Info>
            {
                public InfoMap() : base(new ByReference()) { }
            }

            // An uninitialized Unity object has no instance id, so Unity's own equality would
            // take every test planet for the same one.
            private class ByReference : IEqualityComparer<CelestialBody>
            {
                public bool Equals(CelestialBody a, CelestialBody b) { return ReferenceEquals(a, b); }
                public int GetHashCode(CelestialBody b) { return RuntimeHelpers.GetHashCode(b); }
            }
        }
#pragma warning restore CS0649

        private class Controller
        {
            public static Controller instance;
            internal static int WeightCalls;
            internal readonly List<string> Shown = new List<string>();

            public void SetIndividualBodyDiscoveryLevel(KeyValuePair<CelestialBody, Info> cb)
            {
                if (!cb.Value.isResearched && cb.Value.researchState > 10)
                    throw new InvalidOperationException("the mod never returns from this state");
                Shown.Add(cb.Key.bodyName + " " + cb.Value.isResearched + " " + cb.Value.researchState);
            }

            public static void setCBContractWeight(KeyValuePair<CelestialBody, Info> cb, bool setzero)
            {
                WeightCalls++;
            }
        }

        private class EmptyShape { }

        private Info Add(string name, bool found, int percent, bool knownFromStart = false)
        {
            var body = (CelestialBody)FormatterServices.GetUninitializedObject(typeof(CelestialBody));
            body.bodyName = name;
            var info = new Info { isResearched = found, researchState = percent, ignore = knownFromStart };
            bodies.Add(body, info);
            return info;
        }

        private static ResearchBodiesLive Bound()
        {
            ResearchBodiesLive live = ResearchBodiesLive.Bind(
                typeof(Scenario), typeof(Database), typeof(Info), typeof(Controller));
            Assert.NotNull(live);
            return live;
        }

        private static Dictionary<string, ResearchBodiesProgress> Known(string name, bool found, int percent)
        {
            return new Dictionary<string, ResearchBodiesProgress> { { name, ResearchBodiesProgress.Of(found, percent) } };
        }

        [Fact]
        public void ModAbsent_BindsNothing_AndSaysNothing()
        {
            Assert.Null(ResearchBodiesLive.TryBind());
            Assert.Empty(logLines);
        }

        [Fact]
        public void AnotherShape_BindsNothing_AndNamesWhatIsMissing()
        {
            Assert.Null(ResearchBodiesLive.Bind(typeof(Scenario), typeof(Database), typeof(EmptyShape), typeof(Controller)));
            Assert.Contains(logLines, l => l.Contains("[ResearchBodies]") && l.Contains("isResearched, researchState, ignore"));
        }

        [Fact]
        public void Read_GivesFoundPlanets_NotHiddenOnesNorThoseKnownFromTheStart()
        {
            Add("Mun", true, 100, knownFromStart: true);
            Add("Duna", true, 30);
            Add("Ike", true, 0);
            Add("Jool", false, 0);

            Dictionary<string, ResearchBodiesProgress> state;
            Assert.True(Bound().TryRead(out state));
            Assert.Equal(new[] { "Duna", "Ike" }, state.Keys.OrderBy(k => k).ToArray());
            Assert.Equal(ResearchBodiesProgress.Of(true, 30), state["Duna"]);
        }

        [Theory]
        [InlineData("notReady")]
        [InlineData("noScenario")]
        [InlineData("disabled")]
        [InlineData("noDatabase")]
        public void NotLive_ReadsAndRaisesNothing(string why)
        {
            Info duna = Add("Duna", false, 0);
            if (why == "notReady") Scenario.APIReady = false;
            if (why == "noScenario") Scenario.Instance = null;
            if (why == "disabled") Scenario.IsEnabled = false;
            if (why == "noDatabase") Database.instance = null;

            Dictionary<string, ResearchBodiesProgress> state;
            Assert.False(Bound().TryRead(out state));
            Assert.Equal(0, Bound().RaiseTo(Known("Duna", true, 40)));
            Assert.False(duna.isResearched);
        }

        [Fact]
        public void Raise_BringsAPlanetBack_AndShowsItThroughTheModsOwnSetter()
        {
            Info duna = Add("Duna", false, 0);
            Info jool = Add("Jool", false, 0);

            Assert.Equal(1, Bound().RaiseTo(Known("Duna", true, 60)));
            Assert.True(duna.isResearched);
            Assert.Equal(60, duna.researchState);
            Assert.False(jool.isResearched);
            Assert.Equal(new[] { "Duna True 60" }, controller.Shown.ToArray());
            Assert.Equal(1, Controller.WeightCalls);
            Assert.Contains(logLines, l => l.Contains("Planet knowledge brought back: planets=1")
                && l.Contains("Duna found=0,percent=0 -> found=1,percent=60"));
        }

        [Fact]
        public void Raise_NeverLowersAndNeverRepeats()
        {
            Info duna = Add("Duna", true, 80);
            Assert.Equal(0, Bound().RaiseTo(Known("Duna", true, 60)));
            Assert.Equal(80, duna.researchState);
            Assert.Empty(controller.Shown);
        }

        [Fact]
        public void Raise_LeavesAPlanetKnownFromTheStart()
        {
            Info mun = Add("Mun", false, 0, knownFromStart: true);
            Assert.Equal(0, Bound().RaiseTo(Known("Mun", true, 60)));
            Assert.False(mun.isResearched);
        }

        [Fact]
        public void Raise_WithNoControllerInTheScene_StillKeepsTheValue()
        {
            Info duna = Add("Duna", false, 0);
            Controller.instance = null;
            Assert.Equal(1, Bound().RaiseTo(Known("Duna", true, 0)));
            Assert.True(duna.isResearched);
        }

        // ---- on the timeline, through the shared keeper ----

        private float realtime = 100f;

        private void Poll(double ut)
        {
            realtime += 1f;
            ModProgressKeeper.Tick(ut, realtime);
        }

        private static void StartKeeper()
        {
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
            ModProgressKeeper.ResetForTesting();
            ModProgressKeeper.AdaptersForTesting = new IModProgressAdapter[] { new ResearchBodiesProgressAdapter(Bound) };
        }

        private static List<GameAction> Rows()
        {
            return Ledger.Actions.Where(a => a.Type == GameActionType.ModProgress).ToList();
        }

        [Fact]
        public void AfterARewind_EachPlanetComesBackAtItsDate_AndResearchAtItsOwn()
        {
            StartKeeper();
            Info duna = Add("Duna", false, 0);
            Info ike = Add("Ike", false, 0);
            Poll(100);
            duna.isResearched = true;              // the telescope
            Poll(200);
            duna.researchState = 10;               // a research plan
            Poll(300);
            ike.isResearched = true;               // a vessel arrives
            ike.researchState = 30;
            Poll(400);
            Assert.Equal(new[] { 200.0, 300.0, 400.0 }, Rows().Select(r => r.UT));
            Assert.Equal(new[] { "Discovered: Duna", null, "Discovered: Ike" }, Rows().Select(r => r.ModLabel));
            Assert.All(Rows(), r => Assert.Null(r.RecordingId));

            duna.isResearched = ike.isResearched = false;
            duna.researchState = ike.researchState = 0;
            ModProgressKeeper.OnScenarioLoad();
            Poll(150);
            Assert.False(duna.isResearched);
            Poll(200);
            Assert.True(duna.isResearched);
            Assert.Equal(0, duna.researchState);
            Poll(399);
            Assert.Equal(10, duna.researchState);
            Assert.False(ike.isResearched);
            Poll(400);
            Assert.True(ike.isResearched);
            Assert.Equal(30, ike.researchState);
            Assert.Equal(3, Rows().Count);
        }

        [Fact]
        public void PlanetsFoundBeforeThisVersion_AreFiledAtTheLoad_WithNoTimelineText()
        {
            StartKeeper();
            Add("Duna", true, 100);
            Add("Eve", true, 0);
            Poll(1000);
            Assert.Equal(new[] { "Duna", "Eve" }, Rows().Select(r => r.ModSubject).OrderBy(n => n));
            Assert.All(Rows(), r => Assert.Null(r.ModLabel));
        }

        [Fact]
        public void AStoppedPlan_IsNotGivenBackByALoadPastTheStop()
        {
            StartKeeper();
            Info duna = Add("Duna", true, 0);
            Poll(100);
            duna.researchState = 40;
            Poll(200);
            duna.researchState = 0;
            Poll(300);
            Assert.True(Rows().Last().ModProgressClear);
            Assert.Null(Rows().Last().ModLabel);

            ModProgressKeeper.OnScenarioLoad();
            Poll(400);
            Assert.True(duna.isResearched);
            Assert.Equal(0, duna.researchState);
        }

        [Fact]
        public void ModAbsent_IsLookedUpOnce_AndWritesNothing()
        {
            int lookups = 0;
            var adapter = new ResearchBodiesProgressAdapter(() => { lookups++; return null; });
            Dictionary<string, object> state;
            Assert.False(adapter.TryReadLive(out state));
            Assert.False(adapter.TryReadLive(out state));
            Assert.Equal(0, adapter.MergeIntoLive(new Dictionary<string, object>()));
            Assert.Equal(1, lookups);
        }

        [Fact]
        public void Adapter_RefusesATextItCannotRead()
        {
            object state;
            var adapter = new ResearchBodiesProgressAdapter(() => null);
            Assert.False(adapter.TryDecode("nonsense", out state));
            Assert.Null(state);
            Assert.True(adapter.TryDecode("found=1,percent=30", out state));
            Assert.Equal("found=1,percent=30", adapter.Encode(state));
            Assert.True(ModProgressRows.IsSafeText(adapter.Encode(state)));
        }
    }
}
