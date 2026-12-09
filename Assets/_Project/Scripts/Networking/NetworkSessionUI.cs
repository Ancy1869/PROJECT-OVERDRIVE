using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

/// <summary>
/// Temporary development UI for starting and stopping an NGO session.
/// Ensures the NetworkManager has a valid UnityTransport before starting.
/// </summary>
public sealed class NetworkSessionUI : MonoBehaviour
{
    private string statusMessage = "Not connected";
    private NetworkManager subscribedManager;

    private void OnEnable() => TrySubscribe();

    private void Update()
    {
        if (subscribedManager != NetworkManager.Singleton)
        {
            Unsubscribe();
            TrySubscribe();
        }
    }

    private void OnDisable() => Unsubscribe();

    private void TrySubscribe()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || subscribedManager == manager)
            return;

        subscribedManager = manager;
        subscribedManager.OnServerStarted += HandleServerStarted;
        subscribedManager.OnClientConnectedCallback += HandleClientConnected;
        subscribedManager.OnClientDisconnectCallback += HandleClientDisconnected;
    }

    private void Unsubscribe()
    {
        if (subscribedManager == null)
            return;

        subscribedManager.OnServerStarted -= HandleServerStarted;
        subscribedManager.OnClientConnectedCallback -= HandleClientConnected;
        subscribedManager.OnClientDisconnectCallback -= HandleClientDisconnected;
        subscribedManager = null;
    }

    private void OnGUI()
    {
        GUILayout.BeginArea(new Rect(16, 16, 300, 240), GUI.skin.box);
        GUILayout.Label("PROJECT OVERDRIVE - NETWORK");

        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null)
        {
            GUILayout.Label("NetworkManager not found in this scene.");
            GUILayout.EndArea();
            return;
        }

        GUILayout.Label($"Status: {statusMessage}");

        if (!manager.IsListening)
        {
            if (GUILayout.Button("Start Host")) StartHost();
            if (GUILayout.Button("Start Client")) StartClient();
            if (GUILayout.Button("Start Server")) StartServer();
        }
        else
        {
            GUILayout.Label($"Local Client ID: {manager.LocalClientId}");
            if (GUILayout.Button("Disconnect / Stop")) StopSession();
        }

        GUILayout.EndArea();
    }

    public void StartHost()
    {
        if (!CanStartSession(out NetworkManager manager))
            return;

        bool started = manager.StartHost();
        statusMessage = started ? "Starting as Host..." : "Could not start Host. Check the Console.";
        if (!started)
            Debug.LogError("[PROJECT OVERDRIVE] StartHost returned false. Check NetworkManager and UnityTransport configuration.");
    }

    public void StartClient()
    {
        if (!CanStartSession(out NetworkManager manager))
            return;

        bool started = manager.StartClient();
        statusMessage = started ? "Connecting as Client..." : "Could not start Client. Check the Console.";
        if (!started)
            Debug.LogError("[PROJECT OVERDRIVE] StartClient returned false. Check NetworkManager and UnityTransport configuration.");
    }

    public void StartServer()
    {
        if (!CanStartSession(out NetworkManager manager))
            return;

        bool started = manager.StartServer();
        statusMessage = started ? "Starting dedicated Server..." : "Could not start Server. Check the Console.";
        if (!started)
            Debug.LogError("[PROJECT OVERDRIVE] StartServer returned false. Check NetworkManager and UnityTransport configuration.");
    }

    public void StopSession()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsListening)
            return;

        manager.Shutdown();
        statusMessage = "Disconnecting...";
    }

    private bool CanStartSession(out NetworkManager manager)
    {
        manager = NetworkManager.Singleton;

        if (manager == null)
        {
            statusMessage = "NetworkManager not found.";
            return false;
        }

        if (manager.IsListening)
        {
            statusMessage = "A session is already running.";
            return false;
        }

        // A missing transport causes NGO to fail during StartHost/StartClient.
        // Assign UnityTransport explicitly instead of relying only on Inspector serialization.
        UnityTransport transport = manager.GetComponent<UnityTransport>();
        if (transport == null)
            transport = manager.gameObject.AddComponent<UnityTransport>();

        if (manager.NetworkConfig.NetworkTransport != transport)
            manager.NetworkConfig.NetworkTransport = transport;

        if (manager.NetworkConfig.NetworkTransport == null)
        {
            statusMessage = "No network transport available. UnityTransport could not be assigned.";
            Debug.LogError("[PROJECT OVERDRIVE] NetworkManager has no NetworkTransport. Start was cancelled.");
            return false;
        }

        return true;
    }

    private void HandleServerStarted()
    {
        NetworkManager manager = NetworkManager.Singleton;
        statusMessage = manager != null && manager.IsHost ? "Host running" : "Server running";
    }

    private void HandleClientConnected(ulong clientId)
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && clientId == manager.LocalClientId)
            statusMessage = manager.IsHost ? "Host running" : "Connected as Client";
    }

    private void HandleClientDisconnected(ulong clientId)
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && clientId == manager.LocalClientId)
            statusMessage = "Disconnected";
    }
}
