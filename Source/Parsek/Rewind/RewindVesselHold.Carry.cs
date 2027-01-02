using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The holds of ships that are in no world the next load reads. A ship an earlier rewind, a
    // Re-Fly or a flight's chain feed took out of the world is in no save written while it was held,
    // so a load that lands in such a save cannot find it again from the vessels it has: the hold is
    // the only trace of it, and it comes over with its copy (owner rule 2026-12-30: a ship that
    // exists at a time and is used later by a saved flight is a ghost until that flight takes it).
    // The rescue pickup holds have their own carry (RewindVesselHold.RescuePod.cs), because a pod is
    // released in place and may have been put back since.
    internal static partial class RewindVesselHold
    {
        internal const string HeldAtUTKey = "heldAtUT";
        internal const string WaitsForPlaceKey = "waitsForPlace";
        /// <summary>Written on a hold by the splice of a landed save only, never by a game save.</summary>
        internal const string LandedSaveHoldKey = "inLandedSave";

        /// <summary>Pure: two holds of one ship (<see cref="IsSameHeldVessel"/>).</summary>
        private static bool IsSameShip(Hold a, Hold b)
        {
            return a?.Entry != null && b?.Entry != null
                && IsSameHeldVessel(a.Entry.Pid, a.Entry.LaunchGuid, b.Entry.Pid, b.Entry.LaunchGuid);
        }

        internal static bool ContainsShip(IReadOnlyList<Hold> list, Hold hold)
        {
            for (int i = 0; list != null && i < list.Count; i++)
                if (IsSameShip(list[i], hold)) return true;
            return false;
        }

        /// <summary>
        /// Pure: the holds, other than rescue pickup holds, that a load which recomputes the holds
        /// (a plain rewind, a Re-Fly start, a Discard Re-fly) has to bring over: the ship is not in
        /// <paramref name="world"/>, its first claim is after <paramref name="landingUT"/>, it has a
        /// copy, and it existed at the landing. The landed save's own hold proves that; a hold only
        /// the session has proves it when it was taken at or before the landing
        /// (<see cref="Hold.HeldAtUT"/>), so a ship launched after the landing never comes over.
        /// Where both have the ship the landed save's copy wins: it is the ship as that world last
        /// had it, while the session's may come from a rewind to another time. (An orbit is carried
        /// on by its elements, so an older copy still stands at the right place.) Every result is
        /// marked <see cref="Hold.Carried"/> and is rescanned against the saved flights before it
        /// counts. With an unknown clock (NaN) the landed save's holds come over and that rescan
        /// decides; the session's alone do not. <paramref name="savedIsLandedFile"/>: the loaded node is the landed save's own (a
        /// Re-Fly start), not the session's with the landed holds spliced in.
        /// </summary>
        internal static List<Hold> CarryHolds(
            IReadOnlyList<Hold> memory, IReadOnlyList<Hold> saved, bool savedIsLandedFile, double landingUT,
            IReadOnlyList<(uint pid, string guid)> world)
        {
            var result = new List<Hold>();
            void Add(IReadOnlyList<Hold> from, bool landed, bool landedOnly)
            {
                for (int i = 0; from != null && i < from.Count; i++)
                {
                    Hold h = from[i];
                    if (h?.Entry == null || h.Entry.Pid == 0u || h.Snapshot == null || IsRescueHold(h))
                        continue;
                    if (landedOnly && !landed && !h.InLandedSave)
                        continue;
                    bool existed = landedOnly || h.HeldAtUT <= landingUT;
                    if (!existed || h.Entry.FirstClaimUT <= landingUT
                        || IsHeldVesselInWorld(h.Entry, world) || ContainsShip(result, h))
                        continue;
                    result.Add(new Hold
                    {
                        Entry = h.Entry, VesselName = h.VesselName, Snapshot = h.Snapshot,
                        HeldAtUT = h.HeldAtUT, WaitsForParts = h.WaitsForParts, Carried = true,
                        Beside = h.Beside,
                    });
                }
            }
            Add(saved, savedIsLandedFile, landedOnly: true);
            Add(memory, false, landedOnly: false);
            return result;
        }

        /// <summary>The ships a load brought over (<see cref="CarryHolds"/>) that no scan has checked yet.</summary>
        internal static List<(uint pid, string guid)> CarriedShips() => IdentitiesOf(holds.FindAll(h => h.Carried));

        /// <summary>The held ships, the session's and those of <paramref name="landedParsekNode"/> (the rewind
        /// save's own node), that a plain rewind to a world of <paramref name="world"/> will bring over, asked
        /// before its load.</summary>
        internal static List<(uint pid, string guid)> ShipsComingOver(
            double landingUT, IReadOnlyList<(uint pid, string guid)> world, ConfigNode landedParsekNode) =>
            IdentitiesOf(CarryHolds(holds, ReadShipHolds(landedParsekNode), savedIsLandedFile: true, landingUT, world));

        private static List<(uint pid, string guid)> IdentitiesOf(List<Hold> ships) =>
            ships.ConvertAll(h => (h.Entry.Pid, VesselLaunchIdentity.NormalizeGuid(h.Entry.LaunchGuid)));

        /// <summary>
        /// Pure: the holds of <paramref name="parsekNode"/> other than rescue pickup holds: a landed
        /// save's ships that are held in its world.
        /// </summary>
        internal static List<Hold> ReadShipHolds(ConfigNode parsekNode)
        {
            List<Hold> all = LoadFrom(parsekNode);
            all.RemoveAll(h => h.Entry.Pid == 0u || IsRescueHold(h));
            return all;
        }

        /// <summary>
        /// Pure: the carried rescue pods whose first use now is a flight of their own (a dock, a
        /// recovery, a flight; <paramref name="podUses"/>), which
        /// <see cref="DropRescueHoldsTheFutureUses"/> drops as pods to release at the pickup. They are
        /// ships like any other then: held, and drawn, until that flight. One held only after the landing
        /// (<see cref="Hold.HeldAtUT"/>) is left out: its flight can be the one that launches it.
        /// </summary>
        internal static List<Hold> SelectPodsHeldForTheirOwnUse(
            IReadOnlyList<Hold> carried, IReadOnlyList<ReFlyHoldEntry> podUses, double landingUT,
            IReadOnlyList<(uint pid, string guid)> world)
        {
            var result = new List<Hold>();
            for (int i = 0; carried != null && i < carried.Count; i++)
            {
                Hold h = carried[i];
                if (h?.Snapshot == null || h.HeldAtUT > landingUT
                    || !IsCarriedRescueHold(h, landingUT, world)) continue;
                for (int u = 0; podUses != null && u < podUses.Count; u++)
                    if (podUses[u] != null
                        && IsSameHeldVessel(podUses[u].Pid, podUses[u].LaunchGuid, h.Entry.Pid, h.Entry.LaunchGuid)
                        && !string.Equals(podUses[u].Evidence, ReFlyInvokeHold.EvidenceRescue, StringComparison.Ordinal))
                    {
                        result.Add(h);
                        break;
                    }
            }
            return result;
        }

        /// <summary>
        /// Pure: writes the landed save's own ship holds (<see cref="ReadShipHolds"/>) into the
        /// session node spliced around its world, each marked as the landed save's
        /// (<see cref="LandedSaveHoldKey"/>). A hold the session node has of the same ship is
        /// replaced, unless it is a rescue pickup hold, which keeps its own carry. Returns how many
        /// were written.
        /// </summary>
        internal static int AddLandedShipHolds(ConfigNode parsekNode, IReadOnlyList<Hold> landed)
        {
            if (parsekNode == null || landed == null || landed.Count == 0)
                return 0;
            List<Hold> kept = LoadFrom(parsekNode);
            var write = new List<Hold>();
            for (int i = 0; i < landed.Count; i++)
            {
                Hold h = landed[i];
                if (h?.Entry == null || h.Entry.Pid == 0u || ContainsShip(write, h)) continue;
                Hold session = kept.Find(k => IsSameShip(k, h));
                if (session != null && IsRescueHold(session)) continue;
                if (session != null) kept.Remove(session);
                write.Add(h);
            }
            if (write.Count == 0)
                return 0;
            ConfigNode root = parsekNode.GetNode(NodeName) ?? parsekNode.AddNode(NodeName);
            root.RemoveNodes(HoldNodeName);
            for (int i = 0; i < kept.Count; i++)
                WriteHoldNode(root, kept[i]);
            for (int i = 0; i < write.Count; i++)
                WriteHoldNode(root, write[i]).AddValue(LandedSaveHoldKey, "True");
            return write.Count;
        }

        /// <summary>
        /// Pure: the world a set of carried ships would be, for the future-use scan: each ship's
        /// identity and kerbals, the space objects among them, and their root parts. The holds must
        /// have distinct pids (<see cref="SplitByPid"/>).
        /// </summary>
        internal static List<(uint pid, string guid, IList<string> crew)> BuildCarriedWorld(
            IReadOnlyList<Hold> carried,
            out Dictionary<uint, string> spaceObjects,
            out Dictionary<uint, ReFlyInvokeHold.RootPartWitness> rootParts)
        {
            var world = new List<(uint pid, string guid, IList<string> crew)>();
            spaceObjects = new Dictionary<uint, string>();
            rootParts = new Dictionary<uint, ReFlyInvokeHold.RootPartWitness>();
            for (int i = 0; i < carried.Count; i++)
            {
                Hold h = carried[i];
                CapturedWorldVessel ship = CapturedWorldVessel.FromVesselNode(h.Snapshot, isGhost: false);
                uint pid = h.Entry.Pid;
                string guid = VesselLaunchIdentity.NormalizeGuid(h.Entry.LaunchGuid) ?? ship.Guid;
                world.Add((pid, guid, ship.Crew));
                if (string.Equals(ship.TypeName, "SpaceObject", StringComparison.Ordinal) && guid != null)
                    spaceObjects[pid] = guid;
                rootParts[pid] = new ReFlyInvokeHold.RootPartWitness(guid, ReadRootPartUid(h.Snapshot))
                    { PieceOf = DamagedShips.ShipOfPiece(h.Snapshot) };
            }
            return world;
        }

        private static uint ReadRootPartUid(ConfigNode vessel)
        {
            ConfigNode[] parts = vessel.GetNodes("PART");
            int root;
            if (!int.TryParse(vessel.GetValue("root"), NumberStyles.Integer, ic, out root))
                root = 0;
            uint uid;
            return root >= 0 && root < parts.Length
                && uint.TryParse(parts[root].GetValue("uid"), NumberStyles.Integer, ic, out uid) ? uid : 0u;
        }

        /// <summary>
        /// Pure: <paramref name="carried"/> in groups with no pid twice: the scan answers by pid, and
        /// two launches of one craft share it.
        /// </summary>
        internal static List<List<Hold>> SplitByPid(IReadOnlyList<Hold> carried)
        {
            var groups = new List<List<Hold>>();
            for (int i = 0; i < carried.Count; i++)
            {
                Hold h = carried[i];
                List<Hold> group = groups.Find(g => !g.Exists(o => o.Entry.Pid == h.Entry.Pid));
                if (group == null)
                    groups.Add(group = new List<Hold>());
                group.Add(h);
            }
            return groups;
        }

        /// <summary>
        /// Pure: what the saved flights say now about each carried ship. One that a flight still
        /// uses stays held, with that use as its new first claim. One the player recovered or
        /// terminated by hand later (<paramref name="leavesLater"/>, no recording says so) keeps its
        /// hold as it is. One nothing uses any more (its flight was deleted, replaced or will not
        /// play) goes to <paramref name="unused"/>: a ship of that world with no saved future is the
        /// player's again, exactly as a ship that is in the landed world stays real when nothing
        /// uses it.
        /// </summary>
        internal static List<Hold> ResolveCarriedHolds(
            IReadOnlyList<Hold> carried,
            IList<ReFlyHoldEntry> chainEntries,
            IList<ReFlyHoldEntry> futureEntries,
            Func<Hold, bool> leavesLater,
            List<Hold> unused)
        {
            var held = new List<Hold>();
            for (int i = 0; i < carried.Count; i++)
            {
                Hold h = carried[i];
                List<ReFlyHoldEntry> uses = Merge(EntriesOf(h, chainEntries), EntriesOf(h, futureEntries));
                bool leaves = uses.Count == 0 && leavesLater != null && leavesLater(h);
                if (uses.Count == 0 && !leaves)
                {
                    unused.Add(h);
                    ParsekLog.Info(Tag, string.Format(ic,
                        "Carried hold has no later flight any more: pid={0} name='{1}' guid={2} rec={3} firstClaimUT={4:F1}",
                        h.Entry.Pid, h.VesselName ?? "(unnamed)", h.Entry.LaunchGuid ?? "(none)",
                        h.Entry.RecordingId ?? "(none)", h.Entry.FirstClaimUT));
                    continue;
                }
                ReFlyHoldEntry entry = leaves ? h.Entry : uses[0];
                if (string.IsNullOrEmpty(entry.LaunchGuid))
                    entry.LaunchGuid = h.Entry.LaunchGuid;
                var kept = new Hold
                {
                    Entry = entry, VesselName = h.VesselName, Snapshot = h.Snapshot,
                    HeldAtUT = h.HeldAtUT, WaitsForParts = h.WaitsForParts, Beside = h.Beside,
                };
                held.Add(kept);
                ParsekLog.Info(Tag, string.Format(ic,
                    "Carried hold kept: pid={0} name='{1}' guid={2} rec={3} firstClaimUT={4:F1} was={5:F1} evidence={6} flying={7}",
                    entry.Pid, h.VesselName ?? "(unnamed)", entry.LaunchGuid ?? "(none)", entry.RecordingId ?? "(none)",
                    entry.FirstClaimUT, h.Entry.FirstClaimUT, entry.Evidence ?? "(none)", entry.FlyingRecordingIds.Count));
            }
            return held;
        }

        /// <summary>
        /// Pure: does a saved flight of another ship that goes on after <paramref name="landingUT"/>
        /// carry <paramref name="kerbal"/> (a crew row of <paramref name="rows"/>)? A flight that ended
        /// before the landing says only where he came from, one of the held ship that he is aboard it.
        /// </summary>
        internal static bool FliesOnAnotherShipLater(
            string kerbal, Hold hold, double landingUT, IReadOnlyList<GameAction> rows,
            IReadOnlyList<Recording> recordings)
        {
            for (int i = 0; rows != null && i < rows.Count; i++)
            {
                GameAction row = rows[i];
                if (row == null || row.Type != GameActionType.KerbalAssignment
                    || !string.Equals(row.KerbalName, kerbal, StringComparison.Ordinal))
                    continue;
                for (int r = 0; recordings != null && r < recordings.Count; r++)
                {
                    Recording rec = recordings[r];
                    if (rec != null && string.Equals(rec.RecordingId, row.RecordingId, StringComparison.Ordinal)
                        && rec.EndUT > landingUT
                        && !VesselLaunchIdentity.SpawnStampHeldBy(rec, hold.Entry.Pid, hold.Entry.LaunchGuid)
                        && !VesselLaunchIdentity.LiveVesselIsRecordedLaunch(rec, hold.Entry.Pid, hold.Entry.LaunchGuid))
                        return true;
                }
            }
            return false;
        }

        private static List<ReFlyHoldEntry> EntriesOf(Hold hold, IList<ReFlyHoldEntry> entries)
        {
            var result = new List<ReFlyHoldEntry>();
            for (int i = 0; entries != null && i < entries.Count; i++)
                if (entries[i] != null && IsSameHeldVessel(
                        entries[i].Pid, entries[i].LaunchGuid, hold.Entry.Pid, hold.Entry.LaunchGuid))
                    result.Add(entries[i]);
            return result;
        }

        /// <summary>
        /// Keeps a hold for a ship a flight scene has just taken out of the world, or tracks without a
        /// live vessel (a Re-Fly's hold, the ghost chain feed): the scene's own bookkeeping ends with
        /// the scene and a Re-Fly's marker with its merge, but the ship stays out of every save written
        /// from now on. A hold of the ship whose claim is still ahead stays as it is (its copy may be
        /// the rewind save's, the ship before its later flight); one whose claim has passed is
        /// replaced. Nothing is kept for a claim the clock has reached. Returns whether one was added.
        /// <paramref name="seatWhoFlew"/> puts the stand-ins who flew back in their seats in the kept copy
        /// (<see cref="VesselSpawner.SeatWhoFlewInAHold"/>): the copy of a live ship names the owner there; a
        /// rewind save's, as every other hold has it, names who is aboard, and the hold puts the ship back as it is.
        /// <paramref name="worldItLeft"/>: the ships of the world it has just been taken out of; null when it was
        /// out of it already.
        /// </summary>
        internal static bool KeepShipTakenFromTheWorld(
            ReFlyHoldEntry entry, string vesselName, ConfigNode copy, double nowUT, string reason,
            Action<ConfigNode> seatWhoFlew, Func<List<CapturedWorldVessel>> worldItLeft = null)
        {
            if (entry == null || entry.Pid == 0u || copy == null || entry.FirstClaimUT <= nowUT)
                return false;
            var hold = new Hold
            {
                Entry = entry, VesselName = vesselName, Snapshot = copy.CreateCopy(), HeldAtUT = nowUT,
            };
            for (int i = holds.Count - 1; i >= 0; i--)
            {
                if (!IsSameShip(holds[i], hold)) continue;
                if (!(holds[i].Entry.FirstClaimUT <= nowUT)) return false;
                holds.RemoveAt(i);
            }
            seatWhoFlew?.Invoke(hold.Snapshot);
            if (worldItLeft != null)
                NoteBesideLive(hold, WorldOrNull(worldItLeft), nowUT);
            holds.Add(hold);
            ParsekLog.Info(Tag, string.Format(ic,
                "Hold kept for the scenes after this one: pid={0} name='{1}' guid={2} rec={3} firstClaimUT={4:F1} " +
                "evidence={5} nowUT={6:F1} holds={7} reason={8}",
                entry.Pid, vesselName ?? "(unnamed)", entry.LaunchGuid ?? "(none)", entry.RecordingId ?? "(none)",
                entry.FirstClaimUT, entry.Evidence ?? "(none)", nowUT, holds.Count, reason ?? "unspecified"));
            return true;
        }
    }
}
