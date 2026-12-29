using System;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Paints a part of the live ship through Textures Unlimited's own <c>enableTextureSet</c> and
    /// <c>setSectionColors</c>, the two calls Lazy Painter makes: <c>PartAction button=repaint</c> and the
    /// in-game category RepaintRecording.
    /// </summary>
    internal static class RepaintPress
    {
        internal const string EventName = "setSectionColors";

        // The two paints of the button, as the mod saves a colour: red,green,blue,specular,metallic,detail.
        internal const string Magenta = "1,0,1,0.5,0,1";
        internal const string Yellow = "1,0.9,0,0.5,0,1";

        /// <summary>Pure: magenta, and yellow on a part that is magenta.</summary>
        internal static string NextColour(string savedColours)
            => savedColours != null && savedColours.StartsWith("1,0,1,", StringComparison.Ordinal) ? Yellow : Magenta;

        internal static bool IsPaintModule(PartModule module)
            => module != null && module.moduleName == TexturesUnlimitedPaint.SwitchModule;

        /// <summary>One press of the button: the module's last set, in the next colour.</summary>
        internal static void Press(PartModule module)
        {
            string colour = NextColour(ModMembers.Get(module, TexturesUnlimitedPaint.ColoursKey) as string);
            EnableLastSet(module);
            SetColour(module, colour);
        }

        internal static void EnableLastSet(PartModule module)
        {
            var sets = (Array)ModMembers.Get(ModMembers.Get(module, TexturesUnlimitedPaint.SetListField),
                TexturesUnlimitedPaint.SetListField);
            string last = (string)ModMembers.Get(sets.GetValue(sets.Length - 1), "name");
            ModMembers.Call(module, "enableTextureSet", last, false, true);
        }

        internal static void SetColour(PartModule module, float r, float g, float b)
            => SetColour(module, string.Format(CultureInfo.InvariantCulture, "{0:R},{1:R},{2:R},0.5,0,1", r, g, b));

        private static void SetColour(PartModule module, string saved)
        {
            Type colour = ModMembers.FieldOf(ModMembers.Get(module, TexturesUnlimitedPaint.SetListField).GetType(),
                "customColors").FieldType.GetElementType();
            Array colours = Array.CreateInstance(colour, 3);
            for (int i = 0; i < 3; i++) colours.SetValue(Activator.CreateInstance(colour, saved), i);
            ModMembers.Call(module, EventName, "", colours);
        }
    }
}
