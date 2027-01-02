using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The words of the ends of a game (design 7.10, "Stages"): the winner's line, the finished stages, and the dialog at an end.
    internal static partial class SpaceRaceText
    {
        internal const string WhatNext = "What next...";
        internal const string WhatNextHover = "Play another stage, play on without points, or stop here.";
        internal const string StageHover = "Click to see the score as it was then.";
        internal const string StageShownHover = "Click to go back to the current score.";
        internal const string AtSpaceCenter = "You can choose this at the Space Center.";
        internal const string WholeGameHover = "The points of all stages together.";

        internal const string PlayStage = "Play another stage";
        internal const string PlayStageAbout = "You choose its end date. It starts when one more player chooses it too, and everybody starts at 0 points.";
        internal const string PlayOn = "Play on without points";
        internal const string PlayOnAbout = "As before, with your rivals. If two players start another stage later, you are in it, with what you flew since the end.";
        internal const string PlayStageNow = "You choose its end date. It starts at once for everybody, at 0 points.";
        internal const string PlayStageAgain = "Changes the end date you proposed.";
        internal const string PlayOnTakesBack = "Takes back your choice. ";
        internal const string StopHere = "Stop here";
        internal const string StopHereAbout = "Saves the game and goes to the main menu. You keep your points and can come back at any time.";
        internal const string Stopping = "Syncing what you flew. Then the game goes to the main menu.";
        internal const string OwnFirst = "What you flew has to be synced first.";
        internal const string StageEndUnreadable = "Write the end like this: 2027-01-31 20:00.";
        internal const string StageNotNow = "Not now: what you flew has to be synced first, or the next stage has started already.";
        internal const string NotSaved = "The game could not be saved, so it stays open.";
        internal const string StageLength = "The new end is at least a week and at most half a year from now. You can change it until the stage starts.";

        /// <summary>The stages have something to say beside the winner's line: there is more than one.</summary>
        internal static bool HasStages(SpaceRaceView view)
        {
            return view.Stages.Count > (view.Winners != null ? 1 : 0);
        }

        /// <summary><c>Ana wins with 14 points.</c> After a later stage <c>Bogdan wins this stage with 115 points. Whole game: Ana leads with 191 points.</c></summary>
        internal static string Winner(SpaceRaceView view)
        {
            RaceStageView last = view.Stages[view.Stages.Count - 1];
            string winner = Wins(last);
            return last.Stage == 1 ? winner : winner + " " + WholeGame(view, "with ") + ".";
        }

        /// <summary>While somebody has not synced since the end nobody has won yet: <c>So far Ana leads with 122 points.</c></summary>
        private static string Wins(RaceStageView stage)
        {
            List<string> names = stage.Winners.ConvertAll(Name);
            string soFar = stage.IsSettled ? "" : "So far ", what = stage.Stage == 1 ? "" : " this stage";
            if (names.Count == 0)
                return soFar + (stage.IsSettled ? "Nobody" : "nobody") + (stage.Stage == 1 ? " has points." : " gained points in this stage.");
            string points = PointsOf(stage.Winners[0].Gained);
            if (names.Count == 1)
                return soFar + names[0] + (stage.IsSettled ? " wins" : " leads") + what + " with " + points + ".";
            return stage.IsSettled ? "Joint winners" + (stage.Stage == 1 ? ": " : " of this stage: ") + RaceText.Listed(names) + ", " + points + " each."
                : soFar + RaceText.Listed(names) + " lead" + what + ", " + points + " each.";
        }

        /// <summary><c>Whole game: Ana leads, 191 points</c>.</summary>
        internal static string WholeGame(SpaceRaceView view, string with = null)
        {
            List<string> names = view.Leaders.ConvertAll(Name);
            if (names.Count == 0)
                return "Whole game: nobody has points";
            return "Whole game: " + RaceText.Listed(names) + (names.Count == 1 ? " leads" : " lead") + (with != null ? " " + with : ", ")
                + PointsOf(view.Leaders[0].Points) + (names.Count == 1 ? "" : " each");
        }

        /// <summary><c>To 31 Jan 2027: Ana won, 122 points</c>, in this PC's time.</summary>
        internal static string StageLine(RaceStageView stage)
        {
            List<string> names = stage.Winners.ConvertAll(Name);
            return "To " + stage.End.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture) + ": " + (stage.IsSettled ? "" : "so far ") + (names.Count == 0
                ? "nobody " + (stage.Stage == 1 ? "had" : "gained") + " points"
                : RaceText.Listed(names) + (stage.IsSettled ? " won, " : names.Count == 1 ? " leads, " : " lead, ") + PointsOf(stage.Winners[0].Gained) + (names.Count == 1 ? "" : " each"));
        }

        internal static string StageLineHover(RaceStageView stage, bool isShown)
        {
            string others = Others(stage), missing = NotArrived(stage);
            return (others.Length > 0 ? others + ". " : "") + (missing.Length > 0 ? missing + " " : "") + (isShown ? StageShownHover : StageHover);
        }

        /// <summary><c>Bogdan 69, Carol 31</c>; empty for a player alone.</summary>
        private static string Others(RaceStageView stage)
        {
            return string.Join(", ", stage.Others.ConvertAll(p => Name(p) + " " + p.Gained.ToShort()));
        }

        /// <summary>Empty when everything is here.</summary>
        private static string NotArrived(RaceStageView stage)
        {
            if (stage.Missing.Count == 0)
                return "";
            List<string> names = stage.Missing.ConvertAll(n => n == null ? "a rival" : RaceText.TypedName(n));
            return "The last share of " + RaceText.Listed(names) + " for it is not here yet.";
        }

        /// <summary>Of a player's column in a later stage: <c>191 points in the whole game</c>.</summary>
        internal static string InWholeGame(RacePlayerBlock player, Func<string, bool> fits = null)
        {
            string points = PointsOf(player.Points);
            return FirstThatFits(fits, points + " in the whole game", points + " in all", points);
        }

        private static string PointsOf(RacePoints points)
        {
            return points.ToShort() + " points";
        }

        // ------------------------------------------------------------------ the dialog at an end

        /// <summary><c>The game has ended. Ana wins with 122 points. Bogdan 69, Carol 31.</c></summary>
        /// <param name="waitsFor"><see cref="RaceStages.WaitsFor"/>.</param>
        internal static string AtTheEnd(SpaceRaceView view, List<string> waitsFor)
        {
            RaceStageView last = view.Stages[view.Stages.Count - 1];
            string text = last.Stage == 1 ? "The game has ended." : "Stage " + last.Stage.ToString(Ic) + " has ended.";
            text += " " + Wins(last);
            string others = Others(last), missing = NotArrived(last);
            if (others.Length > 0)
                text += " " + others + ".";
            if (last.Stage > 1)
                text += "\n" + WholeGame(view, "with ") + ".";
            List<string> rivals = waitsFor.FindAll(id => !IsLocal(view, id));
            if (rivals.Count > 0)
                text += "\n" + RaceText.Listed(NamesOf(view, rivals)) + (rivals.Count == 1 ? " has" : " have") + " not synced since the end, so this can still change.";
            return missing.Length > 0 ? text + "\n" + missing : text;
        }

        /// <summary>
        /// What the players chose so far, in a line of its own: <c>Ana wants to play another stage, until 28 Feb 2027, 20:00.</c> Empty
        /// while nobody chose another stage.
        /// </summary>
        /// <param name="own">The end that this player chose; null for none.</param>
        /// <param name="offer"><see cref="RaceStages.OfferTo"/>.</param>
        internal static string Choices(SpaceRaceView view, DateTime? own, StageOffer offer, DateTime now)
        {
            if (offer != null)
                return NamesOf(view, new List<string> { offer.By })[0] + " wants to play another stage"
                    + (offer.To.HasValue ? ", until " + RaceSetupText.LocalTime(offer.To.Value) + "." : ". The end date has to be a new one.");
            if (own == null)
                return "";
            string until = RaceSetupText.LocalTime(own.Value);
            return RaceStages.IsFarEnough(own.Value, now) ? "You chose another stage, until " + until + ". It starts when one more player chooses it too."
                : "You chose another stage, but its end, " + until + ", is less than a week away now.";
        }

        /// <summary>What the first button of the dialog does.</summary>
        internal static string PlayStageDoes(DateTime? own, StageOffer offer)
        {
            return offer == null ? own.HasValue ? PlayStageAgain : PlayStageAbout
                : offer.To.HasValue ? "Starts it now for everybody, until " + RaceSetupText.LocalTime(offer.To.Value) + ". Everybody starts at 0 points." : PlayStageNow;
        }

        private static List<string> NamesOf(SpaceRaceView view, List<string> players)
        {
            return players.ConvertAll(id =>
            {
                RacePlayerBlock player = view.Players.Find(p => p.PlayerId == id);
                return player == null ? "A rival" : Name(player);
            });
        }

        private static bool IsLocal(SpaceRaceView view, string playerId)
        {
            return view.Players.Exists(p => p.PlayerId == playerId && p.IsLocal);
        }
    }
}
