using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The yardstick of the time budget per test. scripts/ci_test_timings.py runs this test in
    /// the same process as the tests it measures a second time, and divides its time by
    /// REFERENCE_SECONDS there to learn how fast the machine is. The amount of work is fixed:
    /// change it, or call Parsek code from it, and the budget moves, so a change here measures
    /// REFERENCE_SECONDS again.
    /// </summary>
    public class TestSpeedReferenceTests
    {
        private const int Rounds = 60;

        [Fact]
        public void AFixedAmountOfWork()
        {
            double sum = 0;
            int words = 0;
            for (int round = 0; round < Rounds; round++)
            {
                sum += Orbits();
                words += Texts(round);
            }
            Assert.InRange(sum / Rounds, 9.4e4, 9.5e4);
            Assert.Equal(Rounds * 4000, words);
        }

        // Kepler's equation, the inner loop of the loop and route timing tests.
        private static double Orbits()
        {
            double sum = 0;
            for (int i = 0; i < 30000; i++)
            {
                double m = i * (2 * Math.PI / 30000), e = 0.3, x = m;
                for (int k = 0; k < 8; k++)
                    x -= (x - e * Math.Sin(x) - m) / (1 - e * Math.Cos(x));
                sum += Math.Atan2(Math.Sqrt(1 - e * e) * Math.Sin(x), Math.Cos(x) - e) + Math.PI;
            }
            return sum;
        }

        // Text built, searched and kept in tables, as the save and source sweeps do.
        private static int Texts(int round)
        {
            var text = new StringBuilder();
            for (int i = 0; i < 4000; i++)
                text.Append("key").Append(i).Append(" = ").Append((i * 0.5 + round).ToString("R", CultureInfo.InvariantCulture)).Append('\n');
            var table = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (string line in text.ToString().Split('\n'))
            {
                int at = line.IndexOf(" = ", StringComparison.Ordinal);
                if (at > 0) table[line.Substring(0, at)] = double.Parse(line.Substring(at + 3), CultureInfo.InvariantCulture);
            }
            int found = Regex.Matches(text.ToString(), @"(?<![A-Za-z0-9_])key[0-9]+ = ").Count;
            return found == table.Count ? found : -1;
        }
    }
}
