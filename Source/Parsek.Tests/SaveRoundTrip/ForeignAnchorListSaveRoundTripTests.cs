using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests.SaveRoundTrip
{
    /// <summary>
    /// Field-level save/load round-trip of the FOREIGN_ANCHOR child nodes of a recording's
    /// metadata node (<see cref="ForeignAnchorList"/>): every field of two
    /// <see cref="ForeignAnchorRecord"/> entries is written and read back. A new field on the
    /// record reds this test until the codec carries it.
    /// </summary>
    [Collection("Sequential")]
    [SaveRoundTripCovers(typeof(ForeignAnchorList))]
    public class ForeignAnchorListSaveRoundTripTests : System.IDisposable
    {
        public ForeignAnchorListSaveRoundTripTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        internal static FieldSpec[] Specs() => new[]
        {
            new FieldSpec(typeof(ForeignAnchorRecord)),
        };

        [Fact]
        public void ForeignAnchorList_EveryFieldRoundTrips()
        {
            FieldRoundTrip.UnderCommaCulture(() =>
            {
                var rt = new FieldRoundTrip(Specs(), seed: 31);
                var written = new List<ForeignAnchorRecord>
                {
                    rt.Build<ForeignAnchorRecord>(),
                    rt.Build<ForeignAnchorRecord>(),
                };
                Assert.All(written, e => Assert.NotEqual(0u, e.Pid));

                var node = new ConfigNode("RECORDING");
                ForeignAnchorList.Serialize(node, written);
                Assert.Equal(2, node.GetNodes(ForeignAnchorList.NodeName).Length);

                List<ForeignAnchorRecord> read = ForeignAnchorList.Deserialize(node, "rt-rec");
                Assert.NotNull(read);
                var problems = rt.Diff(written, read, "ForeignAnchorList");
                Assert.True(problems.Count == 0, FieldRoundTrip.Report("ForeignAnchorList", problems));
            });
        }

        [Fact]
        public void ForeignAnchorList_EmptyListWritesNoNode()
        {
            var node = new ConfigNode("RECORDING");
            ForeignAnchorList.Serialize(node, new List<ForeignAnchorRecord>());
            ForeignAnchorList.Serialize(node, null);
            Assert.Empty(node.GetNodes(ForeignAnchorList.NodeName));
            Assert.Null(ForeignAnchorList.Deserialize(node, "rt-rec"));
        }
    }
}
