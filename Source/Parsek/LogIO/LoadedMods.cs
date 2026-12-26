using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>One loaded mod assembly under every name it goes by.</summary>
    internal sealed class LoadedMod
    {
        /// <summary><c>LoadedAssembly.name</c>: the DLL's file name, or the <c>[KSPAssembly]</c> name
        /// where the mod declares one (decompiled KSP 1.12.5 overwrites the first with the second).</summary>
        internal string name;
        /// <summary><c>LoadedAssembly.dllName</c>: always the file name, without ".dll".</summary>
        internal string dllName;
        internal Assembly assembly;

        /// <summary>Pure: whether it goes by one of the names. Exact but for the case, so a
        /// companion DLL (FireflyAPI) is not the mod.</summary>
        internal bool IsNamed(string[] names)
        {
            for (int i = 0; names != null && i < names.Length; i++)
                if (string.Equals(name, names[i], StringComparison.OrdinalIgnoreCase)
                    || string.Equals(dllName, names[i], StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    /// <summary>
    /// Which mods are loaded: the one place that reads <c>AssemblyLoader.loadedAssemblies</c> for a
    /// mod by its name. Every caller names the DLL and, where the mod declares another one, the
    /// KSPAssembly name.
    /// </summary>
    internal static class LoadedMods
    {
        /// <summary>Stands in for the loaded assemblies in unit tests.</summary>
        internal static Func<List<LoadedMod>> AllForTesting;

        /// <summary>The first loaded assembly that goes by one of the names, or null.</summary>
        internal static LoadedMod Find(params string[] names)
        {
            List<LoadedMod> all = All();
            for (int i = 0; i < all.Count; i++)
                if (all[i].IsNamed(names)) return all[i];
            return null;
        }

        internal static bool IsLoaded(params string[] names) => Find(names) != null;

        /// <summary>
        /// Why a type of an optional mod was not found, for the line of the hook that needs it: the mod
        /// is not there, or it is and its update renamed the type.
        /// </summary>
        internal static string DescribeMissingType(string modName, string typeName, params string[] names)
            => IsLoaded(names) ? modName + " is loaded but has no type " + typeName : modName + " not loaded";

        /// <summary>Every loaded assembly; empty when the list cannot be read.</summary>
        internal static List<LoadedMod> All()
        {
            if (AllForTesting != null) return AllForTesting();
            try
            {
                return ReadAll();
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited("Mods", "loaded-assemblies-unreadable",
                    $"Loaded assembly scan failed: {ex.GetType().Name}: {ex.Message} - every mod reads as absent", 60.0);
                return new List<LoadedMod>();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<LoadedMod> ReadAll()
        {
            var all = new List<LoadedMod>();
            if (AssemblyLoader.loadedAssemblies == null) return all;
            for (int i = 0; i < AssemblyLoader.loadedAssemblies.Count; i++)
            {
                AssemblyLoader.LoadedAssembly loaded = AssemblyLoader.loadedAssemblies[i];
                if (loaded?.assembly != null)
                    all.Add(new LoadedMod { name = loaded.name, dllName = loaded.dllName, assembly = loaded.assembly });
            }
            return all;
        }
    }
}
