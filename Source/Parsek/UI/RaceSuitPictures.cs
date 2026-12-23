using System;
using Expansions.Missions;
using Expansions.Serenity;
using UnityEngine;

namespace Parsek
{
    /// <summary>The pictures a player picks his look by.</summary>
    internal static class RaceSuitPictures
    {
        private const string Tag = "StartNew";

        /// <summary>
        /// The picture stock's crew list shows for a crew member in each suit, whose button opens the
        /// suit picker (the picker itself photographs live models). Decompiled KSP 1.12.5,
        /// <c>ProtoCrewMember.GetKerbalIconSuitPath</c> and <c>CrewListItem.SetKerbal</c>: the base and
        /// the slim one lie in the game's own textures, loaded before the main menu; the vintage and
        /// the future one lie in the bundle of their expansion and are null without it.
        /// </summary>
        internal static Texture[] Read()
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
    }
}
