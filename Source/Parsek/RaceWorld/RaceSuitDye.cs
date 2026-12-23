using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>The color of a look on a stock suit that does not show it by itself (design 7.4), on a rival's ghost and on the player's own kerbal alike.</summary>
    internal static class RaceSuitDye
    {
        /// <summary>
        /// Gives a suit's material the look's color. The texture is multiplied by it, so the suit's stripes and
        /// details stay (seen in spike S3); face, eyes and hair have materials of their own.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Dye(Material cloth, string suit, int look)
        {
            int? dye = RaceLookTable.DyeOf(suit, look);
            if (dye == null || cloth == null)
                return false;
            cloth.color = ColorOf(dye.Value);
            return true;
        }

        internal static Color ColorOf(int rgb)
        {
            return new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);
        }
    }
}
