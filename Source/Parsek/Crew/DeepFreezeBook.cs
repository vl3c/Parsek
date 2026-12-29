using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The list of frozen kerbals the mod DeepFreeze keeps (its scenario's <c>DFGameSettings</c>),
    /// read and written in the mod's own save shape. Two copies exist: the loaded one in the mod's
    /// scenario, and the saved one it is loaded from, which is the list while a game is still
    /// loading and in a save file.
    ///
    /// <para>The mod (1.33) kills everybody listed under a vessel that is destroyed
    /// (<c>onVesselWillDestroy</c>), and on load drops a kerbal whose freezer part is not listed and
    /// a part whose vessel is not, so a kerbal is always put back with both.</para>
    /// </summary>
    internal abstract class DeepFreezeBook
    {
        internal const string AssemblyName = "DeepFreeze";
        internal const string ScenarioName = "DeepFreeze";
        internal const string ScenarioTypeName = "DF.DeepFreeze";
        internal const string ListNode = "DFGameSettings";
        internal const string KerbalNode = "KerbalInfo";
        internal const string FreezerNode = "PartInfo";
        internal const string ShipNode = "VesselInfo";
        internal const string KerbalNameKey = "kerbalName";
        internal const string KerbalPartKey = "partID";
        internal const string VesselKey = "vesselID";
        internal const string FreezerIdKey = "flightID";
        internal const string ShipIdKey = "Guid";
        protected static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>Everybody on the list, the ones thawed in an emergency too
        /// (<see cref="IsAwake"/>).</summary>
        internal abstract List<string> Names();

        /// <summary>A copy of the kerbal's entry, or null.</summary>
        internal abstract ConfigNode Kerbal(string name);
        internal abstract ConfigNode Freezer(uint partFlightId);
        internal abstract ConfigNode Ship(string vesselId);

        internal abstract bool Remove(string name);

        protected abstract void WriteKerbal(string name, ConfigNode entry);
        protected abstract void WriteFreezer(uint partFlightId, ConfigNode entry);
        protected abstract void WriteShip(Guid vesselId, ConfigNode entry);

        /// <summary>An entry of type Tourist is a kerbal thawed for lack of power who sits in his
        /// seat, unable to work until the mod wakes him.</summary>
        internal static bool IsAwake(ConfigNode kerbalEntry)
            => kerbalEntry?.GetValue("type") == ProtoCrewMember.KerbalType.Tourist.ToString();

        internal static bool TryReadUint(string text, out uint value)
            => uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        internal static bool IsOnVessel(ConfigNode kerbalEntry, Guid vesselId)
            => vesselId != Guid.Empty && kerbalEntry != null
                && Guid.TryParse(kerbalEntry.GetValue(VesselKey) ?? "", out Guid of) && of == vesselId;

        /// <summary>
        /// Puts a recorded kerbal back on the list, in his part of the ship that carries him now.
        /// The clocks of the part's power and temperature watch start at <paramref name="nowUT"/>:
        /// the recorded ones would count the time since as time without power.
        /// </summary>
        internal void Put(string name, ConfigNode entry, uint partFlightId, ConfigNode freezer,
            Guid vesselId, string vesselName, ConfigNode ship, int frozenInPart, int frozenInShip, double nowUT)
        {
            string id = vesselId.ToString();
            string now = nowUT.ToString("R", ic);
            ConfigNode kerbal = entry != null ? entry.CreateCopy() : new ConfigNode(KerbalNode);
            kerbal.RemoveValues(KerbalNameKey);
            kerbal.SetValue("lastUpdate", now, true);
            kerbal.SetValue("status", ProtoCrewMember.RosterStatus.Dead.ToString(), true);
            kerbal.SetValue("type", ProtoCrewMember.KerbalType.Unowned.ToString(), true);
            kerbal.SetValue(VesselKey, id, true);
            kerbal.SetValue("VesselName", vesselName ?? "", true);
            kerbal.SetValue(KerbalPartKey, partFlightId.ToString(ic), true);

            ConfigNode part = freezer != null ? freezer.CreateCopy() : new ConfigNode(FreezerNode);
            part.RemoveValues(FreezerIdKey);
            part.SetValue(VesselKey, id, true);
            part.SetValue("numFrznCrew", frozenInPart.ToString(ic), true);
            foreach (string clock in new[] { "lastUpdate", "timeLastElectricity", "timeLastTempCheck",
                "deathCounter", "tmpdeathCounter" })
                part.SetValue(clock, now, true);
            part.SetValue("outofEC", "False", true);
            part.SetValue("ECWarning", "False", true);
            part.SetValue("TempWarning", "False", true);

            ConfigNode vessel = ship != null ? ship.CreateCopy() : new ConfigNode(ShipNode);
            vessel.RemoveValues(ShipIdKey);
            vessel.SetValue("vesselName", vesselName ?? "", true);
            vessel.SetValue("numFrznCrew", frozenInShip.ToString(ic), true);
            vessel.SetValue("lastUpdate", now, true);

            WriteShip(vesselId, vessel);
            WriteFreezer(partFlightId, part);
            WriteKerbal(name, kerbal);
        }
    }

    /// <summary>Opens DeepFreeze's list of frozen kerbals where it is now.</summary>
    internal static class DeepFreezeBooks
    {
        private const string Tag = "FrozenCrew";

        /// <summary>The list in force now, or null when the mod is not there.</summary>
        internal static DeepFreezeBook Current()
        {
            LoadedMod mod = LoadedMods.Find(DeepFreezeBook.AssemblyName);
            if (mod == null)
                return null;
            try
            {
                return LoadedBook.Open(mod.assembly) ?? OpenSavedOfCurrentGame();
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "book-unreadable",
                    $"DeepFreeze's list of frozen kerbals cannot be read: {ex.GetType().Name}: {ex.Message}", 60.0);
                return null;
            }
        }

        /// <summary>The list of a save file's GAME node, or null.</summary>
        internal static DeepFreezeBook OpenSaved(ConfigNode gameNode)
        {
            if (gameNode == null)
                return null;
            foreach (ConfigNode scenario in gameNode.GetNodes("SCENARIO"))
                if (scenario.GetValue("name") == DeepFreezeBook.ScenarioName)
                    return SavedBook.Open(scenario);
            return null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static DeepFreezeBook OpenSavedOfCurrentGame()
        {
            List<ProtoScenarioModule> scenarios = HighLogic.CurrentGame?.scenarios;
            for (int i = 0; scenarios != null && i < scenarios.Count; i++)
                if (scenarios[i]?.moduleName == DeepFreezeBook.ScenarioName)
                    return SavedBook.Open(scenarios[i].GetData());
            return null;
        }

        /// <summary>The list as a ConfigNode.</summary>
        private sealed class SavedBook : DeepFreezeBook
        {
            private readonly ConfigNode scenario;
            private readonly ConfigNode list;
            private SavedBook(ConfigNode scenario)
            {
                this.scenario = scenario;
                // A scenario stock has just added to a save from before the mod has no list yet.
                list = scenario.GetNode(ListNode) ?? new ConfigNode(ListNode);
            }

            internal static SavedBook Open(ConfigNode scenario)
                => scenario != null ? new SavedBook(scenario) : null;

            internal override List<string> Names()
            {
                var names = new List<string>();
                foreach (ConfigNode kerbal in list.GetNodes(KerbalNode))
                    if (!string.IsNullOrEmpty(kerbal.GetValue(KerbalNameKey)))
                        names.Add(kerbal.GetValue(KerbalNameKey));
                return names;
            }

            private ConfigNode Find(string node, string key, Func<string, bool> matches)
            {
                foreach (ConfigNode entry in list.GetNodes(node))
                    if (matches(entry.GetValue(key)))
                        return entry;
                return null;
            }

            private ConfigNode FindKerbal(string name) => Find(KerbalNode, KerbalNameKey, v => v == name);
            private ConfigNode FindFreezer(uint id)
                => Find(FreezerNode, FreezerIdKey, v => TryReadUint(v, out uint of) && of == id);
            private ConfigNode FindShip(Guid id)
                => Find(ShipNode, ShipIdKey, v => Guid.TryParse(v ?? "", out Guid of) && of == id);

            internal override ConfigNode Kerbal(string name) => FindKerbal(name)?.CreateCopy();
            internal override ConfigNode Freezer(uint partFlightId) => FindFreezer(partFlightId)?.CreateCopy();
            internal override ConfigNode Ship(string vesselId)
                => Guid.TryParse(vesselId ?? "", out Guid id) ? FindShip(id)?.CreateCopy() : null;

            internal override bool Remove(string name)
            {
                ConfigNode entry = FindKerbal(name);
                if (entry == null)
                    return false;
                list.RemoveNode(entry);
                return true;
            }

            private void Replace(ConfigNode old, ConfigNode entry, string key, string id)
            {
                if (old != null)
                    list.RemoveNode(old);
                entry.SetValue(key, id, true);
                list.AddNode(entry);
                if (!scenario.HasNode(ListNode))
                    scenario.AddNode(list);
            }

            protected override void WriteKerbal(string name, ConfigNode entry)
                => Replace(FindKerbal(name), entry, KerbalNameKey, name);
            protected override void WriteFreezer(uint partFlightId, ConfigNode entry)
                => Replace(FindFreezer(partFlightId), entry, FreezerIdKey, partFlightId.ToString(ic));
            protected override void WriteShip(Guid vesselId, ConfigNode entry)
                => Replace(FindShip(vesselId), entry, ShipIdKey, vesselId.ToString());
        }

        /// <summary>The list in the mod's loaded scenario, through its own Load and Save methods.</summary>
        private sealed class LoadedBook : DeepFreezeBook
        {
            private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static
                | BindingFlags.Public | BindingFlags.NonPublic;

            private readonly Assembly assembly;
            private readonly IDictionary kerbals;
            private readonly IDictionary freezers;
            private readonly IDictionary ships;

            private LoadedBook(Assembly assembly, object settings)
            {
                this.assembly = assembly;
                kerbals = Read(settings, "KnownFrozenKerbals");
                freezers = Read(settings, "knownFreezerParts");
                ships = Read(settings, "knownVessels");
            }

            /// <summary>Null while no scenario of the mod is loaded, or its list is not read yet
            /// (<c>APIReady</c> turns true at the end of its OnLoad and false when it goes).</summary>
            internal static LoadedBook Open(Assembly assembly)
            {
                Type scenario = assembly.GetType(ScenarioTypeName, true);
                object instance = Member(scenario, "Instance").GetValue(null);
                if (instance == null || !(bool)Member(scenario, "APIReady").GetValue(null))
                    return null;
                object settings = Member(scenario, "DFgameSettings").GetValue(instance);
                return settings != null ? new LoadedBook(assembly, settings) : null;
            }

            private static FieldInfo Member(Type type, string name)
                => type.GetField(name, Any) ?? throw new MissingFieldException(type.FullName, name);

            private static IDictionary Read(object settings, string name)
                => (IDictionary)Member(settings.GetType(), name).GetValue(settings);

            private static ConfigNode SaveOf(object entry, string idKey, string id)
            {
                if (entry == null)
                    return null;
                var holder = new ConfigNode();
                Method(entry.GetType(), "Save").Invoke(entry, new object[] { holder });
                if (holder.nodes.Count == 0)
                    return null;
                ConfigNode saved = holder.nodes[0];
                saved.SetValue(idKey, id, true);
                return saved;
            }

            private object LoadOf(string typeName, ConfigNode entry)
                => Method(assembly.GetType(typeName, true), "Load").Invoke(null, new object[] { entry });

            private static MethodInfo Method(Type type, string name)
                => type.GetMethod(name, Any, null, new[] { typeof(ConfigNode) }, null)
                    ?? throw new MissingMethodException(type.FullName, name);

            internal override List<string> Names()
            {
                var names = new List<string>(kerbals.Count);
                foreach (object name in kerbals.Keys)
                    names.Add((string)name);
                return names;
            }

            internal override ConfigNode Kerbal(string name)
                => kerbals.Contains(name) ? SaveOf(kerbals[name], KerbalNameKey, name) : null;
            internal override ConfigNode Freezer(uint partFlightId)
                => freezers.Contains(partFlightId)
                    ? SaveOf(freezers[partFlightId], FreezerIdKey, partFlightId.ToString(ic)) : null;
            internal override ConfigNode Ship(string vesselId)
                => Guid.TryParse(vesselId ?? "", out Guid id) && ships.Contains(id)
                    ? SaveOf(ships[id], ShipIdKey, id.ToString()) : null;

            internal override bool Remove(string name)
            {
                if (!kerbals.Contains(name))
                    return false;
                kerbals.Remove(name);
                return true;
            }

            protected override void WriteKerbal(string name, ConfigNode entry)
                => kerbals[name] = LoadOf("DF.KerbalInfo", entry);
            protected override void WriteFreezer(uint partFlightId, ConfigNode entry)
                => freezers[partFlightId] = LoadOf("DF.PartInfo", entry);
            protected override void WriteShip(Guid vesselId, ConfigNode entry)
                => ships[vesselId] = LoadOf("DF.VesselInfo", entry);
        }
    }
}
