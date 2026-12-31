using Content.Client._RMC14.Lobby;
using Content.Shared._RMC14.FaxResponder;
using Content.Shared.Roles;
using Robust.Client.UserInterface;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Client._RMC14.FaxResponder;

public sealed partial class FaxResponderSystem : SharedFaxResponderSystem
{
    [Dependency] private INetManager _net = default!;
    [Dependency] private IUserInterfaceManager _ui = default!;

    public List<FaxResponderJobStatus> Jobs { get; private set; } = new();

    private FaxResponderRulesWindow? _rulesWindow;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<JoinFaxResponderComponent, JoinFaxResponderActionEvent>(OnJoinFaxResponderAction);
        SubscribeNetworkEvent<FaxResponderStatusEvent>(OnStatusReceived);
        SubscribeNetworkEvent<FaxResponderRulesEvent>(OnRulesReceived);
    }

    private void OnJoinFaxResponderAction(Entity<JoinFaxResponderComponent> ent, ref JoinFaxResponderActionEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        _ui.GetUIController<RMCLobbyUIController>().OpenJoinFaxResponderWindow();
    }

    private void OnStatusReceived(FaxResponderStatusEvent ev)
    {
        Jobs = ev.Jobs;
        var changedEv = new FaxResponderStatusChangedEvent(ev.Jobs);
        RaiseLocalEvent(ref changedEv);
    }

    private void OnRulesReceived(FaxResponderRulesEvent ev)
    {
        if (_rulesWindow is { IsOpen: true })
            return;

        _rulesWindow = new FaxResponderRulesWindow();
        _rulesWindow.OnClose += () => _rulesWindow = null;
        _rulesWindow.OpenCentered();
    }

    public void RequestStatus()
    {
        if (_net.IsServer)
            return;

        RaiseNetworkEvent(new FaxResponderStatusRequest());
    }

    public void RequestJoin(ProtoId<JobPrototype> job)
    {
        if (_net.IsServer)
            return;

        RaiseNetworkEvent(new JoinFaxResponderRequest(job));
    }
}
