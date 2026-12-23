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

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void EveryFieldSurvivesSaveAndLoad(bool testTooling)
        {
            var written = new RaceFactsNode();
            written.Note(testTooling);
            ConfigNode node = Saved(written);
            Assert.Equal(testTooling ? 1 : 0, node.CountValues);
            Assert.Equal(testTooling, Loaded(node).TestTooling);
            Assert.Equal(node.ToString(), Saved(Loaded(node)).ToString());
        }

        [Fact]
        public void AFactIsNeverTakenBack()
        {
            var facts = new RaceFactsNode();
            facts.Note(true);
            facts.Note(false);
            facts.Load(new ConfigNode(RaceFactsNode.NodeName));
            Assert.True(facts.TestTooling);
        }

        [Fact]
        public void WhatANewerBuildWrote_GoesBackAsItWas()
        {
            var node = new ConfigNode(RaceFactsNode.NodeName);
            node.AddValue("later", "7");
            node.AddNode("LATER_ROW").AddValue("ut", "12.5");
            RaceFactsNode facts = Loaded(node);
            Assert.Equal(node.ToString(), Saved(facts).ToString());
            facts.Note(true);
            node.AddValue("testTooling", "True");
            Assert.Equal(node.ToString(), Saved(facts).ToString());
        }
    }
}
