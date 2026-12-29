using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Reads who is frozen aboard which ship (mods DeepFreeze and USI Life Support), in the world and
    /// in a save file, and frees the frozen crew of ships taken out of a file. What changes the live
    /// roster is <see cref="FrozenCrewKeeper"/>.
    /// </summary>
    internal static class FrozenCrewReader
    {
        private const string Tag = "FrozenCrew";
        internal const string CryoTankDll = "USILifeSupport";

        /// <summary>Whether a mod that freezes kerbals is loaded.</summary>
        internal static bool AnyModLoaded => LoadedMods.IsLoaded(DeepFreezeBook.AssemblyName, CryoTankDll);

        // ---------------------------------------------------------------- reading

        /// <summary>Notes on a fresh snapshot who is frozen aboard (<see cref="FrozenCrewSnapshot"/>).</summary>
        internal static void Capture(ConfigNode snapshot, string context)
        {
            if (snapshot == null || !AnyModLoaded)
                return;
            try
            {
                List<string> names = FrozenCrewSnapshot.Capture(
                    snapshot, DeepFreezeBooks.Current(), LoadedMods.IsLoaded(CryoTankDll));
                CrewFlightLogSnapshot.CaptureFrozen(names, snapshot);
                if (names.Count > 0)
                    ParsekLog.VerboseRateLimited(Tag, "captured|" + string.Join(",", names.ToArray()),
                        $"Frozen aboard '{snapshot.GetValue("name")}': {string.Join(", ", names.ToArray())} ({context})", 30.0);
            }
            catch (Exception ex)
            {
                snapshot.RemoveNodes(FrozenCrewSnapshot.NodeName);
                ParsekLog.WarnRateLimited(Tag, "capture-failed",
                    $"Frozen crew not read ({context}): {ex.GetType().Name}: {ex.Message}", 60.0);
            }
        }

        /// <summary>Who is frozen aboard which ship, DeepFreeze's list read once.</summary>
        internal sealed class FrozenShips
        {
            private readonly List<KeyValuePair<Guid, string>> listed = new List<KeyValuePair<Guid, string>>();
            private readonly bool cryoTanks = LoadedMods.IsLoaded(CryoTankDll);

            internal static FrozenShips Read()
            {
                var ships = new FrozenShips();
                DeepFreezeBook book = DeepFreezeBooks.Current();
                foreach (string name in book?.Names() ?? new List<string>())
                {
                    ConfigNode entry = book.Kerbal(name);
                    if (entry != null && !DeepFreezeBook.IsAwake(entry)
                        && Guid.TryParse(entry.GetValue(DeepFreezeBook.VesselKey) ?? "", out Guid id))
                        ships.listed.Add(new KeyValuePair<Guid, string>(id, name));
                }
                return ships;
            }

            internal List<string> Aboard(Vessel ship)
                => ship == null ? new List<string>() : Aboard(ship.id, () => CryoTankCrew(ship));

            internal List<string> Aboard(ProtoVessel ship)
                => ship == null ? new List<string>() : Aboard(ship.vesselID, () => CryoTankCrew(ship));

            private List<string> Aboard(Guid id, Func<List<string>> readTanks)
            {
                var names = new List<string>();
                foreach (KeyValuePair<Guid, string> entry in listed)
                    if (entry.Key == id && id != Guid.Empty)
                        names.Add(entry.Value);
                if (cryoTanks)
                    names.AddRange(readTanks());
                return names;
            }
        }

        /// <summary><see cref="FrozenShips.Read"/>, or null when no such mod is loaded or its data cannot
        /// be read.</summary>
        internal static FrozenShips ReadShips()
        {
            if (!AnyModLoaded)
                return null;
            try
            {
                return FrozenShips.Read();
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "ships-unreadable",
                    $"Frozen crew of the ships not read: {ex.GetType().Name}: {ex.Message}", 60.0);
                return null;
            }
        }

        /// <summary>Everybody frozen aboard a ship of the loaded game.</summary>
        internal static HashSet<string> EverybodyFrozen()
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            FrozenShips ships = ReadShips();
            List<ProtoVessel> saved = ships != null ? HighLogic.CurrentGame?.flightState?.protoVessels : null;
            for (int i = 0; saved != null && i < saved.Count; i++)
                names.UnionWith(ships.Aboard(saved[i]));
            return names;
        }

        /// <summary>A roster entry in the state DeepFreeze gives a frozen kerbal; stock gives it to a
        /// contract's stranded kerbal who died.</summary>
        internal static bool LooksFrozen(ProtoCrewMember.KerbalType type, ProtoCrewMember.RosterStatus status)
            => type == ProtoCrewMember.KerbalType.Unowned && status == ProtoCrewMember.RosterStatus.Dead;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static List<string> CryoTankCrew(Vessel ship)
        {
            if (!ship.loaded)
                return CryoTankCrew(ship.protoVessel);
            var names = new List<string>();
            for (int p = 0; ship.parts != null && p < ship.parts.Count; p++)
                for (int m = 0; m < ship.parts[p].Modules.Count; m++)
                {
                    PartModule module = ship.parts[p].Modules[m];
                    if (module.moduleName == FrozenCrewSnapshot.CryoTankModule)
                        FrozenCrewSnapshot.AddCryoTankNames(names,
                            module.Fields.GetValue(FrozenCrewSnapshot.CryoTankOn)?.ToString(),
                            module.Fields.GetValue(FrozenCrewSnapshot.CryoTankNames) as string);
                }
            return names;
        }

        internal static List<string> CryoTankCrew(ProtoVessel ship)
        {
            var names = new List<string>();
            for (int p = 0; ship?.protoPartSnapshots != null && p < ship.protoPartSnapshots.Count; p++)
                foreach (ProtoPartModuleSnapshot module in ship.protoPartSnapshots[p].modules)
                    if (module.moduleName == FrozenCrewSnapshot.CryoTankModule)
                        FrozenCrewSnapshot.AddCryoTankNames(names,
                            module.moduleValues.GetValue(FrozenCrewSnapshot.CryoTankOn),
                            module.moduleValues.GetValue(FrozenCrewSnapshot.CryoTankNames));
            return names;
        }

        /// <summary>Takes everybody listed under one vessel off DeepFreeze's list, also one thawed in
        /// an emergency (the mod would kill him with the vessel all the same). Returns the names;
        /// <paramref name="unseated"/> gets those who sat in no seat.</summary>
        internal static List<string> TakeOffList(
            DeepFreezeBook book, Guid vesselId, ICollection<string> unseated = null)
        {
            var taken = new List<string>();
            foreach (string name in book?.Names() ?? new List<string>())
            {
                ConfigNode entry = book.Kerbal(name);
                if (!DeepFreezeBook.IsOnVessel(entry, vesselId) || !book.Remove(name))
                    continue;
                taken.Add(name);
                if (!DeepFreezeBook.IsAwake(entry))
                    unseated?.Add(name);
            }
            return taken;
        }

        /// <summary>Whether a kerbal just taken off a removed ship has to be made Available.
        /// DeepFreeze makes a kerbal Assigned when his thaw starts and seats him only when it ends, a
        /// few seconds later; until then he is Assigned to no ship, which stock takes for lost at the
        /// next load. One who sits in a seat is freed with the seated crew.</summary>
        internal static bool MustBeFreed(ProtoCrewMember.RosterStatus status, bool unseated)
            => status == ProtoCrewMember.RosterStatus.Dead
                || status == ProtoCrewMember.RosterStatus.Missing
                || (unseated && status == ProtoCrewMember.RosterStatus.Assigned);

        internal static ProtoCrewMember.KerbalType TypeOf(string trait)
            => trait == KerbalRoster.touristTrait ? ProtoCrewMember.KerbalType.Tourist : ProtoCrewMember.KerbalType.Crew;

        /// <summary><see cref="FrozenCrewKeeper.Release(Vessel, string)"/> in a save file, for the ships taken out of
        /// it before it is loaded. A kerbal a kept ship names stays as he is. Returns the names.</summary>
        internal static List<string> ReleaseInSave(
            ConfigNode gameNode, IList<ConfigNode> removed, IList<ConfigNode> kept, string context)
        {
            var freed = new List<string>();
            ConfigNode roster = gameNode?.GetNode("ROSTER");
            if (roster == null || removed == null || removed.Count == 0)
                return freed;
            DeepFreezeBook book = DeepFreezeBooks.OpenSaved(gameNode);
            var stays = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; kept != null && i < kept.Count; i++)
                stays.UnionWith(CryoTankCrewOf(kept[i]));
            var crew = new HashSet<string>(StringComparer.Ordinal);
            var unseated = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < removed.Count; i++)
            {
                Guid.TryParse(removed[i].GetValue("pid") ?? "", out Guid id);
                crew.UnionWith(TakeOffList(book, id, unseated));
                foreach (string name in CryoTankCrewOf(removed[i]))
                    if (!stays.Contains(name))
                        crew.Add(name);
            }
            foreach (ConfigNode kerbal in roster.GetNodes("KERBAL"))
            {
                string name = kerbal.GetValue("name");
                if (name == null || !crew.Contains(name))
                    continue;
                kerbal.SetValue("type", TypeOf(kerbal.GetValue("trait")).ToString(), true);
                if (Enum.TryParse(kerbal.GetValue("state"), out ProtoCrewMember.RosterStatus state)
                    && MustBeFreed(state, unseated.Contains(name)))
                    kerbal.SetValue("state", ProtoCrewMember.RosterStatus.Available.ToString());
                freed.Add(name);
            }
            if (freed.Count > 0)
                ParsekLog.Info(Tag, "Freed the kerbals frozen aboard the ships taken out of the save: " +
                    $"{string.Join(", ", freed.ToArray())} ({context})");
            return freed;
        }

        private static List<string> CryoTankCrewOf(ConfigNode vessel)
        {
            var names = new List<string>();
            foreach (ConfigNode part in vessel.GetNodes("PART"))
                names.AddRange(FrozenCrewSnapshot.CryoTankCrew(part));
            return names;
        }
    }
}
