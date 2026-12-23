using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>The run lengths the Logistics window's candidate rows show, between its sweeps.</summary>
    public class CandidateRunLengthsTests
    {
        private readonly CandidateRunLengths runs = new CandidateRunLengths();
        private readonly object flight = new object();
        private int measured;

        private double Ask(string id, object of, string part, double answer)
            => runs.Of(id, of, part, 100.0, () => { measured++; return answer; });

        // catches: a dry route build on every sweep of an open window.
        [Fact]
        public void MeasuredOnce_UntilWhatItReadsChanges()
        {
            runs.BeginSweep(1);
            Assert.Equal(60.0, Ask("a", flight, "whole", 60.0));
            runs.BeginSweep(1);
            Assert.Equal(60.0, Ask("a", flight, "whole", 1.0));
            Assert.Equal(1, measured);
            Assert.Equal(61.0, Ask("a", flight, "end=b", 61.0));
            var other = new object();
            Assert.Equal(62.0, Ask("a", other, "end=b", 62.0));
            runs.BeginSweep(2);
            Assert.Equal(63.0, Ask("a", other, "end=b", 63.0));
            Assert.Equal(4, measured);
        }

        // catches: one sweep measuring a whole career, or a row going blank while it waits.
        [Fact]
        public void BudgetSpent_TheRowKeepsWhatItKnows()
        {
            runs.BeginSweep(1);
            Assert.Equal(60.0, Ask("old", flight, "whole", 60.0));
            runs.BeginSweep(2);
            for (int i = 0; i < CandidateRunLengths.MeasuresPerSweep; i++)
                Ask("f" + i, flight, "whole", 50.0);
            Assert.Equal(60.0, Ask("old", flight, "whole", 1.0));
            Assert.Equal(100.0, Ask("new", flight, "whole", 1.0));
            runs.EndSweep();
            Assert.Equal(CandidateRunLengths.MeasuresPerSweep + 1, runs.Count);
            runs.BeginSweep(2);
            Assert.Equal(59.0, Ask("old", flight, "whole", 59.0));
            Assert.Equal(58.0, Ask("new", flight, "whole", 58.0));
            runs.EndSweep();
            Assert.Equal(2, runs.Count);
        }

        [Fact]
        public void NothingKnown_ReadsTheRecordedRun()
        {
            runs.BeginSweep(1);
            Assert.Equal(100.0, Ask("a", flight, "whole", double.NaN));
            Assert.Equal(100.0, Ask(null, flight, "whole", 1.0));
            Assert.Equal(100.0, Ask("a", null, "whole", 1.0));
        }
    }
}
