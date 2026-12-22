using System;
using System.Globalization;
using System.IO;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The far watch's ship liveness (design-far-watch.md 7.6, todo
    /// FAR-WATCH-SHIP-REMOVED-AS-KSC-DEBRIS): stock's KSC debris cleanup removes the parked ship
    /// with no onVesselWillDestroy (ProtoVessel.Clean: onVesselRecovered, then DestroyImmediate),
    /// so the watch reads the ship every frame and routes a vanished ship into the ship-lost path,
    /// and the W decisions read no distance (NaN) rather than the drone's while there is no ship.
    /// </summary>
    public class FarWatchShipLivenessTests
    {
        // catches: a destroyed / dead / unlisted ship read as alive (the FW-30 2026-12-01_2351
        // watch ran on with a dead ship reference), or a check firing with no watch, in a
        // Mission Rewatch (no ship by design) or after the ship was already dropped.
        [Theory]
        //        running rewatch haveRef unityAlive listed dead  want
        [InlineData(true, false, true, true, true, false, (int)FarWatchShipLivenessVerdict.Alive)]
        [InlineData(true, false, true, false, false, false, (int)FarWatchShipLivenessVerdict.Destroyed)]
        [InlineData(true, false, true, false, true, false, (int)FarWatchShipLivenessVerdict.Destroyed)]
        [InlineData(true, false, true, true, true, true, (int)FarWatchShipLivenessVerdict.Dead)]
        [InlineData(true, false, true, true, false, true, (int)FarWatchShipLivenessVerdict.Dead)]
        [InlineData(true, false, true, true, false, false, (int)FarWatchShipLivenessVerdict.Unlisted)]
        [InlineData(false, false, true, false, false, false, (int)FarWatchShipLivenessVerdict.NotChecked)]
        [InlineData(true, true, true, false, false, false, (int)FarWatchShipLivenessVerdict.NotChecked)]
        [InlineData(true, false, false, false, false, false, (int)FarWatchShipLivenessVerdict.NotChecked)]
        public void Classify_ReadsEveryWayTheShipCanVanish(bool running, bool rewatch, bool haveRef,
            bool unityAlive, bool listed, bool dead, int want)
        {
            Assert.Equal((FarWatchShipLivenessVerdict)want,
                FarWatchShipLiveness.Classify(running, rewatch, haveRef, unityAlive, listed, dead));
        }

        [Fact]
        public void IsLost_OnlyTheThreeGoneVerdicts()
        {
            Assert.False(FarWatchShipLiveness.IsLost(FarWatchShipLivenessVerdict.NotChecked));
            Assert.False(FarWatchShipLiveness.IsLost(FarWatchShipLivenessVerdict.Alive));
            Assert.True(FarWatchShipLiveness.IsLost(FarWatchShipLivenessVerdict.Destroyed));
            Assert.True(FarWatchShipLiveness.IsLost(FarWatchShipLivenessVerdict.Dead));
            Assert.True(FarWatchShipLiveness.IsLost(FarWatchShipLivenessVerdict.Unlisted));
        }

        // catches: a hand-back to a spawned vessel broken by the ship going (it no longer needs
        // the ship), or a running follow not aborted.
        [Theory]
        [InlineData((int)FarWatchState.Following, false, (int)FarWatchShipGoneRoute.ShipLost)]
        [InlineData((int)FarWatchState.Following, true, (int)FarWatchShipGoneRoute.ShipLost)]
        [InlineData((int)FarWatchState.Spawning, false, (int)FarWatchShipGoneRoute.ShipLost)]
        [InlineData((int)FarWatchState.HandoverOut, false, (int)FarWatchShipGoneRoute.ShipLost)]
        [InlineData((int)FarWatchState.Aborted, false, (int)FarWatchShipGoneRoute.ShipLost)]
        [InlineData((int)FarWatchState.HandoverBack, false, (int)FarWatchShipGoneRoute.TryEndSpawnFallback)]
        [InlineData((int)FarWatchState.HandoverBack, true, (int)FarWatchShipGoneRoute.KeepEndSpawnSwitch)]
        public void GoneRoute_HandBackPrefersTheSpawnedVessel(int state, bool endSpawnUnderway, int want)
        {
            Assert.Equal((FarWatchShipGoneRoute)want, FarWatchShipLiveness.DecideGoneRoute((FarWatchState)state, endSpawnUnderway));
        }

        // catches: GhostDistanceToShipForFarWatch falling back to the engine's distance (the
        // drone's) while a far watch runs with no ship (FW-30 read distToShipKm=600.2).
        [Theory]
        [InlineData(false, false, (int)FarWatchShipDistanceSource.EngineDistance)]
        [InlineData(false, true, (int)FarWatchShipDistanceSource.EngineDistance)]
        [InlineData(true, true, (int)FarWatchShipDistanceSource.ParkedShip)]
        [InlineData(true, false, (int)FarWatchShipDistanceSource.NoShip)]
        public void DistanceSource_NoShipReadsNoDistance(bool running, bool shipAlive, int want)
        {
            Assert.Equal((FarWatchShipDistanceSource)want, FarWatchShipLiveness.ChooseDistanceSource(running, shipAlive));
        }

        // catches: a NaN distance read as a W hand-back or a far start (every consumer refuses or
        // takes today's near watch on a non-finite reading).
        [Fact]
        public void NaNDistance_NeverHandsBackOrStartsFar()
        {
            Assert.Equal(FarWatchWatchRequest.RefusedNoReading,
                FarWatchDecisions.DecideWatchRequest(FarWatchState.Following, true, true, false, true, double.NaN, true));
            Assert.False(FarWatchDecisions.ShouldHandBackForDistance(FarWatchState.Following, true, double.NaN));
            Assert.Equal(FarWatchWatchRequest.NearWatch,
                FarWatchDecisions.DecideWatchRequest(FarWatchState.Idle, false, true, false, true, double.NaN, true));
        }

        [Fact]
        public void LostLine_IsInvariantAndKeepsTheShipLostPrefix()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                string line = FarWatchShipLiveness.FormatLostLine(FarWatchState.Following, 1013365558u,
                    FarWatchShipLivenessVerdict.Destroyed, true);
                // The lanes forbid "player ship lost during far watch" and FW-27 requires its
                // state / shipPid head: the liveness path keeps both.
                Assert.StartsWith("player ship lost during far watch state=Following shipPid=1013365558 via=liveness-check verdict=Destroyed lastPlaceKnown=True", line);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }
    }

    /// <summary>Source gates for the liveness wiring no headless cell can reach.</summary>
    public class FarWatchShipLivenessWiringGateTests
    {
        private static string Read(string rel)
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek"));
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(root, rel)));
        }

        private static string Body(string src, string signature)
        {
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "missing " + signature);
            int open = src.IndexOf('{', start);
            int depth = 0;
            for (int i = open; i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}' && --depth == 0)
                    return src.Substring(open, i - open + 1);
            }
            throw new InvalidOperationException("unbalanced " + signature);
        }

        // catches: the check dropped from the frame or the physics tick, or run after the state
        // work that reads the ship (the follow's hand-back for distance).
        [Fact]
        public void LivenessCheck_RunsEveryFrameAndTickBeforeTheStateWork()
        {
            string main = Read("Controllers/FarWatchController.cs");
            string update = Body(main, "internal void Update()");
            Assert.True(update.IndexOf("CheckShipLiveness();", StringComparison.Ordinal) >= 0);
            Assert.True(update.IndexOf("CheckShipLiveness();", StringComparison.Ordinal)
                < update.IndexOf("switch (state)", StringComparison.Ordinal));
            string tick = Body(main, "internal void Tick()");
            Assert.True(tick.IndexOf("CheckShipLiveness();", StringComparison.Ordinal) >= 0);
            Assert.True(tick.IndexOf("CheckShipLiveness();", StringComparison.Ordinal)
                < tick.IndexOf("CheckShipStructure();", StringComparison.Ordinal));
            Assert.Contains("ResetShipLiveness();", Body(main, "private void ResetPerWatchState()"));
        }

        // catches: a vanished ship handled apart from the destroy path (no MarkShipLost, so every
        // save refuses; no abort, so the watch runs on), or the reference dropped before the
        // last place is read.
        [Fact]
        public void VanishedShip_RoutesIntoTheShipLostPath()
        {
            string src = Read("Controllers/FarWatchController.ShipLiveness.cs");
            string gone = Body(src, "private void OnShipGoneWithoutDestroyEvent(FarWatchShipLivenessVerdict verdict)");
            int lastPlace = gone.IndexOf("CaptureShipLastPlaceFromLastSeen();", StringComparison.Ordinal);
            Assert.True(lastPlace >= 0 && lastPlace < gone.IndexOf("ship = null;", StringComparison.Ordinal));
            Assert.Contains("HandleShipLost();", gone);
            Assert.Contains("CameraDroneIdentity.MarkShipLost();", gone);
            string check = Body(src, "private void CheckShipLiveness()");
            Assert.Contains("ReferenceEquals(ship, null)", check);
            string handback = Body(Read("Controllers/FarWatchController.cs"), "private void UpdateHandoverBack()");
            Assert.Contains("HandleShipLost();", handback);
        }

        // catches: the W distance falling back to the drone's again.
        [Fact]
        public void GhostDistanceToShip_ReadsTheDistanceSource()
        {
            string body = Body(Read("Controllers/ParsekFlight.cs"), "internal double GhostDistanceToShipForFarWatch(int index)");
            Assert.Contains("FarWatchShipLiveness.ChooseDistanceSource(", body);
            Assert.DoesNotContain("farWatch.Ship == null)", body);
        }
    }
}
