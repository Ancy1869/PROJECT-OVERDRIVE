using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public enum MatchPhase
{
    Waiting = 0,    // not enough players: free practice, quick respawns
    Countdown = 1,  // everybody spawned at their team spawn, free to move inside the own spawn
    Live = 2,       // round running
    RoundEnd = 3,   // short pause, winner shown
    MatchEnd = 4,   // a team reached the target score
    HeroSelect = 5  // before round 1: every player picks and locks a hero, nobody is spawned
}

/// <summary>
/// Server-authoritative match flow for a two-team round-based mode:
///  - Round is won when every player of the enemy team is dead at the same time.
///  - Every death inside a round makes the next respawn of that player longer.
///  - No time limit: a shrinking zone (damage outside of it) forces the fight.
///    Capture zones only give buffs, they do not decide rounds.
///  - First team to <see cref="roundsToWin"/> round wins takes the match.
///  - Every match starts with the hero select (agent select): each player picks and locks a
///    hero (a hero can only be locked once per team), then round 1 begins.
///
/// Place ONE object with NetworkObject + MatchManager in the scene (the
/// "Build Skirmish Test Map" editor tool does that). Without a MatchManager in
/// the scene the old free-for-all test behaviour is unchanged.
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public sealed partial class MatchManager : NetworkBehaviour
{
    public const int TeamCount = 2;
    private const int DrawResult = 2;

    public static MatchManager Instance { get; private set; }

    [Header("Rules")]
    [SerializeField, Min(1)] private int roundsToWin = 5;
    [SerializeField, Min(1f)] private float buyPhaseSeconds = 20f;
    [SerializeField, Min(1f)] private float roundEndSeconds = 5f;
    [SerializeField, Min(1f)] private float endScreenSeconds = 20f;
    [SerializeField, Min(1)] private int minPlayersPerTeam = 1;

    [Header("Hero select (before every match)")]
    [SerializeField, Min(5f)] private float heroSelectSeconds = 30f;
    [Tooltip("When everybody has locked in, the select ends after this many seconds.")]
    [SerializeField, Min(0.5f)] private float heroSelectAllLockedSeconds = 1.5f;
    [Tooltip("A hero can only be picked by one player per team (as long as there are enough heroes).")]
    [SerializeField] private bool uniqueHeroesPerTeam = true;

    [Header("Spawn barriers (buy phase)")]
    [Tooltip("Distance of the barriers from the middle of the map (x axis), one per team side.")]
    [SerializeField, Min(0f)] private float spawnBarrierX = 10f;
    [Tooltip("Width of the spawn exit the barrier closes (z axis).")]
    [SerializeField, Min(0.5f)] private float spawnBarrierWidth = 6f;
    [SerializeField, Min(2f)] private float spawnBarrierHeight = 4f;

    [Header("Shrinking zone (replaces a round time limit)")]
    [SerializeField] private Vector3 zoneCenter = Vector3.zero;
    [Tooltip("Radius at round start. Should cover the whole arena.")]
    [SerializeField, Min(1f)] private float zoneStartRadius = 24f;
    [SerializeField, Min(1f)] private float zoneEndRadius = 5f;
    [Tooltip("Seconds after round start before the zone starts to shrink.")]
    [SerializeField, Min(0f)] private float zoneStartDelaySeconds = 20f;
    [SerializeField, Min(1f)] private float zoneShrinkSeconds = 70f;
    [Tooltip("Damage per second for everyone outside the zone.")]
    [SerializeField, Min(1f)] private float outsideZoneDamagePerSecond = 15f;

    [Header("Respawn (inside a live round)")]
    [Tooltip("Respawn time after the first death of a round.")]
    [SerializeField, Min(0.5f)] private float baseRespawnSeconds = 3f;
    [Tooltip("Extra time added on the 2nd death. Every further death adds 1 s more than the one before: 3, 7, 12, 18, 25, 33 ...")]
    [SerializeField, Min(0f)] private float firstRespawnStepSeconds = 4f;
    [Tooltip("Safety cap so the wait can never grow absurdly long.")]
    [SerializeField, Min(0.5f)] private float maxRespawnSeconds = 60f;
    [Tooltip("Respawn time while waiting for players (free practice).")]
    [SerializeField, Min(0.5f)] private float waitingRespawnSeconds = 2f;

    private readonly NetworkVariable<MatchPhase> phase = new NetworkVariable<MatchPhase>(MatchPhase.Waiting);
    // Set by the host when the lobby's post-match-found agent select is used.
    // The in-match HeroSelectScreen stays hidden while clients submit their picks.
    private readonly NetworkVariable<bool> lobbyAgentSelection = new NetworkVariable<bool>(false);
    private readonly NetworkVariable<int> scoreTeam0 = new NetworkVariable<int>(0);
    private readonly NetworkVariable<int> scoreTeam1 = new NetworkVariable<int>(0);
    private readonly NetworkVariable<int> roundNumber = new NetworkVariable<int>(0);
    private readonly NetworkVariable<int> roundWinner = new NetworkVariable<int>(-1);
    private readonly NetworkVariable<double> phaseEndsAt = new NetworkVariable<double>(0d);
    private readonly NetworkVariable<double> liveStartedAt = new NetworkVariable<double>(0d);

    // Hero select state, visible to everybody (the select screen shows the teammates' picks).
    private readonly NetworkList<HeroSelection> selections = new NetworkList<HeroSelection>();

    // ---- server-only state
    private readonly Dictionary<ulong, int> teamByClient = new Dictionary<ulong, int>();
    private readonly Dictionary<ulong, int> deathsThisRound = new Dictionary<ulong, int>();
    private readonly HashSet<ulong> alive = new HashSet<ulong>();
    private readonly Dictionary<ulong, Coroutine> pendingSpawns = new Dictionary<ulong, Coroutine>();
    private readonly int[] spawnCursor = new int[TeamCount];

    // ---- local (per machine) state, used by HUD
    private static int localTeam = -1;
    private static bool localPlayerAlive;
    private float respawnEndsAt;

    private double lastZoneTick;
    private const float ZoneTickSeconds = 0.5f;
    private LineRenderer zoneRingGround;
    private LineRenderer zoneRingTop;
    private readonly List<GameObject> spawnBarriers = new List<GameObject>();
    private float[] spawnExitZ = { 0f };

    // Which map is played (see GameMaps), decided by the host.
    private readonly NetworkVariable<int> mapId = new NetworkVariable<int>(GameMaps.Skirmish);

    private GUIStyle boxStyle;
    private GUIStyle scoreStyle;
    private GUIStyle statusStyle;
    private GUIStyle bannerStyle;
    private GUIStyle smallLeftStyle;
    private string lastSpawnIssue;

    // ------------------------------------------------------------ static helpers

    /// <summary>Shooting and taking damage are only possible while waiting or live.</summary>
    public static bool CombatAllowed =>
        Instance == null
        || Instance.phase.Value == MatchPhase.Waiting
        || Instance.phase.Value == MatchPhase.Live;

    public static Color GetTeamColor(int team)
    {
        return team == 0
            ? new Color(0.15f, 0.75f, 1f, 1f)
            : new Color(1f, 0.55f, 0.1f, 1f);
    }

    public static string GetTeamName(int team)
    {
        return team == 0 ? "ALPHA" : "BRAVO";
    }

    /// <summary>True while this machine's player is alive (not dead / waiting to respawn).</summary>
    public static bool LocalPlayerAlive => localPlayerAlive;

    /// <summary>Team of this machine's player, -1 outside of a match.</summary>
    public static int LocalTeam => localTeam;

    public static void SetLocalTeam(int team)
    {
        if (team >= 0)
            localTeam = team;
    }

    public static void SetLocalPlayerAlive(bool isAlive)
    {
        localPlayerAlive = isAlive;
        if (isAlive && Instance != null)
            Instance.respawnEndsAt = 0f;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
        localTeam = -1;
        localPlayerAlive = false;
    }

    // ---------------------------------------------------------------- lifecycle

    public override void OnNetworkSpawn()
    {
        Instance = this;
        if (IsServer)
            lobbyAgentSelection.Value = PlayerPrefs.GetInt("overdrive.lobbyAgentSelect", 0) == 1;

        // The map first: the server needs its spawn points before anybody is spawned.
        if (IsServer)
            mapId.Value = GameMaps.Selected;

        mapId.OnValueChanged += HandleMapChanged;
        ApplyMap(mapId.Value);
        ServerResetSockets();

        // The agent select screen is local UI, every machine (host and clients) gets it.
        if (!Application.isBatchMode && GetComponent<HeroSelectScreen>() == null)
            gameObject.AddComponent<HeroSelectScreen>();

        if (!Application.isBatchMode && GetComponent<MatchEndScreen>() == null)
            gameObject.AddComponent<MatchEndScreen>();

        if (!Application.isBatchMode && GetComponent<Minimap>() == null)
            gameObject.AddComponent<Minimap>();

        // The lobby selection is submitted to the server once the match enters its
        // normal hero-select phase. That phase becomes a short hidden hand-off, not a
        // second visible selection screen.
        StartCoroutine(SubmitLobbyAgentSelection());

        if (!IsServer)
            return;

        if (TrainingRoom.Active && GetComponent<TrainingRoom>() == null)
            gameObject.AddComponent<TrainingRoom>();

        NetworkManager.OnClientConnectedCallback += HandleClientConnected;
        NetworkManager.OnClientDisconnectCallback += HandleClientDisconnected;

        Debug.Log("PROJECT OVERDRIVE [Match]: MatchManager spawned on server. Connected clients: "
            + NetworkManager.ConnectedClientsIds.Count
            + ", player prefab: " + (NetworkManager.NetworkConfig.PlayerPrefab != null
                ? NetworkManager.NetworkConfig.PlayerPrefab.name
                : "NONE"));

        foreach (ulong clientId in new List<ulong>(NetworkManager.ConnectedClientsIds))
            HandleClientConnected(clientId);
    }

    public override void OnNetworkDespawn()
    {
        if (Instance == this)
            Instance = null;

        mapId.OnValueChanged -= HandleMapChanged;

        if (IsServer && NetworkManager != null)
        {
            NetworkManager.OnClientConnectedCallback -= HandleClientConnected;
            NetworkManager.OnClientDisconnectCallback -= HandleClientDisconnected;
        }

        StopAllCoroutines();
        DestroyZoneVisuals();
        DestroySpawnBarriers();
        DestroySockets();
        pendingSpawns.Clear();
        teamByClient.Clear();
        deathsThisRound.Clear();
        alive.Clear();
    }

    private void Update()
    {
        if (!IsSpawned)
            return;

        UpdateZoneVisual();
        UpdateSpawnBarriers();
        UpdateSockets();
        UpdateMapProps();

        if (!IsServer)
            return;

        double now = NetworkManager.ServerTime.Time;

        ServerEnsurePlayersSpawned();
        ServerTickSockets(now);
        ThornTraps.ServerTick();
        ServerTickMapProps(now);

        if (phase.Value != MatchPhase.Waiting && !TeamsPopulated())
        {
            ResetToWaiting();
            return;
        }

        switch (phase.Value)
        {
            case MatchPhase.Waiting:
                if (TeamsPopulated())
                    StartMatch();
                break;

            case MatchPhase.HeroSelect:
                UpdateHeroSelect(now);
                break;

            case MatchPhase.Countdown:
                if (now >= phaseEndsAt.Value)
                    BeginLive();
                break;

            case MatchPhase.Live:
                CheckRoundWin();
                if (phase.Value == MatchPhase.Live)
                    TickZoneDamage(now);
                break;

            case MatchPhase.RoundEnd:
                if (now >= phaseEndsAt.Value)
                    StartRound();
                break;

            case MatchPhase.MatchEnd:
                if (now >= phaseEndsAt.Value)
                    StartMatch();
                break;
        }
    }

    // ------------------------------------------------------- players join / leave

    private void HandleClientConnected(ulong clientId)
    {
        if (teamByClient.ContainsKey(clientId))
            return;

        int team = PickTeamForNewPlayer();
        teamByClient[clientId] = team;

        if (phase.Value == MatchPhase.HeroSelect)
        {
            // Joined while the others are choosing: takes part in the select, nobody spawns yet.
            AddSelectionEntry(clientId, team);
            return;
        }

        // Joined later (countdown / round): no select, gets a hero that is still free in the team.
        if (phase.Value != MatchPhase.Waiting && LoadoutManager.Instance != null)
            LoadoutManager.Instance.ServerSetHero(clientId, PickHeroForLateJoiner(clientId, team));

        // Joining during a live round: treat like a first death (base respawn time).
        float delay = phase.Value == MatchPhase.Live ? baseRespawnSeconds : 0.2f;
        QueueSpawn(clientId, delay);
    }

    private float nextSpawnWatchdog;
    private readonly List<ulong> watchdogBuffer = new List<ulong>();

    /// <summary>
    /// Safety net: every connected player that has a team but neither a player object nor a
    /// pending spawn (for example because an earlier spawn failed) gets spawned again.
    /// </summary>
    private void ServerEnsurePlayersSpawned()
    {
        if (Time.time < nextSpawnWatchdog)
            return;

        nextSpawnWatchdog = Time.time + 1f;

        MatchPhase current = phase.Value;
        if (current != MatchPhase.Waiting && current != MatchPhase.Countdown && current != MatchPhase.Live)
            return;

        watchdogBuffer.Clear();
        foreach (ulong clientId in NetworkManager.ConnectedClientsIds)
            watchdogBuffer.Add(clientId);

        foreach (ulong clientId in watchdogBuffer)
        {
            if (!teamByClient.ContainsKey(clientId))
            {
                Debug.LogWarning("PROJECT OVERDRIVE [Match]: client " + clientId + " had no team. Assigning one.");
                HandleClientConnected(clientId);
                continue;
            }

            if (pendingSpawns.ContainsKey(clientId))
                continue;

            if (!NetworkManager.ConnectedClients.TryGetValue(clientId, out NetworkClient client))
                continue;

            NetworkObject playerObject = client.PlayerObject;
            if (playerObject != null && playerObject.IsSpawned)
                continue;

            // Dead players wait for their respawn through a pending spawn, so this one is stuck.
            Debug.LogWarning("PROJECT OVERDRIVE [Match]: client " + clientId + " has no player object and no pending spawn. Respawning.");
            QueueSpawn(clientId, 0.05f);
        }
    }

    private void HandleClientDisconnected(ulong clientId)
    {
        teamByClient.Remove(clientId);
        deathsThisRound.Remove(clientId);
        alive.Remove(clientId);
        StopPending(clientId);

        int selectionIndex = FindSelection(clientId);
        if (selectionIndex >= 0)
            selections.RemoveAt(selectionIndex);

        if (phase.Value == MatchPhase.Live)
            CheckRoundWin();
    }

    private int PickTeamForNewPlayer()
    {
        int[] counts = new int[TeamCount];
        foreach (int team in teamByClient.Values)
            counts[team]++;

        return counts[0] <= counts[1] ? 0 : 1;
    }

    private bool TeamsPopulated()
    {
        int[] counts = new int[TeamCount];
        foreach (int team in teamByClient.Values)
            counts[team]++;

        return counts[0] >= minPlayersPerTeam && counts[1] >= minPlayersPerTeam;
    }

    // -------------------------------------------------------------- match flow

    private void ResetToWaiting()
    {
        HouseOfCards.ServerAbortAll();
        DeadMansHandServer.AbortAll();
        ServerResetSockets();
        ThornTraps.Clear();
        ServerResetMapProps();
        selections.Clear();
        scoreTeam0.Value = 0;
        scoreTeam1.Value = 0;
        roundNumber.Value = 0;
        roundWinner.Value = -1;
        phase.Value = MatchPhase.Waiting;
        phaseEndsAt.Value = 0d;
    }

    private IEnumerator SubmitLobbyAgentSelection()
    {
        // NetworkVariables are synchronized with the spawned MatchManager before this
        // coroutine's first frame on clients.
        yield return null;
        if (!IsSpawned || !lobbyAgentSelection.Value)
            yield break;

        while (IsSpawned && phase.Value != MatchPhase.HeroSelect)
            yield return null;

        // Keep the normal server-side timeout as a fallback, but do not lock a player's
        // pick until they have actually pressed CONFIRM in the lobby agent-select screen.
        while (IsSpawned && phase.Value == MatchPhase.HeroSelect
            && PlayerPrefs.GetInt("overdrive.lobbyAgentConfirmed", 0) != 1)
            yield return null;

        if (!IsSpawned || phase.Value != MatchPhase.HeroSelect)
            yield break;

        int heroId = Mathf.Clamp(
            PlayerPrefs.GetInt("overdrive.showcase", HeroCatalog.DefaultHeroId),
            0, HeroCatalog.Count - 1);

        if (IsServer)
            ServerApplyLobbyAgentSelection(NetworkManager.LocalClientId, heroId);
        else
            SubmitLobbyAgentSelectionRpc(heroId);

        PlayerPrefs.DeleteKey("overdrive.lobbyAgentSelect");
        PlayerPrefs.DeleteKey("overdrive.lobbyAgentConfirmed");
        PlayerPrefs.Save();
    }

    [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable, RequireOwnership = false)]
    private void SubmitLobbyAgentSelectionRpc(int heroId, RpcParams rpcParams = default)
    {
        if (!IsServer)
            return;

        ServerApplyLobbyAgentSelection(rpcParams.Receive.SenderClientId, heroId);
    }

    private void ServerApplyLobbyAgentSelection(ulong clientId, int heroId)
    {
        if (!IsServer || !lobbyAgentSelection.Value || phase.Value != MatchPhase.HeroSelect)
            return;

        int index = FindSelection(clientId);
        if (index < 0)
            return;

        HeroSelection entry = selections[index];
        if (!HeroCatalog.IsValid(heroId)
            || IsHeroLockedByTeammate(entry.Team, heroId, clientId))
            heroId = FirstFreeHero(entry.Team, clientId);

        entry.HeroId = heroId;
        entry.Locked = true;
        selections[index] = entry;
    }

    private void StartMatch()
    {
        scoreTeam0.Value = 0;
        scoreTeam1.Value = 0;
        roundNumber.Value = 0;

        if (LoadoutManager.Instance != null)
            LoadoutManager.Instance.ServerResetMatch();

        BeginHeroSelect();
    }

    // ------------------------------------------------------------- hero select

    /// <summary>Everybody leaves the arena and picks a hero. Round 1 starts afterwards.</summary>
    private void BeginHeroSelect()
    {
        HouseOfCards.ServerAbortAll();
        DeadMansHandServer.AbortAll();
        StopAllPending();
        deathsThisRound.Clear();
        alive.Clear();

        // Players that were free-roaming while waiting (or the last match) are removed.
        foreach (NetworkClient client in new List<NetworkClient>(NetworkManager.ConnectedClientsList))
        {
            NetworkObject playerObject = client.PlayerObject;
            if (playerObject != null && playerObject.IsSpawned)
                playerObject.Despawn(true);
        }

        selections.Clear();
        foreach (KeyValuePair<ulong, int> entry in teamByClient)
            AddSelectionEntry(entry.Key, entry.Value);

        roundWinner.Value = -1;
        phase.Value = MatchPhase.HeroSelect;
        phaseEndsAt.Value = NetworkManager.ServerTime.Time + heroSelectSeconds;
    }

    private void UpdateHeroSelect(double now)
    {
        if (now >= phaseEndsAt.Value)
        {
            FinishHeroSelect();
            return;
        }

        // Everybody locked in: shorten the wait.
        if (selections.Count > 0 && AllLockedIn()
            && phaseEndsAt.Value - now > heroSelectAllLockedSeconds)
        {
            phaseEndsAt.Value = now + heroSelectAllLockedSeconds;
        }
    }

    private void FinishHeroSelect()
    {
        // Players who did not lock in get what they hovered over, or a free hero if a teammate took it.
        for (int i = 0; i < selections.Count; i++)
        {
            HeroSelection entry = selections[i];
            int heroId = entry.HeroId;

            if (!HeroCatalog.IsValid(heroId) || (!entry.Locked && IsHeroLockedByTeammate(entry.Team, heroId, entry.ClientId)))
                heroId = FirstFreeHero(entry.Team, entry.ClientId);

            if (LoadoutManager.Instance != null)
                LoadoutManager.Instance.ServerSetHero(entry.ClientId, heroId);
        }

        selections.Clear();
        lobbyAgentSelection.Value = false;
        StartRound();
    }

    private void AddSelectionEntry(ulong clientId, int team)
    {
        selections.Add(new HeroSelection
        {
            ClientId = clientId,
            Team = team,
            HeroId = FirstFreeHero(team, clientId, includeHovered: true),
            Locked = false
        });
    }

    private int FindSelection(ulong clientId)
    {
        for (int i = 0; i < selections.Count; i++)
        {
            if (selections[i].ClientId == clientId)
                return i;
        }

        return -1;
    }

    private bool AllLockedIn()
    {
        for (int i = 0; i < selections.Count; i++)
        {
            if (!selections[i].Locked)
                return false;
        }

        return true;
    }

    /// <summary>True if a teammate (not <paramref name="clientId"/>) has this hero locked in.</summary>
    private bool IsHeroLockedByTeammate(int team, int heroId, ulong clientId)
    {
        if (!uniqueHeroesPerTeam || HeroCatalog.Count <= 1)
            return false;

        for (int i = 0; i < selections.Count; i++)
        {
            HeroSelection other = selections[i];
            if (other.Team == team && other.ClientId != clientId && other.Locked && other.HeroId == heroId)
                return true;
        }

        return false;
    }

    /// <summary>First hero nobody in the team has locked (or, with includeHovered, even looked at).</summary>
    private int FirstFreeHero(int team, ulong clientId, bool includeHovered = false)
    {
        for (int heroId = 0; heroId < HeroCatalog.Count; heroId++)
        {
            bool taken = false;
            for (int i = 0; i < selections.Count; i++)
            {
                HeroSelection other = selections[i];
                if (other.Team != team || other.ClientId == clientId || other.HeroId != heroId)
                    continue;

                if (other.Locked || includeHovered)
                {
                    taken = true;
                    break;
                }
            }

            if (!taken)
                return heroId;
        }

        return HeroCatalog.DefaultHeroId;
    }

    /// <summary>For players joining after the select: a hero that no teammate currently plays.</summary>
    private int PickHeroForLateJoiner(ulong clientId, int team)
    {
        if (LoadoutManager.Instance == null)
            return HeroCatalog.DefaultHeroId;

        for (int heroId = 0; heroId < HeroCatalog.Count; heroId++)
        {
            bool used = false;
            foreach (KeyValuePair<ulong, int> entry in teamByClient)
            {
                if (entry.Key == clientId || entry.Value != team)
                    continue;

                if (LoadoutManager.Instance.ServerGetHeroId(entry.Key) == heroId)
                {
                    used = true;
                    break;
                }
            }

            if (!used || !uniqueHeroesPerTeam)
                return heroId;
        }

        return HeroCatalog.DefaultHeroId;
    }

    [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable, RequireOwnership = false)]
    private void SelectHeroRpc(int heroId, RpcParams rpcParams = default)
    {
        if (!IsServer || phase.Value != MatchPhase.HeroSelect || !HeroCatalog.IsValid(heroId))
            return;

        ulong sender = rpcParams.Receive.SenderClientId;
        int index = FindSelection(sender);
        if (index < 0)
            return;

        HeroSelection entry = selections[index];
        if (entry.Locked || entry.HeroId == heroId || IsHeroLockedByTeammate(entry.Team, heroId, sender))
            return;

        entry.HeroId = heroId;
        selections[index] = entry;
    }

    [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable, RequireOwnership = false)]
    private void LockHeroRpc(RpcParams rpcParams = default)
    {
        if (!IsServer || phase.Value != MatchPhase.HeroSelect)
            return;

        ulong sender = rpcParams.Receive.SenderClientId;
        int index = FindSelection(sender);
        if (index < 0)
            return;

        HeroSelection entry = selections[index];
        if (entry.Locked || IsHeroLockedByTeammate(entry.Team, entry.HeroId, sender))
            return;

        entry.Locked = true;
        selections[index] = entry;
    }

    // ---- API for the select screen (runs on every machine)

    public void RequestSelectHero(int heroId) => SelectHeroRpc(heroId);

    public void RequestLockHero() => LockHeroRpc();

    public int SelectionCount => selections.Count;

    public HeroSelection GetSelection(int index) => selections[index];

    /// <summary>This machine's own row of the select (false if the player is not part of it).</summary>
    public bool TryGetLocalSelection(out HeroSelection selection)
    {
        for (int i = 0; i < selections.Count; i++)
        {
            if (selections[i].ClientId == NetworkManager.LocalClientId)
            {
                selection = selections[i];
                return true;
            }
        }

        selection = default;
        return false;
    }

    /// <summary>Client-side check for greying out heroes a teammate already locked.</summary>
    public bool IsHeroTakenByTeammate(int team, int heroId, ulong clientId)
    {
        return IsHeroLockedByTeammate(team, heroId, clientId);
    }

    public float HeroSelectSecondsLeft =>
        Mathf.Max(0f, (float)(phaseEndsAt.Value - NetworkManager.ServerTime.Time));

    private void StartRound()
    {
        HouseOfCards.ServerAbortAll();
        DeadMansHandServer.AbortAll();
        StopAllPending();
        deathsThisRound.Clear();
        alive.Clear();
        spawnCursor[0] = 0;
        spawnCursor[1] = 0;
        CaptureZone.ServerResetAll();
        ServerResetSockets();
        ThornTraps.Clear();
        ServerResetMapProps();

        // Abilities recharge before every round.
        if (LoadoutManager.Instance != null)
            LoadoutManager.Instance.ServerBeginRound();

        roundNumber.Value++;
        roundWinner.Value = -1;
        phase.Value = MatchPhase.Countdown;
        phaseEndsAt.Value = NetworkManager.ServerTime.Time + buyPhaseSeconds;

        // Everybody gets a fresh player object (full HP) at their team spawn.
        foreach (ulong clientId in new List<ulong>(teamByClient.Keys))
            QueueSpawn(clientId, 0f);
    }

    private void BeginLive()
    {
        double now = NetworkManager.ServerTime.Time;
        liveStartedAt.Value = now;
        lastZoneTick = now;
        phaseEndsAt.Value = 0d; // no time limit
        phase.Value = MatchPhase.Live;
    }

    private void CheckRoundWin()
    {
        if (phase.Value != MatchPhase.Live)
            return;

        int aliveTeam0 = CountAlive(0);
        int aliveTeam1 = CountAlive(1);

        if (aliveTeam0 == 0 && aliveTeam1 == 0)
            EndRound(DrawResult);
        else if (aliveTeam0 == 0)
            EndRound(1);
        else if (aliveTeam1 == 0)
            EndRound(0);
    }

    private void EndRound(int winner)
    {
        if (phase.Value != MatchPhase.Live)
            return;

        StopAllPending();
        roundWinner.Value = winner;

        if (winner == 0)
            scoreTeam0.Value++;
        else if (winner == 1)
            scoreTeam1.Value++;

        if (LoadoutManager.Instance != null)
        {
            LoadoutManager.Instance.ServerDropWeaponsOfDead(alive);
            LoadoutManager.Instance.ServerAwardRound(winner);
        }

        bool matchOver = scoreTeam0.Value >= roundsToWin || scoreTeam1.Value >= roundsToWin;
        phase.Value = matchOver ? MatchPhase.MatchEnd : MatchPhase.RoundEnd;
        phaseEndsAt.Value = NetworkManager.ServerTime.Time
            + (matchOver ? endScreenSeconds : roundEndSeconds);

        if (matchOver && LoadoutManager.Instance != null)
            LoadoutManager.Instance.ServerPushScores();
    }

    private int CountAlive(int team)
    {
        int count = 0;
        foreach (ulong clientId in alive)
        {
            if (teamByClient.TryGetValue(clientId, out int clientTeam) && clientTeam == team)
                count++;
        }

        return count;
    }

    /// <summary>Server: living players of a team (used for ace detection).</summary>
    public int ServerCountAlive(int team)
    {
        return CountAlive(team);
    }

    /// <summary>Server: number of players in a team, dead or alive.</summary>
    public int ServerTeamSize(int team)
    {
        int count = 0;
        foreach (int clientTeam in teamByClient.Values)
        {
            if (clientTeam == team)
                count++;
        }

        return count;
    }

    // -------------------------------------------------------------------- zone

    public MatchPhase Phase => phase.Value;
    public bool UsesLobbyAgentSelection => lobbyAgentSelection.Value;
    public int Score(int team) => team == 0 ? scoreTeam0.Value : scoreTeam1.Value;
    public float PhaseSecondsLeft => Mathf.Max(0f, (float)(phaseEndsAt.Value - NetworkManager.ServerTime.Time));
    public int RoundNumber => roundNumber.Value;

    /// <summary>Current radius of the shrinking zone (same result on every machine).</summary>
    public float GetZoneRadius()
    {
        double elapsed = NetworkManager.ServerTime.Time - liveStartedAt.Value;
        if (elapsed <= zoneStartDelaySeconds)
            return zoneStartRadius;

        float t = Mathf.Clamp01((float)((elapsed - zoneStartDelaySeconds) / zoneShrinkSeconds));
        return Mathf.Lerp(zoneStartRadius, zoneEndRadius, t);
    }

    public bool IsOutsideZone(Vector3 position)
    {
        // Players inside the House of Cards arena are far away from the map but not "outside".
        if (HouseOfCardsArena.Contains(position))
            return false;

        Vector3 delta = position - zoneCenter;
        delta.y = 0f;
        return delta.magnitude > GetZoneRadius();
    }

    private void TickZoneDamage(double now)
    {
        if (now - lastZoneTick < ZoneTickSeconds)
            return;

        lastZoneTick = now;
        int damage = Mathf.Max(1, Mathf.RoundToInt(outsideZoneDamagePerSecond * ZoneTickSeconds));

        // Copy: a lethal tick removes the player from 'alive' while we iterate.
        foreach (ulong clientId in new List<ulong>(alive))
        {
            if (phase.Value != MatchPhase.Live)
                break;

            if (!NetworkManager.ConnectedClients.TryGetValue(clientId, out NetworkClient client)
                || client.PlayerObject == null)
                continue;

            if (!IsOutsideZone(client.PlayerObject.transform.position))
                continue;

            NetworkPlayerHealth health = client.PlayerObject.GetComponent<NetworkPlayerHealth>();
            if (health == null)
                continue;

            // A zone death has no killer, but still charges the victim's ultimate.
            ulong victimId = health.OwnerClientId;
            if (health.TryApplyDamage(damage, out bool killed) && killed && LoadoutManager.Instance != null)
                LoadoutManager.Instance.ServerRegisterDeath(victimId);
        }
    }

    /// <summary>Server only: team of a player (-1 if unknown).</summary>
    public int ServerGetTeam(ulong clientId)
    {
        return teamByClient.TryGetValue(clientId, out int team) ? team : -1;
    }

    /// <summary>
    /// Server only: abilities may be bought while waiting, during the round countdown,
    /// and while dead inside a live round.
    /// </summary>
    public bool ServerCanBuy(ulong clientId)
    {
        if (!IsServer)
            return false;

        switch (phase.Value)
        {
            case MatchPhase.Waiting:
            case MatchPhase.Countdown:
                return true;
            case MatchPhase.Live:
                return !alive.Contains(clientId);
            default:
                return false;
        }
    }

    /// <summary>Server only: which teams have a living player inside the given circle.</summary>
    public void ServerGetTeamPresence(Vector3 center, float radius, out bool team0Inside, out bool team1Inside)
    {
        team0Inside = false;
        team1Inside = false;

        foreach (ulong clientId in alive)
        {
            if (!teamByClient.TryGetValue(clientId, out int clientTeam))
                continue;

            if (!NetworkManager.ConnectedClients.TryGetValue(clientId, out NetworkClient client)
                || client.PlayerObject == null)
                continue;

            Vector3 delta = client.PlayerObject.transform.position - center;
            delta.y = 0f;
            if (delta.sqrMagnitude > radius * radius)
                continue;

            if (clientTeam == 0)
                team0Inside = true;
            else
                team1Inside = true;
        }
    }

    private void UpdateZoneVisual()
    {
        if (Application.isBatchMode)
            return;

        bool show = phase.Value == MatchPhase.Countdown || phase.Value == MatchPhase.Live;
        if (!show)
        {
            if (zoneRingGround != null) zoneRingGround.enabled = false;
            if (zoneRingTop != null) zoneRingTop.enabled = false;
            return;
        }

        if (zoneRingGround == null)
        {
            Color danger = new Color(1f, 0.15f, 0.15f, 1f);
            zoneRingGround = ZoneVisuals.CreateRing(transform, "Zone Ring Ground", 0.35f, danger);
            zoneRingTop = ZoneVisuals.CreateRing(transform, "Zone Ring Top", 0.2f, danger);
        }

        zoneRingGround.enabled = true;
        zoneRingTop.enabled = true;

        float radius = phase.Value == MatchPhase.Live ? GetZoneRadius() : zoneStartRadius;
        ZoneVisuals.SetRing(zoneRingGround, zoneCenter + Vector3.up * 0.15f, radius);
        ZoneVisuals.SetRing(zoneRingTop, zoneCenter + Vector3.up * 3f, radius);
    }

    /// <summary>Local on every machine: the spawn exits are closed while the buy phase runs.</summary>
    private void UpdateSpawnBarriers()
    {
        bool closed = phase.Value == MatchPhase.Countdown;

        if (closed && spawnBarriers.Count == 0)
        {
            for (int team = 0; team < TeamCount; team++)
            {
                // ALPHA spawns on the -x side, BRAVO on the +x side.
                float x = zoneCenter.x + (team == 0 ? -spawnBarrierX : spawnBarrierX);

                foreach (float exitZ in spawnExitZ)
                {
                    spawnBarriers.Add(SpawnBarrier.Create(
                        gameObject.scene, "Spawn Barrier " + GetTeamName(team),
                        new Vector3(x, zoneCenter.y, zoneCenter.z + exitZ),
                        spawnBarrierWidth, spawnBarrierHeight, GetTeamColor(team)));
                }
            }
        }

        foreach (GameObject barrier in spawnBarriers)
        {
            if (barrier != null)
                barrier.SetActive(closed);
        }
    }

    private void DestroySpawnBarriers()
    {
        foreach (GameObject barrier in spawnBarriers)
        {
            if (barrier != null)
                Destroy(barrier);
        }

        spawnBarriers.Clear();
    }

    /// <summary>Every machine: turns the scene into the chosen map and adapts the rules to its size.</summary>
    private void ApplyMap(int map)
    {
        if (layout != null)
            return; // built already

        layout = MapLayouts.Get(map);
        if (layout == null)
            return; // the scene already is the small map

        GameObject built = MapBuilder.Build(gameObject.scene, layout);
        BuildMapProps(built);

        zoneStartRadius = layout.ZoneStartRadius;
        zoneEndRadius = layout.ZoneEndRadius;
        zoneStartDelaySeconds = layout.ZoneStartDelaySeconds;
        zoneShrinkSeconds = layout.ZoneShrinkSeconds;

        spawnBarrierX = layout.SpawnWallX;
        spawnBarrierWidth = layout.ExitWidth;
        spawnExitZ = layout.ExitZ;
        DestroySpawnBarriers();

        foreach (CaptureZone zone in FindObjectsByType<CaptureZone>(FindObjectsSortMode.None))
        {
            Vector3 position = zone.transform.position;
            zone.MoveTo(new Vector3(0f, position.y, position.z < 0f ? -layout.CaptureZoneZ : layout.CaptureZoneZ));
        }
    }

    private void HandleMapChanged(int previous, int current)
    {
        ApplyMap(current);
    }

    private void DestroyZoneVisuals()
    {
        if (zoneRingGround != null)
            Destroy(zoneRingGround.gameObject);

        if (zoneRingTop != null)
            Destroy(zoneRingTop.gameObject);
    }

    private string GetLiveStatus()
    {
        double elapsed = NetworkManager.ServerTime.Time - liveStartedAt.Value;
        string zone;

        if (elapsed < zoneStartDelaySeconds)
            zone = "ZONE CLOSES IN " + Mathf.CeilToInt((float)(zoneStartDelaySeconds - elapsed));
        else if (elapsed < zoneStartDelaySeconds + zoneShrinkSeconds)
            zone = "ZONE SHRINKING";
        else
            zone = "ZONE CLOSED";

        return "ROUND " + roundNumber.Value + "  -  " + zone;
    }

    // ----------------------------------------------------------- death / respawn

    /// <summary>
    /// Server only. Called by NetworkPlayerHealth right before the dead player object is
    /// despawned. Decides if and when the player respawns.
    /// </summary>
    public void ServerHandlePlayerDeath(ulong clientId)
    {
        if (!IsServer)
            return;

        alive.Remove(clientId);

        MatchPhase current = phase.Value;

        if (current == MatchPhase.Live)
        {
            deathsThisRound.TryGetValue(clientId, out int deaths);
            deaths++;
            deathsThisRound[clientId] = deaths;

            // Death n waits base + sum of steps (step grows by 1 each death):
            // 3, 7, 12, 18, 25, 33 ... = base + (n-1)*firstStep + (n-1)(n-2)/2
            float delay = Mathf.Min(
                maxRespawnSeconds,
                baseRespawnSeconds
                    + (deaths - 1) * firstRespawnStepSeconds
                    + (deaths - 1) * (deaths - 2) * 0.5f);

            QueueSpawn(clientId, delay);
            ShowRespawnTimerRpc(clientId, delay);

            // May end the round and cancel the respawn queued above.
            CheckRoundWin();
        }
        else if (current == MatchPhase.Waiting)
        {
            QueueSpawn(clientId, waitingRespawnSeconds);
            ShowRespawnTimerRpc(clientId, waitingRespawnSeconds);
        }
        // Countdown / RoundEnd / MatchEnd: next StartRound() spawns everyone.
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Reliable)]
    private void ShowRespawnTimerRpc(ulong targetClientId, float delaySeconds)
    {
        if (NetworkManager.LocalClientId != targetClientId)
            return;

        respawnEndsAt = Time.time + delaySeconds;
    }

    private void QueueSpawn(ulong clientId, float delay)
    {
        StopPending(clientId);
        pendingSpawns[clientId] = StartCoroutine(SpawnRoutine(clientId, delay));
    }

    private void StopPending(ulong clientId)
    {
        if (!pendingSpawns.TryGetValue(clientId, out Coroutine routine))
            return;

        if (routine != null)
            StopCoroutine(routine);

        pendingSpawns.Remove(clientId);
    }

    private void StopAllPending()
    {
        foreach (Coroutine routine in pendingSpawns.Values)
        {
            if (routine != null)
                StopCoroutine(routine);
        }

        pendingSpawns.Clear();
    }

    /// <summary>Server only, training room: a fresh player object, e.g. after switching the agent.</summary>
    public void ServerRespawnNow(ulong clientId)
    {
        if (IsServer)
            QueueSpawn(clientId, 0.05f);
    }

    private bool CanSpawnNow(ulong clientId)
    {
        if (!IsSpawned || !teamByClient.ContainsKey(clientId))
            return false;

        if (!NetworkManager.ConnectedClients.ContainsKey(clientId))
            return false;

        MatchPhase current = phase.Value;
        return current == MatchPhase.Waiting
            || current == MatchPhase.Countdown
            || current == MatchPhase.Live;
    }

    private IEnumerator SpawnRoutine(ulong clientId, float delay)
    {
        if (delay > 0f)
            yield return new WaitForSeconds(delay);

        if (!CanSpawnNow(clientId))
        {
            pendingSpawns.Remove(clientId);
            yield break;
        }

        // Remove a still-existing player object (initial auto-spawn or round restart).
        if (NetworkManager.ConnectedClients.TryGetValue(clientId, out NetworkClient client))
        {
            NetworkObject existing = client.PlayerObject;
            if (existing != null && existing.IsSpawned)
            {
                existing.Despawn(true);
                yield return null;
            }
        }

        if (!CanSpawnNow(clientId))
        {
            pendingSpawns.Remove(clientId);
            yield break;
        }

        try
        {
            SpawnPlayer(clientId);
        }
        catch (System.Exception exception)
        {
            lastSpawnIssue = "spawn failed: " + exception.Message;
            Debug.LogError("PROJECT OVERDRIVE [Match]: spawning client " + clientId + " failed: " + exception);
        }

        pendingSpawns.Remove(clientId);
    }

    private void SpawnPlayer(ulong clientId)
    {
        GameObject playerPrefab = NetworkManager.NetworkConfig.PlayerPrefab;
        if (playerPrefab == null)
        {
            // Fallback: use a registered network prefab that looks like the player.
            foreach (NetworkPrefab entry in NetworkManager.NetworkConfig.Prefabs.Prefabs)
            {
                if (entry.Prefab != null && entry.Prefab.GetComponent<NetworkPlayerHealth>() != null)
                {
                    playerPrefab = entry.Prefab;
                    break;
                }
            }
        }

        if (playerPrefab == null)
        {
            lastSpawnIssue = "NO PLAYER PREFAB in NetworkManager (rebuild Lobby scene)";
            Debug.LogError("PROJECT OVERDRIVE [Match]: Player Prefab is not assigned in the NetworkManager (Lobby scene!). "
                + "Run Tools > PROJECT OVERDRIVE > Rebuild Test Setup, then Build Lobby Scene.");
            return;
        }

        if (!teamByClient.TryGetValue(clientId, out int team))
            return;

        Debug.Log("PROJECT OVERDRIVE [Match]: spawning player for client " + clientId + " (team " + team + ", phase " + phase.Value + ")");
        PickSpawn(team, out Vector3 position, out Quaternion rotation);

        GameObject instance = Instantiate(playerPrefab, position, rotation);
        NetworkObject networkObject = instance.GetComponent<NetworkObject>();
        if (networkObject == null)
        {
            Debug.LogError("PROJECT OVERDRIVE: Player Prefab has no NetworkObject component.");
            Destroy(instance);
            return;
        }

        if (instance.GetComponent<PlayerAbilities>() == null)
            Debug.LogWarning("PROJECT OVERDRIVE: Player prefab has no PlayerAbilities. Run Tools > PROJECT OVERDRIVE > Rebuild Test Setup.");

        networkObject.SpawnAsPlayerObject(clientId, true);

        if (instance.TryGetComponent(out NetworkFirstPersonController controller))
            controller.ServerSetSpawnPose(position, rotation.eulerAngles.y);

        NetworkPlayerHealth health = instance.GetComponent<NetworkPlayerHealth>();
        if (health != null)
        {
            health.ServerSetTeam(team);

            // Spawn as the hero the player picked (default hero if none).
            int heroId = LoadoutManager.Instance != null
                ? LoadoutManager.Instance.ServerGetHeroId(clientId)
                : HeroCatalog.DefaultHeroId;
            health.ServerApplyHero(heroId);
        }

        alive.Add(clientId);
    }

    private void PickSpawn(int team, out Vector3 position, out Quaternion rotation)
    {
        List<TeamSpawnPoint> candidates = new List<TeamSpawnPoint>();
        foreach (TeamSpawnPoint point in TeamSpawnPoint.All)
        {
            if (point != null && point.Team == team)
                candidates.Add(point);
        }

        if (candidates.Count > 0)
        {
            // Walk through the points so players of one team do not spawn on top of each other.
            Transform chosen = candidates[spawnCursor[team] % candidates.Count].transform;
            spawnCursor[team]++;
            position = chosen.position;
            rotation = chosen.rotation;
            return;
        }

        GameObject[] legacyPoints = GameObject.FindGameObjectsWithTag("Respawn");
        if (legacyPoints.Length > 0)
        {
            Transform chosen = legacyPoints[Random.Range(0, legacyPoints.Length)].transform;
            position = chosen.position;
            rotation = chosen.rotation;
            return;
        }

        position = new Vector3(team == 0 ? -5f : 5f, 1.5f, 0f);
        rotation = Quaternion.Euler(0f, team == 0 ? 90f : -90f, 0f);
    }

    // --------------------------------------------------------------------- HUD

    private void EnsureStyles()
    {
        if (boxStyle != null)
            return;

        boxStyle = new GUIStyle(GUI.skin.box);

        scoreStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 26,
            fontStyle = FontStyle.Bold,
            richText = true
        };

        statusStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 15,
            fontStyle = FontStyle.Bold,
            richText = true
        };

        smallLeftStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleLeft,
            fontSize = 12,
            richText = true
        };

        bannerStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 40,
            fontStyle = FontStyle.Bold,
            richText = true
        };
    }

    private static string Colored(string text, int team)
    {
        return $"<color=#{ColorUtility.ToHtmlStringRGB(GetTeamColor(team))}>{text}</color>";
    }

    private void OnGUI()
    {
        if (!IsSpawned || NetworkManager == null)
            return;

        if (phase.Value == MatchPhase.MatchEnd)
            return; // the end screen covers everything

        DrawBuildMenu(); // has buttons, so it needs the mouse events too

        if (Event.current.type != EventType.Repaint)
            return;

        EnsureStyles();
        DrawSockets();
        DrawMapPrompt();

        if (PlayerAbilities.Local != null && PlayerAbilities.Local.IsRooted && localPlayerAlive)
            GUI.Label(new Rect(0f, Screen.height - 210f, Screen.width, 24f), "SHACKLED  -  YOU CANNOT MOVE");

        float centerX = Screen.width * 0.5f;
        float remaining = Mathf.Max(0f, (float)(phaseEndsAt.Value - NetworkManager.ServerTime.Time));

        // Scoreboard
        GUI.Box(new Rect(centerX - 200f, 10f, 400f, 78f), GUIContent.none, boxStyle);
        string leftScore = Colored(GetTeamName(0) + "  " + scoreTeam0.Value, 0);
        string rightScore = Colored(scoreTeam1.Value + "  " + GetTeamName(1), 1);
        GUI.Label(
            new Rect(centerX - 200f, 12f, 400f, 40f),
            leftScore + "   :   " + rightScore,
            scoreStyle);

        string status;
        switch (phase.Value)
        {
            case MatchPhase.Waiting:
                status = TrainingRoom.Active ? "TRAINING ROOM" : "WAITING FOR PLAYERS (1 PER TEAM)";
                break;
            case MatchPhase.HeroSelect:
                status = "AGENT SELECT  -  " + Mathf.CeilToInt(remaining);
                break;
            case MatchPhase.Countdown:
                status = $"ROUND {roundNumber.Value}  -  BUY PHASE  {Mathf.CeilToInt(remaining)}";
                break;
            case MatchPhase.Live:
                status = GetLiveStatus();
                break;
            case MatchPhase.RoundEnd:
                status = $"ROUND {roundNumber.Value} OVER";
                break;
            default:
                status = "MATCH OVER";
                break;
        }

        GUI.Label(new Rect(centerX - 200f, 52f, 400f, 24f), status, statusStyle);

        // Small connection diagnostics (bottom left) for lobby / relay testing.
        NetworkObject debugPlayer = NetworkManager.SpawnManager != null
            ? NetworkManager.SpawnManager.GetLocalPlayerObject()
            : null;
        GUI.Label(
            new Rect(10f, Screen.height - 24f, 700f, 20f),
            "<color=#808080>" + (IsServer ? "HOST" : "CLIENT")
                + "  id " + NetworkManager.LocalClientId
                + "  players " + (IsServer ? NetworkManager.ConnectedClientsIds.Count.ToString() : "?")
                + "  player object: " + (debugPlayer != null ? "yes" : "NO")
                + "  phase " + phase.Value
                + (string.IsNullOrEmpty(lastSpawnIssue) ? string.Empty : "  <color=#ff6040>" + lastSpawnIssue + "</color>")
                + "</color>",
            smallLeftStyle);

        if (localTeam >= 0)
        {
            GUI.Label(
                new Rect(centerX - 200f, 74f, 400f, 20f),
                $"YOU: {Colored(GetTeamName(localTeam), localTeam)}",
                statusStyle);
        }

        // Active team buffs (from held capture zones)
        if (localTeam >= 0)
        {
            string buffs = string.Empty;
            foreach (CaptureZone zone in CaptureZone.All)
            {
                if (zone != null && zone.OwnerTeam == localTeam)
                    buffs += (buffs.Length > 0 ? "   " : string.Empty) + zone.BuffText;
            }

            if (buffs.Length > 0)
                GUI.Label(new Rect(centerX - 200f, 92f, 400f, 20f), "BUFFS: " + buffs, statusStyle);
        }

        // Warning while the local player stands outside the shrinking zone
        if (phase.Value == MatchPhase.Live && localPlayerAlive)
        {
            NetworkObject localPlayer = NetworkManager.SpawnManager.GetLocalPlayerObject();
            if (localPlayer != null && IsOutsideZone(localPlayer.transform.position))
            {
                GUI.Label(
                    new Rect(0f, Screen.height * 0.2f, Screen.width, 50f),
                    "<color=#ff3030>OUTSIDE THE ZONE!</color>",
                    bannerStyle);
            }
        }

        // Round / match result banner
        if (phase.Value == MatchPhase.RoundEnd || phase.Value == MatchPhase.MatchEnd)
        {
            string banner;
            int winner = roundWinner.Value;
            bool matchOver = phase.Value == MatchPhase.MatchEnd;

            if (winner == 0 || winner == 1)
            {
                banner = Colored(
                    matchOver ? $"{GetTeamName(winner)} WINS THE MATCH" : $"{GetTeamName(winner)} WINS THE ROUND",
                    winner);
            }
            else
            {
                banner = "ROUND DRAWN";
            }

            GUI.Label(new Rect(0f, Screen.height * 0.3f, Screen.width, 60f), banner, bannerStyle);
        }

        // Respawn countdown for the local (dead) player
        if (!localPlayerAlive && respawnEndsAt > Time.time)
        {
            GUI.Label(
                new Rect(0f, Screen.height * 0.6f, Screen.width, 50f),
                $"RESPAWN IN {(respawnEndsAt - Time.time):0.0}",
                bannerStyle);
        }
    }
}
