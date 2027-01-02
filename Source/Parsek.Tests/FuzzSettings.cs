using System;
using System.Globalization;

namespace Parsek.Tests
{
    /// <summary>
    /// The two settings every seeded fuzzer reads. Unset, a fuzzer runs its short default, so
    /// the normal test run stays fast.
    /// </summary>
    internal static class FuzzSettings
    {
        /// <summary><c>PARSEK_FUZZ_ITERATIONS</c>: how many cases to run; 0 when unset.</summary>
        internal static int Iterations => Read("PARSEK_FUZZ_ITERATIONS");

        /// <summary><c>PARSEK_FUZZ_SEED</c>: added to the first seed, so a deep run covers new
        /// cases, and with 1 iteration replays the one a failure named; 0 when unset.</summary>
        internal static int SeedOffset => Read("PARSEK_FUZZ_SEED");

        private static int Read(string name)
        {
            int n;
            return int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out n) && n > 0 ? n : 0;
        }
    }
}