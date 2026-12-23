using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The race of the loaded save, for one scene (design 15.7): the race mark, this PC's settings
    /// and the local copy of the race file. The race scenario opens and attaches it when the race
    /// is active and detaches it as the scene ends; a single-player save never has one.
    ///
    /// <para>Opening reads small files of the LOCAL race directory and writes nothing. Whatever is
    /// wrong with a file, the session opens without it and says why once: with no
    /// <c>local.cfg</c> there is no shared folder until the player names it again, and the name and
    /// look come from this player's own join record.</para>
    /// </summary>
    internal sealed class RaceSession
    {
        internal const string Tag = "Race";

        /// <summary>This player's own copy of the join record.</summary>
        internal const string OwnPlayerPath = "own/" + RaceManifestCodec.PlayerFileName;

        internal const string ReasonOtherRace = "other-race";
        internal const string ReasonOtherPlayer = "other-player";

        /// <summary>The attached session, or null. Written by <see cref="Attach"/> and <see cref="Detach"/> only.</summary>
        internal static RaceSession Current { get; private set; }

        internal readonly RaceLink Link;
        internal readonly RaceRuntime Runtime;
        internal readonly RaceSyncDriver Sync;

        /// <summary>Null when <c>local.cfg</c> did not read.</summary>
        internal readonly RaceLocal Local;

        /// <summary>The local copy of <c>race.cfg</c>; null when it did not read or is another race's.</summary>
        internal readonly RaceManifest Manifest;

        /// <summary>Null when neither <c>local.cfg</c> nor the join record read.</summary>
        internal readonly string DisplayName;

        /// <summary>-1 when neither <c>local.cfg</c> nor the join record read.</summary>
        internal readonly int Look = -1;

        /// <summary>The shared folder is named and its location is safe to use; it may still not be there.</summary>
        internal readonly bool HasFolder;

        /// <summary>Set once, by <see cref="Open"/>.</summary>
        internal RaceLooks Looks { get; private set; }

        private readonly IRaceFolder folder;

        /// <summary>The way to the shared folder; null when there is none to go to. Touches no file.</summary>
        internal IRaceTransport OpenTransport()
        {
            RaceFolder local = folder as RaceFolder;
            return HasFolder && local != null ? RaceMainThreadTransport.Open(Local.SharedFolderPath, local) : null;
        }

        /// <summary>
        /// Starts this session's exchange; <see cref="RaceSyncDriver.OnSessionStart"/> says when.
        /// </summary>
        /// <param name="transport">Null: nothing leaves this PC.</param>
        /// <param name="memory">Of this save and player.</param>
        /// <param name="inFlight">The scene is a flight.</param>
        /// <param name="loadedSave"><see cref="SyncInputs.LoadedSave"/>.</param>
        internal void StartSync(IPublicStateSource source, IRaceTransport transport, SyncMemory memory, bool inFlight, bool loadedSave)
        {
            Sync.OnSessionStart(source, new RaceClock(), transport, new SyncInputs
            {
                PlayerId = Link.PlayerId,
                RaceId = Link.RaceId,
                InFlight = inFlight,
                LoadedSave = loadedSave,
                RaceFormat = Manifest != null ? Manifest.RaceFormat : 0,
                Look = new StandingLook { DisplayName = DisplayName ?? "", Look = Look, SiteSlot = Link.SiteSlot },
                LastStandingDigest = Local?.LastStandingDigest,
                Memory = memory,
            });
        }

        private RaceSession(RaceLink link, IRaceFolder folder)
        {
            Link = link;
            this.folder = folder;
            Runtime = new RaceRuntime(this);
            Sync = new RaceSyncDriver(folder);

            RaceLocal local = null;
            RaceManifest manifest = null;
            PlayerManifest own = null;
            ConfigNode node;
            string reason;
            if (TryReadNode(folder, RaceManifestCodec.LocalFileName, out node, out reason))
                RaceManifestCodec.TryReadLocal(node, out local, out reason);
            LogRefused(RaceManifestCodec.LocalFileName, reason);
            Local = local;

            if (TryReadNode(folder, RaceManifestCodec.RaceFileName, out node, out reason)
                && RaceManifestCodec.TryReadRace(node, out manifest, out reason)
                && manifest.RaceId != link.RaceId)
            {
                manifest = null;
                reason = ReasonOtherRace;
            }
            LogRefused(RaceManifestCodec.RaceFileName, reason);
            Manifest = manifest;

            if (local != null)
            {
                DisplayName = local.DisplayName;
                Look = local.Look;
                HasFolder = RacePathRules.CheckRoot(local.SharedFolderPath);
                if (!HasFolder && local.SharedFolderPath != null)
                    LogRefused(RaceManifestCodec.KeySharedFolderPath, RaceReadReasons.UnsafePath);
                return;
            }
            if (TryReadNode(folder, OwnPlayerPath, out node, out reason)
                && RaceManifestCodec.TryReadPlayer(node, out own, out reason)
                && (own.PlayerId != link.PlayerId || !RaceSlots.IsOfRace(own, link.RaceId)))
            {
                reason = own.PlayerId != link.PlayerId ? ReasonOtherPlayer : ReasonOtherRace;
                own = null;
            }
            LogRefused(OwnPlayerPath, reason);
            if (own != null)
            {
                DisplayName = own.DisplayName;
                Look = own.Look;
            }
        }

        internal static RaceSession Open(RaceLink link, IRaceFolder folder)
        {
            var session = new RaceSession(link, folder);
            session.Looks = new RaceLooks(session.Look);
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Session: raceId={0} folder={1} name={2} look={3}",
                link.RaceId, session.HasFolder ? "set" : "missing", session.DisplayName ?? "", session.Look));
            return session;
        }

        /// <summary>Makes this the running session. Its scene's kerbals are in the roster by now.</summary>
        internal void Attach()
        {
            Current?.Looks.Stop();
            Current = this;
            Looks.Start();
        }

        /// <summary>Drops this session if it is still the attached one; a later one stays.</summary>
        internal void Detach()
        {
            Looks.Stop();
            if (Current == this)
                Current = null;
        }

        private static bool TryReadNode(IRaceFolder folder, string relativePath, out ConfigNode node, out string reason)
        {
            node = null;
            byte[] bytes;
            return folder.TryRead(relativePath, RaceCfgText.MaxBytes, out bytes, out reason)
                && RaceCfgText.TryParse(bytes, out node, out reason);
        }

        private static void LogRefused(string what, string reason)
        {
            if (reason != null)
                ParsekLog.Info(Tag, "Session: " + what + " not used, reason=" + reason);
        }
    }
}
