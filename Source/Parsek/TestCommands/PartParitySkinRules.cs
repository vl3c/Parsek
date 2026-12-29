using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace Parsek.TestCommands
{
    /// <summary>One skin case of a part beyond its base skin (design-part-ghost-parity.md 3.2):
    /// one <c>ModulePartVariants</c> VARIANT, or one SUBTYPE of one <c>ModuleB9PartSwitch</c>
    /// module with every other module of the part left at its base, or one size of a part a
    /// resize mod can scale.</summary>
    internal sealed class PartParitySkinOption
    {
        /// <summary><see cref="PartParityCaseRules.VariantModuleName"/>,
        /// <see cref="PartParityCaseRules.B9ModuleName"/> or
        /// <see cref="GhostPartScaleFields.ModuleName"/>.</summary>
        internal string Module;

        /// <summary>The B9 module's <c>moduleID</c>; null for a variant or a B9 module without one.</summary>
        internal string ModuleId;

        /// <summary>The B9 module's position among the part's B9 modules in prefab order (the
        /// MODULE node the authoring writes into); for a variant of a part's second or later
        /// <c>ModulePartVariants</c>, that module's position among them; -1 for any other.</summary>
        internal int ModuleIndex = -1;

        /// <summary>The VARIANT or SUBTYPE name the case authors.</summary>
        internal string Value;

        /// <summary>The case key's skin: the variant name, or <c>&lt;moduleID&gt;=&lt;subtype&gt;</c>.</summary>
        internal string Skin;

        /// <summary>The case key's skin ordinal (1.., the base skin is 0).</summary>
        internal int Ordinal;

        /// <summary>The size factor a scale option authors; 1 for every other option.</summary>
        internal float ScaleFactor = 1f;

        internal bool IsScale => Module == GhostPartScaleFields.ModuleName;

        /// <summary>The shape a procedural part's option authors; null for every other option.</summary>
        internal PartParityShapeCase Shape;

        /// <summary>What a painted option authors (<see cref="PartParityPaintRules"/>); null for every other
        /// option.</summary>
        internal List<PartParityPaintField> Paint;

        /// <summary>The VARIANT a painted option flies on; null for the base one.</summary>
        internal string PaintedVariant;
    }

    /// <summary>One <c>ModuleB9PartSwitch</c> MODULE node of a part config.</summary>
    internal sealed class PartParityB9Module
    {
        internal string ModuleId;
        internal int Index;
        internal readonly List<string> Subtypes = new List<string>();
    }

    /// <summary>The number of cases per skin kind (the step-start log line, design 7).</summary>
    internal sealed class PartParitySkinCounts
    {
        internal int Base;
        internal int Variant;
        internal int B9;
        internal int Scaled;
        internal int Shaped;
        internal int Painted;
        internal int Total => Base + Variant + B9 + Scaled + Shaped + Painted;
    }

    /// <summary>
    /// The pure skin rules of the sweep (design-part-ghost-parity.md 3.2): which skin cases a
    /// part config offers under <c>skins=all</c>, their case-key skin names, how one is written
    /// into the authored PART node, how the snapshot's skin is read back, and the skin proof's
    /// flags. Every rule reads ConfigNodes or plain objects only, so xUnit drives it.
    /// </summary>
    internal static class PartParitySkinRules
    {
        /// <summary>The key B9PartSwitch persists a module's subtype under (decompiled
        /// <c>ModuleB9PartSwitch.CurrentSubtypeName</c>, <c>[NodeData(name = "currentSubtype",
        /// persistent = true)]</c>, B9PartSwitch 2.21.0.4): the key its <c>OnLoad</c> reads and
        /// its <c>OnSave</c> writes, so the one an authored MODULE node and a snapshot carry.</summary>
        internal const string B9SubtypeKey = "currentSubtype";

        /// <summary>The key B9 (<c>CustomPartModule.moduleID</c>) routes a MODULE node by: a
        /// node whose <c>moduleID</c> names another B9 module of the part is loaded into that one.</summary>
        internal const string B9ModuleIdKey = "moduleID";

        /// <summary>The module id part of a B9 skin name when the module has no <c>moduleID</c>
        /// (B9 removes every unnamed module of a part that has several, so only a lone module is unnamed).</summary>
        internal const string B9UnnamedModuleLabel = "b9";

        internal const string B9SkinSeparator = "=";

        /// <summary>The live members a B9 module's subtype is read from by reflection, in order
        /// (no compile-time reference to B9PartSwitch): a field or property of this name, ignoring
        /// case (the installed DLL has the property <c>CurrentSubtypeName</c>) ...</summary>
        internal const string B9SubtypeNameMember = "currentSubtypeName";

        /// <summary>... else this member's <c>Name</c> (<c>ModuleB9PartSwitch.CurrentSubtype</c>,
        /// a <c>PartSubtype</c>).</summary>
        internal const string B9SubtypeObjectMember = "CurrentSubtype";
        internal const string B9SubtypeObjectNameMember = "Name";

        /// <summary>The real skin is not the ghost's (a ghost defect, raised even when the
        /// pictures match).</summary>
        internal const string FlagSkinMismatch = "skin-mismatch";

        /// <summary>The ghost builder does not model this switcher option: no B9 subtype was
        /// recorded for the module, or the subtype carries texture, material or module rules the
        /// builder does not apply, so the case's ghost skin is null.</summary>
        internal const string FlagSkinNotModelledPrefix = "skin-not-modelled:";
        internal const string ModelledTokenB9 = "b9";

        private const string VariantsModule = PartParityCaseRules.VariantModuleName;
        private const string B9Module = PartParityCaseRules.B9ModuleName;

        // ----- enumeration -----

        /// <summary>Every MODULE node of <paramref name="partConfig"/> named <paramref name="module"/>, in order.</summary>
        internal static List<ConfigNode> ModuleNodes(ConfigNode partConfig, string module)
        {
            var list = new List<ConfigNode>();
            if (partConfig == null) return list;
            foreach (ConfigNode m in partConfig.GetNodes("MODULE"))
                if (m != null && m.GetValue("name") == module) list.Add(m);
            return list;
        }

        /// <summary>The VARIANT names of the part's first (or <paramref name="moduleIndex"/>-th)
        /// <c>ModulePartVariants</c> node, in config order, empty and duplicate (case-insensitive)
        /// names dropped.</summary>
        internal static List<string> VariantNames(ConfigNode partConfig, int moduleIndex = 0)
        {
            var names = new List<string>();
            List<ConfigNode> nodes = ModuleNodes(partConfig, VariantsModule);
            if (nodes.Count <= moduleIndex) return names;
            foreach (ConfigNode v in nodes[moduleIndex].GetNodes("VARIANT"))
                AddUniqueIgnoreCase(names, v?.GetValue("name"));
            return names;
        }

        /// <summary>Every <c>ModuleB9PartSwitch</c> node of the part, in config order (the
        /// prefab's module order), with its <c>moduleID</c> and SUBTYPE names.</summary>
        internal static List<PartParityB9Module> B9Modules(ConfigNode partConfig)
        {
            var list = new List<PartParityB9Module>();
            List<ConfigNode> nodes = ModuleNodes(partConfig, B9Module);
            for (int i = 0; i < nodes.Count; i++)
            {
                string id = nodes[i].GetValue(B9ModuleIdKey);
                var m = new PartParityB9Module { ModuleId = string.IsNullOrEmpty(id) ? null : id.Trim(), Index = i };
                foreach (ConfigNode st in nodes[i].GetNodes("SUBTYPE"))
                    AddUniqueOrdinal(m.Subtypes, st?.GetValue("name"));
                list.Add(m);
            }
            return list;
        }

        /// <summary>The case-key skin of one B9 subtype: <c>&lt;moduleID&gt;=&lt;subtype&gt;</c>,
        /// <c>b9=&lt;subtype&gt;</c> for an unnamed module. The case id maps <c>=</c> to <c>-</c>.</summary>
        internal static string B9SkinName(string moduleId, string subtype)
            => (string.IsNullOrEmpty(moduleId) ? B9UnnamedModuleLabel : moduleId) + B9SkinSeparator + (subtype ?? string.Empty);

        /// <summary>
        /// The skin cases beyond the base skin (ordinal 0, <see cref="PartParityCaseRules.DefaultCaseKey"/>)
        /// that <c>skins=all</c> adds, in ordinal order:
        /// <list type="number">
        /// <item>every VARIANT of the <c>ModulePartVariants</c> node other than
        /// <paramref name="baseVariant"/> (case-insensitive), in config order; none when the part
        /// has no live variant module (<paramref name="baseVariant"/> null);</item>
        /// <item>then, per further <c>ModulePartVariants</c> node, every VARIANT its base case does not
        /// show, as <c>variant2=&lt;name&gt;</c>, the first module left at its base;</item>
        /// <item>then, per <c>ModuleB9PartSwitch</c> module in prefab order, EVERY one of its
        /// SUBTYPEs, the default included (the base case authors no subtype, so the default's own
        /// case is the one that proves the authoring), each with every other module left at its
        /// base: one module at a time, never the cross product.</item>
        /// </list>
        /// A skin name already taken (a duplicate VARIANT / SUBTYPE) is dropped.
        /// </summary>
        internal static List<PartParitySkinOption> EnumerateSkinOptions(ConfigNode partConfig, string baseVariant)
        {
            var options = new List<PartParitySkinOption>();
            var taken = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(baseVariant)) taken.Add(baseVariant);
            int ordinal = 1;
            if (!string.IsNullOrEmpty(baseVariant))
            {
                foreach (string v in VariantNames(partConfig))
                {
                    if (string.Equals(v, baseVariant, StringComparison.OrdinalIgnoreCase) || !taken.Add(v)) continue;
                    options.Add(new PartParitySkinOption { Module = VariantsModule, Value = v, Skin = v, Ordinal = ordinal++ });
                }
            }
            List<ConfigNode> variantModules = ModuleNodes(partConfig, VariantsModule);
            for (int k = 1; !string.IsNullOrEmpty(baseVariant) && k < variantModules.Count; k++)
            {
                List<string> names = VariantNames(partConfig, k);
                // The base case leaves the module at index 0: the first VARIANT with a baseVariant key,
                // the implicit base without one.
                for (int i = string.IsNullOrEmpty(variantModules[k].GetValue("baseVariant")) ? 0 : 1; i < names.Count; i++)
                {
                    options.Add(new PartParitySkinOption
                    {
                        Module = VariantsModule, ModuleIndex = k, Value = names[i], Ordinal = ordinal++,
                        Skin = "variant" + (k + 1).ToString(CultureInfo.InvariantCulture) + B9SkinSeparator + names[i],
                    });
                }
            }
            foreach (PartParityB9Module m in B9Modules(partConfig))
            {
                foreach (string st in m.Subtypes)
                {
                    string skin = B9SkinName(m.ModuleId, st);
                    if (!taken.Add(skin)) continue;
                    options.Add(new PartParitySkinOption
                    {
                        Module = B9Module, ModuleId = m.ModuleId, ModuleIndex = m.Index,
                        Value = st, Skin = skin, Ordinal = ordinal++,
                    });
                }
            }
            return options;
        }

        /// <summary>The sizes the <c>skins=scaled</c> cases take: one part drawn smaller and one drawn
        /// larger than its prefab.</summary>
        internal static readonly float[] ScaleFactors = { 0.5f, 2f };

        internal const string ScaleSkinLabel = "scale";

        /// <summary>A size factor as the skin proof compares it: three decimals, so a measured
        /// transform ratio and the authored number read the same.</summary>
        internal static string FormatScale(float factor) => factor.ToString("0.###", CultureInfo.InvariantCulture);

        /// <summary>
        /// The scaled cases of a part whose config carries the resize module, every other module at
        /// its base, ordinals from <paramref name="firstOrdinal"/>. Only <c>skins=scaled</c> selects
        /// them: a resize mod patches nearly every part, so <c>skins=all</c> would triple.
        /// </summary>
        internal static List<PartParitySkinOption> EnumerateScaleOptions(ConfigNode partConfig, int firstOrdinal)
        {
            var options = new List<PartParitySkinOption>();
            if (GhostPartScale.FindModule(partConfig, GhostPartScaleFields.ModuleName) == null)
                return options;
            for (int i = 0; i < ScaleFactors.Length; i++)
            {
                string value = FormatScale(ScaleFactors[i]);
                options.Add(new PartParitySkinOption
                {
                    Module = GhostPartScaleFields.ModuleName, Value = value, ScaleFactor = ScaleFactors[i],
                    Skin = ScaleSkinLabel + B9SkinSeparator + value, Ordinal = firstOrdinal + i,
                });
            }
            return options;
        }

        /// <summary>
        /// The state, FX or motion cases of a <c>skins=scaled</c>, <c>skins=shaped</c> or
        /// <c>skins=painted</c> run: each base-skin key once per size, shape or paint of its part (<paramref name="entryOf"/>), a part that
        /// has none left out. A fairing
        /// configuration (<c>fgv</c>) authors its own vessel and is left out too.
        /// </summary>
        internal static List<PartParityCaseKey> AtSelectedSkins(
            IEnumerable<PartParityCaseKey> baseKeys, Func<string, PartParityPartEntry> entryOf, PartParitySkinSelection skins)
        {
            var keys = new List<PartParityCaseKey>();
            foreach (PartParityCaseKey k in baseKeys)
            {
                List<PartParitySkinOption> options = entryOf(k.Part)?.SkinOptions;
                if (options == null || k.StateOption?.Fgv != null) continue;
                foreach (PartParitySkinOption o in options)
                    if (Selected(k.WithSkin(o), skins)) keys.Add(k.WithSkin(o));
            }
            return keys;
        }

        /// <summary>Whether a case key passes the <c>skins=</c> selection, which chooses among a part's
        /// skins (state, FX and motion keys are at the base skin except in a <c>scaled</c>,
        /// <c>shaped</c> or <c>painted</c> run, <see cref="AtSelectedSkins"/>).</summary>
        internal static bool Selected(PartParityCaseKey key, PartParitySkinSelection skins)
        {
            bool scale = key.SkinOption != null && key.SkinOption.IsScale;
            switch (skins)
            {
                case PartParitySkinSelection.All: return !scale && key.SkinOption?.Shape == null && key.SkinOption?.Paint == null;
                case PartParitySkinSelection.Painted: return key.SkinOption?.Paint != null;
                case PartParitySkinSelection.Shaped: return key.SkinOption?.Shape != null;
                case PartParitySkinSelection.Scaled: return scale;
                default: return key.SkinOrdinal == 0;
            }
        }

        /// <summary>The <c>skins=</c> token of a selection.</summary>
        internal static string SelectionToken(PartParitySkinSelection skins)
            => skins == PartParitySkinSelection.All ? "all"
                : skins == PartParitySkinSelection.Scaled ? "scaled"
                : skins == PartParitySkinSelection.Shaped ? "shaped"
                : skins == PartParitySkinSelection.Painted ? "painted" : "default";

        /// <summary>Every case key of one part: the base (default-skin) key, then one per skin option.</summary>
        internal static List<PartParityCaseKey> CaseKeys(PartParityPartEntry e)
        {
            var keys = new List<PartParityCaseKey> { PartParityCaseRules.DefaultCaseKey(e) };
            if (e?.SkinOptions == null) return keys;
            foreach (PartParitySkinOption o in e.SkinOptions)
            {
                keys.Add(new PartParityCaseKey
                {
                    Part = e.Name, Source = e.Source, Skin = o.Skin, SkinOrdinal = o.Ordinal, SkinOption = o,
                });
            }
            return keys;
        }

        /// <summary>Counts keys by skin kind (base, variant, B9, scaled).</summary>
        internal static PartParitySkinCounts Count(IEnumerable<PartParityCaseKey> keys)
        {
            var c = new PartParitySkinCounts();
            if (keys == null) return c;
            foreach (PartParityCaseKey k in keys)
            {
                if (k == null) continue;
                if (k.SkinOption == null) c.Base++;
                else if (k.SkinOption.Module == B9Module) c.B9++;
                else if (k.SkinOption.IsScale) c.Scaled++;
                else if (k.SkinOption.Shape != null) c.Shaped++;
                else if (k.SkinOption.Paint != null) c.Painted++;
                else c.Variant++;
            }
            return c;
        }

        /// <summary>The step-start line of skin case counts: the install's cases by kind, then
        /// the cases the step's selection planned by kind.</summary>
        internal static string FormatCounts(string skins, PartParitySkinCounts all, PartParitySkinCounts planned)
        {
            all = all ?? new PartParitySkinCounts();
            planned = planned ?? new PartParitySkinCounts();
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "skin cases: skins=" + (skins ?? "default")
                + " install=" + all.Total.ToString(ic) + " (base=" + all.Base.ToString(ic)
                + " variant=" + all.Variant.ToString(ic) + " b9=" + all.B9.ToString(ic) + ScaledCount(all) + ")"
                + " planned=" + planned.Total.ToString(ic) + " (base=" + planned.Base.ToString(ic)
                + " variant=" + planned.Variant.ToString(ic) + " b9=" + planned.B9.ToString(ic) + ScaledCount(planned) + ")";
        }

        // Named only on an install whose parts can be resized, shaped or painted.
        private static string ScaledCount(PartParitySkinCounts c)
            => (c.Scaled > 0 ? " scaled=" + c.Scaled.ToString(CultureInfo.InvariantCulture) : string.Empty)
                + (c.Shaped > 0 ? " shaped=" + c.Shaped.ToString(CultureInfo.InvariantCulture) : string.Empty)
                + (c.Painted > 0 ? " painted=" + c.Painted.ToString(CultureInfo.InvariantCulture) : string.Empty);

        /// <summary>The variant the real side is authored with: the option's own VARIANT, else
        /// the one a painted option names, else the part's base variant (a B9 case, and a case of a
        /// further variant module, leave the first variant module at its base).</summary>
        internal static string RealVariant(PartParitySkinOption option, string baseVariant)
            => option != null && option.Module == VariantsModule && option.ModuleIndex < 1 ? option.Value : option?.PaintedVariant ?? baseVariant;

        // ----- authoring -----

        /// <summary>Writes a variant of a part's second or later <c>ModulePartVariants</c> into that
        /// module's MODULE node, where stock saves it. False (nothing written) for any other option.</summary>
        internal static bool AuthorFurtherVariant(ConfigNode partNode, PartParitySkinOption option)
        {
            if (option == null || option.Module != VariantsModule || option.ModuleIndex < 1) return false;
            List<ConfigNode> nodes = ModuleNodes(partNode, VariantsModule);
            if (option.ModuleIndex >= nodes.Count) return false;
            nodes[option.ModuleIndex].SetValue("selectedVariant", option.Value, true);
            return true;
        }

        /// <summary>
        /// Writes a B9 option into an authored PART node (the MODULE nodes in prefab order,
        /// <c>GhostCoOrbitalRig.AuthorPartNode</c>): the option's <c>moduleID</c> and
        /// <see cref="B9SubtypeKey"/> into the <see cref="PartParitySkinOption.ModuleIndex"/>-th
        /// <c>ModuleB9PartSwitch</c> MODULE node. False (nothing written) for a variant option
        /// or when the node has no such MODULE.
        /// </summary>
        internal static bool AuthorB9Subtype(ConfigNode partNode, PartParitySkinOption option)
        {
            if (partNode == null || option == null || option.Module != B9Module || option.ModuleIndex < 0) return false;
            List<ConfigNode> nodes = ModuleNodes(partNode, B9Module);
            if (option.ModuleIndex >= nodes.Count) return false;
            ConfigNode mn = nodes[option.ModuleIndex];
            if (!string.IsNullOrEmpty(option.ModuleId)) mn.SetValue(B9ModuleIdKey, option.ModuleId, true);
            mn.SetValue(B9SubtypeKey, option.Value, true);
            return true;
        }

        /// <summary>
        /// Writes a scale option into the authored PART node's resize MODULE node through
        /// <see cref="GhostPartScaleFields.TryAuthor"/>. False for any other option, when the node has no
        /// such MODULE, or when the mod's own default size is needed and not known.
        /// </summary>
        internal static bool AuthorScale(ConfigNode partNode, PartParitySkinOption option,
            GhostPartScaleFork installed, double defaultSize)
        {
            if (option == null || !option.IsScale) return false;
            ConfigNode module = GhostPartScale.FindModule(partNode, GhostPartScaleFields.ModuleName);
            return module != null && GhostPartScaleFields.TryAuthor(module, installed, defaultSize, option.ScaleFactor);
        }

        // ----- skin proof -----

        /// <summary>
        /// The skin proof's identity and request before anything is read back: an option names
        /// its module, module id and value; a base case of a variant part names
        /// <c>ModulePartVariants</c> and its base variant (authored, as P2 did); a base case of a
        /// B9-only part names its first B9 module with no request (the base case authors no
        /// subtype); any other part names nothing.
        /// </summary>
        internal static PartParitySkinProof NewProof(PartParitySkinOption option, string realVariant, IList<PartParityB9Module> b9Modules)
        {
            if (option != null)
                return new PartParitySkinProof
                {
                    Module = option.Module, ModuleId = option.ModuleId, ModuleIndex = option.ModuleIndex, Requested = option.Value,
                    Paint = option.Paint, VariantModule = option.Module == VariantsModule ? Math.Max(0, option.ModuleIndex) : 0,
                };
            if (realVariant != null)
                return new PartParitySkinProof { Module = VariantsModule, Requested = realVariant };
            if (b9Modules != null && b9Modules.Count > 0)
                return new PartParitySkinProof { Module = B9Module, ModuleId = b9Modules[0].ModuleId, ModuleIndex = b9Modules[0].Index };
            return new PartParitySkinProof();
        }

        /// <summary>The proof a case that never ran can state (a crash record): a skin option's
        /// module, module id and value; else the key's skin as the request, as P2 wrote it.</summary>
        internal static PartParitySkinProof RequestOnlyProof(PartParityCaseKey key)
        {
            PartParitySkinOption o = key?.SkinOption;
            if (o != null) return new PartParitySkinProof { Module = o.Module, ModuleId = o.ModuleId, Requested = o.Value };
            return new PartParitySkinProof { Requested = key?.Skin };
        }

        /// <summary>
        /// The skin the snapshot (<c>TryBackupSnapshot</c>'s PART node) carries for the proof's
        /// module: the part's <c>moduleVariantName</c> for a variant, or on a part with several
        /// variant modules the module's own <c>selectedVariant</c> (absent at index 0); the
        /// <see cref="B9SubtypeKey"/> of the proof's B9 MODULE node (<see cref="B9ModuleAt"/>); the
        /// size factor the ghost builder reads for
        /// a resize module. Null when absent.
        /// </summary>
        internal static string SnapshotSkin(ConfigNode snapshotPart, PartParitySkinProof proof)
        {
            if (snapshotPart == null || proof == null || proof.Module == null) return null;
            if (proof.Module == GhostPartScaleFields.ModuleName)
                return FormatScale(GhostPartScale.ResolveFactor(snapshotPart));
            if (ProceduralPartShape.KindOfModule(proof.Module) != ProceduralPartKind.None)
                return PartParityShapeRules.ReadBack(proof.Module, proof.Requested,
                    (module, key) => GhostPartScale.FindModule(snapshotPart, module)?.GetValue(key));
            if (PartParityPaintRules.Paints(proof.Module))
                return PartParityPaintRules.ReadBack(proof.Paint, (module, occurrence, key) =>
                    ProceduralPartShape.SavedModule(snapshotPart, module, occurrence)?.GetValue(key));
            if (proof.Module == VariantsModule)
            {
                List<ConfigNode> modules = ModuleNodes(snapshotPart, VariantsModule);
                return modules.Count < 2 ? snapshotPart.GetValue("moduleVariantName")
                    : proof.VariantModule < modules.Count ? modules[proof.VariantModule].GetValue("selectedVariant") : null;
            }
            if (proof.Module != B9Module) return null;
            List<ConfigNode> nodes = ModuleNodes(snapshotPart, B9Module);
            int at = B9ModuleAt(nodes.ConvertAll(n => n.GetValue(B9ModuleIdKey)), proof);
            return at >= 0 ? nodes[at].GetValue(B9SubtypeKey) : null;
        }

        /// <summary>
        /// Which of a part's B9 modules (their ids, in order) the proof reads: the one at its index
        /// when that carries the proof's <c>moduleID</c>, since two modules can share an id; else the
        /// first with the id, the first of all for a proof that names none; -1 for none.
        /// </summary>
        internal static int B9ModuleAt(IList<string> moduleIds, PartParitySkinProof proof)
        {
            if (moduleIds == null || proof == null || moduleIds.Count == 0) return -1;
            bool any = string.IsNullOrEmpty(proof.ModuleId);
            int at = proof.ModuleIndex;
            if (at >= 0 && at < moduleIds.Count && (any || moduleIds[at] == proof.ModuleId)) return at;
            return any ? 0 : moduleIds.IndexOf(proof.ModuleId);
        }

        /// <summary>The ghost skin of the proof's module from what the builder recorded: the
        /// variant it resolved, or the subtype it applied to the proof's B9 module
        /// (<see cref="B9ModuleAt"/>). Null for a
        /// part it recorded nothing for, and for a B9 subtype that also carries rules the builder
        /// does not model (texture, material, module data), so such a case keeps
        /// <c>skin-not-modelled:b9</c>. For a resize module, the size factor the builder applied
        /// (a part it recorded nothing for has the prefab size).</summary>
        internal static string GhostSkin(PartParitySkinProof proof, GhostAppliedSkin applied)
        {
            if (proof != null && proof.Module == GhostPartScaleFields.ModuleName)
                return FormatScale(applied != null ? applied.partScale : 1f);
            if (proof == null || applied == null) return null;
            if (ProceduralPartShape.KindOfModule(proof.Module) != ProceduralPartKind.None)
                return applied.proceduralShape ? proof.Requested : null;
            if (PartParityPaintRules.Paints(proof.Module))
                return PartParityPaintRules.GhostReads(proof.Paint, applied.paint);
            if (proof.Module == VariantsModule)
                return proof.VariantModule < 1 ? applied.variantName
                    : applied.variantNames != null && proof.VariantModule < applied.variantNames.Count
                        ? applied.variantNames[proof.VariantModule] : null;
            if (proof.Module != B9Module || applied.b9Subtypes == null || applied.b9Subtypes.Count == 0)
                return null;
            int at = B9ModuleAt(applied.b9Subtypes.ConvertAll(b => b?.moduleId), proof);
            GhostAppliedB9Subtype match = at >= 0 ? applied.b9Subtypes[at] : null;
            return match != null && match.modelled ? match.subtype : null;
        }

        /// <summary>The ghost-defect flags of a proof whose case built a ghost:
        /// <c>skin-not-modelled:b9</c> for a B9 module whose ghost skin is null (nothing recorded,
        /// or a subtype the builder models only in part);
        /// otherwise <c>skin-mismatch</c> when the real skin is not the ghost's (variant names
        /// compare case-insensitively, the way the builder matches a VARIANT node). Empty for a
        /// proof that names no module.</summary>
        internal static List<string> GhostFlags(PartParitySkinProof proof)
        {
            var flags = new List<string>();
            if (proof == null || proof.Module == null) return flags;
            if (proof.Module == B9Module && proof.Ghost == null)
            {
                flags.Add(FlagSkinNotModelledPrefix + ModelledTokenB9);
                return flags;
            }
            if (!SkinNamesMatch(proof.Real, proof.Ghost)) flags.Add(FlagSkinMismatch);
            return flags;
        }

        /// <summary>The setup check: a requested skin the live module does not show (exact).</summary>
        internal static bool SkinNotApplied(PartParitySkinProof proof)
            => proof != null && proof.Requested != null && !string.Equals(proof.Real, proof.Requested, StringComparison.Ordinal);

        internal static bool SkinNamesMatch(string a, string b)
            => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        // ----- live reads by reflection (plain objects, so xUnit drives them) -----

        /// <summary>
        /// A B9 module's current subtype by reflection: <see cref="B9SubtypeNameMember"/> (field
        /// or property, case ignored), else <see cref="B9SubtypeObjectMember"/>'s
        /// <see cref="B9SubtypeObjectNameMember"/>. <paramref name="member"/> names what was
        /// read (<c>property CurrentSubtypeName</c>, <c>property CurrentSubtype.Name</c>, ...),
        /// or <c>none</c>; a getter that throws reads null and names the exception.
        /// </summary>
        internal static string ReadB9Subtype(object module, out string member)
        {
            member = "none";
            if (module == null) return null;
            if (TryReadMember(module, B9SubtypeNameMember, out object v, out string m1))
            {
                member = m1;
                return v as string;
            }
            if (TryReadMember(module, B9SubtypeObjectMember, out object subtype, out string m2))
            {
                member = m2;
                if (subtype == null) return null;
                if (TryReadMember(subtype, B9SubtypeObjectNameMember, out object name, out string m3))
                {
                    member = m2 + "." + m3.Substring(m3.IndexOf(' ') + 1);
                    return name as string;
                }
                return null;
            }
            return null;
        }

        /// <summary>A string field or property of <paramref name="target"/> by name, case
        /// ignored (B9's <c>CustomPartModule.moduleID</c>); null when absent or not a string.</summary>
        internal static string ReadStringMember(object target, string name)
            => TryReadMember(target, name, out object v, out string _) ? v as string : null;

        private const BindingFlags MemberFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.IgnoreCase;

        private static bool TryReadMember(object target, string name, out object value, out string member)
        {
            value = null;
            member = null;
            if (target == null || string.IsNullOrEmpty(name)) return false;
            for (Type t = target.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo f = FindField(t, name);
                if (f != null)
                {
                    member = "field " + f.Name;
                    value = SafeGet(() => f.GetValue(target), ref member);
                    return true;
                }
                PropertyInfo p = FindProperty(t, name);
                if (p != null && p.GetIndexParameters().Length == 0 && p.CanRead)
                {
                    member = "property " + p.Name;
                    value = SafeGet(() => p.GetValue(target, null), ref member);
                    return true;
                }
            }
            return false;
        }

        private static FieldInfo FindField(Type t, string name)
        {
            foreach (FieldInfo f in t.GetFields(MemberFlags | BindingFlags.DeclaredOnly))
                if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) return f;
            return null;
        }

        private static PropertyInfo FindProperty(Type t, string name)
        {
            foreach (PropertyInfo p in t.GetProperties(MemberFlags | BindingFlags.DeclaredOnly))
                if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p;
            return null;
        }

        private static object SafeGet(Func<object> get, ref string member)
        {
            try { return get(); }
            catch (Exception ex)
            {
                Exception inner = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                member += " (threw " + inner.GetType().Name + ")";
                return null;
            }
        }

        private static void AddUniqueIgnoreCase(List<string> list, string v)
        {
            if (string.IsNullOrEmpty(v)) return;
            string t = v.Trim();
            if (t.Length == 0) return;
            foreach (string s in list)
                if (string.Equals(s, t, StringComparison.OrdinalIgnoreCase)) return;
            list.Add(t);
        }

        private static void AddUniqueOrdinal(List<string> list, string v)
        {
            if (string.IsNullOrEmpty(v)) return;
            string t = v.Trim();
            if (t.Length > 0 && !list.Contains(t)) list.Add(t);
        }
    }
}
