using System;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// The glue of the mod Kaboom! (zer0Kerbal): the part it blows up, or two docked ports, go and the
    /// parts on both sides are joined, which looks like a separation (<see cref="JointWeld"/>). Without
    /// glue the mod only calls stock's <c>Part.explode</c>, which needs nothing here.
    /// </summary>
    [HarmonyPatch]
    internal static class KaboomWeldPatch
    {
        internal const string AssemblyName = "Kaboom";
        internal const string TypeName = "Kaboom.Welding";
        internal const string MethodName = KonstructionWeldPatch.MethodName;
        // Kaboom.WeldingData has Konstruction's parts and this one: the ordinary part that goes, or null.
        internal const string GluedPart = "KaboomGluedPart";

        private static PropertyInfo movedPart, movedPort, gluedPart;

        /// <summary>The weld method with the three parts of its first argument, or null.</summary>
        internal static MethodInfo Resolve(Type welding, out PropertyInfo moved, out PropertyInfo port,
            out PropertyInfo glued)
        {
            MethodInfo method = KonstructionWeldPatch.Resolve(welding, out moved, out port);
            glued = method == null ? null
                : KonstructionWeldPatch.PartOf(method.GetParameters()[0].ParameterType, GluedPart);
            return glued != null ? method : null;
        }

        /// <summary>False without the mod, or when its weld is no longer the known one (said once).</summary>
        static bool Prepare()
        {
            Type welding = AccessTools.TypeByName(TypeName);
            if (welding == null) return false;
            if (Resolve(welding, out movedPart, out movedPort, out gluedPart) != null) return true;
            ParsekLog.Warn(JointWeld.Tag, "Kaboom! is loaded but " + TypeName + "." + MethodName
                + " is not the known one: ships glued by it replay as parted");
            return false;
        }

        static MethodBase TargetMethod() => Resolve(AccessTools.TypeByName(TypeName), out _, out _, out _);

        static void Prefix(object __0)
        {
            if (ParsekGameModeGate.CheckInert("KaboomWeldPatch.Prefix")) return; // S9 game-mode gate
            if (__0 == null) return;
            var moved = movedPart.GetValue(__0, null) as Part;
            var removed = (gluedPart.GetValue(__0, null) ?? movedPort.GetValue(__0, null)) as Part;
            if (moved == null || removed == null) return;
            JointWeld.BeginWeld(moved, removed);
        }

        static void Finalizer() => JointWeld.EndWeld();
    }
}
