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
    /// The mods Ship Manifest and TRP-Hire and the kerbals and money the timeline holds (todo
    /// CREW-MODS-SKIP-THE-KERBAL-RULES). Each step calls the mod's own method behind a button of its
    /// windows. Who is held comes from the test seams; the reserved money from a real cost row of a
    /// later time, removed again.
    /// </summary>
    public class CrewModHireInGameTests
    {
        private const float SettleSeconds = 1.5f;
        private const float TransferSeconds = 40f;
        private const string MadeName = "Shipmod Kerman";
        private const string SavingsReason = "in-game test: a later cost";

        private static object Call(CrewModCompat.Method method, object target, params object[] args)
        {
            MethodInfo info = method.Resolve(AccessTools.TypeByName(method.TypeName));
            InGameAssert.IsTrue(info != null, "the mod has no " + method.TypeName + "." + method.Name);
            return info.Invoke(target, args);
        }

        private static CrewModCompat.Method Scope(string name, params Type[] args)
        {
            foreach (CrewModCompat.Method method in CrewModCompat.ShipManifestScopes)
                if (method.Name == name && method.Args.Length == args.Length) return method;
            InGameAssert.Fail("no such method: " + name);
            return null;
        }

        private static GameAction Row(Func<GameAction, bool> match)
        {
            foreach (GameAction a in Ledger.Actions)
                if (a != null && match(a)) return a;
            return null;
        }

        /// <summary>The funds changes Parsek could not explain: a hire must not add one.</summary>
        private static int UnexplainedChanges()
        {
            int count = 0;
            foreach (GameAction a in Ledger.Actions)
                if (a != null && a.Type == GameActionType.StockPoolAdjustment && a.AdjustmentPool == StockPool.Funds) count++;
            return count;
        }

        private static GameAction HireRow(string name) =>
            Row(a => a.Type == GameActionType.KerbalHire && a.KerbalName == name);

        private static IEnumerator WaitUntil(Func<bool> done, float seconds, string what)
        {
            float start = Time.realtimeSinceStartup;
            while (!done())
            {
                InGameAssert.IsTrue(Time.realtimeSinceStartup - start < seconds, what + " did not come");
                yield return null;
            }
        }

        [InGameTest(Category = "ShipManifest", Scene = GameScenes.FLIGHT,
            Description = "Ship Manifest: a held kerbal is not added, picked, moved, exchanged or renamed, an allowed transfer arrives, and a kerbal it makes gets a hire row")]
        public IEnumerator ShipManifest_FollowsTheKerbalHolds()
        {
            Type addon = AccessTools.TypeByName("ShipManifest.SMAddon");
            Type editor = AccessTools.TypeByName(CrewModCompat.ShipManifestEditorTypeName);
            if (addon == null || editor == null) InGameAssert.Skip("Ship Manifest is not installed");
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
            var free = new List<ProtoCrewMember>(HighLogic.CurrentGame.CrewRoster.Kerbals(
                ProtoCrewMember.KerbalType.Crew, ProtoCrewMember.RosterStatus.Available));
            if (free.Count < 2) InGameAssert.Skip("needs two free kerbals");
            ProtoCrewMember held = free[0], second = free[1], pilot = pod.protoModuleCrew[0], scientist = lab.protoModuleCrew[0];
            CrewModCompat.Method remove = Scope("RemoveCrewMember", typeof(ProtoCrewMember), typeof(Part));
            CrewModCompat.Method fill = Scope("FillCrew", typeof(Part));

            object vessel = AccessTools.Field(addon, "SmVessel").GetValue(null);
            InGameAssert.IsTrue(vessel != null, "Ship Manifest does not know the ship");
            object transfer = AccessTools.Field(vessel.GetType(), "TransferCrewObj").GetValue(vessel);
            PropertyInfo active = AccessTools.Property(transfer.GetType(), "CrewXferActive");
            Func<bool> done = () => !(bool)active.GetValue(transfer, null);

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
                Call(CrewModCompat.ShipManifestAdd, null, held, lab, null);
                InGameAssert.AreEqual(1, lab.protoModuleCrew.Count, "a held kerbal was added");
                InGameAssert.AreEqual(1, titles.Count, "the refused Add raises one dialog");

                // Fill passes over the held kerbal; with nobody free it makes one, who gets his row.
                Call(fill, null, lab);
                InGameAssert.IsTrue(lab.protoModuleCrew.Contains(second) && !lab.protoModuleCrew.Contains(held),
                    "Fill did not pass over the held kerbal");
                Call(remove, null, second, lab);
                StockUiFlightCrewDecoration.HeldKerbalProviderForTesting = name => free.Exists(k => k.name == name);
                Call(fill, null, lab);
                InGameAssert.AreEqual(2, lab.protoModuleCrew.Count, "Fill made nobody");
                ProtoCrewMember made = lab.protoModuleCrew[0] == scientist ? lab.protoModuleCrew[1] : lab.protoModuleCrew[0];
                InGameAssert.IsTrue(!free.Contains(made), "Fill seated a held kerbal");
                GameAction row = HireRow(made.name);
                InGameAssert.IsTrue(row != null && row.IncomeReason == CrewModCompat.ShipManifest && row.HireCost == 0f,
                    "the made kerbal has no free hire row");
                Call(remove, null, made, lab);
                yield return new WaitForSeconds(SettleSeconds);

                // A transfer of the held pilot, of the selected ones with him among them, and one that
                // would put him in the other's place.
                StockUiFlightCrewDecoration.HeldKerbalProviderForTesting = name => name == pilot.name;
                titles.Clear();
                Call(CrewModCompat.ShipManifestMove, transfer, pilot, pod, lab);
                Call(CrewModCompat.ShipManifestMoveMany, transfer, new List<ProtoCrewMember> { pilot },
                    new List<Part> { pod }, new List<Part> { lab });
                Call(CrewModCompat.ShipManifestMove, transfer, scientist, lab, pod);
                InGameAssert.IsTrue(done(), "a refused transfer started");
                InGameAssert.AreEqual(3, titles.Count, "each refused transfer raises one dialog");
                yield return new WaitForSeconds(SettleSeconds);
                InGameAssert.IsTrue(pod.protoModuleCrew.Contains(pilot) && lab.protoModuleCrew.Contains(scientist),
                    "a refused transfer moved somebody");

                // Aboard the ship of the flight that holds him he may move, and the mod's Add lets him in.
                StockUiFlightCrewDecoration.VesselContinuesProviderForTesting = (pid, guid) => true;
                Call(CrewModCompat.ShipManifestMove, transfer, pilot, pod, lab);
                InGameAssert.IsTrue(!done(), "an allowed transfer did not start");
                yield return WaitUntil(done, TransferSeconds, "the end of the transfer");
                InGameAssert.IsTrue(lab.protoModuleCrew.Contains(pilot), "the kerbal was lost in the transfer");
                Call(CrewModCompat.ShipManifestMove, transfer, pilot, lab, pod);
                yield return WaitUntil(done, TransferSeconds, "the end of the transfer back");
                InGameAssert.IsTrue(pod.protoModuleCrew.Contains(pilot), "the kerbal was lost on the way back");
                InGameAssert.AreEqual(3, titles.Count, "an allowed transfer raised a dialog");

                // The roster editor.
                FieldInfo nameField = AccessTools.DeclaredField(editor, "Name"), trait = AccessTools.DeclaredField(editor, "Trait");
                CrewModCompat.OnTimelineProviderForTesting = name => name == second.name;
                string oldName = second.name, oldTrait = second.trait;
                object edit = Activator.CreateInstance(editor, second, false);
                nameField.SetValue(edit, "Renamed Kerman");
                InGameAssert.IsTrue(!string.IsNullOrEmpty((string)Call(CrewModCompat.ShipManifestEdit, edit))
                    && second.name == oldName, "a kerbal of the timeline was renamed");
                nameField.SetValue(edit, oldName);
                trait.SetValue(edit, oldTrait == "Pilot" ? "Engineer" : "Pilot");
                InGameAssert.IsTrue(!string.IsNullOrEmpty((string)Call(CrewModCompat.ShipManifestEdit, edit))
                    && second.trait == oldTrait, "a kerbal of the timeline got another profession");
                trait.SetValue(edit, oldTrait);
                InGameAssert.IsTrue(string.IsNullOrEmpty((string)Call(CrewModCompat.ShipManifestEdit, edit)),
                    "an edit that keeps name and profession was refused");
                CrewModCompat.OnTimelineProviderForTesting = null;
                object create = AccessTools.DeclaredMethod(editor, "CreateKerbal")
                    .Invoke(null, new object[] { ProtoCrewMember.KerbalType.Crew });
                nameField.SetValue(create, MadeName);
                InGameAssert.IsTrue(string.IsNullOrEmpty((string)Call(CrewModCompat.ShipManifestEdit, create)), "Create was refused");
                InGameAssert.IsTrue(HighLogic.CurrentGame.CrewRoster.Exists(MadeName), "the created kerbal has another name than the typed one");
                InGameAssert.IsTrue(HireRow(MadeName) != null, "the created kerbal has no hire row under his name");
                InGameAssert.IsFalse(flight.HasActiveTree, "moving kerbals on the pad started a recording");
                ParsekLog.Info("TestRunner", "Ship Manifest rules: made=" + made.name + " created=" + MadeName + " recording=False");
            }
            finally
            {
                StockUiFlightCrewDecoration.HeldKerbalProviderForTesting = savedHeld;
                StockUiFlightCrewDecoration.VesselContinuesProviderForTesting = savedContinues;
                CommittedActionDialog.TestHookForTesting = savedDialog;
                CrewModCompat.OnTimelineProviderForTesting = null;
            }
        }

        /// <summary>A cost at a later time that leaves only <paramref name="left"/> to spend.</summary>
        private static void SaveUp(double left)
        {
            Ledger.AddAction(new GameAction
            {
                UT = Planetarium.GetUniversalTime() + 1e6,
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = (float)(Funding.Instance.Funds - left),
                IncomeReason = null,
                DedupKey = SavingsReason
            }, LedgerRowWriter.StockApplied);
            ClickReservationGate.Invalidate();
        }

        private static void SpendSavings()
        {
            Ledger.RemoveWhere(a => a != null && a.DedupKey == SavingsReason, "crew-mod-hire-ingame-test");
            ClickReservationGate.Invalidate();
        }

        [InGameTest(Category = "CrewModHire", Scene = GameScenes.SPACECENTER,
            Description = "Ship Manifest's Hire keeps off the money a later cost needs, and hires with a priced row when there is enough")]
        public IEnumerator ShipManifestHire_KeepsOffReservedMoney()
        {
            if (!CrewModCompat.IsShipManifestLoaded) InGameAssert.Skip("Ship Manifest is not installed");
            if (Funding.Instance == null) InGameAssert.Skip("needs a career");
            ProtoCrewMember applicant = null;
            foreach (ProtoCrewMember kerbal in HighLogic.CurrentGame.CrewRoster.Applicants) { applicant = kerbal; break; }
            if (applicant == null) InGameAssert.Skip("needs an applicant");
            int dialogs = 0;
            Action<string, string, string> savedDialog = CommittedActionDialog.TestHookForTesting;
            try
            {
                CommittedActionDialog.TestHookForTesting = (title, reason, detail) => dialogs++;
                double before = Funding.Instance.Funds;
                SaveUp(10.0);
                Call(CrewModCompat.ShipManifestHire, null, applicant);
                InGameAssert.IsTrue(applicant.type == ProtoCrewMember.KerbalType.Applicant && Funding.Instance.Funds == before,
                    "a hire took money a later cost needs");
                InGameAssert.AreEqual(1, dialogs, "the refused hire raises one dialog");
                SpendSavings();

                Call(CrewModCompat.ShipManifestHire, null, applicant);
                InGameAssert.IsTrue(applicant.type == ProtoCrewMember.KerbalType.Crew, "the hire did not go ahead");
                double after = Funding.Instance.Funds;
                yield return new WaitForSeconds(SettleSeconds);
                GameAction row = HireRow(applicant.name);
                InGameAssert.IsTrue(row != null && Math.Abs(row.HireCost - (before - after)) < 1.0, "the hire has no row with its price");
                InGameAssert.IsTrue(Math.Abs(Funding.Instance.Funds - after) < 1.0, "the price was taken twice or given back");
                InGameAssert.AreEqual(1, dialogs, "an allowed hire raised a dialog");
                ParsekLog.Info("TestRunner", "Ship Manifest hire: refused, then hired '" + applicant.name + "'");
            }
            finally
            {
                SpendSavings();
                CommittedActionDialog.TestHookForTesting = savedDialog;
            }
        }

        [InGameTest(Category = "CrewModHire", Scene = GameScenes.SPACECENTER,
            Description = "TRP-Hire: refused when a later cost needs the money; else two kerbals get hire rows and the price is one cost row under the mod's name")]
        public IEnumerator TrpHire_FilesItsKerbalsAndItsPrice()
        {
            Type type = AccessTools.TypeByName(CrewModCompat.TrpHireTypeName);
            if (type == null) InGameAssert.Skip("TRP-Hire is not installed");
            if (Funding.Instance == null) InGameAssert.Skip("needs a career");
            CrewModCompat.Method hire = CrewModCompat.TrpHireScopes[0];
            KerbalRoster roster = HighLogic.CurrentGame.CrewRoster;
            var known = new List<ProtoCrewMember>(roster.Crew);
            int dialogs = 0;
            Action<string, string, string> savedDialog = CommittedActionDialog.TestHookForTesting;
            var host = new GameObject("Parsek TRP-Hire test");
            try
            {
                // The mod's screen without the Astronaut Complex around it: made, filled and not drawn.
                var screen = (MonoBehaviour)host.AddComponent(type);
                AccessTools.DeclaredMethod(type, "Initialize").Invoke(screen, new object[] { new Rect(0f, 0f, 100f, 100f) });
                screen.enabled = false;
                AccessTools.DeclaredField(type, "KBulki").SetValue(screen, 2);
                CommittedActionDialog.TestHookForTesting = (title, reason, detail) => dialogs++;

                double before = Funding.Instance.Funds, price = TrpHirePatch.CostOf(screen);
                int unexplained = UnexplainedChanges();
                InGameAssert.IsTrue(price > 0.0 && price < before, "the price is not one this career can pay: " + price);
                SaveUp(10.0);
                Call(hire, screen);
                InGameAssert.IsTrue(new List<ProtoCrewMember>(roster.Crew).Count == known.Count && Funding.Instance.Funds == before,
                    "a hire took money a later cost needs");
                InGameAssert.AreEqual(1, dialogs, "the refused hire raises one dialog");
                SpendSavings();

                Call(hire, screen);
                var made = new List<ProtoCrewMember>(roster.Crew);
                made.RemoveAll(known.Contains);
                InGameAssert.AreEqual(2, made.Count, "the mod did not make two kerbals");
                double after = Funding.Instance.Funds;
                InGameAssert.IsTrue(Math.Abs(before - after - price) < 1.0, "the mod took another price");
                // The mod opens the Astronaut Complex again, and stock pauses the game while it is open.
                yield return new WaitForSecondsRealtime(SettleSeconds);
                foreach (ProtoCrewMember kerbal in made)
                {
                    GameAction row = HireRow(kerbal.name);
                    InGameAssert.IsTrue(row != null && row.HireCost == 0f && row.IncomeReason == CrewModCompat.TrpHire
                        && row.KerbalRole == kerbal.trait, "no hire row for " + kerbal.name);
                }
                GameAction cost = Row(a => LiveOnlyIncome.IsModCostRow(a)
                    && ModMoneyScope.DisplayReason(a.IncomeReason) == "TRP-Hire: hiring");
                InGameAssert.IsTrue(cost != null && Math.Abs(cost.FundsSpent - price) < 1.0, "the price has no row of its own");
                InGameAssert.AreEqual(unexplained, UnexplainedChanges(), "the price is on the timeline a second time, without a name");
                InGameAssert.IsTrue(Math.Abs(Funding.Instance.Funds - after) < 1.0, "the price was taken twice or given back");
                InGameAssert.AreEqual(1, dialogs, "an allowed hire raised a dialog");
                ParsekLog.Info("TestRunner", "TRP-Hire: refused, then hired " + made.Count + " for one price");
            }
            finally
            {
                SpendSavings();
                CommittedActionDialog.TestHookForTesting = savedDialog;
                UnityEngine.Object.Destroy(host);
                // Closes the Astronaut Complex, which ends the pause.
                GameEvents.onGUIAstronautComplexDespawn.Fire();
            }
        }
    }
}
