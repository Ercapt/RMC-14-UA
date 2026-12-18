using Robust.Shared.GameStates;

namespace Content.Shared._Mriya.Entrenching;

[RegisterComponent, NetworkedComponent]
[Access(typeof(TrenchSystem))]
public sealed partial class TrenchComponent : Component
{
    [DataField]
    public int Evasion = 30;

    [DataField]
    public int ProneEvasion = 30;
}
