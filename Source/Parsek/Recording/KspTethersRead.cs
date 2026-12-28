using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Reads the lines and cables of the mod KSP Tethers (1.1.0) by name: its list
    /// <c>TetherRegistry.All</c> is internal, and there is no compile-time reference. Only what holds is
    /// read, not a rope that reels in after its release or one that still looks for its part.
    /// </summary>
    internal static class KspTethersRead
    {
        internal const string AssemblyName = "KSPTethers";
        private const string Tag = "KspTethers";

        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Instance | BindingFlags.Static;

        private static bool looked;
        private static FieldInfo all, ropeLength, localPos, localNormal;
        private static PropertyInfo kind, endA, endB, attached, endPart, endIsKerbal;

        internal static bool Installed
        {
            get
            {
                if (!looked) Bind();
                return all != null;
            }
        }

        /// <summary>Adds what holds now.</summary>
        internal static void ReadInto(List<LiveCable> cables)
        {
            var list = all.GetValue(null) as IList;
            for (int i = 0; list != null && i < list.Count; i++)
            {
                object core = list[i];
                if (core == null || !(bool)attached.GetValue(core, null)) continue;
                object a = endA.GetValue(core, null), b = endB.GetValue(core, null);
                Part partA = endPart.GetValue(a, null) as Part, partB = endPart.GetValue(b, null) as Part;
                if (partA == null || partB == null || partA.vessel == null || partB.vessel == null) continue;
                Vessel shipA = partA.vessel, shipB = partB.vessel;
                cables.Add(new LiveCable
                {
                    mod = CableTrack.KspTethers,
                    line = kind.GetValue(core, null).ToString() == "Kerbal",
                    length = (float)ropeLength.GetValue(core),
                    // As the mod decides it, but for a burn, which bends its rope back.
                    hangs = shipA.LandedOrSplashed || shipB.LandedOrSplashed || shipB.atmDensity > 0.0,
                    shipA = shipA,
                    shipB = shipB,
                    a = EndOf(a, partA),
                    b = EndOf(b, partB),
                });
            }
        }

        /// <summary>The mod can not be read: nothing of it is recorded this session.</summary>
        internal static void GiveUp() => all = null;

        private static CableEnd EndOf(object end, Part part)
        {
            var e = new CableEnd { partPid = part.persistentId, backpack = (bool)endIsKerbal.GetValue(end, null) };
            if (!e.backpack)
            {
                e.pos = (Vector3)localPos.GetValue(end);
                e.normal = (Vector3)localNormal.GetValue(end);
            }
            return e;
        }

        private static void Bind()
        {
            looked = true;
            LoadedMod mod = LoadedMods.Find(AssemblyName);
            if (mod?.assembly == null) return;
            Type registry = mod.assembly.GetType("KSPTethers.TetherRegistry");
            Type core = mod.assembly.GetType("KSPTethers.TetherCore");
            Type end = mod.assembly.GetType("KSPTethers.TetherEnd");
            kind = core?.GetProperty("Kind", Members);
            endA = core?.GetProperty("A", Members);
            endB = core?.GetProperty("B", Members);
            attached = core?.GetProperty("Attached", Members);
            ropeLength = core?.GetField("RopeLength", Members);
            endPart = end?.GetProperty("Part", Members);
            endIsKerbal = end?.GetProperty("IsKerbal", Members);
            localPos = end?.GetField("LocalPos", Members);
            localNormal = end?.GetField("LocalNormal", Members);
            FieldInfo list = registry?.GetField("All", Members);
            if (list == null || kind == null || endA == null || endB == null || attached == null || ropeLength == null
                || endPart == null || endIsKerbal == null || localPos == null || localNormal == null)
            {
                ParsekLog.Warn(Tag, "KSP Tethers is installed but its lines and cables can not be read; they are not recorded");
                return;
            }
            all = list;
            ParsekLog.Info(Tag, "KSP Tethers found: lines and cables are recorded");
        }
    }
}
