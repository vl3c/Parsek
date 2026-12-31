using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>What a stock part event says about one part, read once by the live side.</summary>
    internal struct ShipHitFacts
    {
        internal uint Pid;
        internal bool SceneChange;
        /// <summary>Stock is unloading the vessel, or already has.</summary>
        internal bool Unloaded;
        internal bool Ghost;
        /// <summary>The running flight records this vessel.</summary>
        internal bool LiveFlight;
        /// <summary>Parsek is removing the vessel, or a rewind is tearing the world down.</summary>
        internal bool ParsekRemoval;
        internal bool Kerbal;
        /// <summary><c>VesselType</c> as text.</summary>
        internal string TypeName;
        /// <summary>The part is the vessel's root.</summary>
        internal bool Root;
        /// <summary>A mod welds two docked parts of the vessel together.</summary>
        internal bool Weld;
        /// <summary>The part breaks off by a joint; false when it dies.</summary>
        internal bool JointBreak;
        /// <summary>That joint holds the part to its parent.</summary>
        internal bool OwnJoint;
    }

    /// <summary>A part that died or broke off, with everything that hung on it.</summary>
    internal sealed class LostParts
    {
        /// <summary>The flightIDs, the lost part itself first.</summary>
        internal readonly List<uint> Uids = new List<uint>();
        /// <summary>Those with crew or a command module.</summary>
        internal readonly List<uint> Vital = new List<uint>();
        /// <summary>The kerbals in them.</summary>
        internal readonly List<string> Crew = new List<string>();
    }

    /// <summary>The parts one ship lost to one hit.</summary>
    internal sealed class ShipHit
    {
        internal uint Pid;
        internal string Guid;
        internal string Name;
        /// <summary>The UT of the first lost part, and of the last.</summary>
        internal double UT;
        internal double LastUT;
        /// <summary>The recording of the flight that did it, judged at the first part; null when none.</summary>
        internal string FlightId;
        /// <summary>The committed recordings the ship continues.</summary>
        internal List<Recording> Owners;
        internal readonly HashSet<uint> Noted = new HashSet<uint>();
        internal readonly List<LostParts> Lost = new List<LostParts>();
    }

    /// <summary>
    /// The parts a recorded ship loses to a flight that does not record it (design 12.9.6). A crash
    /// kills many parts over several frames, so the parts of one ship are gathered until
    /// <see cref="GatherSeconds"/> pass without another one, or the scene ends, the game is saved or
    /// the flight is committed, and handed over as one hit with the UT of the first. A ship that ends
    /// meanwhile is the loss row's (<see cref="ShipEnded"/>). Pure: <see cref="RecordedShipLosses"/>
    /// reads the game. One instance per flight scene.
    /// </summary>
    internal sealed class RecordedShipDamage
    {
        internal const double GatherSeconds = 0.5;
        internal const string FreshSpawnSkip = "spawn death window";

        private readonly Dictionary<uint, ShipHit> gathering = new Dictionary<uint, ShipHit>();
        // Vessel pid -> when it was found to be nobody's recorded ship. Its other parts die in the
        // same moment, and each look-up walks every recording.
        private readonly Dictionary<uint, double> notRecorded = new Dictionary<uint, double>();
        private readonly HashSet<(uint pid, string reason)> loggedSkips = new HashSet<(uint pid, string reason)>();

        internal bool Any => gathering.Count > 0;

        /// <summary>
        /// Pure: why a part that dies or breaks off is no damage to a recorded ship, null when it
        /// can be. The cheap checks that hold for a whole vessel come first.
        /// </summary>
        internal static string SkipReason(ShipHitFacts f)
        {
            if (f.SceneChange) return "scene change";
            if (f.LiveFlight) return "the running flight records it";
            if (f.Ghost) return "ghost";
            if (f.ParsekRemoval) return "a Parsek removal or a rewind";
            if (f.Unloaded) return "being unloaded";
            if (f.Kerbal) return "a kerbal";
            if (f.TypeName != null && f.TypeName.StartsWith("Deployed", StringComparison.Ordinal))
                return "type-" + f.TypeName;
            if (f.Weld) return "a weld of docked parts";
            if (f.JointBreak && !f.OwnJoint) return "not the joint that holds the part";
            if (f.Root) return "root part, the ship ends with it";
            return null;
        }

        /// <summary>One line per ship and reason in a flight scene.</summary>
        internal void LogSkip(uint pid, string name, string reason, double ut)
        {
            if (!loggedSkips.Add((pid, reason)))
                return;
            ParsekLog.Verbose(UnrecordedDepartures.Tag, string.Format(CultureInfo.InvariantCulture,
                "Recorded ship damaged: pid={0} ('{1}') ut={2:F1} not noted: {3}", pid, name ?? "", ut, reason));
        }

        /// <summary>Was this vessel found to be no recorded ship within <see cref="GatherSeconds"/>?</summary>
        internal bool IsKnownNotRecorded(uint pid, double ut)
            => notRecorded.TryGetValue(pid, out double at) && ut >= at && ut - at <= GatherSeconds;

        internal void NoteNotRecorded(uint pid, double ut) => notRecorded[pid] = ut;

        /// <summary>Was this part already lost with an earlier one of the running hit?</summary>
        internal bool IsNoted(uint pid, uint partUid)
            => gathering.TryGetValue(pid, out ShipHit hit) && hit.Noted.Contains(partUid);

        internal ShipHit Find(uint pid) => gathering.TryGetValue(pid, out ShipHit hit) ? hit : null;

        /// <summary>A new hit on a ship: its first lost part follows with <see cref="AddLost"/>.</summary>
        internal ShipHit Begin(ShipHit hit)
        {
            gathering[hit.Pid] = hit;
            return hit;
        }

        /// <summary>
        /// Adds a lost part with what hung on it, minus the parts noted before: a part of a dying
        /// part's subtree without physics dies in a call of its own.
        /// </summary>
        internal static void AddLost(ShipHit hit, LostParts lost, double ut)
        {
            lost.Uids.RemoveAll(uid => uid == 0u || !hit.Noted.Add(uid));
            if (lost.Uids.Count == 0)
                return;
            lost.Vital.RemoveAll(uid => !lost.Uids.Contains(uid));
            hit.Lost.Add(lost);
            hit.LastUT = ut;
        }

        /// <summary>
        /// Every frame while something is gathered: hands over each hit that has had no new part for
        /// <see cref="GatherSeconds"/>. A clock behind the hit, or none, ends it too.
        /// </summary>
        internal void Settle(double ut, Func<ICollection<uint>, bool> anyPartStands, Action<ShipHit, List<uint>, List<string>> damaged)
            => Close(h => !(ut - h.LastUT < GatherSeconds) || ut < h.LastUT, "no further part", anyPartStands, damaged);

        /// <summary>Hands over everything gathered so far.</summary>
        internal void Flush(string reason, Func<ICollection<uint>, bool> anyPartStands, Action<ShipHit, List<uint>, List<string>> damaged)
            => Close(h => true, reason, anyPartStands, damaged);

        private void Close(Predicate<ShipHit> isOver, string reason,
            Func<ICollection<uint>, bool> anyPartStands, Action<ShipHit, List<uint>, List<string>> damaged)
        {
            if (gathering.Count == 0)
                return;
            List<ShipHit> over = new List<ShipHit>(gathering.Values).FindAll(isOver);
            foreach (ShipHit hit in over)
            {
                // Gone before the call, so a throw in it cannot repeat it every frame.
                gathering.Remove(hit.Pid);
                Settled(hit, anyPartStands, out List<uint> parts, out List<string> crew, out int leftOut);
                ParsekLog.Info(UnrecordedDepartures.Tag, string.Format(CultureInfo.InvariantCulture,
                    "Recorded ship hit: pid={0} ('{1}') ut={2:F2} lastUT={3:F2} hits={4} lostParts={5} " +
                    "leftOut={6} closedBy='{7}'{8}",
                    hit.Pid, hit.Name ?? "", hit.UT, hit.LastUT, hit.Lost.Count, parts.Count, leftOut, reason,
                    leftOut > 0 ? ": a broken-off piece with crew or a command part stands, the ship comes back with it" : ""));
                if (parts.Count > 0)
                    damaged(hit, parts, crew);
            }
        }

        /// <summary>
        /// Pure: what the hit cost the ship. A piece that broke off whole and still has crew or a
        /// command part standing is left out with everything on it: without its parts the ship would
        /// come back without the kerbals who live. Judged now and not at the break, because such a
        /// piece often dies a moment later in the same crash.
        /// </summary>
        internal static void Settled(ShipHit hit, Func<ICollection<uint>, bool> anyPartStands,
            out List<uint> parts, out List<string> crew, out int leftOut)
        {
            parts = new List<uint>();
            crew = new List<string>();
            leftOut = 0;
            foreach (LostParts lost in hit.Lost)
            {
                if (lost.Vital.Count > 0 && anyPartStands(lost.Vital))
                {
                    leftOut += lost.Uids.Count;
                    continue;
                }
                parts.AddRange(lost.Uids);
                foreach (string name in lost.Crew)
                    if (!string.IsNullOrEmpty(name) && !crew.Contains(name))
                        crew.Add(name);
            }
        }

        /// <summary>
        /// Pure: <paramref name="uids"/> with the id each part was launched with
        /// (<paramref name="originalUid"/>), distinct, the live id of the first part first: a rewind
        /// can put back the ship under either.
        /// </summary>
        internal static List<uint> WithOriginals(IReadOnlyList<uint> uids, Func<uint, uint> originalUid)
        {
            var seen = new HashSet<uint>();
            var result = new List<uint>();
            for (int i = 0; i < uids.Count; i++)
            {
                if (seen.Add(uids[i])) result.Add(uids[i]);
                uint original = originalUid(uids[i]);
                if (original != 0u && seen.Add(original)) result.Add(original);
            }
            return result;
        }

        /// <summary>
        /// The ship itself is destroyed: its loss row says it all, or a piece with crew or a command
        /// part stands and it is damaged only (<see cref="DamagedShips"/>), which writes nothing.
        /// </summary>
        internal void ShipEnded(uint pid, double ut)
        {
            if (!gathering.TryGetValue(pid, out ShipHit hit))
                return;
            gathering.Remove(pid);
            ParsekLog.Info(UnrecordedDepartures.Tag, string.Format(CultureInfo.InvariantCulture,
                "Recorded ship hit: pid={0} ('{1}') ut={2:F2} lostParts={3} dropped: the ship ends at ut={4:F2}",
                pid, hit.Name ?? "", hit.UT, hit.Noted.Count, ut));
        }
    }
}
