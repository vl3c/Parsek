using System;
using System.Collections.Generic;

namespace Parsek.UI.Gallery
{
    /// <summary>The Space Race window's whole mocked model: the game's name and the board as the window reads it.</summary>
    internal sealed class GuiMockSpaceRace
    {
        internal string Title;
        internal SpaceRaceView View;
    }

    /// <summary>
    /// Catalogue states for the Space Race window (multiplayer R4-12). The players' standings are written
    /// by hand; who holds what, the points, the marks and the texts come from the real
    /// <c>RaceBoard.Compute</c> and <c>RaceBoardPresentation.Build</c>.
    ///
    /// <para>Every date is at Kerbin, the Mun or Minmus: those rows are in view at this size, and only
    /// rows in view are drawn.</para>
    /// </summary>
    internal static class GuiMockSpaceRaceStates
    {
        private const int RectW = 900, RectH = 640;
        private const double DaySeconds = 21600;
        private const string Milestones = "milestones", Dates = "dates";
        private const string Own = "p2";

        internal static void Append(List<GuiMockState> into)
        {
            into.Add(New("spacerace.board.empty", Milestones, "A game nobody has shared anything of yet, two players.",
                new string[0], () => new RaceInputs().Player("p1", "Val", 0, 0).Player(Own, "Bill", 1, 1)));
            into.Add(New("spacerace.board.opening-tie", Milestones,
                "Three of four players reach space in the same second and share the first.",
                new string[0], OpeningDay));
            into.Add(New("spacerace.board.mid-race", Milestones,
                "A race under way: held, late and further dates, two on one day, and every mark.",
                new[] { "ClaimStatus.Unverified", "ClaimStatus.BadDate", "ClaimStatus.NotCheckedHere", "ClaimStatus.CannotWatchHere",
                    "ClaimStatus.ToolMarked", "ClaimStatus.UncountedParts", "ClaimStatus.AfterSaveMark", "ClaimStatus.NotInOrbit" },
                MidRace));
            into.Add(New("spacerace.dates.mid-race", Dates, "The same race by date.",
                new[] { "ClaimStatus.Unverified" }, MidRace));
            into.Add(New("spacerace.board.after-the-end", Milestones,
                "A race with no retakes after its end: a retake, one that cannot be checked, dates that came late, and one first shared after the end.",
                new[] { "ClaimStatus.SeenFirst", "ClaimStatus.HistoryIncomplete", "ClaimStatus.AfterTheEnd", "ClaimStatus.ArrivedLate" }, AfterTheEnd));
            into.Add(New("spacerace.board.final", Milestones, "The final board of a race with two winners.",
                new string[0], FinalBoard));
            into.Add(New("spacerace.board.joint-lead", Milestones, "Two players with the same points.",
                new string[0], JointLead));
        }

        private static GuiMockState New(string id, string tab, string note, string[] covers, Func<RaceInputs> build)
        {
            return new GuiMockState
            {
                Id = id,
                Window = GuiMockSession.SpaceRaceWindow,
                Tab = tab,
                RectW = RectW,
                RectH = RectH,
                Covers = covers,
                Note = note,
                Build = () => new GuiMockPayload
                {
                    Window = GuiMockSession.SpaceRaceWindow,
                    SpaceRace = new GuiMockSpaceRace { Title = "Mock race", View = build().View() },
                },
            };
        }

        private static RaceInputs FourPlayers()
        {
            return new RaceInputs().Player("p1", "Val", 0, 0).Player(Own, "Bill", 1, 1)
                .Player("p3", "Jebediah", 2, 2).Player("p4", "Bob", 3, 3);
        }

        private static RaceInputs OpeningDay()
        {
            return FourPlayers().At("p1", 1.2).At(Own, 1.1).At("p3", 1.1).At("p4", 1.3)
                .Reached("p1", "ReachedSpace", 1, 420.1).Reached(Own, "ReachedSpace", 1, 420.4)
                .Reached("p3", "ReachedSpace", 1, 420.9).Reached("p4", "ReachedSpace", 1, 433)
                .Reached("p1", "Kerbin/Orbit", 1, 900);
        }

