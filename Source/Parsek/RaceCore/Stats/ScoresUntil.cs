using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Up to which date a flight counts: the earliest of the first tool of its mission, its first part that does not count and the mark on
    /// the save. Something done at a date scores on the board when the date is before it (<see cref="RaceBoard"/>, which judges every claim
    /// by the same rows), so the numbers of the Statistics and Records tabs and the board never disagree about a flight.
    /// </summary>
    internal sealed class ScoresUntil
    {
        private readonly Dictionary<string, double> untilOf = new Dictionary<string, double>(StringComparer.Ordinal);

        /// <param name="testGame"><see cref="RaceManifest.TestGame"/>: Parsek's own test tools take nothing.</param>
        internal ScoresUntil(IReadOnlyCollection<StandingRecording> recordings, IReadOnlyList<StandingMark> saveMarks, bool testGame)
        {
            var tools = new FlightTools(recordings);
            double mark = RaceBoard.First(saveMarks)?.UT ?? double.PositiveInfinity;
            foreach (StandingRecording rec in recordings)
            {
                double part = RaceBoard.First(rec.Uncounted)?.UT ?? double.PositiveInfinity;
                untilOf[rec.Id] = Math.Min(mark, Math.Min(part, tools.FirstUse(rec.Id, testGame)));
            }
        }

        /// <summary>+Infinity when nothing is against it; -Infinity for a flight that is not shared, which never scores.</summary>
        internal double Of(string recordingId)
        {
            double until;
            return recordingId != null && untilOf.TryGetValue(recordingId, out until) ? until : double.NegativeInfinity;
        }
    }
}
