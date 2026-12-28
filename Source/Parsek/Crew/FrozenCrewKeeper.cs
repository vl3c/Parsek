using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Keeps the kerbals frozen aboard a ship with it when Parsek takes the ship out of the world
    /// and brings it back (mods DeepFreeze and USI Life Support; rules
    /// <c>docs/dev/design-frozen-kerbals.md</c>). Neither mod seats a frozen kerbal: DeepFreeze keeps
    /// him on its list (<see cref="DeepFreezeBook"/>) as an Unowned, Dead roster entry, a cryo tank
    /// names him on its part and leaves him Missing with no end.
    ///
    /// <para>Every path that removes a ship calls <see cref="Release(Vessel, string)"/> first:
    /// DeepFreeze kills whoever is listed under a destroyed vessel. Every path that creates one
    /// from a snapshot calls <see cref="Restore"/> after the load. Each entry point logs and
    /// swallows a failure: the ship itself goes on.</para>
    /// </summary>
    internal static class FrozenCrewKeeper
    {
        private const string Tag = "FrozenCrew";

        // ---------------------------------------------------------------- a ship Parsek removes

        /// <summary>Frees the kerbals frozen aboard a ship Parsek is about to remove. Not for a ship
        /// that is really lost: there the mod's own verdict stands.</summary>
        internal static void Release(Vessel ship, string context)
        {
            if (ship != null && FrozenCrewReader.AnyModLoaded)
                Release(ship.id, () => FrozenCrewReader.CryoTankCrew(ship), ship.vesselName, context);
        }

        /// <summary><see cref="Release(Vessel, string)"/> for a ship of the loading game's list.</summary>
        internal static void Release(ProtoVessel ship, string context)
        {
            if (ship != null && FrozenCrewReader.AnyModLoaded)
                Release(ship.vesselID, () => FrozenCrewReader.CryoTankCrew(ship), ship.vesselName, context);
        }

        private static void Release(Guid vesselId, Func<List<string>> readTanks, string shipName, string context)
        {
            try
            {
                var freed = new List<string>();
                using (SuppressionGuard.Crew())
                {
                    var unseated = new HashSet<string>(StringComparer.Ordinal);
                    foreach (string name in FrozenCrewReader.TakeOffList(DeepFreezeBooks.Current(), vesselId, unseated))
                        if (FreeKerbal(name, unseated.Contains(name)))
                            freed.Add(name);
                    if (LoadedMods.IsLoaded(FrozenCrewReader.CryoTankDll))
                        foreach (string name in readTanks())
                            if (FreeKerbal(name, unseated: true))
                                freed.Add(name);
                }
                if (freed.Count > 0)
                    ParsekLog.Info(Tag, $"Freed the kerbals frozen aboard '{shipName}' ({vesselId:N}) before " +
                        $"Parsek removes it: {string.Join(", ", freed.ToArray())} ({context})");
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"Frozen crew of '{shipName}' not freed ({context}): {ex.GetType().Name}: {ex.Message}");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool FreeKerbal(string name, bool unseated)
        {
            ProtoCrewMember pcm = HighLogic.CurrentGame?.CrewRoster?[name];
            if (pcm == null)
                return false;
            // One thawed in an emergency sits in a seat, as a tourist whatever his trait.
            ProtoCrewMember.KerbalType type = FrozenCrewReader.TypeOf(pcm.trait);
            if (pcm.type != type)
                pcm.type = type;
            if (FrozenCrewReader.MustBeFreed(pcm.rosterStatus, unseated))
                pcm.rosterStatus = ProtoCrewMember.RosterStatus.Available;
            return true;
        }

        // ---------------------------------------------------------------- a ship Parsek brings back

        /// <summary>
        /// Freezes the kerbals <paramref name="spawnNode"/> lists as frozen again, aboard the ship
        /// just made from it. Called once the ship has its final ids and before its parts start: a
        /// freezer reads the mod's list as it starts.
        /// </summary>
        internal static void Restore(ConfigNode spawnNode, Guid vesselId, string shipName, string context)
        {
            if (FrozenCrewSnapshot.Kerbals(spawnNode).Length == 0)
                return;
            var frozen = new List<string>();
            try
            {
                using (SuppressionGuard.Crew())
                {
                    try { RestoreCore(spawnNode, vesselId, shipName, context, frozen); }
                    finally { FreeTheRest(spawnNode, frozen, shipName, context); }
                }
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"Frozen crew of '{shipName}' not frozen again ({context}): " +
                    $"{ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// Whoever could not be frozen again sits in no seat. He is made free: stock takes a kerbal
        /// Assigned to no ship for lost at the next load (<c>KerbalRoster.ValidateAssignments</c>).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void FreeTheRest(ConfigNode spawnNode, List<string> frozen, string shipName, string context)
        {
            foreach (string name in FrozenCrewSnapshot.Names(spawnNode))
            {
                ProtoCrewMember pcm = frozen.Contains(name) ? null : HighLogic.CurrentGame?.CrewRoster?[name];
                if (pcm == null || pcm.rosterStatus != ProtoCrewMember.RosterStatus.Assigned)
                    continue;
                pcm.rosterStatus = ProtoCrewMember.RosterStatus.Available;
                ParsekLog.Warn(Tag, $"'{name}' could not be frozen again aboard '{shipName}' and is free ({context})");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RestoreCore(ConfigNode spawnNode, Guid vesselId, string shipName, string context,
            List<string> frozen)
        {
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            foreach (string name in PutOnList(DeepFreezeBooks.Current(), spawnNode, vesselId, shipName,
                Planetarium.GetUniversalTime(), name => roster?[name] != null))
            {
                ProtoCrewMember pcm = roster[name];
                pcm.type = ProtoCrewMember.KerbalType.Unowned;
                pcm.rosterStatus = ProtoCrewMember.RosterStatus.Dead;
                frozen.Add(name);
            }
            foreach (ConfigNode kerbal in FrozenCrewSnapshot.Kerbals(spawnNode))
            {
                string name = kerbal.GetValue(FrozenCrewSnapshot.NameKey);
                ProtoCrewMember pcm = kerbal.GetValue(FrozenCrewSnapshot.ModKey) == FrozenCrewSnapshot.CryoTankMod
                    && !string.IsNullOrEmpty(name) ? roster?[name] : null;
                if (pcm == null || !LoadedMods.IsLoaded(FrozenCrewReader.CryoTankDll))
                    continue;
                pcm.SetTimeForRespawn(double.MaxValue);
                frozen.Add(name);
            }
            int listed = FrozenCrewSnapshot.Kerbals(spawnNode).Length;
            string line = $"'{shipName}' is back with {frozen.Count.ToString(CultureInfo.InvariantCulture)} of " +
                $"{listed.ToString(CultureInfo.InvariantCulture)} kerbal(s) frozen aboard: " +
                $"{string.Join(", ", frozen.ToArray())} ({context})";
            if (frozen.Count == listed)
                ParsekLog.Info(Tag, line);
            else
                ParsekLog.Warn(Tag, line);
        }

        /// <summary>Puts the DeepFreeze kerbals of <paramref name="spawnNode"/> that
        /// <paramref name="known"/> accepts back on the mod's list, under the ship's ids. Returns
        /// their names; none without the list.</summary>
        internal static List<string> PutOnList(DeepFreezeBook book, ConfigNode spawnNode, Guid vesselId,
            string shipName, double nowUT, Func<string, bool> known)
        {
            var put = new List<string>();
            if (book == null)
                return put;
            ConfigNode root = spawnNode.GetNode(FrozenCrewSnapshot.NodeName);
            var kerbals = new List<ConfigNode>();
            var perPart = new Dictionary<uint, int>();
            foreach (ConfigNode kerbal in FrozenCrewSnapshot.Kerbals(spawnNode))
            {
                string name = kerbal.GetValue(FrozenCrewSnapshot.NameKey);
                if (kerbal.GetValue(FrozenCrewSnapshot.ModKey) != FrozenCrewSnapshot.DeepFreezeMod
                    || string.IsNullOrEmpty(name) || !known(name)
                    || !DeepFreezeBook.TryReadUint(kerbal.GetValue(FrozenCrewSnapshot.PartKey), out uint part))
                    continue;
                kerbals.Add(kerbal);
                perPart.TryGetValue(part, out int before);
                perPart[part] = before + 1;
            }
            foreach (ConfigNode kerbal in kerbals)
            {
                string name = kerbal.GetValue(FrozenCrewSnapshot.NameKey);
                DeepFreezeBook.TryReadUint(kerbal.GetValue(FrozenCrewSnapshot.PartKey), out uint part);
                ConfigNode freezer = null;
                foreach (ConfigNode node in root.GetNodes(DeepFreezeBook.FreezerNode))
                    if (DeepFreezeBook.TryReadUint(node.GetValue(DeepFreezeBook.FreezerIdKey), out uint id) && id == part)
                        freezer = node;
                book.Put(name, kerbal.GetNode(DeepFreezeBook.KerbalNode), part, freezer, vesselId, shipName,
                    root.GetNode(DeepFreezeBook.ShipNode), perPart[part], kerbals.Count, nowUT);
                put.Add(name);
            }
            return put;
        }
    }
}
