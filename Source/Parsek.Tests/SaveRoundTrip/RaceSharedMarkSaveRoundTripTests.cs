using Xunit;

namespace Parsek.Tests.SaveRoundTrip
{
    /// <summary>
    /// Field-level save/load round-trip of the shared mark in a race save's node: how many of the player's
    /// standings were in the shared folder. A mark of nothing writes nothing and reads back as nothing.
    /// </summary>
    [SaveRoundTripCovers(typeof(RaceSharedMark))]
    public class RaceSharedMarkSaveRoundTripTests
    {
        [Theory]
        [InlineData(1)]
        [InlineData(1234)]
        [InlineData(OwnMirror.MaxSeqStep)]
        public void EveryFieldSurvivesSaveAndLoad(int through)
        {
            FieldRoundTrip.UnderCommaCulture(() =>
            {
                var written = new RaceSharedMark();
                written.Note(through);
                var node = new ConfigNode(written.ChildNodeName);
                written.Save(node);
                var read = new RaceSharedMark();
                read.Load(node);
                var problems = new FieldRoundTrip(new FieldSpec[0], seed: 6200).Diff(written, read, "RaceSharedMark");
                Assert.True(problems.Count == 0, FieldRoundTrip.Report("RaceSharedMark", problems));
                Assert.Equal(through, read.Through);
            });
        }

        [Fact]
        public void AMarkOfNothing_WritesNothing()
        {
            var node = new ConfigNode(RaceSharedMark.NodeName);
            new RaceSharedMark().Save(node);
            Assert.Equal(0, node.CountValues);
            var read = new RaceSharedMark();
            read.Load(node);
            Assert.Equal(0, read.Through);
        }
    }
}
