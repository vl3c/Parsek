using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Which cheat, debug or test tool had been used on a mission by a date (design 7.12). A tool's
    /// effect lasts, so its first use marks everything the mission reaches from then on, whichever of its
    /// flights used it and also after it was switched off, and nothing it had reached before.
    ///
    /// <para>The rows come from another PC and there may be thousands of each, so only the first use is
    /// kept.</para>
    /// </summary>
    internal sealed class FlightTools
    {
        /// <summary>
        /// Parsek's own test tools, as the exporter writes <c>ToolKind.TestTooling</c>. The one kind a test
        /// game lets score. Kept apart from the rest so that it never hides one of them.
        /// </summary>
        internal const string TestTooling = "TestTooling";

        private sealed class FirstUses
        {
            internal StandingMark? OfTestTools;
            internal StandingMark? OfAnother;
        }

        private readonly Dictionary<string, FirstUses> missionOf = new Dictionary<string, FirstUses>(StringComparer.Ordinal);

        internal FlightTools(IEnumerable<StandingRecording> recordings)
        {
            var missions = new Dictionary<string, FirstUses>(StringComparer.Ordinal);
            foreach (StandingRecording rec in recordings)
            {
                FirstUses mission;
                if (!missions.TryGetValue(rec.TreeId, out mission))
                    missions[rec.TreeId] = mission = new FirstUses();
                missionOf[rec.Id] = mission;
                foreach (StandingMark use in rec.Tools)
                {
                    if (use.MarkKind == TestTooling)
                        mission.OfTestTools = Earlier(mission.OfTestTools, use);
                    else
                        mission.OfAnother = Earlier(mission.OfAnother, use);
                }
            }
        }

        /// <summary>
        /// The tool that had been used by the date; null with none. The test tools are named only where no
        /// other one had been.
        /// </summary>
        internal StandingMark? UsedBy(StandingMilestone claim)
        {
            FirstUses mission;
            if (string.IsNullOrEmpty(claim.RecordingId) || !missionOf.TryGetValue(claim.RecordingId, out mission))
                return null;
            return mission.OfAnother?.UT <= claim.UT ? mission.OfAnother
                : mission.OfTestTools?.UT <= claim.UT ? mission.OfTestTools
                : null;
        }

        /// <summary>
        /// The date of the first tool that takes the score of a flight's mission; +Infinity for none. Something was
        /// reached too late for <see cref="UsedBy"/> exactly when it was reached at this date or after it.
        /// </summary>
        /// <param name="testGame">Parsek's own test tools take nothing.</param>
        internal double FirstUse(string recordingId, bool testGame)
        {
            FirstUses mission;
            if (!missionOf.TryGetValue(recordingId, out mission))
                return double.PositiveInfinity;
            double another = mission.OfAnother?.UT ?? double.PositiveInfinity;
            return testGame ? another : Math.Min(another, mission.OfTestTools?.UT ?? double.PositiveInfinity);
        }

        private static StandingMark? Earlier(StandingMark? first, StandingMark use)
        {
            return first?.UT <= use.UT ? first : use;
        }
    }
}
