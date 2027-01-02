using System;

namespace Parsek
{
    /// <summary>
    /// What Parsek knows of Sunk Works Maritime's supercavitator (1.4.4): two modules of one part, one that works
    /// out how large the gas bubble is, 0 to 1, and one that draws it. The recorded number is that size, below 0
    /// while the player has the bubble hidden: its jets go on then. Nothing of it is saved.
    /// </summary>
    internal static class SupercavityModule
    {
        internal const string DrawerModuleName = "WBISupercavitatorFX";
        internal const string ShownField = "showCavity";

        /// <summary>What the two modules save of the bubble's look; every other number of it is the part's config.</summary>
        internal static readonly string[] SavedSizeFields = { "maximumCavityRadius" };
        internal static readonly string[] SavedLookFields = { "showFoamAnimation", "cavityOpacity" };

        /// <summary>Pure: the recorded value of a bubble's size; null when the size cannot be read.</summary>
        internal static float? State(float? size, bool shown)
            => !size.HasValue ? size : Math.Min(Math.Max(size.Value, 0f), 1f) * (shown ? 1f : -1f);

        /// <summary>Resolves the switch once, for a read every physics frame. A part without the second
        /// module, or without its switch, counts as shown.</summary>
        internal static Func<float?> BindState(object module, Func<float?> size)
        {
            object drawer = Drawer((module as PartModule)?.part);
            ModPartMember shown = ModPartMember.Resolve(drawer, ShownField);
            return () => State(size(), shown == null || (bool.TryParse(shown.ReadText(drawer), out bool on) && on));
        }

        /// <summary>The part's module that draws the bubble; null when it has none.</summary>
        internal static PartModule Drawer(Part part)
        {
            for (int m = 0; part?.Modules != null && m < part.Modules.Count; m++)
                if (part.Modules[m] != null && part.Modules[m].moduleName == DrawerModuleName) return part.Modules[m];
            return null;
        }
    }
}
