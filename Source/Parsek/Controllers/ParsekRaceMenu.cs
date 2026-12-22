using System;
using System.Collections;
using System.Reflection;
using Expansions.Missions;
using Expansions.Serenity;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Puts the Singleplayer or Multiplayer window behind the main menu's Start New (owner,
    /// 2026-12-22; multiplayer plan R1-14).
    ///
    /// <para>It replaces what the button calls and keeps what it called: stock's <c>NewGame</c>, or
    /// that of a mod that came first. Singleplayer calls the kept one, so a change another mod makes to
    /// stock's window still runs. Nothing else of the main menu is touched.</para>
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, false)]
    public sealed class ParsekRaceMenu : MonoBehaviour, IRaceSetupHost
    {
        internal const int MaxFramesToWait = 120;

        // Every single-player session passes here, and a race line in one is a finding (T-44).
        private const string Tag = "StartNew";

        private MainMenu menu;
        private Callback kept;
        private Texture[] suitPictures;

        internal RaceSetupDialog Dialog { get; private set; }

        /// <summary>Whether Start New opens our window.</summary>
        internal bool Installed => kept != null;

        public void Start()
        {
            Dialog = new RaceSetupDialog(this);
            StartCoroutine(TakeStartNew());
        }

        public void OnDestroy()
        {
            Dialog?.Close();
        }

        private IEnumerator TakeStartNew()
        {
            for (int frame = 0; frame < MaxFramesToWait; frame++)
            {
                yield return null;
                if (menu == null)
                    menu = FindObjectOfType<MainMenu>();
                TextProButton3D button = menu != null ? menu.newGameBtn : null;
                if (button == null || IsStillEmpty(button.onTap))
                    continue;
                kept = button.onTap;
                button.onTap = OnStartNew;
                ParsekLog.Verbose(Tag, "Start New taken: kept=" + kept.Method.DeclaringType?.Name + "."
                    + kept.Method.Name + " frame=" + frame);
                yield break;
            }
            ParsekLog.Warn(Tag, "Start New not found on the main menu, it stays as it is");
        }

        /// <summary>
        /// Whether a button still holds the do-nothing callback it was built with. <c>MainMenu.Start</c>
        /// writes the real one; taking the button before that would lose ours.
        /// </summary>
        internal static bool IsStillEmpty(Callback onTap)
        {
            return onTap == null || onTap.Method.DeclaringType?.DeclaringType == typeof(TextProButton3D);
        }

        private void OnStartNew()
        {
            Dialog.Press(RaceSetupAct.Open);
        }

        RaceSetupArt IRaceSetupHost.ReadArt()
        {
            return new RaceSetupArt
            {
                Skin = menu.guiSkinDef.SkinDef,
                Sandbox = menu.sandboxIcon,
                Science = menu.scienceSandboxIcon,
                Career = menu.careerIcon,
                Multiplayer = menu.scenarioIcon,
                Suits = suitPictures ?? (suitPictures = ReadSuitPictures()),
            };
        }

        /// <summary>
        /// The picture stock's crew list shows for a crew member in each suit, whose button opens the
        /// suit picker (the picker itself photographs live models). Decompiled KSP 1.12.5,
        /// <c>ProtoCrewMember.GetKerbalIconSuitPath</c> and <c>CrewListItem.SetKerbal</c>: the base and
        /// the slim one lie in the game's own textures, loaded before the main menu; the vintage and
        /// the future one lie in the bundle of their expansion and are null without it.
        /// </summary>
        private static Texture[] ReadSuitPictures()
        {
            const string icon = "kerbalicon_suit", expansionFolder = "Kerbals/Textures/kerbalIcons/";
            var pictures = new Texture[RaceLookTable.LookCount];
            string found = "";
            for (int look = 0; look < pictures.Length; look++)
            {
                RaceSuitStyle suit = RaceLookTable.LookAt(look).Suit;
                try
                {
                    pictures[look] = suit == RaceSuitStyle.Vintage ? MissionsUtils.METexture(expansionFolder + icon + "_vintage.tif")
                        : suit == RaceSuitStyle.Future ? SerenityUtils.SerenityTexture(expansionFolder + icon + "_future.tif")
                        : AssetBase.GetTexture(suit == RaceSuitStyle.Slim ? icon + "_slim" : icon);
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, "Suit picture " + suit + ": " + ex.GetType().Name + " " + ex.Message);
                }
                found += " " + suit + "=" + (pictures[look] != null ? pictures[look].width + "x" + pictures[look].height : "none");
            }
            ParsekLog.Info(Tag, "Suit pictures:" + found);
            return pictures;
        }

        RaceInstall IRaceSetupHost.ReadInstall(Game.Modes mode, GameParameters parameters, out string reason)
        {
            return ParsekRaceSetup.ReadInstall(mode, parameters, out reason);
        }

        bool IRaceSetupHost.CheckCreate(RaceCreateRequest request, Game.Modes mode, GameParameters parameters, out string reason)
        {
            return ParsekRaceSetup.TryPrepare(request, mode, parameters, out _, out _, out reason);
        }

        bool IRaceSetupHost.Create(RaceCreateRequest request, Game.Modes mode, GameParameters parameters, out string reason)
        {
            return ParsekRaceSetup.Create(request, mode, parameters, menu.DefaultFlagURL, out _, out reason);
        }

        bool IRaceSetupHost.ReadRace(string folder, out RaceJoinView view, out RaceInstall install, out string reason)
        {
            return ParsekRaceSetup.TryReadRace(folder, out view, out install, out reason);
        }

        bool IRaceSetupHost.Join(RaceJoinRequest request, out string reason)
        {
            return ParsekRaceSetup.Join(request, menu.DefaultFlagURL, out _, out reason);
        }

        void IRaceSetupHost.OpenStockNewGame()
        {
            kept();
        }

        RaceSaveScan IRaceSetupHost.FindSaves()
        {
            return RaceSaveScan.OfThisGame();
        }

        bool IRaceSetupHost.CanContinue => ResumeSaved != null;

        /// <summary>
        /// The code behind stock's Resume Saved (decompiled KSP 1.12.5, private: it reads and upgrades
        /// the save, fires <c>onGameStatePostLoad</c> and starts the game), so a game opened from here
        /// loads exactly as one opened there.
        /// </summary>
        internal static MethodInfo ResumeSaved => typeof(MainMenu).GetMethod("OnLoadDialogFinished",
            BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(string) }, null);

        void IRaceSetupHost.Continue(RaceSaveRow save)
        {
            ParsekLog.Info("Race", "Continue: save=" + save.Save + " raceId=" + save.RaceId);
            try
            {
                ResumeSaved.Invoke(menu, new object[] { save.Save });
            }
            catch (TargetInvocationException ex)
            {
                ParsekLog.Error("Race", "Continue: the save did not open: " + ex.InnerException);
            }
        }
    }
}
