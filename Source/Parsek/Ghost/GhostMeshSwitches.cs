using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>One mesh switch module of a part: groups of model objects, of which one is shown.</summary>
    internal sealed class MeshSwitchRule
    {
        internal string ModuleName;
        internal readonly List<List<string>> Groups = new List<List<string>>();
        /// <summary>The group shown; one no group has hides every group's objects.</summary>
        internal int Selected;
        /// <summary>A group none of whose objects is on the model does not count (Firespitter).</summary>
        internal bool DropsMissingGroups;
        /// <summary>A name stands for every object of that name instead of the first.</summary>
        internal bool EveryMatch;

        /// <summary>Pure: the objects to hide and to show, in that order, given which names the model has.</summary>
        internal void Split(Predicate<string> onModel, out List<string> hidden, out List<string> shown)
        {
            hidden = new List<string>();
            shown = new List<string>();
            int index = -1;
            for (int g = 0; g < Groups.Count; g++)
            {
                List<string> found = Groups[g].FindAll(onModel);
                if (found.Count == 0 && DropsMissingGroups) continue;
                index++;
                (index == Selected ? shown : hidden).AddRange(found);
            }
        }
    }

    /// <summary>One texture a texture switch module puts on the first material of some objects.</summary>
    internal sealed class TextureSwitchRule
    {
        internal string ModuleName;
        internal string ObjectName;
        internal bool EveryMatch;
        internal string ShaderProperty;
        internal string TexturePath;
        internal bool IsNormalMap;
    }

    /// <summary>What the switch modules of one part show.</summary>
    internal sealed class GhostSwitchPlan
    {
        internal readonly List<MeshSwitchRule> Meshes = new List<MeshSwitchRule>();
        internal readonly List<TextureSwitchRule> Textures = new List<TextureSwitchRule>();
    }

    /// <summary>
    /// Pure rules for the mesh and texture switch modules that are not B9PartSwitch: Firespitter's
    /// (Firespitter 7.17, also in Airplane Plus and SpaceY), Interstellar Fuel Switch's (3.30.0) and
    /// Bluedog's mirrored parts (1.14.0), from their decompiled <c>OnStart</c>. Each leaves the part
    /// prefab untouched and applies the saved choice when the part starts, so the ghost, which clones
    /// the prefab, applies the snapshot's choice itself. The module lists come from the part config,
    /// the choice from the snapshot's module of the same name and position among its name.
    /// A repaint during the recording is not followed: the snapshot's look stays.
    /// </summary>
    internal static class GhostMeshSwitches
    {
        internal const string FsMeshSwitch = "FSmeshSwitch";
        internal const string FsTextureSwitch = "FStextureSwitch";
        internal const string FsTextureSwitch2 = "FStextureSwitch2";
        internal const string IfsMeshSwitch = "InterstellarMeshSwitch";
        internal const string IfsTextureSwitch = "InterstellarTextureSwitch";
        internal const string IfsTextureSwitch2 = "InterstellarTextureSwitch2";
        internal const string BdbSymmetricalPart = "ModuleBdbSymmetricalPart";

        internal static readonly string[] ModuleNames =
        {
            FsMeshSwitch, FsTextureSwitch, FsTextureSwitch2, IfsMeshSwitch, IfsTextureSwitch, IfsTextureSwitch2,
            BdbSymmetricalPart,
        };

        private static readonly char[] SemicolonOnly = { ';' };
        private static readonly char[] SemicolonOrComma = { ';', ',' };

        /// <summary>What the part's switch modules show; null for a part without one.</summary>
        internal static GhostSwitchPlan Resolve(ConfigNode partConfig, ConfigNode snapshotPart)
        {
            if (partConfig == null) return null;
            GhostSwitchPlan plan = null;
            Dictionary<string, int> seen = null;
            foreach (ConfigNode module in partConfig.GetNodes("MODULE"))
            {
                string name = module.GetValue("name");
                if (name == null || Array.IndexOf(ModuleNames, name) < 0) continue;
                if (plan == null)
                {
                    plan = new GhostSwitchPlan();
                    seen = new Dictionary<string, int>(StringComparer.Ordinal);
                }
                seen.TryGetValue(name, out int ordinal);
                seen[name] = ordinal + 1;
                Add(plan, name, module, FindModule(snapshotPart, name, ordinal));
            }
            return plan;
        }

        private static void Add(GhostSwitchPlan plan, string name, ConfigNode config, ConfigNode saved)
        {
            switch (name)
            {
                case FsMeshSwitch:
                case IfsMeshSwitch:
                    plan.Meshes.Add(MeshRule(name, config, saved));
                    break;
                case BdbSymmetricalPart:
                    plan.Meshes.Add(SideRule(config, saved));
                    break;
                case FsTextureSwitch2:
                    AddListedTextures(plan, name, config, saved, SemicolonOnly);
                    break;
                case IfsTextureSwitch2:
                    AddListedTextures(plan, name, config, saved, SemicolonOrComma);
                    break;
                default:
                    AddNodeTextures(plan, name, config, saved);
                    break;
            }
        }

        private static MeshSwitchRule MeshRule(string name, ConfigNode config, ConfigNode saved)
        {
            bool firespitter = name == FsMeshSwitch;
            var rule = new MeshSwitchRule
            {
                ModuleName = name, DropsMissingGroups = firespitter,
                Selected = ReadIndex("selectedObject", config, saved),
            };
            foreach (string group in (config.GetValue("objects") ?? string.Empty).Split(SemicolonOnly))
            {
                var names = new List<string>();
                foreach (string item in group.Split(',')) names.Add(item.Trim());
                rule.Groups.Add(names);
            }
            if (firespitter) return rule;

            // Interstellar's choices are the display names; a group past them is never shown, and the
            // choices may be sorted by their index names.
            List<string> display = Names(config.GetValue("objectDisplayNames"), SemicolonOrComma, null);
            List<string> index = Names(config.GetValue("indexNames"), SemicolonOrComma, null);
            var order = new List<int>();
            for (int i = 0; i < display.Count; i++) order.Add(i);
            if (IsTrue(config.GetValue("orderByIndexNames")))
                order.Sort((a, b) =>
                {
                    int byName = string.CompareOrdinal(IndexName(index, display, a), IndexName(index, display, b));
                    return byName != 0 ? byName : a.CompareTo(b);
                });
            rule.Selected = rule.Selected >= 0 && rule.Selected < order.Count ? order[rule.Selected] : -1;
            return rule;
        }

        private static string IndexName(List<string> index, List<string> display, int i)
            => i < index.Count ? index[i] : display[i];

        private static MeshSwitchRule SideRule(ConfigNode config, ConfigNode saved)
        {
            string side = saved?.GetValue("isSideA") ?? config.GetValue("isSideA");
            var rule = new MeshSwitchRule
            {
                ModuleName = BdbSymmetricalPart, EveryMatch = true, Selected = side == null || IsTrue(side) ? 0 : 1,
            };
            rule.Groups.Add(new List<string> { (config.GetValue("transformNameA") ?? string.Empty).Trim() });
            rule.Groups.Add(new List<string> { (config.GetValue("transformNameB") ?? string.Empty).Trim() });
            return rule;
        }

        private static void AddListedTextures(
            GhostSwitchPlan plan, string name, ConfigNode config, ConfigNode saved, char[] split)
        {
            int selected = ReadIndex("selectedTexture", config, saved);
            string root = config.GetValue("textureRootFolder")?.Trim();
            List<string> objects = Names(config.GetValue("objectNames"), split, null);
            List<string> maps = Names(config.GetValue("mapNames"), split, root);
            // Each of Interstellar's choices may name one texture per object.
            string all = config.GetValue("textureNames") ?? string.Empty;
            var textures = new List<List<string>>();
            if (split == SemicolonOnly)
                foreach (string texture in Names(all, split, root)) textures.Add(new List<string> { texture });
            else
                foreach (string choice in all.Split(SemicolonOnly)) textures.Add(Names(choice, split, root));
            List<string> chosen = selected >= 0 && selected < textures.Count ? textures[selected] : null;
            string map = selected >= 0 && selected < maps.Count ? maps[selected] : null;
            for (int o = 0; o < objects.Count; o++)
            {
                if (chosen != null && chosen.Count > 0)
                    AddTexture(plan, name, objects[o], true, "_MainTex", chosen[o < chosen.Count ? o : 0], false);
                if (map != null) AddMap(plan, name, config, objects[o], true, map);
            }
        }

        private static void AddNodeTextures(GhostSwitchPlan plan, string name, ConfigNode config, ConfigNode saved)
        {
            int selected = ReadIndex("selectedTexture", config, saved);
            List<string> textures = NodeNames(config, "textures");
            if (selected < 0 || selected >= textures.Count) return;
            List<string> maps = NodeNames(config, "additionalMap");
            foreach (string target in NodeNames(config, "objects"))
            {
                AddTexture(plan, name, target, false, "_MainTex", textures[selected], false);
                if (selected < maps.Count) AddMap(plan, name, config, target, false, maps[selected]);
            }
        }

        private static void AddMap(
            GhostSwitchPlan plan, string name, ConfigNode config, string target, bool everyMatch, string map)
        {
            string property = config.GetValue("additionalMapType")?.Trim();
            string normal = config.GetValue("mapIsNormal");
            AddTexture(plan, name, target, everyMatch, string.IsNullOrEmpty(property) ? "_BumpMap" : property, map,
                normal == null || IsTrue(normal));
        }

        private static void AddTexture(GhostSwitchPlan plan, string name, string target, bool everyMatch,
            string property, string path, bool isNormal)
            => plan.Textures.Add(new TextureSwitchRule
            {
                ModuleName = name, ObjectName = target, EveryMatch = everyMatch, ShaderProperty = property,
                TexturePath = path, IsNormalMap = isNormal,
            });

        private static List<string> NodeNames(ConfigNode config, string node)
        {
            var list = new List<string>();
            foreach (ConfigNode n in config.GetNodes(node))
                foreach (string value in n.GetValues("name"))
                    if (value.Trim().Length > 0) list.Add(value.Trim());
            return list;
        }

        /// <summary>Pure: a switch module's list: empty items dropped, the root folder put before each,
        /// and a backslash read as a slash.</summary>
        internal static List<string> Names(string text, char[] split, string root)
        {
            var list = new List<string>();
            if (text == null) return list;
            foreach (string item in text.Split(split))
                if (item.Length > 0) list.Add(((root ?? string.Empty) + item.Trim()).Replace('\\', '/'));
            return list;
        }

        private static int ReadIndex(string field, ConfigNode config, ConfigNode saved)
            => int.TryParse(saved?.GetValue(field) ?? config.GetValue(field), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int index) ? index : 0;

        private static bool IsTrue(string text)
            => text != null && string.Equals(text.Trim(), "True", StringComparison.OrdinalIgnoreCase);

        private static ConfigNode FindModule(ConfigNode part, string name, int ordinal)
        {
            if (part == null) return null;
            foreach (ConfigNode module in part.GetNodes("MODULE"))
                if (module.GetValue("name") == name && ordinal-- == 0) return module;
            return null;
        }
    }
}
