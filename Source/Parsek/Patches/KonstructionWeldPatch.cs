using System;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// One weld by Konstruction (Umbra Space Industries): two docked construction ports are removed and
    /// the parts behind them joined, which looks like a separation (<see cref="JointWeld"/>).
    /// </summary>
    [HarmonyPatch]
    internal static class KonstructionWeldPatch
    {
        internal const string AssemblyName = "Konstruction";
        internal const string TypeName = "Konstruction.ModuleWeldablePort";
        internal const string ModuleName = "ModuleWeldablePort";
        internal const string MethodName = "PerformWeld";
        // Konstruction.WeldingData: A is the ship that stays, B the one that is moved up to it.
        internal const string MovedPart = "LinkedPartB";
        internal const string MovedPort = "DockingPortB";
        internal const string FarPort = "DockingPortA";

        private static PropertyInfo movedPart, movedPort, farPort;

        /// <summary>The weld method with the three parts of its first argument, or null.</summary>
        internal static MethodInfo Resolve(Type module, out PropertyInfo moved, out PropertyInfo port, out PropertyInfo far)
        {
            moved = port = far = null;
            MethodInfo method = module == null ? null : AccessTools.DeclaredMethod(module, MethodName);
            ParameterInfo[] parameters = method?.GetParameters();
            if (parameters == null || parameters.Length == 0) return null;
            moved = PartOf(parameters[0].ParameterType, MovedPart);
            port = PartOf(parameters[0].ParameterType, MovedPort);
            far = PartOf(parameters[0].ParameterType, FarPort);
            return moved != null && port != null && far != null ? method : null;
        }

        private static PropertyInfo PartOf(Type data, string name)
        {
            PropertyInfo property = data.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            return property != null && property.CanRead && property.PropertyType == typeof(Part) ? property : null;
        }

        /// <summary>False without the mod, or when its weld is no longer the known one (said once).</summary>
        static bool Prepare()
        {
            Type module = AccessTools.TypeByName(TypeName);
            if (module == null) return false;
            if (Resolve(module, out movedPart, out movedPort, out farPort) != null) return true;
            ParsekLog.Warn(JointWeld.Tag, "Konstruction is loaded but " + TypeName + "." + MethodName
                + " is not the known one: ships welded at their ports replay as parted");
            return false;
        }

        static MethodBase TargetMethod() => Resolve(AccessTools.TypeByName(TypeName), out _, out _, out _);

        static void Prefix(object __0)
        {
            if (ParsekGameModeGate.CheckInert("KonstructionWeldPatch.Prefix")) return; // S9 game-mode gate
            if (__0 == null) return;
            var moved = movedPart.GetValue(__0, null) as Part;
            var port = movedPort.GetValue(__0, null) as Part;
            var far = farPort.GetValue(__0, null) as Part;
            if (moved == null || port == null || far == null) return;
            JointWeld.BeginWeld(moved, port, far);
        }

        static void Finalizer() => JointWeld.EndWeld();
    }
}
