using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// What Parsek knows of KerBalloons' <c>ModuleKerBalloon</c> (Continued 0.6): how its saved flags read
    /// as one state, how its size follows the air pressure, and what the recorded event's value means.
    /// Only the state is recorded; the size and the tilt follow from where the ghost is. Pure but for
    /// <see cref="ReadDeflateShare"/>.
    /// </summary>
    internal static class KerBalloonModule
    {
        internal const string ModuleName = ModPartModuleTable.KerBalloonModuleName;

        /// <summary>The balloon is folded under its cap: the rest, no event and no entry.</summary>
        internal const float Packed = 0f;
        /// <summary>Filling or full.</summary>
        internal const float Inflated = 1f;
        /// <summary>Let out or burst: balloon, rope and cap are gone until a kerbal repacks it. An event adds
        /// the share it was let out from, which is under 1; none is a burst, gone at once.</summary>
        internal const float Gone = 2f;
        private const float MaxShare = 0.99f;
        private const float StateEpsilon = 1e-3f;

        /// <summary>The module fills by a 200th of its full size a physics tick and empties by a 100th.</summary>
        internal const double InflateSeconds = 4.0;
        internal const double DeflateSeconds = 2.0;

        internal const string InflatedField = ModPartModuleTable.KerBalloonInflatedField;
        internal const string InflatingField = "isInflating";
        internal const string HasInflatedField = "hasInflated";
        internal const string DeflatingField = "isDeflating";
        internal const string BurstField = "hasBurst";
        /// <summary>The flags <see cref="State"/> reads, by their place.</summary>
        internal static readonly string[] StateFields =
        {
            InflatedField, InflatingField, HasInflatedField, DeflatingField, BurstField,
        };
        /// <summary>The size it stands at while it fills or empties; not saved.</summary>
        internal const string ScaleField = "scaleInc";
        internal const string MinPressureField = "minAtmoPressure";
        internal const string MaxPressureField = "maxAtmoPressure";
        internal const string MinScaleField = "minScale";
        internal const string MaxScaleField = "maxScale";
        internal const string BalloonNameField = ModPartModuleTable.KerBalloonTransformField;
        internal const string RopeNameField = "CFGropeObject";
        internal const string CapNameField = "CFGcapObject";
        internal const string PointNameField = "CFGballoonPointObject";

        /// <summary>The part config names a rope its model does not have; the editor writes the right name
        /// into every craft.</summary>
        internal const string ModelRopeName = "Rope";

        /// <summary>
        /// Pure: the module's state from its flags. Filling counts only on a balloon that was never full: the
        /// inflate action still sets the flag on one let out before, and the module then moves nothing.
        /// Null when a flag cannot be read. <paramref name="read"/>: the text of one of <see cref="StateFields"/>.
        /// </summary>
        internal static float? State(Func<int, string> read)
        {
            if (!TryFlag(read(0), out bool inflated) || !TryFlag(read(1), out bool inflating)
                || !TryFlag(read(2), out bool hasInflated) || !TryFlag(read(3), out bool deflating)
                || !TryFlag(read(4), out bool burst)) return null;
            if (!burst && (inflated || (inflating && !hasInflated))) return Inflated;
            return hasInflated || burst || deflating ? Gone : Packed;
        }

        /// <summary>The state of a saved MODULE node.</summary>
        internal static float? StateInNode(ConfigNode module) => State(i => module.GetValue(StateFields[i]));

        /// <summary>Resolves the flags on a live module once, for a read every physics frame; null with the
        /// missing one's name.</summary>
        internal static Func<float?> BindState(object module, out string missing)
        {
            missing = null;
            var flags = new ModPartMember[StateFields.Length];
            for (int i = 0; i < flags.Length; i++)
            {
                flags[i] = ModPartMember.Resolve(module, StateFields[i]);
                if (flags[i] != null) continue;
                missing = StateFields[i];
                return null;
            }
            Func<int, string> read = i => flags[i].ReadText(module);
            return () => State(read);
        }

        private static bool TryFlag(string text, out bool value)
        {
            value = false;
            return text != null && bool.TryParse(text.Trim(), out value);
        }

        /// <summary>Pure: the state an event's value names.</summary>
        internal static float StateOf(double value) => (float)Math.Floor(value + StateEpsilon);

        /// <summary>Pure: the share of its size a balloon was let out from; 0 for a burst.</summary>
        internal static double ShareOf(double value) => Math.Max(0.0, value - StateOf(value));

        /// <summary>Pure: the value of the event of a balloon let out at that share of its size.</summary>
        internal static float GoneFrom(double share)
            => Gone + (double.IsNaN(share) ? 0f : (float)Math.Min(Math.Max(share, 0.0), MaxShare));

        /// <summary>Pure: the full size at an air pressure in kPa, the module's own curve
        /// (<c>BalloonProperties.getScale</c>): small in thick air, large in thin.</summary>
        internal static double FullScale(
            double pressure, double minPressure, double maxPressure, double minScale, double maxScale)
        {
            if (double.IsNaN(pressure) || !(maxPressure > 0.0)) return minScale;
            double x = pressure - maxPressure - minPressure;
            return (maxScale - minScale) / (maxPressure * maxPressure) * x * x + minScale;
        }

        /// <summary>The event of a balloon that has just gone, with the share the module lets it out from: it
        /// goes on from where the filling left its counter, not from the size it has now.</summary>
        internal static PartEvent WithDeflateShare(PartEvent evt, object module, Func<object, double> pressureAt)
        {
            if (evt.value != Gone || !string.Equals(ModPartMember.ReadText(module, DeflatingField), "True",
                StringComparison.OrdinalIgnoreCase)) return evt;
            double share = ReadDeflateShare(module, pressureAt(module));
            evt.value = GoneFrom(share);
            ParsekLog.Verbose("Recorder", string.Format(CultureInfo.InvariantCulture,
                "KerBalloon let out: '{0}' pid={1} share={2:F2}", evt.partName, evt.partPersistentId, share));
            return evt;
        }

        private static double ReadDeflateShare(object module, double pressure)
        {
            if (!ModPartMember.TryReadFloat(module, ScaleField, out float scale)
                || !ModPartMember.TryReadFloat(module, MinPressureField, out float minPressure)
                || !ModPartMember.TryReadFloat(module, MaxPressureField, out float maxPressure)
                || !ModPartMember.TryReadFloat(module, MinScaleField, out float minScale)
                || !ModPartMember.TryReadFloat(module, MaxScaleField, out float maxScale)) return double.NaN;
            double full = FullScale(pressure, minPressure, maxPressure, minScale, maxScale);
            return full > 0.0 ? scale / full : double.NaN;
        }

        /// <summary>The air pressure at a live module's part, as the module reads it.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static double LivePressure(object module)
        {
            var live = module as PartModule;
            return live != null && live.part != null
                ? FlightGlobals.getStaticPressure(live.part.transform.position) : double.NaN;
        }
    }
}
