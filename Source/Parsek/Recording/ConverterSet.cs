using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Which converters of a part run (a stock drill has three, an ISRU four), as one number: bit n is
    /// the part's n-th <c>BaseConverter</c>. Carried by <see cref="PartEventType.ConvertersChanged"/> and
    /// by the ConverterActivated that a recording starts with, where 0 means it was written by a build
    /// that did not record the changes.
    /// </summary>
    internal static class ConverterSet
    {
        /// <summary>An event's value is a float, which holds whole numbers of this many bits exactly.</summary>
        internal const int MaxConverters = 24;

        /// <summary>The converters of the part that run now, 0 for none.</summary>
        internal static int Read(Part p)
        {
            if (p?.Modules == null) return 0;
            int running = 0, index = 0;
            for (int m = 0; m < p.Modules.Count && index < MaxConverters; m++)
            {
                if (!(p.Modules[m] is BaseConverter converter)) continue;
                if (converter != null && converter.IsActivated) running |= 1 << index;
                index++;
            }
            return running;
        }

        /// <summary>
        /// Pure: the event for a part that ran before this poll and still runs, or null when the same
        /// converters run. <paramref name="known"/> is brought up to date; a running part it does not
        /// name yet is noted without an event.
        /// </summary>
        internal static PartEvent? CheckChange(
            uint partPersistentId, string partName, int running, Dictionary<uint, int> known, double ut)
        {
            if (running == 0)
            {
                known.Remove(partPersistentId);
                return null;
            }
            bool changed = known.TryGetValue(partPersistentId, out int before) && before != running;
            known[partPersistentId] = running;
            if (!changed) return null;
            return new PartEvent
            {
                ut = ut,
                partPersistentId = partPersistentId,
                eventType = PartEventType.ConvertersChanged,
                partName = partName,
                value = running
            };
        }

        /// <summary>The value of the ConverterActivated a recording starts with.</summary>
        internal static float SeedValue(Dictionary<uint, int> known, uint partPersistentId)
            => known != null && known.TryGetValue(partPersistentId, out int running) ? running : 0f;
    }
}
