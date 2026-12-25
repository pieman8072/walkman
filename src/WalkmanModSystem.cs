using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace Walkman
{
    /// <summary>
    /// The Walkman: an in-game remote for the YouTube Music desktop app (th-ch/youtube-music, "API Server" plugin).
    /// Music plays from the app on the player's own PC; the game only sends commands to it over localhost and shows
    /// what is playing. Optionally the song title is shared with nearby players (server keeps it in a watched attribute).
    /// </summary>
    public class WalkmanModSystem : ModSystem
    {
        public const string ModId = "walkman";
        public const string ChannelName = "walkman";

        /// <summary>Player entity watched attribute holding the shared "now playing" line (absent = nothing shared).</summary>
        public const string NowPlayingAttr = "walkmanNowPlaying";

        public static ServerConfig Config { get; private set; } = new ServerConfig();

        private ICoreServerAPI sapi;
        private readonly Dictionary<string, long> lastPacketMs = new Dictionary<string, long>();

        public WalkmanClient Client { get; private set; }

        public override void Start(ICoreAPI api)
        {
            base.Start(api);
            api.RegisterItemClass("walkman.Walkman", typeof(ItemWalkman));
            api.Network.RegisterChannel(ChannelName).RegisterMessageType<NowPlayingPacket>();
        }

        public override void StartServerSide(ICoreServerAPI sapi)
        {
            base.StartServerSide(sapi);
            this.sapi = sapi;
            ServerConfig config = null;
            bool unreadable = false;
            try
            {
                config = sapi.LoadModConfig<ServerConfig>(ModId + ".json");
            }
            catch (Exception e)
            {
                unreadable = true; // keep the file: one typo must not cost the owner all their settings
                Mod.Logger.Warning("Could not read ModConfig/{0}.json, using the defaults: {1}", ModId, e.Message);
            }
            if (config == null)
            {
                config = new ServerConfig();
                if (!unreadable) try { sapi.StoreModConfig(config, ModId + ".json"); } catch (Exception) { }
            }
            Config = config;

            sapi.Network.GetChannel(ChannelName).SetMessageHandler<NowPlayingPacket>(OnNowPlaying);
            // A shared line must never outlive the session it came from.
            sapi.Event.PlayerJoin += p => NowPlaying.Apply(p?.Entity, null);
            sapi.Event.PlayerDisconnect += p =>
            {
                NowPlaying.Apply(p?.Entity, null);
                if (p != null) lastPacketMs.Remove(p.PlayerUID);
            };

            if (config.SelfTestOnStart)
            {
                Mod.Logger.Notification("SelfTestOnStart is on: the self-test will run once the world is loaded.");
                new SelfTest(sapi, Mod.Logger).Schedule();
            }
        }

        private void OnNowPlaying(IServerPlayer fromPlayer, NowPlayingPacket packet)
        {
            if (fromPlayer?.Entity == null) return;
            long now = sapi.World.ElapsedMilliseconds;
            // Clients only send on change; anything faster than 4 a second is dropped (a cleared line always goes through).
            if (packet?.Title != null && lastPacketMs.TryGetValue(fromPlayer.PlayerUID, out long last) && now - last < 250) return;
            lastPacketMs[fromPlayer.PlayerUID] = now;
            NowPlaying.Apply(fromPlayer.Entity, Config.AllowSharing ? packet : null);
        }

        public override void StartClientSide(ICoreClientAPI capi)
        {
            base.StartClientSide(capi);
            Client = new WalkmanClient(capi, Mod);
            Client.Start();
        }

        public override void Dispose()
        {
            Client?.Dispose();
            Client = null;
            Config = new ServerConfig();
            base.Dispose();
        }
    }

    /// <summary>ModConfig/walkman.json on the server.</summary>
    public class ServerConfig
    {
        /// <summary>Let players show nearby players what they are listening to (each player can still turn it off on their Walkman).</summary>
        public bool AllowSharing { get; set; } = true;

        /// <summary>Run the self-test after the world loads (only CI turns this on).</summary>
        public bool SelfTestOnStart { get; set; } = false;
    }
}
