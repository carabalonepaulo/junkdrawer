using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace JunkDrawer;

public partial class JunkDrawerModSystem : ModSystem
{
    public const string ModId = "junkdrawer";
    public const string ConfigFileName = "junkdrawer.json";
    public const string ChannelName = "junkdrawer:net";

    internal static JunkDrawerModSystem? Instance;
    public static ICoreServerAPI? ServerApi;
    public static ICoreClientAPI? ClientApi;
    public static JunkDrawerConfig ServerConfig { get; internal set; } = new();
    public static JunkDrawerConfig ClientConfig { get; internal set; } = new();

    internal ICoreAPI? Api;
    internal ConfigBackend Backend = ConfigBackend.FallbackOnly;
    internal JunkDrawerConfig Config = new();
    private bool _applyingConfig;
    private bool _clientApplyingConfig;
    private bool _clientConfigSynced;
    private long _configRevision;
    private long _clientConfigRevision;
    private IServerNetworkChannel? _serverChannel;
    private IClientNetworkChannel? _clientChannel;

    public override double ExecuteOrder() => 1.0;

    public override void StartPre(ICoreAPI api)
    {
        Api = api;
        Instance = this;
        Backend = ConfigBackend.Detect(api);

        if (Backend.IsExternal)
        {
            bool ok = Backend.Register(api, Config, OnExternalSettingChanged, OnExternalConfigSaved);
            if (!ok)
            {
                Backend = ConfigBackend.FallbackOnly;
                api.Logger.Warning("[JunkDrawer] Config manager registration failed; using fallback JSON config.");
            }
        }

        if (api.Side == EnumAppSide.Server)
        {
            if (!Backend.IsExternal)
            {
                try
                {
                    var loaded = api.LoadModConfig<JunkDrawerConfig>(ConfigFileName);
                    if (loaded != null) Config = loaded;
                }
                catch (Exception e)
                {
                    api.Logger.Warning("[JunkDrawer] Could not read {0}; using defaults. {1}", ConfigFileName, e.Message);
                    Config = new JunkDrawerConfig();
                }
            }

            Config.Normalize();
            ServerConfig = Config;
            _configRevision = 1;

            if (!Backend.IsExternal)
            {
                try { api.StoreModConfig(Config, ConfigFileName); }
                catch (Exception e) { api.Logger.Warning("[JunkDrawer] Could not write {0}: {1}", ConfigFileName, e.Message); }
            }
        }
        else
        {
            ClientConfig = new JunkDrawerConfig();
        }
    }

    public override void Start(ICoreAPI api)
    {
        Api = api;

        // Shared by both sides (the server and client mod systems live in the same process in
        // singleplayer), so the patch set is applied once per process.
        JunkDrawerPatches.EnsurePatched(api);

        if (api is ICoreServerAPI sapi)
        {
            ServerApi = sapi;
            _serverChannel = sapi.Network.RegisterChannel(ChannelName)
                .RegisterMessageType<ConfigSnapshotPacket>()
                .RegisterMessageType<ConfigChangeRequestPacket>()
                .SetMessageHandler<ConfigChangeRequestPacket>(OnConfigChangeRequestPacket);
        }
        else if (api is ICoreClientAPI capi)
        {
            ClientApi = capi;
            _clientChannel = capi.Network.RegisterChannel(ChannelName)
                .RegisterMessageType<ConfigSnapshotPacket>()
                .RegisterMessageType<ConfigChangeRequestPacket>()
                .SetMessageHandler<ConfigSnapshotPacket>(OnConfigSnapshot);
        }
    }

