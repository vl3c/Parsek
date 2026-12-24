namespace Parsek
{
    public struct FlagEvent
    {
        public double ut;
        public string flagSiteName;   // vessel name the player gave the flag
        public string placedBy;       // kerbal who planted it
        public string plaqueText;     // plaque message
        public string flagURL;        // GameDatabase texture path (e.g. "Squad/Flags/default")
        public double latitude;
        public double longitude;
        public double altitude;
        public float rotX, rotY, rotZ, rotW; // surface-relative rotation
        public string bodyName;       // body the flag is on

        /// <summary>
        /// The plaque as the player typed it: Parsek puts the planting date after it
        /// (<c>ParsekFlight.FormatPlaqueWithDate</c>). Unchanged when it does not end with <paramref name="date"/>.
        /// </summary>
        internal static string TypedPlaque(string plaque, string date)
        {
            string text = plaque ?? "";
            if (string.IsNullOrEmpty(date) || !text.EndsWith(date, System.StringComparison.Ordinal))
                return text;
            string typed = text.Substring(0, text.Length - date.Length);
            const string between = " - ";
            return typed.Length == 0 ? "" : typed.EndsWith(between, System.StringComparison.Ordinal)
                ? typed.Substring(0, typed.Length - between.Length) : text;
        }

        public override string ToString()
        {
            return $"UT={ut:F2} flag='{flagSiteName ?? "?"}' by='{placedBy ?? "?"}' " +
                   $"at ({latitude:F4},{longitude:F4},{altitude:F1}) on {bodyName ?? "?"}";
        }
    }
}
