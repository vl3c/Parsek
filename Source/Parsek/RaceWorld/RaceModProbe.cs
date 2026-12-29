using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The mods of <c>GameData</c>, for <see cref="RaceModCheck"/> and the mod page of Create. Read once per process:
    /// a mod comes and goes only with a restart, and the parts and the config database are loaded before the main
    /// menu.
    /// </summary>
    internal static class RaceModProbe
    {
        private const string Tag = "Race";
        private const string StockFolder = "Squad";

        // What KSP's own loader passes over (decompiled KSP 1.12.5, UrlDir.Create).
        private static readonly string[] SkippedFolders = { ".svn", "PluginData", "zDeprecated" };

        private static List<RaceInstalledMod> found;

        /// <summary>Set once, by the automation seam as it arms.</summary>
        private static bool seamArmed;

        /// <summary>Test seam: replaces the live install.</summary>
        internal static Func<List<RaceInstalledMod>> ReadForTesting;

        /// <summary>One folder, or the files that lie beside the folders under one name.</summary>
        private sealed class ModFiles
        {
            internal readonly List<string> Folders = new List<string>();
            internal readonly List<string> Files = new List<string>();
        }

        /// <summary>
        /// The automation flies its missions with MechJeb, on every install it has. With it armed, that one mod keeps
        /// nobody out and is a game's only when a step names it.
        /// </summary>
        internal static void ArmForSeam()
        {
            seamArmed = true;
        }

        internal static void ResetForTesting()
        {
            ReadForTesting = null;
            found = null;
            seamArmed = false;
        }

        /// <summary>By title. Throws when <c>GameData</c> itself cannot be read; a single file that cannot is passed over.</summary>
        internal static List<RaceInstalledMod> Read()
        {
            if (ReadForTesting != null)
                return ReadForTesting();
            return found ?? (found = ReadInstall());
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<RaceInstalledMod> ReadInstall()
        {
            return ReadFolder(GameData(), PartCounts(), ConfigFolders(), seamArmed, folder => PluginVersion(folder));
        }

        /// <param name="parts">How many parts each mod has.</param>
        /// <param name="ofDatabase">The mods with a config in the game's database that makes them gameplay mods.</param>
        /// <param name="pluginVersion">The version of a mod's plugin; null for none.</param>
        internal static List<RaceInstalledMod> ReadFolder(string gameData, Dictionary<string, int> parts, ICollection<string> ofDatabase,
            bool withTestTools, Func<string, string> pluginVersion)
        {
            Stopwatch watch = Stopwatch.StartNew();
            var mods = new List<RaceInstalledMod>();
            int files = 0, unread = 0, unknown = 0;
            foreach (KeyValuePair<string, ModFiles> mod in Folders(gameData))
            {
                RaceModKind kind = RaceModCatalog.KindOf(mod.Key);
                if (kind == RaceModKind.Stock)
                    continue;
                int count;
                parts.TryGetValue(mod.Key, out count);
                bool isGameplay = kind == RaceModKind.Gameplay || (kind == RaceModKind.Unknown && (count > 0 || ofDatabase.Contains(mod.Key)
                    || AnyFile(ConfigFiles(mod.Value), RaceModCatalog.HoldsGameplayConfig, ref files, ref unread)));
                unknown += kind == RaceModKind.Unknown && !isGameplay ? 1 : 0;
                var read = new RaceInstalledMod
                {
                    FolderName = mod.Key, Title = RaceModCatalog.TitleOf(mod.Key), Version = RaceModCatalog.NoVersion, IsGameplay = isGameplay,
                    IsTestTool = withTestTools && mod.Key == RaceModCatalog.TestToolFolder, Parts = count,
                };
                if (isGameplay)
                    ReadVersion(read, mod.Value, pluginVersion, ref files, ref unread);
                mods.Add(read);
            }
            mods.Sort((a, b) =>
            {
                int byTitle = string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
                return byTitle != 0 ? byTitle : string.CompareOrdinal(a.FolderName, b.FolderName);
            });
            List<RaceInstalledMod> gameplay = mods.FindAll(m => m.IsGameplay);
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Mods read: mods={0} gameplay={1} unknown={2} filesRead={3} filesUnread={4} ms={5:F0} list={6}",
                mods.Count, gameplay.Count, unknown, files, unread, watch.Elapsed.TotalMilliseconds,
                RaceJoinPlan.Names(gameplay.ConvertAll(m => m.FolderName))));
            return mods;
        }

        private static SortedDictionary<string, ModFiles> Folders(string gameData)
        {
            var mods = new SortedDictionary<string, ModFiles>(StringComparer.OrdinalIgnoreCase);
            foreach (string top in Directory.GetDirectories(gameData))
            {
                string name = Path.GetFileName(top);
                if (Array.IndexOf(SkippedFolders, name) >= 0)
                    continue;
                if (!RaceModCatalog.IsVendor(name))
                {
                    At(mods, name + "/x").Folders.Add(top);
                    continue;
                }
                foreach (string folder in Entries(top, true))
                    At(mods, name + "/" + Path.GetFileName(folder) + "/x").Folders.Add(folder);
            }
            foreach (string file in Directory.GetFiles(gameData).Where(IsModFile))
                At(mods, Path.GetFileName(file)).Files.Add(file);
            return mods;
        }

        private static bool IsModFile(string path)
        {
            return path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase);
        }

        private static ModFiles At(SortedDictionary<string, ModFiles> mods, string filePath)
        {
            string folder = RaceModCatalog.FolderOf(filePath);
            ModFiles files;
            if (!mods.TryGetValue(folder, out files))
                mods.Add(folder, files = new ModFiles());
            return files;
        }

        private static IEnumerable<string> ConfigFiles(ModFiles mod)
        {
            return mod.Files.Where(f => f.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase)).Concat(mod.Folders.SelectMany(f => FilesIn(f, ".cfg")));
        }

        private static IEnumerable<string> FilesIn(string folder, string extension)
        {
            foreach (string file in Entries(folder, false))
            {
                if (file.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    yield return file;
            }
            foreach (string below in Entries(folder, true))
            {
                if (Array.IndexOf(SkippedFolders, Path.GetFileName(below)) >= 0)
                    continue;
                foreach (string file in FilesIn(below, extension))
                    yield return file;
            }
        }

        /// <summary>Sorted; empty for a folder that cannot be read.</summary>
        private static string[] Entries(string folder, bool directories)
        {
            try
            {
                string[] entries = directories ? Directory.GetDirectories(folder) : Directory.GetFiles(folder);
                Array.Sort(entries, StringComparer.OrdinalIgnoreCase);
                return entries;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return new string[0];
            }
        }

        private static bool AnyFile(IEnumerable<string> paths, Func<string, bool> holds, ref int read, ref int unread)
        {
            foreach (string path in paths)
            {
                string text = Text(path, ref read, ref unread);
                if (text != null && holds(text))
                    return true;
            }
            return false;
        }

        private static string Text(string path, ref int read, ref int unread)
        {
            try
            {
                read++;
                return File.ReadAllText(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                unread++;
                return null;
            }
        }

        /// <summary>From the file KSP-AVC reads, the mod's own before one of something it brings along; else its plugin's.</summary>
        private static void ReadVersion(RaceInstalledMod mod, ModFiles files, Func<string, string> pluginVersion, ref int read, ref int unread)
        {
            string own = mod.FolderName.Substring(mod.FolderName.LastIndexOf('/') + 1), title = null, version = null;
            foreach (string path in files.Folders.SelectMany(f => FilesIn(f, ".version"))
                .OrderBy(p => string.Equals(Path.GetFileNameWithoutExtension(p), own, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(p => p.Split('/', '\\').Length))
            {
                string text = Text(path, ref read, ref unread);
                if (text != null && RaceModCatalog.TryReadVersion(text, out title, out version))
                    break;
            }
            if (!string.IsNullOrEmpty(title))
                mod.Title = title;
            mod.Version = version ?? pluginVersion(mod.FolderName) ?? RaceModCatalog.NoVersion;
        }

        // ---- the running game ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string GameData()
        {
            return Path.Combine(KSPUtil.ApplicationRootPath, "GameData");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Dictionary<string, int> PartCounts()
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (AvailablePart part in PartLoader.LoadedPartsList)
            {
                string folder = FolderOf(part);
                if (folder == null || part.partConfig == null)
                    continue;
                int count;
                counts.TryGetValue(folder, out count);
                counts[folder] = count + 1;
            }
            return counts;
        }

        /// <summary>
        /// Decompiled KSP 1.12.5: <c>AvailablePart.partUrl</c> is <c>UrlConfig.url</c>, the path of the file under
        /// <c>GameData</c>, without its extension, and behind it the name of the config.
        /// </summary>
        internal static string FolderOf(AvailablePart part)
        {
            string url = part?.partUrl;
            int last = url == null ? -1 : url.LastIndexOf('/');
            return last < 0 ? null : RaceModCatalog.FolderOf(url.Substring(0, last));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static HashSet<string> ConfigFolders()
        {
            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string kind in RaceModCatalog.ValueConfigs.Concat(new[] { RaceModCatalog.PartConfig, RaceModCatalog.PlanetConfig }))
            {
                foreach (UrlDir.UrlConfig config in GameDatabase.Instance.GetConfigs(kind))
                {
                    if (config.parent != null && RaceModCatalog.IsGameplayConfig(kind, config.config.HasNode(RaceModCatalog.BodyConfig)))
                        folders.Add(RaceModCatalog.FolderOf(config.parent.url) ?? "");
                }
            }
            return folders;
        }

        /// <summary>The mod that brings a kind of part module; null when nothing here does.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string FolderOfModule(string moduleName)
        {
            Type type = AssemblyLoader.GetClassByName(typeof(PartModule), moduleName);
            if (type == null || type.Assembly == typeof(PartModule).Assembly)
                return type == null ? null : StockFolder;
            foreach (AssemblyLoader.LoadedAssembly loaded in AssemblyLoader.loadedAssemblies)
            {
                if (loaded?.assembly == type.Assembly)
                    return FolderOfPlugin(loaded);
            }
            return null;
        }

        private static string FolderOfPlugin(AssemblyLoader.LoadedAssembly loaded)
        {
            string root = Path.GetFullPath(GameData()), path = string.IsNullOrEmpty(loaded.path) ? "" : Path.GetFullPath(loaded.path);
            return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? RaceModCatalog.FolderOf(path.Substring(root.Length)) : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string PluginVersion(string folder)
        {
            string own = folder.Substring(folder.LastIndexOf('/') + 1);
            return AssemblyLoader.loadedAssemblies.Where(l => l?.assembly != null
                    && string.Equals(FolderOfPlugin(l), folder, StringComparison.OrdinalIgnoreCase))
                .OrderBy(l => string.Equals(l.name, own, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(l => l.name, StringComparer.Ordinal)
                .Select(l => l.assembly.GetName().Version.ToString()).FirstOrDefault();
        }
    }
}
