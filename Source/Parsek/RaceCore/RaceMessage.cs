using System.Globalization;

namespace Parsek
{
    /// <summary>One screen message of a race, in the color of the player who did what it says (design 7.4).</summary>
    internal sealed class RaceMessage
    {
        internal readonly string Text;
        /// <summary>The place of that player's look in <see cref="RaceLookTable"/>; -1 for a message in stock's own color.</summary>
        internal readonly int Look;
        /// <summary>It says who won at an end, for the first time: the dialog there says it too (design 7.10).</summary>
        internal bool IsResult;

        internal RaceMessage(string text, int look = -1)
        {
            Text = text;
            Look = look;
        }

        public static implicit operator RaceMessage(string text) => new RaceMessage(text);

        private string Color => "#" + RaceLookTable.LookAt(Look).UiRgb.ToString("X6", CultureInfo.InvariantCulture);

        /// <summary>
        /// With the color as rich text, which stock's own screen messages use too (<c>ModuleScienceExperiment</c>, KSP
        /// 1.12.5). What a player wrote is in <see cref="Text"/> without a tag (<see cref="RaceText.CleanName"/>).
        /// </summary>
        internal string ForScreen() => Look < 0 ? Text : "<color=" + Color + ">" + Text + "</color>";

        /// <summary><c>Ana: Mun landing, day 31 (2nd) color=#E0B0FF</c>.</summary>
        internal string ForLog() => Look < 0 ? Text : Text + " color=" + Color;

        public override string ToString() => Text;
    }
}
