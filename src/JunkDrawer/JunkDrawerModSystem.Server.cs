using System.Globalization;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.Common;

namespace JunkDrawer;

public partial class JunkDrawerModSystem
{
    private static readonly string[] NormalInventoryClasses = { "hotbar", "backpack", "character" };

    public override void StartServerSide(ICoreServerAPI api)
    {
        ServerApi = api;
        RegisterCommands(api);
        api.Event.PlayerJoin += OnPlayerJoin;
    }

    private void OnPlayerJoin(IServerPlayer player)
    {
        if (player == null) return;

        // Restore trash contents from the player's mod data (if persistence is enabled), return
        // stacks saved in slots beyond the current config count, then send the current config.
        if (player.InventoryManager?.GetOwnInventory("backpack") is InventoryPlayerBackpacks inv)
        {
            TrashState state = TrashState.For(inv);

            if (ServerConfig.TrashSlots.PersistContents)
            {
                state.LoadFromPlayerData(player);
            }
            else
            {
                state.ClearPersisted();
            }

            List<ItemStack> removed = state.SetCount(ServerConfig.TrashSlots.Count);
            if (removed.Count > 0) ReturnStacksToPlayer(player, removed);

            if (state.Extras.Count > 0)
            {
                var extras = state.Extras.ToList();
                state.Extras.Clear();
                ReturnStacksToPlayer(player, extras);
            }

            state.PersistToPlayerData();
        }

        SendConfigTo(player);
    }

    private void DisposeServer()
    {
        if (ServerApi != null)
        {
            try { ServerApi.Event.PlayerJoin -= OnPlayerJoin; } catch { }
        }
    }

    private void ApplyOnlineSlotCounts()
    {
        if (ServerApi == null) return;
        int count = ServerConfig.TrashSlots.Count;
        foreach (var player in ServerApi.World.AllOnlinePlayers)
        {
            if (player is IServerPlayer sp) ApplySlotCountToPlayer(sp, count);
        }
    }

    /// <summary>
    /// Keep the stored trash data in line with the PersistContents setting for players online right
    /// now: persist current contents when enabled, remove stored data when disabled.
    /// </summary>
    private void SyncPersistenceForOnlinePlayers()
    {
        if (ServerApi == null) return;
        foreach (var player in ServerApi.World.AllOnlinePlayers)
        {
            if (player is not IServerPlayer sp) continue;
            if (sp.InventoryManager?.GetOwnInventory("backpack") is not InventoryPlayerBackpacks inv) continue;
            TrashState state = TrashState.For(inv);
            if (ServerConfig.TrashSlots.PersistContents)
            {
                state.PersistToPlayerData();
            }
            else
            {
                state.ClearPersisted();
            }
        }
    }

    private void ApplySlotCountToPlayer(IServerPlayer player, int newCount)
    {
        if (player?.InventoryManager?.GetOwnInventory("backpack") is not InventoryPlayerBackpacks inv) return;
        TrashState state = TrashState.For(inv);
        List<ItemStack> removed = state.SetCount(newCount);
        if (removed.Count > 0) ReturnStacksToPlayer(player, removed);
        state.PersistToPlayerData();
    }

    /// <summary>Give stacks back to the player's normal inventory; anything that does not fit is dropped at their feet.</summary>
    private static void ReturnStacksToPlayer(IPlayer player, IEnumerable<ItemStack> stacks)
    {
        if (player == null || stacks == null) return;
        foreach (ItemStack stack in stacks)
        {
            if (stack == null || stack.StackSize <= 0) continue;
            IWorldAccessor? world = player.Entity?.World ?? ServerApi?.World;
            if (world != null && stack.Collectible == null)
            {
                stack.ResolveBlockOrItem(world);
            }
            ItemStack? leftover = PutInNormalInventory(player, stack);
            if (leftover != null && leftover.StackSize > 0)
            {
                player.Entity?.World?.SpawnItemEntity(leftover, player.Entity.Pos.XYZ);
            }
        }
    }

    private static ItemStack? PutInNormalInventory(IPlayer player, ItemStack stack)
    {
        var dummy = new DummySlot(stack);
        IWorldAccessor? world = player.Entity?.World ?? ServerApi?.World;
        if (world == null) return stack;

        var op = new ItemStackMoveOperation(world, EnumMouseButton.Left, EnumModifierKey.SHIFT, EnumMergePriority.AutoMerge, stack.StackSize)
        {
            ActingPlayer = player
        };

        // First merge into existing stacks, then use empty slots. Trash slots are never targets here.
        foreach (ItemSlot slot in NormalInventorySlots(player))
        {
            if (dummy.Empty) break;
            if (slot.Empty || slot is ItemSlotTrash) continue;
            if (!slot.CanTakeFrom(dummy)) continue;
            op.RequestedQuantity = dummy.StackSize;
            dummy.TryPutInto(slot, ref op);
        }

        if (!dummy.Empty)
        {
            foreach (ItemSlot slot in NormalInventorySlots(player))
            {
                if (dummy.Empty) break;
                if (!slot.Empty || slot is ItemSlotTrash) continue;
                if (!slot.CanTakeFrom(dummy)) continue;
                op.RequestedQuantity = dummy.StackSize;
                dummy.TryPutInto(slot, ref op);
            }
        }

        return dummy.Itemstack;
    }

