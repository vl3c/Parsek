using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// How one trajectory is told apart from the player's own: the color of what Parsek draws for
    /// it and the text put before its name. No style at all is null, never an empty instance.
    /// </summary>
    internal sealed class PlaybackTrajectoryStyle
    {
        internal readonly Color Color;

        /// <summary>Complete as it stands, separator included ("Ana - "): a label is prefix + name.</summary>
        internal readonly string LabelPrefix;

        internal PlaybackTrajectoryStyle(Color color, string labelPrefix)
        {
            Color = color;
            LabelPrefix = labelPrefix;
        }
    }

    /// <summary>Gives the style of each trajectory a playback engine or a map display draws.</summary>
    internal interface IPlaybackStyleSource
    {
        /// <param name="index">The trajectory's place in the list the caller plays.</param>
        /// <returns>Null for no style: the trajectory is drawn as the player's own.</returns>
        PlaybackTrajectoryStyle StyleFor(int index, IPlaybackTrajectory traj);
    }
}
