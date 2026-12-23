namespace Parsek.Logistics
{
    /// <summary>
    /// The refusal tokens of a route trim (plan-route-loop-start-choice.md 2.1 and 2.8) and
    /// the ONE table that turns every trim token into a short player sentence: the
    /// selection tokens of <see cref="RouteTrimService.SelectionToChoice"/>, the apply
    /// tokens of <see cref="RouteTrimService.Apply"/> and every trim refusal token of a
    /// trimmed route analysis. It names no other type, so the creation funnel can name a
    /// token without pulling this table into the type knot; the analysis tokens are
    /// therefore spelled as literals here, and
    /// <c>RouteTrimServiceTests.Sentence_EveryTokenHasItsOwnSentence</c> reds when the
    /// analysis gains a token this table does not answer.
    /// </summary>
    internal static class RouteTrimRefusals
    {
        // ---- selection (the ticked rows) ----
        internal const string NothingTicked = "trim-nothing-ticked";
        internal const string Gap = "trim-gap";
        internal const string TailTicked = "trim-tail-ticked";
        internal const string EndsWithoutStop = "trim-ends-without-stop";
        internal const string EndsAtMining = "trim-ends-at-mining";
        internal const string DepartsMining = "trim-departs-mining";

        // ---- apply and the seam ----
        internal const string ArgInvalid = "trim-arg-invalid";
        internal const string NotEligible = "trim-not-eligible";
        internal const string RouteMissing = "trim-route-missing";
        internal const string RouteNotPaused = "trim-route-not-paused";
        internal const string RunInFlight = "trim-run-in-flight";
        internal const string RouteDormant = "trim-route-dormant";
        internal const string SourceMissing = "trim-source-missing";
        internal const string BreaksLink = "trim-breaks-link";

        /// <summary>The detail behind <see cref="NotEligible"/> when the trimmed route's loop
        /// cannot be built or ends before a stop's dock (<c>RouteTrimService.LoopUnitRefusal</c>).</summary>
        internal const string LoopNotBuildable = "trim-loop-not-buildable";

        /// <summary>The sentence of a token this table does not know.</summary>
        internal const string UnknownSentence = "The recorded flight cannot be repeated that way.";

        /// <summary>
        /// The short player sentence for <paramref name="token"/>: a selection, apply or
        /// analysis trim token, or the span-mismatch builder reasons a row's dry build
        /// carries. Any other builder reject reason or an unknown token reads
        /// <see cref="UnknownSentence"/>. Pure.
        /// </summary>
        internal static string Sentence(string token)
        {
            return OwnSentence(token) ?? AnalysisSentence(token) ?? UnknownSentence;
        }

        /// <summary>The sentence of a selection or apply token; null for any other.</summary>
        private static string OwnSentence(string token)
        {
            switch (token)
            {
                case NothingTicked: return "Tick the part of the flight the route repeats.";
                case Gap: return "The ticked sections must follow each other without a gap.";
                case TailTicked: return "Time docked and the time after the last dock are never part of a route.";
                case EndsWithoutStop: return "The route must end at a stop.";
                case EndsAtMining: return "The route must end at a stop, not at the mining site.";
                case DepartsMining: return "A route that mines starts at the mining site; tick it too.";
                case ArgInvalid: return "That trim choice is not valid.";
                case NotEligible: return UnknownSentence;
                case RouteMissing: return "That route no longer exists.";
                case RouteNotPaused: return "Pause the route to trim it.";
                case RunInFlight: return "A run is under way; trim after it has delivered.";
                case RouteDormant: return "This route does not exist yet at this point in time.";
                case SourceMissing: return "The mission this route was built from no longer exists.";
                case BreaksLink: return "The trim moves where this linked route starts or ends; unlink it first.";
                case LoopNotBuildable: return "That part of the flight cannot be repeated: the ship would never reach every stop.";
                default:
                    return null;
            }
        }

        /// <summary>The sentence of a route analysis trim token, or of a builder reason a
        /// row's dry build can carry; null for any other.</summary>
        private static string AnalysisSentence(string token)
        {
            switch (token)
            {
                case "no-contributing-harvest":
                    return "Nothing mined on this flight is delivered at a later stop.";
                case "unknown-start-kind":
                    return "That start is not known.";
                case "no-tree":
                    return "The mission this route was built from no longer exists.";
                case "start-window-not-found":
                case "end-window-not-found":
                    return "That stop is not in the recorded flight.";
                case "start-window-not-docking-port":
                    return "A route can only start at a stop docked through a docking port.";
                case "start-window-malformed":
                    return "The recording of that stop is incomplete.";
                case "no-later-window":
                    return "The ship docks nowhere after that stop.";
                case "start-overlaps-next-dock":
                    return "The ship docks again before it leaves that stop.";
                case "start-window-no-load":
                    return "Nothing was loaded at that stop.";
                case "start-is-default-origin":
                    return "The route already starts at that stop.";
                case "no-delivery-after-clamp":
                    return "Nothing taken on after the start is delivered later.";
                case "converted-input-not-mined":
                    return "A converter on the way uses cargo that was not mined on this flight.";
                case "every-stop-is-origin":
                    return "Every later stop is the starting depot itself.";
                case "end-not-after-start":
                    return "The route must end after it starts.";
                case "end-stop-delivers-nothing":
                    return "A route must end at a stop that receives cargo.";
                case "untracked-gain-in-flight":
                    return "The ship gained cargo with no recorded source on this flight.";
                case "origin-span-mismatch":
                case "harvest-span-mismatch":
                case "start-trim-unresolved":
                    return "The recorded flight cannot be cut cleanly at that point.";
                default:
                    return null;
            }
        }
    }
}
