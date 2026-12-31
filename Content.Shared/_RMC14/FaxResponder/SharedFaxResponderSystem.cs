using Content.Shared.Actions;

namespace Content.Shared._RMC14.FaxResponder;

public abstract partial class SharedFaxResponderSystem : EntitySystem
{
    [Dependency] private SharedActionsSystem _actions = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<JoinFaxResponderComponent, MapInitEvent>(OnJoinFaxResponderMapInit);
    }

    private void OnJoinFaxResponderMapInit(Entity<JoinFaxResponderComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent, ref ent.Comp.Action, ent.Comp.ActionId);
        Dirty(ent);
    }
}
