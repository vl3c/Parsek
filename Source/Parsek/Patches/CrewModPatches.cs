using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// The crew mods whose own methods Parsek knows, found by type name so there is no compile-time
    /// reference (todo CREW-MANIFEST-SKIPS-THE-KERBAL-RULES). They call
    /// <c>Part.AddCrewmember</c> / <c>RemoveCrewmember</c> and the <c>ProtoCrewMember</c> setters
    /// themselves, so none of the stock controls Parsek guards is on their path. Shapes read from the
    /// source of Crew Manifest 6.5.2 (docs/dev/mod-compatibility-notes.md, "Crew Manifest").
    ///
    /// <para>A held or lost kerbal is refused at the mod's method, never at
    /// <c>Part.AddCrewmember</c>: by then he has left his seat and would be lost from the ship.</para>
    /// </summary>
    internal static class CrewModCompat
    {
        internal const string Tag = ModCrewScope.Tag;

        /// <summary>One method of a mod, by type, name and arguments.</summary>
        internal sealed class Method
        {
            internal readonly string TypeName;
            internal readonly string Name;
            internal readonly Type[] Args;
            /// <summary>It takes a kerbal out of one part and puts him in another.</summary>
            internal readonly bool Moves;

            internal Method(string typeName, string name, bool moves, params Type[] args)
            {
                TypeName = typeName;
                Name = name;
                Moves = moves;
                Args = args;
            }

            internal MethodInfo Resolve(Type type)
            {
                return type != null ? AccessTools.DeclaredMethod(type, Name, Args) : null;
            }
        }

        internal const string CrewManifest = "Crew Manifest";
        private const string Controller = "CrewManifest.ManifestController";
        internal const string EditorTypeName = "CrewManifest.KerbalModel";

        /// <summary>Crew Manifest's methods that change the crew or the roster.</summary>
        internal static readonly Method[] CrewManifestScopes =
        {
            new Method(Controller, "AddCrew", false, typeof(int), typeof(Part), typeof(bool)),
            new Method(Controller, "FillVessel", false),
            new Method(Controller, "RemoveCrew", false, typeof(ProtoCrewMember), typeof(Part), typeof(bool)),
            new Method(Controller, "EmptyVessel", false),
            new Method(Controller, "MoveKerbal", true, typeof(Part), typeof(Part), typeof(ProtoCrewMember)),
            new Method(EditorTypeName, "SubmitChanges", false),
        };

        /// <summary>The roster's Add: the kerbal is second.</summary>
        internal static readonly Method CrewManifestAdd =
            new Method(Controller, "AddCrew", false, typeof(Part), typeof(ProtoCrewMember), typeof(bool));

        /// <summary>The Transfer window's Out: the source part, the target part, the kerbal.</summary>
        internal static readonly Method CrewManifestMove = CrewManifestScopes[4];

        /// <summary>The roster editor's Apply.</summary>
        internal static readonly Method CrewManifestEdit = CrewManifestScopes[5];

        internal static bool IsCrewManifestLoaded => AccessTools.TypeByName(Controller) != null;

        /// <summary>The mod's methods that <paramref name="methods"/> names;
        /// <paramref name="missing"/> gets the names it does not have.</summary>
        internal static List<MethodBase> Resolve(
            IEnumerable<Method> methods, Func<string, Type> typeByName, List<string> missing)
        {
            var found = new List<MethodBase>();
            foreach (Method method in methods)
            {
                MethodInfo info = method.Resolve(typeByName(method.TypeName));
                if (info != null) found.Add(info);
                else missing.Add(method.TypeName + "." + method.Name);
            }
            return found;
        }

        /// <summary><see cref="Resolve"/> on the loaded mod, with one line for what it lacks.</summary>
        internal static List<MethodBase> ResolveLoaded(string consequence, params Method[] methods)
        {
            var missing = new List<string>();
            List<MethodBase> found = Resolve(methods, AccessTools.TypeByName, missing);
            if (missing.Count > 0)
                ParsekLog.Warn(Tag, CrewManifest + " has another shape than the version read, not found: "
                    + string.Join(", ", missing.ToArray()) + " - " + consequence);
            return found;
        }

        /// <summary>Test seam: true makes a kerbal read as named by the timeline. Null in
        /// production (the ledger).</summary>
        internal static Func<string, bool> OnTimelineProviderForTesting;

        /// <summary>Is this kerbal one no mod may seat now: held by a committed flight, or lost?
        /// The crew dialog's own rule.</summary>
        internal static bool IsSeatRefused(string kerbalName)
        {
            Func<string, bool> seam = StockUiFlightCrewDecoration.HeldKerbalProviderForTesting;
            return seam != null ? seam(kerbalName) : StockUiCrewDialogDecoration.IsAssignmentRefused(kerbalName);
        }

        /// <summary>
        /// Does the timeline know this kerbal by his name: a committed flight or a stand-in's place
        /// (<see cref="KerbalsModule.ShouldBlockDismissal"/>), a hire row, or the flight being
        /// recorded now? Under another name he
        /// would be free although he is held, and a rewind would bring him back a second time.
        /// </summary>
        internal static bool IsOnTimeline(string kerbalName)
        {
            if (string.IsNullOrEmpty(kerbalName)) return false;
            if (OnTimelineProviderForTesting != null) return OnTimelineProviderForTesting(kerbalName);
            KerbalsModule kerbals = LedgerOrchestrator.Kerbals;
            return (kerbals != null && kerbals.ShouldBlockDismissal(kerbalName))
                || HasHireRow(EffectiveState.ComputeELS(), kerbalName)
                || IsNamedByRecordings(RecordedNow(), kerbalName);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IEnumerable<Recording> RecordedNow()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            RecordingTree tree = flight != null ? flight.ActiveTreeForSerialization : null;
            return tree != null ? tree.Recordings.Values : null;
        }

        /// <summary>Pure: did this kerbal start one of these recordings aboard, or was he taken out of
        /// its ship?</summary>
        internal static bool IsNamedByRecordings(IEnumerable<Recording> recordings, string kerbalName)
        {
            if (recordings == null) return false;
            foreach (Recording rec in recordings)
                if (rec != null && (CrewTakenOutList.Contains(rec.CrewTakenOutAlive, kerbalName)
                    || VesselSnapshotOps.ExtractCrewNamesFromSnapshot(rec.GhostVisualSnapshot).Contains(kerbalName)))
                    return true;
            return false;
        }

        /// <summary>Pure: does a hire row name this kerbal?</summary>
        internal static bool HasHireRow(IReadOnlyList<GameAction> actions, string kerbalName)
        {
            for (int i = 0; actions != null && i < actions.Count; i++)
            {
                GameAction a = actions[i];
                if (a != null && a.Type == GameActionType.KerbalHire
                    && string.Equals(a.KerbalName, kerbalName, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        /// <summary>Pure: the line the mod shows above the sliders when Apply is refused, or null
        /// when it may go ahead: a new kerbal, one the timeline does not name, or an edit that keeps
        /// both his name and his type.</summary>
        internal static string DescribeEditRefusal(string name, string newName,
            ProtoCrewMember.KerbalType type, ProtoCrewMember.KerbalType newType, bool isNew, Func<string, bool> onTimeline)
        {
            if (isNew || (string.Equals(name, newName, StringComparison.Ordinal) && type == newType)) return null;
            return onTimeline(name)
                ? "Your timeline needs " + name + ": the name and type can't change."
                : null;
        }
    }

    /// <summary>
    /// Opens a <see cref="ModCrewScope"/> around each of the mod's methods that change the crew or the
    /// roster. When the outermost ends, the kerbals the mod made are filed and the recorded ship's crew
    /// is looked at on the next frame (<see cref="CrewTakenOutTracker"/>): the mod tells stock nothing.
    /// </summary>
    [HarmonyPatch]
    internal static class CrewModScopePatch
    {
        private static readonly HashSet<MethodBase> Moves = new HashSet<MethodBase>();

        static bool Prepare() => CrewModCompat.IsCrewManifestLoaded;

        static IEnumerable<MethodBase> TargetMethods()
        {
            List<MethodBase> found = CrewModCompat.ResolveLoaded(
                "kerbals it makes may be missing after a rewind, and Fill Vessel may seat a held one",
                CrewModCompat.CrewManifestScopes);
            foreach (MethodBase method in CrewModCompat.Resolve(
                new[] { CrewModCompat.CrewManifestMove }, AccessTools.TypeByName, new List<string>()))
                Moves.Add(method);
            ParsekLog.Info(CrewModCompat.Tag, CrewModCompat.CrewManifest + " found: crew scope on "
                + found.Count + " of " + CrewModCompat.CrewManifestScopes.Length + " method(s)");
            return found;
        }

        static void Prefix(MethodBase __originalMethod, out bool __state)
        {
            __state = false;
            if (ParsekGameModeGate.CheckInert("CrewModScopePatch.Prefix")) return; // S9 game-mode gate
            ModCrewScope.Open(CrewModCompat.CrewManifest, Moves.Contains(__originalMethod));
            __state = true;
        }

        static void Finalizer(MethodBase __originalMethod, bool __state)
        {
            if (!__state) return;
            List<ProtoCrewMember> made = ModCrewScope.Close(Moves.Contains(__originalMethod), out string mod);
            if (made == null) return;
            try
            {
                if (made.Count > 0)
                    ModCrewScope.FileMade(mod, made, Planetarium.GetUniversalTime());
                RequestTakenOutCheck();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(CrewModCompat.Tag, "Filing the crew change of " + mod + " failed: "
                    + ex.GetType().Name + ": " + ex.Message);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RequestTakenOutCheck()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight != null) flight.crewTakenOut?.RequestCheck();
        }
    }

    /// <summary>The roster's Add refuses a kerbal the crew dialog refuses, with the same dialog.</summary>
    [HarmonyPatch]
    internal static class CrewModAddPatch
    {
        static bool Prepare() => CrewModCompat.IsCrewManifestLoaded;

        static IEnumerable<MethodBase> TargetMethods() => CrewModCompat.ResolveLoaded(
            "its Add seats a held kerbal", CrewModCompat.CrewManifestAdd);

        [HarmonyPriority(Priority.First)]
        static bool Prefix(ProtoCrewMember __1)
        {
            if (ParsekGameModeGate.CheckInert("CrewModAddPatch.Prefix")) return true; // S9 game-mode gate
            if (__1 == null || ModCrewScope.IsMoving) return true;
            if (!CrewModCompat.IsSeatRefused(__1.name)) return true;
            StockUiCrewDialogDecoration.RefuseAssignment(__1.name, "the mod's Add (" + CrewModCompat.CrewManifest + ")");
            return false;
        }
    }

    /// <summary>The Transfer window's Out refuses a kerbal stock's Transfer refuses.</summary>
    [HarmonyPatch]
    internal static class CrewModMovePatch
    {
        static bool Prepare() => CrewModCompat.IsCrewManifestLoaded;

        static IEnumerable<MethodBase> TargetMethods() => CrewModCompat.ResolveLoaded(
            "its Transfer moves a held kerbal", CrewModCompat.CrewManifestMove);

        [HarmonyPriority(Priority.First)]
        static bool Prefix(Part __0, ProtoCrewMember __2)
        {
            if (ParsekGameModeGate.CheckInert("CrewModMovePatch.Prefix")) return true; // S9 game-mode gate
            return StockUiFlightCrewDecoration.ShouldAllowTransfer(
                __2, __0, "the mod's transfer (" + CrewModCompat.CrewManifest + ")");
        }
    }

    /// <summary>
    /// The roster editor's Apply refuses a new name or type for a kerbal the timeline knows by name.
    /// The mod's method returns the line it shows in red under the name field, so the refusal is
    /// given there. An edit of his courage, stupidity or looks goes ahead.
    /// </summary>
    [HarmonyPatch]
    internal static class CrewModEditPatch
    {
        private static readonly Type Editor = AccessTools.TypeByName(CrewModCompat.EditorTypeName);
        private static readonly EditorFields Fields = new EditorFields(Editor);

        /// <summary>Where the mod's editor keeps what the player typed.</summary>
        internal sealed class EditorFields
        {
            private readonly PropertyInfo kerbal;
            private readonly PropertyInfo isNew;
            private readonly FieldInfo name;
            private readonly FieldInfo type;

            internal EditorFields(Type editor)
            {
                if (editor == null) return;
                kerbal = AccessTools.DeclaredProperty(editor, "Kerbal");
                isNew = AccessTools.DeclaredProperty(editor, "IsNew");
                name = AccessTools.DeclaredField(editor, "Name");
                type = AccessTools.DeclaredField(editor, "Type");
            }

            internal bool CanRead => kerbal?.PropertyType == typeof(ProtoCrewMember)
                && isNew?.PropertyType == typeof(bool) && name?.FieldType == typeof(string)
                && type?.FieldType == typeof(ProtoCrewMember.KerbalType);

            internal string DescribeRefusal(object editor, Func<string, bool> onTimeline)
            {
                var edited = (ProtoCrewMember)kerbal.GetValue(editor, null);
                if (edited == null) return null;
                return CrewModCompat.DescribeEditRefusal(edited.name, (string)name.GetValue(editor), edited.type,
                    (ProtoCrewMember.KerbalType)type.GetValue(editor), (bool)isNew.GetValue(editor, null), onTimeline);
            }
        }

        static bool Prepare(MethodBase original)
        {
            if (Editor == null) return false;
            if (Fields.CanRead) return true;
            if (original == null)
                ParsekLog.Warn(CrewModCompat.Tag, CrewModCompat.CrewManifest
                    + " keeps its roster edit in another place than the version read: a held kerbal can be renamed");
            return false;
        }

        static IEnumerable<MethodBase> TargetMethods() => CrewModCompat.ResolveLoaded(
            "a held kerbal can be renamed", CrewModCompat.CrewManifestEdit);

        [HarmonyPriority(Priority.First)]
        static bool Prefix(object __instance, ref string __result)
        {
            if (ParsekGameModeGate.CheckInert("CrewModEditPatch.Prefix")) return true; // S9 game-mode gate
            string refusal = Fields.DescribeRefusal(__instance, CrewModCompat.IsOnTimeline);
            if (refusal == null) return true;
            __result = refusal;
            ParsekLog.Info(CrewModCompat.Tag, "Blocked a roster edit by " + CrewModCompat.CrewManifest + ": " + refusal);
            return false;
        }
    }

    /// <summary>
    /// Stock's pick of the next free kerbal, only while a supported mod's crew method runs: a held
    /// kerbal keeps the roster status Available, so stock would hand him to Fill Vessel and Add a
    /// Kerbal for every seat. The next one who may fly is given instead, or nobody, and then
    /// <c>GetNextOrNewKerbal</c> makes a new one.
    /// </summary>
    [HarmonyPatch(typeof(KerbalRoster), nameof(KerbalRoster.GetNextAvailableKerbal))]
    internal static class KerbalModPickPatch
    {
        static void Postfix(KerbalRoster __instance, ProtoCrewMember.KerbalType __0, ref ProtoCrewMember __result)
        {
            if (!ModCrewScope.IsOpen || __result == null) return;
            if (ParsekGameModeGate.CheckInert("KerbalModPickPatch.Postfix")) return; // S9 game-mode gate
            if (!CrewModCompat.IsSeatRefused(__result.name)) return;
            string held = __result.name;
            __result = NextFree(__instance.Kerbals(__0, ProtoCrewMember.RosterStatus.Available), CrewModCompat.IsSeatRefused);
            ParsekLog.VerboseRateLimited(CrewModCompat.Tag, "pick-" + held, ModCrewScope.CurrentMod + " was given "
                + (__result != null ? "'" + __result.name + "'" : "nobody") + " instead of held '" + held + "'", 5.0);
        }

        /// <summary>Pure: the first of <paramref name="available"/> who may be seated, or null.</summary>
        internal static ProtoCrewMember NextFree(IEnumerable<ProtoCrewMember> available, Func<string, bool> refused)
        {
            foreach (ProtoCrewMember kerbal in available)
                if (kerbal != null && !refused(kerbal.name))
                    return kerbal;
            return null;
        }
    }

    /// <summary>
    /// The mod FreeIva: a kerbal who floats to a seat in another part is moved there with
    /// <c>RemoveCrewmember</c> / <c>AddCrewmemberAt</c>, which no stock event can refuse (todo
    /// FREEIVA-SEAT-MOVES-A-HELD-KERBAL). When stock's Transfer would refuse him, the mod's method
    /// gets his own seat instead, the call it makes itself for "return to seat". Shape read from
    /// release 0.2.20.2: <c>public void FreeIva.KerbalIvaAddon.MoveKerbalToSeat(ProtoCrewMember,
    /// InternalSeat)</c>; the newer source has the same method as a static one of
    /// <c>FreeIva.FreeIva</c>.
    /// </summary>
    [HarmonyPatch]
    internal static class CrewFreeIvaSeatPatch
    {
        internal const string AddonTypeName = "FreeIva.KerbalIvaAddon";
        internal const string NewerTypeName = "FreeIva.FreeIva";
        internal const string MethodName = "MoveKerbalToSeat";
        internal static readonly Type Mod = AccessTools.TypeByName(AddonTypeName);

        /// <summary>The mod's method, in the release or where the newer source has it; null when it is
        /// in neither.</summary>
        internal static MethodInfo ResolveMove(Func<string, Type> typeByName)
        {
            foreach (string name in new[] { AddonTypeName, NewerTypeName })
            {
                Type type = typeByName(name);
                MethodInfo move = type != null
                    ? AccessTools.DeclaredMethod(type, MethodName, new[] { typeof(ProtoCrewMember), typeof(InternalSeat) })
                    : null;
                if (move != null) return move;
            }
            return null;
        }

        static bool Prepare(MethodBase original)
        {
            if (Mod == null) return false;
            bool known = ResolveMove(AccessTools.TypeByName) != null;
            if (original != null) return known; // Harmony's second call, for the found method
            if (known)
                ParsekLog.Info(CrewModCompat.Tag, "FreeIva found: version=" + Mod.Assembly.GetName().Version);
            else
                ParsekLog.Warn(CrewModCompat.Tag, "FreeIva has another shape than the version read: "
                    + "a held kerbal can take a seat in another part");
            return known;
        }

        static MethodBase TargetMethod() => ResolveMove(AccessTools.TypeByName);

        static void Prefix(ProtoCrewMember __0, ref InternalSeat __1)
        {
            if (ParsekGameModeGate.CheckInert("CrewFreeIvaSeatPatch.Prefix")) return; // S9 game-mode gate
            InternalSeat own = __0 != null ? __0.seat : null;
            Part from = PartOf(own);
            Part to = PartOf(__1);
            if (from == null || to == null) return;
            if (!ChangesPart(ReferenceEquals(from, to), to.protoModuleCrew.Contains(__0),
                to.protoModuleCrew.Count, to.CrewCapacity)) return;
            if (!StockUiFlightCrewDecoration.ShouldAllowTransfer(__0, from, "FreeIva's seat"))
                __1 = own;
        }

        private static Part PartOf(InternalSeat seat)
        {
            return seat != null && seat.internalModel != null ? seat.internalModel.part : null;
        }

        /// <summary>Pure: does the mod really hand the kerbal to the other part? In a full one (a
        /// docking port with a seat) it only shows him there and he stays in his part's crew, so on his
        /// way back from such a seat (<paramref name="alreadyItsCrew"/>) he changes no part either.</summary>
        internal static bool ChangesPart(bool samePart, bool alreadyItsCrew, int crewThere, int capacityThere)
        {
            return !samePart && !alreadyItsCrew && crewThere < capacityThere;
        }
    }
}
