namespace Parsek
{
    /// <summary>What a rule of <see cref="StatTable"/> answers.</summary>
    internal struct StatValue
    {
        internal double Value;
        /// <summary>When it was done; NaN for a total.</summary>
        internal double UT;
        /// <summary>The flight that shows it; null for a total.</summary>
        internal string RecordingId;

        internal static StatValue Total(double value) => new StatValue { Value = value, UT = double.NaN };

        internal static StatValue Of(double value, double ut, string recordingId) => new StatValue { Value = value, UT = ut, RecordingId = recordingId };
    }

    /// <summary>One number of a player as a standing carries it (<c>S</c>, design 6.1).</summary>
    internal struct StandingStat
    {
        /// <summary>A <see cref="StatEntry.Id"/>, of an entry with many rows with <c>/</c> and the world or the name behind it: <c>peak/Mun</c>.</summary>
        internal string Id;
        /// <summary><see cref="StatEntry.RuleNumber"/> of the build that worked it out.</summary>
        internal int RuleNumber;
        /// <summary>Already rounded to what is shown (<see cref="StatUnits.Round"/>), so that every PC compares the same digits.</summary>
        internal double Value;
        /// <summary>NaN for a total.</summary>
        internal double UT;
        /// <summary>Null for a total.</summary>
        internal string RecordingId;

        internal static int Compare(StandingStat a, StandingStat b) => string.CompareOrdinal(a.Id, b.Id);
    }
}
