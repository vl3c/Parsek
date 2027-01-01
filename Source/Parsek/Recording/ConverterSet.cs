using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Which converters of a part run (a stock drill has three, an ISRU four), as one number: bit n is
    /// the part's n-th <c>BaseConverter</c>. Carried by <see cref="PartEventType.ConvertersChanged"/> and
    /// by the ConverterActivated that a recording starts with, where 0 means it was written by a build
    /// that did not record the changes.
    ///
    /// <para>A converter event below zero says that nobody switched the converter: it stopped, or came
    /// on, in its own step (<see cref="ConverterOwnSwitch"/>). Zero or more says only that Parsek did not
    /// see that, so the event counts as the player's; every event of an older build reads so.</para>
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

        /// <summary>The converters of the part that stand as they do because they switched themselves,
        /// numbered as in <see cref="Read"/>.</summary>
        internal static int ReadSwitchedByThemselves(Part p)
        {
            if (p?.Modules == null) return 0;
            int own = 0, index = 0;
            for (int m = 0; m < p.Modules.Count && index < MaxConverters; m++)
            {
                if (!(p.Modules[m] is BaseConverter converter)) continue;
                if (converter != null && ConverterOwnSwitch.StandsByItself(converter)) own |= 1 << index;
                index++;
            }
            return own;
        }

        /// <summary>For the log: what the status lines of the converters in <paramref name="changed"/> said
        /// when they switched themselves, numbered as in <see cref="Read"/>.</summary>
        internal static string DescribeSwitchedByThemselves(Part p, int changed)
        {
            string said = "";
            int index = 0;
            for (int m = 0; m < p.Modules.Count && index < MaxConverters; m++)
            {
                if (!(p.Modules[m] is BaseConverter converter)) continue;
                if ((changed & (1 << index)) != 0)
                    said += (said.Length > 0 ? " | " : "") + ConverterOwnSwitch.StatusWhenSwitched(converter);
                index++;
            }
            return $" by-itself status='{said}'";
        }

        /// <summary>Pure: every converter that differs between the two sets switched itself.</summary>
        internal static bool AllSwitchedThemselves(int before, int running, int byThemselves)
        {
            int changed = before ^ running;
            return changed != 0 && (changed & ~byThemselves) == 0;
        }

        /// <summary>Pure: the same event, marked as nobody's doing. A stop has no set to carry, so 1 stands
        /// for it.</summary>
        internal static PartEvent MarkSwitchedThemselves(PartEvent evt, int running)
        {
            evt.value = -(running != 0 ? running : 1);
            return evt;
        }

        /// <summary>Pure: a converter event that says nobody switched the converter.</summary>
        internal static bool SwitchedThemselves(PartEvent evt)
            => evt.value < 0f
                && (evt.eventType == PartEventType.ConverterActivated
                    || evt.eventType == PartEventType.ConverterDeactivated
                    || evt.eventType == PartEventType.ConvertersChanged);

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
