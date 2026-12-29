using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine;

namespace Parsek
{
    /// <summary>One Textures Unlimited module of a part as the ghost shows it.</summary>
    internal sealed class TexturesUnlimitedChoice
    {
        /// <summary>The module's position among the part's modules of its name.</summary>
        internal int Occurrence;

        /// <summary>The texture set; null when the module paints nothing.</summary>
        internal string SetName;

        /// <summary>The set is one of the mod's KSP_MODEL_SHADER sets, a list of its own.</summary>
        internal bool ModelShader;

        /// <summary>The player's colours as saved, null for the set's own.</summary>
        internal string Colours;
    }

    /// <summary>
    /// The skins and paint of Textures Unlimited on a ghost (todo TEXTURES-UNLIMITED-SUPPORT). The choice
    /// is saved on the part; the mod's own <c>TextureSet.enable</c>, called by reflection, puts it on a
    /// <see cref="GhostPaintCopy"/>. Read from the source of 1.6.4.30:
    /// <list type="bullet">
    /// <item><c>KSPTextureSwitch</c> applies its saved set and colours in <c>OnLoad</c>, so before
    /// B9PartSwitch looks at the textures and with the prefab's meshes switched on and off.</item>
    /// <item><c>TUPartVariant</c> follows the stock variant: each time one is applied (stock does so in
    /// <c>OnStart</c>) it takes the set the VARIANT's EXTRA_INFO names, with the saved colours only while
    /// they were made on that variant.</item>
    /// </list>
    /// </summary>
    internal sealed class TexturesUnlimitedPaint : IGhostPaintReader
    {
        internal const string SwitchModule = ProceduralPartShape.PaintModuleName;
        internal const string VariantModule = "TUPartVariant";

        internal const string SwitchSetKey = "currentTextureSet";
        internal const string ColoursKey = "persistentData";
        internal const string VariantNameKey = "variantName";

        internal const string SetListField = "textureSets";
        internal const string LoaderType = "KSPShaderTools.TexturesUnlimitedLoader";
        internal const string FindSetMethod = "getTextureSet";
        internal const string FindModelShaderSetMethod = "getModelShaderTextureSet";
        internal const string TextureSetType = "KSPShaderTools.TextureSet";
        internal const string EnableMethod = "enable";
        internal const string DefaultColoursField = "maskColors";
        internal const string MaterialsField = "textureData";
        internal const string FairingField = "stockFairing";
        internal const string FairingModule = "ModuleProceduralFairing";
        internal const string StockVariantModule = "ModulePartVariants";
        internal const string MaterialType = "KSPShaderTools.TextureSetMaterialData";

        private const string KeyStart = "tu";

        private readonly List<KeyValuePair<PartModule, TexturesUnlimitedChoice>> switches
            = new List<KeyValuePair<PartModule, TexturesUnlimitedChoice>>();
        private readonly List<KeyValuePair<PartModule, TexturesUnlimitedChoice>> variants
            = new List<KeyValuePair<PartModule, TexturesUnlimitedChoice>>();
        private PartVariant variant;
        // The part has a stock variant whose materials the ghost takes itself: not on a hidden copy, whose own
        // modules already painted it.
        private bool wearsStockVariant;

        public string LookKey { get; private set; }

        private TexturesUnlimitedPaint() { }

        /// <summary>The reader for a part, or null when the mod does not paint it.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static TexturesUnlimitedPaint For(Part prefab, ConfigNode partNode, string variantName)
        {
            if (prefab == null || prefab.Modules == null) return null;
            TexturesUnlimitedPaint paint = null;
            int switchCount = 0, variantCount = 0;
            for (int i = 0; i < prefab.Modules.Count; i++)
            {
                PartModule module = prefab.Modules[i];
                bool isSwitch = module != null && module.moduleName == SwitchModule;
                if (!isSwitch && (module == null || module.moduleName != VariantModule)) continue;
                if (paint == null)
                    paint = new TexturesUnlimitedPaint
                    {
                        variant = VariantOf(prefab, variantName),
                        wearsStockVariant = prefab.FindModuleImplementing<ModulePartVariants>() != null,
                    };
                if (isSwitch)
                {
                    TexturesUnlimitedChoice choice = SwitchChoice(ProceduralPartShape.SavedModule(partNode, SwitchModule, switchCount),
                        switchCount++, Text(module, SwitchSetKey), Text(module, ColoursKey));
                    paint.switches.Add(new KeyValuePair<PartModule, TexturesUnlimitedChoice>(module, choice));
                }
                else if (paint.variant != null)
                {
                    int moduleIndex = Field(module, "moduleIndex") is int index ? index : 0;
                    TexturesUnlimitedChoice choice = VariantChoice(ProceduralPartShape.SavedModule(partNode, VariantModule, variantCount),
                        variantCount++, moduleIndex, paint.variant.Name, paint.variant.GetExtraInfoValue);
                    paint.variants.Add(new KeyValuePair<PartModule, TexturesUnlimitedChoice>(module, choice));
                }
            }
            if (paint == null) return null;
            paint.LookKey = KeyOf(paint.switches.ConvertAll(s => s.Value), paint.variants.ConvertAll(v => v.Value),
                paint.variant?.Name, paint.wearsStockVariant);
            return paint.LookKey == null ? null : paint;
        }

