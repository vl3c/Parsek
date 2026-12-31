using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The helmet and neck ring of a kerbal outside a ship (design: docs/parsek-flight-recorder-design.md
    /// section 4.16), as the number a <see cref="PartEventType.KerbalHelmetSet"/> event carries. Stock
    /// (<c>KerbalEVA.ToggleHelmetAndNeckRing</c>, KSP 1.12.5, decompiled) draws the ring while either of the
    /// two is on, so the number says what is drawn: with the helmet on, always both.
    /// </summary>
    internal static class KerbalHelmet
    {
        internal const int None = 0, RingOnly = 1, On = 3;
        private const int HelmetBit = 2, RingBit = 1;

        internal static int Encode(bool helmet, bool ring) => helmet ? On : ring ? RingOnly : None;
        internal static bool ShowsHelmet(int look) => (look & HelmetBit) != 0;
        internal static bool ShowsRing(int look) => (look & (HelmetBit | RingBit)) != 0;

        /// <summary>What the kerbal's saved module says; null when it holds no word about the helmet.</summary>
        internal static int? FromSaved(ConfigNode kerbalModule)
        {
            if (!bool.TryParse(kerbalModule.GetValue("isHelmetEnabled")?.Trim(), out bool helmet)) return null;
            bool ring = !bool.TryParse(kerbalModule.GetValue("isNeckRingEnabled")?.Trim(), out bool saved) || saved;
            return Encode(helmet, ring);
        }

        /// <summary>
        /// Pure: the event to append at this poll, or null. The first poll of a recording writes a look
        /// other than the helmet on, which is what every replay starts from unless its snapshot says so.
        /// </summary>
        internal static PartEvent? Track(uint pid, string partName, int now, double ut, Dictionary<uint, int> looks)
        {
            if (!looks.TryGetValue(pid, out int was)) was = On;
            looks[pid] = now;
            if (now == was) return null;
            return new PartEvent
            {
                ut = ut, partPersistentId = pid, eventType = PartEventType.KerbalHelmetSet, partName = partName, value = now,
            };
        }

        /// <summary>Reads a kerbal, on foot or in a command seat, and appends the change, if any.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Poll(KerbalEVA kerbal, Part p, double ut, Dictionary<uint, int> looks,
            List<PartEvent> events, string logTag)
        {
            if (looks == null || kerbal.helmetTransform == null) return;
            EvaMotionPoll.ReadHelmet(kerbal, out bool helmet, out bool ring);
            PartEvent? evt = Track(p.persistentId, p.partInfo?.name ?? "unknown", Encode(helmet, ring), ut, looks);
            if (!evt.HasValue) return;
            events.Add(evt.Value);
            int look = (int)evt.Value.value;
            ParsekLog.Verbose(logTag, string.Format(CultureInfo.InvariantCulture,
                "Part event: KerbalHelmetSet '{0}' pid={1} helmet={2} ring={3} ut={4:F2}",
                evt.Value.partName, evt.Value.partPersistentId, ShowsHelmet(look), ShowsRing(look), ut));
        }
    }
}