    private static IEnumerable<ItemSlot> NormalInventorySlots(IPlayer player)
    {
        foreach (string className in NormalInventoryClasses)
        {
            if (player.InventoryManager.GetOwnInventory(className) is InventoryBase inv)
            {
                foreach (ItemSlot slot in inv)
                {
                    yield return slot;
                }
            }
        }
    }

    private void ApplyServerConfigMutation(Action<JunkDrawerConfig> mutate)
    {
        _applyingConfig = true;
        try
        {
            mutate(Config);
            Config.Normalize();
            ServerConfig = Config;
            if (Backend.IsExternal)
            {
                Backend.PushAndSave(Config);
            }
            else
            {
                try { ServerApi?.StoreModConfig(Config, ConfigFileName); }
                catch (Exception e) { Api?.Logger.Warning("[JunkDrawer] Could not save config: {0}", e.Message); }
            }
            ApplyOnlineSlotCounts();
            SyncPersistenceForOnlinePlayers();
            BumpAndBroadcast();
        }
        finally
        {
            _applyingConfig = false;
        }
    }

    private void RegisterCommands(ICoreServerAPI api)
    {
        api.ChatCommands.Create("junkdrawer")
            .WithDescription("Junk Drawer configuration: /junkdrawer config list|get|set|reload")
            .RequiresPrivilege(Privilege.controlserver)
            .WithArgs(
                api.ChatCommands.Parsers.Word("action"),
                api.ChatCommands.Parsers.OptionalWord("a"),
                api.ChatCommands.Parsers.OptionalWord("b"),
                api.ChatCommands.Parsers.OptionalWord("c"),
                api.ChatCommands.Parsers.OptionalWord("d"))
            .HandleWith(OnJunkDrawerCommand);
    }

    private TextCommandResult OnJunkDrawerCommand(TextCommandCallingArgs args)
    {
        string S(int i) => (i < args.Parsers.Count ? args[i] as string : null) ?? "";
        string action = S(0).ToLowerInvariant();
        if (action != "config")
            return TextCommandResult.Error("Usage: /junkdrawer config list|get|set|reload");

        string sub = S(1).ToLowerInvariant();
        string a = S(2);
        string b = S(3);
        string c = S(4);

        if (sub is "list" or "get" or "")
            return TextCommandResult.Success(DescribeConfig(ServerConfig));

        if (sub == "reload")
        {
            if (Backend.IsExternal)
            {
                Backend.Reload(Config);
            }
            else
            {
                try
                {
                    var loaded = ServerApi!.LoadModConfig<JunkDrawerConfig>(ConfigFileName);
                    if (loaded == null) return TextCommandResult.Error("Config file not found.");
                    Config = loaded;
                }
                catch (Exception e)
                {
                    return TextCommandResult.Error("Could not reload config: " + e.Message);
                }
            }
            Config.Normalize();
            ServerConfig = Config;
            ApplyOnlineSlotCounts();
            SyncPersistenceForOnlinePlayers();
            BumpAndBroadcast();
            return TextCommandResult.Success("Config reloaded.\n" + DescribeConfig(ServerConfig));
        }

        if (sub == "set")
        {
            string section = "";
            string key;
            string value;
            string lowerA = a.ToLowerInvariant();

            if (a.Contains('.') || a.Contains('/'))
            {
                var parts = a.Split('.', '/');
                if (parts.Length != 2) return TextCommandResult.Error(SetUsage);
                section = parts[0].ToLowerInvariant();
                key = parts[1].ToLowerInvariant();
                value = b;
            }
            else if (lowerA is "count" or "persist" or "persistcontents")
            {
                key = lowerA == "count" ? "count" : "persist";
                value = b;
            }
            else if (lowerA is "trashslots" or "trashslot")
            {
                key = b.ToLowerInvariant();
                value = c;
            }
            else
            {
                return TextCommandResult.Error(SetUsage);
            }

            if (section.Length > 0 && section is not ("trashslots" or "trashslot"))
                return TextCommandResult.Error("Unknown setting section. Use trashslots count <0-10> or trashslots persist <true|false>.");

            if (key == "persist" || key == "persistcontents")
            {
                string lower = (value ?? "").ToLowerInvariant();
                bool flag;
                if (lower is "true" or "1" or "on" or "yes") flag = true;
                else if (lower is "false" or "0" or "off" or "no") flag = false;
                else return TextCommandResult.Error("PersistContents must be true or false.");

                ApplyServerConfigMutation(cfg => cfg.TrashSlots.PersistContents = flag);
                return TextCommandResult.Success("Config updated.\n" + DescribeConfig(ServerConfig));
            }

            if (key != "count")
                return TextCommandResult.Error("Unknown setting. Use count (0-10) or persist (true|false).");
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                return TextCommandResult.Error("Trash slot count must be a whole number between 0 and 10.");

            int clamped = Math.Clamp(parsed, JunkDrawerLimits.MinTrashSlots, JunkDrawerLimits.MaxTrashSlots);
            ApplyServerConfigMutation(cfg => cfg.TrashSlots.Count = clamped);
            return TextCommandResult.Success("Config updated.\n" + DescribeConfig(ServerConfig));
        }

        return TextCommandResult.Error("Usage: /junkdrawer config list|get|set|reload");
    }

    private const string SetUsage = "Usage: /junkdrawer config set count <0-10> | /junkdrawer config set persist <true|false>";

    private static string DescribeConfig(JunkDrawerConfig cfg) =>
        $"TrashSlots: count={cfg.TrashSlots.Count} persistContents={cfg.TrashSlots.PersistContents}";
}
