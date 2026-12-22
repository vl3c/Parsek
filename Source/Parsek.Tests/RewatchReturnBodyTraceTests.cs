using System.Globalization;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The pure half of the rewatch return's body trace (todo REWATCH-RETURN-KSC-GROUND-BLACK):
    /// the active-vessel word, the change key, the line format and the stop rule.
    /// </summary>
    public class RewatchReturnBodyTraceTests
    {
        [Fact]
        public void DescribeActive_NullReference_IsNone()
        {
            Assert.Equal("none", RewatchReturnBodyTrace.DescribeActive(true, false, "x", 5u, true));
        }

        [Fact]
        public void DescribeActive_DeadUnityObject_IsDestroyed()
        {
            Assert.Equal("destroyed", RewatchReturnBodyTrace.DescribeActive(false, false, "x", 5u, true));
        }

        [Fact]
        public void DescribeActive_LiveVessel_NamesItAndTheDroneFlag()
        {
            Assert.Equal("'Parsek Camera' pid=4242 drone=True",
                RewatchReturnBodyTrace.DescribeActive(false, true, "Parsek Camera", 4242u, true));
            Assert.Equal("'Ship' pid=7 drone=False",
                RewatchReturnBodyTrace.DescribeActive(false, true, "Ship", 7u, false));
        }

        [Fact]
        public void ChangeKey_DiffersOnEachField_AndNamesNulls()
        {
            string a = RewatchReturnBodyTrace.ChangeKey("flight", "Kerbin", "none");
            Assert.NotEqual(a, RewatchReturnBodyTrace.ChangeKey("loadingBuffer", "Kerbin", "none"));
            Assert.NotEqual(a, RewatchReturnBodyTrace.ChangeKey("flight", null, "none"));
            Assert.NotEqual(a, RewatchReturnBodyTrace.ChangeKey("flight", "Kerbin", "destroyed"));
            Assert.Equal("(none)|null|none", RewatchReturnBodyTrace.ChangeKey(null, null, null));
        }

        [Fact]
        public void FormatLine_CarriesEveryField_InvariantCulture()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                string line = RewatchReturnBodyTrace.FormatLine("change", 1234, "FixedUpdate", "SPACECENTER",
                    "loadingBuffer#1", "Kerbin", "'Parsek Camera' pid=1 drone=True", true, 0.5f, false,
                    "rewatch-return dest=SPACECENTER");
                Assert.Equal(
                    "stage=change frame=1234 phase=FixedUpdate loadedScene=SPACECENTER unityScene=loadingBuffer#1 "
                    + "currentMainBody=Kerbin activeVessel='Parsek Camera' pid=1 drone=True flightGlobals=True "
                    + "timeScale=0.5 paused=False context=rewatch-return dest=SPACECENTER",
                    line);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void FormatLine_NullBodyReadsNull()
        {
            string line = RewatchReturnBodyTrace.FormatLine("after-request", 1, "request", "SPACECENTER",
                "flight#7", null, null, false, 1f, true, null);
            Assert.Contains("currentMainBody=null", line);
            Assert.Contains("activeVessel=none", line);
            Assert.Contains("flightGlobals=False", line);
            Assert.Contains("paused=True", line);
        }

        [Theory]
        [InlineData(0, 0, 0, false)]
        [InlineData(79, 299, 2999, false)]
        [InlineData(80, 0, 0, true)]
        [InlineData(0, 300, 0, true)]
        [InlineData(0, 0, 3000, true)]
        public void ShouldStop_OnTheLineBudgetTheDestinationWindowOrTheFrameCap(
            int lines, int inDestination, int watched, bool expected)
        {
            Assert.Equal(expected, RewatchReturnBodyTrace.ShouldStop(lines, inDestination, watched));
        }
    }
}
