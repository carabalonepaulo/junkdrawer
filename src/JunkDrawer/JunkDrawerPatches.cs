using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.Common;

namespace JunkDrawer;

/// <summary>
/// Harmony patches that splice the trash slots into <see cref="InventoryPlayerBackpacks"/> and route
/// item placement into <see cref="ItemSlotTrash"/>.
///
/// The patch set is process-wide and applied once: in singleplayer the server and client mod systems
/// share the same process and the same patched game classes.
/// </summary>
internal static class JunkDrawerPatches
{
    private const string HarmonyId = "junkdrawer.patches";
    private static Harmony? _harmony;

    public static bool Applied => _harmony != null;

    public static void EnsurePatched(ICoreAPI api)
    {
        if (_harmony != null) return;

        var harmony = new Harmony(HarmonyId);
        Type inv = typeof(InventoryPlayerBackpacks);
        Type slot = typeof(ItemSlot);
        Type moveOp = typeof(ItemStackMoveOperation).MakeByRefType();

        int ok = 0;
        ok += TryPatch(api, harmony, AccessTools.Method(inv, "get_Count"), postfix: nameof(CountPostfix));
        ok += TryPatch(api, harmony, AccessTools.Method(inv, "get_Item", new[] { typeof(int) }), prefix: nameof(GetItemPrefix));
        ok += TryPatch(api, harmony, AccessTools.Method(inv, "set_Item", new[] { typeof(int), typeof(ItemSlot) }), prefix: nameof(SetItemPrefix));
        ok += TryPatch(api, harmony, AccessTools.Method(inv, "OnItemSlotModified", new[] { typeof(ItemSlot) }), prefix: nameof(OnItemSlotModifiedPrefix), postfix: nameof(OnItemSlotModifiedPostfix));
        ok += TryPatch(api, harmony, AccessTools.Method(inv, "ToTreeAttributes", new[] { typeof(ITreeAttribute) }), postfix: nameof(ToTreePostfix));
        ok += TryPatch(api, harmony, AccessTools.Method(inv, "FromTreeAttributes", new[] { typeof(ITreeAttribute) }), postfix: nameof(FromTreePostfix));
        ok += TryPatch(api, harmony, AccessTools.Method(inv, "get_CountForNetworkPacket"), postfix: nameof(CountForNetworkPacketPostfix));
        ok += TryPatch(api, harmony, AccessTools.Method(inv, "GetSuitability", new[] { typeof(ItemSlot), typeof(ItemSlot), typeof(bool) }), prefix: nameof(GetSuitabilityPrefix));
        ok += TryPatch(api, harmony, AccessTools.Method(slot, nameof(ItemSlot.TryPutInto), new[] { typeof(ItemSlot), moveOp }), prefix: nameof(TryPutIntoSinkTrashPrefix));
        ok += TryPatch(api, harmony, AccessTools.Method(typeof(ItemSlotCreative), nameof(ItemSlotCreative.TryPutInto), new[] { typeof(ItemSlot), moveOp }), prefix: nameof(CreativeTryPutIntoSinkTrashPrefix));

        _harmony = harmony;
        api.Logger.Notification("[JunkDrawer] Harmony patches applied ({0}/10).", ok);
    }

    public static void Unpatch()
    {
        if (_harmony == null) return;
        try { _harmony.UnpatchAll(HarmonyId); }
        catch { /* shutting down */ }
        _harmony = null;
    }

    private static int TryPatch(ICoreAPI api, Harmony harmony, MethodBase? original, string? prefix = null, string? postfix = null)
    {
        if (original == null)
        {
            api.Logger.Error("[JunkDrawer] Could not find patch target for {0}/{1}; a game update may have changed it.", prefix, postfix);
            return 0;
        }

        try
        {
            harmony.Patch(
                original,
                prefix: prefix == null ? null : new HarmonyMethod(typeof(JunkDrawerPatches), prefix),
                postfix: postfix == null ? null : new HarmonyMethod(typeof(JunkDrawerPatches), postfix));
            return 1;
        }
        catch (Exception e)
        {
            api.Logger.Error("[JunkDrawer] Failed to patch {0}.{1}: {2}", original.DeclaringType?.Name, original.Name, e.Message);
            return 0;
        }
    }

    // ---- InventoryPlayerBackpacks patches -------------------------------------------------------

    private static void CountPostfix(InventoryPlayerBackpacks __instance, ref int __result)
    {
        __result += TrashState.For(__instance).Count;
    }

