using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// The mod Ship Manifest against the kerbals the timeline holds (todo
    /// CREW-MODS-SKIP-THE-KERBAL-RULES): its roster's Add, Edit and Hire and its crew transfers, found
    /// by name (<see cref="CrewModCompat"/>). Fill, Empty, Remove and the kerbals it makes are
    /// <see cref="CrewModScopePatch"/>'s. The mod calls these methods from its windows and shows
    /// nothing for a refusal, so the dialog the crew dialog and stock's Transfer show is raised.
    /// Patched when a game is up: its roster window and its shared helper read the mod's texts and
    /// textures in their static fields.
    /// </summary>
    internal static class ShipManifestRules
    {
        internal const string Via = " (" + CrewModCompat.ShipManifest + ")";

        /// <summary>
        /// Pure over the parts: the kerbal the mod seats in the source part in exchange, or null. It
        /// does so when every seat of the target part is taken (<c>TransferCrew.AssignSeats</c>): the
        /// first one there who is not dead.
        /// </summary>
        internal static ProtoCrewMember Exchanged(Part from, Part to)
        {
            if (from.internalModel == null || to.internalModel == null) return null;
            List<InternalSeat> seats = to.internalModel.seats;
            if (seats == null || seats.Count > to.protoModuleCrew.Count) return null;
            foreach (InternalSeat seat in seats)
            {
                if (seat == null) continue;
                if (!seat.taken) return null;
                ProtoCrewMember kerbal = seat.kerbalRef != null ? seat.kerbalRef.protoCrewMember : null;
                if (kerbal != null && kerbal.rosterStatus != ProtoCrewMember.RosterStatus.Dead) return kerbal;
            }
            return null;
        }

        /// <summary>Pure: who changes parts, and out of which part, when the mod transfers these
        /// kerbals. The mod takes the last source part that has the kerbal; one it finds in none is
        /// not moved.</summary>
        internal static List<KeyValuePair<ProtoCrewMember, TPart>> Movers<TPart>(IEnumerable<ProtoCrewMember> kerbals,
            IEnumerable<TPart> sources, Func<TPart, ProtoCrewMember, bool> hasAboard) where TPart : class
        {
            var movers = new List<KeyValuePair<ProtoCrewMember, TPart>>();
            foreach (ProtoCrewMember kerbal in kerbals)
            {
                TPart source = null;
                foreach (TPart part in sources)
                    if (part != null && kerbal != null && hasAboard(part, kerbal)) source = part;
                if (source != null) movers.Add(new KeyValuePair<ProtoCrewMember, TPart>(kerbal, source));
            }
            return movers;
        }
    }

    /// <summary>The roster's Add refuses a kerbal the crew dialog refuses, with the same dialog. The
    /// method is also the second half of a transfer, which must let him in or he is lost from the ship,
    /// so the refusal needs both methods that mark a transfer.</summary>
    [HarmonyPatch]
    [PatchWhenAGameIsUp]
    internal static class ShipManifestAddPatch
    {
        static bool Prepare() => CrewModCompat.IsShipManifestLoaded;

        static IEnumerable<MethodBase> TargetMethods()
        {
            var missing = new List<string>();
            foreach (CrewModCompat.Method method in CrewModCompat.ShipManifestScopes)
                if (method.Moves) CrewModCompat.Resolve(new[] { method }, AccessTools.TypeByName, missing);
            return missing.Count > 0
                ? new List<MethodBase>()
                : CrewModCompat.ResolveLoaded(CrewModCompat.ShipManifest, "its Add seats a held kerbal",
                    CrewModCompat.ShipManifestAdd);
        }

        [HarmonyPriority(Priority.First)]
        static bool Prefix(ProtoCrewMember __0)
        {
            if (ParsekGameModeGate.CheckInert("ShipManifestAddPatch.Prefix")) return true; // S9 game-mode gate
            if (__0 == null || ModCrewScope.IsMoving || !CrewModCompat.IsSeatRefused(__0.name)) return true;
            StockUiCrewDialogDecoration.RefuseAssignment(__0.name, "the mod's Add" + ShipManifestRules.Via);
            return false;
        }
    }

    /// <summary>
    /// A transfer to another part is refused at its start, before anybody has left his seat, when
    /// stock's Transfer would refuse the kerbal or the one he changes places with. A change of seats in
    /// one part goes ahead.
    /// </summary>
    [HarmonyPatch]
    [PatchWhenAGameIsUp]
    internal static class ShipManifestMovePatch
    {
        static bool Prepare() => CrewModCompat.IsShipManifestLoaded;

        static IEnumerable<MethodBase> TargetMethods() => CrewModCompat.ResolveLoaded(CrewModCompat.ShipManifest,
            "its transfer moves a held kerbal", CrewModCompat.ShipManifestMove);

        [HarmonyPriority(Priority.First)]
        static bool Prefix(object __instance, ProtoCrewMember __0, Part __1, Part __2)
        {
            if (ParsekGameModeGate.CheckInert("ShipManifestMovePatch.Prefix")) return true; // S9 game-mode gate
            if (__0 == null || __1 == null || __2 == null || ReferenceEquals(__1, __2)) return true;
            const string via = "the mod's transfer" + ShipManifestRules.Via;
            if (StockUiFlightCrewDecoration.ShouldAllowTransfer(__0, __1, via)
                && StockUiFlightCrewDecoration.ShouldAllowTransfer(ShipManifestRules.Exchanged(__1, __2), __2, via))
                return true;
            DropTakenOver(__instance);
            return false;
        }

        // A transfer the mod took over from stock's button is started again every frame while IsStockXfer
        // is on, and the kerbal it keeps would go along with the next transfer of selected ones. Any other
        // refused transfer leaves both alone: the kerbal may be on his way in one that is running.
        internal static void DropTakenOver(object transfer)
        {
            Type type = transfer.GetType();
            if (!(AccessTools.PropertyGetter(type, "IsStockXfer")?.Invoke(transfer, null) is bool takenOver) || !takenOver)
                return;
            AccessTools.PropertySetter(type, "IsStockXfer")?.Invoke(transfer, new object[] { false });
            AccessTools.PropertySetter(type, "FromCrewMember")?.Invoke(transfer, new object[] { null });
        }
    }

    /// <summary>The transfer of the selected kerbals is refused as a whole when one of them may not
    /// go; the dialog names him.</summary>
    [HarmonyPatch]
    [PatchWhenAGameIsUp]
    internal static class ShipManifestMoveManyPatch
    {
        static bool Prepare() => CrewModCompat.IsShipManifestLoaded;

        static IEnumerable<MethodBase> TargetMethods() => CrewModCompat.ResolveLoaded(CrewModCompat.ShipManifest,
            "its transfer of the selected kerbals moves a held one", CrewModCompat.ShipManifestMoveMany);

        [HarmonyPriority(Priority.First)]
        static bool Prefix(List<ProtoCrewMember> __0, List<Part> __1)
        {
            if (ParsekGameModeGate.CheckInert("ShipManifestMoveManyPatch.Prefix")) return true; // S9 game-mode gate
            if (__0 == null || __1 == null) return true;
            foreach (KeyValuePair<ProtoCrewMember, Part> mover in ShipManifestRules.Movers(
                __0, __1, (part, kerbal) => part.protoModuleCrew.Contains(kerbal)))
                if (!StockUiFlightCrewDecoration.ShouldAllowTransfer(
                    mover.Key, mover.Value, "the mod's transfer of the selected" + ShipManifestRules.Via))
                    return false;
            return true;
        }
    }

    /// <summary>The roster editor's Apply refuses a new name or profession for a kerbal the timeline
    /// knows by name, in the line the mod's window shows for a name that is taken. A kerbal made there
    /// gets the name the player typed: the mod renames him before he is in the roster, stock refuses
    /// that (<c>KerbalRoster.ChangeNameCalledFromPCM</c>), and once his hire row is filed he can't be
    /// renamed any more.</summary>
    [HarmonyPatch]
    [PatchWhenAGameIsUp]
    internal static class ShipManifestEditPatch
    {
        private static readonly Type Editor = AccessTools.TypeByName(CrewModCompat.ShipManifestEditorTypeName);
        private static readonly CrewModEditPatch.EditorFields Fields =
            new CrewModEditPatch.EditorFields(Editor, "Trait", "profession");

        static bool Prepare(MethodBase original)
        {
            if (Editor == null) return false;
            if (Fields.CanRead) return true;
            if (original == null)
                ParsekLog.Warn(CrewModCompat.Tag, CrewModCompat.ShipManifest
                    + " keeps its roster edit in another place than the version read: a held kerbal can be renamed");
            return false;
        }

        static IEnumerable<MethodBase> TargetMethods() => CrewModCompat.ResolveLoaded(CrewModCompat.ShipManifest,
            "a held kerbal can be renamed", CrewModCompat.ShipManifestEdit);

        [HarmonyPriority(Priority.First)]
        static bool Prefix(object __instance, ref string __result)
        {
            if (ParsekGameModeGate.CheckInert("ShipManifestEditPatch.Prefix")) return true; // S9 game-mode gate
            string refusal = Fields.DescribeRefusal(__instance, CrewModCompat.IsOnTimeline);
            if (refusal == null) return true;
            __result = refusal;
            ParsekLog.Info(CrewModCompat.Tag, "Blocked a roster edit by " + CrewModCompat.ShipManifest + ": " + refusal);
            return false;
        }

        // Before CrewModScopePatch's finalizer, which files him under the name he has by then.
        static void Postfix(object __instance, string __result)
        {
            if (ParsekGameModeGate.CheckInert("ShipManifestEditPatch.Postfix")) return; // S9 game-mode gate
            if (!string.IsNullOrEmpty(__result)) return; // the mod refused the edit, or the prefix did
            ProtoCrewMember added = Fields.AddedUnderAnotherName(__instance, out string typed);
            if (added == null) return;
            string given = added.name;
            bool renamed = added.ChangeName(typed);
            ParsekLog.Info(CrewModCompat.Tag, "New kerbal '" + given + "' of " + CrewModCompat.ShipManifest
                + (renamed ? " gets the typed name '" : " can't get the typed name '") + typed + "'");
        }
    }

    /// <summary>The roster's Hire keeps to the rules of the Astronaut Complex: it calls stock's
    /// <c>HireApplicant</c>, whose row and price Parsek files, but passes the check for money a later
    /// flight needs (<see cref="AstronautComplexHireRecruitPatch"/>).</summary>
    [HarmonyPatch]
    [PatchWhenAGameIsUp]
    internal static class ShipManifestHirePatch
    {
        static bool Prepare() => CrewModCompat.IsShipManifestLoaded;

        static IEnumerable<MethodBase> TargetMethods() => CrewModCompat.ResolveLoaded(CrewModCompat.ShipManifest,
            "its Hire can spend reserved money", CrewModCompat.ShipManifestHire);

        [HarmonyPriority(Priority.First)]
        static bool Prefix(ProtoCrewMember __0)
        {
            if (ParsekGameModeGate.CheckInert("ShipManifestHirePatch.Prefix")) return true; // S9 game-mode gate
            if (__0 == null || __0.type != ProtoCrewMember.KerbalType.Applicant) return true;
            return KerbalHirePatch.ShouldAllowHire(__0.name) && !KerbalHirePatch.TryRefuseHireReserve(__0.name);
        }
    }
}
