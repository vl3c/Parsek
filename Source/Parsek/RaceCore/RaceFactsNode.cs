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

        /// <summary>The milestones a debug button completed, each id and date once (<see cref="Standing.DebugCompletions"/>).</summary>
        internal readonly List<StandingDebugCompletion> DebugCompletions = new List<StandingDebugCompletion>();
        private readonly HashSet<string> completions = new HashSet<string>();

        /// <summary>The ships that reached a body first, each id and date once.</summary>
        internal readonly List<FlybyFact> Flybys = new List<FlybyFact>();
        private readonly HashSet<string> flybys = new HashSet<string>();

        internal const string NodeFlyby = "FLYBY";
        private const string KeyCrossedUT = "crossedUT", KeyRecordedNow = "recordedNow", KeyPid = "pid", KeyGuid = "guid", KeyMission = "mission";

        internal void Note(bool testTooling, IEnumerable<StandingMark> saveMarks, IEnumerable<StandingDebugCompletion> debugCompletions = null,
            IEnumerable<FlybyFact> flybysSeen = null)
        {
            foreach (FlybyFact flyby in flybysSeen ?? new FlybyFact[0])
            {
                if (flybys.Add(KeyOf(flyby)))
                    Flybys.Add(flyby);
            }
            foreach (StandingDebugCompletion completion in debugCompletions ?? new StandingDebugCompletion[0])
            {
                if (completions.Add(KeyOf(completion)))
                    DebugCompletions.Add(completion);
            }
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
            Note(child.GetValue(StandingCodec.KeyTestTooling) == bool.TrueString, ReadMarks(child).Values,
                ReadDebugCompletions(child), ReadFlybys(child));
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
            var there = new HashSet<string>(ReadDebugCompletions(child).ConvertAll(KeyOf));
            foreach (StandingDebugCompletion completion in DebugCompletions)
            {
                if (there.Contains(KeyOf(completion)))
                    continue;
                ConfigNode added = child.AddNode(StandingCodec.NodeDebugCompletion);
                added.AddValue(StandingCodec.KeyId, completion.MilestoneId);
                added.AddValue(StandingCodec.KeyUT, completion.UT.ToString("R", CultureInfo.InvariantCulture));
            }
            there = new HashSet<string>(ReadFlybys(child).ConvertAll(KeyOf));
            foreach (FlybyFact flyby in Flybys)
            {
                if (there.Contains(KeyOf(flyby)))
                    continue;
                ConfigNode added = child.AddNode(NodeFlyby);
                added.AddValue(StandingCodec.KeyId, flyby.MilestoneId);
                added.AddValue(StandingCodec.KeyUT, flyby.UT.ToString("R", CultureInfo.InvariantCulture));
                added.AddValue(KeyCrossedUT, flyby.CrossedUT.ToString("R", CultureInfo.InvariantCulture));
                if (flyby.RecordedNow)
                    added.AddValue(KeyRecordedNow, bool.TrueString);
                if (flyby.Pid != 0)
                    added.AddValue(KeyPid, flyby.Pid.ToString(CultureInfo.InvariantCulture));
                if (flyby.LaunchGuid != null)
                    added.AddValue(KeyGuid, flyby.LaunchGuid);
                if (flyby.RecordingId != null)
                    added.AddValue(StandingCodec.KeyRecordingId, flyby.RecordingId);
                if (flyby.MissionId != 0)
                    added.AddValue(KeyMission, flyby.MissionId.ToString(CultureInfo.InvariantCulture));
            }
        }

        private static string KeyOf(FlybyFact flyby)
        {
            return flyby.UT.ToString("R", CultureInfo.InvariantCulture) + " " + flyby.MilestoneId;
        }

        private static List<FlybyFact> ReadFlybys(ConfigNode child)
        {
            var read = new List<FlybyFact>();
            foreach (ConfigNode row in child.GetNodes(NodeFlyby))
            {
                var flyby = new FlybyFact
                {
                    MilestoneId = row.GetValue(StandingCodec.KeyId), RecordedNow = row.GetValue(KeyRecordedNow) == bool.TrueString,
                    LaunchGuid = row.GetValue(KeyGuid), RecordingId = row.GetValue(StandingCodec.KeyRecordingId),
                };
                uint.TryParse(row.GetValue(KeyPid), NumberStyles.None, CultureInfo.InvariantCulture, out flyby.Pid);
                uint.TryParse(row.GetValue(KeyMission), NumberStyles.None, CultureInfo.InvariantCulture, out flyby.MissionId);
                if (!string.IsNullOrEmpty(flyby.MilestoneId) && TryReadDate(row, out flyby.UT) && TryReadDate(row, out flyby.CrossedUT, KeyCrossedUT))
                    read.Add(flyby);
            }
            return read;
        }

        private static string KeyOf(StandingDebugCompletion completion)
        {
            return completion.UT.ToString("R", CultureInfo.InvariantCulture) + " " + completion.MilestoneId;
        }

        private static List<StandingDebugCompletion> ReadDebugCompletions(ConfigNode child)
        {
            var read = new List<StandingDebugCompletion>();
            foreach (ConfigNode row in child.GetNodes(StandingCodec.NodeDebugCompletion))
            {
                string id = row.GetValue(StandingCodec.KeyId);
                double ut;
                if (!string.IsNullOrEmpty(id) && TryReadDate(row, out ut))
                    read.Add(new StandingDebugCompletion { MilestoneId = id, UT = ut });
            }
            return read;
        }

        private static bool TryReadDate(ConfigNode row, out double ut, string key = StandingCodec.KeyUT)
        {
            return double.TryParse(row.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out ut)
                && !double.IsNaN(ut) && !double.IsInfinity(ut);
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
                if (!string.IsNullOrEmpty(kind) && !string.IsNullOrEmpty(detail) && TryReadDate(row, out ut))
                    marks.Add(row, new StandingMark { MarkKind = kind, Detail = detail, UT = ut });
            }
            return marks;
        }
    }
}
