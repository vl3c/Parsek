using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The helmet and neck ring of a replayed kerbal (<see cref="KerbalHelmet"/>, design:
    /// docs/parsek-flight-recorder-design.md section 4.16): what is written, what the snapshot says he starts
    /// with, and what an optimizer cut hands on. What is drawn: in-game category KerbalMotions.
    /// </summary>
    [Collection("Sequential")]
    public class KerbalHelmetTests
    {
        private const uint Pid = 100000u;

        [Theory]
        [InlineData(true, true, KerbalHelmet.On)]
        // Stock draws the ring under a helmet even when the ring is switched off.
        [InlineData(true, false, KerbalHelmet.On)]
        [InlineData(false, true, KerbalHelmet.RingOnly)]
        [InlineData(false, false, KerbalHelmet.None)]
        public void TheNumberSaysWhatIsDrawn(bool helmet, bool ring, int expected)
        {
            int look = KerbalHelmet.Encode(helmet, ring);
            Assert.Equal(expected, look);
            Assert.Equal(helmet, KerbalHelmet.ShowsHelmet(look));
            Assert.Equal(helmet || ring, KerbalHelmet.ShowsRing(look));
        }

        [Fact]
        public void OneEventPerChange_AndNoneForAHelmetThatStaysOn()
        {
            var looks = new Dictionary<uint, int>();
            Assert.Null(KerbalHelmet.Track(Pid, "kerbalEVA", KerbalHelmet.On, 10.0, looks));
            PartEvent off = KerbalHelmet.Track(Pid, "kerbalEVA", KerbalHelmet.RingOnly, 11.0, looks).Value;
            Assert.Equal(PartEventType.KerbalHelmetSet, off.eventType);
            Assert.Equal((Pid, 11.0, (float)KerbalHelmet.RingOnly), (off.partPersistentId, off.ut, off.value));
            Assert.Null(KerbalHelmet.Track(Pid, "kerbalEVA", KerbalHelmet.RingOnly, 12.0, looks));
            Assert.Equal((float)KerbalHelmet.On, KerbalHelmet.Track(Pid, "kerbalEVA", KerbalHelmet.On, 13.0, looks).Value.value);
        }

        [Fact]
        public void ARecordingThatBeginsWithTheHelmetOffSaysSoAtOnce()
            => Assert.Equal(10.0, KerbalHelmet.Track(Pid, "k", KerbalHelmet.None, 10.0, new Dictionary<uint, int>()).Value.ut);

        [Theory]
        [InlineData("True", "True", KerbalHelmet.On)]
        [InlineData("False", "True", KerbalHelmet.RingOnly)]
        [InlineData("False", "False", KerbalHelmet.None)]
        [InlineData("False", null, KerbalHelmet.RingOnly)]
        [InlineData(null, "False", null)]
        public void TheSnapshotSaysWhatHeStartsWith(string helmet, string ring, int? expected)
        {
            var part = new ConfigNode("PART");
            ConfigNode kerbal = part.AddNode("MODULE");
            kerbal.AddValue("name", "KerbalEVA");
            if (helmet != null) kerbal.AddValue("isHelmetEnabled", helmet);
            if (ring != null) kerbal.AddValue("isNeckRingEnabled", ring);
            Assert.Equal(expected, GhostVisualBuilder.TryParseSnapshotPartBaseline(part)?.kerbalHelmet);
        }

        // The keys as KSP itself wrote them.
        [Fact]
        public void AKerbalKspSavedOnEvaCarriesHisHelmet()
        {
            ConfigNode save = FixtureCorpus.LoadNode(
                Path.Combine(FixtureCorpus.HarnessSavesRoot(), "duna-one-recorded", "persistent.sfs"));
            ConfigNode kerbal = (save.GetNode("GAME") ?? save).GetNode("FLIGHTSTATE").GetNodes("VESSEL")
                .SelectMany(v => v.GetNodes("PART"))
                .First(p => p.GetNodes("MODULE").Any(m => m.GetValue("name") == "KerbalEVA"));
            Assert.Equal(KerbalHelmet.On, GhostVisualBuilder.TryParseSnapshotPartBaseline(kerbal).kerbalHelmet);
        }

        [Theory]
        [InlineData(KerbalHelmet.None)]
        // Back on before the cut: the tail's snapshot may have it off.
        [InlineData(KerbalHelmet.On)]
        public void ACutHandsOnWhatHeWearsThen(int last)
        {
            var events = new List<PartEvent> { Set(10.0, KerbalHelmet.RingOnly), Set(20.0, last), Set(40.0, KerbalHelmet.RingOnly) };
            PartEvent seed = Assert.Single(RecordingOptimizer.BuildTransientStateSeeds(events, 30.0));
            Assert.Equal((PartEventType.KerbalHelmetSet, 30.0, (float)last), (seed.eventType, seed.ut, seed.value));
        }

        [Fact]
        public void TakingItOffIsForTheEyesOnly()
        {
            Assert.False(GhostingTriggerClassifier.IsGhostingTrigger(PartEventType.KerbalHelmetSet));
            Assert.False(SwitchSegmentNoOpClassifier.IsMeaningfulPartEvent(Set(10.0, KerbalHelmet.None)));
            Assert.Null(MissionStructureListBuilder.ActionHead(PartEventType.KerbalHelmetSet));
            Assert.False(GhostPlaybackEngine.ShouldPrewarmHiddenGhostForPartEvent(PartEventType.KerbalHelmetSet));
        }

        [Fact]
        public void BothRecordersFollowIt()
        {
            string active = SourceScanText.ReadCode(SourceFile("Recording", "FlightRecorder.PartModuleStates.cs"));
            string background = SourceScanText.ReadCode(SourceFile("Recording", "BackgroundRecorder.PartEventPolling.cs"));
            Assert.Contains("KerbalHelmets => owner.kerbalHelmets;", active);
            Assert.Contains("KerbalHelmets => State.kerbalHelmets;", background);
        }

        private static string SourceFile(string folder, string name)
            => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(FixtureCorpus.HarnessSavesRoot())), "..", "Source", "Parsek", folder, name);

        private static PartEvent Set(double ut, int look) => new PartEvent
        {
            ut = ut, partPersistentId = Pid, partName = "kerbalEVA", eventType = PartEventType.KerbalHelmetSet, value = look,
        };
    }
}
