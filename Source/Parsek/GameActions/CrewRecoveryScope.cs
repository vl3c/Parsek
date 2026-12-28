using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Who comes home while stock recovers a ship, for the money paid per kerbal: the reputation
    /// stock pays (<c>Reputation.onvesselRecoveryProcessing</c>) and a mod's own payment for a
    /// kerbal's return (<c>Patches/StrategiaPatches.cs</c>).
    ///
    /// <para>One return is a kerbal and the launch his seat left with (<c>Part.missionID</c>).
    /// The ship's id does not say it: a ship split off after a rewind point gets a new one when
    /// that part of the flight is flown again, and the return would be paid twice. The kerbal alone
    /// does not either: his next flight would count as the one a rewind put ahead of him.</para>
    ///
    /// <para>Set only by the patches in <c>Patches/CrewRecoveryPatches.cs</c>, each closing what it
    /// opened in a finalizer.</para>
    /// </summary>
    internal static class CrewRecoveryScope
    {
        /// <summary>What the player reads on the timeline for stock's reputation.</summary>
        internal const string Reason = "Crew recovered";

        /// <summary>One kerbal aboard and the launch his seat left with.</summary>
        internal struct Member
        {
            public string Name;
            public uint Launch;
        }

        private static IList<Member> aboard;
        private static IList<Member> payees;
        private static int nextPayee;
        private static int moneyDepth;

        /// <summary>Opens the recovery of a ship; returns what <see cref="Close"/> puts back.</summary>
        internal static IList<Member> Open(IList<Member> crew)
        {
            IList<Member> before = aboard;
            aboard = crew;
            return before;
        }

        internal static void Close(IList<Member> before)
        {
            aboard = before;
        }

        /// <summary>The subject of a payment for <paramref name="kerbal"/>'s return: with the
        /// launch while his ship is being recovered, else the name alone.</summary>
        internal static string SubjectOf(string kerbal)
        {
            for (int i = 0; aboard != null && i < aboard.Count; i++)
                if (aboard[i].Name == kerbal)
                    return SubjectOf(aboard[i]);
            return "kerbal " + kerbal;
        }

        private static string SubjectOf(Member member)
        {
            return "kerbal " + member.Name + " launch " + member.Launch.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Stock is about to pay <paramref name="perKerbal"/> reputation for each of
        /// <paramref name="crew"/>. False, and nothing opened, when there is nothing to pay (the
        /// stock game's amount is 0).
        /// </summary>
        internal static bool BeginPayments(float perKerbal, IList<Member> crew)
        {
            if (perKerbal == 0f || crew == null || crew.Count == 0 || payees != null)
                return false;
            payees = crew;
            nextPayee = 0;
            moneyDepth = -1;
            return true;
        }

        /// <summary>One payment starts: names the next kerbal's return. Nothing outside
        /// <see cref="BeginPayments"/>.</summary>
        internal static void NextPayment()
        {
            if (payees == null)
                return;
            if (moneyDepth >= 0)
                ModMoneyScope.CloseTo(moneyDepth);
            Member member = payees[nextPayee < payees.Count ? nextPayee : payees.Count - 1];
            nextPayee++;
            moneyDepth = ModMoneyScope.Open(ModMoneyScope.WithSubject(Reason, SubjectOf(member)));
        }

        internal static void EndPayments()
        {
            if (payees != null && moneyDepth >= 0)
                ModMoneyScope.CloseTo(moneyDepth);
            payees = null;
            moneyDepth = -1;
        }

        internal static void ResetForTesting()
        {
            EndPayments();
            aboard = null;
        }
    }
}
