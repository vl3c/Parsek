using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The pure half of the <c>MemoryProbe</c> seam verb (<see cref="TestCommandMemoryProbe"/>):
    /// the arg parse, the settle poll, the save-footprint summary, the log line and the OK payload.
    /// </summary>
    public class TestCommandMemoryProbeTests
    {
        private static KeyValuePair<string, long> F(string rel, long bytes)
            => new KeyValuePair<string, long>(rel, bytes);

        // ----- arg parse -----

        [Fact]
        public void TryParseArgs_LabelOnly_DefaultsToCollect()
        {
            Assert.True(TestCommandMemoryProbe.TryParseArgs("rff8-cycle1", null,
                out string label, out bool collect, out string reason));
            Assert.Equal("rff8-cycle1", label);
            Assert.True(collect);
            Assert.Null(reason);
        }

        [Theory]
        [InlineData("true", true)]
        [InlineData("false", false)]
        public void TryParseArgs_ExplicitCollect(string raw, bool expected)
        {
            Assert.True(TestCommandMemoryProbe.TryParseArgs("base", raw,
                out _, out bool collect, out _));
            Assert.Equal(expected, collect);
        }

        [Fact]
        public void TryParseArgs_MissingLabel_RejectsLabelArgMissing()
        {
            Assert.False(TestCommandMemoryProbe.TryParseArgs(null, "true",
                out string label, out _, out string reason));
            Assert.Null(label);
            Assert.Equal("label-arg-missing", reason);
        }

        [Theory]
        [InlineData("has space")]
        [InlineData("-leading")]
        [InlineData("")]
        [InlineData("trailing.")]
        public void TryParseArgs_BadLabel_RejectsLabelArgInvalid(string raw)
        {
            Assert.False(TestCommandMemoryProbe.TryParseArgs(raw, null, out _, out _, out string reason));
            Assert.Equal("label-arg-invalid", reason);
        }

        [Theory]
        [InlineData("True")]
        [InlineData("1")]
        [InlineData("yes")]
        [InlineData("")]
        public void TryParseArgs_BadCollect_RejectsCollectInvalid(string raw)
        {
            Assert.False(TestCommandMemoryProbe.TryParseArgs("base", raw, out _, out _, out string reason));
            Assert.Equal(TestCommandMemoryProbe.CollectArgInvalidReason, reason);
            Assert.Equal("memoryprobe-collect-invalid", reason);
        }

        [Fact]
        public void Reasons_AreTheParseTokensInOrder()
        {
            Assert.Equal(new[] { TestCommandMemoryProbe.LabelArgMissingReason,
                TestCommandMemoryProbe.LabelArgInvalidReason,
                TestCommandMemoryProbe.CollectArgInvalidReason }, TestCommandMemoryProbe.Reasons);
            Assert.Equal(new[] { TestCommandMemoryProbe.TimeoutReason,
                TestCommandMemoryProbe.MeasureFailedReason }, TestCommandMemoryProbe.ErrorReasons);
        }

        // ----- poll -----

        [Fact]
        public void DecidePoll_WaitsForTheUnloadThenTheSettleFrames()
        {
            Assert.Equal(MemoryProbePollOutcome.NotYet, TestCommandMemoryProbe.DecidePoll(false, 0, false));
            Assert.Equal(MemoryProbePollOutcome.NotYet, TestCommandMemoryProbe.DecidePoll(true, 0, false));
            Assert.Equal(MemoryProbePollOutcome.NotYet,
                TestCommandMemoryProbe.DecidePoll(true, TestCommandMemoryProbe.SettleFrames - 1, false));
            Assert.Equal(MemoryProbePollOutcome.Measure,
                TestCommandMemoryProbe.DecidePoll(true, TestCommandMemoryProbe.SettleFrames, false));
        }

        [Fact]
        public void DecidePoll_SettledWinsOverAnExpiredBudget_ElseTimesOut()
        {
            Assert.Equal(MemoryProbePollOutcome.Measure,
                TestCommandMemoryProbe.DecidePoll(true, TestCommandMemoryProbe.SettleFrames, true));
            Assert.Equal(MemoryProbePollOutcome.TimedOut, TestCommandMemoryProbe.DecidePoll(false, 0, true));
            Assert.Equal(MemoryProbePollOutcome.TimedOut, TestCommandMemoryProbe.DecidePoll(true, 1, true));
        }

        // ----- material names -----

        [Fact]
        public void MaterialGrowthLine_NamesWhatGrewLargestFirst()
        {
            var before = TestCommandMemoryProbe.CountByName(new[] { "A", "A", "B", "Gone" });
            var now = TestCommandMemoryProbe.CountByName(new[] { "A", "A", "A", "C", "C", "C", "", null, " " });
            Assert.Equal(3, now["(unnamed)"]);
            string line = TestCommandMemoryProbe.FormatMaterialGrowthLine("r2", "r1", before, now);
            Assert.Equal("memprobe-materials label=r2 since=r1 added=7 removed=2 names=3 grown: "
                + "'(unnamed)'+3, 'C'+3, 'A'+1", line);
            // The soak row reads "memprobe label=": this line must not look like a probe.
            Assert.DoesNotContain(TestCommandMemoryProbe.LinePrefix + " label=", line);
        }

        [Fact]
        public void MaterialGrowthLine_FirstProbeHasNone_AndTheListIsBounded()
        {
            var now = new System.Collections.Generic.Dictionary<string, int>();
            for (int i = 0; i < TestCommandMemoryProbe.MaterialNamesListed + 5; i++)
                now["m" + i.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)] = 1;
            Assert.Null(TestCommandMemoryProbe.FormatMaterialGrowthLine("r1", null, null, now));
            string line = TestCommandMemoryProbe.FormatMaterialGrowthLine("r1", "r0",
                new System.Collections.Generic.Dictionary<string, int>(), now);
            Assert.Contains(" names=45 grown: 'm000'+1, ", line);
            Assert.Contains("'m039'+1", line);
            Assert.DoesNotContain("'m040'", line);
        }

        // ----- footprint -----

        [Fact]
        public void SummarizeFootprint_SplitsTheSaveFolder()
        {
            SaveFootprint fp = TestCommandMemoryProbe.SummarizeFootprint(new[]
            {
                F("persistent.sfs", 1000),
                F("persistent.loadmeta", 10),
                F("rff8-cycle1.sfs", 900),
                F("rff8-cycle1.loadmeta", 9),
                F(@"\Backup\persistent (2026-11-30).sfs", 800),
                F("Parsek/Recordings/a.prec", 500),
                F(@"Parsek\Recordings\a_vessel.craft", 50),
                F("Parsek/Saves/parsek_career_start.sfs", 700),
                F("Parsek/GameState/events.cfg", 40),
                F("Parsek/RewindPoints/rp1.sfs", 300),
                F("Parsek/other.txt", 5),
                F("Ships/VAB/x.craft", 70),
            });
            Assert.Equal(4384, fp.SaveBytes);
            Assert.Equal(12, fp.SaveFiles);
            Assert.Equal(1709, fp.NamedSaveBytes);
            Assert.Equal(3, fp.NamedSaveFiles);
            Assert.Equal(4384 - 1709, fp.NetBytes);
            Assert.Equal(9, fp.NetFiles);
            Assert.Equal(1000, fp.PersistentBytes);
            Assert.Equal(1595, fp.ParsekBytes);
            Assert.Equal(6, fp.ParsekFiles);
            Assert.Equal(550, fp.RecordingsBytes);
            Assert.Equal(2, fp.RecordingsFiles);
            Assert.Equal(700, fp.ParsekSavesBytes);
            Assert.Equal(1, fp.ParsekSavesFiles);
            Assert.Equal(40, fp.GameStateBytes);
            Assert.Equal(1, fp.GameStateFiles);
            Assert.Equal(300, fp.RewindPointsBytes);
            Assert.Equal(1, fp.RewindPointsFiles);
        }

        [Fact]
        public void SummarizeFootprint_NullEmptyAndNegativeEntries()
        {
            SaveFootprint empty = TestCommandMemoryProbe.SummarizeFootprint(null);
            Assert.Equal(0, empty.SaveBytes);
            Assert.Equal(0, empty.SaveFiles);
            SaveFootprint fp = TestCommandMemoryProbe.SummarizeFootprint(new[]
            {
                F(null, 5), F("", 5), F("quicksave.sfs", -3),
            });
            Assert.Equal(1, fp.SaveFiles);
            Assert.Equal(0, fp.SaveBytes);
            Assert.Equal(1, fp.NamedSaveFiles);
        }

        [Fact]
        public void AppendFootprint_WritesEveryKeyInOrder_UnavailableWhenNull()
        {
            var sink = new List<KeyValuePair<string, long>>();
            TestCommandMemoryProbe.AppendFootprint(sink, null);
            Assert.Equal(TestCommandMemoryProbe.FootprintKeys.Length, sink.Count);
            for (int i = 0; i < sink.Count; i++)
            {
                Assert.Equal(TestCommandMemoryProbe.FootprintKeys[i], sink[i].Key);
                Assert.Equal(-1, sink[i].Value);
            }

            sink.Clear();
            SaveFootprint fp = TestCommandMemoryProbe.SummarizeFootprint(new[]
            {
                F("persistent.sfs", 100), F("a.sfs", 7), F("Parsek/RewindPoints/r.sfs", 3),
            });
            TestCommandMemoryProbe.AppendFootprint(sink, fp);
            var byKey = new Dictionary<string, long>();
            foreach (var kv in sink) byKey[kv.Key] = kv.Value;
            Assert.Equal(110, byKey["saveBytes"]);
            Assert.Equal(103, byKey["saveBytesNet"]);
            Assert.Equal(2, byKey["saveFilesNet"]);
            Assert.Equal(7, byKey["namedSaveBytes"]);
            Assert.Equal(100, byKey["persistentBytes"]);
            Assert.Equal(3, byKey["rewindPointsBytes"]);
            Assert.Equal(1, byKey["rewindPointsFiles"]);
        }

        // ----- line and payload -----

        [Fact]
        public void FormatLine_IsTheGreppableShape_InvariantUnderAnyCulture()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var metrics = new List<KeyValuePair<string, long>>
                {
                    new KeyValuePair<string, long>("gcBytes", 123456789),
                    new KeyValuePair<string, long>("vessels", -1),
                    new KeyValuePair<string, long>(null, 5),
                };
                string line = TestCommandMemoryProbe.FormatLine("rff8-cycle3", true, metrics, "2.5");
                Assert.Equal("memprobe label=rff8-cycle3 collect=true gcBytes=123456789 vessels=-1 elapsed=2.5s",
                    line);
                Assert.Equal("memprobe label=x collect=false elapsed=?s",
                    TestCommandMemoryProbe.FormatLine("x", false, null, null));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void BuildPayload_LabelThenThePayloadKeysPresent_InPayloadOrder()
        {
            var metrics = new List<KeyValuePair<string, long>>
            {
                new KeyValuePair<string, long>("vessels", 3),
                new KeyValuePair<string, long>("meshes", 99),
                new KeyValuePair<string, long>("gcBytes", 42),
            };
            List<KeyValuePair<string, string>> payload = TestCommandMemoryProbe.BuildPayload("base", metrics);
            Assert.Equal(3, payload.Count);
            Assert.Equal(new KeyValuePair<string, string>("label", "base"), payload[0]);
            Assert.Equal(new KeyValuePair<string, string>("gcBytes", "42"), payload[1]);
            Assert.Equal(new KeyValuePair<string, string>("vessels", "3"), payload[2]);
            Assert.Single(TestCommandMemoryProbe.BuildPayload(null, null));
        }

        [Fact]
        public void PayloadAndFootprintKeys_AreSingleTokens()
        {
            Assert.NotEmpty(TestCommandMemoryProbe.PayloadKeys);
            Assert.NotEmpty(TestCommandMemoryProbe.FootprintKeys);
            foreach (string key in TestCommandMemoryProbe.PayloadKeys)
                Assert.Matches("^[A-Za-z]+$", key);
            foreach (string key in TestCommandMemoryProbe.FootprintKeys)
                Assert.Matches("^[A-Za-z]+$", key);
        }

        [Fact]
        public void ClampUnsigned_SaturatesAtLongMax()
        {
            Assert.Equal(5L, TestCommandMemoryProbe.ClampUnsigned(5UL));
            Assert.Equal(long.MaxValue, TestCommandMemoryProbe.ClampUnsigned(ulong.MaxValue));
        }

        [Fact]
        public void Verb_IsImplementedNonMutatingAndRequiresAGame()
        {
            Assert.Equal(TestCommandVerbClass.Implemented, TestCommandVerbs.Classify("MemoryProbe"));
            Assert.False(TestCommandVerbs.IsStateMutatingVerb("MemoryProbe"));
            Assert.Equal(VerbSceneRequirement.RequiresGameLoaded,
                TestCommandDispatcher.PreconditionTable["MemoryProbe"]);
        }
    }
}
