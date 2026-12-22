using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace Parsek.InGameTests.Spikes.S6
{
    // R0 spike branch only. Keys without a keyboard: the Input.GetKey* calls inside stock's
    // PopupDialog.Update and MenuNavigation.CheckKeyboardInput are swapped for these, so Escape,
    // the arrows and Enter run through stock's own code and no key reaches the owner's desktop.
    internal static class SpikeS6Keys
    {
        private static KeyCode key;
        private static int downFrame = -1;
        internal static int CallsSwapped;

        /// <summary>Down in the next frame, up in the one after.</summary>
        internal static void Press(KeyCode k)
        {
            key = k;
            downFrame = Time.frameCount + 1;
        }

        internal static bool GetKeyDown(KeyCode k) => (k == key && Time.frameCount == downFrame) || Input.GetKeyDown(k);
        internal static bool GetKeyUp(KeyCode k) => (k == key && Time.frameCount == downFrame + 1) || Input.GetKeyUp(k);
        internal static bool GetKey(KeyCode k) => (k == key && Time.frameCount == downFrame) || Input.GetKey(k);

        internal static IEnumerable<CodeInstruction> Swap(IEnumerable<CodeInstruction> code)
        {
            foreach (CodeInstruction i in code)
            {
                var m = i.operand as MethodInfo;
                if (m != null && m.DeclaringType == typeof(Input) && m.GetParameters().Length == 1
                    && m.GetParameters()[0].ParameterType == typeof(KeyCode))
                {
                    MethodInfo ours = AccessTools.Method(typeof(SpikeS6Keys), m.Name, new[] { typeof(KeyCode) });
                    if (ours != null)
                    {
                        CallsSwapped++;
                        i.opcode = OpCodes.Call;
                        i.operand = ours;
                    }
                }
                yield return i;
            }
        }
    }
}
