using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// The crew mods whose own methods Parsek knows, found by type name so there is no compile-time
    /// reference (todos CREW-MANIFEST-SKIPS-THE-KERBAL-RULES, CREW-MODS-SKIP-THE-KERBAL-RULES). They call
    /// <c>Part.AddCrewmember</c> / <c>RemoveCrewmember</c> and the <c>ProtoCrewMember</c> setters
    /// themselves, so none of the stock controls Parsek guards is on their path. Shapes read from the
    /// source of Crew Manifest 6.5.2, Ship Manifest 6.0.8.0 and TRP-Hire 0.6.11.1
    /// (docs/dev/mod-compatibility-notes.md, "Crew Manifest" and "Ship Manifest").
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

        internal const string ShipManifest = "Ship Manifest";
        private const string ShipManifestPart = "ShipManifest.SMPart";
        private const string ShipManifestVessel = "ShipManifest.SMVessel";
        private const string ShipManifestTransfer = "ShipManifest.Process.TransferCrew";
        internal const string ShipManifestEditorTypeName = "ShipManifest.Modules.ModKerbal";

        /// <summary>Ship Manifest's methods that change the crew or the roster. Its transfer takes the
        /// kerbal out in one frame and puts him in another part in a later one; only the second counts
        /// as the move, so that its Add lets him in.</summary>
        internal static readonly Method[] ShipManifestScopes =
        {
            new Method(ShipManifestPart, "FillCrew", false, typeof(Part)),
            new Method(ShipManifestPart, "DumpCrew", false, typeof(Part)),
            new Method(ShipManifestVessel, "FillCrew", false),
            new Method(ShipManifestVessel, "EmptyCrew", false),
            new Method(ShipManifestTransfer, "RemoveCrewMember", false, typeof(ProtoCrewMember), typeof(Part)),
            new Method(ShipManifestTransfer, "CrewTransferStopAction", true),
            new Method(ShipManifestTransfer, "CrewTransferAbort", true),
            new Method(ShipManifestEditorTypeName, "SubmitChanges", false),
        };

        /// <summary>The roster's Add, which a transfer calls too: the kerbal is first.</summary>
        internal static readonly Method ShipManifestAdd = new Method(ShipManifestTransfer, "AddCrewMember", false,
            typeof(ProtoCrewMember), typeof(Part), typeof(InternalSeat));

        /// <summary>The start of one kerbal's transfer: the kerbal, the source part, the target part.</summary>
        internal static readonly Method ShipManifestMove = new Method(ShipManifestTransfer, "CrewTransferBegin", false,
            typeof(ProtoCrewMember), typeof(Part), typeof(Part));

        /// <summary>The start of a transfer of the selected kerbals: the kerbals, the source parts, the
        /// target parts.</summary>
        internal static readonly Method ShipManifestMoveMany = new Method(ShipManifestTransfer, "CrewTransfersBegin", false,
            typeof(List<ProtoCrewMember>), typeof(List<Part>), typeof(List<Part>));

        /// <summary>The roster editor's Apply.</summary>
        internal static readonly Method ShipManifestEdit = ShipManifestScopes[7];

        /// <summary>The roster's Hire.</summary>
        internal static readonly Method ShipManifestHire =
            new Method("ShipManifest.Windows.WindowRoster", "HireKerbal", false, typeof(ProtoCrewMember));

        internal const string TrpHire = "TRP-Hire";
        internal const string TrpHireTypeName = "Hire.CustomAstronautComplexUI";

        /// <summary>TRP-Hire's Hire button: it takes the price and makes the kerbals.</summary>
        internal static readonly Method[] TrpHireScopes = { new Method(TrpHireTypeName, "kHire", false) };

        /// <summary>The mods <see cref="CrewModScopePatch"/> watches, by name.</summary>
        internal static readonly KeyValuePair<string, Method[]>[] Mods =
        {
            new KeyValuePair<string, Method[]>(CrewManifest, CrewManifestScopes),
            new KeyValuePair<string, Method[]>(ShipManifest, ShipManifestScopes),
            new KeyValuePair<string, Method[]>(TrpHire, TrpHireScopes),
        };

        internal static bool IsCrewManifestLoaded => IsLoaded(CrewManifestAdd);

        internal static bool IsShipManifestLoaded => IsLoaded(ShipManifestAdd);

        internal static bool IsTrpHireLoaded => IsLoaded(TrpHireScopes[0]);

        private static bool IsLoaded(Method method) => AccessTools.TypeByName(method.TypeName) != null;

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
        internal static List<MethodBase> ResolveLoaded(string mod, string consequence, params Method[] methods)
        {
            var missing = new List<string>();
            List<MethodBase> found = Resolve(methods, AccessTools.TypeByName, missing);
            if (missing.Count > 0)
                ParsekLog.Warn(Tag, mod + " has another shape than the version read, not found: "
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
        /// (<see cref="KerbalsModule.HasPartInTimeline"/>), a hire row, or the flight being
        /// recorded now? Under another name he
        /// would be free although he is held, and a rewind would bring him back a second time.
        /// </summary>
        internal static bool IsOnTimeline(string kerbalName)
        {
            if (string.IsNullOrEmpty(kerbalName)) return false;
            if (OnTimelineProviderForTesting != null) return OnTimelineProviderForTesting(kerbalName);
            KerbalsModule kerbals = LedgerOrchestrator.Kerbals;
            return (kerbals != null && kerbals.HasPartInTimeline(kerbalName))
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

        /// <summary>Pure: the line the mod shows in its editor when Apply is refused, or null
        /// when it may go ahead: a new kerbal, one the timeline does not name, or an edit that keeps
        /// both his name and his <paramref name="roleWord"/> (type or profession).</summary>
        internal static string DescribeEditRefusal(string name, string newName,
            string role, string newRole, string roleWord, bool isNew, Func<string, bool> onTimeline)
        {
            if (isNew || (string.Equals(name, newName, StringComparison.Ordinal)
                && string.Equals(role, newRole, StringComparison.Ordinal))) return null;
            return onTimeline(name)
                ? "Your timeline needs " + name + ": the name and " + roleWord + " can't change."
                : null;
        }
    }

    /// <summary>
    /// Opens a <see cref="ModCrewScope"/> around each of the mods' methods that change the crew or the
    /// roster. When the outermost ends, the kerbals the mod made are filed and the recorded ship's crew
    /// is looked at on the next frame (<see cref="CrewTakenOutTracker"/>): the mod tells stock nothing.
    /// </summary>
    [HarmonyPatch]
    [PatchWhenAGameIsUp] // for Ship Manifest, see ShipManifestRules
    internal static class CrewModScopePatch
    {
        // Each patched method: the mod's name, and whether it moves a kerbal.
        private static readonly Dictionary<MethodBase, KeyValuePair<string, bool>> Known =
            new Dictionary<MethodBase, KeyValuePair<string, bool>>();

        static bool Prepare() => CrewModCompat.IsCrewManifestLoaded || CrewModCompat.IsShipManifestLoaded
            || CrewModCompat.IsTrpHireLoaded;

        static IEnumerable<MethodBase> TargetMethods()
        {
            Known.Clear();
            foreach (KeyValuePair<string, CrewModCompat.Method[]> mod in CrewModCompat.Mods)
            {
                if (AccessTools.TypeByName(mod.Value[0].TypeName) == null) continue;
                List<MethodBase> found = CrewModCompat.ResolveLoaded(mod.Key,
                    "kerbals it makes may be missing after a rewind, and it may seat a held one", mod.Value);
                foreach (CrewModCompat.Method method in mod.Value)
                {
                    MethodInfo info = method.Resolve(AccessTools.TypeByName(method.TypeName));
                    if (info != null) Known[info] = new KeyValuePair<string, bool>(mod.Key, method.Moves);
                }
                ParsekLog.Info(CrewModCompat.Tag, mod.Key + " found: crew scope on "
                    + found.Count + " of " + mod.Value.Length + " method(s)");
            }
            return Known.Keys;
        }

        private static bool Moves(MethodBase method) =>
            Known.TryGetValue(method, out KeyValuePair<string, bool> known) && known.Value;

        static void Prefix(MethodBase __originalMethod, out bool __state)
        {
            __state = false;
            if (ParsekGameModeGate.CheckInert("CrewModScopePatch.Prefix")) return; // S9 game-mode gate
            if (!Known.TryGetValue(__originalMethod, out KeyValuePair<string, bool> known)) return;
            ModCrewScope.Open(known.Key, known.Value);
            __state = true;
        }

        static void Finalizer(MethodBase __originalMethod, bool __state)
        {
            if (!__state) return;
            List<ProtoCrewMember> made = ModCrewScope.Close(Moves(__originalMethod), out string mod);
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

        static IEnumerable<MethodBase> TargetMethods() => CrewModCompat.ResolveLoaded(CrewModCompat.CrewManifest,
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

        static IEnumerable<MethodBase> TargetMethods() => CrewModCompat.ResolveLoaded(CrewModCompat.CrewManifest,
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
        private static readonly EditorFields Fields = new EditorFields(Editor, "Type", "type");

        /// <summary>Where the mod's editor keeps what the player typed.</summary>
        internal sealed class EditorFields
        {
            private readonly PropertyInfo kerbal;
            private readonly PropertyInfo isNew;
            private readonly FieldInfo name;
            private readonly FieldInfo role;
            private readonly string roleWord;

            /// <param name="roleField">The field with what he is: his type, or his profession.</param>
            /// <param name="roleWord">What the player reads for it.</param>
            internal EditorFields(Type editor, string roleField, string roleWord)
            {
                this.roleWord = roleWord;
                if (editor == null) return;
                kerbal = AccessTools.DeclaredProperty(editor, "Kerbal");
                isNew = AccessTools.DeclaredProperty(editor, "IsNew");
                name = AccessTools.DeclaredField(editor, "Name");
                role = AccessTools.DeclaredField(editor, roleField);
            }

            internal bool CanRead => kerbal?.PropertyType == typeof(ProtoCrewMember)
                && isNew?.PropertyType == typeof(bool) && name?.FieldType == typeof(string)
                && (role?.FieldType == typeof(ProtoCrewMember.KerbalType) || role?.FieldType == typeof(string));

            /// <summary>Pure over the editor: the new kerbal it added to the roster under another name
            /// than the one typed, and that name in <paramref name="typed"/>; null when there is none.</summary>
            internal ProtoCrewMember AddedUnderAnotherName(object editor, out string typed)
            {
                typed = (string)name.GetValue(editor);
                var added = (ProtoCrewMember)kerbal.GetValue(editor, null);
                return added != null && (bool)isNew.GetValue(editor, null) && !string.IsNullOrWhiteSpace(typed)
                    && !string.Equals(added.name, typed, StringComparison.Ordinal) ? added : null;
            }

            internal string DescribeRefusal(object editor, Func<string, bool> onTimeline)
            {
                var edited = (ProtoCrewMember)kerbal.GetValue(editor, null);
                if (edited == null) return null;
                string now = role.FieldType == typeof(string) ? edited.trait : edited.type.ToString();
                return CrewModCompat.DescribeEditRefusal(edited.name, (string)name.GetValue(editor), now,
                    role.GetValue(editor)?.ToString(), roleWord, (bool)isNew.GetValue(editor, null), onTimeline);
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

        static IEnumerable<MethodBase> TargetMethods() => CrewModCompat.ResolveLoaded(CrewModCompat.CrewManifest,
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
            string held = __result.name;
            if (!CrewModCompat.IsSeatRefused(held))
            {
                GiveSomebodyWhoClosesNoReFly(__instance, __0, ref __result);
                return;
            }
            ReFlyClosingCrew.Refresh(CommittedFutureIndexCache.CurrentUT(), "mod-pick");
            __result = NextFree(__instance.Kerbals(__0, ProtoCrewMember.RosterStatus.Available),
                CrewModCompat.IsSeatRefused, ReFlyClosingCrew.Closes);
            ParsekLog.VerboseRateLimited(CrewModCompat.Tag, "pick-" + held, ModCrewScope.CurrentMod + " was given "
                + (__result != null ? "'" + __result.name + "'" : "nobody") + " instead of held '" + held + "'", 5.0);
        }

        /// <summary>A free kerbal whose next flight closes a Re-Fly (rewind design 1.8, rule 10) is
        /// given only when nobody else is free.</summary>
        private static void GiveSomebodyWhoClosesNoReFly(
            KerbalRoster roster, ProtoCrewMember.KerbalType type, ref ProtoCrewMember result)
        {
            ReFlyClosingCrew.Refresh(CommittedFutureIndexCache.CurrentUT(), "mod-pick");
            if (!ReFlyClosingCrew.Closes(result.name)) return;
            ProtoCrewMember other = NextFree(roster.Kerbals(type, ProtoCrewMember.RosterStatus.Available),
                CrewModCompat.IsSeatRefused, ReFlyClosingCrew.Closes);
            if (other == null || other == result) return;
            ParsekLog.VerboseRateLimited(CrewModCompat.Tag, "pick-" + result.name, ModCrewScope.CurrentMod
                + " was given '" + other.name + "' instead of '" + result.name
                + "', whose next flight closes a Re-Fly", 5.0);
            result = other;
        }

        /// <summary>Pure: the first of <paramref name="available"/> who may be seated and whose flight
        /// closes no Re-Fly, else the first who may be seated, or null.</summary>
        internal static ProtoCrewMember NextFree(
            IEnumerable<ProtoCrewMember> available, Func<string, bool> refused, Func<string, bool> closes = null)
        {
            ProtoCrewMember closing = null;
            foreach (ProtoCrewMember kerbal in available)
            {
                if (kerbal == null || refused(kerbal.name)) continue;
                if (closes == null || !closes(kerbal.name)) return kerbal;
                closing = closing ?? kerbal;
            }
            return closing;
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
