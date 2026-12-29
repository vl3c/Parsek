using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek.Logistics
{
    /// <summary>
    /// The resources that are never supply cargo, whatever a snapshot says about them: electricity,
    /// what an air intake holds and a mod's own energies (Community Resource Pack's ThermalPower,
    /// StoredCharge, WasteHeat). Asked through <see cref="ResourceTransferability.IsAlwaysIgnored"/>; a class of its
    /// own because a recorded harvest window asks it too and must not hang on the route module.
    /// </summary>
    internal static class EnergyResources
    {
        /// <summary>
        /// Below this many tonnes a unit a resource weighs nothing. Interstellar Fuel Switch gives
        /// MagneticCharge 1e-9; the lightest gas of Community Resource Pack weighs 9e-8.
        /// </summary>
        internal const double WeightlessTonnesPerUnit = 1e-8;

        /// <summary>Test seam replacing the <see cref="PartResourceLibrary"/> probe:
        /// <c>name -> is a mod's energy or a free scoop</c>.</summary>
        internal static Func<string, bool> LookupOverrideForTesting;

        internal static void ResetForTesting() => LookupOverrideForTesting = null;

        // What every loaded part's intakes scoop, by resource name; null until the parts are loaded.
        private static HashSet<string> scoopedResources;

        internal static bool IsNeverCargo(string name)
            => name == "ElectricCharge" || name == "IntakeAir" || IsModResourceWithoutCargo(name);

        /// <summary>
        /// Pure: a resource that weighs nothing and that KSP lets nobody transfer is an energy.
        /// Either half alone is not enough: Ablator and SolidFuel cannot be transferred, and a
        /// weightless resource that can be may be a mod's cargo.
        /// </summary>
        internal static bool IsEnergy(ResourceTransferMode transfer, double tonnesPerUnit)
            => transfer == ResourceTransferMode.NONE && tonnesPerUnit < WeightlessTonnesPerUnit;

        /// <summary>
        /// Pure: what an intake scoops up and nobody pays for is the outside air or water, whatever a mod
        /// calls it (Community Resource Pack's IntakeAtm, Mk2 Expansion's FanIntakeAir, Firespitter's
        /// FSCoolant, Feline Utility Rovers' FURIntakeOxygen). It fills by itself on the way, so it says
        /// nothing about cargo. The price is what keeps IntakeLqd in: sea water a tank can hold.
        /// </summary>
        internal static bool IsFreeScoop(bool scooped, double unitCost)
            => scooped && unitCost <= 0.0;

        /// <summary>
        /// Pure: the resource a part module scoops, or null. A mod with an intake of its own calls it one
        /// and names the resource in the same field as stock (ModuleKerbetrotterEngineIntake).
        /// </summary>
        internal static string ScoopedBy(string moduleTypeName, bool isStockIntake, string resourceName)
        {
            bool intake = isStockIntake
                || (moduleTypeName != null && moduleTypeName.IndexOf("Intake", StringComparison.Ordinal) >= 0);
            return intake && !string.IsNullOrEmpty(resourceName) ? resourceName : null;
        }

        /// <summary>An unknown name and a missing library are no energy: the name stays visible to
        /// the checks that refuse a route.</summary>
        private static bool IsModResourceWithoutCargo(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            Func<string, bool> overrideLookup = LookupOverrideForTesting;
            if (overrideLookup != null)
                return overrideLookup(name);

            try
            {
                PartResourceLibrary library = PartResourceLibrary.Instance;
                PartResourceDefinition definition = library != null ? library.GetDefinition(name) : null;
                return definition != null
                    && (IsEnergy(definition.resourceTransferMode, definition.density)
                        || IsFreeScoop(IsScooped(name), definition.unitCost));
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited("Route", "no-cargo-lookup",
                    $"No-cargo lookup of {name} threw {ex.GetType().Name}: {ex.Message}; treating it as cargo");
                return false;
            }
        }

        /// <summary>Whether any loaded part's intake scoops this resource. The parts never change after
        /// the game has loaded, so they are read once.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsScooped(string name)
        {
            if (scoopedResources == null)
            {
                List<AvailablePart> parts = PartLoader.LoadedPartsList;
                if (parts == null || parts.Count == 0)
                    return false;
                var found = new HashSet<string>();
                foreach (AvailablePart part in parts)
                {
                    if (part?.partPrefab == null || part.partPrefab.Modules == null) continue;
                    foreach (PartModule module in part.partPrefab.Modules)
                    {
                        if (module == null) continue;
                        Type type = module.GetType();
                        var stock = module as ModuleResourceIntake;
                        if (stock == null && ScoopedBy(type.Name, false, "?") == null) continue;
                        string scooped = ScoopedBy(type.Name, stock != null, stock != null
                            ? stock.resourceName
                            : type.GetField("resourceName")?.GetValue(module) as string);
                        if (scooped != null) found.Add(scooped);
                    }
                }
                scoopedResources = found;
                ParsekLog.Info("Route", "Resources the intakes of the loaded parts scoop: "
                    + string.Join(", ", found) + "; those without a price are no route cargo");
            }
            return scoopedResources.Contains(name);
        }
    }
}
