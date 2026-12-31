using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._RMC14.FaxResponder;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(SharedFaxResponderSystem))]
public sealed partial class JoinFaxResponderComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntProtoId ActionId = "RMCActionJoinFaxResponder";

    [DataField, AutoNetworkedField]
    public EntityUid? Action;
}
