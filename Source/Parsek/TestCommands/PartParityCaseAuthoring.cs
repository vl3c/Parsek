using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Parsek.InGameTests;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>One part the sweep may capture, as the enumeration read it (design 3.1).</summary>
    internal sealed class PartParityPartEntry
    {
        internal string Name;
        internal string Title;
        internal string PartUrl;
        internal List<string> ModelUrls = new List<string>();
        internal string Source;
        internal string Category;
        internal List<string> Modules = new List<string>();
        internal List<string> Tags = new List<string>();

        /// <summary>The variant module's base variant, null when the part has no
        /// <c>ModulePartVariants</c> (the base case's skin).</summary>
        internal string BaseVariant;

        /// <summary>The skin cases <c>skins=all</c> adds beyond the base one
        /// (<see cref="PartParitySkinRules.EnumerateSkinOptions"/>), in ordinal order.</summary>
        internal List<PartParitySkinOption> SkinOptions = new List<PartParitySkinOption>();

        /// <summary>The part's <c>ModuleB9PartSwitch</c> modules in prefab order.</summary>
        internal List<PartParityB9Module> B9Modules = new List<PartParityB9Module>();

        /// <summary>The prefab's largest mesh dimension, metres (the wave planner's size).</summary>
        internal double SizeMeters;

        /// <summary>The live part; null in tests.</summary>
        internal AvailablePart Info;
    }

    /// <summary>
    /// The pure rules of case authoring (design-part-ghost-parity.md 3.1): exclusions,
    /// model urls, source attribution and tags. The live half is
    /// <see cref="PartParityCaseAuthoring"/>.
    /// </summary>
    internal static class PartParityCaseRules
    {
        internal const string ExcludeEvaKerbal = "eva-kerbal";
        internal const string ExcludeFlag = "flag";
        internal const string ExcludeSpaceObject = "space-object";
        internal const string ExcludeNoPrefab = "no-prefab";

        /// <summary>A part that only exists anchored to the ground (a launch clamp): in orbit
        /// it packs and unloads within a frame of unpacking, so a co-orbital case could only
        /// ever record <c>died-settling</c>. Excluded with this reason rather than captured.</summary>
        internal const string ExcludeGroundOnly = "ground-only";

        internal const string TagHidden = "hidden";
        internal const string TagContextDependent = "context-dependent";
        internal const string TagB9PartSwitch = "b9partswitch";

        /// <summary>The part can be resized (<see cref="GhostPartScaleFields.ModuleName"/>); its
        /// scaled looks are the <c>skins=scaled</c> cases.</summary>
        internal const string TagPartScale = "part-scale";
        internal const string TagRestockModulePrefix = "restock-module:";
        internal const string TagTextureSwitchPrefix = "texture-switch:";
        internal const string TagFxModulePrefix = "fx-module:";
        internal const string TagUnknownModulePrefix = "unknown-module:";

        internal const string SourceUnknown = "unknown";
        internal const string VariantModuleName = "ModulePartVariants";

        internal const string RestockModulePrefix = "ModuleRestock";
        internal const string B9ModuleName = "ModuleB9PartSwitch";

        /// <summary>Known texture / mesh switchers (enumerated in a later phase through an
        /// adapter; tagged and captured in the default skin now).</summary>
        internal static readonly string[] TextureSwitchModules =
        {
            "FStextureSwitch", "FStextureSwitch2", "FSmeshSwitch", "InterstellarMeshSwitch",
            "InterstellarTextureSwitch", "InterstellarTextureSwitch2", "ModuleBdbSymmetricalPart",
            "KSPTextureSwitch", "TUPartVariant", "TextureSwitcher", "BDFSmeshSwitch", "BDFStextureSwitch2",
        };

        /// <summary>FX-only modules (relevant from phase 7).</summary>
        internal static readonly string[] FxModules =
            { "ModuleWaterfallFX", "ModuleWaterfallAnimation", "ModuleWaterfallEffects" };

        /// <summary>Non-stock modules with no visual effect, so they do not tag every pod.</summary>
        internal static readonly string[] InertModules =
        {
            "MechJebCore", "MechJebAR202", "ModuleKrpc", "KRPCPartModule", "ModuleScienceAlert",
            "ModuleKerbalEngineer", "FlightEngineerModule", "EngineerChipFlight",
            "ModuleB9AssignUiGroups",
        };

        /// <summary>Modules whose look depends on context (ground, legs extending in free fall).
        /// <c>FSwheel</c> is Firespitter's own wheel: in the air its <c>updateSuspension</c>
        /// (Firespitter.dll, decompiled) hangs the wheel the full suspension distance down.</summary>
        internal static readonly string[] ContextDependentModules =
        {
            "LaunchClamp", "ModuleWheelBase", "ModuleWheelSuspension", "ModuleWheelDeployment",
            "ModuleGroundPart", "ModuleGroundExperiment", "ModuleGroundSciencePart", "ModuleGroundCommsPart",
            "FSwheel",
        };

        /// <summary>The context-dependent modules whose part cannot exist in orbit at all
        /// (<see cref="ExcludeGroundOnly"/>); the rest of <see cref="ContextDependentModules"/>
        /// (wheels, ground science) spawn in orbit and are captured tagged.</summary>
        internal static readonly string[] GroundOnlyModules = { "LaunchClamp" };

        /// <summary>Null when the part is captured, else the manifest exclusion reason. The
        /// name and prefab rules first, then <see cref="ExcludeGroundOnly"/> for a part whose
        /// prefab carries a <see cref="GroundOnlyModules"/> module (the orbital sweep has no
        /// ground to put it on).</summary>
        internal static string ExclusionReason(string partName, bool hasPrefab, IList<string> moduleNames)
        {
            string reason = ExclusionReason(partName, hasPrefab);
            if (reason != null || moduleNames == null) return reason;
            foreach (string m in moduleNames)
                if (Array.IndexOf(GroundOnlyModules, m) >= 0) return ExcludeGroundOnly;
            return null;
        }

        /// <summary>Null when the part is captured, else the manifest exclusion reason (the
        /// name and prefab rules only).</summary>
        internal static string ExclusionReason(string partName, bool hasPrefab)
        {
            if (string.IsNullOrEmpty(partName)) return ExcludeNoPrefab;
            if (partName.StartsWith("kerbalEVA", StringComparison.Ordinal)) return ExcludeEvaKerbal;
            if (partName == "flag") return ExcludeFlag;
            if (partName == "PotatoRoid" || partName == "PotatoComet") return ExcludeSpaceObject;
            if (!hasPrefab) return ExcludeNoPrefab;
            return null;
        }

        /// <summary>The directory of a part's cfg from its <c>partUrl</c>
        /// (<c>&lt;dir&gt;/&lt;cfgFile&gt;/&lt;partName&gt;</c>): the url minus its last two
        /// segments; null when it has fewer than three.</summary>
        internal static string PartDirectoryFromPartUrl(string partUrl)
        {
            if (string.IsNullOrEmpty(partUrl)) return null;
            string[] segs = partUrl.Split('/');
            if (segs.Length < 3) return null;
            return string.Join("/", segs, 0, segs.Length - 2);
        }

        /// <summary>
        /// Every model url a part config names: each MODEL node's <c>model</c> value, then a
        /// legacy top-level <c>mesh</c> resolved against the part's directory (its <c>.mu</c>
        /// extension dropped, the way the game database names models). Duplicates dropped.
        /// </summary>
        internal static List<string> CollectModelUrls(ConfigNode partConfig, string partUrl)
        {
            var urls = new List<string>();
            if (partConfig == null) return urls;
            foreach (ConfigNode model in partConfig.GetNodes("MODEL"))
            {
                foreach (string v in model.GetValues("model"))
                    AddUnique(urls, v);
            }
            string mesh = partConfig.GetValue("mesh");
            if (!string.IsNullOrEmpty(mesh))
            {
                string name = mesh.EndsWith(".mu", StringComparison.OrdinalIgnoreCase) ? mesh.Substring(0, mesh.Length - 3) : mesh;
                string dir = PartDirectoryFromPartUrl(partUrl);
                AddUnique(urls, dir != null ? dir + "/" + name : name);
            }
            return urls;
        }

        private static void AddUnique(List<string> list, string v)
        {
            if (string.IsNullOrEmpty(v)) return;
            string t = v.Trim();
            if (t.Length > 0 && !list.Contains(t)) list.Add(t);
        }

        /// <summary>First path segment of the first model url (ReStock keeps stock part names
        /// but swaps models, so the cfg url alone would attribute a ReStock model to Squad);
        /// else of the part url; else <c>unknown</c>.</summary>
        internal static string ResolveSource(IList<string> modelUrls, string partUrl)
        {
            if (modelUrls != null)
                foreach (string u in modelUrls)
                {
                    string s = FirstSegment(u);
                    if (s != null) return s;
                }
            return FirstSegment(partUrl) ?? SourceUnknown;
        }

        internal static string FirstSegment(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            string t = url.Trim().TrimStart('/');
            int slash = t.IndexOf('/');
            string s = slash >= 0 ? t.Substring(0, slash) : t;
            return s.Length > 0 ? s : null;
        }

        /// <summary>
        /// The part's tags (design 3.1), in a stable order: <c>hidden</c>,
        /// <c>context-dependent</c>, then one per module in prefab order.
        /// <paramref name="moduleIsStock"/> is parallel to <paramref name="moduleNames"/>
        /// (a module whose type lives in the game's own assembly).
        /// </summary>
        internal static List<string> ComputeTags(IList<string> moduleNames, IList<bool> moduleIsStock, bool hidden)
        {
            var tags = new List<string>();
            if (hidden) tags.Add(TagHidden);
            if (moduleNames == null) return tags;
            foreach (string m in moduleNames)
            {
                if (Array.IndexOf(ContextDependentModules, m) >= 0)
                {
                    tags.Add(TagContextDependent);
                    break;
                }
            }
            for (int i = 0; i < moduleNames.Count; i++)
            {
                string tag = ModuleTag(moduleNames[i], moduleIsStock != null && i < moduleIsStock.Count && moduleIsStock[i]);
                if (tag != null && !tags.Contains(tag)) tags.Add(tag);
            }
            return tags;
        }

        internal static string ModuleTag(string module, bool isStock)
        {
            if (string.IsNullOrEmpty(module)) return null;
            if (module.StartsWith(RestockModulePrefix, StringComparison.Ordinal)) return TagRestockModulePrefix + module;
            if (module == B9ModuleName) return TagB9PartSwitch;
            if (module == GhostPartScaleFields.ModuleName) return TagPartScale;
            if (Array.IndexOf(TextureSwitchModules, module) >= 0) return TagTextureSwitchPrefix + module;
            if (Array.IndexOf(FxModules, module) >= 0) return TagFxModulePrefix + module;
            if (isStock || Array.IndexOf(InertModules, module) >= 0) return null;
            return TagUnknownModulePrefix + module;
        }

        /// <summary>The default-skin case key of one part (P2: default skin only). A part with a
        /// base variant names it as its skin; any other part is <c>default</c>.</summary>
        internal static PartParityCaseKey DefaultCaseKey(PartParityPartEntry e)
        {
            return new PartParityCaseKey
            {
                Part = e.Name,
                Source = e.Source,
                Skin = string.IsNullOrEmpty(e.BaseVariant) ? TestCommandPartParitySweep.DefaultSkinName : e.BaseVariant,
                SkinOrdinal = 0,
            };
        }

        /// <summary>The spawned vessel's name: never the <c>Part Showcase -</c> prefix, which
        /// switches on showcase-only ghost tweaks in <c>GhostVisualBuilder</c>.</summary>
        internal static string VesselName(string caseId) => "PartParity " + (caseId ?? string.Empty);
    }

    /// <summary>
    /// The live half of case authoring: the <c>PartLoader</c> walk and the one-part vessel
    /// node (through <see cref="GhostCoOrbitalRig.AuthorPartNode"/>).
    /// </summary>
    internal static class PartParityCaseAuthoring
    {
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        /// <summary>Every loaded part, captured ones as entries and the rest as exclusions.</summary>
        internal static List<PartParityPartEntry> EnumerateParts(List<PartParityExclusion> exclusions)
        {
            var entries = new List<PartParityPartEntry>();
            List<AvailablePart> loaded = PartLoader.LoadedPartsList;
            if (loaded == null) return entries;
            for (int i = 0; i < loaded.Count; i++)
            {
                AvailablePart info = loaded[i];
                if (info == null) continue;
                string reason = PartParityCaseRules.ExclusionReason(info.name, info.partPrefab != null,
                    info.partPrefab != null ? PrefabModuleNames(info.partPrefab) : null);
                if (reason != null)
                {
                    exclusions?.Add(new PartParityExclusion { Part = info.name, Reason = reason });
                    continue;
                }
                entries.Add(BuildEntry(info));
            }
            return entries;
        }

        private static List<string> PrefabModuleNames(Part prefab)
        {
            var names = new List<string>();
            if (prefab.Modules == null) return names;
            for (int i = 0; i < prefab.Modules.Count; i++)
            {
                PartModule m = prefab.Modules[i];
                if (m == null) continue;
                names.Add(m.moduleName);
                // A mod's subclass of a stock module (ReStock's ModuleRestockLaunchClamp :
                // LaunchClamp) is that module for the exclusion rule: add every base type up to
                // PartModule, so the pure exact-name check sees the stock name too.
                for (Type t = m.GetType().BaseType; t != null && t != typeof(PartModule); t = t.BaseType)
                    if (!names.Contains(t.Name)) names.Add(t.Name);
            }
            return names;
        }

        internal static PartParityPartEntry BuildEntry(AvailablePart info)
        {
            Part prefab = info.partPrefab;
            var e = new PartParityPartEntry
            {
                Name = info.name,
                Title = info.title,
                PartUrl = info.partUrl,
                Category = info.category.ToString(),
                Info = info,
            };
            e.ModelUrls = PartParityCaseRules.CollectModelUrls(info.partConfig, info.partUrl);
            e.Source = PartParityCaseRules.ResolveSource(e.ModelUrls, info.partUrl);
            var isStock = new List<bool>();
            Assembly stockAssembly = typeof(Part).Assembly;
            for (int i = 0; i < prefab.Modules.Count; i++)
            {
                PartModule m = prefab.Modules[i];
                if (m == null) continue;
                e.Modules.Add(m.moduleName);
                isStock.Add(m.GetType().Assembly == stockAssembly);
            }
            bool hidden = info.TechHidden || info.category == PartCategories.none;
            e.Tags = PartParityCaseRules.ComputeTags(e.Modules, isStock, hidden);
            if (prefab.FindModuleImplementing<ModulePartVariants>() != null && prefab.baseVariant != null)
                e.BaseVariant = FirstModuleBaseVariant(prefab, info.partConfig);
            e.B9Modules = PartParitySkinRules.B9Modules(info.partConfig);
            e.SkinOptions = PartParitySkinRules.EnumerateSkinOptions(info.partConfig, e.BaseVariant);
            e.SkinOptions.AddRange(PartParitySkinRules.EnumerateScaleOptions(
                info.partConfig, e.SkinOptions.Count + 1));
            e.SkinOptions.AddRange(PartParityShapeRules.EnumerateOptions(info.partConfig, e.SkinOptions.Count + 1));
            e.SkinOptions.AddRange(PartParityPaintRules.EnumerateOptions(info.partConfig, e.SkinOptions.Count + 1,
                set => TexturesUnlimitedPaint.InstallHasSet(prefab, set),
                e.Modules.Contains(TechnicolorPaint.ModuleName) ? TechnicolorPaint.Library() : null));
            e.SizeMeters = PrefabSizeMeters(prefab);
            return e;
        }

        /// <summary>The base variant's name; on a part with several variant modules the first one's,
        /// because each module's OnLoad overwrites <c>Part.baseVariant</c> with its own.</summary>
        private static string FirstModuleBaseVariant(Part prefab, ConfigNode partConfig)
        {
            List<ConfigNode> nodes = PartParitySkinRules.ModuleNodes(partConfig, PartParityCaseRules.VariantModuleName);
            if (nodes.Count < 2) return prefab.baseVariant.Name;
            string named = nodes[0].GetValue("baseVariant");
            if (!string.IsNullOrEmpty(named)) return named;
            List<PartVariant> list = prefab.FindModuleImplementing<ModulePartVariants>().variantList;
            return list != null && list.Count > 0 ? list[0].Name : prefab.baseVariant.Name;
        }

        /// <summary>The prefab's largest mesh-bounds dimension in part space (works on the
        /// inactive prefab: mesh bounds and the transform matrices, never renderer bounds).</summary>
        internal static double PrefabSizeMeters(Part prefab)
        {
            Transform root = prefab.transform;
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            bool any = false;
            foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf == null || mf.sharedMesh == null) continue;
                Bounds b = mf.sharedMesh.bounds;
                Matrix4x4 toPart = root.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 p = toPart.MultiplyPoint3x4(Corner(b, c));
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                    any = true;
                }
            }
            if (!any) return 0.0;
            Vector3 size = max - min;
            return Math.Max(size.x, Math.Max(size.y, size.z));
        }

        internal static Vector3 Corner(Bounds b, int i)
        {
            Vector3 c = b.center, e = b.extents;
            return c + new Vector3((i & 1) != 0 ? e.x : -e.x, (i & 2) != 0 ? e.y : -e.y, (i & 4) != 0 ? e.z : -e.z);
        }

        /// <summary>The one-part vessel node of a case: every prefab module in prefab order,
        /// the variant written in both keys KSP reads and a B9 option's subtype into its
        /// module's MODULE node (design 3.2), on a placeholder orbit (the co-orbital spawn
        /// replaces it). <paramref name="optionAuthored"/> is false when a B9, scale, shape or paint option found no
        /// MODULE node to write into (the skin proof then reads it as not applied).</summary>
        internal static ConfigNode AuthorVesselNode(AvailablePart info, string variantName, PartParitySkinOption skin,
            string caseId, Vessel anchor, out bool optionAuthored)
        {
            uint flightId = GhostCoOrbitalRig.UniqueFlightIds(1)[0];
            ConfigNode part = GhostCoOrbitalRig.AuthorPartNode(info, flightId, 0, Vector3.zero, null, variantName, null);
            optionAuthored = PartParitySkinRules.AuthorB9Subtype(part, skin)
                || PartParitySkinRules.AuthorFurtherVariant(part, skin) || AuthorSize(part, info, skin, caseId);
            List<string> pose = AuthorStowedPose(part, info.partPrefab, -1);
            if (pose.Count > 0)
                ParsekLog.Verbose(PartParitySweepRunner.Tag, $"case {caseId}: authored stowed pose {string.Join("; ", pose.ToArray())}");
            Orbit src = anchor.orbit;
            var placeholder = new Orbit(src.inclination, src.eccentricity, src.semiMajorAxis, src.LAN,
                src.argumentOfPeriapsis, src.meanAnomalyAtEpoch, src.epoch, src.referenceBody);
            return ProtoVessel.CreateVesselNode(
                PartParityCaseRules.VesselName(caseId), VesselType.Probe, placeholder, 0, new[] { part });
        }

        /// <summary>Writes a scale, a shape or a paint option into the subject's PART node, in every kind of case.
        /// False, and nothing written, for any other option.</summary>
        internal static bool AuthorSize(ConfigNode partNode, AvailablePart info, PartParitySkinOption option, string caseId)
            => AuthorScale(partNode, info.partPrefab, option, caseId)
                || PartParityShapeRules.Author(partNode, info.partConfig, option)
                || PartParityPaintRules.Author(partNode, option);

        /// <summary>
        /// <see cref="PartParitySkinRules.AuthorScale"/> with what the prefab's own resize module says:
        /// which mod is installed (only Rescaled's module has
        /// <see cref="GhostPartScaleFields.FactorKey"/>) and the part's default size. False, and nothing
        /// written, for any other option.
        /// </summary>
        private static bool AuthorScale(ConfigNode partNode, Part prefab, PartParitySkinOption option, string caseId)
        {
            if (option == null || !option.IsScale || prefab == null || prefab.Modules == null) return false;
            PartModule resize = null;
            foreach (PartModule m in prefab.Modules)
                if (resize == null && m != null && m.moduleName == GhostPartScaleFields.ModuleName) resize = m;
            if (resize == null) return false;
            GhostPartScaleFork fork = resize.Fields[GhostPartScaleFields.FactorKey] != null
                ? GhostPartScaleFork.Rescaled : GhostPartScaleFork.Lisias;
            object size = resize.Fields[GhostPartScaleFields.DefaultSizeKey]?.GetValue(resize);
            double defaultSize = size is float || size is double ? Convert.ToDouble(size, Ic) : 0.0;
            bool written = PartParitySkinRules.AuthorScale(partNode, option, fork, defaultSize);
            ParsekLog.Verbose(PartParitySweepRunner.Tag, $"case {caseId}: authored size factor={option.Value} by={fork} " +
                $"defaultSize={defaultSize.ToString("0.###", Ic)} written={(written ? "true" : "false")}");
            return written;
        }

        /// <summary>
        /// The stowed pose of a part whose modules spawn transformed by default (design D.3,
        /// todo PARTPARITY-STOWED-POSE-NOT-STOWED): a lone part's persistent fields are absent,
        /// so stock starts each at its initial value, and a <c>ModuleWheelDeployment</c> then
        /// starts Deployed, a cargo bay whose <c>closedPosition</c> is 1 (the Mk2 and Mk3 bays)
        /// open at <c>animTime</c> 0. Writes <c>stateString = Retracted</c> into every gear
        /// module's MODULE node, and into a cargo bay's deploy module (its
        /// <c>DeployModuleIndex</c>, a <c>ModuleAnimateGeneric</c>) the closed
        /// <c>animTime</c> with the <c>animSwitch</c> that matches it. With
        /// <paramref name="onlyModuleIndex"/> &gt;= 0 only that module index is written. The
        /// MODULE nodes are the authored part's, one per prefab module in prefab order. Returns
        /// one description per value written.
        /// </summary>
        internal static List<string> AuthorStowedPose(ConfigNode partNode, Part prefab, int onlyModuleIndex)
        {
            var written = new List<string>();
            if (partNode == null || prefab == null || prefab.Modules == null) return written;
            ConfigNode[] modules = partNode.GetNodes("MODULE");
            if (modules.Length != prefab.Modules.Count) return written;
            for (int i = 0; i < prefab.Modules.Count; i++)
            {
                PartModule m = prefab.Modules[i];
                if (m is ModuleWheels.ModuleWheelDeployment && (onlyModuleIndex < 0 || onlyModuleIndex == i))
                {
                    modules[i].SetValue("stateString", PartParityStateWave.GearStowedStateString, true);
                    written.Add($"{m.moduleName}[{i.ToString(Ic)}] stateString={PartParityStateWave.GearStowedStateString}");
                }
                else if (m is ModuleCargoBay bay)
                {
                    int t = FlightRecorder.BayDoorIndex(prefab, bay);
                    if (t < 0 || t >= prefab.Modules.Count || !(prefab.Modules[t] is ModuleAnimateGeneric)) continue;
                    if (onlyModuleIndex >= 0 && onlyModuleIndex != t) continue;
                    float closed = PartParityStateWave.CargoBayClosedAnimTime(bay.closedPosition);
                    bool animSwitch = PartParityStateWave.AnimSwitchAt(closed);
                    modules[t].SetValue("animTime", closed.ToString("R", Ic), true);
                    modules[t].SetValue("animSwitch", animSwitch ? "True" : "False", true);
                    written.Add($"{prefab.Modules[t].moduleName}[{t.ToString(Ic)}] animTime={closed.ToString("0.###", Ic)} " +
                        $"animSwitch={(animSwitch ? "True" : "False")} (closedPosition={bay.closedPosition.ToString("0.###", Ic)})");
                }
            }
            return written;
        }

        /// <summary>The deploy limit an <c>animate-generic</c> case is saved with when the part's own
        /// keeps its button from moving anything.</summary>
        internal const float HalfDeployPercent = 50f;

        /// <summary>
        /// Pure: whether a module's button moves nothing at its own deploy limit. Stock's FixedUpdate stops
        /// an opening clip at the limit, mirrored under <c>revClampPercent</c> (decompiled KSP 1.12.5), so
        /// the 100% a part starts with stops MKS's cradle legs at 0: the player lowers them by the slider.
        /// </summary>
        internal static bool DeployLimitHoldsShut(
            bool allowDeployLimit, float deployPercent, bool revClampPercent, bool revClampSpeed)
            => allowDeployLimit && !revClampSpeed && (revClampPercent ? deployPercent > 99.5f : deployPercent <= 0f);

        /// <summary>Saves the pressed module of a case at half its limit when
        /// <see cref="DeployLimitHoldsShut"/>. Returns what it wrote, or null.</summary>
        internal static string AuthorDeployLimit(ConfigNode partNode, Part prefab, int moduleIndex)
        {
            ConfigNode[] modules = partNode?.GetNodes("MODULE");
            if (prefab == null || modules == null || modules.Length != prefab.Modules.Count
                || moduleIndex < 0 || moduleIndex >= modules.Length
                || !(prefab.Modules[moduleIndex] is ModuleAnimateGeneric m)
                || !DeployLimitHoldsShut(m.allowDeployLimit, m.deployPercent, m.revClampPercent, m.revClampSpeed)) return null;
            string percent = HalfDeployPercent.ToString("R", Ic);
            modules[moduleIndex].SetValue("deployPercent", percent, true);
            return $"{m.moduleName}[{moduleIndex.ToString(Ic)}] deployPercent={percent}";
        }

        /// <summary>Writes the values that stand a mod's part stowed
        /// (<see cref="ModPartModuleRow.pressStowedValues"/> of the module's row) into the MODULE nodes of
        /// the modules they name. Returns one description per value written.</summary>
        internal static List<string> AuthorStowedValues(ConfigNode partNode, Part prefab, string moduleName)
        {
            var written = new List<string>();
            if (partNode == null || !ModPartModuleTable.TryGetRow(moduleName, ModPartStateFamily.Deploy, out ModPartModuleRow row)
                || row.pressStowedValues == null) return written;
            List<string> names = ModPartModulePoll.ModuleNames(prefab);
            ConfigNode[] modules = partNode.GetNodes("MODULE");
            if (modules.Length != names.Count) return written;
            foreach (string value in row.pressStowedValues)
            {
                int dot = value.IndexOf('.'), equals = value.IndexOf('=');
                for (int i = 0; i < names.Count; i++)
                {
                    if (names[i] != value.Substring(0, dot)) continue;
                    modules[i].SetValue(value.Substring(dot + 1, equals - dot - 1), value.Substring(equals + 1), true);
                    written.Add($"{names[i]}[{i.ToString(Ic)}] {value.Substring(dot + 1)}");
                }
            }
            return written;
        }

        /// <summary>The selected variant's name of the live part's first (or
        /// <paramref name="moduleIndex"/>-th) variant module, null when it has none.</summary>
        internal static string LiveVariantName(Part part, int moduleIndex = 0)
        {
            List<ModulePartVariants> all = part != null ? part.FindModulesImplementing<ModulePartVariants>() : null;
            ModulePartVariants mv = all != null && moduleIndex < all.Count ? all[moduleIndex] : null;
            return mv != null && mv.SelectedVariant != null ? mv.SelectedVariant.Name : null;
        }

        /// <summary>
        /// The live skin of the proof's module after OnStart: the selected variant, or the
        /// current subtype of the B9 module whose <c>moduleID</c> is the proof's (the first B9
        /// module when the proof names none), read by reflection
        /// (<see cref="PartParitySkinRules.ReadB9Subtype"/>; no compile-time reference to
        /// B9PartSwitch). <paramref name="member"/> names what was read: <c>ModulePartVariants.SelectedVariant</c>,
        /// the reflected member, <c>no-module</c>, or null for a proof that names no module.
        /// </summary>
        internal static string LiveSkinName(Part part, PartParitySkinProof proof, out string member)
        {
            member = null;
            if (part == null || proof == null || proof.Module == null) return null;
            if (proof.Module == PartParityCaseRules.VariantModuleName)
            {
                member = "ModulePartVariants.SelectedVariant";
                return LiveVariantName(part, proof.VariantModule);
            }
            if (proof.Module == GhostPartScaleFields.ModuleName)
            {
                member = "model.localScale over the prefab's";
                return LiveModelScale(part);
            }
            if (PartParityShapeRules.IsShapeModule(proof.Module))
            {
                member = "the shape's saved fields on the live modules";
                return PartParityShapeRules.ReadBack(proof.Module, proof.Requested,
                    (module, key) => LiveField(part, module, 0, PartParityShapeRules.LiveMember(key)));
            }
            if (PartParityPaintRules.Paints(proof.Module))
            {
                member = "the paint fields on the live modules";
                return PartParityPaintRules.ReadBack(proof.Paint,
                    (module, occurrence, key) => module == TechnicolorPaint.ModuleName
                        ? PartParityPaintRules.LiveZone(part.Modules[TechnicolorPaint.ModuleName], key)
                        : LiveField(part, module, occurrence, key));
            }
            member = "no-module";
            if (proof.Module != PartParityCaseRules.B9ModuleName) return null;
            var modules = new List<PartModule>();
            foreach (PartModule m in part.Modules)
                if (m != null && m.moduleName == PartParityCaseRules.B9ModuleName) modules.Add(m);
            int at = PartParitySkinRules.B9ModuleAt(modules.ConvertAll(
                m => PartParitySkinRules.ReadStringMember(m, PartParitySkinRules.B9ModuleIdKey)), proof);
            return at >= 0 ? PartParitySkinRules.ReadB9Subtype(modules[at], out member) : null;
        }

        private static string LiveField(Part part, string module, int occurrence, string field)
        {
            foreach (PartModule m in part.Modules)
                if (m != null && m.moduleName == module && occurrence-- == 0)
                    return Convert.ToString(ModMembers.FieldOf(m.GetType(), field)?.GetValue(m), Ic);
            return null;
        }

        /// <summary>
        /// The live part's size over its prefab's, measured on the model child the ghost builder
        /// scales, so it proves the resize itself and not the module's own fields. Absolute: a
        /// mirrored part has a negative axis. Null when a model child is missing or flat.
        /// </summary>
        private static string LiveModelScale(Part part)
        {
            Transform live = part.transform.Find("model");
            Part prefab = part.partInfo != null ? part.partInfo.partPrefab : null;
            Transform source = prefab != null ? prefab.transform.Find("model") : null;
            if (live == null || source == null || source.localScale.x == 0f) return null;
            return PartParitySkinRules.FormatScale(Math.Abs(live.localScale.x / source.localScale.x));
        }

        /// <summary>Formats a size for a log line, metres.</summary>
        internal static string FormatMeters(double m) => m.ToString("0.00", Ic);
    }
}
