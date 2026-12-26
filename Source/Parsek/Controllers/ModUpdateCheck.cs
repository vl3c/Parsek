using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Parsek
{
    /// <summary>Runs <see cref="ModUpdateCheck"/> once, at the first main menu: every mod is loaded by then.
    /// An addon of its own, because a call from <see cref="ParsekHarmony"/> would tie the names the table
    /// reads into its dependency cycle.</summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class ModUpdateCheckAddon : MonoBehaviour
    {
        private void Awake()
        {
            ModUpdateCheck.Run();
        }
    }

    /// <summary>
    /// One look at every supported mod when KSP starts (<see cref="SupportedMods"/>): is each type and
    /// member Parsek reads of it by name still there. A mod's update that renamed one leaves nothing
    /// else in the log, because such a read only finds nothing: the clip, the lamp or the size is
    /// missing from the recording or the replay. Log only; nothing is switched off by it.
    /// </summary>
    internal static class ModUpdateCheck
    {
        internal const string Tag = "Mods";

        private const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public
            | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        /// <summary>Checks the loaded mods. Never throws.</summary>
        internal static void Run()
        {
            Run(SupportedMods.All, LoadedMods.All(), FindPartModule);
        }

        /// <summary>One warning for each mod with something gone, then one line with every mod found.</summary>
        internal static void Run(SupportedMod[] mods, List<LoadedMod> loaded, Func<string, Type> findPartModule)
        {
            var found = new List<string>();
            int changed = 0;
            foreach (SupportedMod mod in mods)
            {
                try
                {
                    Assembly assembly = FindAssembly(mod, loaded, findPartModule);
                    if (assembly == null) continue;
                    string label = mod.name + " " + assembly.GetName().Version;
                    found.Add(label);
                    List<string> gone = FindGone(mod, assembly, findPartModule);
                    if (gone.Count == 0) continue;
                    changed++;
                    ParsekLog.Warn(Tag, label + " has another shape than the version Parsek knows, not found: "
                        + string.Join(", ", gone.ToArray())
                        + " - what Parsek reads there is missing from recordings and replays");
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, $"Mod check of {mod.name} failed: {ex.GetType().Name}: {ex.Message}");
                }
            }
            ParsekLog.Info(Tag, $"Supported mods found: {found.Count}, changed by an update: {changed}"
                + (found.Count > 0 ? " [" + string.Join(", ", found.ToArray()) + "]" : ""));
        }

        /// <summary>Stock's own search, by the class name a cfg's MODULE node gives.</summary>
        private static Type FindPartModule(string name) => AssemblyLoader.GetClassByName(typeof(PartModule), name);

        /// <summary>The mod's assembly by its names, else the one that holds one of its part modules (a mod
        /// that renamed its DLL); null when it is not installed.</summary>
        internal static Assembly FindAssembly(SupportedMod mod, List<LoadedMod> loaded, Func<string, Type> findPartModule)
        {
            LoadedMod named = loaded.Find(l => l.IsNamed(mod.assemblies));
            if (named != null) return named.assembly;
            foreach (SupportedModType wanted in mod.types)
            {
                Type module = wanted.isPartModule ? findPartModule(wanted.name) : null;
                if (module != null) return module.Assembly;
            }
            return null;
        }

        /// <summary>Pure: what the mod no longer has: "Type" or "Type.member", in the table's order.</summary>
        internal static List<string> FindGone(SupportedMod mod, Assembly assembly, Func<string, Type> findPartModule)
        {
            var gone = new List<string>();
            foreach (SupportedModType wanted in mod.types)
            {
                Type type = wanted.isPartModule ? findPartModule(wanted.name) : assembly.GetType(wanted.name, false);
                if (type == null)
                {
                    gone.Add(wanted.name);
                    continue;
                }
                if (wanted.isPartModule) AddGoneRowMembers(gone, type, wanted.name);
                foreach (string member in wanted.members)
                    if (!HasOneOf(type, member)) gone.Add(wanted.name + "." + member);
            }
            return gone;
        }

        private static void AddGoneRowMembers(List<string> gone, Type type, string moduleName)
        {
            foreach (string member in ModPartModuleTable.MembersOf(moduleName))
                if (ModPartMember.ResolveOnType(type, member) == null) gone.Add(moduleName + "." + member);
            if (ModPartModuleTable.TryGetRow(moduleName, ModPartStateFamily.HeatGlow, out _)
                && !typeof(IScalarModule).IsAssignableFrom(type)) gone.Add(moduleName + " as IScalarModule");
        }

        private static bool HasOneOf(Type type, string members)
        {
            foreach (string member in members.Split('|'))
            {
                string[] nameAndType = member.Split(':');
                if (HasMember(type, nameAndType[0], nameAndType.Length > 1 ? nameAndType[1] : null)) return true;
            }
            return false;
        }

        /// <summary>Pure: a field, property or method of that name on the type or a base type, of the wanted
        /// value type (its short name) when one is given.</summary>
        internal static bool HasMember(Type type, string name, string valueType)
        {
            for (Type t = type; t != null && t != typeof(object); t = t.BaseType)
                foreach (MemberInfo member in t.GetMember(name, Declared))
                {
                    if (valueType == null) return true;
                    Type value = member is FieldInfo field ? field.FieldType : (member as PropertyInfo)?.PropertyType;
                    if (value != null && value.Name == valueType) return true;
                }
            return false;
        }
    }
}
