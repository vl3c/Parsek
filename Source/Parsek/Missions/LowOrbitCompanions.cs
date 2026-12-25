using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What flies beside a ship that waits in its low orbit (<see cref="LowOrbitWait"/>). A dropped stage up
    /// there is carried round with it. A ship left on an orbit of its own goes on round it through the wait and
    /// stays ahead of its recording by it, and its orbit keeps the turn the climb was flown with. A stage that
    /// comes down on the planet afterwards would come down beside its place, or hang on its way: a launch that
    /// waits leaves it out, as one with changed laps does (<see cref="LandingAfterLaps"/>).
    /// </summary>
    internal sealed class LowOrbitCompanions
    {
        /// <summary>None, for a flight that waits nowhere.</summary>
        internal static readonly LowOrbitCompanions None = new LowOrbitCompanions();

        private readonly HashSet<string> goOn = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<int> goOnMembers = new HashSet<int>();
        private readonly HashSet<string> stand = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<int> comeDown = new HashSet<int>();

        internal void AddGoesOn(int member, string recordingId)
        {
            goOnMembers.Add(member);
            if (!string.IsNullOrEmpty(recordingId))
                goOn.Add(recordingId);
        }

        /// <summary>A ship that stands on the ground through all of the flight.</summary>
        internal void AddStands(string recordingId)
        {
            if (!string.IsNullOrEmpty(recordingId))
                stand.Add(recordingId);
        }

        /// <summary>True for a recording whose path the wait does not turn. Pure.</summary>
        internal bool TurnsWithGround(string recordingId)
            => recordingId != null && (goOn.Contains(recordingId) || stand.Contains(recordingId));

        internal void AddComesDown(int index) => comeDown.Add(index);

        internal bool GoesOn(int member) => goOnMembers.Contains(member);

        internal bool GoesOn(string recordingId) => recordingId != null && goOn.Contains(recordingId);

        internal bool ComesDown(int index) => comeDown.Contains(index);

        public override string ToString() => goOn.Count + " go on, " + stand.Count + " stand, " + comeDown.Count + " left out";
    }
}
