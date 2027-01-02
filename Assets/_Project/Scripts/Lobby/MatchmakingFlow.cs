using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

public enum MatchmakingState
{
    Idle,
    Connecting,        // signing in to Unity services
    Searching,         // quick join / creating a session
    WaitingForPlayers, // in a session, waiting until it is full
    StartingMatch,     // host is loading the game scene
    InMatch,
    Error
}

/// <summary>
/// Quick match without dedicated servers (Closed Beta):
///  1. Press FIND MATCH in the Lobby scene.
///  2. Unity "Quick Join" looks for an open session. If there is none, this player
///     creates one and automatically becomes the host (relay, no port forwarding).
///  3. As soon as the session is full the host locks it and loads the game scene for everybody.
///  4. LEAVE MATCH (or the host quitting) brings everybody back to the Lobby.
///
/// Created automatically (no scene setup needed). Only the networking layer lives here:
/// the match rules stay in MatchManager, so for Early Access (dedicated servers) only
/// "who runs the server" changes.
///
/// Requires: project linked to a Unity project (Project Settings > Services) and the
/// Multiplayer Services package (added to Packages/manifest.json).
/// </summary>
public sealed class MatchmakingFlow : MonoBehaviour
{
    public const string LobbySceneName = "Lobby";
    public const string GameSceneName = "Skirmish";

    private static int playersPerMatch;

    /// <summary>
    /// Players per match: given by the picked map (1v1, 3v3, 6v6). "-players n" on the command
    /// line overrides it for tests; the host can also start early with a button.
    /// </summary>
    public static int PlayersPerMatch
    {
        get
        {
            if (playersPerMatch == 0)
            {
                string value = GetCommandLineValue("-players");
                playersPerMatch = int.TryParse(value, out int parsed) && parsed >= 1 ? parsed : -1;
            }

            return playersPerMatch > 0 ? playersPerMatch : GameMaps.PlayersOn(GameMaps.Selected);
        }
    }

    private const float QuickJoinTimeoutSeconds = 5f;
    private const ushort TrainingPort = 7790;

    private static MatchmakingFlow instance;

    private MatchmakingState state = MatchmakingState.Idle;
    private string message = string.Empty;
    private ISession session;
    private bool cancelRequested;
    private bool leaving;

    private NetworkManager subscribedManager;

    private GUIStyle titleStyle;
    private GUIStyle textStyle;
    private GUIStyle buttonStyle;
    private GUIStyle nameStyle;
    private GUIStyle debugStyle;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (instance != null || Application.isBatchMode)
            return;

        GameObject host = new GameObject("MatchmakingFlow");
        DontDestroyOnLoad(host);
        host.AddComponent<MatchmakingFlow>();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        playersPerMatch = 0;
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
        SceneManager.sceneLoaded += HandleSceneLoaded;
        Application.logMessageReceived += HandleLogMessage;
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        Application.logMessageReceived -= HandleLogMessage;

