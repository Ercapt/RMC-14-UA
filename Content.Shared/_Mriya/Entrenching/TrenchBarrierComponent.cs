using Robust.Shared.GameStates;

namespace Content.Shared._Mriya.Entrenching;

[RegisterComponent, NetworkedComponent]
[Access(typeof(TrenchSystem))]
public sealed partial class TrenchBarrierComponent : Component
{
    [DataField]
    public EntityUid Trench;

    [DataField]
    public Vector2i Side;
}
