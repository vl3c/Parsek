using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A piece a mod removes whole (KerbalFX BlastFX takes a lone stack separator out of the game
    /// about a second after it comes off) vanishes in the replay instead of exploding
    /// (todo REMOVED-SEPARATOR-EXPLODES-IN-REPLAY, the owner's Duna rewatch of 2026-12-26).
    /// </summary>
    [Collection("Sequential")]
    public class RemovedPieceQuietEndTests : IDisposable
    {
        private const uint Pid = 550152613u;
        private readonly List<string> logLines = new List<string>();

        public RemovedPieceQuietEndTests()
        {
            RecordingStore.SuppressLogging = true;
            RecordingFinalizationCacheProducer.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ResetRateLimitsForTesting();
        }

        public void Dispose()
        {
            RecordingFinalizationCacheProducer.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        [Theory]
        [InlineData(true, false, false, false, true)]
        // A part of it is dying: Part.explode took the vessel with it.
        [InlineData(true, false, false, true, false)]
        // Stock's on-rails deletion keeps its predicted fall.
        [InlineData(true, true, false, false, false)]
        [InlineData(false, true, false, false, false)]
        // A kerbal who boarded.
        [InlineData(true, false, true, false, false)]
        public void IsRemovalWithoutExplosion_OnlyALoadedShipWithNoPartDying(
            bool loaded, bool packed, bool isEva, bool dying, bool expected)
        {
            Assert.Equal(expected, BackgroundRecorder.IsRemovalWithoutExplosion(loaded, packed, isEva, dying));
        }

        [Fact]
        public void DyingParts_CountForTheirShipInTheirFrameOnly()
        {
            var recorder = new BackgroundRecorder(new RecordingTree { Id = "t" });
            Assert.False(recorder.IsPartOfVesselDyingNow(1u, 100.0));
            recorder.NotePartWillDie(1u, 100.0);
            recorder.NotePartWillDie(2u, 100.0);
            Assert.True(recorder.IsPartOfVesselDyingNow(1u, 100.0));
            Assert.True(recorder.IsPartOfVesselDyingNow(2u, 100.0));
            Assert.False(recorder.IsPartOfVesselDyingNow(3u, 100.0));
            Assert.False(recorder.IsPartOfVesselDyingNow(1u, 100.02));
            recorder.NotePartWillDie(2u, 100.02);
            Assert.False(recorder.IsPartOfVesselDyingNow(1u, 100.02));
            Assert.True(recorder.IsPartOfVesselDyingNow(2u, 100.02));
        }

        private static Recording Piece()
        {
            var rec = new Recording { RecordingId = "piece", VesselName = "Duna 6 - RL Debris", VesselPersistentId = Pid, IsDebris = true };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, bodyName = "Duna", altitude = 5000.0 });
            rec.Points.Add(new TrajectoryPoint { ut = 105.0, bodyName = "Duna", altitude = 4900.0 });
            return rec;
        }

        private static RecordingFinalizationCache DestroyedCache()
        {
            return new RecordingFinalizationCache
            {
                RecordingId = "piece",
                VesselPersistentId = Pid,
                Status = FinalizationCacheStatus.Fresh,
                TerminalState = TerminalState.Destroyed,
                TerminalUT = 105.0,
                TerminalBodyName = "Duna",
                TailStartsAtUT = 105.0,
                RefreshReason = RecordingFinalizationCacheProducer.BackgroundDestroyRefreshReason,
            };
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheMarkSurvivesTheDeferredDestructionCheck(bool removedWhole)
        {
            Recording rec = Piece();
            RecordingFinalizationCache cache = DestroyedCache();
            if (removedWhole)
                BackgroundRecorder.MarkRemovedWithoutExplosion(cache, null, hadTerminalBeforeRefresh: false);

            Assert.True(new BackgroundRecorder(new RecordingTree { Id = "t" }).TryApplyFinalizationCacheForBackgroundEnd(
                rec, cache, Pid, 105.0, "DeferredDestructionCheck", allowStale: true,
                requireDestroyedTerminal: true, confirmedDestroyed: true, retainPredictedTailPastEnd: true,
                out RecordingFinalizationCacheApplyResult _));
            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.False(rec.TerminalPredicted);
            Assert.Equal(removedWhole, rec.QuietDestroyedEnd);
            Assert.Equal(removedWhole, GhostPlaybackLogic.IsQuietDestroyedEnd(rec));
            Assert.Equal(!removedWhole, RewatchJumpRows.EndPlaysExplosion(rec, false));
        }

        [Fact]
        public void TheEagerStampCarriesTheMarkToo()
        {
            Recording rec = Piece();
            rec.StampTerminalState(TerminalState.Destroyed, "eager");
            BackgroundRecorder.MarkRemovedWithoutExplosion(DestroyedCache(), rec, hadTerminalBeforeRefresh: false);
            Assert.True(rec.QuietDestroyedEnd);
            Assert.False(rec.TerminalPredicted);

            // The deferred check refuses the cache of a recording already stamped and applies the
            // plain destruction instead, as in the owner's flight.
            ParsekFlight.ApplyTerminalDestruction(
                new ParsekFlight.PendingDestruction { vesselPid = Pid, recordingId = "piece", capturedUT = 105.0 }, rec);
            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.True(rec.VesselDestroyed);
            Assert.True(rec.QuietDestroyedEnd);
        }

        [Fact]
        public void APlainDestructionStaysLoud()
        {
            Recording rec = Piece();
            rec.StampTerminalState(TerminalState.Destroyed, "eager");
            ParsekFlight.ApplyTerminalDestruction(
                new ParsekFlight.PendingDestruction { vesselPid = Pid, recordingId = "piece", capturedUT = 105.0 }, rec);
            Assert.False(rec.QuietDestroyedEnd);
        }

        [Fact]
        public void AnEndingStampedBeforeTheRemovalIsLeftAlone()
        {
            Recording rec = Piece();
            rec.StampTerminalState(TerminalState.Disassembled, "pocketed");
            BackgroundRecorder.MarkRemovedWithoutExplosion(DestroyedCache(), rec, hadTerminalBeforeRefresh: true);
            Assert.Equal(TerminalState.Disassembled, rec.TerminalStateValue);
            Assert.False(rec.QuietDestroyedEnd);
        }

        // ------------------------------------------------------------ flights recorded before the mark

        private static Recording OldPiece(double seconds, params string[] partNames)
        {
            var snapshot = new ConfigNode("VESSEL");
            foreach (string name in partNames)
                snapshot.AddNode("PART").AddValue("name", name);
            var rec = new Recording
            {
                RecordingId = "old", IsDebris = true, TerminalStateValue = TerminalState.Destroyed,
                GhostVisualSnapshot = snapshot,
            };
            rec.Points.Add(new TrajectoryPoint { ut = 267302482.778, bodyName = "Duna" });
            rec.Points.Add(new TrajectoryPoint { ut = 267302482.778 + seconds, bodyName = "Duna" });
            return rec;
        }

        [Theory]
        // The two separators of the owner's flight.
        [InlineData(0.90, "Separator.0", true)]
        [InlineData(0.92, "Separator.0", true)]
        [InlineData(0.92, "Separator.1p5", true)]
        [InlineData(0.92, "stackSeparatorMini", true)]
        [InlineData(0.92, "restock-separator-1875-1", true)]
        // Another part, or a separator that flew on and hit something.
        [InlineData(0.92, "fuelTank", false)]
        [InlineData(0.92, "radialDecoupler", false)]
        [InlineData(0.10, "Separator.2", false)]
        [InlineData(12.0, "Separator.2", false)]
        public void AnOldRecordingOfALoneSeparatorVanishes(double seconds, string part, bool quiet)
        {
            Assert.Equal(quiet, GhostPlaybackLogic.IsQuietDestroyedEnd(OldPiece(seconds, part)));
        }

        [Fact]
        public void AnOldRecordingThatReallyBrokeUpStillExplodes()
        {
            Assert.False(GhostPlaybackLogic.IsQuietDestroyedEnd(OldPiece(0.92, "Separator.2", "fuelTank")));

            Recording lostAPart = OldPiece(0.92, "Separator.2");
            lostAPart.PartEvents.Add(new PartEvent { ut = 267302483.0, eventType = PartEventType.Destroyed });
            Assert.False(GhostPlaybackLogic.IsQuietDestroyedEnd(lostAPart));

            Recording landed = OldPiece(0.92, "Separator.2");
            landed.TerminalStateValue = TerminalState.Landed;
            Assert.False(GhostPlaybackLogic.IsQuietDestroyedEnd(landed));

            Recording noSnapshot = OldPiece(0.92, "Separator.2");
            noSnapshot.GhostVisualSnapshot = null;
            Assert.False(GhostPlaybackLogic.IsQuietDestroyedEnd(noSnapshot));
        }

        // catches: a separator that burned up in the next stage's plume a second after it came off,
        // recorded with the mark in place, taken for one a mod removed: the root part's own death
        // leaves no part event, so its shape is the same.
        [Fact]
        public void ANewRecordingOfASeparatorThatReallyExploded_StillExplodes()
        {
            Recording rec = OldPiece(0.92, "Separator.2");
            rec.ExplodedAtEnd = true;
            Assert.False(GhostPlaybackLogic.IsQuietDestroyedEnd(rec));
            Assert.True(RewatchJumpRows.EndPlaysExplosion(rec, false));

            var node = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(node, rec);
            Assert.Equal("True", node.GetValue("explodedEnd"));
            Assert.Null(node.GetValue("quietEnd"));
            var loaded = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(node, loaded);
            Assert.True(loaded.ExplodedAtEnd);

            // The shape alone is never written into an old recording.
            node = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(node, OldPiece(0.92, "Separator.2"));
            Assert.Null(node.GetValue("quietEnd"));
            Assert.Null(node.GetValue("explodedEnd"));
        }
    }
}
