using System;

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
        /// <c>name -> is a mod's energy</c>.</summary>
        internal static Func<string, bool> LookupOverrideForTesting;

        /// <summary>
        /// The outside air as Community Resource Pack names it. Mk2 Expansion, Near Future Aeronautics and
        /// Rational Resources give every intake this beside stock's IntakeAir. It fills and empties by
        /// itself, costs nothing, and is kept out by name because it weighs something and can be pumped.
        /// </summary>
        internal const string ModIntakeAir = "IntakeAtm";

        internal static bool IsNeverCargo(string name)
            => name == "ElectricCharge" || name == "IntakeAir" || name == ModIntakeAir || IsModEnergy(name);

        /// <summary>
        /// Pure: a resource that weighs nothing and that KSP lets nobody transfer is an energy.
        /// Either half alone is not enough: Ablator and SolidFuel cannot be transferred, and a
        /// weightless resource that can be may be a mod's cargo.
        /// </summary>
        internal static bool IsEnergy(ResourceTransferMode transfer, double tonnesPerUnit)
            => transfer == ResourceTransferMode.NONE && tonnesPerUnit < WeightlessTonnesPerUnit;

        /// <summary>An unknown name and a missing library are no energy: the name stays visible to
        /// the checks that refuse a route.</summary>
        private static bool IsModEnergy(string name)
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
                return definition != null && IsEnergy(definition.resourceTransferMode, definition.density);
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited("Route", "energy-lookup",
                    $"Energy lookup of {name} threw {ex.GetType().Name}: {ex.Message}; treating it as cargo");
                return false;
            }
        }
    }
}
