using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Server._RMC14.FaxResponder;

// on a fax responder mob so its slot stays taken until it cryos
[RegisterComponent]
[Access(typeof(FaxResponderSystem))]
public sealed partial class FaxResponderComponent : Component
{
    [DataField]
    public ProtoId<JobPrototype> Job;

    [DataField]
    public EntityUid? Station;
}
