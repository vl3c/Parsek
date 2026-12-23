using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// A flag a rival planted (design 7.7): where it stands, from when until when, and what its plaque
    /// says. Read from the rival's standing alone; every text in it is cleaned. Pure.
    /// </summary>
    internal sealed class RivalFlag
    {
        internal const string DroppedNoBody = "no-body";
        internal const string DroppedNoPlace = "no-place";
        internal const string DroppedLaunchArea = "launch-area";
        internal const string DroppedTooMany = "too-many";

        /// <summary>The most flags of one rival, so that a made-up standing cannot fill the scene.</summary>
        internal const int MaxPerRival = 300;

        // As much as stock's own dialog lets a player type.
        internal const int MaxSiteLength = 64;
        internal const int MaxPlaqueLength = 1000;
        internal const int MaxPlaqueLines = 20;

        internal const string UnnamedSite = "Flag";

        internal string PlayerId;
        internal string RecordingId;
        internal string SiteName;
        /// <summary>The whole text of the plaque: what the rival wrote, then who planted it, for which player, and when.</summary>
        internal string PlaqueText;
        /// <summary>The picture's path in the rival's install; it may name nothing here.</summary>
        internal string FlagUrl;
        internal string BodyName;
        internal double Latitude;
        internal double Longitude;
        internal double Altitude;
        /// <summary>Relative to the surface: x, y, z, w; of length one.</summary>
        internal double[] Rotation;
        internal double FromUT;
        /// <summary><see cref="RivalLeftover.OpenEndUT"/> while it still stands.</summary>
        internal double UntilUT;

        internal bool StandsAt(double ut) => ut >= FromUT && ut < UntilUT;

        /// <summary>The flags of one rival that this install can show, in the standing's order.</summary>
        /// <param name="playerName">The rival's own name.</param>
        /// <param name="calendar">The race's (<see cref="RaceCalendar"/>): the plaque has the date as the board writes it.</param>
        /// <param name="dropped">Called with the reason for each of the others.</param>
        internal static List<RivalFlag> Read(string playerId, string playerName, IReadOnlyList<StandingFlag> rows,
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, GameCalendar calendar, Action<string> dropped)
        {
            var flags = new List<RivalFlag>();
            foreach (StandingFlag row in rows)
            {
                string reason = null;
                double longitude = Math.IEEERemainder(row.Longitude, 360.0);
                if (!bodies(row.BodyName).HasValue)
                    reason = DroppedNoBody;
                else if (!(Math.Abs(row.Latitude) <= 90.0))
                    reason = DroppedNoPlace;
                else if (SiteTable.IsInLaunchArea(row.BodyName, row.Latitude, longitude))
                    reason = DroppedLaunchArea;
                else if (flags.Count == MaxPerRival)
                    reason = DroppedTooMany;
                if (reason != null)
                {
                    dropped(reason);
                    continue;
                }
                flags.Add(new RivalFlag
                {
                    PlayerId = playerId,
                    RecordingId = row.RecordingId,
                    SiteName = Cleaned(row.SiteName, MaxSiteLength, 1) ?? UnnamedSite,
                    PlaqueText = PlaqueOf(Cleaned(row.Plaque, MaxPlaqueLength, MaxPlaqueLines), Cleaned(row.PlacedBy, MaxSiteLength, 1),
                        RaceText.CleanName(playerName), RaceDate.Of(row.UT, calendar)),
                    FlagUrl = row.FlagUrl,
                    BodyName = row.BodyName,
                    Latitude = row.Latitude,
                    Longitude = longitude,
                    Altitude = row.Altitude,
                    Rotation = Normalized(row.Rotation),
                    FromUT = row.UT,
                    UntilUT = Math.Min(row.PickupUT ?? RivalLeftover.OpenEndUT, RivalLeftover.OpenEndUT),
                });
            }
            return flags;
        }

        /// <summary>Stock's dialog has no place of its own for the last three lines. Clean texts only; null for none.</summary>
        internal static string PlaqueOf(string text, string placedBy, string playerName, RaceDate when)
        {
            string planted = "Planted by " + (placedBy != null ? placedBy + "\nPlayer: " + playerName : playerName);
            if (when.IsKnown)
                planted += "\nDay" + RaceText.DayAndTime(when).Substring("day".Length);
            return text != null ? text + "\n\n" + planted : planted;
        }

        private static string Cleaned(string text, int maxLength, int maxLines)
        {
            // Stock's dialog makes a line break of a typed \n.
            string clean = RaceText.Clean((text ?? "").Replace('\\', '/'), maxLength, maxLines);
            return clean == RaceText.NoText ? null : clean;
        }

        private static double[] Normalized(double[] q)
        {
            double length = q != null && q.Length == 4 ? Math.Sqrt(q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3]) : 0.0;
            // A turn that is none, or too large to be measured.
            if (!(length > 1e-6) || double.IsInfinity(length))
                return new[] { 0.0, 0.0, 0.0, 1.0 };
            return new[] { q[0] / length, q[1] / length, q[2] / length, q[3] / length };
        }
    }
}