    private static bool GetItemPrefix(InventoryPlayerBackpacks __instance, int slotId, ref ItemSlot? __result)
    {
        int trashStart = __instance.bagSlots.Length + __instance.bagInv.Count;
        if (slotId < trashStart) return true;

        TrashState state = TrashState.For(__instance);
        int index = slotId - trashStart;
        if (index < 0) return true;

        // Safety net for the client: if an inventory contents packet contains more trash slots than
        // the client currently knows about (for example because it arrived before the config
        // snapshot), grow the local slot list so the packet can be applied instead of failing.
        if (index >= state.Count && __instance.Api?.Side == EnumAppSide.Client)
        {
            state.SetCount(index + 1);
        }

        __result = index < state.Count ? state[index] : null;
        return false;
    }

    private static bool SetItemPrefix(InventoryPlayerBackpacks __instance, int slotId, ItemSlot value)
    {
        int trashStart = __instance.bagSlots.Length + __instance.bagInv.Count;
        if (slotId < trashStart) return true;

        TrashState state = TrashState.For(__instance);
        int index = slotId - trashStart;
        if (index < 0 || index >= state.Count) throw new ArgumentOutOfRangeException(nameof(slotId));
        if (value == null) throw new ArgumentNullException(nameof(value));

        state[index].Itemstack = value.Itemstack;
        return false;
    }

    private static bool OnItemSlotModifiedPrefix(ItemSlot slot)
    {
        // Trash slots are not part of the bag inventory; skip the bag reload/broadcast the vanilla
        // method performs for every non-bag-content slot.
        return slot is not ItemSlotTrash;
    }

    private static void OnItemSlotModifiedPostfix(InventoryPlayerBackpacks __instance, ItemSlot slot)
    {
        if (slot is ItemSlotBagContent) return;

        // A bag slot changed, so the bag contents were reloaded and every absolute slot index from
        // bagSlots.Length onward may have shifted. Drop pending dirty indices in that range: the
        // changed bag slot itself is already marked dirty and carries the new bag contents to the
        // client, and trash slots keep their own state on both sides.
        __instance.dirtySlots.RemoveWhere(i => i >= __instance.bagSlots.Length);
    }

    private static void ToTreePostfix(InventoryPlayerBackpacks __instance, ITreeAttribute tree)
    {
        TrashState.For(__instance).SaveToTree(tree);
    }

    private static void FromTreePostfix(InventoryPlayerBackpacks __instance, ITreeAttribute tree)
    {
        TrashState state = TrashState.For(__instance);
        if (tree.HasAttribute(TrashState.TreeKey) && tree[TrashState.TreeKey] is ITreeAttribute stored)
        {
            state.LoadFromTree(stored);
        }
    }

    private static void CountForNetworkPacketPostfix(InventoryPlayerBackpacks __instance, ref int __result)
    {
        // Send every slot (bag slots, bag contents and trash slots) in inventory contents packets.
        // The client rebuilds the bag contents while processing the first four bag slots, so the
        // remaining indices line up with the server inventory. With zero trash slots the vanilla
        // packet size is kept.
        if (TrashState.For(__instance).Count > 0)
        {
            __result = __instance.Count;
        }
    }

    private static bool GetSuitabilityPrefix(ItemSlot sourceSlot, ItemSlot targetSlot, bool isMerge, ref float __result)
    {
        if (targetSlot is ItemSlotTrash trash)
        {
            // Occupied trash slots are never an automatic destination. An empty trash slot has the
            // lowest possible suitability, so it is only picked when no other slot can take the item.
            __result = trash.Empty ? ItemSlotTrash.AutoFillSuitability : 0f;
            return false;
        }
        return true;
    }

    // ---- ItemSlot patches -----------------------------------------------------------------------

    private static bool TryPutIntoSinkTrashPrefix(ItemSlot __instance, ItemSlot sinkSlot, ref ItemStackMoveOperation op, ref int __result)
    {
        if (sinkSlot is ItemSlotTrash trash)
        {
            __result = trash.ReceiveFrom(__instance, ref op);
            return false;
        }
        return true;
    }

    private static bool CreativeTryPutIntoSinkTrashPrefix(ItemSlot __instance, ItemSlot sinkSlot, ref ItemStackMoveOperation op, ref int __result)
    {
        if (sinkSlot is ItemSlotTrash trash)
        {
            __result = trash.ReceiveFrom(__instance, ref op);
            return false;
        }
        return true;
    }
}
