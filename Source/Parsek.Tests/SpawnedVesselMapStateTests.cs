using System;
using System.Globalization;
using System.IO;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// V's Steam Mun watch of 2026-12-01 (todo FAR-WATCH-PENDING-END-SPAWN-NO-MAP-LINE and
    /// SPAWNED-VESSEL-NO-MAP-ICON-AFTER-SWITCH): the held ghost's map vessel past its end while
    /// the warp-deferred spawn waited, and the spawned vessel's map icon after the switch made
    /// in map view.
    /// </summary>
    [Collection("Sequential")]
    public class SpawnedVesselMapStateTests
    {
        // ------------------------------------------------------------ pending end spawn park

        // catches: the map vessel kept for a pending end spawn left with its segment bounds
        // past the end (the Mun watch: bounds [60949.4, 60969.2], spawn at 61363.4, no line
        // or icon in between), parked before the end, or parked for a loop replay.
        [Theory]
        [InlineData(true, false, 60969.18, 60969.18, true)]
        [InlineData(true, false, 61338.0, 60969.18, true)]
        [InlineData(true, false, 60954.3, 60969.18, false)]
        [InlineData(false, false, 61338.0, 60969.18, false)]
        [InlineData(true, true, 61338.0, 60969.18, false)]
        [InlineData(true, false, double.NaN, 60969.18, false)]
        [InlineData(true, false, 61338.0, double.NaN, false)]
        public void PendingEndSpawnMapPark_OnlyPastTheEnd(bool retained, bool loop, double effUT, double endUT,
            bool want)
        {
            Assert.Equal(want, ParsekPlaybackPolicy.DecidePendingEndSpawnMapPark(retained, loop, effUT, endUT));
        }

        // catches: the no-segment arm deciding the end-spawn park after the terminal fallback
        // (the fallback would keep the bounds) or not parking it with its own context.
        [Fact]
        public void SourceGate_NoSegmentArmParksAPendingEndSpawn()
        {
            string src = Read("Ghost/GhostMapPresence.FlightMapLifecycle.cs");
            string arm = Body(src, "internal static void ResolveFlightMapNoSegmentArm(");
            int decide = arm.IndexOf("ParsekPlaybackPolicy.DecidePendingEndSpawnMapPark(", StringComparison.Ordinal);
            int park = arm.IndexOf("GhostMapPresence.ParkRetainedGhostOnTerminalOrbit(", StringComparison.Ordinal);
            int fallback = arm.IndexOf("ParsekPlaybackPolicy.TryResolveTerminalFallbackMapOrbitUpdate(",
                StringComparison.Ordinal);
            Assert.True(decide >= 0 && decide < park && park < fallback,
                "the end-spawn park must be decided and applied before the terminal fallback");
            Assert.Contains("ParkContextPendingEndSpawn", arm);
            Assert.Contains("bool parkHold = continuationHold || endSpawnPark;", arm);
        }

        // ------------------------------------------------------------ switch made in map view

        // catches: a switch in map view leaving the new active vessel's icon hidden (stock's
        // AttachPatchedConicsSolver below patched conics sets drawNodes false), a refresh
        // outside map view, on a ghost or the drone, or one that fights stock's patched-conic
        // branch (drawMode OFF is stock's own choice there).
        [Theory]
        [InlineData(true, true, false, false, false, false, (int)MapViewSwitchRendererAction.Restore, true, false, "nodes-hidden-by-switch")]
        [InlineData(true, true, false, false, false, true, (int)MapViewSwitchRendererAction.Restore, true, true, "nodes-hidden-by-switch")]
        [InlineData(true, true, false, false, true, true, (int)MapViewSwitchRendererAction.Restore, false, true, "line-off")]
        [InlineData(true, true, false, false, true, false, (int)MapViewSwitchRendererAction.None, false, false, "already-drawn")]
        [InlineData(true, true, false, true, true, true, (int)MapViewSwitchRendererAction.None, false, false, "patched-conics")]
        [InlineData(false, true, false, false, false, false, (int)MapViewSwitchRendererAction.None, false, false, "map-off")]
        [InlineData(true, true, true, false, false, false, (int)MapViewSwitchRendererAction.None, false, false, "ghost-or-drone")]
        [InlineData(true, false, false, false, false, false, (int)MapViewSwitchRendererAction.None, false, false, "no-renderer")]
        public void MapViewSwitch_RestoresWhatMapEntryWouldSet(bool map, bool renderer, bool ghost, bool patched,
            bool drawNodes, bool modeOff, int want, bool wantNodes, bool wantMode, string wantReason)
        {
            var action = MapViewSwitchRenderState.Decide(map, renderer, ghost, patched, drawNodes, modeOff,
                out bool nodes, out bool mode, out string reason);
            Assert.Equal((MapViewSwitchRendererAction)want, action);
            Assert.Equal(wantNodes, nodes);
            Assert.Equal(wantMode, mode);
            Assert.Equal(wantReason, reason);
        }

        // catches: the lane's greppable line reworded or culture-dependent.
        [Fact]
        public void MapViewSwitch_LineIsStableUnderAnyCulture()
        {
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                string line = MapViewSwitchRenderState.FormatLine(3691088057u, "P1",
                    MapViewSwitchRendererAction.Restore, "nodes-hidden-by-switch", false, true,
                    "REDRAW_AND_RECALCULATE", "REDRAW_AND_RECALCULATE", false, "OBJ", "onVesselChange");
                Assert.Equal("Map view switch: active vessel map state pid=3691088057 vessel='P1' action=Restore "
                    + "reason=nodes-hidden-by-switch drawNodes=False->True drawMode=REDRAW_AND_RECALCULATE->"
                    + "REDRAW_AND_RECALCULATE patchedConics=False drawIcons=OBJ context=onVesselChange", line);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }

        // catches: the refresh not wired into the onVesselChange handler, or wired after the
        // restore-coroutine early return (a switch during a restore would keep the hidden icon).
        [Fact]
        public void SourceGate_SwitchCompleteRefreshesTheMapState()
        {
            string src = Read("Controllers/ParsekFlight.SwitchContinuation.cs");
            string handler = Body(src, "internal void OnVesselSwitchComplete(Vessel newVessel)");
            int refresh = handler.IndexOf("MapViewSwitchRenderState.ApplyAfterVesselChange(newVessel",
                StringComparison.Ordinal);
            int restoring = handler.IndexOf("if (restoringActiveTree)", StringComparison.Ordinal);
            Assert.True(refresh >= 0 && refresh < restoring,
                "the map-view refresh must run before the restore-coroutine early return");
        }

        private static string Read(string rel)
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek"));
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar))));
        }

        private static string Body(string src, string signature)
        {
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "missing " + signature);
            int brace = src.IndexOf('{', start);
            int depth = 0;
            for (int i = brace; i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                        return src.Substring(start, i - start + 1);
                }
            }
            return src.Substring(start);
        }
    }
}