        private static RaceInputs MidRace()
        {
            return FourPlayers().EndsIn(new TimeSpan(12, 4, 30, 0)).At("p1", 61.4).At(Own, 34.2).At("p3", 48).At("p4", 20.5)
                .Reached("p1", "ReachedSpace", 1, 420).Reached(Own, "ReachedSpace", 1, 401).Reached("p3", "ReachedSpace", 2, 380)
                .Reached("p1", "Kerbin/Orbit", 2, 900).Reached(Own, "Kerbin/Orbit", 4, 880)
                .Reached("p1", "Kerbin/Spacewalk", 3, 2000).Docked("p1", 9, 3000).Docked("p3", 6, 1500, onGround: true)
                .Reached("p1", "Mun/Flyby", 11, 6000).Reached("p3", "Mun/Flyby", 11, 5000).Reached("p4", "Mun/Flyby", 15, 100)
                .Reached("p1", "Mun/Orbit", 11, 9000).Reached("p1", "Mun/Orbit", 30, 9000).Reached("p1", "Mun/Orbit", 44, 9000)
                .Reached("p3", "Mun/Landing", 31, 8045).Claimed("p1", "Mun/Landing", 28, 100)
                .Reached("p3", "Mun/FlagPlant", 31, 9100).Claimed("p4", "Kerbin/Orbit", double.PositiveInfinity, 0)
                .Newer("p4").HereWithout("Minmus").Reached("p1", "Minmus/Flyby", 52, 1200).Reached("p1", "Minmus/Orbit", 53, 1200)
                .Reached("p3", "Kerbin/Orbit", 1, 7000).Cheated("p3").WithMod("p3", "MechJeb2")
                .Reached(Own, "Mun/Flyby", 20, 500).WithPart(Own, "mod.engine")
                .Reached(Own, "Mun/Orbit", 33, 700).SaveMarked(Own, 32).Differs("p1", RaceDisclosure.DiffersInTree)
                .Lists("LV-X2 Engine", "Mk5 Pod", "Big Tank");
        }

        private static RaceInputs AfterTheEnd()
        {
            return FourPlayers().At("p1", 61.4).At(Own, 34.2).At("p3", 48).At("p4", 20.5)
                .Reached("p1", "Mun/Landing", 40, 9000).Reached("p3", "Mun/Orbit", 12, 700)
                .NextShare().OwnKnows("p1").Reached(Own, "Mun/Landing", 31, 8000).Reached("p4", "Mun/Flyby", 14, 2000)
                .Reached("p3", "Mun/Flyby", 13, 600).Ends().CameLate("p3")
                .NextShare().Reached("p1", "Kerbin/Orbit", 2, 900);
        }

        private static RaceInputs FinalBoard()
        {
            return JointLead().Ends(true).NextShare().Reached("p4", "Mun/Flyby", 14, 2000);
        }

        private static RaceInputs JointLead()
        {
            return FourPlayers().At("p1", 100).At(Own, 100).At("p3", 90).At("p4", 85)
                .Reached("p1", "Mun/Orbit", 20, 100).Reached("p1", "ReachedSpace", 1, 500)
                .Reached(Own, "Kerbin/Rendezvous", 30, 100).Docked(Own, 30, 900).Reached(Own, "Kerbin/Spacewalk", 30, 1500)
                .Reached("p3", "Kerbin/Orbit", 3, 100);
        }

        /// <summary>The standings of a race under construction, and the one call that turns them into what the window draws.</summary>
        internal sealed class RaceInputs
        {
            private readonly List<Standing> standings = new List<Standing>();
            private readonly Dictionary<string, Standing> beforeEnd = new Dictionary<string, Standing>();
            private Standing ownOlder;
            private DateTime? end;
            private bool showFinal;
            private string late;
            private string[] bodies;
            private string[] uncountedInstalled = new string[0];
            private int flights;

