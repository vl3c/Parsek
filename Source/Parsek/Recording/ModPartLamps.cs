using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The numbered lamps of a part: those recorded beside, or instead of, its stock lamp.
    /// LightOn / LightOff carry the lamp in <c>moduleIndex</c>. Number 0 is the lamp every recording
    /// has: the part's first ModuleLight, else its first toggleable ModuleColorChanger, whose value is
    /// never read. A module with a <see cref="ModPartStateFamily.Lamp"/> row in
    /// <see cref="ModPartModuleTable"/> that is not that one is numbered by its place among the part's
    /// modules, from 1 up, so a row added later moves no number.
    /// </summary>
    internal static class ModPartLamps
    {
        /// <summary>Pure: the number of the lamp module at this index.</summary>
        internal static int Number(int moduleIndex) => moduleIndex + 1;

        /// <summary>The index of the module recorded as lamp 0, by the light poll's own rule
        /// (<see cref="PartStatePoller.PollLights"/>); -1 for none.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int StockLampIndex(Part p)
        {
            int colorChanger = -1;
            for (int m = 0; p != null && p.Modules != null && m < p.Modules.Count; m++)
            {
                if (p.Modules[m] is ModuleLight) return m;
                if (colorChanger < 0 && p.Modules[m] is ModuleColorChanger changer && changer.toggleInFlight)
                    colorChanger = m;
            }
            return colorChanger;
        }

        /// <summary>The number a saved part lists its lamp 0 under, when that module has a Lamp row; 0 for none.</summary>
        internal static int StockModLamp(Part p)
        {
            int index = StockLampIndex(p);
            return index >= 0 && IsLampModule(p.Modules[index].moduleName, p.partInfo?.name) ? Number(index) : 0;
        }

        /// <summary>Pure: whether a module of this name has a Lamp row on this part.</summary>
        internal static bool IsLampModule(string moduleName, string partName)
            => ModPartModuleTable.TryGetRow(moduleName, ModPartStateFamily.Lamp, out ModPartModuleRow row)
                && row.IsLampOf(partName);

        /// <summary>Pure: what a lit lamp's LightOn carries: the state itself where that is a number (the
        /// flash pattern of an Aviation Lights lamp), else 0.</summary>
        internal static float Value(ModPartModuleRow row, string raw)
            => row.numericState && float.TryParse(raw, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out float value) ? value : 0f;

        /// <summary>One reading of a lamp's module against its last state.</summary>
        internal static PartEvent? Check(
            ModPartModuleEntry e, string partName, Dictionary<ulong, float> lamps, double ut)
        {
            string raw = e.state?.ReadText(e.module);
            return CheckTransition(e.row.Classify(raw), Value(e.row, raw), e.part.persistentId,
                Number(e.moduleIndex), partName, lamps, ut);
        }

        /// <summary>
        /// Pure over the lamps: the event a reading writes, if any. A lit lamp whose value changes
        /// (another flash pattern) writes another LightOn.
        /// </summary>
        internal static PartEvent? CheckTransition(
            ModPartStateRead read, float value, uint pid, int lamp, string partName,
            Dictionary<ulong, float> lamps, double ut)
        {
            if (lamps == null || (read != ModPartStateRead.On && read != ModPartStateRead.Off)) return null;
            ulong key = FlightRecorder.EncodeEngineKey(pid, lamp);
            bool was = lamps.TryGetValue(key, out float last);
            bool on = read == ModPartStateRead.On;
            if (on ? was && last == value : !was) return null;
            var evt = new PartEvent
            {
                ut = ut, partPersistentId = pid, partName = partName, moduleIndex = lamp,
                eventType = on ? PartEventType.LightOn : PartEventType.LightOff, value = on ? value : 0f,
            };
            SetRecorded(lamps, evt);
            return evt;
        }

        /// <summary>Takes a numbered lamp's recorded event into the lamps.</summary>
        internal static void SetRecorded(Dictionary<ulong, float> lamps, PartEvent evt)
        {
            ulong key = FlightRecorder.EncodeEngineKey(evt.partPersistentId, evt.moduleIndex);
            if (evt.eventType == PartEventType.LightOn) lamps[key] = evt.value;
            else lamps.Remove(key);
        }

        /// <summary>Pure: the lamps switched across a span nobody polled, in key order.</summary>
        internal static void Diff(Dictionary<ulong, float> before, Dictionary<ulong, float> after,
            Action<uint, int, PartEventType, float> emit)
        {
            var keys = new SortedSet<ulong>();
            if (before != null) keys.UnionWith(before.Keys);
            if (after != null) keys.UnionWith(after.Keys);
            foreach (ulong key in keys)
            {
                float was = 0f, now = 0f;
                bool wasOn = before != null && before.TryGetValue(key, out was);
                bool isOn = after != null && after.TryGetValue(key, out now);
                if (wasOn == isOn && was == now) continue;
                FlightRecorder.DecodeEngineKey(key, out uint pid, out int lamp);
                emit(pid, lamp, isOn ? PartEventType.LightOn : PartEventType.LightOff, isOn ? now : 0f);
            }
        }
    }
}
