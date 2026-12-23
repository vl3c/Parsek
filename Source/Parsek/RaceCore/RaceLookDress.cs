namespace Parsek
{
    /// <summary>The suit a race kerbal wears: the suit and stock's name for its color variant.</summary>
    internal struct RaceDress
    {
        internal RaceSuitStyle Suit;

        /// <summary><c>ProtoCrewMember.ComboId</c>.</summary>
        internal string StockSuit;
    }

    /// <summary>
    /// Who wears the player's look, and what that is (design 7.4). The race suit is locked, so there
    /// is one rule for a kerbal that joins the crew and for one already in it at a load, and no state
    /// to keep: a new save's starting crew, a changed look, an expansion added or removed and a suit
    /// set by another path are all a crew kerbal not in the look.
    /// </summary>
    internal static class RaceLookDress
    {
        internal static RaceDress DressFor(int look, bool female, bool suitInstalled)
        {
            string replacement = suitInstalled ? null : RaceLookTable.ReplacementSuitFor(look, female);
            return replacement == null
                ? new RaceDress { Suit = RaceLookTable.LookAt(look).Suit, StockSuit = RaceLookTable.StockSuitFor(look, female) }
                : new RaceDress { Suit = RaceSuitStyle.Base, StockSuit = replacement };
        }

        /// <summary>Applicants, tourists and kerbals waiting for rescue are nobody's crew yet.</summary>
        internal static bool IsDressed(ProtoCrewMember.KerbalType type)
        {
            return type == ProtoCrewMember.KerbalType.Crew;
        }

        /// <param name="ownTextures">The kerbal has a suit texture of its own, which stock puts on
        /// before the named suit (<c>KerbalEVA.OnStart</c>).</param>
        internal static bool Wears(RaceDress wanted, RaceDress worn, bool ownTextures)
        {
            return !ownTextures && worn.Suit == wanted.Suit && worn.StockSuit == wanted.StockSuit;
        }
    }
}
