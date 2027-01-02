using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Parsek
{
    internal enum RaceModKind
    {
        /// <summary>Not in the catalogue: what its files hold decides (<see cref="RaceModCatalog.IsGameplayConfig"/>).</summary>
        Unknown,
        /// <summary>KSP's own folders and Parsek's.</summary>
        Stock,
        /// <summary>Code or resources that other mods need.</summary>
        Library,
        Visual,
        /// <summary>Shows or manages something and changes no flight.</summary>
        Helper,
        Gameplay,
    }

    /// <summary>One mod as the table of a game names it (<c>mod</c> lines of <see cref="RaceContentTable"/>).</summary>
    internal class RaceGameMod
    {
        /// <summary>Its folder under <c>GameData</c> (<see cref="RaceModCatalog.FolderOf"/>): what makes two copies one mod.</summary>
        internal string FolderName;
        internal string Title;
        internal string Version;
    }

    /// <summary>One mod this install has.</summary>
    internal sealed class RaceInstalledMod : RaceGameMod
    {
        /// <summary>It changes what a flight can do. Only these are on the Create page, and only these can keep a player out.</summary>
        internal bool IsGameplay;
        /// <summary>The automation flies with it: never held against its install, and a game's only when it is named.</summary>
        internal bool IsTestTool;
        internal int Parts;
    }

    /// <summary>
    /// What the folders of <c>GameData</c> are (multiplayer plan R1-28). A folder that is in none of the
    /// lists is a gameplay mod when its files hold or patch what a game is compared by. Folder names are the
    /// ones the mods install, without regard to upper and lower case.
    /// </summary>
    internal static class RaceModCatalog
    {
        internal const string TestToolFolder = "MechJeb2";
        /// <summary>The version of a mod that says none.</summary>
        internal const string NoVersion = "?";

        /// <summary>Folders of one author that hold several mods: there the folder below is the mod.</summary>
        private static readonly HashSet<string> Vendors = Set(
            "ContractPacks", "Diazo", "MagicSmokeIndustries", "Nereid", "REPOSoftTech", "SHED", "SpaceY", "ThunderAerospace",
            "TriggerTech", "UmbraSpaceIndustries", "WildBlueIndustries");

        private static readonly Dictionary<string, RaceModKind> Kinds = Lists(
            List(RaceModKind.Stock, "Squad", "SquadExpansion", "Parsek"),
            List(RaceModKind.Library,
                "ModuleManager", "000_Harmony", "000_ClickThroughBlocker", "ClickThroughBlocker", "001_ToolbarControl", "ToolbarControl",
                "000_Toolbar", "000_KSPBurst", "000_TexturesUnlimited", "000_AT_Utils", "000_SerializationFix", "999_Scale_Redist",
                "999_KSP-Recall", "ModularFlightIntegrator", "SpaceTuxLibrary", "KSPTextureLoader", "Shabby", "ROUtils", "SmokeScreen",
                "B9PartSwitch", "CommunityResourcePack", "CommunityCategoryKit", "KSPCommunityPartModules", "DynamicBatteryStorage",
                "DeployableEngines", "DMagicScienceAnimate", "DockingFunctions", "IRConnectionSystem", "TundraTechnologies", "TSSafetyNet",
                "Kopernicus", "Kronometer", "CTTP"),
            List(RaceModKind.Visual,
                "ReStock", "ReStockPlus", "Waterfall", "WaterfallRestock", "RestockWaterfallExpansion", "StockWaterfallEffects",
                "Firefly", "ReentryParticleEffect", "CollisionFX", "EngineLight", "Scatterer", "EnvironmentalVisualEnhancements", "BoulderCo",
                "StockVolumetricClouds", "AstronomersVisualPack", "Spectra", "StockVisualEnhancements", "Parallax", "ParallaxContinued",
                "Parallax_StockTextures", "Parallax_StockScatterTextures", "TUFX", "Deferred", "DistantObject", "PlanetShine",
                "TextureReplacer", "TextureReplacerReplaced", "NearFutureProps", "ASET", "DE_IVAExtension", "FreeIva", "CameraTools",
                "Chatterer", "RocketSoundEnhancement"),
            List(RaceModKind.Helper,
                "KSPCommunityFixes", "CommunityDeltaVMaps", "KerbalEngineer", "BasicDeltaV", "BetterBurnTime", "BetterTimeWarp",
                "KerbalAlarmClock", "TransferWindowPlanner", "TriggerTech", "PreciseManeuver", "PreciseNode", "Astrogator",
                "NavyFish", "WaypointManager", "KerbalX", "EditorExtensionsRedux", "RCSBuildAid", "CorrectCoL", "PartWizard",
                "JanitorsCloset", "000_FilterExtensions", "FShangarExtender", "ZeroMiniAVC", "MiniAVC", "DMagicUtilities", "Nereid",
                "SpeedUnitAnnex", "ScienceAlert", "[x] Science!", "HaystackContinued", "VesselView", "CrewLight",
                // What the automation installs beside MechJeb (TestToolFolder).
                "kRPC", "KRPC.MechJeb", "TestingTools", "ParsekTestLaunchSites"));

        /// <summary>
        /// Mods that change a flight or a career though they need not hold a part, nor patch anything that is
        /// looked at, with the name a player knows. A folder with parts needs no line here.
        /// </summary>
        private static readonly Dictionary<string, string> Gameplay = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Autopilots and other help in flight. Kerbal Engineer Redux is a Helper and Trajectories is not (owner, 2026-12-24).
            { TestToolFolder, "MechJeb 2" }, { "kOS", "kOS" }, { "GravityTurn", "GravityTurn" }, { "AtmosphereAutopilot", "Atmosphere Autopilot" },
            { "PilotAssistant", "Pilot Assistant" }, { "ThrottleControlledAvionics", "Throttle Controlled Avionics" },
            { "Diazo/AGExt", "Action Groups Extended" }, { "BonVoyage", "Bon Voyage" }, { "PersistentRotation", "Persistent Rotation" },
            { "PersistentThrust", "Persistent Thrust" }, { "BackgroundProcessing", "Background Processing" },
            { "BackgroundResourceProcessing", "Background Resource Processing" }, { "MandatoryRCS", "MandatoryRCS" },
            { "BDArmory", "BDArmory" }, { "ShipManifest", "Ship Manifest" }, { "ThunderAerospace/TacFuelBalancer", "TAC Fuel Balancer" },
            { "Trajectories", "Trajectories" },
            // Physics, heat and failures.
            { "FerramAerospaceResearch", "Ferram Aerospace Research" }, { "Principia", "Principia" }, { "PhysicsRangeExtender", "Physics Range Extender" },
            { "KerbalJointReinforcement", "Kerbal Joint Reinforcement" }, { "DeadlyReentry", "Deadly Reentry" }, { "RealHeat", "RealHeat" },
            { "RealFuels", "Real Fuels" }, { "TweakScale", "TweakScale" }, { "SystemHeat", "SystemHeat" }, { "TestFlight", "TestFlight" },
            { "OhScrap", "Oh Scrap!" }, { "DangIt", "DangIt!" }, { "UtilityWeight", "Utility Weight" },
            { "SpaceWeatherAndAtmosphericOrbitalDecay", "Space Weather and Atmospheric Orbital Decay" },
            // Life support and signal.
            { "Kerbalism", "Kerbalism" }, { "KerbalismConfig", "Kerbalism Config" }, { "ThunderAerospace/TacLifeSupport", "TAC Life Support" },
            { "UmbraSpaceIndustries/LifeSupport", "USI Life Support" }, { "REPOSoftTech/DeepFreeze", "DeepFreeze" },
            { "RemoteTech", "RemoteTech" }, { "RealAntennas", "RealAntennas" },
            // Crew: kerbals made, hired trained or moved about in flight.
            { "TRP-Hire", "TRP-Hire" }, { "CrewManifest", "Crew Manifest" },
            // The tech tree, science, money and contracts.
            { "CommunityTechTree", "Community Tech Tree" }, { "ProbesBeforeCrew", "Probes Before Crew" },
            { "HideEmptyTechTreeNodes", "Hide Empty Tech Tree Nodes" }, { "UnKerballedStart", "Unkerballed Start" }, { "KRnD", "KRnD" },
            { "KerbalConstructionTime", "Kerbal Construction Time" }, { "RP-0", "RP-1" }, { "RP-1", "RP-1" },
            { "ContractConfigurator", "Contract Configurator" }, { "Strategia", "Strategia" }, { "ReStrategia", "ReStrategia" },
            { "CustomBarnKit", "Custom Barn Kit" }, { "Bureaucracy", "Bureaucracy" }, { "StateFunding", "State Funding" },
            { "StageRecovery", "StageRecovery" }, { "FMRS", "FMRS" }, { "ScrapYard", "ScrapYard" }, { "MonthlyBudgets", "Monthly Budgets" },
            { "KRASH", "KRASH" }, { "SCANsat", "SCANsat" },
            // Planets and launch sites.
            { "REPOSoftTech/ResearchBodies", "ResearchBodies" }, { "OPM", "Outer Planets Mod" }, { "MPE", "Minor Planets Expansion" },
            { "RealSolarSystem", "Real Solar System" },
            { "SigmaDimensions", "Sigma Dimensions" }, { "KerbalKonstructs", "Kerbal Konstructs" }, { "KSCSwitcher", "KSC Switcher" },
            { "CustomPreLaunchChecks", "Custom Pre-Launch Checks" }, { "ExtraplanetaryLaunchpads", "Extraplanetary Launchpads" },
            // Teleports.
            { "HyperEdit", "HyperEdit" }, { "VesselMover", "VesselMover" }, { "VesselMoverContinued", "VesselMover Continued" },
        };

        internal const string PartConfig = "PART";
        internal const string PlanetConfig = "Kopernicus", BodyConfig = "Body";

        /// <summary>What a game is compared by beside its parts and planets, new or as a patch of ModuleManager's.</summary>
        internal static readonly string[] ValueConfigs = { "TechTree", "RESOURCE_DEFINITION", "EXPERIMENT_DEFINITION", "PARTUPGRADE" };

        private static readonly Regex VersionFileName = new Regex("\"NAME\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase);
        private static readonly Regex VersionFileText = new Regex("\"VERSION\"\\s*:\\s*(?:\"([^\"]*)\"|\\{([^}]*)\\})", RegexOptions.IgnoreCase);
        private static readonly Regex VersionFileNumber = new Regex("\"(MAJOR|MINOR|PATCH|BUILD)\"\\s*:\\s*\"?(\\d+)", RegexOptions.IgnoreCase);
        private static readonly string[] VersionNumbers = { "MAJOR", "MINOR", "PATCH", "BUILD" };
        private static readonly Regex VersionAtEnd = new Regex(@"[._-]v?\d+(\.\d+)*$", RegexOptions.IgnoreCase);

        /// <summary>
        /// The mod a file belongs to, from its path under <c>GameData</c> with the file's own name last: the first
        /// folder, or two of them for a vendor's. A file that lies in <c>GameData</c> itself is a mod by its name,
        /// without its extension and version. Null for no path.
        /// </summary>
        internal static string FolderOf(string filePath)
        {
            string[] names = (filePath ?? "").Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            return names.Length == 0 ? null
                : names.Length == 1 ? LooseName(names[0])
                : names.Length > 2 && Vendors.Contains(names[0]) ? Name(names[0]) + "/" + Name(names[1]) : Name(names[0]);
        }

        /// <summary>The folder holds several mods, so its own name is no mod's.</summary>
        internal static bool IsVendor(string topFolder) => Vendors.Contains(topFolder);

        private static string LooseName(string file)
        {
            foreach (string extension in new[] { ".dll", ".cfg" })
            {
                if (file.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    file = file.Substring(0, file.Length - extension.Length);
            }
            return Name(VersionAtEnd.Replace(file, ""));
        }

        private static string Name(string folder) => GameplayFingerprint.Clean(folder);

        /// <summary>A vendor's own line holds for each of its folders that has none.</summary>
        internal static RaceModKind KindOf(string folder)
        {
            RaceModKind kind;
            if (folder == null)
                return RaceModKind.Unknown;
            if (Gameplay.ContainsKey(folder))
                return RaceModKind.Gameplay;
            int slash = folder.IndexOf('/');
            return Kinds.TryGetValue(folder, out kind) || (slash > 0 && Kinds.TryGetValue(folder.Substring(0, slash), out kind))
                ? kind : RaceModKind.Unknown;
        }

        /// <summary>A mod that no game asks for or refuses: each player may have it or not, and its parts are nobody's advantage.</summary>
        internal static bool IsFreeToHave(string folder)
        {
            RaceModKind kind = KindOf(folder);
            return kind == RaceModKind.Library || kind == RaceModKind.Visual || kind == RaceModKind.Helper;
        }

        /// <summary>The name a player knows; the folder's where the catalogue has none.</summary>
        internal static string TitleOf(string folder)
        {
            string title;
            return Gameplay.TryGetValue(folder, out title) ? title : folder.Substring(folder.LastIndexOf('/') + 1);
        }

        internal static T Find<T>(IEnumerable<T> mods, string folder) where T : RaceGameMod
        {
            return mods.FirstOrDefault(m => string.Equals(m.FolderName, folder, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The name and the version of a KSP-AVC <c>.version</c> file; false when it says no version.</summary>
        internal static bool TryReadVersion(string text, out string title, out string version)
        {
            title = GameplayFingerprint.Clean(Piece(VersionFileName, text, 1));
            version = GameplayFingerprint.Clean(Piece(VersionFileText, text, 1));
            string inBraces = Piece(VersionFileText, text, 2);
            if (version.Length == 0 && inBraces.Length > 0)
            {
                var numbers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                MatchCollection parts = VersionFileNumber.Matches(inBraces);
                for (int i = 0; i < parts.Count; i++)
                    numbers[parts[i].Result("$1")] = parts[i].Result("$2");
                foreach (string name in VersionNumbers)
                {
                    string number;
                    if (!numbers.TryGetValue(name, out number))
                        break;
                    version += (version.Length > 0 ? "." : "") + number;
                }
            }
            if (version.Length == 0)
                version = null;
            return version != null;
        }

        /// <summary>What a pair of brackets of the pattern took; empty for nothing.</summary>
        private static string Piece(Regex pattern, string text, int number)
        {
            var found = pattern.Match(text);
            return found.Success ? found.Result("$" + number) : "";
        }

        /// <summary>
        /// Whether a config a mod's file holds says that the mod changes what a game is compared by: a part, a
        /// planet, or anything of <see cref="ValueConfigs"/>.
        /// </summary>
        /// <param name="header">The name of a node as the file has it: <c>@TechTree:FOR[Mod]</c>.</param>
        /// <param name="hasBody">A node of a planet stands in it.</param>
        internal static bool IsGameplayConfig(string header, bool hasBody)
        {
            char patch;
            string name = ConfigName(header, out patch);
            // A patch of a part is not looked at: most are about looks, and a changed value of a counted part is found by itself.
            return (name == PartConfig && (patch == ' ' || patch == '+' || patch == '$'))
                || (name == PlanetConfig && hasBody)
                || Array.IndexOf(ValueConfigs, name) >= 0;
        }

        private static string ConfigName(string header, out char patch)
        {
            header = header.Trim();
            patch = header.Length > 0 && "@+$!-%&#|".IndexOf(header[0]) >= 0 ? header[0] : ' ';
            if (patch != ' ')
                header = header.Substring(1);
            int end = header.IndexOfAny(new[] { '[', ':', ',', ' ', '\t' });
            return end < 0 ? header : header.Substring(0, end);
        }

        /// <summary>
        /// Whether the text of a config file holds such a config at its top (<see cref="IsGameplayConfig"/>). Read
        /// from the file, because ModuleManager takes its patches out of the game's database. A file that is no
        /// good config answers for what of it reads.
        /// </summary>
        internal static bool HoldsGameplayConfig(string text)
        {
            int depth = 0;
            string top = null;
            bool hasBody = false;
            string before = "";
            var word = new StringBuilder();
            for (int i = 0; i <= text.Length; i++)
            {
                char c = i < text.Length ? text[i] : '\n';
                if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    while (i < text.Length && text[i] != '\n')
                        i++;
                    c = '\n';
                }
                if (c == '{')
                {
                    // The name stands on the line of its brace or on the last one before it that is not empty.
                    string name = word.ToString().Trim();
                    name = name.Length > 0 ? name : before;
                    before = "";
                    word.Length = 0;
                    if (depth == 0)
                    {
                        top = name;
                        hasBody = false;
                    }
                    else if (depth == 1)
                        hasBody |= ConfigName(name, out _) == BodyConfig;
                    depth++;
                }
                else if (c == '}')
                {
                    before = "";
                    word.Length = 0;
                    if (depth > 0 && --depth == 0 && IsGameplayConfig(top, hasBody))
                        return true;
                }
                else if (c == '\n' || c == '\r')
                {
                    string line = word.ToString().Trim();
                    if (line.Length > 0)
                        before = line;
                    word.Length = 0;
                }
                else
                    word.Append(c);
            }
            return depth > 0 && IsGameplayConfig(top, hasBody);
        }

        private static HashSet<string> Set(params string[] names) => new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);

        private static KeyValuePair<RaceModKind, string[]> List(RaceModKind kind, params string[] folders)
        {
            return new KeyValuePair<RaceModKind, string[]>(kind, folders);
        }

        private static Dictionary<string, RaceModKind> Lists(params KeyValuePair<RaceModKind, string[]>[] lists)
        {
            var kinds = new Dictionary<string, RaceModKind>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<RaceModKind, string[]> list in lists)
            {
                foreach (string folder in list.Value)
                    kinds.Add(folder, list.Key);
            }
            return kinds;
        }
    }
}