        /// <summary>The key of the skins and colours alone, for a part whose own modules put them on
        /// (<see cref="ProceduralPartCopy"/>).</summary>
        internal static string SwitchLook(Part part, ConfigNode partNode)
        {
            TexturesUnlimitedPaint paint = For(part, partNode, null);
            return paint == null ? null : KeyOf(paint.switches.ConvertAll(s => s.Value), new TexturesUnlimitedChoice[0], null);
        }

        /// <summary>The reader for what is still missing on such a copy, or null: the set of its stock variant,
        /// which the game applies after the copy's own skins (the bases and sides of Procedural Fairings).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static TexturesUnlimitedPaint ForShapedCopy(Part copy, ConfigNode partNode, string variantName)
        {
            TexturesUnlimitedPaint paint = For(copy, partNode, variantName);
            return paint != null && paint.KeepVariantsOnly() ? paint : null;
        }

        // False when the variants alone paint nothing.
        private bool KeepVariantsOnly()
        {
            switches.Clear();
            wearsStockVariant = false;
            LookKey = KeyOf(new TexturesUnlimitedChoice[0], variants.ConvertAll(v => v.Value), variant?.Name);
            return LookKey != null;
        }

        /// <summary>Pure: one key for the skins a hidden copy wears and the look of its variant.</summary>
        internal static string JoinLooks(string switchLook, string variantLook)
            => switchLook == null || variantLook == null ? switchLook ?? variantLook
                : switchLook + variantLook.Substring(KeyStart.Length);

        /// <summary>
        /// The reader for the panels of a stock fairing, or null when they keep the stock look. A
        /// <c>TUPartVariant</c> with <c>stockFairing</c> writes its set on the panels the fairing has at the moment
        /// the stock variant is applied: in flight in <c>ModulePartVariants.OnStart</c>, so only on a part whose
        /// fairing module stands before it and has spawned them. It is the last to write: it listens for the
        /// variant since <c>OnLoad</c>, the fairing since <c>OnStart</c>, and stock's <c>EventData.Fire</c> calls
        /// the oldest listener last.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static TexturesUnlimitedPaint ForFairing(Part prefab, ConfigNode partNode, string variantName)
        {
            TexturesUnlimitedPaint paint = For(prefab, partNode, variantName);
            if (paint == null) return null;
            var names = new List<string>();
            foreach (PartModule module in prefab.Modules) names.Add(module?.moduleName);
            if (!PanelsStandBeforeTheVariant(names)) return null;
            paint.variants.RemoveAll(v => !(Field(v.Key, FairingField) is bool on && on));
            return paint.KeepVariantsOnly() ? paint : null;
        }

        // ----- pure rules -----

        /// <summary>Whether a part's fairing spawns its panels before its stock variant is applied: stock starts
        /// the modules in their order on the part.</summary>
        internal static bool PanelsStandBeforeTheVariant(List<string> moduleNames)
        {
            int fairing = moduleNames.LastIndexOf(FairingModule);
            return fairing >= 0 && moduleNames.LastIndexOf(StockVariantModule) > fairing;
        }

        /// <summary>What a <c>KSPTextureSwitch</c> shows: the saved set, else (a recording made before the mod
        /// was installed) the one the part loads with. Saved colours belong to the saved set.</summary>
        internal static TexturesUnlimitedChoice SwitchChoice(ConfigNode saved, int occurrence,
            string prefabSet, string prefabColours)
        {
            string set = NullIfEmpty(saved?.GetValue(SwitchSetKey));
            return new TexturesUnlimitedChoice
            {
                Occurrence = occurrence,
                SetName = set ?? NullIfEmpty(prefabSet),
                Colours = NullIfEmpty(set != null ? saved.GetValue(ColoursKey) : prefabColours),
            };
        }

