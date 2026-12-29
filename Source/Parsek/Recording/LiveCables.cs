using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>One line or cable of a mod as it hangs in the game now.</summary>
    internal struct LiveCable
    {
        internal string mod;
        internal bool line;
        internal float length;
        internal bool hangs;
        internal Vessel shipA, shipB;
        internal CableEnd a, b;
        /// <summary>See <see cref="CableState.look"/>: the part at end A.</summary>
        internal string look;

        /// <summary>As the recording of one of its two ships says it.</summary>
        internal CableState SeenFrom(bool fromA)
        {
            Vessel far = fromA ? shipB : shipA;
            return new CableState
            {
                mod = mod,
                line = line,
                length = length,
                hangs = hangs,
                near = fromA ? a : b,
                far = fromA ? b : a,
                look = look,
                lookIsFar = look != null && !fromA,
                farShipPid = far.persistentId,
                farShipGuid = far.id != Guid.Empty ? VesselLaunchIdentity.LaunchGuidToText(far.id) : null,
            };
        }
    }

    /// <summary>The lines, cables and pipes of all mods that hang now. Both recorders share one read.</summary>
    internal static class LiveCables
    {
        /// <summary>The mods are read again after this much game time.</summary>
        internal const double ReadIntervalSeconds = 0.1;

        private static readonly List<LiveCable> cables = new List<LiveCable>();
        private static double readUT = double.NaN;
        private static int reads;

        internal static bool Installed => KspTethersRead.Installed | KasRead.Installed;

        /// <param name="read">Another number whenever the mods were read again.</param>
        internal static List<LiveCable> At(double ut, out int read)
        {
            // A UT before the last read is a rewind or another save.
            if (!(ut >= readUT && ut - readUT < ReadIntervalSeconds))
            {
                readUT = ut;
                reads++;
                cables.Clear();
                if (KspTethersRead.Installed) Read(KspTethersRead.ReadInto, KspTethersRead.GiveUp, "KSP Tethers");
                if (KasRead.Installed) Read(KasRead.ReadInto, KasRead.GiveUp, "KAS");
            }
            read = reads;
            return cables;
        }

        private static void Read(Action<List<LiveCable>> read, Action giveUp, string mod)
        {
            int before = cables.Count;
            try
            {
                read(cables);
            }
            catch (Exception ex)
            {
                cables.RemoveRange(before, cables.Count - before);
                giveUp();
                ParsekLog.Warn("LiveCables", $"Cables of {mod} can not be read: {ex.GetType().Name}: {ex.Message}; not recorded this session");
            }
        }
    }
}
