using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Patches
{
    /// <summary>
    /// The facility-repair allow line and the repair refusal's dialog title. A committed
    /// future repair never refuses a repair now (owner rulings 2026-12-06, which narrowed
    /// KSC-REPAIR-AFTER-REWIND-DOUBLE-CHARGE to nothing): after a rewind to a UT between a
    /// building's destruction and its committed repair, a repair now is charged now and the
    /// later row finds the building intact and charges nothing (<c>FacilityAlreadyIntact</c>),
    /// paid or free on timeline. The only refusal left is the click reservation (free funds),
    /// which <see cref="FacilityRepairScopePatch"/> runs in the
    /// <c>SpaceCenterBuilding.RepairFacility(bool)</c> prefix over the same decision the
    /// facility menu's greyed Repair button reads (<c>StockUiFacilityDecoration.LayerRepairReserve</c>,
    /// the pairing rule), titled by <see cref="BlockedDialogTitle"/>.
    /// </summary>
    internal static class FacilityRepairBlock
    {
        private const string Tag = "FacilityRepairPatch";

        /// <summary>The allow line over a live building.</summary>
        internal static void LogRepairAllowed(SpaceCenterBuilding building)
        {
            if (building == null) return;
            string facilityId = building.Facility != null ? building.Facility.id : building.facilityName;
            LogRepairAllowedForBuildings(facilityId,
                FacilityRepairCapturePatchHelpers.ReadBuildings(building));
        }

        /// <summary>
        /// The allow line over one facility's buildings as stock holds them now (id,
        /// destroyed): Info naming the first covering committed repair when one covers a
        /// destroyed building's destruction (left to the intact rule, with
        /// <c>laterRowFree</c> saying whether that row costs nothing on timeline), else the
        /// Verbose "no committed future repair covers the destruction".
        /// <paramref name="facilityId"/> only names the facility in the log.
        /// </summary>
        internal static void LogRepairAllowedForBuildings(
            string facilityId, IList<FacilityRepairCapture.BuildingRepairInput> buildings)
        {
            var ic = CultureInfo.InvariantCulture;
            string name = string.IsNullOrEmpty(facilityId) ? "<none>" : facilityId;
            if (GameStateRecorder.IsReplayingActions)
            {
                ParsekLog.Verbose(Tag, $"Allowing facility repair: '{name}' - action replay in progress");
                return;
            }

            var index = CommittedFutureIndexCache.Current;
            double nowUT = CommittedFutureIndexCache.CurrentUT();
            int destroyed = 0;
            if (buildings != null)
                for (int i = 0; i < buildings.Count; i++)
                    if (buildings[i].IsDestroyed) destroyed++;

            var left = StockUiReservationPredicates.CommittedRepairsCoveringFacility(index, buildings, nowUT);
            if (left.Count > 0)
            {
                bool free = StockUiReservationPredicates.IsFreeOnTimeline(left[0]);
                ParsekLog.Info(Tag,
                    $"Allowing facility repair: '{name}' - destroyedBuildings={destroyed.ToString(ic)}, " +
                    $"{left.Count.ToString(ic)} committed future repair(s) left to the intact rule, " +
                    $"first building='{left[0].Key}' ut={left[0].UT.ToString("F0", ic)} " +
                    $"cost={left[0].Amount.ToString("F0", ic)}: charged now, the later repair finds the " +
                    $"building intact and is not charged, laterRowFree={(free ? "true" : "false")} " +
                    $"(nowUT={nowUT.ToString("F0", ic)})");
                return;
            }
            ParsekLog.Verbose(Tag,
                $"Allowing facility repair: '{name}' - destroyedBuildings={destroyed.ToString(ic)}, " +
                $"no committed future repair covers the destruction (nowUT={nowUT.ToString("F0", ic)})");
        }

        /// <summary>The refusal dialog's title: the building's stock name, never the raw id.</summary>
        internal static string BlockedDialogTitle(string facilityId)
        {
            return "Cannot repair \"" + FacilityDisplayNames.ResolveBuildingDisplayName(facilityId) + "\"";
        }
    }
}
