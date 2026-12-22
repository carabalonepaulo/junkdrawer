using System.Runtime.CompilerServices;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.Common;

namespace JunkDrawer;

/// <summary>
/// Per-<see cref="InventoryPlayerBackpacks"/> trash slot storage. The inventory class lives in the
/// closed game assembly, so the extra slots are kept here and exposed through Harmony patches.
/// </summary>
internal sealed class TrashState
{
    /// <summary>Key under which the trash slots are stored in the player's mod data (player data blob).</summary>
    public const string ModDataKey = "junkdrawer:trash";

    private static readonly ConditionalWeakTable<InventoryPlayerBackpacks, TrashState> States = new();

    public InventoryPlayerBackpacks Inventory { get; }
    private readonly List<ItemSlotTrash> _slots = new();
    private readonly List<ItemStack> _extras = new();

    private TrashState(InventoryPlayerBackpacks inventory, int initialCount)
    {
        Inventory = inventory;
        while (_slots.Count < initialCount)
        {
            _slots.Add(new ItemSlotTrash(inventory, _slots.Count));
        }
    }

    public int Count => _slots.Count;

    public ItemSlotTrash this[int index] => _slots[index];

    /// <summary>Stacks that were saved in slots beyond the currently configured count and still have to be returned.</summary>
    public List<ItemStack> Extras => _extras;

    public static int ConfiguredCount(InventoryPlayerBackpacks inventory)
    {
        bool serverSide = inventory.Api?.Side == EnumAppSide.Server;
        JunkDrawerConfig? config = serverSide ? JunkDrawerModSystem.ServerConfig : JunkDrawerModSystem.ClientConfig;
        int count = config?.TrashSlots?.Count ?? JunkDrawerLimits.DefaultTrashSlots;
        return Math.Clamp(count, JunkDrawerLimits.MinTrashSlots, JunkDrawerLimits.MaxTrashSlots);
    }

    public static TrashState For(InventoryPlayerBackpacks inventory)
    {
        return States.GetValue(inventory, inv => new TrashState(inv, ConfiguredCount(inv)));
    }

    /// <summary>
    /// Resize the trash slots. Slots removed from the end are returned with their stacks so the
    /// caller can give them back to the player.
    /// </summary>
    public List<ItemStack> SetCount(int newCount)
    {
        newCount = Math.Clamp(newCount, JunkDrawerLimits.MinTrashSlots, JunkDrawerLimits.MaxTrashSlots);
        var removed = new List<ItemStack>();

        if (_slots.Count > newCount)
        {
            // Collect in ascending slot order so lower slots are handled first.
            for (int i = newCount; i < _slots.Count; i++)
            {
                ItemSlotTrash slot = _slots[i];
                if (slot.Itemstack != null)
                {
                    removed.Add(slot.Itemstack);
                    slot.Itemstack = null;
                }
            }
            _slots.RemoveRange(newCount, _slots.Count - newCount);
        }

        while (_slots.Count < newCount)
        {
            _slots.Add(new ItemSlotTrash(Inventory, _slots.Count));
        }

        return removed;
    }

    public int IndexOf(ItemSlotTrash slot) => _slots.IndexOf(slot);

    /// <summary>
    /// Persist the current trash slots into the owning player's mod data (part of the player data blob).
    /// Does nothing when the player is offline or persistence is disabled (and clears stale data then).
    /// </summary>
    public void PersistToPlayerData()
    {
        IPlayer? player = Inventory.Player;
        IWorldPlayerData? data = player?.WorldData;
        if (data == null) return;

        if (!JunkDrawerModSystem.ServerConfig.TrashSlots.PersistContents)
        {
            data.RemoveModdata(ModDataKey);
            return;
        }

        try
        {
            var tree = new TreeAttribute();
            Inventory.SlotsToTreeAttributes(_slots.Cast<ItemSlot>().ToArray(), tree);
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream))
            {
                tree.ToBytes(writer);
                writer.Flush();
            }
            data.SetModdata(ModDataKey, stream.ToArray());
        }
        catch (Exception e)
        {
            Inventory.Api?.Logger.Warning("[JunkDrawer] Could not persist trash slots: {0}", e.Message);
        }
    }

    /// <summary>Remove any stored trash data from the player's mod data.</summary>
    public void ClearPersisted()
    {
        Inventory.Player?.WorldData?.RemoveModdata(ModDataKey);
    }

    /// <summary>
    /// Load trash stacks from the player's mod data. Stacks that do not fit into the currently
    /// configured slots are kept in <see cref="Extras"/> so the caller can return them.
    /// </summary>
    public void LoadFromPlayerData(IPlayer player)
    {
        byte[]? bytes = player?.WorldData?.GetModdata(ModDataKey);
        if (bytes == null || bytes.Length == 0) return;

        try
        {
            var tree = new TreeAttribute();
            using (var reader = new BinaryReader(new MemoryStream(bytes)))
            {
                tree.FromBytes(reader);
            }

            ITreeAttribute? slotsTree = tree.GetTreeAttribute("slots");
            int stored = tree.GetInt("qslots");
            if (slotsTree == null || stored <= 0) return;

            for (int i = 0; i < stored; i++)
            {
                ItemStack? stack = slotsTree.GetItemstack(i.ToString());
                if (stack == null) continue;
                if (Inventory.Api?.World != null)
                {
                    stack.ResolveBlockOrItem(Inventory.Api.World);
                }

                if (i < _slots.Count)
                {
                    _slots[i].Itemstack = stack;
                }
                else
                {
                    _extras.Add(stack);
                }
            }
        }
        catch (Exception e)
        {
            Inventory.Api?.Logger.Warning("[JunkDrawer] Could not read saved trash slots for {0}: {1}", player?.PlayerName, e.Message);
        }
    }
}