            internal RaceInputs Player(string id, string name, int look, int site)
            {
                standings.Add(new Standing
                {
                    PlayerId = id, Seq = 1, FormatClass = RaceFormatClass.Current,
                    ExportedRealTime = DateTime.UtcNow.AddHours(-1 - standings.Count * 30),
                    Look = new StandingLook { DisplayName = name, Look = look, SiteSlot = site },
                });
                return this;
            }

            /// <summary>How far the player's own game is, in days.</summary>
            internal RaceInputs At(string player, double day)
            {
                Of(player).FrontierUT = day * DaySeconds;
                return this;
            }

            /// <summary>A date with a shared flight that shows it.</summary>
            internal RaceInputs Reached(string player, string milestone, int day, double secondOfDay)
            {
                double ut = (day - 1) * DaySeconds + secondOfDay;
                string id = "flight" + ++flights;
                Of(player).Recordings.Add(new StandingRecording { Id = id, TreeId = id, StartUT = ut - 300, EndUT = ut + 3000 });
                return Add(player, milestone, ut, id);
            }

            internal RaceInputs Docked(string player, int day, double secondOfDay, bool onGround = false)
            {
                Reached(player, "Kerbin/Docking", day, secondOfDay);
                List<StandingMilestone> dates = Of(player).Milestones;
                StandingMilestone date = dates[dates.Count - 1];
                date.InOrbit = !onGround;
                dates[dates.Count - 1] = date;
                return this;
            }

            /// <summary>The player's last flight was flown with a cheat.</summary>
            internal RaceInputs Cheated(string player)
            {
                StandingRecording last = Of(player).Recordings[Of(player).Recordings.Count - 1];
                last.Tools.Add(new StandingMark { MarkKind = "CheatOption", UT = last.StartUT });
                return this;
            }

            /// <summary>The player's game has a mod that the race was not made with.</summary>
            internal RaceInputs WithMod(string player, string mod)
            {
                var mods = new ConfigNode("MOD_LIST");
                mods.AddNode("MOD").AddValue("id", mod);
                Of(player).Game.Mods = mods;
                return this;
            }

            /// <summary>The player's last flight had a part that does not count.</summary>
            internal RaceInputs WithPart(string player, string part)
            {
                StandingRecording last = Of(player).Recordings[Of(player).Recordings.Count - 1];
                last.Uncounted.Add(new StandingMark { MarkKind = UncountedPathWalk.WhyOutside, Detail = part, UT = last.StartUT });
                return this;
            }

            /// <summary>Nothing from this day on scores.</summary>
            internal RaceInputs SaveMarked(string player, int day)
            {
                Of(player).SaveMarks.Add(new StandingMark
                    { MarkKind = SpaceRaceText.ResearchMark, Detail = "node", UT = (day - 1) * DaySeconds });
                return this;
            }

            /// <summary>The player's install is not the race's.</summary>
            internal RaceInputs Differs(string player, string what)
            {
                Of(player).Game.ContentDiffers = what;
                return this;
            }

            /// <summary>The installed parts that do not count.</summary>
            internal RaceInputs Lists(params string[] titles)
            {
                uncountedInstalled = titles;
                return this;
            }

            /// <summary>A date without a flight.</summary>
            internal RaceInputs Claimed(string player, string milestone, double day, double secondOfDay)
            {
                return Add(player, milestone, (day - 1) * DaySeconds + secondOfDay, "");
            }

            /// <summary>The player shared with a newer Parsek.</summary>
            internal RaceInputs Newer(string player)
            {
                Of(player).FormatClass = RaceFormatClass.Newer;
                return this;
            }

            /// <summary>What follows is first shared in everybody's next standing.</summary>
            internal RaceInputs NextShare()
            {
                foreach (Standing s in standings)
                    s.Seq++;
                return this;
            }

