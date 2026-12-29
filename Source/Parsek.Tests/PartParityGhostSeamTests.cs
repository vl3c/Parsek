using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Part parity P9 X2 (design-part-ghost-parity.md, Appendix G.7 and "X2 as built"): the
    /// ghost and recorder seams the burst and dust cases read. None changes what a player sees;
    /// each cell pins either a pure value equal to today's inline one, or that the seam is inert
    /// until a test arms it.
    /// </summary>
    [Collection("Sequential")]
    public class PartParityGhostSeamTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public PartParityGhostSeamTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GhostTransientFxRecord.Disarm();
        }

        public void Dispose()
        {
            GhostTransientFxRecord.Disarm();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static string Root() => SyntheticRecordingTests.ResolveProjectRoot();

        private static string Read(params string[] parts)
            => PartParityStateRulesTests.StripComments(File.ReadAllText(Path.Combine(
                new[] { Root(), "Source", "Parsek" }.Concat(parts).ToArray())));

        private static string Body(string text, string signature)
        {
            string body = PartParityStateRulesTests.MethodBody(text, signature);
            Assert.True(body != null, signature + " moved; this cell is vacuous");
            return body;
        }

        #region PartEvent builders (G.2.1)

        [Fact]
        public void BuildDecoupledPartEvent_IsTheEventTheRecordersWrote()
        {
            PartEvent e = FlightRecorder.BuildDecoupledPartEvent(4242u, "radialDecoupler", 123.5);
            Assert.Equal(123.5, e.ut);
            Assert.Equal(4242u, e.partPersistentId);
            Assert.Equal(PartEventType.Decoupled, e.eventType);
            Assert.Equal("radialDecoupler", e.partName);
            Assert.Equal(0f, e.value);
            Assert.Equal(0, e.moduleIndex);
        }

        [Fact]
        public void BuildDecoupledPartEvent_NullName_ReadsUnknown()
        {
            Assert.Equal("unknown", FlightRecorder.BuildDecoupledPartEvent(1u, null, 0.0).partName);
        }

        [Theory]
        [InlineData(PartEventType.Destroyed)]
        [InlineData(PartEventType.ParachuteDestroyed)]
        public void BuildDestroyedPartEvent_CarriesTheClassifiedDeath(PartEventType death)
        {
            PartEvent e = FlightRecorder.BuildDestroyedPartEvent(77u, "fuelTank", 9.25, death);
            Assert.Equal(9.25, e.ut);
            Assert.Equal(77u, e.partPersistentId);
            Assert.Equal(death, e.eventType);
            Assert.Equal("fuelTank", e.partName);
            Assert.Equal(0f, e.value);
            Assert.Equal(0, e.moduleIndex);
            Assert.Equal("unknown", FlightRecorder.BuildDestroyedPartEvent(77u, null, 9.25, death).partName);
        }

        [Fact]
        public void BuildDestroyedPartEvent_WithClassifyPartDeath_MatchesTheDieHandlersChain()
        {
            // A canopy out when the part dies is a ParachuteDestroyed; anything else Destroyed.
            var states = new Dictionary<uint, int> { [5u] = 2 };
            PartEventType chute = FlightRecorder.ClassifyPartDeath(5u, true, states);
            Assert.Equal(PartEventType.ParachuteDestroyed,
                FlightRecorder.BuildDestroyedPartEvent(5u, "parachuteSingle", 1.0, chute).eventType);
            PartEventType plain = FlightRecorder.ClassifyPartDeath(6u, false, states);
            Assert.Equal(PartEventType.Destroyed,
                FlightRecorder.BuildDestroyedPartEvent(6u, "fuelTank", 1.0, plain).eventType);
        }

        // A decouple or death event built in place. In the two recorder files the die handler's
        // classified type is the local evtType, so there that name counts too.
        private const string InlineDecoupleOrDeath =
            @"new\s+PartEvent\s*\{[^}]*eventType\s*=\s*PartEventType\.(Decoupled|Destroyed|ParachuteDestroyed)\b";
        private const string InlineInRecorder =
            @"new\s+PartEvent\s*\{[^}]*eventType\s*=\s*(PartEventType\.(Decoupled|Destroyed|ParachuteDestroyed)|evtType)\b";

        /// <summary>The text with the two builders' own bodies cut out (they ARE the construction).</summary>
        private static string WithoutBuilders(string text)
        {
            foreach (string sig in new[] { "internal static PartEvent BuildDecoupledPartEvent(",
                                           "internal static PartEvent BuildDestroyedPartEvent(" })
            {
                string body = PartParityStateRulesTests.MethodBody(text, sig);
                if (body != null) text = text.Replace(body, "{}");
            }
            return text;
        }

        [Fact]
        public void BothRecorders_BuildDecoupleAndDeathEventsThroughTheBuilders()
        {
            string fr = Read("Recording", "FlightRecorder.PartEvents.cs");
            string bg = Read("Recording", "BackgroundRecorder.GameEventHandlers.cs");
            Assert.Matches(InlineDecoupleOrDeath, fr);   // the builder itself: the cut below is not vacuous
            Assert.DoesNotMatch(InlineInRecorder, WithoutBuilders(fr));
            Assert.DoesNotMatch(InlineInRecorder, bg);

            Assert.Contains("PartEvents.Add(BuildDestroyedPartEvent(\n                p.persistentId, p.partInfo?.name, Planetarium.GetUniversalTime(), evtType));",
                Body(fr, "private void OnPartDie(Part p)").Replace("\r\n", "\n"));
            Assert.Contains("var evtType = JointWeld.DeathEvent(p.persistentId, ClassifyPartDeathWithRealChute(\n                p.persistentId, hasChute, parachuteStates, hasRealChute, realChuteCanopyStates));",
                Body(fr, "private void OnPartDie(Part p)").Replace("\r\n", "\n"));
            Assert.Contains("PartEvents.Add(BuildDecoupledPartEvent(",
                Body(fr, "internal void RecordJointBreakDecoupledEvent("));
            Assert.Contains("PartEvents.Add(BuildDecoupledPartEvent(partPid, partName, ut));",
                Body(fr, "internal int RecordFallbackDecoupleEvent("));

            string bgDie = Body(bg, "internal void OnBackgroundPartDie(");
            Assert.Contains("FlightRecorder.ClassifyPartDeathWithRealChute(", bgDie);
            Assert.Contains("treeRec.PartEvents.Add(FlightRecorder.BuildDestroyedPartEvent(", bgDie);
            Assert.Contains("treeRec.PartEvents.Add(FlightRecorder.BuildDecoupledPartEvent(",
                Body(bg, "internal void OnBackgroundPartJointBreak("));

            // The recorders hand the builders the same reads: the joint child, its name, the UT.
            foreach (string text in new[] { fr, bg })
            {
                foreach (Match m in Regex.Matches(text, @"BuildDecoupledPartEvent\(\s*joint\.Child[^;]*;"))
                    Assert.Matches(@"^BuildDecoupledPartEvent\(\s*joint\.Child\.persistentId,\s*joint\.Child\.partInfo\?\.name,\s*jointBreakUT\)\);$", m.Value);
                foreach (Match m in Regex.Matches(text, @"Add\((?:FlightRecorder\.)?BuildDestroyedPartEvent\([^;]*;"))
                    Assert.Matches(@"BuildDestroyedPartEvent\(\s*p\.persistentId,\s*p\.partInfo\?\.name,\s*Planetarium\.GetUniversalTime\(\),\s*evtType\)\);$", m.Value);
            }
            Assert.Equal(2, Regex.Matches(fr, @"\bBuildDecoupledPartEvent\(").Count - 1);  // minus the declaration
            Assert.Equal(1, Regex.Matches(bg, @"\bBuildDecoupledPartEvent\(").Count);
            Assert.Equal(1, Regex.Matches(fr, @"\bBuildDestroyedPartEvent\(").Count - 1);
            Assert.Equal(1, Regex.Matches(bg, @"\bBuildDestroyedPartEvent\(").Count);
        }

        [Fact]
        public void NoProductionFile_BuildsADecoupleOrDeathEventInline()
        {
            // In-game tests author fixture events by hand; every production writer goes through
            // the builders, so the part parity burst driver (X4) cannot drift from the recorders.
            var offenders = new List<string>();
            string src = Path.Combine(Root(), "Source", "Parsek");
            foreach (string file in Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories))
            {
                string rel = file.Substring(src.Length + 1).Replace('\\', '/');
                if (rel.StartsWith("InGameTests/", StringComparison.Ordinal)) continue;
                string raw = SourceTextCache.ReadAllText(file);
                if (!SourceScanText.HoldsAny(raw, "PartEventType.")) continue;
                string text = WithoutBuilders(PartParityStateRulesTests.StripComments(raw));
                if (Regex.IsMatch(text, InlineDecoupleOrDeath)) offenders.Add(rel);
            }
            Assert.True(offenders.Count == 0, string.Join("\n", offenders));
        }

        [Fact]
        public void ThePin_CatchesAnInlineDecoupleOrDeathEvent()
        {
            Assert.Matches(InlineDecoupleOrDeath,
                "x.Add(new PartEvent { ut = u, partPersistentId = p, eventType = PartEventType.Decoupled, partName = n });");
            Assert.Matches(InlineInRecorder,
                "x.Add(new PartEvent\n{\n ut = u,\n eventType = evtType,\n partName = n\n});");
            Assert.Matches(InlineDecoupleOrDeath,
                "x.Add(new PartEvent\n{\n ut = u,\n eventType = PartEventType.ParachuteDestroyed\n});");
            Assert.DoesNotMatch(InlineDecoupleOrDeath,
                "x.Add(new PartEvent { ut = u, eventType = PartEventType.EngineIgnited });");
        }

        #endregion

        #region TerminalExplosionPower

        [Theory]
        [InlineData(0f, 0.0)]
        [InlineData(-3f, 0.0)]
        [InlineData(5f, 0.25)]
        [InlineData(10f, 0.5)]
        [InlineData(20f, 1.0)]
        [InlineData(45f, 1.0)]
        public void TerminalExplosionPower_IsTheLengthOverTwentyClamped(float length, double expected)
        {
            Assert.Equal(expected, GhostPlaybackEngine.TerminalExplosionPower(length), 6);
        }

        [Fact]
        public void TerminalExplosionPower_EqualsTheOldInlineValueBitForBit()
        {
            for (int i = -40; i <= 800; i++)
            {
                float length = i * 0.0625f;
                double old = Mathf.Clamp01(length / GhostAudioPresets.VesselLengthPowerDivisor);
                Assert.Equal(old, GhostPlaybackEngine.TerminalExplosionPower(length));
            }
            Assert.True(double.IsNaN(GhostPlaybackEngine.TerminalExplosionPower(float.NaN)));
        }

        [Fact]
        public void PlayDestroyedExplosion_ReadsTerminalExplosionPower()
        {
            string body = Body(Read("Ghost", "GhostPlaybackEngine.SpawnDestroy.cs"),
                "private void PlayDestroyedExplosion(");
            Assert.Contains("double power = TerminalExplosionPower(vesselLength);", body);
            Assert.DoesNotContain("VesselLengthPowerDivisor", body);
        }

        #endregion

        #region Launch dust frame body

        // DriveLaunchDustFrame reaches the raycasts and the particle systems only through
        // [MethodImpl(NoInlining)] helpers, which a ghost with no lit surface-FX engine (or no ghost
        // object) never enters; the Windows .NET host still refuses the body on entry when a
        // callee it inlines names a Unity native, so these stay mono-carried like before.

        private static GhostPlaybackState DustState(bool litSurfaceFx)
        {
            return new GhostPlaybackState
            {
                vesselName = "Dust",
                engineInfos = new Dictionary<ulong, EngineGhostInfo>
                {
                    [1] = new EngineGhostInfo
                    {
                        currentPower = litSurfaceFx ? 1f : 0f,
                        surfaceFx = new GhostSurfaceFxSource { maxDistance = 30f, falloff = 1.7f },
                    },
                },
            };
        }

        [UnityEntryFact]
        public void DriveLaunchDustFrame_NoLitSurfaceFxEngine_BuildsNothingAndLogsOnce()
        {
            var state = DustState(litSurfaceFx: false);
            int count = 0;
            GhostPlaybackEngine.DriveLaunchDustFrame(3, state, ref count);
            GhostPlaybackEngine.DriveLaunchDustFrame(3, state, ref count);
            Assert.Equal(0, count);
            Assert.Null(state.launchDustInfo);
            Assert.Single(logLines.Where(l => l.Contains("[GhostVisual]")
                && l.Contains("Launch dust ghost #3 \"Dust\": none (no lit engine with a surface effect)")));
        }

        [UnityEntryFact]
        public void DriveLaunchDustFrame_LitEngineButNoGhostObject_BuildsNothing()
        {
            var state = DustState(litSurfaceFx: true);
            int count = 0;
            GhostPlaybackEngine.DriveLaunchDustFrame(4, state, ref count);
            Assert.Equal(0, count);
            Assert.Null(state.launchDustInfo);
            Assert.Contains(logLines, l => l.Contains("Launch dust ghost #4") && l.Contains("none ("));
        }

        [UnityEntryFact]
        public void DriveLaunchDustFrame_AnEmptyDustRecord_DrivesToZeroWithoutAnEmitter()
        {
            var state = DustState(litSurfaceFx: false);
            state.launchDustInfo = new LaunchDustInfo { lastIntensity = 0.7f };
            int count = 0;
            GhostPlaybackEngine.DriveLaunchDustFrame(5, state, ref count);
            Assert.Equal(0f, state.launchDustInfo.lastIntensity);
            Assert.Null(state.launchDustInfo.terrain);
        }

        [Fact]
        public void UpdateLaunchDust_EndsInTheFrameBodyWithTheGhostsOwnInputs()
        {
            string text = Read("Ghost", "GhostPlaybackEngine.LaunchDust.cs");
            string body = Body(text, "private void UpdateLaunchDust(");
            Assert.Matches(@"DriveLaunchDustFrame\(recIdx, state, ref frameLazyReentryBuildCount\);\s*\}$", body);
            string frame = Body(text, "internal static void DriveLaunchDustFrame(");
            Assert.DoesNotContain("frameLazyReentryBuildCount", frame);
            // The cheapest gate first, then the raycasts, then the build: a frame that raises no
            // terrain dust (the pad, nothing within reach, a skip) builds nothing.
            int demand = frame.IndexOf("GhostPlaybackLogic.HasLaunchDustDemand(", StringComparison.Ordinal);
            int trace = frame.IndexOf("TraceLaunchDustSources(", StringComparison.Ordinal);
            int zero = frame.IndexOf("if (skip != null || (terrainScale <= 0f && waterScale <= 0f))", StringComparison.Ordinal);
            int surface = frame.IndexOf("DriveLaunchDustSurface(", StringComparison.Ordinal);
            Assert.True(demand >= 0 && demand < trace && trace < zero && zero < surface);
            Assert.Equal(2, Regex.Matches(frame, @"DriveLaunchDustSurface\(").Count);
            // A surface at zero strength stops its emitter before any build.
            string one = Body(text, "private static void DriveLaunchDustSurface(");
            int zeroStrength = one.IndexOf("if (fxScale <= 0f)", StringComparison.Ordinal);
            Assert.True(zeroStrength >= 0
                && zeroStrength < one.IndexOf("GhostVisualBuilder.TryBuildLaunchDust(", StringComparison.Ordinal));
            Assert.Contains("lazyBuildCount >= GhostPlayback.MaxLazyReentryBuildsPerFrame", one);
            // Each engine casts its own thrust axis for its own reach on stock's layers, classified
            // by stock's rule; a pad hit is counted and raises no dust.
            Assert.Equal(0x40008000, GhostPlaybackLogic.LaunchDustSurfaceLayerMask);
            string probe = Body(text, "private static string TraceLaunchDustSources(");
            Assert.Contains("Physics.Raycast(pos, fwd, out RaycastHit rh, src.maxDistance,", probe);
            Assert.Contains("GhostPlaybackLogic.LaunchDustSurfaceLayerMask", probe);
            Assert.Contains("CompareTag(GhostPlaybackLogic.LaunchpadFxTag)", probe);
            Assert.Contains("GhostPlaybackLogic.ClassifySurfaceFxRay(", probe);
            // A pad hit raises the pad's own smoke (stock's LaunchPadFX.AddFX) and never reaches
            // a dust aggregate.
            int pad = probe.IndexOf("if (kind == LaunchDustSurface.Launchpad)", StringComparison.Ordinal);
            int padContinue = probe.IndexOf("continue;", pad, StringComparison.Ordinal);
            Assert.True(pad >= 0 && padContinue > pad);
            string padBranch = probe.Substring(pad, padContinue - pad);
            Assert.Contains("padHits++;", padBranch);
            Assert.Contains("pad.AddFX(scaled);", padBranch);
            Assert.True(padContinue < probe.IndexOf("terrain.Add(", StringComparison.Ordinal));
            // No log call in the frame body itself (the build throttle's is in the surface step);
            // the dust line is built only on a change of what the dust does.
            Assert.Empty(Regex.Matches(frame, @"ParsekLog\.").Cast<Match>());
            Assert.Single(Regex.Matches(one, @"ParsekLog\.").Cast<Match>());
            string log = Body(text, "private static void LogLaunchDustOnChange(");
            int unchanged = log.IndexOf("if (signature == state.launchDustLogSignature) return;", StringComparison.Ordinal);
            Assert.True(unchanged >= 0 && unchanged < log.IndexOf("ParsekLog.VerboseRateLimited(", StringComparison.Ordinal));
            Assert.DoesNotContain("UpdateLaunchDust(", Read("Ghost", "GhostPlaybackEngine.ReentryFx.cs"));
        }

        #endregion

        #region Transient FX record

        [Fact]
        public void Record_Unarmed_NotesNothing()
        {
            Assert.False(GhostTransientFxRecord.IsArmed);
            GhostTransientFxRecord.Note(GhostTransientFxKind.PartPuff, Vector3.one, double.NaN, 2f, null);
            Assert.Empty(GhostTransientFxRecord.Entries);
            Assert.DoesNotContain(logLines, l => l.Contains("[TransientFx]"));
        }

        [Fact]
        public void Record_Armed_KeepsEveryStartInOrder()
        {
            GhostTransientFxRecord.Arm();
            GhostTransientFxRecord.Note(GhostTransientFxKind.StockExplosion, new Vector3(1f, 2f, 3f), 0.75, float.NaN, null);
            GhostTransientFxRecord.Note(GhostTransientFxKind.CustomExplosion, new Vector3(4f, 5f, 6f), double.NaN, 12f, null);
            GhostTransientFxRecord.Note(GhostTransientFxKind.PartPuff, new Vector3(7f, 8f, 9f), double.NaN, 1.5f, null);

            var e = GhostTransientFxRecord.Entries;
            Assert.Equal(3, e.Count);
            Assert.Equal(new[] { 0, 1, 2 }, e.Select(x => x.Sequence));
            Assert.Equal(new[] { GhostTransientFxKind.StockExplosion, GhostTransientFxKind.CustomExplosion,
                GhostTransientFxKind.PartPuff }, e.Select(x => x.Kind));
            Assert.Equal(new Vector3(4f, 5f, 6f), e[1].Position);
            Assert.Equal(0.75, e[0].Power);
            Assert.True(float.IsNaN(e[0].Size));
            Assert.True(double.IsNaN(e[1].Power));
            Assert.Equal(12f, e[1].Size);
            Assert.Equal(1.5f, e[2].Size);
            Assert.Contains(logLines, l => l.Contains("[TransientFx]") && l.Contains("Transient FX #1 CustomExplosion at (4.00,5.00,6.00)")
                && l.Contains("size=12") && l.Contains("object=no"));
        }

        [Fact]
        public void Record_IsReadOnlyToItsReaders()
        {
            GhostTransientFxRecord.Arm();
            GhostTransientFxRecord.Note(GhostTransientFxKind.PartPuff, Vector3.zero, double.NaN, 1f, null);
            var list = (IList<GhostTransientFxEntry>)GhostTransientFxRecord.Entries;
            Assert.True(list.IsReadOnly);
            Assert.Throws<NotSupportedException>(() => list.Add(default(GhostTransientFxEntry)));
            Assert.Throws<NotSupportedException>(() => list.RemoveAt(0));
            Assert.Throws<NotSupportedException>(() => list[0] = default(GhostTransientFxEntry));
            Assert.Single(GhostTransientFxRecord.Entries);
        }

        [Fact]
        public void Record_ArmOpensAFreshRecord_DisarmDropsIt()
        {
            GhostTransientFxRecord.Arm();
            GhostTransientFxRecord.Note(GhostTransientFxKind.PartPuff, Vector3.zero, double.NaN, 1f, null);
            var first = GhostTransientFxRecord.Entries;
            GhostTransientFxRecord.Arm();
            Assert.Empty(GhostTransientFxRecord.Entries);
            Assert.Single(first);   // an earlier reader's view is not cleared under it
            Assert.Contains(logLines, l => l.Contains("Transient FX record re-armed (dropped 1 entries)"));
            GhostTransientFxRecord.Note(GhostTransientFxKind.PartPuff, Vector3.zero, double.NaN, 1f, null);
            Assert.Equal(0, GhostTransientFxRecord.Entries[0].Sequence);
            GhostTransientFxRecord.Disarm();
            Assert.False(GhostTransientFxRecord.IsArmed);
            Assert.Empty(GhostTransientFxRecord.Entries);
            Assert.Contains(logLines, l => l.Contains("Transient FX record disarmed after 1 entries"));
        }

        [Fact]
        public void TryTriggerStockExplosionFx_NotesAQueuedExplosionWithItsPower()
        {
            GhostTransientFxRecord.Arm();
            var exploded = new List<double>();
            bool ok = GhostVisualBuilder.TryTriggerStockExplosionFx(
                new Vector3(10f, 20f, 30f), 0.4, out string failure,
                isFxMongerAvailable: () => true, explode: (p, pw) => exploded.Add(pw));
            Assert.True(ok);
            Assert.Null(failure);
            Assert.Equal(new[] { 0.4 }, exploded);
            var e = Assert.Single(GhostTransientFxRecord.Entries);
            Assert.Equal(GhostTransientFxKind.StockExplosion, e.Kind);
            Assert.Equal(new Vector3(10f, 20f, 30f), e.Position);
            Assert.Equal(0.4, e.Power);
            Assert.Null(e.Object);
        }

        [Fact]
        public void TryTriggerStockExplosionFx_NotesNothingItDidNotStart()
        {
            GhostTransientFxRecord.Arm();
            Assert.False(GhostVisualBuilder.TryTriggerStockExplosionFx(
                Vector3.zero, 1.0, out string unavailable, isFxMongerAvailable: () => false,
                explode: (p, pw) => { }));
            Assert.Equal("no live FXMonger instance", unavailable);
            Assert.False(GhostVisualBuilder.TryTriggerStockExplosionFx(
                Vector3.zero, 1.0, out string threw, isFxMongerAvailable: () => true,
                explode: (p, pw) => throw new InvalidOperationException("boom")));
            Assert.Equal("boom", threw);
            Assert.Empty(GhostTransientFxRecord.Entries);
        }

        [Fact]
        public void TryTriggerStockExplosionFx_Unarmed_StillQueuesExactlyAsBefore()
        {
            var exploded = new List<double>();
            Assert.True(GhostVisualBuilder.TryTriggerStockExplosionFx(
                Vector3.zero, 0.9, out string failure, isFxMongerAvailable: () => true,
                explode: (p, pw) => exploded.Add(pw)));
            Assert.Null(failure);
            Assert.Equal(new[] { 0.9 }, exploded);
            Assert.Empty(GhostTransientFxRecord.Entries);
        }

        [Fact]
        public void StockExplosionCopy_PicksThePrefabFxMongerWould()
        {
            // FXMonger.LateUpdate: explosions[(int)(Clamp01(power) * (n - 1))].
            Assert.Equal(-1, StockExplosionPrefabCache.ResolvePrefabIndex(0.5, 0));
            Assert.Equal(-1, StockExplosionPrefabCache.ResolvePrefabIndex(double.NaN, 4));
            Assert.Equal(0, StockExplosionPrefabCache.ResolvePrefabIndex(-1.0, 4));
            Assert.Equal(0, StockExplosionPrefabCache.ResolvePrefabIndex(0.2, 4));
            Assert.Equal(1, StockExplosionPrefabCache.ResolvePrefabIndex(0.5, 4));
            Assert.Equal(3, StockExplosionPrefabCache.ResolvePrefabIndex(1.0, 4));
            Assert.Equal(3, StockExplosionPrefabCache.ResolvePrefabIndex(7.0, 4));
            // The same rule the part parity burst driver reads the real side with.
            for (double p = 0.0; p <= 1.0; p += 0.05)
                Assert.Equal(Parsek.TestCommands.PartParityFxRules.FxMongerPrefabIndex(p, 5),
                    StockExplosionPrefabCache.ResolvePrefabIndex(p, 5));
        }

        [Fact]
        public void FallbackExplosions_DrawTheStockCopyFirst()
        {
            // Every place that used to draw the hand-built explosion when FXMonger could not be
            // used now goes through the fallback, which tries the kept stock copy first.
            string fx = Read("Ghost", "GhostVisualBuilder.TransientFx.cs");
            string fallback = Body(fx, "internal static GameObject SpawnFallbackExplosionFx(");
            int stockCopy = fallback.IndexOf("StockExplosionPrefabCache.TrySpawn(", StringComparison.Ordinal);
            Assert.True(stockCopy >= 0 && stockCopy
                < fallback.IndexOf("SpawnExplosionFx(worldPosition, vesselLength, power)", StringComparison.Ordinal));
            Assert.Contains("GhostVisualBuilder.SpawnFallbackExplosionFx(worldPos, power, vesselLength);",
                Read("Ghost", "GhostPlaybackEngine.SpawnDestroy.cs"));
            Assert.Contains("GhostVisualBuilder.SpawnFallbackExplosionFx(worldPos, power, vesselLength);",
                Read("Controllers", "ParsekKSC.cs"));
            Assert.Contains("GhostVisualBuilder.SpawnFallbackExplosionFx(pos, power, len)",
                Read("Ghost", "GhostPlaybackLogic.Audio.cs"));
            // The hand-built one is called only from the fallback.
            int direct = 0;
            string src = Path.Combine(Root(), "Source", "Parsek");
            foreach (string file in Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories))
            {
                string raw = SourceTextCache.ReadAllText(file);
                if (!SourceScanText.HoldsAny(raw, "SpawnExplosionFx(")) continue;
                direct += Regex.Matches(PartParityStateRulesTests.StripComments(raw),
                    @"\bSpawnExplosionFx\(").Count;
            }
            Assert.Equal(2, direct);   // its declaration and the fallback's last resort
            // Flight-ready keeps the copies.
            Assert.Contains("StockExplosionPrefabCache.CaptureFrom(GhostVisualBuilder.ResolveLiveFxMonger());",
                Read("Controllers", "ParsekFlight.cs"));
        }

        [Fact]
        public void ParseksOwnEffects_AreNotedWithTheirObjectBeforeTheyAreReturned()
        {
            string text = Read("Ghost", "GhostVisualBuilder.TransientFx.cs");
            Assert.Matches(@"GhostTransientFxRecord\.Note\(\s*GhostTransientFxKind\.CustomExplosion, worldPosition, usedPower, vesselLength, obj\);\s*return obj;\s*\}$",
                Body(text, "internal static GameObject SpawnExplosionFx("));
            // The part puff is deleted: nothing notes the PartPuff kind any more.
            Assert.DoesNotContain("GhostTransientFxKind.PartPuff", PartParityStateRulesTests.StripComments(text));
            Assert.Matches(@"GhostTransientFxRecord\.Note\(\s*GhostTransientFxKind\.StockCopyExplosion, worldPosition, power, vesselLength, blast\);\s*return blast;",
                Body(text, "internal static GameObject SpawnFallbackExplosionFx("));
            Assert.Matches(@"GhostTransientFxRecord\.Note\(\s*GhostTransientFxKind\.DecoupleBurst, root\.transform\.position, double\.NaN, copied, root\);\s*return root;\s*\}$",
                Body(text, "internal static GameObject SpawnDecoupleBurstFx("));
            // The stock water splash (P9 Y6) is noted after FXMonger.Splash took it, with no object.
            Assert.Matches(@"GhostTransientFxRecord\.Note\(\s*GhostTransientFxKind\.StockSplash, worldPosition, howHard, float\.NaN, null\);\s*failureReason = null;\s*return true;",
                Body(text, "internal static bool TryTriggerStockSplashFx("));
            // Every Note in production is one of these five starts.
            int notes = 0;
            string src = Path.Combine(Root(), "Source", "Parsek");
            foreach (string file in Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories))
            {
                string raw = SourceTextCache.ReadAllText(file);
                if (!SourceScanText.HoldsAny(raw, "GhostTransientFxRecord.Note(")) continue;
                notes += Regex.Matches(PartParityStateRulesTests.StripComments(raw),
                    @"GhostTransientFxRecord\.Note\(").Count;
            }
            Assert.Equal(5, notes);
        }

        [Fact]
        public void ADecoupledEvent_PlaysTheDecouplersStockBurst_NeverThePartPuff()
        {
            // Y4: a joint break draws the decoupler's own FX group or nothing. The destroyed-part
            // fallback owns its own drawing (Y2 territory), so this cell reads the decouple arm only.
            string events = Read("Ghost", "GhostPlaybackLogic.PartEvents.cs");
            string decoupled = Body(events, "private static GhostPartEventOutcome ApplyDecoupledPartEvent(");
            Assert.Contains("SpawnDecoupleBurstForJoint(state, ghost, evt);", decoupled);
            Assert.DoesNotContain("SpawnPartPuff", decoupled);
            Assert.True(decoupled.IndexOf("SpawnDecoupleBurstForJoint(", StringComparison.Ordinal)
                < decoupled.IndexOf("HidePartSubtree(", StringComparison.Ordinal));
            string burst = Body(events, "internal static void SpawnDecoupleBurstForJoint(");
            Assert.DoesNotContain("SpawnPartPuff", burst);
            Assert.Contains("SpawnDecoupleBurstFx(", burst);
        }

        #endregion

        #region Reentry isolation frame

        private static readonly MethodInfo DriveLayers = typeof(GhostPlaybackEngine).GetMethod(
            "DriveReentryLayers", BindingFlags.Instance | BindingFlags.NonPublic);

        private static void Drive(GhostPlaybackEngine engine, ReentryFxInfo info, float intensity)
        {
            Assert.NotNull(DriveLayers);
            DriveLayers.Invoke(engine, new object[]
            {
                info, intensity, Vector3.zero, 7, "Kerbin", 30000.0, 3f, "Probe", null,
            });
        }

        [Fact]
        public void Isolation_Predicates()
        {
            Assert.False(GhostPlaybackEngine.ReentryIsolationHidesFireAndShell(ReentryIsolation.None));
            Assert.True(GhostPlaybackEngine.ReentryIsolationHidesFireAndShell(ReentryIsolation.FireAndShell));
            Assert.True(GhostPlaybackEngine.ReentryIsolationHidesFireAndShell(ReentryIsolation.FireShellAndGlow));
            Assert.Equal(0.8f, GhostPlaybackEngine.ReentryIsolationGlowIntensity(0.8f, ReentryIsolation.None));
            Assert.Equal(0.8f, GhostPlaybackEngine.ReentryIsolationGlowIntensity(0.8f, ReentryIsolation.FireAndShell));
            Assert.Equal(0f, GhostPlaybackEngine.ReentryIsolationGlowIntensity(0.8f, ReentryIsolation.FireShellAndGlow));
        }

        [Fact]
        public void Isolation_UnarmedByDefault_ConsumeIsInert()
        {
            var info = new ReentryFxInfo();
            Assert.Equal(ReentryIsolation.None, info.isolationArmed);
            Assert.False(info.fireHiddenForIsolation);
            Assert.Equal(ReentryIsolation.None, GhostPlaybackEngine.ConsumeReentryIsolation(info, 1));
            Assert.Equal(ReentryIsolation.None, GhostPlaybackEngine.ConsumeReentryIsolation(null, 1));
            Assert.DoesNotContain(logLines, l => l.Contains("Reentry isolation"));
        }

        [Fact]
        public void Isolation_ArmNeedsBuiltReentryFx()
        {
            var state = new GhostPlaybackState { vesselName = "Probe" };
            Assert.False(GhostPlaybackEngine.ArmReentryIsolationForOneFrame(state, ReentryIsolation.FireAndShell));
            Assert.False(GhostPlaybackEngine.ArmReentryIsolationForOneFrame(null, ReentryIsolation.FireAndShell));
            Assert.Contains(logLines, l => l.Contains("Reentry isolation not armed for \"Probe\": no reentry FX built"));
            state.reentryFxInfo = new ReentryFxInfo();
            Assert.True(GhostPlaybackEngine.ArmReentryIsolationForOneFrame(state, ReentryIsolation.FireShellAndGlow));
            Assert.Equal(ReentryIsolation.FireShellAndGlow, state.reentryFxInfo.isolationArmed);
        }

        [Fact]
        public void Isolation_ConsumeAppliesOnce()
        {
            var info = new ReentryFxInfo { isolationArmed = ReentryIsolation.FireAndShell };
            Assert.Equal(ReentryIsolation.FireAndShell, GhostPlaybackEngine.ConsumeReentryIsolation(info, 9));
            Assert.Equal(ReentryIsolation.None, info.isolationArmed);
            Assert.Equal(ReentryIsolation.None, GhostPlaybackEngine.ConsumeReentryIsolation(info, 9));
            Assert.Single(logLines.Where(l => l.Contains("Reentry isolation frame applied to ghost #9: mode=FireAndShell")));
        }

        [Fact]
        public void Isolation_HidesTheFireForOneDrive_AndTheNextDriveRestoresIt()
        {
            var engine = new GhostPlaybackEngine(positioner: null);
            var info = new ReentryFxInfo { isolationArmed = ReentryIsolation.FireAndShell };
            Drive(engine, info, 0.6f);
            Assert.Equal(ReentryIsolation.None, info.isolationArmed);
            Assert.True(info.fireHiddenForIsolation);
            Assert.Contains(logLines, l => l.Contains("Reentry sheath hidden for isolation on ghost #7"));
            Drive(engine, info, 0.6f);
            Assert.False(info.fireHiddenForIsolation);
            Assert.Contains(logLines, l => l.Contains("Reentry sheath restored for isolation on ghost #7"));
            int writes = logLines.Count(l => l.Contains("Reentry sheath"));
            Drive(engine, info, 0.6f);
            Assert.Equal(writes, logLines.Count(l => l.Contains("Reentry sheath")));
        }

        [Fact]
        public void Isolation_TwoFramesInARow_KeepTheFireHiddenUntilTheFirstPlainDrive()
        {
            var engine = new GhostPlaybackEngine(positioner: null);
            var info = new ReentryFxInfo { isolationArmed = ReentryIsolation.FireAndShell };
            Drive(engine, info, 0.6f);
            info.isolationArmed = ReentryIsolation.FireShellAndGlow;
            Drive(engine, info, 0.6f);
            Assert.True(info.fireHiddenForIsolation);
            Assert.Single(logLines.Where(l => l.Contains("Reentry sheath hidden")));
            Drive(engine, info, 0.6f);
            Assert.False(info.fireHiddenForIsolation);
        }

        [Fact]
        public void DriveReentryLayers_ReadsTheIsolationOnlyThroughItsSeam()
        {
            string body = Body(Read("Ghost", "GhostPlaybackEngine.ReentryFx.cs"), "private void DriveReentryLayers(");
            Assert.Contains("ReentryIsolation isolation = ConsumeReentryIsolation(info, recIdx);", body);
            Assert.Contains("float heat = GhostAeroFx.ThermalShare(intensity, info.aeroState);", body);
            Assert.Contains("float glowIntensity = ReentryIsolationGlowIntensity(heat, isolation);", body);
            // Layer A's material writes sit in a NoInlining helper, so this body holds no Unity
            // internalcall a Release JIT could inline (the Windows host throws SecurityException).
            Assert.Contains("if (info.glowMaterials != null && info.glowMaterials.Count > 0)\n                ApplyReentryGlowLayer(info, glowIntensity);",
                body.Replace("\r\n", "\n"));
            string glow = Body(Read("Ghost", "GhostPlaybackEngine.ReentryFx.cs"),
                "private static void ApplyReentryGlowLayer(");
            Assert.Contains("if (glowIntensity <= GhostVisualBuilder.ReentryLayerAThreshold)", glow);
            Assert.Contains("Mathf.InverseLerp(GhostVisualBuilder.ReentryLayerAThreshold, 1f, glowIntensity)", glow);
            Assert.Contains("[MethodImpl(MethodImplOptions.NoInlining)]\n        private static void ApplyReentryGlowLayer(",
                Read("Ghost", "GhostPlaybackEngine.ReentryFx.cs").Replace("\r\n", "\n"));
            Assert.DoesNotContain(".SetColor(", body);
            Assert.DoesNotContain("Graphics.", body);
            Assert.DoesNotContain("ParticleSystem", body);
            // The sheath offer carries the isolation, so the renderer logs it as Isolated.
            Assert.Contains("GhostAeroFxRenderer.OfferSheath(info, state?.ghost, intensity, info.aeroState,", body);
            Assert.Contains("surfaceVel, recIdx, isolateFire);", body);
            // The char is the body, not an effect: it keeps the heat share, not the glow isolation.
            Assert.Contains("GhostPlaybackLogic.ApplyColorChangerCharState(state, heat);", body);
            // Its two readers: layer A, and the glow of heat shield tiles, dark with it.
            Assert.Contains("HeatTiles(info.tiledShip, glowIntensity, surfaceVel);", body);
            Assert.Contains("[MethodImpl(MethodImplOptions.NoInlining)]\n        private static void HeatTiles(",
                Read("Ghost", "GhostPlaybackEngine.ReentryFx.cs").Replace("\r\n", "\n"));
            Assert.Equal(2, Regex.Matches(body, @"\bglowIntensity\b").Count - 1);
        }

        #endregion
    }
}
