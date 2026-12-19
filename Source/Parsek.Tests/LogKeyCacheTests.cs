using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.MapRender;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo MAP-ICON-FRAME-COST: the map passes' per-ghost log lines cache their composed keys
    /// (<see cref="LogKeyCache{TKey}"/>), memoize their on-change state keys, and build their
    /// text only when a line is written. These pin that the cached forms are the same keys and
    /// the same text the call sites built every frame before.
    /// </summary>
    [Collection("Sequential")]
    public class LogKeyCacheTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public LogKeyCacheTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => 1000.0;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static LogKeyCache<uint> NewPidCache(string subsystem = "Sub")
            => new LogKeyCache<uint>(subsystem, p => "line-" + p.ToString(CultureInfo.InvariantCulture));

        private struct Inputs : IEquatable<Inputs>
        {
            public int A;
            public string B;

            public bool Equals(Inputs other) => A == other.A && string.Equals(B, other.B, StringComparison.Ordinal);
        }

        // ---------- LogKeyCache ---------------------------------------------------

        [Fact]
        public void Get_IsTheComposedKey_BuiltOnce()
        {
            var cache = NewPidCache();
            string first = cache.Get(42u);
            Assert.Equal(ParsekLog.ComposeKey("Sub", "line-42"), first);
            Assert.Same(first, cache.Get(42u));
            Assert.Equal(1, cache.Count);
        }

        [Fact]
        public void Get_NullKey_ComposesWithoutCaching()
        {
            var cache = new LogKeyCache<string>("Sub", id => "rec-" + id);
            Assert.Equal("Sub|rec-", cache.Get(null));
            Assert.Equal(0, cache.Count);
        }

        [Fact]
        public void Get_TheCachedKey_IsTheSameRateLimitEntryAsTheStringForm()
        {
            var cache = NewPidCache();
            ParsekLog.VerboseRateLimited("Sub", "line-7", "first", 5.0);
            ParsekLog.VerboseRateLimitedComposed("Sub", cache.Get(7u), 0, _ => "second", 5.0);
            Assert.Single(logLines);
            Assert.Contains("first", logLines[0]);
        }

        [Fact]
        public void Memo_ReusesTheTextWhileTheInputsHold_AndRebuildsOnChange()
        {
            var cache = NewPidCache();
            int builds = 0;
            Func<Inputs, string> build = i => { builds++; return i.A + "|" + i.B; };

            string a = cache.Memo(1u, new Inputs { A = 1, B = "x" }, build);
            string b = cache.Memo(1u, new Inputs { A = 1, B = "x" }, build);
            Assert.Same(a, b);
            Assert.Equal(1, builds);

            Assert.Equal("2|x", cache.Memo(1u, new Inputs { A = 2, B = "x" }, build));
            Assert.Equal(2, builds);
            Assert.Equal("2|x", cache.Memo(1u, new Inputs { A = 2, B = "x" }, build));
            Assert.Equal(2, builds);
        }

        [Fact]
        public void Memo_IsPerKey()
        {
            var cache = NewPidCache();
            Func<Inputs, string> build = i => i.A + "|" + i.B;
            Assert.Equal("1|x", cache.Memo(1u, new Inputs { A = 1, B = "x" }, build));
            Assert.Equal("1|y", cache.Memo(2u, new Inputs { A = 1, B = "y" }, build));
            Assert.Equal("1|x", cache.Memo(1u, new Inputs { A = 1, B = "x" }, build));
        }

        [Fact]
        public void Forget_Clear_DropKeys()
        {
            var cache = NewPidCache();
            cache.Get(1u);
            cache.Get(2u);
            Assert.True(cache.Forget(1u));
            Assert.False(cache.Forget(1u));
            Assert.Equal(1, cache.Count);
            cache.Clear();
            Assert.Equal(0, cache.Count);
        }

        [Fact]
        public void ForgetAll_DropsThePidsFromEveryCacheOfThatKeyType()
        {
            var one = NewPidCache("One");
            var two = NewPidCache("Two");
            var other = new LogKeyCache<string>("Three", id => id);
            // Pids no other test or production cache on this thread holds.
            const uint A = 0xFEED0001u, B = 0xFEED0002u, Absent = 0xFEED0099u;
            one.Get(A);
            one.Get(B);
            two.Get(A);
            other.Get("1");

            Assert.Equal(2, LogKeyCache<uint>.ForgetAll(new[] { A, Absent }));
            Assert.Equal(1, one.Count);
            Assert.Equal(0, two.Count);
            Assert.Equal(1, other.Count);
        }

        [Fact]
        public void ForgetGhostPidLogKeys_DropsTheCachedPidKeys_AndKeepsItsReturnCount()
        {
            ShadowRenderDriver.LocateIntentKeys.Clear();
            ShadowRenderDriver.LocateIntentKeys.Get(5u);
            ShadowRenderDriver.LocateIntentKeys.Get(6u);
            ParsekLog.VerboseRateLimited("MapRender", "shadow-locate-5", "shadow pid=5", 2.0);

            int forgotten = GhostMapPresence.ForgetGhostPidLogKeys(new List<uint> { 5u }, "test");

            Assert.Equal(1, forgotten);
            Assert.Equal(1, ShadowRenderDriver.LocateIntentKeys.Count);
            ShadowRenderDriver.LocateIntentKeys.Clear();
        }

        [Fact]
        public void Table_EmptiesItselfAtCapacity()
        {
            var cache = NewPidCache();
            for (uint p = 0; p < LogKeyCache<uint>.Capacity; p++)
                cache.Get(p);
            Assert.Equal(LogKeyCache<uint>.Capacity, cache.Count);
            cache.Get(uint.MaxValue);
            Assert.Equal(1, cache.Count);
            Assert.Equal("Sub|line-4294967295", cache.Get(uint.MaxValue));
        }

        // ---------- GhostMapPresence source decision lines -----------------------

        private static void EmitDecision(string reason)
        {
            GhostMapPresence.EmitMapPresenceSourceDecision(
                new MockTrajectory { RecordingId = "memo", VesselName = "Memo" }, "memo", 3, 500, "memo-op",
                GhostMapPresence.TrackingStationGhostSource.None, reason, null,
                default(OrbitSegment), default(TrajectoryPoint));
        }

        [Fact]
        public void SourceDecision_AFlipAfterAMemoizedStateKey_StillWrites_WithTheSuppressedCount()
        {
            GhostMapPresence.ClearSourceDecisionLogKeys();
            EmitDecision("why");
            EmitDecision("why");
            EmitDecision("other");
            EmitDecision("other");
            EmitDecision("why");

            List<string> decisions = logLines.FindAll(l => l.Contains("memo-op: rec=memo"));
            Assert.Equal(3, decisions.Count);
            Assert.Contains("reason=why", decisions[0]);
            Assert.Contains("reason=other ", decisions[1]);
            Assert.EndsWith(" | suppressed=1", decisions[1]);
            Assert.Contains("reason=why ", decisions[2]);
            Assert.EndsWith(" | suppressed=1", decisions[2]);
            Assert.Equal(3, logLines.FindAll(l => l.Contains("source-resolve: rec=memo idx=3")).Count);
            GhostMapPresence.ClearSourceDecisionLogKeys();
        }

        [Fact]
        public void SourceDecision_VerboseOff_WritesNothing()
        {
            ParsekLog.VerboseOverrideForTesting = false;
            EmitDecision("why");
            Assert.Empty(logLines);
        }

        // ---------- ShadowRenderDriver.ChainSignatureKey --------------------------

        private static IPlaybackTrajectory TrajWith(string id, int segments, int points)
        {
            var t = new MockTrajectory { RecordingId = id };
            for (int i = 0; i < segments; i++)
                t.OrbitSegments.Add(new OrbitSegment { bodyName = "Kerbin", startUT = i, endUT = i + 1 });
            for (int i = 0; i < points; i++)
                t.Points.Add(new TrajectoryPoint { ut = i, bodyName = "Kerbin" });
            return t;
        }

        [Theory]
        [InlineData("rec", 1.0, 2.0, 3, 4, 0L, "rec", 1.0, 2.0, 3, 4, 0L)]
        [InlineData("rec", 1.0, 2.0, 3, 4, 0L, "rec", 1.0, 2.0, 3, 4, 1L)]
        [InlineData("rec", 1.0, 2.0, 3, 4, 0L, "rec", 1.5, 2.0, 3, 4, 0L)]
        [InlineData("rec", 1.0, 2.0, 3, 4, 0L, "rec", 1.0, 2.5, 3, 4, 0L)]
        [InlineData("rec", 1.0, 2.0, 3, 4, 0L, "rec", 1.0, 2.0, 2, 4, 0L)]
        [InlineData("rec", 1.0, 2.0, 3, 4, 0L, "rec", 1.0, 2.0, 3, 5, 0L)]
        [InlineData("rec", 1.0, 2.0, 3, 4, 0L, "REC", 1.0, 2.0, 3, 4, 0L)]
        [InlineData(null, 1.0, 2.0, 3, 4, 0L, "?", 1.0, 2.0, 3, 4, 0L)]
        [InlineData("rec", double.NaN, 2.0, 0, 0, 0L, "rec", double.NaN, 2.0, 0, 0, 0L)]
        [InlineData("rec", 1e9, 2.0, 0, 0, 0L, "rec", 1e9 + 1e-6, 2.0, 0, 0, 0L)]
        public void ChainSignatureKey_MatchesExactlyWhenTheSignatureStringsAreEqual(
            string idA, double startA, double endA, int segA, int ptsA, long winA,
            string idB, double startB, double endB, int segB, int ptsB, long winB)
        {
            IPlaybackTrajectory a = TrajWith(idA, segA, ptsA);
            IPlaybackTrajectory b = TrajWith(idB, segB, ptsB);
            bool stringsEqual = ShadowRenderDriver.BuildChainSignature(a, startA, endA, winA)
                == ShadowRenderDriver.BuildChainSignature(b, startB, endB, winB);
            bool keysMatch = ShadowRenderDriver.ChainSignatureKey.Of(a, startA, endA, winA, 0)
                .Matches(ShadowRenderDriver.ChainSignatureKey.Of(b, startB, endB, winB, 0));
            Assert.Equal(stringsEqual, keysMatch);
        }

        [Fact]
        public void ChainSignatureKey_NegativeZero_RebuildsRatherThanReuses()
        {
            IPlaybackTrajectory t = TrajWith("rec", 0, 0);
            Assert.False(ShadowRenderDriver.ChainSignatureKey.Of(t, 0.0, 1.0, 0, 0)
                .Matches(ShadowRenderDriver.ChainSignatureKey.Of(t, -0.0, 1.0, 0, 0)));
        }

        // ---------- GhostOrbitLinePatch orbit line decision -----------------------

        [Theory]
        [InlineData(true, false, "reason-a", true, 10.04, 20.0)]
        [InlineData(false, true, null, false, double.NaN, double.NaN)]
        [InlineData(true, true, "", true, -0.0, 0.0)]
        public void OrbitLineDecision_MemoizedStateKey_IsTheDirectBuild(
            bool lineActive, bool suppressed, string reason, bool hasBounds, double startUT, double endUT)
        {
            var inputs = new GhostOrbitLinePatch.OrbitLineDecisionStateInputs(
                lineActive, OrbitRendererBase.DrawIcons.ALL, suppressed, reason, hasBounds, startUT, endUT);
            Assert.Equal(
                GhostOrbitLinePatch.BuildGhostOrbitLineDecisionStateKey(
                    lineActive, OrbitRendererBase.DrawIcons.ALL, suppressed, reason, hasBounds, startUT, endUT),
                GhostOrbitLinePatch.OrbitLineDecisionStateKeyBuilder(inputs));
        }

        [Fact]
        public void OrbitLineDecisionStateInputs_EqualOnlyWhenEveryInputIs()
        {
            var a = new GhostOrbitLinePatch.OrbitLineDecisionStateInputs(
                true, OrbitRendererBase.DrawIcons.ALL, false, "r", true, 1.0, 2.0);
            Assert.True(a.Equals(new GhostOrbitLinePatch.OrbitLineDecisionStateInputs(
                true, OrbitRendererBase.DrawIcons.ALL, false, "r", true, 1.0, 2.0)));
            Assert.False(a.Equals(new GhostOrbitLinePatch.OrbitLineDecisionStateInputs(
                false, OrbitRendererBase.DrawIcons.ALL, false, "r", true, 1.0, 2.0)));
            Assert.False(a.Equals(new GhostOrbitLinePatch.OrbitLineDecisionStateInputs(
                true, OrbitRendererBase.DrawIcons.NONE, false, "r", true, 1.0, 2.0)));
            Assert.False(a.Equals(new GhostOrbitLinePatch.OrbitLineDecisionStateInputs(
                true, OrbitRendererBase.DrawIcons.ALL, true, "r", true, 1.0, 2.0)));
            Assert.False(a.Equals(new GhostOrbitLinePatch.OrbitLineDecisionStateInputs(
                true, OrbitRendererBase.DrawIcons.ALL, false, "s", true, 1.0, 2.0)));
            Assert.False(a.Equals(new GhostOrbitLinePatch.OrbitLineDecisionStateInputs(
                true, OrbitRendererBase.DrawIcons.ALL, false, "r", false, 1.0, 2.0)));
            Assert.False(a.Equals(new GhostOrbitLinePatch.OrbitLineDecisionStateInputs(
                true, OrbitRendererBase.DrawIcons.ALL, false, "r", true, 1.5, 2.0)));
            Assert.False(a.Equals(new GhostOrbitLinePatch.OrbitLineDecisionStateInputs(
                true, OrbitRendererBase.DrawIcons.ALL, false, "r", true, 1.0, 2.5)));
        }

        [Fact]
        public void IconDriveFormatters_WriteTheLinesTheSitesWrote()
        {
            var line = new GhostOrbitIconDrivePatch.IconDriveLine
            {
                Pid = 12u,
                Suppressed = true,
                Reason = "off-arc",
                CurrentUT = 100.04,
                DriveUT = 50.06,
                Shift = 49.98,
                StartUT = 10.0,
                EndUT = 20.0,
                Scene = GameScenes.FLIGHT,
            };
            Assert.Equal(
                "Icon source flip pid=12 suppressed=True reason=off-arc liveUT=100.0 driveUT=50.1 "
                + "shift=50.0 window=[10.0,20.0] scene=FLIGHT",
                GhostOrbitIconDrivePatch.IconFlipFormatter(line));
            Assert.Equal(
                "Icon drive pid=12 reason=off-arc liveUT=100.0 effUT/driveUT=50.1 shift=50.0 "
                + "bounds=[10.0,20.0] suppressed=True scene=FLIGHT",
                GhostOrbitIconDrivePatch.IconDriveFormatter(line));
            Assert.Equal(
                "Director TracedPath suppress pid=12 frame=34 (polyline owns the leg, proto icon hidden)",
                GhostOrbitIconDrivePatch.TracedSuppressFormatter(new GhostOrbitIconDrivePatch.PidFrame(12u, 34)));
            Assert.Equal(
                "8a director-drive pid=12 fresh=True active=False curFrame=34 liveDriveUT=1.0 "
                + "effDriveUT=2.0 shift=3.0 epoch+shift=NaN seedBody=-",
                GhostOrbitIconDrivePatch.DirectorDriveFormatter(new GhostOrbitIconDrivePatch.DirectorDriveLine
                {
                    Pid = 12u,
                    Fresh = true,
                    Active = false,
                    Frame = 34,
                    LiveDriveUT = 1.0,
                    DriveUT = 2.0,
                    Shift = 3.0,
                    EpochPlusShift = double.NaN,
                    SeedBody = null,
                }));
        }

        [Fact]
        public void IconDriveKeys_AreTheStringKeysTheSitesBuilt()
        {
            Assert.Equal("GhostOrbitIcon|traced-suppress-9", GhostOrbitIconDrivePatch.TracedSuppressLogKeys.Get(9u));
            Assert.Equal("GhostOrbitIcon|icon-flip-9", GhostOrbitIconDrivePatch.IconFlipLogKeys.Get(9u));
            Assert.Equal("GhostOrbitIcon|drive-9", GhostOrbitIconDrivePatch.IconDriveLogKeys.Get(9u));
            Assert.Equal("MapRender|8a-drive-9", GhostOrbitIconDrivePatch.DirectorDriveLogKeys.Get(9u));
            Assert.Equal("GhostOrbitLine|pid-9", GhostOrbitLinePatch.OrbitLineDecisionLogKeys.Get(9u));
            LogKeyCache<uint>.ForgetAll(new[] { 9u });
        }
    }
}
