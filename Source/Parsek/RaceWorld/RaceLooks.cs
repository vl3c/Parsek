using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary><see cref="RaceLooks.OwnGhosts"/> for the engine of the player's own flights.</summary>
    internal sealed class RaceOwnSuits : IGhostBuildOptionsSource
    {
        public GhostBuildOptions OptionsFor(int index, IPlaybackTrajectory traj) => RaceLooks.OwnGhosts;
    }

    /// <summary>
    /// Dresses the player's own kerbals in his race look (design 7.4): every crew kerbal when a
    /// scene loads, and each later one as it joins the crew. The race session owns it, so it exists
    /// in a running race only. It writes the fields stock's own suit picker writes, on the player's
    /// own kerbals, and nothing else.
    /// </summary>
    internal sealed class RaceLooks
    {
        private const string Tag = "RaceLooks";

        /// <summary>The one that dresses the crew now; null outside a running race.</summary>
        internal static RaceLooks Active { get; private set; }

        /// <summary>
        /// How the player's own ghosts are built now: in his look like his kerbals, who must not change
        /// color when a ghost becomes the real one. Null, so as recorded, outside a running race.
        /// </summary>
        internal static GhostBuildOptions OwnGhosts => Active?.ghosts;

        private readonly int look;
        private readonly GhostBuildOptions ghosts;
        private bool listening;

        /// <param name="look">Below 0 when no file of the race named one: nobody is dressed.</param>
        internal RaceLooks(int look)
        {
            this.look = look;
            if (look >= 0)
                ghosts = new GhostBuildOptions(new RaceLookDresser(look));
        }

        /// <summary>Dresses the crew the game has and follows the ones that join.</summary>
        internal void Start()
        {
            if (look < 0 || listening)
                return;
            IEnumerable<ProtoCrewMember> crew = CurrentCrew();
            if (crew == null)
                return;
            listening = true;
            Active = this;
            Listen(true);
            DressCrew(crew);
        }

        internal void Stop()
        {
            if (!listening)
                return;
            listening = false;
            if (Active == this)
                Active = null;
            Listen(false);
        }

        /// <summary>Dresses every kerbal of the crew not in the look; returns how many that were.</summary>
        internal int DressCrew(IEnumerable<ProtoCrewMember> crew)
        {
            int dressed = 0, kept = 0;
            foreach (ProtoCrewMember kerbal in crew)
            {
                if (Dress(kerbal))
                    dressed++;
                else
                    kept++;
            }
            ParsekLog.Info(Tag, "Dress pass: look=" + look + " dressed=" + dressed + " kept=" + kept);
            return dressed;
        }

        /// <summary>
        /// Dyes the suit stock has just put on a kerbal going outside, on the kerbal's own copies of the materials.
        /// Nothing of it is saved: the suit is put on anew each time.
        /// </summary>
        internal void DyeOutside(ProtoCrewMember kerbal, params Material[] suit)
        {
            if (!RaceLookDress.IsDressed(kerbal.type))
                return;
            int dyed = 0;
            foreach (Material cloth in suit)
                if (RaceSuitDye.Dye(cloth, kerbal.ComboId, look))
                    dyed++;
            if (dyed > 0)
                ParsekLog.Verbose(Tag, "Dyed " + kerbal.name + " look=" + look + " suit=" + kerbal.ComboId + " materials=" + dyed);
        }

        internal static ProtoCrewMember.KerbalSuit StockSuitOf(RaceSuitStyle style)
        {
            switch (style)
            {
                case RaceSuitStyle.Slim: return ProtoCrewMember.KerbalSuit.Slim;
                case RaceSuitStyle.Vintage: return ProtoCrewMember.KerbalSuit.Vintage;
                case RaceSuitStyle.Future: return ProtoCrewMember.KerbalSuit.Future;
                default: return ProtoCrewMember.KerbalSuit.Default;
            }
        }

        private static RaceSuitStyle StyleOf(ProtoCrewMember.KerbalSuit suit)
        {
            switch (suit)
            {
                case ProtoCrewMember.KerbalSuit.Slim: return RaceSuitStyle.Slim;
                case ProtoCrewMember.KerbalSuit.Vintage: return RaceSuitStyle.Vintage;
                case ProtoCrewMember.KerbalSuit.Future: return RaceSuitStyle.Future;
                default: return RaceSuitStyle.Base;
            }
        }

        private bool Dress(ProtoCrewMember kerbal)
        {
            // Stock ignores a suit whose expansion is not installed, and reads it back as the base one.
            bool installed = Expansions.ExpansionsLoader.IsExpansionKerbalSuitInstalled(
                StockSuitOf(RaceLookTable.LookAt(look).Suit));
            RaceDress wanted = RaceLookDress.DressFor(look, kerbal.gender == ProtoCrewMember.Gender.Female, installed);
            var worn = new RaceDress { Suit = StyleOf(kerbal.suit), StockSuit = kerbal.ComboId };
            bool ownTextures = kerbal.SuitTexturePath != null || kerbal.NormalTexturePath != null
                || kerbal.SpritePath != null;
            if (RaceLookDress.Wears(wanted, worn, ownTextures))
                return false;
            kerbal.suit = StockSuitOf(wanted.Suit);
            kerbal.ComboId = wanted.StockSuit;
            kerbal.SuitTexturePath = null;
            kerbal.NormalTexturePath = null;
            kerbal.SpritePath = null;
            return true;
        }

        private void OnKerbalAdded(ProtoCrewMember kerbal)
        {
            Joined(kerbal, kerbal.type, "added");
        }

        private void OnKerbalTypeChange(ProtoCrewMember kerbal, ProtoCrewMember.KerbalType from,
            ProtoCrewMember.KerbalType to)
        {
            Joined(kerbal, to, "was-" + from);
        }

        private void Joined(ProtoCrewMember kerbal, ProtoCrewMember.KerbalType type, string on)
        {
            if (RaceLookDress.IsDressed(type) && Dress(kerbal))
                ParsekLog.Verbose(Tag, "Dressed " + kerbal.name + " look=" + look + " on=" + on);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IEnumerable<ProtoCrewMember> CurrentCrew() => HighLogic.CurrentGame?.CrewRoster?.Crew;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Listen(bool on)
        {
            if (on)
            {
                GameEvents.onKerbalAdded.Add(OnKerbalAdded);
                GameEvents.onKerbalTypeChange.Add(OnKerbalTypeChange);
            }
            else
            {
                GameEvents.onKerbalAdded.Remove(OnKerbalAdded);
                GameEvents.onKerbalTypeChange.Remove(OnKerbalTypeChange);
            }
        }
    }
}
