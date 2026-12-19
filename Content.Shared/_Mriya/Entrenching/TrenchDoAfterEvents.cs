using Content.Shared.DoAfter;
using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared._Mriya.Entrenching;

[Serializable, NetSerializable]
public sealed partial class TrenchDigDoAfterEvent : SimpleDoAfterEvent
{
    [DataField(required: true)]
    public NetCoordinates Coordinates;

    public TrenchDigDoAfterEvent(NetCoordinates coordinates)
    {
        Coordinates = coordinates;
    }
}

[Serializable, NetSerializable]
public sealed partial class TrenchFillDoAfterEvent : SimpleDoAfterEvent
{
    [DataField(required: true)]
    public NetCoordinates Coordinates;

    public TrenchFillDoAfterEvent(NetCoordinates coordinates)
    {
        Coordinates = coordinates;
    }
}

[Serializable, NetSerializable]
public sealed partial class TrenchPrepareGrassDoAfterEvent : SimpleDoAfterEvent
{
    [DataField(required: true)]
    public NetCoordinates Coordinates;

    public TrenchPrepareGrassDoAfterEvent(NetCoordinates coordinates)
    {
        Coordinates = coordinates;
    }
}
