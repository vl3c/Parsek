using Xunit;

namespace Parsek.Tests.SaveRoundTrip
{
    /// <summary>
    /// Field-level save/load round-trip of the race facts in a race save's node (multiplayer R3E-15). Facts of
    /// nothing write nothing, and what a newer build keeps in the same node goes back as it was.
    /// </summary>
    [SaveRoundTripCovers(typeof(RaceFactsNode))]
    public class RaceFactsNodeSaveRoundTripTests
    {
        private static ConfigNode Saved(RaceFactsNode facts)
        {
            var node = new ConfigNode(facts.ChildNodeName);
            facts.Save(node);
            return node;
        }

        private static RaceFactsNode Loaded(ConfigNode node)
        {
            var facts = new RaceFactsNode();
            facts.Load(node);
            return facts;
        }

        private static StandingMark Mark(string detail, double ut, string kind = "research-under-other-tree")
        {
            return new StandingMark { MarkKind = kind, Detail = detail, UT = ut };
        }

        private static readonly StandingMark[] None = new StandingMark[0];

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void EveryFieldSurvivesSaveAndLoad(bool testTooling)
        {
            var written = new RaceFactsNode();
            StandingMark[] marks = testTooling ? new[] { Mark("basicRocketry", 1200.0625), Mark("start", 0.1) } : None;
            written.Note(testTooling, marks);
            ConfigNode node = Saved(written);
            Assert.Equal(testTooling ? 1 : 0, node.CountValues);
            Assert.Equal(marks.Length, node.CountNodes);
            Assert.Equal(testTooling, Loaded(node).TestTooling);
            Assert.Equal(marks, Loaded(node).SaveMarks);
            Assert.Equal(node.ToString(), Saved(Loaded(node)).ToString());
        }

        [Fact]
        public void AFactIsNeverTakenBack()
        {
            var facts = new RaceFactsNode();
            facts.Note(true, new[] { Mark("start", 5) });
            facts.Note(false, None);
            facts.Load(new ConfigNode(RaceFactsNode.NodeName));
            Assert.True(facts.TestTooling);
            Assert.Equal(new[] { Mark("start", 5) }, facts.SaveMarks);
        }

        /// <summary>Whichever is there first, the loaded one or the one this game knows.</summary>
        [Theory]
        [InlineData(5, 9, 5)]
        [InlineData(9, 5, 5)]
        public void AMarkKnownTwice_IsKeptOnce_AtItsLeastDate(double loaded, double known, double kept)
        {
            var saved = new RaceFactsNode();
            saved.Note(false, new[] { Mark("start", loaded) });
            RaceFactsNode facts = Loaded(Saved(saved));
            facts.Note(false, new[] { Mark("start", known), Mark("other", 7), Mark("start", 20, "of-another-kind") });
            var all = new[] { Mark("start", kept), Mark("other", 7), Mark("start", 20, "of-another-kind") };
            Assert.Equal(all, facts.SaveMarks);
            Assert.Equal(all, Loaded(Saved(facts)).SaveMarks);
            Assert.Equal(3, Saved(facts).CountNodes);
        }

        /// <summary>One milestone can be completed twice, after a rewind; a row that does not read goes back as it was.</summary>
        [Fact]
        public void TheDebugCompletions_AreKeptOncePerIdAndDate()
        {
            var a = new StandingDebugCompletion { MilestoneId = "Mun/Orbit", UT = 0.1 + 0.2 };
            var b = new StandingDebugCompletion { MilestoneId = "Mun/Orbit", UT = 5 };
            var written = new RaceFactsNode();
            written.Note(false, None, new[] { a, b, a });
            ConfigNode node = Saved(written);
            ConfigNode unread = node.AddNode("DEBUG_COMPLETION");
            unread.AddValue("id", "Mun/Flyby");
            unread.AddValue("ut", "soon");
            RaceFactsNode facts = Loaded(node);
            Assert.Equal(new[] { a, b }, facts.DebugCompletions);
            facts.Note(false, None, new[] { b });
            Assert.Equal(node.ToString(), Saved(facts).ToString());
            Assert.Equal(3, node.CountNodes);
        }

        /// <summary>The ship of each fly-by, once per id and date; a row that does not read goes back as it was.</summary>
        [Fact]
        public void TheFlybys_AreKeptOncePerIdAndDate()
        {
            var a = new FlybyFact { MilestoneId = "Mun/Flyby", UT = 0.1 + 0.2, CrossedUT = 0.1, Pid = 4000000000, LaunchGuid = "0123456789abcdef0123456789abcdef", RecordingId = "r1" };
            var b = new FlybyFact { MilestoneId = "Mun/Flyby", UT = 5, CrossedUT = 5, RecordedNow = true };
            var c = new FlybyFact { MilestoneId = "Mun/Flyby", UT = 6, CrossedUT = 6, Pid = 8, MissionId = 4000000001 };
            var written = new RaceFactsNode();
            written.Note(false, None, null, new[] { a, b, c, a });
            ConfigNode node = Saved(written);
            ConfigNode unread = node.AddNode(RaceFactsNode.NodeFlyby);
            unread.AddValue("id", "Minmus/Flyby");
            unread.AddValue("ut", "soon");
            RaceFactsNode facts = Loaded(node);
            Assert.Equal(new[] { a, b, c }, facts.Flybys);
            facts.Note(false, None, null, new[] { b });
            Assert.Equal(node.ToString(), Saved(facts).ToString());
            Assert.Equal(4, node.CountNodes);
        }

        [Fact]
        public void WhatANewerBuildWrote_GoesBackAsItWas()
        {
            var node = new ConfigNode(RaceFactsNode.NodeName);
            node.AddValue("later", "7");
            node.AddNode("LATER_ROW").AddValue("ut", "12.5");
            RaceFactsNode facts = Loaded(node);
            Assert.Equal(node.ToString(), Saved(facts).ToString());
            facts.Note(true, None);
            node.AddValue("testTooling", "True");
            Assert.Equal(node.ToString(), Saved(facts).ToString());
        }

        [Fact]
        public void AMarkThisBuildCannotRead_GoesBackAsItWas_AndSoDoesWhatANewerOnePutInOneItCan()
        {
            var node = new ConfigNode(RaceFactsNode.NodeName);
            foreach (string row in new[] { "kind=k|detail=d|ut=soon", "kind=k|ut=5", "detail=d|ut=5", "kind=k|detail=e|ut=NaN",
                "kind=k|detail=start|ut=5|later=7" })
            {
                ConfigNode mark = node.AddNode("SAVE_MARK");
                foreach (string value in row.Split('|'))
                    mark.AddValue(value.Split('=')[0], value.Split('=')[1]);
            }
            RaceFactsNode facts = Loaded(node);
            Assert.Equal(new[] { Mark("start", 5, "k") }, facts.SaveMarks);
            Assert.Equal(node.ToString(), Saved(facts).ToString());
            facts.Note(false, new[] { Mark("start", 4, "k") });
            node.GetNodes("SAVE_MARK")[4].SetValue("ut", "4");
            Assert.Equal(node.ToString(), Saved(facts).ToString());
        }
    }
}
