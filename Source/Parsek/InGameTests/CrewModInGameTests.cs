using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The mod Crew Manifest and the kerbals the timeline holds (todo
    /// CREW-MANIFEST-SKIPS-THE-KERBAL-RULES). Each step calls the mod's own method behind a button of
    /// its windows; who is held comes from the test seams, so no committed flight is needed. The same
    /// for a seat change of the mod FreeIva (todo FREEIVA-SEAT-MOVES-A-HELD-KERBAL).
    /// </summary>
    public class CrewModInGameTests
    {
        private const float SettleSeconds = 1.5f;
        private const float WaitSeconds = 10f;
        private const string MadeName = "Crewmod Kerman";

        private static object controller;

        private static MethodInfo Of(CrewModCompat.Method method, Type type)
        {
            MethodInfo info = method.Resolve(type);
            InGameAssert.IsTrue(info != null, "the mod has no " + method.TypeName + "." + method.Name);
            return info;
        }

        private static void Press(string name, params object[] args)
        {
            foreach (CrewModCompat.Method method in CrewModCompat.CrewManifestScopes)
                if (method.Name == name && method.Args.Length == args.Length)
                {
                    Of(method, controller.GetType()).Invoke(controller, args);
                    return;
                }
            InGameAssert.Fail("no such button: " + name);
        }

        private static void PressAdd(Part part, ProtoCrewMember kerbal)
        {
            Of(CrewModCompat.CrewManifestAdd, controller.GetType()).Invoke(controller, new object[] { part, kerbal, true });
        }

        private static string Apply(Type editor, ProtoCrewMember kerbal, bool isNew, string newName)
        {
            object edit = Activator.CreateInstance(editor, kerbal, isNew);
            AccessTools.DeclaredField(editor, "Name").SetValue(edit, newName);
            return (string)Of(CrewModCompat.CrewManifestEdit, editor).Invoke(edit, null);
        }

        private static GameAction HireRow(string name)
        {
            foreach (GameAction a in Ledger.Actions)
                if (a.Type == GameActionType.KerbalHire && a.KerbalName == name) return a;
            return null;
        }

        [InGameTest(Category = "FreeIvaSeat", Scene = GameScenes.FLIGHT,
            Description = "FreeIva: a held kerbal who takes a seat in another part is put back in his own, and one who may move changes parts")]
        public IEnumerator FreeIvaSeat_FollowsTheTransferRule()
        {
            MethodInfo move = CrewFreeIvaSeatPatch.ResolveMove(AccessTools.TypeByName);
            if (CrewFreeIvaSeatPatch.Mod == null) InGameAssert.Skip("FreeIva is not installed");
            InGameAssert.IsTrue(move != null, "FreeIva has no method that changes the seat");
            object mod = move.IsStatic ? null : UnityEngine.Object.FindObjectOfType(CrewFreeIvaSeatPatch.Mod);
            InGameAssert.IsTrue(move.IsStatic || mod != null, "FreeIva's addon is not running");
            Part from = null, to = null;
            foreach (Part p in FlightGlobals.ActiveVessel.parts)
            {
                if (p.internalModel == null) continue;
                if (from == null && p.CrewCapacity == 1 && p.protoModuleCrew.Count == 1) from = p;
                if (to == null && p.CrewCapacity > p.protoModuleCrew.Count
                    && p.internalModel.seats.Exists(s => !s.taken)) to = p;
            }
            if (from == null || to == null) InGameAssert.Skip("needs a full one-seat part and a part with a free seat, both with a cabin");
            ProtoCrewMember kerbal = from.protoModuleCrew[0];
            InternalSeat own = kerbal.seat, other = to.internalModel.seats.Find(s => !s.taken);
            if (own == null || kerbal.KerbalRef == null) InGameAssert.Skip("the kerbal is not drawn in his cabin");

            int dialogs = 0;
            Func<string, bool> savedHeld = StockUiFlightCrewDecoration.HeldKerbalProviderForTesting;
            Func<uint, string, bool> savedContinues = StockUiFlightCrewDecoration.VesselContinuesProviderForTesting;
            Action<string, string, string> savedDialog = CommittedActionDialog.TestHookForTesting;
            try
            {
                CommittedActionDialog.TestHookForTesting = (title, reason, detail) => dialogs++;
                StockUiFlightCrewDecoration.HeldKerbalProviderForTesting = name => name == kerbal.name;
                StockUiFlightCrewDecoration.VesselContinuesProviderForTesting = (pid, guid) => false;
                move.Invoke(mod, new object[] { kerbal, other });
                InGameAssert.IsTrue(from.protoModuleCrew.Contains(kerbal) && !to.protoModuleCrew.Contains(kerbal),
                    "a held kerbal changed parts");
                InGameAssert.IsTrue(kerbal.seat == own && own.crew == kerbal && own.kerbalRef != null && !other.taken,
                    "a held kerbal is not back in his own seat");
                InGameAssert.AreEqual(1, dialogs, "the refused seat raises one dialog");
                yield return new WaitForSeconds(SettleSeconds);

                StockUiFlightCrewDecoration.HeldKerbalProviderForTesting = name => false;
                move.Invoke(mod, new object[] { kerbal, other });
                InGameAssert.IsTrue(to.protoModuleCrew.Contains(kerbal), "a free kerbal did not change parts");
                yield return new WaitForSeconds(SettleSeconds);
                move.Invoke(mod, new object[] { kerbal, own });
                InGameAssert.IsTrue(from.protoModuleCrew.Contains(kerbal) && kerbal.seat == own, "the kerbal did not come back");
                InGameAssert.AreEqual(1, dialogs, "an allowed seat raised a dialog");
                yield return new WaitForSeconds(SettleSeconds);
                ParsekLog.Info("TestRunner", "FreeIva seats: refused and allowed for '" + kerbal.name + "'");
            }
            finally
            {
                StockUiFlightCrewDecoration.HeldKerbalProviderForTesting = savedHeld;
                StockUiFlightCrewDecoration.VesselContinuesProviderForTesting = savedContinues;
                CommittedActionDialog.TestHookForTesting = savedDialog;
            }
        }

        private static IEnumerator WaitUntil(Func<bool> done, string what)
        {
            float start = Time.realtimeSinceStartup;
            while (!done())
            {
                InGameAssert.IsTrue(Time.realtimeSinceStartup - start < WaitSeconds, what + " did not come");
                yield return null;
            }
        }

        [InGameTest(Category = "CrewManifest", Scene = GameScenes.FLIGHT,
            Description = "Crew Manifest on the pad: a held kerbal is not added, picked, moved or renamed, one it makes gets a hire row, and one it takes out during a recording is noted as alive")]
        public IEnumerator CrewManifest_FollowsTheKerbalHolds()
        {
            Type type = AccessTools.TypeByName("CrewManifest.ManifestController");
            Type editor = AccessTools.TypeByName(CrewModCompat.EditorTypeName);
            if (type == null || editor == null) InGameAssert.Skip("Crew Manifest is not installed");
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel ship = FlightGlobals.ActiveVessel;
            if (flight == null || ship == null || ship.situation != Vessel.Situations.PRELAUNCH || flight.HasActiveTree)
                InGameAssert.Skip("needs a ship on the pad and no recording");
            Part pod = null, lab = null;
            foreach (Part p in ship.parts)
            {
                if (p.CrewCapacity == 1 && p.protoModuleCrew.Count == 1) pod = p;
                if (p.CrewCapacity == 2 && p.protoModuleCrew.Count == 1) lab = p;
            }
            if (pod == null || lab == null) InGameAssert.Skip("needs a full one-seat part and a two-seat part with one seat free");
            KerbalRoster roster = HighLogic.CurrentGame.CrewRoster;
            var free = new List<ProtoCrewMember>(roster.Kerbals(
                ProtoCrewMember.KerbalType.Crew, ProtoCrewMember.RosterStatus.Available));
            if (free.Count < 2) InGameAssert.Skip("needs two free kerbals");
            ProtoCrewMember held = free[0], second = free[1], pilot = pod.protoModuleCrew[0], scientist = lab.protoModuleCrew[0];

            controller = type.GetMethod("GetInstance", BindingFlags.Static | BindingFlags.Public)
                .Invoke(null, new object[] { ship });
            var titles = new List<string>();
            Func<string, bool> savedHeld = StockUiFlightCrewDecoration.HeldKerbalProviderForTesting;
            Func<uint, string, bool> savedContinues = StockUiFlightCrewDecoration.VesselContinuesProviderForTesting;
            Action<string, string, string> savedDialog = CommittedActionDialog.TestHookForTesting;
            try
            {
                CommittedActionDialog.TestHookForTesting = (title, reason, detail) => titles.Add(title);
                StockUiFlightCrewDecoration.VesselContinuesProviderForTesting = (pid, guid) => false;

                // The roster's Add.
                StockUiFlightCrewDecoration.HeldKerbalProviderForTesting = name => name == held.name;
                PressAdd(lab, held);
                InGameAssert.AreEqual(1, lab.protoModuleCrew.Count, "a held kerbal was added");
                InGameAssert.AreEqual(1, titles.Count, "the refused Add raises one dialog");

                // Fill Vessel: stock would hand it the held kerbal first.
                Press("FillVessel");
                InGameAssert.IsTrue(lab.protoModuleCrew.Contains(second) && !lab.protoModuleCrew.Contains(held),
                    "Fill Vessel did not pass over the held kerbal");
                Press("RemoveCrew", second, lab, true);
                InGameAssert.AreEqual(1, lab.protoModuleCrew.Count, "Remove left the kerbal aboard");
                InGameAssert.IsTrue(HireRow(second.name) == null, "a kerbal of the roster was filed as made");

                // Fill Vessel with nobody free makes a kerbal, who gets his row.
                StockUiFlightCrewDecoration.HeldKerbalProviderForTesting = name => free.Exists(k => k.name == name);
                Press("FillVessel");
                InGameAssert.AreEqual(2, lab.protoModuleCrew.Count, "Fill Vessel made nobody");
                ProtoCrewMember made = lab.protoModuleCrew[0] == scientist ? lab.protoModuleCrew[1] : lab.protoModuleCrew[0];
                InGameAssert.IsTrue(!free.Contains(made), "Fill Vessel seated a held kerbal");
                GameAction row = HireRow(made.name);
                InGameAssert.IsTrue(row != null && row.IncomeReason == CrewModCompat.CrewManifest && row.HireCost == 0f,
                    "the made kerbal has no free hire row");
                Press("RemoveCrew", made, lab, true);

                // Transfer: refused for a held kerbal, and he keeps his seat.
                StockUiFlightCrewDecoration.HeldKerbalProviderForTesting = name => name == pilot.name;
                titles.Clear();
                Press("MoveKerbal", pod, lab, pilot);
                InGameAssert.IsTrue(pod.protoModuleCrew.Contains(pilot), "a held kerbal was moved");
                InGameAssert.AreEqual(1, titles.Count, "the refused transfer raises one dialog");

                // Aboard the ship of the flight that holds him he may move, and the mod's Add lets him in.
                StockUiFlightCrewDecoration.VesselContinuesProviderForTesting = (pid, guid) => true;
                Press("MoveKerbal", pod, lab, pilot);
                InGameAssert.IsTrue(lab.protoModuleCrew.Contains(pilot), "the kerbal was lost in the move");
                yield return new WaitForSeconds(SettleSeconds);
                Press("MoveKerbal", lab, pod, pilot);
                InGameAssert.IsTrue(pod.protoModuleCrew.Contains(pilot), "the kerbal was lost on the way back");
                yield return new WaitForSeconds(SettleSeconds);
                InGameAssert.AreEqual(1, titles.Count, "an allowed transfer raised a dialog");

                // The roster editor.
                CrewModCompat.OnTimelineProviderForTesting = name => name == second.name;
                string oldName = second.name;
                InGameAssert.IsTrue(!string.IsNullOrEmpty(Apply(editor, second, false, "Renamed Kerman"))
                    && second.name == oldName, "a kerbal of the timeline was renamed");
                InGameAssert.IsTrue(string.IsNullOrEmpty(Apply(editor, second, false, oldName)), "an edit that keeps the name was refused");
                CrewModCompat.OnTimelineProviderForTesting = null;
                InGameAssert.IsTrue(string.IsNullOrEmpty(Apply(editor, new ProtoCrewMember(ProtoCrewMember.KerbalType.Crew), true, MadeName)),
                    "Create Kerbal was refused");
                InGameAssert.IsTrue(HireRow(MadeName) != null, "the created kerbal has no hire row under his name");
                InGameAssert.IsTrue(!string.IsNullOrEmpty(Apply(editor, roster[MadeName], false, "Renamed Kerman")),
                    "a kerbal with a hire row was renamed");
                InGameAssert.IsFalse(flight.HasActiveTree, "moving kerbals on the pad started a recording");
                ParsekLog.Info("TestRunner", "Crew Manifest rules: made=" + made.name + " created=" + MadeName + " recording=False");

                // Taken out during a recording, then put back.
                StockUiFlightCrewDecoration.HeldKerbalProviderForTesting = name => false;
                flight.StartRecording(suppressStartScreenMessage: true);
                InGameAssert.IsTrue(flight.HasActiveTree, "the recording did not start");
                yield return new WaitForSeconds(SettleSeconds);
                RecordingTree tree = flight.ActiveTreeForSerialization;
                Recording rec = tree.Recordings[tree.ActiveRecordingId];
                Press("RemoveCrew", scientist, lab, true);
                yield return WaitUntil(() => CrewTakenOutList.Contains(rec.CrewTakenOutAlive, scientist.name), "the note of the kerbal taken out");
                PressAdd(lab, scientist);
                yield return WaitUntil(() => rec.CrewTakenOutAlive == null || rec.CrewTakenOutAlive.Count == 0, "the note's removal");
                InGameAssert.IsTrue(flight.HasActiveTree && tree.ActiveRecordingId == rec.RecordingId, "the crew change ended or split the recording");
                ParsekLog.Info("TestRunner", "Crew Manifest during a recording: taken out and put back '" + scientist.name + "'");
            }
            finally
            {
                StockUiFlightCrewDecoration.HeldKerbalProviderForTesting = savedHeld;
                StockUiFlightCrewDecoration.VesselContinuesProviderForTesting = savedContinues;
                CommittedActionDialog.TestHookForTesting = savedDialog;
                CrewModCompat.OnTimelineProviderForTesting = null;
                controller = null;
                if (ParsekFlight.HasLiveRecorderForTagging()) flight.StopRecording();
                if (flight.HasActiveTree)
                    flight.AutoDiscardActiveTreeWithMessage("crew-manifest-ingame-test", null, "crew-manifest-ingame-test", false);
            }
        }
    }
}