        /// <summary>What a <c>TUPartVariant</c> shows on a stock variant: the set of the variant's EXTRA_INFO
        /// (<c>textureSet</c>, numbered for a second module, else <c>modelShader</c>), with the saved colours
        /// only when they were saved on this variant.</summary>
        internal static TexturesUnlimitedChoice VariantChoice(ConfigNode saved, int occurrence, int moduleIndex,
            string variantName, Func<string, string> extraInfo)
        {
            string numbered = "textureSet" + moduleIndex.ToString(CultureInfo.InvariantCulture);
            string set = moduleIndex > 0 ? NullIfEmpty(extraInfo(numbered))
                : NullIfEmpty(extraInfo("textureSet")) ?? NullIfEmpty(extraInfo(numbered));
            var choice = new TexturesUnlimitedChoice { Occurrence = occurrence, SetName = set };
            if (set == null)
            {
                choice.SetName = NullIfEmpty(extraInfo("modelShader"));
                choice.ModelShader = choice.SetName != null;
            }
            if (choice.SetName != null && saved != null && saved.GetValue(VariantNameKey) == variantName)
                choice.Colours = NullIfEmpty(saved.GetValue(ColoursKey));
            return choice;
        }

        /// <summary>The look's key, null when no module paints anything. The stock variant is part of it when a
        /// set follows it or the unpainted meshes take its materials.</summary>
        internal static string KeyOf(IList<TexturesUnlimitedChoice> switches, IList<TexturesUnlimitedChoice> variants,
            string variantName, bool wearsStockVariant = false)
        {
            var key = new StringBuilder(KeyStart);
            bool any = Append(key, "set", switches);
            var byVariant = new StringBuilder();
            if (Append(byVariant, "variantSet", variants))
            {
                any = true;
                key.Append(";variant=").Append(variantName).Append(byVariant);
            }
            else if (any && wearsStockVariant) key.Append(";stockVariant=").Append(variantName);
            return any ? key.ToString() : null;
        }

        private static bool Append(StringBuilder key, string label, IList<TexturesUnlimitedChoice> choices)
        {
            bool any = false;
            foreach (TexturesUnlimitedChoice c in choices)
            {
                if (c.SetName == null) continue;
                any = true;
                key.Append(';').Append(label).Append(c.Occurrence.ToString(CultureInfo.InvariantCulture)).Append('=')
                    .Append(c.ModelShader ? "modelShader:" : string.Empty).Append(c.SetName)
                    .Append('[').Append(c.Colours).Append(']');
            }
            return any;
        }

        private static string NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;

        // ----- the mod's own steps, in the order a live part runs them -----

        public void Paint(GhostPaintCopy copy)
        {
            foreach (KeyValuePair<PartModule, TexturesUnlimitedChoice> s in switches)
            {
                object set = SetOfSwitch(s.Key, s.Value.SetName);
                // Without its saved set the live part keeps the look it loaded with.
                if (set == null) continue;
                foreach (Transform root in SwitchRoots(s.Key, copy.Root)) Enable(set, root, s.Value.Colours, copy);
            }
            if (wearsStockVariant) copy.WearVariantMaterials(variant?.Materials);
            if (variants.Count == 0) return;
            Transform model = FindFirst(copy.Root, "model");
            if (model == null) return;
            variant.UpdateModel(model);
            foreach (KeyValuePair<PartModule, TexturesUnlimitedChoice> v in variants)
            {
                if (v.Value.SetName == null) continue;
                object set = FindSet(v.Key, v.Value.ModelShader ? FindModelShaderSetMethod : FindSetMethod, v.Value.SetName);
                if (set != null) Enable(set, model, v.Value.Colours, copy);
            }
        }

        /// <summary>Whether the install defines a texture set that a config of <paramref name="prefab"/> names.
        /// The mod logs an error for one it does not have.</summary>
        internal static bool InstallHasSet(Part prefab, string setName)
        {
            foreach (PartModule module in prefab.Modules)
                if (module != null && (module.moduleName == SwitchModule || module.moduleName == VariantModule))
                    return FindSet(module, FindSetMethod, setName) != null;
            return false;
        }

        // The mod's list of sets, reached through one of its modules.
        private static object FindSet(PartModule module, string method, string setName)
        {
            Type loader = module.GetType().Assembly.GetType(LoaderType, true);
            MethodInfo find = loader.GetMethod(method, BindingFlags.Static | BindingFlags.Public
                | BindingFlags.NonPublic) ?? throw new MissingMethodException(loader.Name, method);
            return find.Invoke(null, new object[] { setName });
        }

