using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using KSP.UI.Screens.Mapview;
using Parsek.Patches;
using Xunit;
using DrawIcons = OrbitRendererBase.DrawIcons;
using Kind = Parsek.Patches.GhostMapStockCost.OrbitNodeKind;
using Path = Parsek.Patches.GhostMapStockCost.PrecalcPath;

namespace Parsek.Tests
{
    /// <summary>
    /// The two ghost-only stock skips of MAP-ICON-FRAME-COST (fourth round): the physics
    /// precalculation fast path and the hidden orbit node skip. Their decisions are pure; the
    /// Harmony targets and injected field names are pinned against the stock assembly so a KSP
    /// update that renames one fails here, not as a silently unapplied patch.
    /// </summary>
    [Collection("Sequential")]
    public class GhostMapStockCostTests : IDisposable
    {
        public GhostMapStockCostTests()
        {
            ParsekLog.ResetTestOverrides();
            GhostMapPresence.ResetForTesting();
            GhostMapStockCost.ResetForTesting();
        }

        public void Dispose()
        {
            GhostMapStockCost.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // ---- precalculation path ----

        private static Path Decide(
            bool ghost = true, bool loaded = false, bool packed = true, bool landed = false,
            bool hasDriver = true, bool ready = true, bool updateMode = true, bool updateOrbit = true,
            bool rigidbody = false)
        {
            return GhostMapStockCost.DecidePrecalcPath(
                ghost, loaded, packed, landed, hasDriver, ready, updateMode, updateOrbit, rigidbody);
        }

        [Fact]
        public void DecidePrecalcPath_GhostOnRailsAirborne_IsFast()
        {
            Assert.Equal(Path.Fast, Decide());
        }

        [Fact]
        public void DecidePrecalcPath_NotAGhost_IsNotGhost_WhateverTheRest()
        {
            Assert.Equal(Path.NotGhost, Decide(ghost: false));
            Assert.Equal(Path.NotGhost, Decide(ghost: false, loaded: true, packed: false, landed: true,
                hasDriver: false, ready: false, updateMode: false, updateOrbit: false, rigidbody: true));
        }

        [Fact]
        public void DecidePrecalcPath_EveryOtherStockBranch_RunsStock()
        {
            Assert.Equal(Path.StockLoaded, Decide(loaded: true));
            Assert.Equal(Path.StockUnpacked, Decide(packed: false));
            Assert.Equal(Path.StockLanded, Decide(landed: true));
            Assert.Equal(Path.StockNoDriver, Decide(hasDriver: false));
            Assert.Equal(Path.StockDriverNotReady, Decide(ready: false));
            Assert.Equal(Path.StockNotUpdateMode, Decide(updateMode: false));
            Assert.Equal(Path.StockNotUpdateMode, Decide(updateOrbit: false));
            Assert.Equal(Path.StockRigidbody, Decide(rigidbody: true));
        }

        [Fact]
        public void DecidePrecalcPath_OnlyTheAllClearCombination_IsFast()
        {
            int fast = 0;
            for (int bits = 0; bits < 256; bits++)
            {
                Path p = Decide(
                    loaded: (bits & 1) != 0, packed: (bits & 2) != 0, landed: (bits & 4) != 0,
                    hasDriver: (bits & 8) != 0, ready: (bits & 16) != 0, updateMode: (bits & 32) != 0,
                    updateOrbit: (bits & 64) != 0, rigidbody: (bits & 128) != 0);
                if (p == Path.Fast)
                {
                    fast++;
                    Assert.Equal(2 | 8 | 16 | 32 | 64, bits);
                }
            }
            Assert.Equal(1, fast);
        }

        // ---- UpdatePosVel cadence ----

        [Fact]
        public void ShouldRunPosVel_Targeted_EveryFrame()
        {
            for (int frame = 0; frame < 200; frame++)
                Assert.True(GhostMapStockCost.ShouldRunPosVel(true, 12345u, frame));
        }

        [Fact]
        public void ShouldRunPosVel_Untargeted_OncePerRefreshWindow()
        {
            int runs = 0;
            int window = GhostMapStockCost.PosVelRefreshFrames;
            for (int frame = 1000; frame < 1000 + window * 4; frame++)
            {
                if (GhostMapStockCost.ShouldRunPosVel(false, 777u, frame))
                    runs++;
            }
            Assert.Equal(4, runs);
        }

        [Fact]
        public void ShouldRunPosVel_StaggeredByPid()
        {
            int window = GhostMapStockCost.PosVelRefreshFrames;
            var firstFrames = new HashSet<int>();
            for (uint pid = 0; pid < (uint)window; pid++)
            {
                for (int frame = 0; frame < window; frame++)
                {
                    if (GhostMapStockCost.ShouldRunPosVel(false, pid, frame))
                    {
                        firstFrames.Add(frame);
                        break;
                    }
                }
            }
            Assert.Equal(window, firstFrames.Count);
        }

        [Fact]
        public void ShouldRunPosVel_WrapsWithoutOverflowTrouble()
        {
            int runs = 0;
            int window = GhostMapStockCost.PosVelRefreshFrames;
            for (int frame = int.MaxValue - window; frame < int.MaxValue; frame++)
            {
                if (GhostMapStockCost.ShouldRunPosVel(false, uint.MaxValue, frame))
                    runs++;
            }
            Assert.InRange(runs, 1, 2);
        }

        // ---- hidden orbit node skip ----

        private static bool Skip(
            Kind kind, DrawIcons icons, bool map = true, bool drawNodes = true, bool landed = false,
            bool active = false, bool lastVisible = false, bool hover = false, bool pinned = false)
        {
            return GhostMapStockCost.CanSkipHiddenOrbitNode(
                kind, map, drawNodes, icons, landed, active, lastVisible, hover, pinned);
        }

        [Theory]
        [InlineData(DrawIcons.NONE, true)]
        [InlineData(DrawIcons.OBJ, true)]
        [InlineData(DrawIcons.OBJ_PE_AP, true)]
        [InlineData(DrawIcons.ALL, false)]
        public void CanSkip_AscDesc_NeedsAll(DrawIcons icons, bool expected)
        {
            Assert.Equal(expected, Skip(Kind.AscDesc, icons));
        }

        [Theory]
        [InlineData(DrawIcons.NONE, true)]
        [InlineData(DrawIcons.OBJ, true)]
        [InlineData(DrawIcons.OBJ_PE_AP, false)]
        [InlineData(DrawIcons.ALL, false)]
        public void CanSkip_ApPe_NeedsObjPeAp(DrawIcons icons, bool expected)
        {
            Assert.Equal(expected, Skip(Kind.ApPe, icons));
        }

        [Fact]
        public void CanSkip_LandedDrawsObjOnly_SoEveryOrbitNodeIsHidden()
        {
            Assert.True(Skip(Kind.AscDesc, DrawIcons.ALL, landed: true));
            Assert.True(Skip(Kind.ApPe, DrawIcons.ALL, landed: true));
        }

        [Fact]
        public void CanSkip_MapOffOrNoNodes_Hidden()
        {
            Assert.True(Skip(Kind.AscDesc, DrawIcons.ALL, map: false));
            Assert.True(Skip(Kind.ApPe, DrawIcons.ALL, drawNodes: false));
        }

        [Fact]
        public void CanSkip_NodeNotYetInTheHiddenState_RunsStock()
        {
            // A node stock has not deactivated yet, whose last visibility was true, or that is
            // hovered or pinned must run NodeUpdate's hidden branch, which changes it.
            Assert.False(Skip(Kind.ApPe, DrawIcons.NONE, active: true));
            Assert.False(Skip(Kind.ApPe, DrawIcons.NONE, lastVisible: true));
            Assert.False(Skip(Kind.ApPe, DrawIcons.NONE, hover: true));
            Assert.False(Skip(Kind.ApPe, DrawIcons.NONE, pinned: true));
            Assert.False(Skip(Kind.AscDesc, DrawIcons.OBJ, map: false, active: true));
        }

        [Fact]
        public void CanSkip_UnknownDrawMode_RunsStock()
        {
            Assert.False(Skip(Kind.ApPe, (DrawIcons)(-1)));
            Assert.False(Skip(Kind.AscDesc, (DrawIcons)7));
        }

        [Fact]
        public void CanSkip_MirrorsStockVisibility_ForEveryShownCase()
        {
            // Whenever the stock handler could answer visible (map on, nodes on, mode high enough,
            // not landed), the skip must refuse, whatever the node's own state.
            foreach (DrawIcons icons in new[] { DrawIcons.NONE, DrawIcons.OBJ, DrawIcons.OBJ_PE_AP, DrawIcons.ALL })
            {
                bool apPeMayShow = icons >= DrawIcons.OBJ_PE_AP;
                bool ascDescMayShow = icons == DrawIcons.ALL;
                if (apPeMayShow) Assert.False(Skip(Kind.ApPe, icons));
                if (ascDescMayShow) Assert.False(Skip(Kind.AscDesc, icons));
            }
        }

        // ---- summary line ----

        [Fact]
        public void SummaryFormatter_IsInvariant()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                string line = GhostMapStockCost.SummaryFormatter(new GhostMapStockCost.SummaryLine
                {
                    Fast = 12345, Stock = 2, LastStock = Path.StockLoaded, PosVelRuns = 300,
                    PosVelSkips = 12000, NodesSkipped = 9000, NodesRun = 40, TargetRefreshes = 1,
                });
                Assert.Equal(
                    "Ghost stock-cost skips (cumulative): precalcFast=12345 precalcStock=2 "
                    + "lastStockPath=StockLoaded posVelRun=300 posVelSkipped=12000 "
                    + "orbitNodesSkipped=9000 orbitNodesRun=40 targetRefresh=1",
                    line);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void IsGhostMapVesselPid_ReadsThePresenceSet()
        {
            Assert.False(GhostMapStockCost.IsGhostMapVesselPid(4242u));
            GhostMapPresence.RegisterGhostMapVesselPidForTesting(4242u);
            Assert.True(GhostMapStockCost.IsGhostMapVesselPid(4242u));
        }

        // ---- the stock members the patches name ----

        [Fact]
        public void StockTargets_AndInjectedFields_Exist()
        {
            Assert.NotNull(AccessTools.DeclaredMethod(typeof(VesselPrecalculate), "FixedUpdate", Type.EmptyTypes));
            Assert.NotNull(AccessTools.DeclaredMethod(typeof(OrbitRendererBase), "DrawNodes", Type.EmptyTypes));
            Assert.NotNull(AccessTools.DeclaredMethod(typeof(FlightGlobals), "SetVesselTarget"));
            Assert.NotNull(AccessTools.DeclaredMethod(typeof(MapNode), "NodeUpdate", Type.EmptyTypes));

            Assert.Equal(typeof(double), AccessTools.DeclaredField(typeof(VesselPrecalculate), "fDeltaTimeRecip").FieldType);
            Assert.Equal(typeof(bool), AccessTools.DeclaredField(typeof(VesselPrecalculate), "correctDriftThisFrame").FieldType);
            Assert.Equal(typeof(bool), AccessTools.DeclaredField(typeof(VesselPrecalculate), "firstStatsRunComplete").FieldType);
            Assert.Equal(typeof(bool), AccessTools.DeclaredField(typeof(OrbitRendererBase), "nodesAttached").FieldType);
            foreach (string name in new[] { "objectNode", "ascNode", "descNode", "apNode", "peNode" })
                Assert.Equal(typeof(MapNode), AccessTools.DeclaredField(typeof(OrbitRendererBase), name).FieldType);
        }

        [Fact]
        public void StockDrawModeOrder_IsTheOneTheSkipCompares()
        {
            Assert.True(DrawIcons.NONE < DrawIcons.OBJ);
            Assert.True(DrawIcons.OBJ < DrawIcons.OBJ_PE_AP);
            Assert.True(DrawIcons.OBJ_PE_AP < DrawIcons.ALL);
        }

        [Fact]
        public void PatchClasses_TargetTheNamedStockMethods()
        {
            AssertPatch(typeof(GhostPrecalcFastPathPatch), typeof(VesselPrecalculate), "FixedUpdate");
            AssertPatch(typeof(GhostOrbitNodeSkipPatch), typeof(OrbitRendererBase), "DrawNodes");
            AssertPatch(typeof(GhostTargetPosVelRefreshPatch), typeof(FlightGlobals), "SetVesselTarget");
        }

        private static void AssertPatch(Type patch, Type target, string method)
        {
            var attr = (HarmonyPatch)Attribute.GetCustomAttribute(patch, typeof(HarmonyPatch));
            Assert.NotNull(attr);
            Assert.Equal(target, attr.info.declaringType);
            Assert.Equal(method, attr.info.methodName);
        }
    }
}
