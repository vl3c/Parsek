using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Parsek.Patches
{
    /// <summary>
    /// The player's own kerbals outside wear the look's color where stock's suit does not show it (design 7.4).
    /// Stock (<c>KerbalEVA.SetDefaultTextures</c>, decompiled, KSP 1.12.5) puts the named suit on the
    /// materials of helmet, body and neck ring each time a kerbal goes outside or is loaded there, and never
    /// sets their color. Without a running race <see cref="RaceLooks.Active"/> is null and stock runs untouched.
    /// </summary>
    [HarmonyPatch]
    internal static class RaceSuitDyePatch
    {
        internal static MethodBase TargetMethod()
        {
            MethodBase target = AccessTools.Method(typeof(KerbalEVA), "SetDefaultTextures",
                new[] { typeof(ProtoCrewMember), typeof(Material), typeof(Material), typeof(Material) });
            if (target == null)
                ParsekLog.Warn("RaceLooks", "KerbalEVA.SetDefaultTextures not found - own suits keep stock's color");
            return target;
        }

        internal static void Postfix(ProtoCrewMember pCrew, Material helmetMaterial, Material bodyMaterial, Material neckringMaterial)
        {
            RaceLooks.Active?.DyeOutside(pCrew, helmetMaterial, bodyMaterial, neckringMaterial);
        }
    }
}