        /// <summary>Writes the look on a fairing panel's own material (TUPartVariant.applyConfig): the first
        /// MATERIAL of the set, whatever meshes it names.</summary>
        internal void PaintPanel(Material panel)
        {
            foreach (KeyValuePair<PartModule, TexturesUnlimitedChoice> v in variants)
            {
                if (v.Value.SetName == null) continue;
                object set = FindSet(v.Key, v.Value.ModelShader ? FindModelShaderSetMethod : FindSetMethod, v.Value.SetName);
                if (set == null) continue;
                object data = ((Array)ModMembers.FieldOf(set.GetType(), MaterialsField).GetValue(set)).GetValue(0);
                ModMembers.Call(data, "apply", panel, false);
                ModMembers.Call(data, "applyRecoloring", panel, ColoursOf(set, v.Value.Colours));
            }
        }

        private static Array ColoursOf(object set, string saved)
        {
            var own = (Array)ModMembers.FieldOf(set.GetType(), DefaultColoursField).GetValue(set);
            return saved == null ? own : ParseColours(own.GetType().GetElementType(), saved);
        }

        private static void Enable(object set, Transform root, string savedColours, GhostPaintCopy copy)
        {
            Material[] before = copy.FirstMaterials();
            ModMembers.Call(set, EnableMethod, root, ColoursOf(set, savedColours), false);
            if (ReplacesMaterials(set)) copy.MarkReplaced(before);
        }

        // Each colour's constructor takes its saved text.
        private static Array ParseColours(Type colour, string saved)
        {
            string[] parts = saved.Split(';');
            Array colours = Array.CreateInstance(colour, parts.Length);
            for (int i = 0; i < parts.Length; i++)
                colours.SetValue(Activator.CreateInstance(colour, new object[] { parts[i] }), i);
            return colours;
        }

        // "create" gives the mesh a new material, "update" writes on the one it has.
        private static bool ReplacesMaterials(object set)
        {
            foreach (object data in (Array)ModMembers.FieldOf(set.GetType(), MaterialsField).GetValue(set))
                if (string.Equals(Text(data, "mode"), "update", StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        // The prefab's module holds the sets its config offers, written out in the part or named. With a name
        // the install has no set for, the mod's module stops with an error before it paints
        // (TextureSetContainer.getTextureSetNames), so the live part keeps its plain look.
        private static object SetOfSwitch(PartModule module, string setName)
        {
            object container = Field(module, SetListField);
            if (container == null) throw new MissingFieldException(SwitchModule, SetListField);
            object found = null;
            foreach (object set in (Array)ModMembers.FieldOf(container.GetType(), SetListField).GetValue(container))
            {
                if (set == null) return null;
                if (found == null && Text(set, "name") == setName) found = set;
            }
            return found;
        }

        // KSPTextureSwitch.getModelTransforms.
        private static List<Transform> SwitchRoots(PartModule module, Transform partRoot)
        {
            var roots = new List<Transform>();
            string name = Text(module, "transformName");
            int index = Field(module, "transformIndex") is int i ? i : -1;
            foreach (string rootName in (Text(module, "rootNames") ?? "model").Split(','))
                foreach (Transform root in Named(partRoot, rootName.Trim()))
                {
                    if (string.IsNullOrEmpty(name)) { roots.Add(root); continue; }
                    List<Transform> below = Named(root, name);
                    if (index < 0) roots.AddRange(below);
                    else roots.Add(below[index]);
                }
            return roots;
        }

        private static List<Transform> Named(Transform root, string name)
        {
            var found = new List<Transform>();
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) found.Add(t);
            return found;
        }

        private static Transform FindFirst(Transform root, string name)
        {
            Transform direct = root.Find(name);
            if (direct != null) return direct;
            List<Transform> all = Named(root, name);
            return all.Count > 0 ? all[0] : null;
        }

        private static PartVariant VariantOf(Part prefab, string variantName)
        {
            List<PartVariant> list = prefab.FindModuleImplementing<ModulePartVariants>()?.variantList;
            if (list != null)
                foreach (PartVariant v in list)
                    if (v != null && string.Equals(v.Name, variantName, StringComparison.OrdinalIgnoreCase)) return v;
            return prefab.baseVariant;
        }

        private static object Field(object target, string name)
            => ModMembers.FieldOf(target.GetType(), name)?.GetValue(target);

        private static string Text(object target, string name) => Field(target, name) as string;
    }
}
