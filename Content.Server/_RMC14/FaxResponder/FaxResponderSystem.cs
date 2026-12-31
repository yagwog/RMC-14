using System.Linq;
using Content.Server._RMC14.Rules.DistressSignal;
using Content.Server.GameTicking;
using Content.Server.Preferences.Managers;
using Content.Server.Spawners.EntitySystems;
using Content.Server.Station.Systems;
using Content.Server.StationRecords;
using Content.Server.StationRecords.Systems;
using Content.Shared._RMC14.CCVar;
using Content.Shared._RMC14.Cryostorage;
using Content.Shared._RMC14.FaxResponder;
using Content.Shared._RMC14.GameTicking;
using Content.Shared.GameTicking;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Content.Shared.StationRecords;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._RMC14.FaxResponder;

public sealed partial class FaxResponderSystem : SharedFaxResponderSystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private GameTicker _gameTicker = default!;
    [Dependency] private IServerPreferencesManager _prefs = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private StationRecordsSystem _stationRecords = default!;
    [Dependency] private StationSpawningSystem _stationSpawning = default!;

    // Jobs that show up in the lobby button window
    private static readonly ProtoId<JobPrototype>[] VisibleJobs =
    [
        "CMWeYaresponder",
        "CMFreePressResponder",
    ];

    public override void Initialize()
    {
        base.Initialize();

        // Run before the distress signal and default spawn systems, otherwise they put responders on the ship
        SubscribeLocalEvent<PlayerSpawningEvent>(OnPlayerSpawning,
            before: [typeof(CMDistressSignalRuleSystem), typeof(SpawnPointSystem)]);
        // after distress signal loads the fax office and picks xenos and survivors
        SubscribeLocalEvent<RulePlayerSpawningEvent>(OnRulePlayerSpawning,
            after: [typeof(CMDistressSignalRuleSystem)]);
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawnComplete);
        SubscribeLocalEvent<FaxResponderComponent, EnteredCryostorageEvent>(OnResponderEnteredCryostorage);
        SubscribeLocalEvent<FaxResponderComponent, ComponentRemove>(OnResponderRemove);
        SubscribeLocalEvent<RMCPlayerJoinedLobbyEvent>(OnPlayerJoinedLobby);
        SubscribeNetworkEvent<FaxResponderStatusRequest>(OnStatusRequest);
        SubscribeNetworkEvent<JoinFaxResponderRequest>(OnJoinRequest);

        // Push the new status to everyone so open lobby windows update straight away
        Subs.CVar(_config, RMCCVars.RMCFaxRespondersEnabled, _ => RaiseNetworkEvent(GetStatus()));
    }

    private void OnPlayerSpawning(PlayerSpawningEvent args)
    {
        if (args.SpawnResult != null)
            return;

        if (args.Job == null)
            return;

        // Find matching fax responder spawn point
        var query = EntityQueryEnumerator<FaxResponderSpawnPointComponent, TransformComponent>();
        var possiblePositions = new List<EntityCoordinates>();

        while (query.MoveNext(out _, out var comp, out var xform))
        {
            if (comp.Job == args.Job)
                possiblePositions.Add(xform.Coordinates);
        }

        if (possiblePositions.Count == 0)
            return;

        var spawnLoc = _random.Pick(possiblePositions);
        args.SpawnResult = _stationSpawning.SpawnPlayerMob(
            spawnLoc,
            args.Job,
            args.HumanoidCharacterProfile,
            args.Station);
    }

    private void OnRulePlayerSpawning(RulePlayerSpawningEvent ev)
    {
        if (!_config.GetCVar(RMCCVars.RMCFaxRespondersEnabled))
            return;

        for (var priority = JobPriority.High; priority > JobPriority.Never; priority--)
        {
            foreach (var job in VisibleJobs)
            {
                if (!IsTaken(job) && HasSpawnPoint(job))
                    PickRoundstartResponder(ev, job, priority);
            }
        }
    }

    private void OnPlayerSpawnComplete(PlayerSpawnCompleteEvent ev)
    {
        if (ev.JobId == null || Array.IndexOf(VisibleJobs, (ProtoId<JobPrototype>) ev.JobId) < 0)
            return;

        var responder = EnsureComp<FaxResponderComponent>(ev.Mob);
        responder.Job = ev.JobId;
        responder.Station = ev.Station;
        RaiseNetworkEvent(GetStatus());

        RaiseNetworkEvent(new FaxResponderRulesEvent(), ev.Player);
    }

    private void OnResponderEnteredCryostorage(Entity<FaxResponderComponent> ent, ref EnteredCryostorageEvent args)
    {
        RemCompDeferred<FaxResponderComponent>(ent);

        // fax office isnt part of a station so cryo leaves their record
        if (ent.Comp.Station is not { } station ||
            !TryComp(station, out StationRecordsComponent? records) ||
            _stationRecords.GetRecordByName(station, Name(ent), records) is not { } id)
        {
            return;
        }

        _stationRecords.RemoveRecord(new StationRecordKey(id, station), records);
    }

    private void OnResponderRemove(Entity<FaxResponderComponent> ent, ref ComponentRemove args)
    {
        RaiseNetworkEvent(GetStatus());
    }

    private void OnPlayerJoinedLobby(ref RMCPlayerJoinedLobbyEvent ev)
    {
        RaiseNetworkEvent(GetStatus(), ev.Player);
    }

    private void OnStatusRequest(FaxResponderStatusRequest msg, EntitySessionEventArgs args)
    {
        RaiseNetworkEvent(GetStatus(), args.SenderSession);
    }

    private void OnJoinRequest(JoinFaxResponderRequest msg, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;

        if (!_config.GetCVar(RMCCVars.RMCFaxRespondersEnabled))
            return;

        if (_gameTicker.RunLevel != GameRunLevel.InRound)
            return;

        if (!_gameTicker.PlayerGameStatuses.TryGetValue(session.UserId, out var status))
            return;

        // players still in a body cant use this to leave it
        if (status == PlayerGameStatus.JoinedGame && !HasComp<JoinFaxResponderComponent>(session.AttachedEntity))
            return;

        if (Array.IndexOf(VisibleJobs, msg.Job) < 0 || IsTaken(msg.Job))
            return;

        // Without a spawn point the default spawn system would put them on the ship instead
        if (!HasSpawnPoint(msg.Job))
            return;

        // Handles mind, job role, bans, whitelist and playtime checks.
        // OnPlayerSpawning places them at the fax responder spawn point.
        _gameTicker.MakeJoinGame(session, EntityUid.Invalid, msg.Job, character: GetResponderProfile(session, msg.Job));
    }

    private void PickRoundstartResponder(RulePlayerSpawningEvent ev, ProtoId<JobPrototype> job, JobPriority priority)
    {
        var candidates = new List<ICommonSession>();
        foreach (var player in ev.PlayerPool)
        {
            if (ev.Profiles.TryGetValue(player.UserId, out var profile) &&
                profile.JobPriorities.GetValueOrDefault(job) == priority)
            {
                candidates.Add(player);
            }
        }

        _random.Shuffle(candidates);
        foreach (var player in candidates)
        {
            var character = GetResponderProfile(player, job);

            // spawning checks bans and hours so only keep whoever actually joined
            _gameTicker.MakeJoinGame(player, EntityUid.Invalid, job, lateJoin: false, character: character);
            if (_gameTicker.PlayerGameStatuses.GetValueOrDefault(player.UserId) != PlayerGameStatus.JoinedGame)
                continue;

            ev.PlayerPool.Remove(player);
            return;
        }
    }

    // character with this job set highest and the selected one wins ties
    private HumanoidCharacterProfile? GetResponderProfile(ICommonSession player, ProtoId<JobPrototype> job)
    {
        if (!_prefs.TryGetCachedPreferences(player.UserId, out var prefs))
            return null;

        var best = prefs.SelectedCharacter as HumanoidCharacterProfile;
        var bestPriority = best?.JobPriorities.GetValueOrDefault(job) ?? JobPriority.Never;
        foreach (var slot in prefs.Characters.Keys.Order())
        {
            if (prefs.Characters[slot] is not HumanoidCharacterProfile character)
                continue;

            var priority = character.JobPriorities.GetValueOrDefault(job);
            if (priority <= bestPriority)
                continue;

            best = character;
            bestPriority = priority;
        }

        return best;
    }

    private bool HasSpawnPoint(ProtoId<JobPrototype> job)
    {
        var query = EntityQueryEnumerator<FaxResponderSpawnPointComponent>();
        while (query.MoveNext(out _, out var comp))
        {
            if (comp.Job == job)
                return true;
        }

        return false;
    }

    private bool IsTaken(ProtoId<JobPrototype> job)
    {
        var query = AllEntityQuery<FaxResponderComponent>();
        while (query.MoveNext(out _, out var comp))
        {
            if (comp.Job == job)
                return true;
        }

        return false;
    }

    private FaxResponderStatusEvent GetStatus()
    {
        var jobs = new List<FaxResponderJobStatus>();
        if (!_config.GetCVar(RMCCVars.RMCFaxRespondersEnabled))
            return new FaxResponderStatusEvent(jobs);

        foreach (var job in VisibleJobs)
        {
            if (!HasSpawnPoint(job))
                continue;

            jobs.Add(new FaxResponderJobStatus(job, IsTaken(job)));
        }

        return new FaxResponderStatusEvent(jobs);
    }
}
