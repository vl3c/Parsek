using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Parsek
{
    /// <summary>One <c>TRANSFORM</c> node of a B9PartSwitch SUBTYPE: the transforms it matches by
    /// name and the offsets it applies to each of them. A null offset is absent from the node.</summary>
    internal sealed class B9TransformModifier
    {
        internal B9NameMatcher Name;
        internal Vector3? PositionOffset;
        internal Vector3? RotationOffsetEuler;
        internal Vector3? ScaleOffset;

        /// <summary>A copy with the rotation dropped (an earlier module holds the rotation lock).</summary>
        internal B9TransformModifier WithoutRotation()
            => new B9TransformModifier { Name = Name, PositionOffset = PositionOffset, ScaleOffset = ScaleOffset };
    }

    /// <summary>One material change of a SUBTYPE: a texture (a <c>TEXTURE</c> node, on its own or
    /// inside a <c>MATERIAL</c>), or a <c>FLOAT</c> or a <c>COLOR</c> of a <c>MATERIAL</c>, on the
    /// renderers its transform names pick.</summary>
    internal sealed class B9MaterialRule
    {
        /// <summary>The renderers on a matched transform (<c>transform</c>).</summary>
        internal List<B9NameMatcher> Transforms;
        /// <summary>The renderers on and below a matched transform (<c>baseTransform</c>).</summary>
        internal List<B9NameMatcher> BaseTransforms;
        internal string ShaderProperty;
        /// <summary>The new texture's url; null for a float and a colour.</summary>
        internal string TexturePath;
        internal bool IsNormalMap;
        /// <summary>When set, only a texture of this name (its last path part) is replaced.</summary>
        internal string CurrentTexture;
        internal float Value;
        /// <summary>The new colour; null for a float and a texture.</summary>
        internal Color? Color;

        /// <summary>Pure: whether a renderer is picked. <paramref name="path"/> is its transform's name,
        /// then its parents' up to, and without, the part's model root. No name at all picks every one.</summary>
        internal bool Picks(IList<string> path)
        {
            if (Transforms.Count == 0 && BaseTransforms.Count == 0) return true;
            for (int i = 0; i < path.Count; i++)
            {
                if (i == 0 && Any(Transforms, path[i])) return true;
                if (Any(BaseTransforms, path[i])) return true;
            }
            return false;
        }

        /// <summary>Pure: B9's <c>currentTexture</c> filter over the texture's full name.</summary>
        internal bool ReplacesTexture(string textureName)
            => string.IsNullOrEmpty(CurrentTexture) || (textureName != null && string.Equals(
                textureName.Substring(textureName.LastIndexOf('/') + 1), CurrentTexture, StringComparison.Ordinal));

        private static bool Any(List<B9NameMatcher> matchers, string name)
        {
            for (int i = 0; i < matchers.Count; i++)
                if (matchers[i].Match(name)) return true;
            return false;
        }
    }

    /// <summary>One <c>MODULE</c> node of a SUBTYPE: the part module it names and what it does to it.</summary>
    internal sealed class B9ModuleRule
    {
        internal ConfigNode Identifier;
        /// <summary>The values loaded over the module's own; null for none.</summary>
        internal ConfigNode Data;
        /// <summary>False when the shown subtype switches the module off (<c>moduleActive</c>).</summary>
        internal bool Active = true;

        /// <summary>Pure: whether the rule is about this module, by its name and every other value of the
        /// IDENTIFIER. <paramref name="read"/> gives the module's own config value of a field.</summary>
        internal bool Matches(string moduleName, Func<string, string> read)
        {
            B9NameMatcher name = B9NameMatcher.Parse(Identifier.GetValue("name")?.Trim());
            if (name == null || !name.Match(moduleName)) return false;
            foreach (ConfigNode.Value value in Identifier.values)
                if (value.name != "name"
                    && !string.Equals(value.value?.Trim(), read(value.name)?.Trim(), StringComparison.Ordinal)) return false;
            return true;
        }
    }

    /// <summary>
    /// The subtype one <c>ModuleB9PartSwitch</c> module of a part shows, and what the ghost
    /// takes from it: its <c>TRANSFORM</c> offsets and the <c>transform</c> enable lists of
    /// every subtype of the module.
    /// </summary>
    internal sealed class B9ModuleSelection
    {
        /// <summary>The module's <c>moduleID</c>; null for a lone unnamed module.</summary>
        internal string ModuleId;
        /// <summary>The module's position among the part's B9 modules (config order).</summary>
        internal int Index;
        /// <summary>The subtype the module shows; null when the module has no SUBTYPE.</summary>
        internal string Subtype;
        /// <summary><c>snapshot</c> (the snapshot's <c>currentSubtype</c>), <c>default</c> (no
        /// readable snapshot value: B9's own default choice) or <c>snapshot-unknown</c> (the
        /// snapshot names a subtype the config does not have; the default is shown).</summary>
        internal string ResolutionPath;
        /// <summary>False when the shown subtype also carries rules the ghost does not model
        /// (a <c>MODULE</c> that changes a look, a <c>COLOR</c> the ghost cannot read).</summary>
        internal bool Modelled;
        internal readonly List<B9MaterialRule> MaterialRules = new List<B9MaterialRule>();
        internal readonly List<B9ModuleRule> ModuleRules = new List<B9ModuleRule>();
        internal readonly List<B9TransformModifier> TransformModifiers = new List<B9TransformModifier>();
        /// <summary>The <c>transform</c> names the shown subtype enables.</summary>
        internal readonly List<B9NameMatcher> CurrentTransforms = new List<B9NameMatcher>();
        /// <summary>The <c>transform</c> names every other subtype of the module enables.</summary>
        internal readonly List<B9NameMatcher> OtherTransforms = new List<B9NameMatcher>();
        /// <summary>The TRANSFORM names any subtype of the module rotates (B9's rotation aspect
        /// lock is held by the module, whichever subtype is shown).</summary>
        internal readonly List<B9NameMatcher> RotationLocks = new List<B9NameMatcher>();
    }

    /// <summary>
    /// B9PartSwitch's transform-name matcher (decompiled <c>StringMatcher.Parse</c>,
    /// B9PartSwitch 2.21.0.4): <c>/regex/</c> is an unanchored regex, a leading <c>\/</c> escapes
    /// a literal slash, a name with <c>*</c> or <c>?</c> is an anchored wildcard, anything else
    /// matches exactly.
    /// </summary>
    internal sealed class B9NameMatcher
    {
        private readonly string exact;
        private readonly Regex regex;

        internal string Source { get; }

        private B9NameMatcher(string source, string exact, Regex regex)
        {
            Source = source;
            this.exact = exact;
            this.regex = regex;
        }

        internal static B9NameMatcher Parse(string str)
        {
            if (str == null) return null;
            try
            {
                if (str.Length > 2 && str[0] == '/' && str[str.Length - 1] == '/')
                    return new B9NameMatcher(str, null, new Regex(str.Substring(1, str.Length - 2)));
                string s = str;
                if (s.Length > 2 && s[0] == '\\' && s[1] == '/')
                    s = s.Substring(1);
                if (s.IndexOf('*') != -1 || s.IndexOf('?') != -1)
                {
                    string pattern = Regex.Escape(s).Replace("\\*", ".*").Replace("\\?", ".");
                    return new B9NameMatcher(str, null, new Regex("^" + pattern + "$"));
                }
                return new B9NameMatcher(str, s, null);
            }
            catch (ArgumentException)
            {
                // B9 itself fails to load such a subtype; the ghost matches nothing for it.
                return null;
            }
        }

        internal bool Match(string name)
        {
            if (name == null) return false;
            return regex != null ? regex.IsMatch(name) : string.Equals(exact, name, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Pure rules for drawing a B9PartSwitch part's ghost the way the live part looks
    /// (decompiled B9PartSwitch 2.21.0.4). B9 leaves the part prefab untouched (its
    /// <c>OnLoadPrefab</c> only validates; subtypes are applied in <c>OnStart</c>), so the ghost,
    /// which clones the prefab, starts from the unswitched model and applies the shown subtype of
    /// every module on top:
    /// <list type="bullet">
    /// <item>each <c>TRANSFORM</c> of the shown subtype, on every transform below the part's
    /// <c>model</c> root (the root itself excluded) whose name it matches: <c>positionOffset</c>
    /// is added to <c>localPosition</c>, <c>rotationOffset</c> (Euler degrees) is multiplied into
    /// <c>localRotation</c>, <c>scaleOffset</c> multiplies <c>localScale</c> per axis (one number
    /// means all three axes);</item>
    /// <item>the <c>transform</c> enable lists: a transform is shown when, for every B9 module of
    /// the part, the shown subtype lists it or no other subtype of that module does
    /// (<c>ModuleB9PartSwitch.TransformShouldBeEnabled</c>, ANDed over modules by
    /// <c>PartExtensions.UpdateTransformEnabled</c>).</item>
    /// </list>
    /// The shown subtype is the snapshot's <c>currentSubtype</c> (the persisted key) when it names
    /// a SUBTYPE of the module; otherwise the first subtype with the highest
    /// <c>defaultSubtypePriority</c>, B9's default for a module without tanks. A snapshot node is
    /// matched to a config module by <c>moduleID</c> (B9's <c>CustomPartModule</c> routing; modules
    /// that share one id, as on Bluedog's docking node adapter, are matched in their order), and a
    /// module without one takes the snapshot's B9 node at its own position. The shown subtype's
    /// textures and material floats go on the first material of the renderers they pick
    /// (<c>TextureSwitchInfo</c>, <c>MaterialModifierInfo</c>). A <c>MODULE</c> rule is given to the
    /// builders of the modules in <see cref="ModelledModules"/>; one on any other module that could
    /// change a look, and a colour B9 itself refuses, is not modelled: such a subtype is reported unmodelled.
    /// </summary>
    internal static class GhostB9Subtypes
    {
        internal const string ModuleName = "ModuleB9PartSwitch";
        internal const string DisableModuleName = "ModuleB9DisableTransform";
        internal const string SubtypeNodeName = "SUBTYPE";
        internal const string SubtypeKey = "currentSubtype";
        internal const string ModuleIdKey = "moduleID";
        internal const string PathSnapshot = "snapshot";
        internal const string PathDefault = "default";
        internal const string PathSnapshotUnknown = "snapshot-unknown";

        private static readonly char[] ScaleSplit = { ',', '\t', ' ' };

        /// <summary>Modules whose ghost builders read the shown subtype's MODULE rules.</summary>
        internal static readonly string[] ModelledModules =
        {
            ModPartModuleTable.AdjustableFairingModuleName, ModPartModuleTable.DeployableEngineModuleName,
            WaterfallLightFxPlan.ModuleName, GhostDecalPlan.DecalModuleName, GhostDecalPlan.FlagModuleName,
            GhostDecalPlan.TextModuleName, GhostTilePlan.ShieldModuleName, GhostTilePlan.FinishModuleName,
        };

        internal const string EngineFxModuleName = "ModuleEnginesFX";
        internal const string RunningEffectKey = "runningEffectName";
        internal const string PowerEffectKey = "powerEffectName";
        internal const string SpoolEffectKey = "spoolEffectName";
        internal const string DirectThrottleEffectKey = "directThrottleEffectName";

        /// <summary>Modules a MODULE rule changes no look of, unless it names an effect or a transform.
        /// The effect groups an engine plays are read (<c>GhostEngineEffectNames</c>).</summary>
        internal static readonly string[] LooklessModules =
        {
            "ModuleEngines", EngineFxModuleName, "ModuleRCSFX", "ModuleGimbal", "ModuleResourceConverter",
            "ModuleScienceExperiment", "ModuleResourceScanner", "ModuleEngineIgnitor", "ModuleDecouple", "ModuleCargoBay",
            "ModuleReactionWheel", "ModuleResourceIntake", "ModuleCommand", "ModuleGenerator", "ModuleCrossFeed", "ModuleToggleCrossfeed",
            // A subtype sets the index of its size or planet; the limits the ghost reads are in the craft.
            ModPartModuleTable.KerBalloonModuleName,
        };

        /// <summary>The shown subtype of every B9 module of the part config, in config order.
        /// Empty when the config has no B9 module.</summary>
        internal static List<B9ModuleSelection> Resolve(ConfigNode partConfig, ConfigNode snapshotPart)
        {
            var result = new List<B9ModuleSelection>();
            List<ConfigNode> configModules = ModuleNodes(partConfig);
            if (configModules.Count == 0) return result;
            List<ConfigNode> snapModules = ModuleNodes(snapshotPart);

            for (int i = 0; i < configModules.Count; i++)
            {
                ConfigNode module = configModules[i];
                string id = Trimmed(module.GetValue(ModuleIdKey));
                var sel = new B9ModuleSelection { ModuleId = id, Index = i };
                ConfigNode[] subtypes = module.GetNodes(SubtypeNodeName);
                if (subtypes.Length == 0)
                {
                    result.Add(sel);
                    continue;
                }

                ConfigNode snapNode = FindSnapshotNode(snapModules, id, i, result.FindAll(r => r.ModuleId == id).Count);
                string requested = Trimmed(snapNode != null ? snapNode.GetValue(SubtypeKey) : null);
                int shown = requested != null ? IndexOfSubtype(subtypes, requested) : -1;
                if (shown >= 0)
                    sel.ResolutionPath = PathSnapshot;
                else
                {
                    shown = DefaultSubtypeIndex(subtypes);
                    sel.ResolutionPath = requested != null ? PathSnapshotUnknown : PathDefault;
                }

                ConfigNode current = subtypes[shown];
                sel.Subtype = Trimmed(current.GetValue("name"));
                sel.Modelled = !HasUnmodelledRules(current);
                foreach (ConfigNode t in current.GetNodes("TRANSFORM"))
                {
                    B9TransformModifier mod = ParseTransformModifier(t);
                    if (mod != null) sel.TransformModifiers.Add(mod);
                }
                AddMaterialRules(current, sel.MaterialRules);
                foreach (ConfigNode m in current.GetNodes("MODULE"))
                    if (m.HasNode("IDENTIFIER"))
                        sel.ModuleRules.Add(new B9ModuleRule
                        {
                            Identifier = m.GetNode("IDENTIFIER"), Data = m.GetNode("DATA"),
                            Active = !string.Equals(
                                Trimmed(m.GetValue("moduleActive")), "false", StringComparison.OrdinalIgnoreCase),
                        });
                for (int s = 0; s < subtypes.Length; s++)
                {
                    foreach (ConfigNode t in subtypes[s].GetNodes("TRANSFORM"))
                    {
                        B9TransformModifier mod = ParseTransformModifier(t);
                        if (mod != null && mod.RotationOffsetEuler.HasValue) sel.RotationLocks.Add(mod.Name);
                    }
                    List<B9NameMatcher> into = s == shown ? sel.CurrentTransforms : sel.OtherTransforms;
                    foreach (string name in subtypes[s].GetValues("transform"))
                    {
                        B9NameMatcher m = B9NameMatcher.Parse(Trimmed(name));
                        if (m != null) into.Add(m);
                    }
                }
                result.Add(sel);
            }
            return result;
        }

        /// <summary>The shown subtypes' rules for one module of the part, in B9's order.
        /// <paramref name="read"/> gives the module's own config value of a field.</summary>
        internal static List<B9ModuleRule> ModuleRulesFor(
            List<B9ModuleSelection> modules, string moduleName, Func<string, string> read)
        {
            var rules = new List<B9ModuleRule>();
            for (int i = 0; modules != null && i < modules.Count; i++)
                rules.AddRange(modules[i].ModuleRules.FindAll(r => r.Matches(moduleName, read)));
            return rules;
        }

        /// <summary>The transforms, out of <paramref name="candidateNames"/> (the names below the
        /// part's model root), that the shown subtypes hide.</summary>
        internal static HashSet<string> HiddenTransformNames(
            List<B9ModuleSelection> modules, IEnumerable<string> candidateNames)
        {
            var hidden = new HashSet<string>(StringComparer.Ordinal);
            if (modules == null || modules.Count == 0 || candidateNames == null) return hidden;
            foreach (string name in candidateNames)
            {
                if (name == null || hidden.Contains(name)) continue;
                if (!IsTransformShown(modules, name)) hidden.Add(name);
            }
            return hidden;
        }

        /// <summary>The transforms the part's <c>ModuleB9DisableTransform</c> modules switch off for
        /// good. B9 does it when the prefab loads, so a shown subtype that lists the name switches it
        /// back on.</summary>
        internal static HashSet<string> DisabledTransformNames(ConfigNode partConfig, List<B9ModuleSelection> modules)
        {
            var disabled = new HashSet<string>(StringComparer.Ordinal);
            foreach (ConfigNode module in ModuleNodes(partConfig, DisableModuleName))
            {
                foreach (string value in module.GetValues("transform"))
                {
                    string name = Trimmed(value);
                    bool shown = name == null;
                    for (int i = 0; !shown && modules != null && i < modules.Count; i++)
                        shown = AnyMatch(modules[i].CurrentTransforms, name);
                    if (!shown) disabled.Add(name);
                }
            }
            return disabled;
        }

        /// <summary>B9's enable rule for one transform name, ANDed over modules.</summary>
        internal static bool IsTransformShown(List<B9ModuleSelection> modules, string name)
        {
            if (modules == null) return true;
            for (int i = 0; i < modules.Count; i++)
            {
                B9ModuleSelection m = modules[i];
                if (AnyMatch(m.CurrentTransforms, name)) continue;
                if (AnyMatch(m.OtherTransforms, name)) return false;
            }
            return true;
        }

        /// <summary>The offsets to apply to a transform named <paramref name="name"/>, in the order
        /// B9 applies them (module order, then TRANSFORM node order). Empty when none matches. A
        /// rotation is kept only for the first module that rotates the transform in any of its
        /// subtypes: B9's <c>TransformRotator</c> is an aspect lock, and a later module's rotator
        /// is refused (<c>PartSubtype.MaybeAddModifier</c>), so its modifier comes back without the
        /// rotation.</summary>
        internal static List<B9TransformModifier> ModifiersFor(List<B9ModuleSelection> modules, string name)
        {
            var list = new List<B9TransformModifier>();
            if (modules == null || name == null) return list;
            for (int i = 0; i < modules.Count; i++)
            {
                bool rotationLocked = false;
                for (int k = 0; k < i && !rotationLocked; k++)
                    rotationLocked = AnyMatch(modules[k].RotationLocks, name);
                foreach (B9TransformModifier mod in modules[i].TransformModifiers)
                    if (mod.Name != null && mod.Name.Match(name))
                        list.Add(rotationLocked && mod.RotationOffsetEuler.HasValue ? mod.WithoutRotation() : mod);
            }
            return list;
        }

        /// <summary><paramref name="scale"/> multiplied per axis by the scale offset; the input
        /// unchanged for a null offset.</summary>
        internal static Vector3 ApplyScale(Vector3 scale, Vector3? offset)
        {
            if (!offset.HasValue) return scale;
            Vector3 o = offset.Value;
            return new Vector3(scale.x * o.x, scale.y * o.y, scale.z * o.z);
        }

        /// <summary><paramref name="position"/> plus the position offset.</summary>
        internal static Vector3 ApplyPosition(Vector3 position, Vector3? offset)
        {
            if (!offset.HasValue) return position;
            Vector3 o = offset.Value;
            return new Vector3(position.x + o.x, position.y + o.y, position.z + o.z);
        }

        /// <summary>One <c>moduleID=subtype(path)</c> token per module for the build log.</summary>
        internal static string Describe(List<B9ModuleSelection> modules)
        {
            if (modules == null || modules.Count == 0) return "<none>";
            var parts = new List<string>(modules.Count);
            foreach (B9ModuleSelection m in modules)
                parts.Add((m.ModuleId ?? "b9") + "=" + (m.Subtype ?? "<none>") + "(" + (m.ResolutionPath ?? "none")
                    + (m.Modelled ? "" : ",unmodelled") + ")");
            return string.Join(" ", parts.ToArray());
        }

        internal static B9TransformModifier ParseTransformModifier(ConfigNode node)
        {
            if (node == null) return null;
            B9NameMatcher name = B9NameMatcher.Parse(Trimmed(node.GetValue("name")));
            if (name == null) return null;
            var mod = new B9TransformModifier
            {
                Name = name,
                PositionOffset = ParseVector(node.GetValue("positionOffset")),
                RotationOffsetEuler = ParseVector(node.GetValue("rotationOffset")),
                ScaleOffset = ParseScale(node.GetValue("scaleOffset")),
            };
            if (!mod.PositionOffset.HasValue && !mod.RotationOffsetEuler.HasValue && !mod.ScaleOffset.HasValue)
                return null;
            return mod;
        }

        /// <summary>B9's <c>ScaleParser</c>: one number for all three axes, or three numbers split
        /// on commas, tabs or spaces. Null when absent or unreadable.</summary>
        internal static Vector3? ParseScale(string value)
        {
            if (string.IsNullOrEmpty(value)) return null;
            string[] a = value.Split(ScaleSplit, StringSplitOptions.RemoveEmptyEntries);
            if (a.Length == 1 && TryFloat(a[0], out float v)) return new Vector3(v, v, v);
            if (a.Length == 3 && TryFloat(a[0], out float x) && TryFloat(a[1], out float y) && TryFloat(a[2], out float z))
                return new Vector3(x, y, z);
            return null;
        }

        /// <summary>A comma-separated three-component vector (<c>ConfigNode.ParseVector3</c>'s
        /// shape). Null when absent or unreadable.</summary>
        internal static Vector3? ParseVector(string value)
        {
            if (string.IsNullOrEmpty(value)) return null;
            string[] a = value.Split(',');
            if (a.Length == 3 && TryFloat(a[0], out float x) && TryFloat(a[1], out float y) && TryFloat(a[2], out float z))
                return new Vector3(x, y, z);
            return null;
        }

        private static bool TryFloat(string s, out float v)
            => float.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)
               && !float.IsNaN(v) && !float.IsInfinity(v);

        private static bool AnyMatch(List<B9NameMatcher> matchers, string name)
        {
            for (int i = 0; i < matchers.Count; i++)
                if (matchers[i].Match(name)) return true;
            return false;
        }

        private static bool HasUnmodelledRules(ConfigNode subtype)
        {
            foreach (ConfigNode m in subtype.GetNodes("MODULE"))
                if (!IsModelledModuleRule(m)) return true;
            foreach (ConfigNode m in subtype.GetNodes("MATERIAL"))
                foreach (ConfigNode c in m.GetNodes("COLOR"))
                    if (!TryParseColor(c.GetValue("color"), out _)) return true;
            return false;
        }

        private static bool IsModelledModuleRule(ConfigNode rule)
        {
            string name = Trimmed(rule.GetNode("IDENTIFIER")?.GetValue("name"));
            if (name == null) return false;
            if (Array.IndexOf(ModelledModules, name) >= 0) return true;
            if (Array.IndexOf(LooklessModules, name) < 0) return false;
            ConfigNode data = rule.GetNode("DATA");
            for (int i = 0; data != null && i < data.values.Count; i++)
                if (NamesALook(data.values[i].name)
                    && !(name == EngineFxModuleName && IsEngineEffectKey(data.values[i].name))) return false;
            return true;
        }

        private static bool IsEngineEffectKey(string field)
            => field == RunningEffectKey || field == PowerEffectKey || field == SpoolEffectKey
                || field == DirectThrottleEffectKey;

        private static bool NamesALook(string field)
            => field.IndexOf("effect", StringComparison.OrdinalIgnoreCase) >= 0
                || field.IndexOf("transform", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>
        /// The DATA node the shown subtypes load into one module of the part config
        /// (<see cref="ModuleRulesFor"/>; the last one wins, null for none).
        /// <paramref name="active"/> is false when a rule switches the module off.
        /// </summary>
        internal static ConfigNode FindModuleData(
            List<B9ModuleSelection> selections, ConfigNode module, out bool active)
        {
            active = true;
            ConfigNode data = null;
            foreach (B9ModuleRule rule in ModuleRulesFor(selections, Trimmed(module.GetValue("name")), module.GetValue))
            {
                if (!rule.Active) active = false;
                data = rule.Data ?? data;
            }
            return data;
        }

        /// <summary>The subtype's material changes in B9's order: its TEXTURE nodes, then each
        /// MATERIAL's FLOATs, COLORs and TEXTUREs. A node without what it must name is left out.</summary>
        private static void AddMaterialRules(ConfigNode subtype, List<B9MaterialRule> into)
        {
            foreach (ConfigNode t in subtype.GetNodes("TEXTURE")) AddTextureRule(t, t, into);
            foreach (ConfigNode m in subtype.GetNodes("MATERIAL"))
            {
                foreach (ConfigNode f in m.GetNodes("FLOAT"))
                {
                    string property = Trimmed(f.GetValue("shaderProperty"));
                    string value = f.GetValue("value");
                    if (property == null || value == null || !TryFloat(value, out float v)) continue;
                    into.Add(new B9MaterialRule
                    {
                        Transforms = Matchers(m, "transform"), BaseTransforms = Matchers(m, "baseTransform"),
                        ShaderProperty = property, Value = v,
                    });
                }
                foreach (ConfigNode c in m.GetNodes("COLOR"))
                    if (TryParseColor(c.GetValue("color"), out Color color))
                        into.Add(new B9MaterialRule
                        {
                            Transforms = Matchers(m, "transform"), BaseTransforms = Matchers(m, "baseTransform"),
                            ShaderProperty = Trimmed(c.GetValue("shaderProperty")) ?? "_Color", Color = color,
                        });
                foreach (ConfigNode t in m.GetNodes("TEXTURE")) AddTextureRule(t, m, into);
            }
        }

        /// <summary>
        /// Pure: a colour as B9 writes one (its <c>ColorParser</c>, source read): <c>#RGB</c>, <c>#RGBA</c>,
        /// <c>#RRGGBB</c>, <c>#RRGGBBAA</c>, or three or four numbers of 0 to 1 with commas or spaces
        /// between them, or a colour's name (<see cref="TryNamedColor"/>).
        /// </summary>
        internal static bool TryParseColor(string text, out Color color)
        {
            color = default;
            text = Trimmed(text);
            if (text == null) return false;
            var parts = new float[4];
            parts[3] = 1f;
            if (text[0] == '#')
            {
                int digits = text.Length - 1;
                bool one = digits == 3 || digits == 4;
                if (!one && digits != 6 && digits != 8) return false;
                int width = one ? 1 : 2;
                for (int i = 0; i < digits / width; i++)
                {
                    if (!int.TryParse(text.Substring(1 + i * width, width), NumberStyles.AllowHexSpecifier,
                        CultureInfo.InvariantCulture, out int value)) return false;
                    parts[i] = value / (one ? 15f : 255f);
                }
            }
            else if (TryNamedColor(text, out color)) return true;
            else
            {
                string[] split = text.IndexOf(',') >= 0
                    ? text.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                    : text.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (split.Length != 3 && split.Length != 4) return false;
                for (int i = 0; i < split.Length; i++)
                    if (!TryFloat(split[i], out parts[i]) || parts[i] < 0f || parts[i] > 1f) return false;
            }
            color = new Color(parts[0], parts[1], parts[2], parts[3]);
            return true;
        }

        /// <summary>Pure: a colour B9 takes by name, case and all: a static colour of Unity's
        /// <c>Color</c> or of stock's <c>XKCDColors</c>, or one of its own resource colours (its
        /// <c>ColorParser</c> and <c>ResourceColors</c>, source read).</summary>
        private static bool TryNamedColor(string name, out Color color)
        {
            switch (name)
            {
                case "ResourceColorLiquidFuel": color = new Color(0.749f, 0.655f, 0.376f); return true;
                case "ResourceColorLqdHydrogen": color = new Color(0.6f, 0.8f, 1f); return true;
                case "ResourceColorLqdMethane": color = new Color(0f, 0.749f, 0.561f); return true;
                case "ResourceColorOxidizer": color = new Color(0.2f, 0.6f, 0.8f); return true;
                case "ResourceColorMonoPropellant": color = new Color(1f, 1f, 0.8f); return true;
                case "ResourceColorXenonGas": color = new Color(0.376f, 0.655f, 0.749f); return true;
                case "ResourceColorElectricChargePrimary": color = new Color(1f, 1f, 0.2f); return true;
                case "ResourceColorElectricChargeSecondary": color = new Color(0.188f, 0.188f, 0.188f); return true;
                case "ResourceColorOre": color = new Color(0.251f, 0.188f, 0.125f); return true;
            }
            const BindingFlags statics = BindingFlags.Static | BindingFlags.Public;
            PropertyInfo p = typeof(XKCDColors).GetProperty(name, statics) ?? typeof(Color).GetProperty(name, statics);
            bool found = p != null && p.PropertyType == typeof(Color);
            color = found ? (Color)p.GetValue(null, null) : default;
            return found;
        }

        private static void AddTextureRule(ConfigNode texture, ConfigNode names, List<B9MaterialRule> into)
        {
            string path = Trimmed(texture.GetValue("texture"));
            if (path == null) return;
            bool normal = string.Equals(Trimmed(texture.GetValue("isNormalMap")), "true", StringComparison.OrdinalIgnoreCase);
            into.Add(new B9MaterialRule
            {
                Transforms = Matchers(names, "transform"), BaseTransforms = Matchers(names, "baseTransform"),
                ShaderProperty = Trimmed(texture.GetValue("shaderProperty")) ?? (normal ? "_BumpMap" : "_MainTex"),
                TexturePath = path, IsNormalMap = normal, CurrentTexture = Trimmed(texture.GetValue("currentTexture")),
            });
        }

        private static List<B9NameMatcher> Matchers(ConfigNode node, string key)
        {
            var list = new List<B9NameMatcher>();
            foreach (string name in node.GetValues(key))
            {
                B9NameMatcher m = B9NameMatcher.Parse(Trimmed(name));
                if (m != null) list.Add(m);
            }
            return list;
        }

        private static int IndexOfSubtype(ConfigNode[] subtypes, string name)
        {
            for (int i = 0; i < subtypes.Length; i++)
                if (string.Equals(Trimmed(subtypes[i].GetValue("name")), name, StringComparison.Ordinal)) return i;
            return -1;
        }

        /// <summary>The first subtype with the highest <c>defaultSubtypePriority</c> (absent = 0).</summary>
        internal static int DefaultSubtypeIndex(ConfigNode[] subtypes)
        {
            int best = 0;
            float bestPriority = float.NegativeInfinity;
            for (int i = 0; i < subtypes.Length; i++)
            {
                float p = 0f;
                string raw = subtypes[i].GetValue("defaultSubtypePriority");
                if (raw != null && !TryFloat(raw, out p)) p = 0f;
                if (p > bestPriority)
                {
                    bestPriority = p;
                    best = i;
                }
            }
            return best;
        }

        private static ConfigNode FindSnapshotNode(
            List<ConfigNode> snapModules, string moduleId, int index, int sameIdBefore)
        {
            if (snapModules.Count == 0) return null;
            if (moduleId != null)
            {
                foreach (ConfigNode n in snapModules)
                    if (string.Equals(Trimmed(n.GetValue(ModuleIdKey)), moduleId, StringComparison.Ordinal)
                        && sameIdBefore-- == 0) return n;
                return null;
            }
            return index < snapModules.Count ? snapModules[index] : null;
        }

        private static List<ConfigNode> ModuleNodes(ConfigNode part, string moduleName = ModuleName)
        {
            var list = new List<ConfigNode>();
            if (part == null) return list;
            foreach (ConfigNode m in part.GetNodes("MODULE"))
                if (m != null && m.GetValue("name") == moduleName) list.Add(m);
            return list;
        }

        private static string Trimmed(string s)
        {
            if (s == null) return null;
            s = s.Trim();
            return s.Length == 0 ? null : s;
        }
    }
}
