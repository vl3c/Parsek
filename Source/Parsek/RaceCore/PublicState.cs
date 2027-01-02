using System.Collections.Generic;

namespace Parsek
{
    /// <summary>One flight of the player's own as the exchange shares it.</summary>
    internal sealed class PublicRecording
    {
        internal readonly string Id;
        internal readonly string TreeId;
        internal readonly double StartUT;
        internal readonly double EndUT;
        /// <summary>The name the player sees, made fit for a race file; a kerbal's own name is never one (design 4.3).</summary>
        internal readonly string VesselName;
        /// <summary>It came off another flight through a decoupler; its tree file says so too.</summary>
        internal readonly bool ParentAnchored;
        /// <summary>With <see cref="Id"/>, the key of the trajectory bytes the save itself holds.</summary>
        internal readonly string PrecHash;
        /// <summary>The name of the shared trajectory file; null while the own mirror does not hold it
        /// (<see cref="OwnMirrorIndex"/>).</summary>
        internal readonly string PrecName;
        /// <summary>With <see cref="Id"/>, the key of the snapshot bytes the save itself holds.</summary>
        internal readonly string GhostHash;
        /// <summary>The ghost looks like the craft, so the save holds the craft's snapshot alone.</summary>
        internal readonly bool GhostFromVessel;
        /// <summary>The name of the shared ghost file; null while the own mirror does not hold it.</summary>
        internal readonly string GhostName;
        /// <summary>The layout of the SHARED trajectory file, whatever layout the save's own has.</summary>
        internal readonly int Format;
        internal readonly int Generation;
        /// <summary>The cheat, debug and test tools used while it was flown, each with its first date.</summary>
        internal readonly IReadOnlyList<StandingMark> Tools;
        /// <summary>The parts on the way to its vessel that keep its dates from scoring (<see cref="UncountedPathWalk"/>).</summary>
        internal readonly IReadOnlyList<StandingMark> Uncounted;
        /// <summary>The place it was launched from, made fit for a race file; null for a flight that does not begin at a launch.</summary>
        internal readonly string LaunchSite;

        internal PublicRecording(string id, string treeId, double startUT, double endUT, string vesselName, bool parentAnchored,
            string precHash, string precName, string ghostHash, bool ghostFromVessel, string ghostName, int format, int generation,
            IReadOnlyList<StandingMark> tools, IReadOnlyList<StandingMark> uncounted = null, string launchSite = null)
        {
            Id = id;
            TreeId = treeId;
            StartUT = startUT;
            EndUT = endUT;
            VesselName = vesselName;
            ParentAnchored = parentAnchored;
            PrecHash = precHash;
            PrecName = precName;
            GhostHash = ghostHash;
            GhostFromVessel = ghostFromVessel;
            GhostName = ghostName;
            Format = format;
            Generation = generation;
            Tools = tools;
            Uncounted = uncounted ?? new StandingMark[0];
            LaunchSite = launchSite;
        }
    }

    /// <summary>One mission and its tree file. The file is whole once every flight in it has its names:
    /// it holds their files' proofs.</summary>
    internal sealed class PublicTree
    {
        internal readonly string Id;
        internal readonly string Name;
        internal readonly byte[] Bytes;
        internal readonly string Name64;
        internal readonly string Proof;

        internal PublicTree(string id, string name, byte[] bytes)
        {
            Id = id;
            Name = name;
            Bytes = bytes;
            Name64 = RaceHash.Name64(bytes);
            Proof = RaceHash.Proof256(bytes);
        }
    }

    /// <summary>A tree that cannot be shared as it is now, and why.</summary>
    internal struct PublicTreeNotReady
    {
        internal string TreeId;
        internal string Reason;
        /// <summary>
        /// The reason passes without a new load of the save, so its flights will be shared. A rival's result
        /// waits until then; it would wait for good for a file that is damaged.
        /// </summary>
        internal bool CanPass;
        /// <summary>Its flights that count now, not fit to share; null when the mission could not be read.</summary>
        internal IReadOnlyList<PublicRecording> Recordings;
        /// <summary>
        /// The ids of all its flights that are still the player's. One that was shared and is not among them
        /// was taken back. Null when that cannot be told now, and then none was.
        /// </summary>
        internal ICollection<string> FlightIds;
    }

    /// <summary>What the player flies in loops at one moment.</summary>
    internal sealed class PublicLoops
    {
        /// <summary>The game's date.</summary>
        internal readonly double NowUT;
        /// <summary>
        /// The loops that can be shared, their dates of beginning and end not filled in. Null in a scene that plans
        /// none, such as an editor: that says nothing about what flies.
        /// </summary>
        internal readonly IReadOnlyList<StandingLoop> Planned;

