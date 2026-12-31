using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // What a player's flights left standing (design 6.1, 7.7): the vessels and the flags. A block with no
    // row is not written, as MILESTONES is not.
    internal static partial class StandingCodec
    {
        internal const string NodeLeftovers = "LEFTOVERS";
        internal const string NodeLeftover = "L";
        internal const string NodeFlags = "FLAGS";
        internal const string NodeFlag = "F";
        internal const string KeyFromUT = "fromUT";
        internal const string KeyUntilUT = "untilUT";
        internal const string KeyVesselType = "vtype";
        // One a hit: lost = <date> <number of a part in the shared craft> ...
        internal const string KeyLost = "lost";
        internal const int MaxLosses = 100;
        internal const string KeySite = "site";
        internal const string KeyPlacedBy = "placedBy";
        internal const string KeyPlaque = "plaque";
        internal const string KeyFlagUrl = "flagUrl";
        internal const string KeyBody = "body";
        internal const string KeyLat = "lat";
        internal const string KeyLon = "lon";
        internal const string KeyAlt = "alt";
        internal const string KeyRot = "rot";
        internal const string KeyPickupUT = "pickupUT";

        private static void AddStands(ConfigNode node, Standing s)
        {
            if (s.Leftovers.Count > 0)
            {
                ConfigNode leftovers = node.AddNode(NodeLeftovers);
                foreach (StandingLeftover leftover in s.Leftovers)
                {
                    ConfigNode row = leftovers.AddNode(NodeLeftover);
                    row.AddValue(KeyRecordingId, leftover.RecordingId);
                    row.AddValue(KeyFromUT, Number(leftover.FromUT));
                    row.AddValue(KeyUntilUT, NumberOrEmpty(leftover.UntilUT));
                    row.AddValue(KeyVesselType, leftover.TypeName ?? "");
                    leftover.Lost?.ForEach(loss => row.AddValue(KeyLost, Number(loss.UT) + " " + string.Join(" ", loss.Parts)));
                }
            }
            if (s.Flags.Count == 0)
                return;
            ConfigNode flags = node.AddNode(NodeFlags);
            foreach (StandingFlag flag in s.Flags)
            {
                ConfigNode row = flags.AddNode(NodeFlag);
                row.AddValue(KeyRecordingId, flag.RecordingId);
                row.AddValue(KeySite, RaceCfgText.Escape(flag.SiteName));
                row.AddValue(KeyPlacedBy, RaceCfgText.Escape(flag.PlacedBy));
                row.AddValue(KeyPlaque, RaceCfgText.Escape(flag.Plaque));
                row.AddValue(KeyFlagUrl, RaceCfgText.Escape(flag.FlagUrl));
                row.AddValue(KeyBody, RaceCfgText.Escape(flag.BodyName));
                row.AddValue(KeyLat, Number(flag.Latitude));
                row.AddValue(KeyLon, Number(flag.Longitude));
                row.AddValue(KeyAlt, Number(flag.Altitude));
                row.AddValue(KeyRot, string.Join(",", Array.ConvertAll(flag.Rotation, Number)));
                row.AddValue(KeyUT, Number(flag.UT));
                row.AddValue(KeyPickupUT, NumberOrEmpty(flag.PickupUT));
            }
        }

        /// <summary>These rows as a standing has them, to compare two states by.</summary>
        internal static string StandsText(IEnumerable<StandingLeftover> leftovers, IEnumerable<StandingFlag> flags)
        {
            var s = new Standing();
            s.Leftovers.AddRange(leftovers);
            s.Flags.AddRange(flags);
            var node = new ConfigNode(NodeStanding);
            AddStands(node, s);
            return RaceCfgText.Text(node, "\n");
        }

        private static string NumberOrEmpty(double? value)
        {
            return value.HasValue ? Number(value.Value) : "";
        }

        private static bool TryReadLeftovers(ConfigNode node, Standing s, out string reason)
        {
            reason = null;
            var flights = new HashSet<string>(StringComparer.Ordinal);
            foreach (ConfigNode row in Rows(node.GetNode(NodeLeftovers), NodeLeftover))
            {
                var leftover = new StandingLeftover { TypeName = Optional(row, KeyVesselType) };
                if (!TryReadId(row, KeyRecordingId, out leftover.RecordingId, out reason)
                    || !TryReadNumber(row, KeyFromUT, out leftover.FromUT, out reason)
                    || !TryReadEnd(row, KeyUntilUT, leftover.FromUT, out leftover.UntilUT, out reason)
                    || !TryReadLosses(row, leftover.FromUT, out leftover.Lost, out reason))
                    return false;
                if (!flights.Add(leftover.RecordingId))
                    return Refuse(DuplicatePrefix + NodeLeftover, out reason);
                s.Leftovers.Add(leftover);
            }
            return true;
        }

        private static bool TryReadLosses(ConfigNode row, double from, out List<StandingLoss> lost, out string reason)
        {
            lost = null;
            reason = null;
            string[] hits = row.GetValues(KeyLost);
            if (hits.Length > MaxLosses)
                return Bad(KeyLost, out reason);
            foreach (string hit in hits)
            {
                string[] words = hit.Split(' ');
                var loss = new StandingLoss { Parts = new List<uint>() };
                if (words.Length < 2 || words.Length > 1 + MaxLoopHiddenParts || !double.TryParse(words[0], NumberStyles.Float, CultureInfo.InvariantCulture, out loss.UT)
                    || double.IsInfinity(loss.UT) || !(loss.UT >= from))
                    return Bad(KeyLost, out reason);
                for (int i = 1; i < words.Length; i++)
                {
                    if (!uint.TryParse(words[i], NumberStyles.None, CultureInfo.InvariantCulture, out uint part))
                        return Bad(KeyLost, out reason);
                    loss.Parts.Add(part);
                }
                from = loss.UT;
                (lost = lost ?? new List<StandingLoss>()).Add(loss);
            }
            return true;
        }

        private static bool TryReadFlags(ConfigNode node, Standing s, out string reason)
        {
            reason = null;
            foreach (ConfigNode row in Rows(node.GetNode(NodeFlags), NodeFlag))
            {
                var flag = new StandingFlag
                {
                    SiteName = Typed(row, KeySite), PlacedBy = Typed(row, KeyPlacedBy), Plaque = Typed(row, KeyPlaque),
                    FlagUrl = Typed(row, KeyFlagUrl), BodyName = Typed(row, KeyBody),
                };
                if (!TryReadId(row, KeyRecordingId, out flag.RecordingId, out reason)
                    || !TryReadNumber(row, KeyLat, out flag.Latitude, out reason)
                    || !TryReadNumber(row, KeyLon, out flag.Longitude, out reason)
                    || !TryReadNumber(row, KeyAlt, out flag.Altitude, out reason)
                    || !TryReadRotation(row, out flag.Rotation, out reason)
                    || !TryReadNumber(row, KeyUT, out flag.UT, out reason)
                    || !TryReadEnd(row, KeyPickupUT, flag.UT, out flag.PickupUT, out reason))
                    return false;
                if (flag.BodyName.Length == 0)
                    return Refuse(RaceLinkCodec.MissingPrefix + KeyBody, out reason);
                s.Flags.Add(flag);
            }
            return true;
        }

        /// <summary>A date that may be empty, and never before <paramref name="from"/>.</summary>
        private static bool TryReadEnd(ConfigNode row, string key, double from, out double? end, out string reason)
        {
            end = null;
            reason = null;
            if (Optional(row, key) == null)
                return true;
            double ut;
            if (!TryReadNumber(row, key, out ut, out reason))
                return false;
            end = ut;
            return ut >= from || Bad(key, out reason);
        }

        private static bool TryReadRotation(ConfigNode row, out double[] rotation, out string reason)
        {
            rotation = new double[4];
            string text;
            if (!RaceLinkCodec.TryReadString(row, KeyRot, out text, out reason))
                return false;
            string[] parts = text.Split(',');
            for (int i = 0; i < rotation.Length; i++)
            {
                if (parts.Length != rotation.Length
                    || !double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out rotation[i])
                    || double.IsNaN(rotation[i]) || double.IsInfinity(rotation[i]))
                    return Bad(KeyRot, out reason);
            }
            return true;
        }

        private static string Typed(ConfigNode row, string key)
        {
            return RaceCfgText.Unescape(row.GetValue(key) ?? "");
        }
    }
}
