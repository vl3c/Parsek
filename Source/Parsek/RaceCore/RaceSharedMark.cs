using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// In the save's race node: the highest number of this player's standings that were in the shared folder. A
    /// save that comes to another PC without its race directory still knows by it how many there are, while the
    /// sync program there may bring them one by one (design 7.2). It only grows: what was shared stays shared,
    /// whatever the player loads.
    /// </summary>
    internal sealed class RaceSharedMark : IRaceScenarioChild
    {
        internal const string NodeName = "SHARED";
        internal const string KeyThrough = "through";

        public string ChildNodeName => NodeName;

        internal int Through { get; private set; }

        internal void Note(int seq)
        {
            Through = Math.Max(Through, seq);
        }

        public void Load(ConfigNode child)
        {
            int through;
            if (RaceLinkCodec.TryReadInt(child, KeyThrough, out through, out _) && through <= OwnMirror.MaxSeqStep)
                Note(through);
        }

        public void Save(ConfigNode child)
        {
            if (Through > 0)
                child.AddValue(KeyThrough, Through.ToString(CultureInfo.InvariantCulture));
        }
    }
}
