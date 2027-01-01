using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace Parsek
{
    /// <summary>Runs <see cref="ListWindowWarmUp"/> once, at the first main menu.</summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class ListWindowWarmUpAddon : MonoBehaviour
    {
        private void Start()
        {
            ListWindowWarmUp.Run();
        }
    }

    /// <summary>
    /// Has the code behind the Recordings and Missions tabs compiled before a player opens them. The
    /// runtime compiles a method when it is first called, so the first mission of the first opened tab
    /// took 60 times as long as each one after it, and the game stood still for about 0.1 s. At the main
    /// menu that time is not noticed. No method is called here, only compiled; that can run the static
    /// initialisers of the types it reads, so none of these may need a loaded game.
    /// </summary>
    internal static class ListWindowWarmUp
    {
        private const string Tag = "UI";

        private const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public
            | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        /// <summary>The types whose methods a first draw of the two tabs calls; the types nested in them
        /// (rows, lambdas) come along.</summary>
        internal static readonly Type[] Types =
        {
            typeof(RecordingsTableUI), typeof(MissionsWindowUI),
            typeof(VisibleRowWindow), typeof(VisibleRowList), typeof(OpenAtLastBlock), typeof(FirstDrawLines),
            typeof(KeptRowTexts), typeof(KeptLabels), typeof(KeptGUILayout), typeof(TreeCaret),
            typeof(StructureListWindowUI),
            typeof(MissionStructureBuilder), typeof(MissionThroughLineBuilder), typeof(MissionCompositionBuilder),
            typeof(MissionVesselRowBuilder), typeof(MissionVesselNaming), typeof(MissionCountingFlight),
            typeof(MissionCountingRows), typeof(MissionPresentation), typeof(MissionEventDigest),
            typeof(MissionChapters), typeof(DockEventGraph), typeof(MissionCrossTreeDock),
            typeof(MissionIntervalSelection), typeof(MissionProfileBuilder), typeof(MissionProfileLineBuilder),
            typeof(MissionPhaseAnalyzer), typeof(RecordingSections), typeof(RecordingSectionGrouping),
            typeof(RecordingSectionCache), typeof(UnfinishedFlightsGroup), typeof(VesselIdentity),
            typeof(VesselLaunchIdentity), typeof(ParsekTimeFormat), typeof(GameCalendar),
        };

        /// <summary>Compiles them and writes one line. A method that will not compile is counted and left for its first call.</summary>
        internal static void Run() => Run(Types);

        internal static (int Compiled, int Failed) Run(IEnumerable<Type> types)
        {
            var watch = Stopwatch.StartNew();
            int compiled = 0, failed = 0;
            string firstFailure = null;
            foreach (Type type in types)
            {
                foreach (MethodBase method in MethodsOf(type))
                {
                    try
                    {
                        if (method.MethodHandle.GetFunctionPointer() != IntPtr.Zero)
                            compiled++;
                    }
                    catch (Exception ex)
                    {
                        // Left for the first call, as every method was before.
                        failed++;
                        firstFailure = firstFailure
                            ?? $"{method.DeclaringType?.Name}.{method.Name}: {ex.GetType().Name} {ex.Message}";
                    }
                }
            }
            ParsekLog.Info(Tag, "List windows compiled ahead: methods=" + compiled.ToString(CultureInfo.InvariantCulture)
                + " failed=" + failed.ToString(CultureInfo.InvariantCulture)
                + " ms=" + watch.Elapsed.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture)
                + (firstFailure != null ? " first failure " + firstFailure : ""));
            return (compiled, failed);
        }

        /// <summary>The methods and constructors a type and the types nested in it declare, without the
        /// generic ones (compiled for each use) and those with no body. A static constructor is left out:
        /// asking for it is not what runs it.</summary>
        internal static IEnumerable<MethodBase> MethodsOf(Type type)
        {
            if (type.ContainsGenericParameters)
                yield break;
            foreach (MethodInfo method in type.GetMethods(Declared))
                if (!method.IsAbstract && !method.ContainsGenericParameters)
                    yield return method;
            foreach (ConstructorInfo made in type.GetConstructors(Declared))
                if (!made.IsStatic)
                    yield return made;
            foreach (Type nested in type.GetNestedTypes(Declared))
                foreach (MethodBase method in MethodsOf(nested))
                    yield return method;
        }
    }
}