            /// <summary>A race with no retakes, in which the own standing of now was written with the rival's one before it known.</summary>
            internal RaceInputs OwnKnows(string rival)
            {
                ownOlder = new Standing { PlayerId = Own, Seq = Of(Own).Seq };
                ownOlder.Seen[rival] = Of(Own).Seen[rival] = Of(rival).Seq - 1;
                return this;
            }

            /// <summary>The race goes on for so much real time.</summary>
            internal RaceInputs EndsIn(TimeSpan left)
            {
                end = DateTime.UtcNow + left;
                return this;
            }

            /// <summary>The race is over, and the standings of now are the ones that count.</summary>
            /// <param name="show">The window shows them, not what comes after.</param>
            internal RaceInputs Ends(bool show = false)
            {
                showFinal = show;
                end = DateTime.UtcNow.AddHours(-3);
                foreach (Standing s in standings)
                {
                    var then = new Standing
                    {
                        PlayerId = s.PlayerId, Seq = s.Seq, FormatClass = s.FormatClass, ExportedRealTime = s.ExportedRealTime,
                        Look = s.Look, FrontierUT = s.FrontierUT,
                    };
                    then.Recordings.AddRange(s.Recordings);
                    then.Milestones.AddRange(s.Milestones);
                    foreach (string rival in s.Seen.Keys)
                        then.Seen[rival] = s.Seen[rival];
                    beforeEnd[s.PlayerId] = then;
                }
                return this;
            }

            /// <summary>The rival's standing that counts got here only after the end.</summary>
            internal RaceInputs CameLate(string player)
            {
                late = player;
                return this;
            }

            /// <summary>The local game lacks a body.</summary>
            internal RaceInputs HereWithout(string body)
            {
                bodies = Array.FindAll(new[] { "Kerbin", "Mun", "Minmus" }, b => b != body);
                return this;
            }

            internal SpaceRaceView View()
            {
                var rivals = new List<RivalStandingVerdict>();
                foreach (Standing s in standings)
                {
                    if (s.PlayerId != Own)
                        rivals.Add(new RivalStandingVerdict
                        {
                            PlayerId = s.PlayerId, Shared = s, BeforeEnd = AtTheEnd(s.PlayerId), Kept = _ => null,
                            SeenFrom = seq => s.PlayerId == late && seq == AtTheEnd(late).Seq ? end + new TimeSpan(2, 0, 0) : null,
                        });
                }
                Standing own = Of(Own);
                var race = new RaceManifest
                {
                    LadderId = RaceFormat.LadderStandard1,
                    ModList = new ConfigNode(),
                    Calendar = RaceCalendar.Write(GameCalendar.StockKerbin),
                    SiteTableId = RaceFormat.SiteTableKerbinEquator1,
                    NoRetakes = ownOlder != null,
                    EndRealTime = end,
                };
                List<RacePlayerRecord> players = RacePlayerRecords.Build(rivals, Own, own.Look, own, AtTheEnd(Own),
                    seq => ownOlder != null && ownOlder.Seq == seq ? ownOlder : null);
                RaceBoard board = RaceBoard.Compute(race, players, bodies);
                RaceFinal final = RaceFinal.Compute(race, players, bodies, DateTime.UtcNow);
                if (final != null)
                    RaceFinal.NoteShares(board, end);
                SpaceRaceView view = RaceBoardPresentation.Build(board, race, Own, player => player != "p4", final, showFinal);
                view.UncountedInstalled = uncountedInstalled;
                return view;
            }

            private Standing AtTheEnd(string player)
            {
                Standing standing;
                beforeEnd.TryGetValue(player, out standing);
                return standing;
            }

            private RaceInputs Add(string player, string milestone, double ut, string flight)
            {
                Of(player).Milestones.Add(new StandingMilestone { MilestoneId = milestone, UT = ut, RecordingId = flight, Since = Of(player).Seq });
                return this;
            }

            private Standing Of(string player)
            {
                return standings.Find(s => s.PlayerId == player);
            }
        }
    }
}
