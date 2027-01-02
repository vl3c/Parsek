namespace Parsek
{
    /// <summary>What a rule answers.</summary>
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
}