    private void OnExternalSettingChanged(string code)
    {
        if (_applyingConfig || _clientApplyingConfig) return;
        Backend.PullExternalInto(Config);

        if (Api?.Side == EnumAppSide.Server)
        {
            bool changed = Config.Normalize();
            ServerConfig = Config;
            if (changed)
            {
                _applyingConfig = true;
                try { Backend.PushAndSave(Config); }
                finally { _applyingConfig = false; }
            }
            ApplyOnlineSlotCounts();
            SyncPersistenceForOnlinePlayers();
            BumpAndBroadcast();
            return;
        }

        if (Api?.Side == EnumAppSide.Client)
        {
            // A settings-screen edit on the client only changes the local ConfigKit/ConfigLib
            // object. Forward it to the server (which enforces controlserver and remains the
            // single source of truth) so it takes effect like a command. Skip joins/syncs.
            if (!_clientConfigSynced || _clientChannel == null) return;
            int count = Math.Clamp(Config.TrashSlots.Count, JunkDrawerLimits.MinTrashSlots, JunkDrawerLimits.MaxTrashSlots);
            bool persist = Config.TrashSlots.PersistContents;
            if (count == ClientConfig.TrashSlots.Count && persist == ClientConfig.TrashSlots.PersistContents) return;
            try
            {
                _clientChannel.SendPacket(new ConfigChangeRequestPacket { TrashSlotCount = count, PersistContents = persist });
            }
            catch (Exception e)
            {
                Api?.Logger.Warning("[JunkDrawer] Could not send config change: {0}", e.Message);
            }
        }
    }

    private void OnConfigChangeRequestPacket(IServerPlayer player, ConfigChangeRequestPacket packet)
    {
        if (player == null || packet == null) return;
        if (!player.HasPrivilege(Privilege.controlserver)) return;

        int count = Math.Clamp(packet.TrashSlotCount, JunkDrawerLimits.MinTrashSlots, JunkDrawerLimits.MaxTrashSlots);
        bool persist = packet.PersistContents;
        if (count == ServerConfig.TrashSlots.Count && persist == ServerConfig.TrashSlots.PersistContents) return;

        ApplyServerConfigMutation(cfg =>
        {
            cfg.TrashSlots.Count = count;
            cfg.TrashSlots.PersistContents = persist;
        });
    }

    private void OnExternalConfigSaved()
    {
        // The change event already broadcast the new values.
    }

    internal ConfigSnapshotPacket BuildSnapshot() => new()
    {
        Revision = _configRevision,
        TrashSlotCount = ServerConfig.TrashSlots.Count,
        PersistContents = ServerConfig.TrashSlots.PersistContents
    };

    private void BumpAndBroadcast()
    {
        _configRevision++;
        if (ServerApi == null) return;
        ConfigSnapshotPacket snapshot = BuildSnapshot();
        foreach (var player in ServerApi.World.AllOnlinePlayers)
        {
            if (player is IServerPlayer sp)
            {
                _serverChannel?.SendPacket(snapshot, sp);
            }
        }
    }

    private void SendConfigTo(IServerPlayer player)
    {
        _serverChannel?.SendPacket(BuildSnapshot(), player);
    }

    private void OnConfigSnapshot(ConfigSnapshotPacket packet)
    {
        if (packet == null || packet.Revision < _clientConfigRevision) return;
        _clientConfigRevision = packet.Revision;

        int count = Math.Clamp(packet.TrashSlotCount, JunkDrawerLimits.MinTrashSlots, JunkDrawerLimits.MaxTrashSlots);
        bool persist = packet.PersistContents;
        bool countChanged = ClientConfig.TrashSlots.Count != count;

        ClientConfig = new JunkDrawerConfig
        {
            TrashSlots = new TrashSlotsConfig { Count = count, PersistContents = persist }
        };
        _clientConfigSynced = true;

        // Keep the local ConfigKit/configlib settings screen in sync when the server value
        // changed from a command or another player (guard prevents echoing a request back).
        _clientApplyingConfig = true;
        try
        {
            Backend.ApplyValuesToExternal(ClientConfig);
            Config.CopyFrom(ClientConfig);
        }
        catch { }
        finally { _clientApplyingConfig = false; }

        if (countChanged)
        {
            OnClientTrashSlotCountChanged(count);
        }
    }

    public override void Dispose()
    {
        DisposeServer();
        DisposeClient();
        JunkDrawerPatches.Unpatch();
        if (Api?.Side == EnumAppSide.Server)
        {
            ServerApi = null;
        }
        else
        {
            ClientApi = null;
        }
        Instance = null;
        base.Dispose();
    }
}