        if (instance == this)
            instance = null;
    }

    private static bool InLobbyScene => SceneManager.GetActiveScene().name == LobbySceneName;

    // ------------------------------------------------------------------ search

    private async void StartSearch()
    {
        if (state != MatchmakingState.Idle && state != MatchmakingState.Error)
            return;

        cancelRequested = false;

        try
        {
            state = MatchmakingState.Connecting;
            message = "Connecting to Unity services...";
            await EnsureSignedIn();

            if (cancelRequested)
            {
                ResetToIdle();
                return;
            }

            PrepareNetworkManager();

            // A network manager that is still running or shutting down (previous match or failed
            // attempt) makes the session fail with "Failed to start the network manager".
            await WaitForNetworkStopped();

            state = MatchmakingState.Searching;
            message = "Searching for a match...";

            // Only players who picked the same map are matched.
            string map = GameMaps.Selected.ToString();

            QuickJoinOptions quickJoinOptions = new QuickJoinOptions
            {
                Filters = new List<FilterOption>
                {
                    new FilterOption(FilterField.AvailableSlots, "1", FilterOperation.GreaterOrEqual),
                    new FilterOption(FilterField.StringIndex1, map, FilterOperation.Equal)
                },
                Timeout = TimeSpan.FromSeconds(QuickJoinTimeoutSeconds),
                CreateSession = true // nobody found: create one and become the host
            };

            SessionOptions sessionOptions = new SessionOptions
            {
                MaxPlayers = PlayersPerMatch,
                Type = "Session",
                SessionProperties = new Dictionary<string, SessionProperty>
                {
                    { "map", new SessionProperty(map, VisibilityPropertyOptions.Public, PropertyIndex.String1) }
                }
            }.WithRelayNetwork();

            ISession joined = await MultiplayerService.Instance.MatchmakeSessionAsync(quickJoinOptions, sessionOptions);

            if (cancelRequested)
            {
                await LeaveSessionAsync(joined);
                ResetToIdle();
                return;
            }

            session = joined;
            state = MatchmakingState.WaitingForPlayers;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            state = MatchmakingState.Error;
            message = "Could not find a match: " + exception.Message
                + "\nCheck that the project is linked to a Unity project (Project Settings > Services) and that Lobby and Relay are enabled.";
            ShutdownNetwork();
        }
    }

    /// <summary>The training room: a local host on the picked map, no sign-in, relay or session.</summary>
    private async void StartTraining()
    {
        if (state != MatchmakingState.Idle && state != MatchmakingState.Error)
            return;

        try
        {
            state = MatchmakingState.StartingMatch;
            message = "Opening the training room...";

            PrepareNetworkManager();
            await WaitForNetworkStopped();

            NetworkManager manager = NetworkManager.Singleton;
            if (!(manager.NetworkConfig.NetworkTransport is UnityTransport transport))
                throw new InvalidOperationException("The NetworkManager has no Unity Transport.");

            transport.SetConnectionData("127.0.0.1", TrainingPort);
            TrainingRoom.Active = true;

            if (!manager.StartHost())
                throw new InvalidOperationException("The local host did not start.");

            SceneEventProgressStatus status = manager.SceneManager.LoadScene(GameSceneName, LoadSceneMode.Single);
            if (status != SceneEventProgressStatus.Started)
                throw new InvalidOperationException("Could not load the game scene (" + status + ").");

            state = MatchmakingState.InMatch;
            message = string.Empty;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            TrainingRoom.Active = false;
            state = MatchmakingState.Error;
            message = "Training could not start: " + exception.Message;
            ShutdownNetwork();
        }
    }

    private static async System.Threading.Tasks.Task WaitForNetworkStopped()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null)
            return;

        if (manager.IsListening && !manager.ShutdownInProgress)
        {
            Debug.LogWarning("PROJECT OVERDRIVE [Lobby]: the network was still running before the search, shutting it down.");
            manager.Shutdown();
        }

        for (int i = 0; i < 50 && manager != null && (manager.IsListening || manager.ShutdownInProgress); i++)
            await System.Threading.Tasks.Task.Delay(100);
    }

    private static async System.Threading.Tasks.Task EnsureSignedIn()
    {
        if (UnityServices.State != ServicesInitializationState.Initialized)
        {
            // A fresh profile per launch, so several instances on one PC are different players.
            // Start with "-profile name" to choose the profile yourself.
            string profile = GetCommandLineValue("-profile") ?? Guid.NewGuid().ToString("N").Substring(0, 12);

            InitializationOptions options = new InitializationOptions();
            options.SetProfile(profile);
            await UnityServices.InitializeAsync(options);
        }

        if (!AuthenticationService.Instance.IsSignedIn)
            await AuthenticationService.Instance.SignInAnonymouslyAsync();
    }

    private static string GetCommandLineValue(string name)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == name)
                return args[i + 1];
        }

        return null;
    }

    /// <summary>
    /// Players are NOT spawned by Netcode while they are in the lobby. The MatchManager
    /// spawns them (at their team spawn) once the game scene is loaded.
    /// </summary>
    private void PrepareNetworkManager()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null)
            throw new InvalidOperationException("There is no NetworkManager in the Lobby scene. Run Tools > PROJECT OVERDRIVE > Build Lobby Scene.");

        manager.NetworkConfig.ConnectionApproval = true;
        manager.ConnectionApprovalCallback = (request, response) =>
        {
            response.Approved = true;
            response.CreatePlayerObject = false;
        };

        if (subscribedManager != manager)
        {
            if (subscribedManager != null)
                subscribedManager.OnClientStopped -= HandleClientStopped;

            manager.OnClientStopped += HandleClientStopped;
            subscribedManager = manager;
        }
    }

    // ------------------------------------------------------------- in a session

    private void Update()
    {
        TrackSceneEvents();
        RefreshDebugCounters();

        // The cursor is locked during a match, so there is a key for leaving as well.
        if ((state == MatchmakingState.InMatch || state == MatchmakingState.StartingMatch)
            && !InLobbyScene
            && Keyboard.current != null
            && Keyboard.current.f10Key.wasPressedThisFrame)
        {
            CancelSearchOrLeave();
            return;
        }

        if (state != MatchmakingState.WaitingForPlayers)
            return;

        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsListening || !manager.IsHost)
            return;

        // Everybody is connected through the relay: lock the session and start.
        if (manager.ConnectedClientsIds.Count >= PlayersPerMatch)
            BeginMatch();
    }

    private async void BeginMatch()
    {
        state = MatchmakingState.StartingMatch;
        message = "Starting match...";

        try
        {
            if (session != null && session.IsHost)
            {
                // No more joiners once the match is about to start.
                session.AsHost().IsLocked = true;
                await session.AsHost().SavePropertiesAsync();
            }
        }
        catch (Exception exception)
        {
            // Not fatal: the session is full anyway.
            Debug.LogWarning("PROJECT OVERDRIVE: could not lock the session: " + exception.Message);
        }

        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsHost)
            return;

        SceneEventProgressStatus status = manager.SceneManager.LoadScene(GameSceneName, LoadSceneMode.Single);
        if (status != SceneEventProgressStatus.Started)
        {
            state = MatchmakingState.Error;
            message = "Could not load the game scene (" + status + "). Is '" + GameSceneName + "' in the Build Settings?";
        }
    }

    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name == LobbySceneName)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
        else if (scene.name == GameSceneName)
        {
            RemoveDuplicateNetworkManagers(scene);

            if (session != null)
            {
                state = MatchmakingState.InMatch;
                message = string.Empty;
            }
        }
    }

    /// <summary>
    /// The game scene has its own NetworkManager (for starting it directly in the editor).
    /// During a lobby session the persistent lobby NetworkManager is the real one, so the
    /// scene's copy and its development UI are removed to avoid two managers fighting.
    /// </summary>
    private static void RemoveDuplicateNetworkManagers(Scene scene)
    {
        NetworkManager active = NetworkManager.Singleton;
        if (active == null)
            return;

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (NetworkManager duplicate in root.GetComponentsInChildren<NetworkManager>(true))
            {
                if (duplicate == active)
                    continue;

                Debug.Log("PROJECT OVERDRIVE [Lobby]: removing duplicate NetworkManager '" + duplicate.name + "' from the game scene.");
                Destroy(duplicate.gameObject);
            }

            foreach (NetworkSessionUI sessionUi in root.GetComponentsInChildren<NetworkSessionUI>(true))
                Destroy(sessionUi);
        }
    }

    // ------------------------------------------------------------- diagnostics

    private NetworkSceneManager trackedSceneManager;
    private readonly List<string> debugLines = new List<string>();
    private float nextDebugRefresh;
    private int debugNetworkManagerCount;
    private int debugSpawnedCount;

    private void AddDebugLine(string line)
    {
        Debug.Log("PROJECT OVERDRIVE [Lobby]: " + line);
        debugLines.Add(line);
        if (debugLines.Count > 8)
            debugLines.RemoveAt(0);
    }

    private void TrackSceneEvents()
    {
        NetworkManager manager = NetworkManager.Singleton;
        NetworkSceneManager current = manager != null && manager.IsListening ? manager.SceneManager : null;
        if (current == trackedSceneManager)
            return;

        if (trackedSceneManager != null)
            trackedSceneManager.OnSceneEvent -= HandleSceneEvent;

        trackedSceneManager = current;
        if (trackedSceneManager != null)
            trackedSceneManager.OnSceneEvent += HandleSceneEvent;
    }

    private void HandleSceneEvent(SceneEvent sceneEvent)
    {
        AddDebugLine("scene event " + sceneEvent.SceneEventType + "  " + sceneEvent.SceneName + "  client " + sceneEvent.ClientId);
    }

    private readonly List<string> debugErrors = new List<string>();
    private int debugSceneObjects;
    private int debugSceneObjectsSpawned;

    private void HandleLogMessage(string condition, string stackTrace, LogType type)
    {
        if (type == LogType.Log)
            return;

        if (condition.StartsWith("PROJECT OVERDRIVE [Lobby]"))
            return;

        string line = type + ": " + condition.Replace('\n', ' ');
        if (line.Length > 170)
            line = line.Substring(0, 170) + "...";

        if (debugErrors.Count > 0 && debugErrors[debugErrors.Count - 1] == line)
            return;

        debugErrors.Add(line);
        if (debugErrors.Count > 5)
            debugErrors.RemoveAt(0);
    }

    private void RefreshDebugCounters()
    {
        if (Time.unscaledTime < nextDebugRefresh)
            return;

        nextDebugRefresh = Time.unscaledTime + 0.5f;
        debugNetworkManagerCount = FindObjectsByType<NetworkManager>(FindObjectsSortMode.None).Length;

        NetworkObject[] sceneObjects = FindObjectsByType<NetworkObject>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        debugSceneObjects = sceneObjects.Length;
        debugSceneObjectsSpawned = 0;
        foreach (NetworkObject networkObject in sceneObjects)
        {
            if (networkObject.IsSpawned)
                debugSceneObjectsSpawned++;
        }

        NetworkManager manager = NetworkManager.Singleton;
        debugSpawnedCount = manager != null && manager.IsListening && manager.SpawnManager != null
            ? manager.SpawnManager.SpawnedObjects.Count
            : 0;
    }

    private void DrawDebugPanel()
    {
        NetworkManager manager = NetworkManager.Singleton;
        string role = manager == null ? "no NetworkManager"
            : !manager.IsListening ? "not listening"
            : manager.IsHost ? "HOST"
            : manager.IsServer ? "SERVER"
            : "CLIENT";

        bool hasPlayer = manager != null && manager.IsListening && manager.SpawnManager != null
            && manager.SpawnManager.GetLocalPlayerObject() != null;

        string text = "NET DEBUG  scene " + SceneManager.GetActiveScene().name
            + "  |  " + role
            + "  |  clients " + (manager != null && manager.IsServer ? manager.ConnectedClientsIds.Count.ToString() : "?")
            + "  |  spawned objects " + debugSpawnedCount
            + "  |  NetworkObjects in scene " + debugSceneObjects + " (spawned " + debugSceneObjectsSpawned + ")"
            + "  |  MatchManager " + (MatchManager.Instance != null ? "yes" : "NO")
            + "  |  NetworkManagers in scenes " + debugNetworkManagerCount
            + "  |  local player " + (hasPlayer ? "yes" : "NO")
            + "\n" + string.Join("\n", debugLines);

        if (debugErrors.Count > 0)
            text += "\n<color=#ff6040>" + string.Join("\n", debugErrors) + "</color>";

        GUI.Label(new Rect(10f, Screen.height - 330f, Screen.width - 20f, 320f), text, debugStyle);
    }

    // --------------------------------------------------------- leaving / ending

    /// <summary>For buttons of other screens.</summary>
    public static void LeaveMatch()
    {
        MatchmakingFlow flow = FindFirstObjectByType<MatchmakingFlow>();
        if (flow != null)
            flow.CancelSearchOrLeave();
    }

    private async void CancelSearchOrLeave()
    {
        if (leaving)
            return;

        if (state == MatchmakingState.Connecting || state == MatchmakingState.Searching)
        {
            // The pending request finishes first and then leaves again (see StartSearch).
            cancelRequested = true;
            message = "Cancelling...";
            return;
        }

        leaving = true;
        message = "Leaving...";

        try
        {
            await LeaveSessionAsync(session);
        }
        finally
        {
            session = null;
            leaving = false;
        }

        ShutdownNetwork();

        // The network shutdown triggers HandleClientStopped, which returns to the lobby.
        // If nothing was running, make sure the state is clean anyway.
        if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening)
            ReturnToLobby();
    }

    private static async System.Threading.Tasks.Task LeaveSessionAsync(ISession target)
    {
        if (target == null)
            return;

        try
        {
            if (target.IsHost)
                await target.AsHost().DeleteAsync(); // ends the session for everybody
            else
                await target.LeaveAsync();
        }
        catch (Exception exception)
        {
            Debug.LogWarning("PROJECT OVERDRIVE: leaving the session failed: " + exception.Message);
        }
    }

    private static void ShutdownNetwork()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening)
            manager.Shutdown();
    }

    /// <summary>Local network stopped: we left, the host left, or the connection was lost.</summary>
    private void HandleClientStopped(bool wasHost)
    {
        session = null;
        ReturnToLobby();
    }

    private void ReturnToLobby()
    {
        StopAllCoroutines();
        StartCoroutine(ReturnToLobbyRoutine());
    }

    private IEnumerator ReturnToLobbyRoutine()
    {
        yield return null;

        // The persistent NetworkManager is replaced by the fresh one of the Lobby scene.
        NetworkManager old = NetworkManager.Singleton;
        if (old != null && !InLobbyScene)
        {
            if (old.IsListening)
                old.Shutdown();

            subscribedManager = null;
            Destroy(old.gameObject);
            yield return null;
        }

        // Keep an error message visible; everything else starts clean.
        if (state != MatchmakingState.Error)
        {
            state = MatchmakingState.Idle;
            message = string.Empty;
        }

        cancelRequested = false;
        TrainingRoom.Active = false;

        if (!InLobbyScene)
            SceneManager.LoadScene(LobbySceneName);
    }

    private void ResetToIdle()
    {
        state = MatchmakingState.Idle;
        message = string.Empty;
        cancelRequested = false;
    }

    // ---------------------------------------------------------------------- UI

    private void EnsureStyles()
    {
        if (titleStyle != null)
            return;

        titleStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 44,
            fontStyle = FontStyle.Bold
        };

        textStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 18,
            wordWrap = true
        };

        debugStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.LowerLeft,
            fontSize = 12,
            wordWrap = true,
            richText = true,
            normal = { textColor = new Color(0.75f, 0.75f, 0.75f) }
        };

        nameStyle = new GUIStyle(GUI.skin.textField)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 18
        };

        buttonStyle = new GUIStyle(GUI.skin.button)
        {
            fontSize = 22,
            fontStyle = FontStyle.Bold
        };
    }

    private void OnGUI()
    {
        EnsureStyles();

        if (InLobbyScene)
            DrawLobby();
        else if (state == MatchmakingState.InMatch || state == MatchmakingState.StartingMatch)
            DrawLeaveButton();

        if (!InLobbyScene)
            DrawDebugPanel();
    }

    private void DrawLobby()
    {
        if (SettingsMenu.IsOpen)
            return; // nothing behind the settings panel can be clicked by accident

        float centerX = Screen.width * 0.5f;
        float top = Screen.height * 0.22f;

        GUI.Label(new Rect(0f, top, Screen.width, 60f), "PROJECT OVERDRIVE", titleStyle);

        bool busy = state == MatchmakingState.Connecting
            || state == MatchmakingState.Searching
            || state == MatchmakingState.WaitingForPlayers
            || state == MatchmakingState.StartingMatch;

        GUI.Label(new Rect(centerX - 230f, top + 68f, 90f, 30f), "NAME", textStyle);
        GUI.enabled = !busy;
        PlayerName.Local = GUI.TextField(new Rect(centerX - 130f, top + 68f, 260f, 30f),
            PlayerName.Local, PlayerName.MaxLength, nameStyle);
        GUI.enabled = true;

        Rect buttonRect = new Rect(centerX - 130f, top + 110f, 260f, 56f);

        if (!busy)
        {
            if (GUI.Button(buttonRect, "FIND MATCH", buttonStyle))
                StartSearch();
        }
        else if (state != MatchmakingState.StartingMatch)
        {
            if (GUI.Button(buttonRect, "CANCEL", buttonStyle))
                CancelSearchOrLeave();
        }

        GUI.enabled = !busy;
        for (int i = 0; i < GameMaps.Names.Length; i++)
        {
            bool picked = GameMaps.Selected == i;
            Rect mapRect = new Rect(centerX - 289f + i * 194f, top + 180f, 188f, 36f);

            if (GUI.Button(mapRect, picked ? "> " + GameMaps.Names[i] + " <" : GameMaps.Names[i]) && !picked)
                GameMaps.Selected = i;
        }

        GUI.enabled = true;

        if (!busy && GUI.Button(new Rect(centerX + 142f, top + 110f, 147f, 56f), "TRAINING"))
            StartTraining();

        string status = message;
        if (state == MatchmakingState.WaitingForPlayers && session != null)
        {
            status = "Match found. Waiting for players  " + session.PlayerCount + " / " + PlayersPerMatch
                + (session.IsHost ? "\nYou are the host." : string.Empty);
        }

        if (!string.IsNullOrEmpty(status))
            GUI.Label(new Rect(centerX - 300f, top + 228f, 600f, 90f), status, textStyle);

        // Not full yet: the host can start with whoever is there (at least two).
        NetworkManager network = NetworkManager.Singleton;
        if (state == MatchmakingState.WaitingForPlayers && network != null && network.IsListening && network.IsHost
            && network.ConnectedClientsIds.Count >= 2
            && GUI.Button(new Rect(centerX - 110f, top + 288f, 220f, 34f), "START NOW"))
            BeginMatch();

        if (GUI.Button(new Rect(centerX - 80f, top + 330f, 160f, 36f), "SETTINGS  [ESC]"))
            SettingsMenu.Open();
    }

    private void DrawLeaveButton()
    {
        if (GUI.Button(new Rect(Screen.width - 180f, Screen.height - 56f, 160f, 36f), "LEAVE MATCH  [F10]"))
            CancelSearchOrLeave();
    }
}
