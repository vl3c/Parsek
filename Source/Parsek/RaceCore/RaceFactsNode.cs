using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// In the save's race node: what is known of the player's own game that no recording and no ledger row
    /// carries (design 7.12, <c>RACE_FACTS</c>). A fact is only ever added: the race scenario puts the loaded one
    /// together with what this game knew already, and a cold load forgets the latter (design 15.7). What a newer
    /// build wrote beside them goes back as it was.
    /// </summary>
    internal sealed class RaceFactsNode : IRaceScenarioChild
    {
        internal const string NodeName = "RACE_FACTS";

        public string ChildNodeName => NodeName;

        private ConfigNode loaded;

        /// <summary>Parsek's test tools were live or ran in this save.</summary>
        internal bool TestTooling { get; private set; }

        /// <summary>
        /// The save's dated marks, each kind and detail once at its least date (<see cref="Standing.SaveMarks"/>):
        /// a mark goes with the player, so a rewind to before it keeps it.
        /// </summary>
        internal readonly List<StandingMark> SaveMarks = new List<StandingMark>();

        internal void Note(bool testTooling, IEnumerable<StandingMark> saveMarks)
        {
            TestTooling |= testTooling;
            foreach (StandingMark mark in saveMarks)
            {
                int at = SaveMarks.FindIndex(m => IsSame(m, mark));
                if (at < 0)
                    SaveMarks.Add(mark);
                else if (mark.UT < SaveMarks[at].UT)
                    SaveMarks[at] = mark;
            }
        }

        public void Load(ConfigNode child)
        {
            loaded = child.CreateCopy();
            Note(child.GetValue(StandingCodec.KeyTestTooling) == bool.TrueString, ReadMarks(child).Values);
        }

        public void Save(ConfigNode child)
        {
            loaded?.CopyTo(child);
            if (TestTooling)
                child.SetValue(StandingCodec.KeyTestTooling, bool.TrueString, true);
            Dictionary<ConfigNode, StandingMark> written = ReadMarks(child);
            foreach (StandingMark mark in SaveMarks)
            {
                string ut = mark.UT.ToString("R", CultureInfo.InvariantCulture);
                bool isThere = false;
                foreach (KeyValuePair<ConfigNode, StandingMark> row in written)
                {
                    if (!IsSame(row.Value, mark))
                        continue;
                    isThere = true;
                    if (mark.UT < row.Value.UT)
                        row.Key.SetValue(StandingCodec.KeyUT, ut);
                }
                if (isThere)
                    continue;
                ConfigNode added = child.AddNode(StandingCodec.NodeSaveMark);
                added.AddValue(StandingCodec.KeyKind, mark.MarkKind);
                added.AddValue(StandingCodec.KeyDetail, mark.Detail);
                added.AddValue(StandingCodec.KeyUT, ut);
            }
        }

        private static bool IsSame(StandingMark a, StandingMark b) => a.MarkKind == b.MarkKind && a.Detail == b.Detail;

        // The marks this build can read; the others go back untouched.
        private static Dictionary<ConfigNode, StandingMark> ReadMarks(ConfigNode child)
        {
            var marks = new Dictionary<ConfigNode, StandingMark>();
            foreach (ConfigNode row in child.GetNodes(StandingCodec.NodeSaveMark))
            {
                string kind = row.GetValue(StandingCodec.KeyKind), detail = row.GetValue(StandingCodec.KeyDetail);
                double ut;
                if (!string.IsNullOrEmpty(kind) && !string.IsNullOrEmpty(detail)
                    && double.TryParse(row.GetValue(StandingCodec.KeyUT), NumberStyles.Float, CultureInfo.InvariantCulture, out ut)
                    && !double.IsNaN(ut) && !double.IsInfinity(ut))
                    marks.Add(row, new StandingMark { MarkKind = kind, Detail = detail, UT = ut });
            }
            return marks;
        }
    }
}
