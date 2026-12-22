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

        // Trash stacks saved in slots beyond the current config count (for example when the config
        // was shrunk while the player was offline) go into the remaining trash slots first, then
        // the normal inventory, then the ground. Afterwards send the current config.
        if (player.InventoryManager?.GetOwnInventory("backpack") is InventoryPlayerBackpacks inv)
        {
            TrashState state = TrashState.For(inv);

            var pending = new List<ItemStack>();
            pending.AddRange(state.SetCount(ServerConfig.TrashSlots.Count));
            if (state.Extras.Count > 0)
            {
                pending.AddRange(state.Extras);
                state.Extras.Clear();
            }

            if (pending.Count > 0)
            {
                List<ItemStack> leftover = PutInTrashSlots(state, pending);
                if (leftover.Count > 0) ReturnStacksToPlayer(player, leftover);
            }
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

    private void ApplySlotCountToPlayer(IServerPlayer player, int newCount)
    {
        if (player?.InventoryManager?.GetOwnInventory("backpack") is not InventoryPlayerBackpacks inv) return;
        TrashState state = TrashState.For(inv);
        List<ItemStack> removed = state.SetCount(newCount);
        if (removed.Count == 0) return;

        // Items from removed slots go into the remaining trash slots first (merging into existing
        // stacks or filling empty ones); whatever does not fit goes back to the normal inventory.
        List<ItemStack> leftover = PutInTrashSlots(state, removed);
        if (leftover.Count > 0) ReturnStacksToPlayer(player, leftover);
    }

    /// <summary>
    /// Try to put stacks into the currently configured trash slots without destroying anything:
    /// merge into existing same-item stacks first, then use empty trash slots. Returns the stacks
    /// that did not fit.
    /// </summary>
    private static List<ItemStack> PutInTrashSlots(TrashState state, IEnumerable<ItemStack> stacks)
    {
        var leftover = new List<ItemStack>();
        foreach (ItemStack stack in stacks)
        {
            if (stack == null || stack.StackSize <= 0) continue;

            var dummy = new DummySlot(stack);
            IWorldAccessor? world = state.Inventory.Api?.World ?? ServerApi?.World;

            // 1. Merge into existing trash stacks. Only call into the slot when the stack can
            // actually merge, so the replacement path (which destroys the old content) is never hit.
            for (int i = 0; i < state.Count && !dummy.Empty && world != null; i++)
            {
                ItemSlotTrash slot = state[i];
                if (slot.Empty) continue;
                if (slot.Itemstack.Collectible.GetMergableQuantity(slot.Itemstack, dummy.Itemstack, EnumMergePriority.AutoMerge) <= 0) continue;

                var op = new ItemStackMoveOperation(world, EnumMouseButton.Left, 0, EnumMergePriority.AutoMerge, dummy.StackSize)
                {
                    ActingPlayer = state.Inventory.Player
                };
                dummy.TryPutInto(slot, ref op);
            }

            // 2. Fill empty trash slots.
            for (int i = 0; i < state.Count && !dummy.Empty; i++)
            {
                ItemSlotTrash slot = state[i];
                if (!slot.Empty) continue;
                slot.Itemstack = dummy.TakeOutWhole();
                slot.OnItemSlotModified(slot.Itemstack);
            }

            if (!dummy.Empty)
            {
                leftover.Add(dummy.Itemstack);
            }
        }
        return leftover;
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
                if (parts.Length != 2) return TextCommandResult.Error("Usage: /junkdrawer config set count <0-10>");
                section = parts[0].ToLowerInvariant();
                key = parts[1].ToLowerInvariant();
                value = b;
            }
            else if (lowerA == "count")
            {
                key = "count";
                value = b;
            }
            else if (lowerA is "trashslots" or "trashslot")
            {
                key = b.ToLowerInvariant();
                value = c;
            }
            else
            {
                return TextCommandResult.Error("Usage: /junkdrawer config set count <0-10>");
            }

            if (section.Length > 0 && section is not ("trashslots" or "trashslot"))
                return TextCommandResult.Error("Unknown setting section. Use trashslots count <0-10>.");
            if (key != "count")
                return TextCommandResult.Error("Unknown setting. Use count (0-10).");
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                return TextCommandResult.Error("Trash slot count must be a whole number between 0 and 10.");

            int clamped = Math.Clamp(parsed, JunkDrawerLimits.MinTrashSlots, JunkDrawerLimits.MaxTrashSlots);
            ApplyServerConfigMutation(cfg => cfg.TrashSlots.Count = clamped);
            return TextCommandResult.Success("Config updated.\n" + DescribeConfig(ServerConfig));
        }

        return TextCommandResult.Error("Usage: /junkdrawer config list|get|set|reload");
    }

    private static string DescribeConfig(JunkDrawerConfig cfg) =>
        $"TrashSlots: count={cfg.TrashSlots.Count}";
}