        /// <summary>Missions whose loop flies and is not worked out yet: nothing is known of them.</summary>
        internal readonly ICollection<string> NotRead;

        /// <summary>Loops (<see cref="StandingLoop.Key"/>) that fly on and have no launch to tell now: their rows stay open.</summary>
        internal readonly ICollection<string> NothingLeft;

        /// <summary>By mission, for those whose ships do not always leave.</summary>
        internal readonly IReadOnlyDictionary<string, LoopDepartures> AtHome;

        internal PublicLoops(double nowUT, IReadOnlyList<StandingLoop> planned, ICollection<string> notRead = null, ICollection<string> nothingLeft = null,
            IReadOnlyDictionary<string, LoopDepartures> atHome = null)
        {
            NowUT = nowUT;
            Planned = planned;
            NotRead = notRead ?? new string[0];
            NothingLeft = nothingLeft ?? new string[0];
            AtHome = atHome ?? new Dictionary<string, LoopDepartures>();
        }
    }

    /// <summary>
    /// Everything the player shares with their rivals, read from the own model at one moment (design
    /// 7.5). Nothing in it changes afterwards, and it holds nothing the design keeps private: no
    /// funds, science, reputation, craft file or crew.
    /// </summary>
    internal sealed class PublicState
    {
        /// <summary>Sorted by id.</summary>
        internal readonly IReadOnlyList<PublicRecording> Recordings;
        /// <summary>Sorted by id.</summary>
        internal readonly IReadOnlyList<PublicTree> Trees;
        internal readonly IReadOnlyList<PublicTreeNotReady> NotReadyTrees;
        /// <summary>As the ledger has them, of every flight (<see cref="MilestoneTable"/> picks).</summary>
        internal readonly IReadOnlyList<PublicMilestone> Milestones;
        /// <summary>What the flights of <see cref="Recordings"/> left standing, in the order of a standing.</summary>
        internal readonly IReadOnlyList<StandingLeftover> Leftovers;
        internal readonly IReadOnlyList<StandingFlag> Flags;
        /// <summary><see cref="Standing.SaveMarks"/>, in one order.</summary>
        internal readonly IReadOnlyList<StandingMark> SaveMarks;
        /// <summary><see cref="Standing.DebugCompletions"/>, in one order.</summary>
        internal readonly IReadOnlyList<StandingDebugCompletion> DebugCompletions;
        /// <summary>Null when neither the date nor the loops are known now.</summary>
        internal readonly PublicLoops Loops;
        /// <summary>The player's own numbers; <see cref="With"/> alone sets them.</summary>
        internal OwnStats Stats = OwnStats.Nothing;
        /// <summary>The last moment any shared flight covers; 0 with none.</summary>
        internal readonly double FrontierUT;

        internal PublicState(List<PublicRecording> recordings, List<PublicTree> trees, List<PublicTreeNotReady> notReadyTrees,
            List<PublicMilestone> milestones, List<StandingLeftover> leftovers = null, List<StandingFlag> flags = null,
            IReadOnlyList<StandingMark> saveMarks = null, IReadOnlyList<StandingDebugCompletion> debugCompletions = null,
            PublicLoops loops = null)
        {
            Loops = loops;
            leftovers = leftovers ?? new List<StandingLeftover>();
            flags = flags ?? new List<StandingFlag>();
            leftovers.Sort(StandingLeftover.Compare);
            flags.Sort(StandingFlag.Compare);
            Leftovers = leftovers.AsReadOnly();
            Flags = flags.AsReadOnly();
            SaveMarks = saveMarks ?? new StandingMark[0];
            DebugCompletions = debugCompletions ?? new StandingDebugCompletion[0];
            recordings.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            trees.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            Recordings = recordings.AsReadOnly();
            Trees = trees.AsReadOnly();
            NotReadyTrees = notReadyTrees.AsReadOnly();
            Milestones = milestones.AsReadOnly();
            foreach (PublicRecording rec in recordings)
            {
                if (rec.EndUT > FrontierUT)
                    FrontierUT = rec.EndUT;
            }
        }

        /// <summary>The same state with these numbers, which are worked out from it.</summary>
        internal PublicState With(OwnStats stats)
        {
            var state = (PublicState)MemberwiseClone();
            state.Stats = stats;
            return state;
        }
    }

    /// <summary>A state, or why there is none to share now.</summary>
    internal struct PublicStateResult
    {
        /// <summary>Null when <see cref="NotReadyReason"/> says why.</summary>
        internal PublicState Shared;
        internal string NotReadyReason;
    }
}
