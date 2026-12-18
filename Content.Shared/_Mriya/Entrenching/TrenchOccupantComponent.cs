using Robust.Shared.GameStates;

namespace Content.Shared._Mriya.Entrenching;

[RegisterComponent, NetworkedComponent]
[Access(typeof(TrenchSystem))]
public sealed partial class TrenchOccupantComponent : Component
{
}
