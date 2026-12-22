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
    /// <summary>Key under which the trash slots are stored in the player inventory tree.</summary>
    public const string TreeKey = "junkdrawerTrash";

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
            // Collect in ascending slot order so lower slots are refilled first by the caller.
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

    public void LoadFromTree(ITreeAttribute tree)
    {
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

    public void SaveToTree(ITreeAttribute tree)
    {
        var slotsTree = new TreeAttribute();
        Inventory.SlotsToTreeAttributes(_slots.Cast<ItemSlot>().ToArray(), slotsTree);
        tree[TreeKey] = slotsTree;
    }
}
