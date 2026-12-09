using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public enum MatchPhase
{
    Waiting = 0,    // not enough players: free practice, quick respawns
    Countdown = 1,  // everybody spawned at their team spawn, movement frozen
    Live = 2,       // round running
    RoundEnd = 3,   // short pause, winner shown
    MatchEnd = 4    // a team reached the target score
}

/// <summary>
/// Server-authoritative match flow for a two-team round-based mode:
///  - Round is won when every player of the enemy team is dead at the same time.
///  - Every death inside a round makes the next respawn of that player longer.
///  - Round timer runs out: team with more living players wins, then more total HP.
///  - First team to <see cref="roundsToWin"/> round wins takes the match.
///
/// Place ONE object with NetworkObject + MatchManager in the scene (the
/// "Build Skirmish Test Map" editor tool does that). Without a MatchManager in
/// the scene the old free-for-all test behaviour is unchanged.
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public sealed class MatchManager : NetworkBehaviour
{
    public const int TeamCount = 2;
    private const int DrawResult = 2;

    public static MatchManager Instance { get; private set; }

    [Header("Rules")]
    [SerializeField, Min(1)] private int roundsToWin = 5;
    [SerializeField, Min(1f)] private float countdownSeconds = 5f;
    [SerializeField, Min(10f)] private float roundTimeSeconds = 120f;
    [SerializeField, Min(1f)] private float roundEndSeconds = 5f;
    [SerializeField, Min(1f)] private float matchEndSeconds = 10f;
    [SerializeField, Min(1)] private int minPlayersPerTeam = 1;

    [Header("Respawn (inside a live round)")]
    [Tooltip("Respawn time after the first death of a round.")]
    [SerializeField, Min(0.5f)] private float baseRespawnSeconds = 3.5f;
    [Tooltip("Added for every further death of the same player in the same round.")]
    [SerializeField, Min(0f)] private float respawnIncreasePerDeath = 2f;
    [SerializeField, Min(0.5f)] private float maxRespawnSeconds = 15f;
    [Tooltip("Respawn time while waiting for players (free practice).")]
    [SerializeField, Min(0.5f)] private float waitingRespawnSeconds = 2f;

    private readonly NetworkVariable<MatchPhase> phase = new NetworkVariable<MatchPhase>(MatchPhase.Waiting);
    private readonly NetworkVariable<int> scoreTeam0 = new NetworkVariable<int>(0);
    private readonly NetworkVariable<int> scoreTeam1 = new NetworkVariable<int>(0);
    private readonly NetworkVariable<int> roundNumber = new NetworkVariable<int>(0);
    private readonly NetworkVariable<int> roundWinner = new NetworkVariable<int>(-1);
    private readonly NetworkVariable<double> phaseEndsAt = new NetworkVariable<double>(0d);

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

    private GUIStyle boxStyle;
    private GUIStyle scoreStyle;
    private GUIStyle statusStyle;
    private GUIStyle bannerStyle;

    // ------------------------------------------------------------ static helpers

    /// <summary>No MatchManager in the scene = always allowed (legacy test behaviour).</summary>
    public static bool MovementAllowed =>
        Instance == null || Instance.phase.Value != MatchPhase.Countdown;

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

        if (!IsServer)
            return;

        NetworkManager.OnClientConnectedCallback += HandleClientConnected;
        NetworkManager.OnClientDisconnectCallback += HandleClientDisconnected;

        foreach (ulong clientId in new List<ulong>(NetworkManager.ConnectedClientsIds))
            HandleClientConnected(clientId);
    }

    public override void OnNetworkDespawn()
    {
        if (Instance == this)
            Instance = null;

        if (IsServer && NetworkManager != null)
        {
            NetworkManager.OnClientConnectedCallback -= HandleClientConnected;
            NetworkManager.OnClientDisconnectCallback -= HandleClientDisconnected;
        }

        StopAllCoroutines();
        pendingSpawns.Clear();
        teamByClient.Clear();
        deathsThisRound.Clear();
        alive.Clear();
    }

    private void Update()
    {
        if (!IsSpawned || !IsServer)
            return;

        double now = NetworkManager.ServerTime.Time;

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

            case MatchPhase.Countdown:
                if (now >= phaseEndsAt.Value)
                    BeginLive();
                break;

            case MatchPhase.Live:
                CheckRoundWin();
                if (phase.Value == MatchPhase.Live && now >= phaseEndsAt.Value)
                    EndRoundByTimer();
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

        teamByClient[clientId] = PickTeamForNewPlayer();

        // Joining during a live round: treat like a first death (base respawn time).
        float delay = phase.Value == MatchPhase.Live ? baseRespawnSeconds : 0.2f;
        QueueSpawn(clientId, delay);
    }

    private void HandleClientDisconnected(ulong clientId)
    {
        teamByClient.Remove(clientId);
        deathsThisRound.Remove(clientId);
        alive.Remove(clientId);
        StopPending(clientId);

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
        scoreTeam0.Value = 0;
        scoreTeam1.Value = 0;
        roundNumber.Value = 0;
        roundWinner.Value = -1;
        phase.Value = MatchPhase.Waiting;
        phaseEndsAt.Value = 0d;
    }

    private void StartMatch()
    {
        scoreTeam0.Value = 0;
        scoreTeam1.Value = 0;
        roundNumber.Value = 0;
        StartRound();
    }

    private void StartRound()
    {
        StopAllPending();
        deathsThisRound.Clear();
        alive.Clear();
        spawnCursor[0] = 0;
        spawnCursor[1] = 0;

        roundNumber.Value++;
        roundWinner.Value = -1;
        phase.Value = MatchPhase.Countdown;
        phaseEndsAt.Value = NetworkManager.ServerTime.Time + countdownSeconds;

        // Everybody gets a fresh player object (full HP) at their team spawn.
        foreach (ulong clientId in new List<ulong>(teamByClient.Keys))
            QueueSpawn(clientId, 0f);
    }

    private void BeginLive()
    {
        phase.Value = MatchPhase.Live;
        phaseEndsAt.Value = NetworkManager.ServerTime.Time + roundTimeSeconds;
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

    private void EndRoundByTimer()
    {
        int aliveTeam0 = CountAlive(0);
        int aliveTeam1 = CountAlive(1);

        if (aliveTeam0 != aliveTeam1)
        {
            EndRound(aliveTeam0 > aliveTeam1 ? 0 : 1);
            return;
        }

        int healthTeam0 = SumHealth(0);
        int healthTeam1 = SumHealth(1);

        if (healthTeam0 != healthTeam1)
            EndRound(healthTeam0 > healthTeam1 ? 0 : 1);
        else
            EndRound(DrawResult);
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

        bool matchOver = scoreTeam0.Value >= roundsToWin || scoreTeam1.Value >= roundsToWin;
        phase.Value = matchOver ? MatchPhase.MatchEnd : MatchPhase.RoundEnd;
        phaseEndsAt.Value = NetworkManager.ServerTime.Time
            + (matchOver ? matchEndSeconds : roundEndSeconds);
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

    private int SumHealth(int team)
    {
        int total = 0;
        foreach (ulong clientId in alive)
        {
            if (!teamByClient.TryGetValue(clientId, out int clientTeam) || clientTeam != team)
                continue;

            if (!NetworkManager.ConnectedClients.TryGetValue(clientId, out NetworkClient client)
                || client.PlayerObject == null)
                continue;

            NetworkPlayerHealth health = client.PlayerObject.GetComponent<NetworkPlayerHealth>();
            if (health != null)
                total += health.CurrentHealth;
        }

        return total;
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

            // 1st death: base time, every further death in the round adds more.
            float delay = Mathf.Min(
                maxRespawnSeconds,
                baseRespawnSeconds + (deaths - 1) * respawnIncreasePerDeath);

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
            yield break;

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
            yield break;

        SpawnPlayer(clientId);
        pendingSpawns.Remove(clientId);
    }

    private void SpawnPlayer(ulong clientId)
    {
        GameObject playerPrefab = NetworkManager.NetworkConfig.PlayerPrefab;
        if (playerPrefab == null)
        {
            Debug.LogError("PROJECT OVERDRIVE: Player Prefab is not assigned in NetworkManager.");
            return;
        }

        int team = teamByClient[clientId];
        PickSpawn(team, out Vector3 position, out Quaternion rotation);

        GameObject instance = Instantiate(playerPrefab, position, rotation);
        NetworkObject networkObject = instance.GetComponent<NetworkObject>();
        if (networkObject == null)
        {
            Debug.LogError("PROJECT OVERDRIVE: Player Prefab has no NetworkObject component.");
            Destroy(instance);
            return;
        }

        networkObject.SpawnAsPlayerObject(clientId, true);

        NetworkPlayerHealth health = instance.GetComponent<NetworkPlayerHealth>();
        if (health != null)
            health.ServerSetTeam(team);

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
        if (!IsSpawned || NetworkManager == null || Event.current.type != EventType.Repaint)
            return;

        EnsureStyles();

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
                status = "WAITING FOR PLAYERS (1 PER TEAM)";
                break;
            case MatchPhase.Countdown:
                status = $"ROUND {roundNumber.Value}  -  STARTS IN {Mathf.CeilToInt(remaining)}";
                break;
            case MatchPhase.Live:
                status = $"ROUND {roundNumber.Value}  -  {Mathf.FloorToInt(remaining / 60f)}:{Mathf.FloorToInt(remaining % 60f):00}";
                break;
            case MatchPhase.RoundEnd:
                status = $"ROUND {roundNumber.Value} OVER";
                break;
            default:
                status = "MATCH OVER";
                break;
        }

        GUI.Label(new Rect(centerX - 200f, 52f, 400f, 24f), status, statusStyle);

        if (localTeam >= 0)
        {
            GUI.Label(
                new Rect(centerX - 200f, 74f, 400f, 20f),
                $"YOU: {Colored(GetTeamName(localTeam), localTeam)}",
                statusStyle);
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
