using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// The difficulty a race fixes for every player (design 6.1, 7.12): stock settings only, each
    /// named here, so neither another mod's settings nor Parsek's own ever count. The order is part
    /// of the digest: a change of a list is a new race format.
    ///
    /// <para>Left out of the five stock classes (decompiled <c>GameParameters</c>,
    /// <c>CommNetParams</c>, KSP 1.12.5): the <c>FlightParams</c> the difficulty panel does not show,
    /// <c>CareerParams.TechTreeUrl</c> (a file path), and <c>PartUpgradesInMission</c> and
    /// <c>EnableFullSASInMissions</c>, which only a Mission game has.</para>
    /// </summary>
    internal static class RaceDifficulty
    {
        /// <summary><c>GameParameters.FlightParams</c>: the panel's first two rows ("Allow Reverting Flights" sets the last two together).</summary>
        internal static readonly string[] FlightKeys = { "CanQuickLoad", "CanRestart", "CanLeaveToEditor" };

        /// <summary><c>GameParameters.DifficultyParams</c>.</summary>
        internal static readonly string[] DifficultyKeys =
        {
            "AutoHireCrews", "MissingCrewsRespawn", "RespawnTimer", "BypassEntryPurchaseAfterResearch",
            "AllowStockVessels", "IndestructibleFacilities", "ResourceAbundance", "ReentryHeatScale",
            "EnableCommNet", "AllowOtherLaunchSites", "persistKerbalInventories",
        };

        /// <summary><c>GameParameters.CareerParams</c>.</summary>
        internal static readonly string[] CareerKeys =
        {
            "StartingFunds", "StartingScience", "StartingReputation", "FundsGainMultiplier",
            "RepGainMultiplier", "ScienceGainMultiplier", "FundsLossMultiplier", "RepLossMultiplier",
            "RepLossDeclined",
        };

        /// <summary><c>GameParameters.AdvancedParams</c>; the last two are properties.</summary>
        internal static readonly string[] AdvancedKeys =
        {
            "AllowNegativeCurrency", "PressurePartLimits", "GPartLimits", "GKerbalLimits",
            "KerbalGToleranceMult", "ResourceTransferObeyCrossfeed", "ActionGroupsAlways",
            "BuildingImpactDamageMult", "PartUpgradesInSandbox", "PartUpgradesInCareer",
            "EnableFullSASInSandbox", "EnableKerbalExperience", "ImmediateLevelUp",
        };

        /// <summary><c>CommNet.CommNetParams</c>.</summary>
        internal static readonly string[] CommNetKeys =
        {
            "requireSignalForControl", "plasmaBlackout", "rangeModifier", "DSNModifier",
            "occlusionMultiplierVac", "occlusionMultiplierAtm", "enableGroundStations",
        };

        /// <summary>
        /// Adds each key with the value <paramref name="read"/> gives it. Throws for a value that is
        /// neither a bool nor a float: a guessed text would never compare equal.
        /// </summary>
        internal static void AddTo(ConfigNode node, string[] keys, Func<string, object> read)
        {
            foreach (string key in keys)
            {
                object value = read(key);
                string text;
                if (value is bool)
                    text = (bool)value ? "True" : "False";
                else if (value is float)
                    text = ((float)value).ToString("R", CultureInfo.InvariantCulture);
                else
                    throw new InvalidOperationException("difficulty setting " + key + " is "
                        + (value == null ? "missing" : value.GetType().Name));
                node.AddValue(key, text);
            }
        }

        /// <summary>Reads a value <see cref="AddTo"/> wrote back as a <paramref name="type"/>, bool or float.</summary>
        internal static bool TryParse(string text, Type type, out object value)
        {
            float number;
            value = null;
            if (type == typeof(bool))
                value = text == "True" ? true : text == "False" ? false : (object)null;
            else if (type == typeof(float)
                && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number)
                && !float.IsNaN(number) && !float.IsInfinity(number))
                value = number;
            return value != null;
        }

        /// <summary>SHA-256, lower-case hex, of the node's <c>key = value</c> lines in order.</summary>
        internal static string Digest(ConfigNode difficulty)
        {
            var text = new StringBuilder();
            foreach (ConfigNode.Value value in difficulty.values)
                text.Append(value.name).Append(" = ").Append(value.value).Append('\n');
            using (SHA256 sha = SHA256.Create())
            {
                var hex = new StringBuilder(64);
                foreach (byte b in sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString())))
                    hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                return hex.ToString();
            }
        }
    }
}
