using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace JunkDrawer;

public static class JunkDrawerLimits
{
    public const int MinTrashSlots = 0;
    public const int MaxTrashSlots = 10;
    public const int DefaultTrashSlots = 1;
    public const bool DefaultPersistContents = true;
}

public sealed class TrashSlotsConfig
{
    [Description("Number of red trash slots shown at the end of the inventory. 0 disables the trash slots.")]
    [Range(JunkDrawerLimits.MinTrashSlots, JunkDrawerLimits.MaxTrashSlots)]
    [DefaultValue(JunkDrawerLimits.DefaultTrashSlots)]
    public int Count { get; set; } = JunkDrawerLimits.DefaultTrashSlots;

    [Description("Keep the items in the trash slots across logout and world restarts. When false, trash slot contents are discarded when the player leaves the world.")]
    [DefaultValue(JunkDrawerLimits.DefaultPersistContents)]
    public bool PersistContents { get; set; } = JunkDrawerLimits.DefaultPersistContents;
}

/// <summary>
/// Nested configuration used by the fallback JSON backend and by ConfigKit.
/// </summary>
public sealed class JunkDrawerConfig
{
    public TrashSlotsConfig TrashSlots { get; set; } = new();

    public JunkDrawerConfig Clone() => new()
    {
        TrashSlots = new TrashSlotsConfig
        {
            Count = TrashSlots.Count,
            PersistContents = TrashSlots.PersistContents
        }
    };

    public void CopyFrom(JunkDrawerConfig other)
    {
        TrashSlots.Count = other.TrashSlots.Count;
        TrashSlots.PersistContents = other.TrashSlots.PersistContents;
    }

    public bool Equals(JunkDrawerConfig other) =>
        TrashSlots.Count == other.TrashSlots.Count &&
        TrashSlots.PersistContents == other.TrashSlots.PersistContents;

    /// <summary>Clamp invalid values loaded from disk or changed by hand. Returns true if anything changed.</summary>
    public bool Normalize()
    {
        bool changed = false;
        if (TrashSlots == null)
        {
            TrashSlots = new TrashSlotsConfig();
            changed = true;
        }

        int clamped = Math.Clamp(TrashSlots.Count, JunkDrawerLimits.MinTrashSlots, JunkDrawerLimits.MaxTrashSlots);
        if (clamped != TrashSlots.Count)
        {
            TrashSlots.Count = clamped;
            changed = true;
        }
        return changed;
    }
}

/// <summary>
/// Flat settings object for ConfigLib: ConfigLib 1.13's managed-config schema only reflects
/// top-level primitive members (nested section objects are ignored and show an empty screen).
/// ConfigKit uses the nested JunkDrawerConfig directly.
/// </summary>
public sealed class JunkDrawerConfigFlat
{
    [Description("Number of red trash slots shown at the end of the inventory. 0 disables the trash slots.")]
    [Range(JunkDrawerLimits.MinTrashSlots, JunkDrawerLimits.MaxTrashSlots)]
    [DefaultValue(JunkDrawerLimits.DefaultTrashSlots)]
    public int TrashSlotsCount { get; set; } = JunkDrawerLimits.DefaultTrashSlots;

    [Description("Keep the items in the trash slots across logout and world restarts. When false, trash slot contents are discarded when the player leaves the world.")]
    [DefaultValue(JunkDrawerLimits.DefaultPersistContents)]
    public bool TrashSlotsPersistContents { get; set; } = JunkDrawerLimits.DefaultPersistContents;

    public static JunkDrawerConfigFlat FromNested(JunkDrawerConfig config) => new()
    {
        TrashSlotsCount = config.TrashSlots.Count,
        TrashSlotsPersistContents = config.TrashSlots.PersistContents
    };

    public void CopyFromNested(JunkDrawerConfig config)
    {
        TrashSlotsCount = config.TrashSlots.Count;
        TrashSlotsPersistContents = config.TrashSlots.PersistContents;
    }

    public JunkDrawerConfig ToNested() => new()
    {
        TrashSlots = new TrashSlotsConfig
        {
            Count = TrashSlotsCount,
            PersistContents = TrashSlotsPersistContents
        }
    };
}
