using JunkDrawer;

namespace JunkDrawer.Tests;

public class ConfigTests
{
    [Fact]
    public void Defaults_AreValidAndNormalizeIsStable()
    {
        var config = new JunkDrawerConfig();

        Assert.Equal(JunkDrawerLimits.DefaultTrashSlots, config.TrashSlots.Count);
        Assert.Equal(1, config.TrashSlots.Count);
        Assert.False(config.Normalize());
        Assert.Equal(1, config.TrashSlots.Count);
    }

    [Theory]
    [InlineData(99, JunkDrawerLimits.MaxTrashSlots)]
    [InlineData(-5, JunkDrawerLimits.MinTrashSlots)]
    [InlineData(0, 0)]
    [InlineData(10, 10)]
    public void Normalize_ClampsCount(int input, int expected)
    {
        var config = new JunkDrawerConfig { TrashSlots = new TrashSlotsConfig { Count = input } };

        bool changed = config.Normalize();

        Assert.Equal(expected, config.TrashSlots.Count);
        Assert.Equal(input != expected, changed);
    }

    [Fact]
    public void Normalize_RecreatesMissingSection()
    {
        var config = new JunkDrawerConfig { TrashSlots = null! };

        Assert.True(config.Normalize());
        Assert.NotNull(config.TrashSlots);
        Assert.Equal(JunkDrawerLimits.DefaultTrashSlots, config.TrashSlots.Count);
    }

    [Fact]
    public void Clone_CopyFrom_And_Equals_Work()
    {
        var original = new JunkDrawerConfig { TrashSlots = new TrashSlotsConfig { Count = 4 } };
        var clone = original.Clone();
        var target = new JunkDrawerConfig();

        Assert.True(original.Equals(clone));
        target.CopyFrom(clone);
        Assert.True(original.Equals(target));

        clone.TrashSlots.Count = 2;
        Assert.False(original.Equals(clone));
        Assert.Equal(4, original.TrashSlots.Count);
    }

    [Fact]
    public void Flat_RoundTripsNestedConfig()
    {
        var nested = new JunkDrawerConfig { TrashSlots = new TrashSlotsConfig { Count = 3 } };

        JunkDrawerConfigFlat flat = JunkDrawerConfigFlat.FromNested(nested);
        Assert.Equal(3, flat.TrashSlotsCount);

        flat.TrashSlotsCount = 7;
        JunkDrawerConfig back = flat.ToNested();
        Assert.Equal(7, back.TrashSlots.Count);

        flat.CopyFromNested(nested);
        Assert.Equal(3, flat.TrashSlotsCount);
    }
}
