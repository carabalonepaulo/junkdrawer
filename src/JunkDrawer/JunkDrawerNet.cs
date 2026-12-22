using ProtoBuf;

namespace JunkDrawer;

[ProtoContract]
public sealed class ConfigSnapshotPacket
{
    [ProtoMember(1)] public long Revision { get; set; }
    [ProtoMember(2)] public int TrashSlotCount { get; set; }
    [ProtoMember(3)] public bool PersistContents { get; set; }
}

[ProtoContract]
public sealed class ConfigChangeRequestPacket
{
    [ProtoMember(1)] public int TrashSlotCount { get; set; }
    [ProtoMember(2)] public bool PersistContents { get; set; }
}
