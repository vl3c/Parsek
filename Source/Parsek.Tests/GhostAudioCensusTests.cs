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
        // catches: a census running with Verbose off, outside FLIGHT, for a far ghost, past the
        // per-scene cap, or a second window started on top of a running one instead of
        // extending it.
        [Fact]
        public void DecideRequest_TruthTable()
        {
            Assert.Equal(CensusRequestAction.Start, GhostAudioCensus.DecideRequest(true, true, 10, false, 0));
            Assert.Equal(CensusRequestAction.None, GhostAudioCensus.DecideRequest(false, true, 10, false, 0));
            Assert.Equal(CensusRequestAction.None, GhostAudioCensus.DecideRequest(true, false, 10, false, 0));
            Assert.Equal(CensusRequestAction.None, GhostAudioCensus.DecideRequest(true, true, GhostAudioCensus.NearCameraMeters + 1, false, 0));
            Assert.Equal(CensusRequestAction.Start, GhostAudioCensus.DecideRequest(true, true, GhostAudioCensus.NearCameraMeters, false, 0));
            Assert.Equal(CensusRequestAction.None, GhostAudioCensus.DecideRequest(true, true, double.NaN, false, 0));
            Assert.Equal(CensusRequestAction.Extend, GhostAudioCensus.DecideRequest(true, true, 10, true, 0));
            Assert.Equal(CensusRequestAction.Extend, GhostAudioCensus.DecideRequest(true, true, 10, true, GhostAudioCensus.MaxSequencesPerScene));
            Assert.Equal(CensusRequestAction.None, GhostAudioCensus.DecideRequest(true, true, 10, false, GhostAudioCensus.MaxSequencesPerScene));
            Assert.Equal(CensusRequestAction.None, GhostAudioCensus.DecideRequest(true, true, GhostAudioCensus.NearCameraMeters + 1, true, 0));
        }

        // catches: a one-frame blip missed (a source that starts and the next frame stops must
        // read as started, then stopped) or a steady loop reported on every frame.
        [Fact]
        public void DiffPlaying_ReportsStartsAndStopsOnly()
        {
            var a = new Dictionary<int, string> { { 1, "loop" } };
            var b = new Dictionary<int, string> { { 1, "loop t moved" }, { 2, "blip" } };
            var c = new Dictionary<int, string> { { 1, "loop" } };
            var started = new List<string>();
            var stopped = new List<string>();
            GhostAudioCensus.DiffPlaying(a, b, started, stopped);
            Assert.Equal(new[] { "blip" }, started);
            Assert.Empty(stopped);
            started.Clear();
            GhostAudioCensus.DiffPlaying(b, c, started, stopped);
            Assert.Empty(started);
            Assert.Equal(new[] { "blip" }, stopped);
            started.Clear(); stopped.Clear();
            GhostAudioCensus.DiffPlaying(null, a, started, stopped);
            Assert.Equal(new[] { "loop" }, started);
            Assert.Empty(stopped);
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
                string line = GhostAudioCensus.FormatLine(7, "changed", 3, "ghost-build:'Ship'@12m", 40, 5,
                    new List<string> { ghost }, new List<string> { other });
                Assert.Equal("Audio census seq=7 changed frame=+3 reason=ghost-build:'Ship'@12m sources=40 playing=5 started="
                    + ghost + " stopped=" + other, line);
                Assert.Equal("Audio census seq=1 full frame=+0 reason=r sources=0 playing=0",
                    GhostAudioCensus.FormatLine(1, "full", 0, "r", 0, 0, new List<string>(), null));
                var many = new List<string>();
                for (int k = 0; k < GhostAudioCensus.MaxEntriesPerLine + 3; k++) many.Add("{e}");
                string full = GhostAudioCensus.FormatLine(2, "full", 0, "r", 30, 27, many, null);
                Assert.Contains(" list={e}", full);
                Assert.EndsWith(" (+3 more)", full);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }
    }
}
