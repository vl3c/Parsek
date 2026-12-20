using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Parsek;
using Xunit;

namespace Parsek.Tests
{
    // The audio census of todo REWATCH-EVA-BLEEP: the pure gate, sample schedule and line format.
    public class GhostAudioCensusTests
    {
        // catches: a census running with Verbose off, outside FLIGHT, for a far ghost, on top of
        // a running sequence, past the per-scene cap or more often than once a second.
        [Fact]
        public void ShouldStartSequence_TruthTable()
        {
            Assert.True(GhostAudioCensus.ShouldStartSequence(true, true, 10, false, 5, 0, 0));
            Assert.False(GhostAudioCensus.ShouldStartSequence(false, true, 10, false, 5, 0, 0));
            Assert.False(GhostAudioCensus.ShouldStartSequence(true, false, 10, false, 5, 0, 0));
            Assert.False(GhostAudioCensus.ShouldStartSequence(true, true, GhostAudioCensus.NearCameraMeters + 1, false, 5, 0, 0));
            Assert.True(GhostAudioCensus.ShouldStartSequence(true, true, GhostAudioCensus.NearCameraMeters, false, 5, 0, 0));
            Assert.False(GhostAudioCensus.ShouldStartSequence(true, true, double.NaN, false, 5, 0, 0));
            Assert.False(GhostAudioCensus.ShouldStartSequence(true, true, 10, true, 5, 0, 0));
            Assert.False(GhostAudioCensus.ShouldStartSequence(true, true, 10, false, 5, 0, GhostAudioCensus.MaxSequencesPerScene));
            Assert.False(GhostAudioCensus.ShouldStartSequence(true, true, 10, false, 5.5, 5, 0));
            Assert.True(GhostAudioCensus.ShouldStartSequence(true, true, 10, false, 6, 5, 0));
            Assert.True(GhostAudioCensus.ShouldStartSequence(true, true, 10, false, 0, double.NegativeInfinity, 0));
        }

        // catches: a sample taken early, skipped, or taken past the last offset.
        [Fact]
        public void DueSample_FollowsTheOffsets()
        {
            Assert.Equal(new[] { 0, 1, 3, 10, 30 }, GhostAudioCensus.SampleFrameOffsets);
            Assert.Equal(0, GhostAudioCensus.DueSample(0, 0));
            Assert.Equal(-1, GhostAudioCensus.DueSample(1, 0));
            Assert.Equal(1, GhostAudioCensus.DueSample(1, 1));
            Assert.Equal(-1, GhostAudioCensus.DueSample(2, 2));
            Assert.Equal(2, GhostAudioCensus.DueSample(2, 5));
            Assert.Equal(4, GhostAudioCensus.DueSample(4, 31));
            Assert.Equal(-1, GhostAudioCensus.DueSample(5, 100));
            Assert.Equal(-1, GhostAudioCensus.DueSample(-1, 100));
        }

        // catches: the census line printing a comma decimal under a comma culture (the line is
        // read by the analysis of the next rewatch), or losing the ghost-owner mark.
        [Fact]
        public void FormatLine_IsInvariantAndMarksGhostSources()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                string ghost = GhostAudioCensus.FormatEntry("Parsek_Timeline_3/cameraPivot/ghost_audio_loop",
                    "sound_rocket_hard", 0.5f, false, true, false, 1.25f, 0.7f);
                string other = GhostAudioCensus.FormatEntry("Lonapse/chatter", null, 1f, true, false, true, 0f, 0f);
                Assert.Equal("{path='Parsek_Timeline_3/cameraPivot/ghost_audio_loop' clip='sound_rocket_hard' vol=0.50 "
                    + "mute=False loop=True playOnAwake=False t=1.25 blend=0.70 ghost=True}", ghost);
                Assert.Contains("clip='<none>'", other);
                Assert.Contains("ghost=False", other);
                string line = GhostAudioCensus.FormatLine(7, 2, 3, "ghost-build:'Ship'@12m", 40,
                    new List<string> { ghost, other }, 5);
                Assert.StartsWith("Audio census seq=7 sample=2 frame=+3 reason=ghost-build:'Ship'@12m sources=40 playing=5 list={", line);
                Assert.EndsWith(" (+3 more)", line);
                Assert.Equal("Audio census seq=1 sample=0 frame=+0 reason=r sources=0 playing=0",
                    GhostAudioCensus.FormatLine(1, 0, 0, "r", 0, new List<string>(), 0));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }
    }
}
