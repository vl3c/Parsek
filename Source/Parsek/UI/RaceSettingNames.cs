using System.Collections.Generic;

namespace Parsek
{
    /// <summary>What a player calls the settings of <see cref="RaceDifficulty"/>, after stock's difficulty panel.</summary>
    internal static class RaceSettingNames
    {
        /// <summary>One name for settings that the panel changes together.</summary>
        internal static List<string> Of(List<string> keys)
        {
            var names = new List<string>();
            foreach (string key in keys)
            {
                string name = Of(key);
                if (!names.Contains(name))
                    names.Add(name);
            }
            return names;
        }

        internal static string Of(string key)
        {
            switch (key)
            {
                case "CanQuickLoad": return "quickloading";
                case "CanRestart":
                case "CanLeaveToEditor": return "reverting flights";
                case "AutoHireCrews": return "auto-hire";
                case "MissingCrewsRespawn": return "crew respawn";
                case "RespawnTimer": return "respawn time";
                case "BypassEntryPurchaseAfterResearch": return "part entry purchase";
                case "AllowStockVessels": return "stock vessels";
                case "IndestructibleFacilities": return "indestructible facilities";
                case "ResourceAbundance": return "resource abundance";
                case "ReentryHeatScale": return "reentry heat";
                case "EnableCommNet": return "CommNet";
                case "AllowOtherLaunchSites": return "other launch sites";
                case "persistKerbalInventories": return "kerbal inventories";
                case "StartingFunds": return "starting funds";
                case "StartingScience": return "starting science";
                case "StartingReputation": return "starting reputation";
                case "FundsGainMultiplier": return "funds rewards";
                case "RepGainMultiplier": return "reputation rewards";
                case "ScienceGainMultiplier": return "science rewards";
                case "FundsLossMultiplier": return "funds penalties";
                case "RepLossMultiplier": return "reputation penalties";
                case "RepLossDeclined": return "decline penalty";
                case "AllowNegativeCurrency": return "negative funds";
                case "PressurePartLimits": return "part pressure limits";
                case "GPartLimits": return "part G limits";
                case "GKerbalLimits": return "kerbal G limits";
                case "KerbalGToleranceMult": return "kerbal G tolerance";
                case "ResourceTransferObeyCrossfeed": return "crossfeed rules";
                case "ActionGroupsAlways": return "action groups";
                case "BuildingImpactDamageMult": return "building damage";
                case "PartUpgradesInSandbox":
                case "PartUpgradesInCareer": return "part upgrades";
                case "EnableFullSASInSandbox": return "full SAS";
                case "EnableKerbalExperience": return "kerbal experience";
                case "ImmediateLevelUp": return "level-up at once";
                case "requireSignalForControl": return "signal for control";
                case "plasmaBlackout": return "plasma blackout";
                case "rangeModifier": return "antenna range";
                case "DSNModifier": return "tracking station range";
                case "occlusionMultiplierVac": return "occlusion in space";
                case "occlusionMultiplierAtm": return "occlusion in air";
                case "enableGroundStations": return "ground stations";
                default: return key;
            }
        }
    }
}
