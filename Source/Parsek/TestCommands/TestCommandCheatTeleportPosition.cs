using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Pure half of <c>CheatTeleport op=position-direct</c> (multiplayer R7-15): stock's Set Position page's own call,
    /// <c>FlightGlobals.SetVesselPosition</c>, made outside the player scope as <c>op=orbit-direct</c>'s is, so stock moves the active vessel
    /// on the timeline and the recorder sees it.
    /// <para><b>Grammar.</b> <c>cmd=CheatTeleport op=position-direct body=&lt;body name&gt; at=&lt;place&gt; [alt=&lt;m&gt;]</c>, in FLIGHT.
    /// <c>at=pad</c> and <c>at=runway</c> are the launch points of the game's own space center, wherever it stands,
    /// and <c>at=grounds</c> is its level ground nearest to the pad, which the ship has to be near (<see cref="SpaceCenterGrounds"/>); any other
    /// <c>at=</c> is the name of an object that stock puts on the body's surface (<c>Monolith01</c>), case-sensitive.
    /// <c>alt=</c>, 0 when absent, is how far above that point the vessel's lowest part comes, standing on its tail. Below
    /// <see cref="EaseBelowMeters"/> stock's ease-in lets it down at a tenth of its weight; above, it falls.</para>
    /// <para><b>Answer.</b> SINGLE-PHASE: OK <c>op= body= at= alt= vessel= lat= lon= ut=</c> once the call returned, logged as
    /// <c>cheatteleport position:</c>. The vessel is packed at first and then comes down, so a lane waits before it reads where it stands.</para>
    /// </summary>
    internal static class TestCommandCheatTeleportPosition
    {
        internal const string Op = "position-direct";
        internal const string AtKey = "at";
        internal const string AltKey = "alt";
        internal const string PadPlace = "pad";
        internal const string RunwayPlace = "runway";
        internal const string GroundsPlace = "grounds";

        internal const double MaxAltMeters = 1000000.0;
        internal const double EaseBelowMeters = 1000.0;
        /// <summary>A small rocket that is let down from more than this tips over (spike S5).</summary>
        internal const double ClearanceMeters = 0.3;

        internal static bool IsPosition(string rawOp)
        {
            return string.Equals(rawOp, Op, StringComparison.Ordinal);
        }

        /// <summary>Null on success or the refusal reason. The keys of the orbit ops are refused as theirs are here.</summary>
        internal static string ParseArgs(string rawBody, string rawAt, string rawAlt, out string body, out string at, out double alt)
        {
            body = at = null;
            alt = 0.0;
            if (string.IsNullOrEmpty(rawBody) || rawBody.Trim().Length == 0)
                return TestCommandCheatTeleport.BodyArgMissingReason;
            if (string.IsNullOrEmpty(rawAt) || rawAt.Trim().Length == 0)
                return TestCommandCheatTeleport.AtArgMissingReason;
            double parsed = 0.0;
            if (rawAlt != null && !(double.TryParse(rawAlt, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)
                                    && parsed >= 0.0 && parsed <= MaxAltMeters))
                return TestCommandCheatTeleport.AltArgInvalidReason;
            body = rawBody.Trim();
            at = rawAt.Trim();
            alt = parsed;
            return null;
        }

        /// <summary>What stock is given: it adds the height of its own ground, which it takes for 0 under water, and takes the size of a
        /// negative number.</summary>
        internal static double StockAltitude(double placeAltitude, double alt, double lowestPart, double ground)
        {
            return Math.Max(0.1, placeAltitude + alt + lowestPart + ClearanceMeters - Math.Max(0.0, ground));
        }

        internal static string FormatLine(string vesselName, string body, string at, double alt, double latitude, double longitude, double ut)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "cheatteleport position: stock SetVesselPosition ran outside the player scope vessel=" + (vesselName ?? string.Empty)
                + " body=" + body + " at=" + at + " alt=" + alt.ToString("R", ic) + " lat=" + latitude.ToString("F4", ic)
                + " lon=" + longitude.ToString("F4", ic) + " ut=" + ut.ToString("F1", ic);
        }

        internal static List<KeyValuePair<string, string>> BuildOkPayload(string vesselName, string body, string at, double alt, double latitude,
            double longitude, double ut)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("op", Op),
                new KeyValuePair<string, string>("body", body),
                new KeyValuePair<string, string>("at", at),
                new KeyValuePair<string, string>("alt", alt.ToString("R", ic)),
                new KeyValuePair<string, string>("vessel", vesselName ?? string.Empty),
                new KeyValuePair<string, string>("lat", latitude.ToString("F4", ic)),
                new KeyValuePair<string, string>("lon", longitude.ToString("F4", ic)),
                new KeyValuePair<string, string>("ut", ut.ToString("F1", ic)),
            };
        }
    }
}
