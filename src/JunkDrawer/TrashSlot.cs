using Vintagestory.API.Common;

namespace JunkDrawer;

/// <summary>
/// Red trash slot appended at the end of the player's inventory grid.
///
/// Rules:
/// - Placing an item in an empty trash slot stores it; nothing is deleted.
/// - Placing a stack into an occupied trash slot merges into the existing stack when the items are
///   the same and can merge; otherwise the previous content is destroyed and the incoming stack is stored.
/// - Taking items out works like a normal slot (left = all, right = half, wheel = one, shift-click = move away).
/// - Automatic placement (ground pickup overflow, shift-click overflow) never targets an occupied trash
///   slot: the inventory's GetSuitability patch gives it suitability 0, so it is only picked when empty
///   and no other slot can take the item.
/// </summary>
public sealed class ItemSlotTrash : ItemSlotSurvival
{
    /// <summary>Slot background color (red tint that sets trash slots apart from normal and bag slots).</summary>
    public const string BackgroundColor = "#b0473f";

    /// <summary>Code of the custom background icon registered on the client (trash can PNG).</summary>
    public const string IconCode = "junkdrawer-trash";

    /// <summary>Lowest-priority suitability for auto placement; normal empty slots are always &gt;= 1.</summary>
    public const float AutoFillSuitability = 0.01f;

    public int TrashIndex { get; }

    public ItemSlotTrash(InventoryBase inventory, int trashIndex) : base(inventory)
    {
        TrashIndex = trashIndex;
        HexBackgroundColor = BackgroundColor;
        BackgroundIcon = IconCode;
    }

    // Note: CanTakeFrom is intentionally NOT restricted to empty slots. The vanilla merge code
    // (CollectibleObject.TryMergeStacks) calls sinkSlot.CanTakeFrom before merging, so an occupied
    // trash slot must accept a stack of the same item there. Automatic placement is kept away from
    // occupied trash slots by the inventory GetSuitability patch instead (suitability 0).

    /// <summary>Whether the given source slot's stack may be placed into this trash slot manually.</summary>
    public bool CanAccept(ItemSlot sourceSlot)
    {
        return sourceSlot?.Itemstack?.Collectible != null && CanHold(sourceSlot);
    }

    /// <summary>
    /// Manual placement path used when another slot puts items into this trash slot
    /// (cursor clicks, shift-click, drag distribution, mouse wheel).
    /// </summary>
    public int ReceiveFrom(ItemSlot source, ref ItemStackMoveOperation op)
    {
        if (source?.Itemstack == null || !source.CanTake()) return 0;
        if (!CanAccept(source)) return 0;

        int requested = op.RequestedQuantity > 0 ? op.RequestedQuantity : source.StackSize;
        int quantity = Math.Min(requested, source.StackSize);
        quantity = Math.Min(quantity, GetRemainingSlotSpace(source.Itemstack));
        if (quantity <= 0) return 0;

        // Same item that can still stack: behave like a normal slot and merge (nothing is destroyed).
        if (!Empty)
        {
            int mergeable = Itemstack.Collectible.GetMergableQuantity(Itemstack, source.Itemstack, op.CurrentPriority);
            if (mergeable > 0)
            {
                ItemStackMergeOperation mergeOp = op.ToMergeOperation(this, source);
                op = mergeOp;
                int originalRequested = op.RequestedQuantity;
                op.RequestedQuantity = Math.Min(GetRemainingSlotSpace(source.Itemstack), op.RequestedQuantity);
                Itemstack.Collectible.TryMergeStacks(mergeOp);
                if (mergeOp.MovedQuantity > 0)
                {
                    OnItemSlotModified(Itemstack);
                    source.OnItemSlotModified(Itemstack);
                }
                op.RequestedQuantity = originalRequested;
                return mergeOp.MovedQuantity;
            }
        }

        // Empty slot, or a different item (or a stack that cannot merge): the incoming items take the
        // slot. Any previous content is overwritten, which is the only place a trash item is destroyed.
        ItemStack taken = source.TakeOut(quantity);
        if (taken == null) return 0;

        Itemstack = taken;
        op.MovedQuantity = op.MovableQuantity = taken.StackSize;
        OnItemSlotModified(Itemstack);
        source.OnItemSlotModified(Itemstack);
        return op.MovedQuantity;
    }

    public override void ActivateSlot(ItemSlot sourceSlot, ref ItemStackMoveOperation op)
    {
        if (sourceSlot == null) return;
        if (Empty && sourceSlot.Empty) return;

        switch (op.MouseButton)
        {
            case EnumMouseButton.Left:
                if (sourceSlot.Empty)
                {
                    // Take the whole stack out of the trash slot.
                    op.RequestedQuantity = StackSize;
                    TryPutInto(sourceSlot, ref op);
                }
                else
                {
                    // Put the whole held stack in; destroys the previous content when it does not merge.
                    op.RequestedQuantity = sourceSlot.StackSize;
                    sourceSlot.TryPutInto(this, ref op);
                }
                return;

            case EnumMouseButton.Right:
                if (sourceSlot.Empty)
                {
                    // Take half of the stack out.
                    op.RequestedQuantity = (int)Math.Ceiling(StackSize / 2f);
                    TryPutInto(sourceSlot, ref op);
                }
                else
                {
                    // Put a single item in.
                    op.RequestedQuantity = 1;
                    sourceSlot.TryPutInto(this, ref op);
                }
                return;

            case EnumMouseButton.Middle:
                ActivateSlotMiddleClick(sourceSlot, ref op);
                return;

            case EnumMouseButton.Wheel:
                op.RequestedQuantity = 1;
                if (op.WheelDir > 0)
                {
                    sourceSlot.TryPutInto(this, ref op);
                }
                else
                {
                    TryPutInto(sourceSlot, ref op);
                }
                return;
        }
    }

    /// <summary>
    /// Called when another slot is flipped with this trash slot as the target. The source stack is
    /// moved into the trash slot and any previous content is destroyed; nothing is swapped back.
    /// </summary>
    public override bool TryFlipWith(ItemSlot itemSlot)
    {
        if (itemSlot == null || itemSlot.Empty) return false;
        if (!CanAccept(itemSlot)) return false;

        ItemStack incoming = itemSlot.TakeOut(itemSlot.StackSize);
        if (incoming == null) return false;

        Itemstack = incoming;
        OnItemSlotModified(Itemstack);
        return true;
    }
}
