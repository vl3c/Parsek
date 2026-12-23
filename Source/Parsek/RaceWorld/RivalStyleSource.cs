using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// What tells a rival's ghosts from the player's own and from each other: the rival's name before the
    /// vessel's ("Ana - Kerbal X") and the color of the look the rival picked. One style per rival.
    /// </summary>
    internal sealed class RivalStyleSource : IPlaybackStyleSource
    {
        private const string PrefixSeparator = " - ";

        private readonly Dictionary<string, PlaybackTrajectoryStyle> styles =
            new Dictionary<string, PlaybackTrajectoryStyle>(StringComparer.Ordinal);

        /// <param name="looks">By player id (<see cref="RivalStore.Looks"/>).</param>
        internal RivalStyleSource(IReadOnlyDictionary<string, StandingLook> looks)
        {
            foreach (KeyValuePair<string, StandingLook> look in looks)
                styles[look.Key] = new PlaybackTrajectoryStyle(ColorOf(look.Value.Look), look.Value.DisplayName + PrefixSeparator);
        }

        public PlaybackTrajectoryStyle StyleFor(int index, IPlaybackTrajectory traj)
        {
            return traj is RivalFlight flight ? StyleOf(flight) : null;
        }

        internal PlaybackTrajectoryStyle StyleOf(RivalFlight flight)
        {
            return styles.TryGetValue(flight.Header.PlayerId, out PlaybackTrajectoryStyle style) ? style : null;
        }

        /// <summary>Null for a flight without a label: debris is not worth a name.</summary>
        internal string LabelOf(RivalFlight flight)
        {
            PlaybackTrajectoryStyle style = flight.Header.IsDebris ? null : StyleOf(flight);
            return style != null ? style.LabelPrefix + flight.Header.VesselName : null;
        }

        private static Color ColorOf(int look)
        {
            int rgb = RaceLookTable.LookAt(look).UiRgb;
            return new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);
        }
    }
}
