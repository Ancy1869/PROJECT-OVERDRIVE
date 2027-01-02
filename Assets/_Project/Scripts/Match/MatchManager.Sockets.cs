using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

public enum GadgetType
{
    None = 0,
    Turret = 1,     // shoots the nearest visible enemy
    Tripwire = 2,   // damages and reveals whoever walks through
    Camera = 3,     // reveals visible enemies to the team
    AmmoBox = 4,    // refills reserve ammo of teammates
    MedStation = 5, // heals teammates until it is used up
    JumpPad = 6,    // launches teammates
    Jammer = 7,     // enemies nearby cannot use abilities
    CashMachine = 8 // pays the team credits while it stands
}

/// <summary>Names of the gadgets and the place where unlocking will hook in later.</summary>
public static class GadgetCatalog
{
    public static readonly string[] Names =
        { "", "TURRET", "TRIPWIRE", "CAMERA", "AMMO BOX", "MED STATION", "JUMP PAD",
          "JAMMER", "CASH MACHINE" };

    public static readonly string[] Descriptions =
    {
        "", "Shoots visible enemies", "Damages and reveals", "Reveals enemies it sees",
        "Refills reserve ammo", "Heals your team", "Launches your team",
        "Enemies nearby lose abilities", "Credits for your team"
    };

    public const int MaxGadgetHealth = 100;

    /// <summary>Later: progression / unlocks. For now everything is available.</summary>
    public static bool IsUnlocked(ulong clientId, GadgetType type)
    {
        return type != GadgetType.None;
    }
}

/// <summary>State of one build socket, synced through a NetworkList.</summary>
public struct SocketState : INetworkSerializable, IEquatable<SocketState>
{
    public int Owner;       // team, -1 = neutral
    public int Capturer;    // team the progress belongs to
    public float Progress;  // 0..1
    public int Gadget;      // GadgetType
    public int Health;      // of the gadget
    public int Stock;       // med station: health points left
    public ulong Builder;

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref Owner);
        serializer.SerializeValue(ref Capturer);
        serializer.SerializeValue(ref Progress);
        serializer.SerializeValue(ref Gadget);
        serializer.SerializeValue(ref Health);
        serializer.SerializeValue(ref Stock);
        serializer.SerializeValue(ref Builder);
    }

    public bool Equals(SocketState other)
    {
        return Owner == other.Owner && Capturer == other.Capturer && Progress.Equals(other.Progress)
            && Gadget == other.Gadget && Health == other.Health && Stock == other.Stock
            && Builder == other.Builder;
    }
}

/// <summary>
/// Build sockets (Foundry only). A team takes a socket by standing next to it alone or by
/// shooting it, then one of its players builds a gadget on it. The server decides everything;
/// only the jump pad launch runs on the owner, like all movement.
/// </summary>
public sealed partial class MatchManager
{
    private const float SocketCaptureRadius = 2.5f;
    private const float SocketCaptureSeconds = 4f;
    private const float SocketBuildRadius = 4f;
    private const float SocketTickSeconds = 0.1f;
    private const float DamageToCapture = 100f;

    private const float TurretRange = 14f;
    private const float TurretInterval = 0.4f;
    private const float TurretFirstShotDelay = 0.7f;
    private const int TurretDamage = 4;
    private const float WireLength = 9f;
    private const int WireDamage = 35;
    private const float WireRechargeSeconds = 12f;
    private const float CameraRange = 18f;
    private const float SupplyRadius = 3f;
    private const int MedStock = 150;
    private const float JammerRange = 8f;
    private const int CashPerPayout = 50;
    private const float CashPayoutSeconds = 8f;
    private const int CashStock = 400; // per team member, then the machine is empty

    // Where the build sockets of the current map are (none on the small map).
    private const int MaxSockets = 10;
    private static readonly Vector3[] NoSockets = new Vector3[0];
    private Vector3[] SocketPositions => layout != null ? layout.Sockets : NoSockets;
    private Vector3[] SocketAxes => layout != null ? layout.SocketAxes : NoSockets; // tripwire direction

    private readonly NetworkList<SocketState> sockets = new NetworkList<SocketState>();

    // server only
    private readonly double[] gadgetReadyAt = new double[MaxSockets];
    private readonly bool[] turretHadTarget = new bool[MaxSockets];
    private double nextSocketTick;

    // local
    private readonly GameObject[] socketVisuals = new GameObject[MaxSockets];
    private readonly int[] socketVisualKey = new int[MaxSockets];
    private readonly Dictionary<ulong, float> revealedUntil = new Dictionary<ulong, float>();
    private float nextJumpPadTime;
    private Material socketMaterialBase;
    private GUIStyle socketStyle;

    public bool IsRevealed(ulong clientId) =>
        revealedUntil.TryGetValue(clientId, out float until) && Time.time <= until;

    /// <summary>For the minimap: position and owning team (-1 = nobody) of every socket.</summary>
    public void ForEachSocket(System.Action<Vector3, int> action)
    {
        for (int i = 0; i < sockets.Count && i < SocketPositions.Length; i++)
            action(SocketPositions[i], sockets[i].Owner);
    }

    private bool SocketsActive =>
        phase.Value == MatchPhase.Live || phase.Value == MatchPhase.Waiting;

    // ------------------------------------------------------------------ server

    private void ServerResetSockets()
    {
        if (!IsServer)
            return;

        if (layout == null)
            return;

        SocketState neutral = new SocketState { Owner = -1, Capturer = -1 };
        for (int i = 0; i < SocketPositions.Length; i++)
        {
            if (i < sockets.Count)
                sockets[i] = neutral;
            else
                sockets.Add(neutral);

            gadgetReadyAt[i] = 0d;
            turretHadTarget[i] = false;
        }
    }

    private void ServerTickSockets(double now)
    {
        if (sockets.Count == 0 || !SocketsActive || now < nextSocketTick)
            return;

        nextSocketTick = now + SocketTickSeconds;

        // A snapshot: a gadget can kill, which changes the set of living players.
        List<NetworkPlayerHealth> players = new List<NetworkPlayerHealth>();
        foreach (ulong clientId in alive)
        {
            if (NetworkManager.ConnectedClients.TryGetValue(clientId, out NetworkClient client)
                && client.PlayerObject != null && client.PlayerObject.IsSpawned
                && client.PlayerObject.TryGetComponent(out NetworkPlayerHealth health))
                players.Add(health);
        }

        TrainingDummy.AddTo(players);

        for (int i = 0; i < sockets.Count; i++)
        {
            SocketState state = sockets[i];
            SocketState before = state;

            bool team0 = false;
            bool team1 = false;
            foreach (NetworkPlayerHealth player in players)
            {
                if (player == null || !player.IsSpawned || !IsNear(player, i, SocketCaptureRadius))
                    continue;

                if (player.Team == 0) team0 = true;
                else if (player.Team == 1) team1 = true;
            }

            // Alone at the socket: take it. Both teams there: contested.
            if (team0 != team1)
                AdvanceCapture(ref state, team0 ? 0 : 1, SocketTickSeconds / SocketCaptureSeconds);

            if (state.Gadget != (int)GadgetType.None)
                ServerRunGadget(i, ref state, players, now);

            if (!state.Equals(before))
                sockets[i] = state;
        }
    }

    /// <summary>Drains the other team's progress first, then fills the own one.</summary>
    private static void AdvanceCapture(ref SocketState state, int team, float amount)
    {
        if (state.Owner == team && state.Capturer == team && state.Progress >= 1f)
            return;

        if (state.Capturer != team)
        {
            state.Progress = Mathf.Max(0f, state.Progress - amount);
            if (state.Progress > 0f)
                return;

            // Lost: whatever stood here is gone.
            state.Capturer = team;
            state.Owner = -1;
            state.Gadget = (int)GadgetType.None;
        }
        else
        {
            state.Progress = Mathf.Min(1f, state.Progress + amount);
            if (state.Progress >= 0.999f)
            {
                state.Progress = 1f;
                state.Owner = team;
            }
        }
    }

    /// <summary>
    /// Server: does this bullet hit a socket before anything else? Shooting a neutral or enemy
    /// socket damages its gadget, or takes it over if there is none.
    /// </summary>
    public bool ServerShootSocket(Vector3 origin, Vector3 direction, float blockDistance, int shooterTeam, float damage)
    {
        if (!IsServer || shooterTeam < 0 || !SocketsActive)
            return false;

        for (int i = 0; i < sockets.Count; i++)
        {
            Vector3 toCenter = SocketPositions[i] + Vector3.up * 0.6f - origin;
            float along = Vector3.Dot(toCenter, direction);
            if (along <= 0f || along > blockDistance || (toCenter - direction * along).sqrMagnitude > 0.6f * 0.6f)
                continue;

            SocketState state = sockets[i];
            if (state.Owner == shooterTeam && state.Capturer == shooterTeam && state.Progress >= 1f)
                return false; // own socket: the bullet flies on

            if (state.Gadget != (int)GadgetType.None && state.Owner != shooterTeam)
            {
                state.Health -= Mathf.Max(1, Mathf.RoundToInt(damage));
                if (state.Health <= 0)
                    state.Gadget = (int)GadgetType.None;
            }
            else
            {
                AdvanceCapture(ref state, shooterTeam, damage / DamageToCapture);
            }

            sockets[i] = state;
            return true;
        }

        return false;
    }

    [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable, RequireOwnership = false)]
    private void BuildGadgetRpc(int index, int gadget, RpcParams rpcParams = default)
    {
        if (!IsServer || index < 0 || index >= sockets.Count
            || gadget <= (int)GadgetType.None || gadget >= GadgetCatalog.Names.Length)
            return;

        ulong sender = rpcParams.Receive.SenderClientId;
        if (!SocketsActive || !alive.Contains(sender)
            || !GadgetCatalog.IsUnlocked(sender, (GadgetType)gadget)
            || !teamByClient.TryGetValue(sender, out int team)
            || !NetworkManager.ConnectedClients.TryGetValue(sender, out NetworkClient client)
            || client.PlayerObject == null
            || !client.PlayerObject.TryGetComponent(out NetworkPlayerHealth health))
            return;

        SocketState state = sockets[index];
        if (state.Owner != team || state.Gadget != (int)GadgetType.None || !IsNear(health, index, SocketBuildRadius))
            return;

        state.Gadget = gadget;
        state.Health = GadgetCatalog.MaxGadgetHealth;
        state.Stock = gadget == (int)GadgetType.MedStation ? MedStock
            : gadget == (int)GadgetType.CashMachine ? CashStock : 0;
        state.Builder = sender;
        sockets[index] = state;

        // Short set-up time; the cash machine pays for the first time after a full interval.
        gadgetReadyAt[index] = NetworkManager.ServerTime.Time
            + (gadget == (int)GadgetType.CashMachine ? CashPayoutSeconds : 1d);
        turretHadTarget[index] = false;
    }

    private void ServerRunGadget(int index, ref SocketState state, List<NetworkPlayerHealth> players, double now)
    {
        if (now < gadgetReadyAt[index])
            return;

        Vector3 position = SocketPositions[index];

        switch ((GadgetType)state.Gadget)
        {
            case GadgetType.Turret:
            {
                Vector3 muzzle = position + Vector3.up * 1.1f;
                NetworkPlayerHealth target = null;
                float best = TurretRange;
                foreach (NetworkPlayerHealth player in players)
                {
                    if (!IsEnemyOf(player, state.Owner))
                        continue;

                    float distance = Vector3.Distance(muzzle, player.transform.position);
                    if (distance < best && CanSee(muzzle, player.transform.position))
                    {
                        best = distance;
                        target = player;
                    }
                }

                if (target == null)
                {
                    turretHadTarget[index] = false;
                }
                else if (!turretHadTarget[index])
                {
                    // Turning towards a new target takes a moment.
                    turretHadTarget[index] = true;
                    gadgetReadyAt[index] = now + TurretFirstShotDelay;
                }
                else
                {
                    gadgetReadyAt[index] = now + TurretInterval;
                    TurretShotRpc(muzzle, target.transform.position);
                    ServerGadgetDamage(target, TurretDamage, state);
                }

                break;
            }

            case GadgetType.Tripwire:
            {
                Vector3 half = SocketAxes[index] * (WireLength * 0.5f);
                foreach (NetworkPlayerHealth player in players)
                {
                    if (!IsEnemyOf(player, state.Owner)
                        || DistanceToWire(player.transform.position, position - half, position + half) > 0.5f)
                        continue;

                    gadgetReadyAt[index] = now + WireRechargeSeconds;
                    RevealRpc(state.Owner, new[] { player.OwnerClientId }, 3f);
                    ServerGadgetDamage(player, WireDamage, state);
                    break;
                }

                break;
            }

            case GadgetType.Camera:
            {
                List<ulong> seen = new List<ulong>();
                foreach (NetworkPlayerHealth player in players)
                {
                    if (IsEnemyOf(player, state.Owner)
                        && Vector3.Distance(position, player.transform.position) <= CameraRange
                        && CanSee(position + Vector3.up * 2.2f, player.transform.position))
                        seen.Add(player.OwnerClientId);
                }

                gadgetReadyAt[index] = now + 0.5d;
                if (seen.Count > 0)
                    RevealRpc(state.Owner, seen.ToArray(), 0.8f);

                break;
            }

            case GadgetType.AmmoBox:
                gadgetReadyAt[index] = now + 2d;
                foreach (NetworkPlayerHealth player in players)
                {
                    if (player != null && player.IsSpawned && player.Team == state.Owner
                        && IsNear(player, index, SupplyRadius)
                        && player.TryGetComponent(out NetworkHitscanWeapon weapon))
                        weapon.ServerResupply();
                }

                break;

            case GadgetType.MedStation:
                foreach (NetworkPlayerHealth player in players)
                {
                    if (state.Stock <= 0 || player == null || !player.IsSpawned || player.Team != state.Owner
                        || player.CurrentHealth >= player.MaxHealth || !IsNear(player, index, SupplyRadius))
                        continue;

                    player.ServerHeal(1); // 10 per second
                    state.Stock--;
                }

                if (state.Stock <= 0)
                    state.Gadget = (int)GadgetType.None;

                break;

            case GadgetType.CashMachine:
                if (phase.Value != MatchPhase.Live || LoadoutManager.Instance == null)
                    break; // no farming while waiting for players

                gadgetReadyAt[index] = now + CashPayoutSeconds;
                foreach (KeyValuePair<ulong, int> member in teamByClient)
                {
                    if (member.Value == state.Owner)
                        LoadoutManager.Instance.ServerGiveCredits(member.Key, CashPerPayout);
                }

                state.Stock -= CashPerPayout;
                if (state.Stock <= 0)
                    state.Gadget = (int)GadgetType.None;

                break;
        }
    }

    /// <summary>Is this player inside an enemy jammer? Works on the server and on clients.</summary>
    public bool IsJammed(NetworkPlayerHealth player)
    {
        if (player == null || player.Team < 0 || !SocketsActive)
            return false;

        for (int i = 0; i < sockets.Count && i < SocketPositions.Length; i++)
        {
            SocketState state = sockets[i];
            if (state.Gadget == (int)GadgetType.Jammer && state.Owner != player.Team && IsNear(player, i, JammerRange))
                return true;
        }

        return false;
    }

    private void ServerGadgetDamage(NetworkPlayerHealth target, int damage, SocketState state)
    {
        ulong victim = target.OwnerClientId;
        Vector3 victimPosition = target.transform.position;

        if (!target.TryApplyDamage(damage, out bool killed, state.Builder) || !killed || LoadoutManager.Instance == null)
            return;

        if (teamByClient.TryGetValue(state.Builder, out int team) && team == state.Owner)
            LoadoutManager.Instance.ServerRegisterKill(state.Builder, victim, victimPosition);
        else
            LoadoutManager.Instance.ServerRegisterDeath(victim);
    }

    private static bool IsEnemyOf(NetworkPlayerHealth player, int team)
    {
        return player != null && player.IsSpawned && player.CurrentHealth > 0
            && player.Team >= 0 && player.Team != team;
    }

    private bool IsNear(NetworkPlayerHealth player, int index, float radius)
    {
        Vector3 delta = player.transform.position - SocketPositions[index];
        return Mathf.Abs(delta.y) < 2.5f && delta.x * delta.x + delta.z * delta.z <= radius * radius;
    }

    private static float DistanceToWire(Vector3 point, Vector3 start, Vector3 end)
    {
        if (point.y > 2.2f)
            return float.MaxValue; // jumped over it

        start.y = end.y = point.y;
        Vector3 wire = end - start;
        float t = Mathf.Clamp01(Vector3.Dot(point - start, wire) / wire.sqrMagnitude);
        return Vector3.Distance(point, start + wire * t);
    }

    /// <summary>No map geometry in between (players do not block the view).</summary>
    private static bool CanSee(Vector3 from, Vector3 to)
    {
        Vector3 delta = to - from;
        foreach (RaycastHit hit in Physics.RaycastAll(
            from, delta.normalized, delta.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.GetComponentInParent<NetworkObject>() == null)
                return false;
        }

        return true;
    }

    // ----------------------------------------------------------------- clients

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Unreliable)]
    private void TurretShotRpc(Vector3 from, Vector3 to)
    {
        if (Application.isBatchMode)
            return;

        GameObject tracer = new GameObject("Turret Tracer");
        LineRenderer line = tracer.AddComponent<LineRenderer>();
        line.positionCount = 2;
        line.SetPosition(0, from);
        line.SetPosition(1, to);
        line.widthMultiplier = 0.04f;
        line.sharedMaterial = SocketMaterial(new Color(1f, 0.9f, 0.3f));
        Destroy(line.sharedMaterial, 0.08f);
        Destroy(tracer, 0.08f);
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Reliable)]
    private void RevealRpc(int forTeam, ulong[] clientIds, float seconds)
    {
        if (forTeam != localTeam)
            return;

        foreach (ulong clientId in clientIds)
            revealedUntil[clientId] = Time.time + seconds;
    }

    private Material SocketMaterial(Color color)
    {
        if (socketMaterialBase == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
                shader = Shader.Find("Sprites/Default");
            if (shader == null)
                shader = Shader.Find("Universal Render Pipeline/Lit");

            socketMaterialBase = new Material(shader);
        }

        return new Material(socketMaterialBase) { color = color };
    }

    /// <summary>Every machine: what the sockets look like, and the jump pad for the own player.</summary>
    private void UpdateSockets()
    {
        ReadBuildKeys();

        for (int i = 0; i < sockets.Count && i < SocketPositions.Length; i++)
        {
            SocketState state = sockets[i];

            if (!Application.isBatchMode)
            {
                int key = 1 + (state.Owner + 1) * 100 + state.Gadget;
                if (socketVisuals[i] == null || socketVisualKey[i] != key)
                {
                    DestroySocketVisual(i);
                    socketVisuals[i] = CreateSocketVisual(i, state);
                    socketVisualKey[i] = key;
                }
            }

            if (state.Gadget == (int)GadgetType.JumpPad && state.Owner == localTeam && SocketsActive)
                TryJumpPad(i);
        }
    }

    /// <summary>The empty own socket the local player stands at, or -1.</summary>
    private int BuildableSocket()
    {
        NetworkClient local = NetworkManager.LocalClient;
        if (!localPlayerAlive || !SocketsActive || local == null || local.PlayerObject == null)
            return -1;

        for (int i = 0; i < sockets.Count && i < SocketPositions.Length; i++)
        {
            SocketState state = sockets[i];
            if (state.Owner != localTeam || state.Gadget != (int)GadgetType.None)
                continue;

            Vector3 delta = local.PlayerObject.transform.position - SocketPositions[i];
            if (delta.x * delta.x + delta.z * delta.z <= SocketBuildRadius * SocketBuildRadius)
                return i;
        }

        return -1;
    }

    /// <summary>True while the local player could build: B then opens the build menu.</summary>
    public bool LocalCanBuildHere => IsSpawned && BuildableSocket() >= 0;

    private void ReadBuildKeys()
    {
        bool canBuild = BuildableSocket() >= 0;

        if (GameMenus.Current == GameMenu.Build && !canBuild)
            GameMenus.Close();

        if (!canBuild || SettingsMenu.IsOpen || Keyboard.current == null
            || !Keyboard.current.bKey.wasPressedThisFrame)
            return;

        if (GameMenus.Current == GameMenu.Build)
            GameMenus.Close();
        else
            GameMenus.Open(GameMenu.Build);
    }

    private void TryJumpPad(int index)
    {
        NetworkClient local = NetworkManager.LocalClient;
        if (Time.time < nextJumpPadTime || local == null || local.PlayerObject == null
            || !local.PlayerObject.TryGetComponent(out NetworkFirstPersonController controller))
            return;

        Vector3 delta = local.PlayerObject.transform.position - SocketPositions[index];
        if (delta.y > 1.3f || delta.x * delta.x + delta.z * delta.z > 1.1f * 1.1f)
            return;

        nextJumpPadTime = Time.time + 1f;
        controller.AddImpulse(local.PlayerObject.transform.forward * 6f, 13f);
    }

    private GameObject CreateSocketVisual(int index, SocketState state)
    {
        GameObject root = new GameObject("Build Socket " + index);
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, gameObject.scene);
        root.transform.position = SocketPositions[index];

        Color team = state.Owner >= 0 ? GetTeamColor(state.Owner) : new Color(0.8f, 0.8f, 0.8f);
        Color dark = new Color(0.15f, 0.16f, 0.18f);

        Part(root, PrimitiveType.Cylinder, new Vector3(0f, 0.04f, 0f), new Vector3(1.6f, 0.04f, 1.6f), team);
        Part(root, PrimitiveType.Cylinder, new Vector3(0f, 0.09f, 0f), new Vector3(1.3f, 0.04f, 1.3f), dark);

        switch ((GadgetType)state.Gadget)
        {
            case GadgetType.None:
                Part(root, PrimitiveType.Sphere, new Vector3(0f, 0.6f, 0f), Vector3.one * 0.45f, team);
                break;
            case GadgetType.Turret:
                Part(root, PrimitiveType.Cylinder, new Vector3(0f, 0.5f, 0f), new Vector3(0.2f, 0.45f, 0.2f), dark);
                Part(root, PrimitiveType.Cube, new Vector3(0f, 1.1f, 0f), new Vector3(0.6f, 0.4f, 0.6f), team);
                Part(root, PrimitiveType.Cube, new Vector3(0f, 1.1f, 0.5f), new Vector3(0.14f, 0.14f, 0.55f), dark);
                break;
            case GadgetType.Tripwire:
            {
                Vector3 half = SocketAxes[index] * (WireLength * 0.5f);
                foreach (Vector3 end in new[] { -half, half })
                    Part(root, PrimitiveType.Cube, end + Vector3.up * 0.35f, new Vector3(0.25f, 0.7f, 0.25f), team);

                Vector3 size = SocketAxes[index] * WireLength + Vector3.one * 0.03f;
                Part(root, PrimitiveType.Cube, Vector3.up * 0.4f, size, team);
                break;
            }

            case GadgetType.Camera:
                Part(root, PrimitiveType.Cylinder, new Vector3(0f, 1.1f, 0f), new Vector3(0.12f, 1.05f, 0.12f), dark);
                Part(root, PrimitiveType.Sphere, new Vector3(0f, 2.25f, 0f), Vector3.one * 0.45f, team);
                break;
            case GadgetType.AmmoBox:
                Part(root, PrimitiveType.Cube, new Vector3(0f, 0.4f, 0f), new Vector3(0.9f, 0.55f, 0.6f), new Color(0.25f, 0.35f, 0.18f));
                Part(root, PrimitiveType.Cube, new Vector3(0f, 0.7f, 0f), new Vector3(0.95f, 0.08f, 0.65f), team);
                break;
            case GadgetType.MedStation:
                Part(root, PrimitiveType.Cube, new Vector3(0f, 0.45f, 0f), new Vector3(0.8f, 0.65f, 0.5f), Color.white);
                Part(root, PrimitiveType.Cube, new Vector3(0f, 1.1f, 0f), new Vector3(0.5f, 0.16f, 0.16f), new Color(0.1f, 0.85f, 0.3f));
                Part(root, PrimitiveType.Cube, new Vector3(0f, 1.1f, 0f), new Vector3(0.16f, 0.5f, 0.16f), new Color(0.1f, 0.85f, 0.3f));
                break;
            case GadgetType.Jammer:
            {
                Color purple = new Color(0.65f, 0.25f, 0.95f);
                Part(root, PrimitiveType.Cylinder, new Vector3(0f, 0.8f, 0f), new Vector3(0.14f, 0.75f, 0.14f), dark);
                Part(root, PrimitiveType.Sphere, new Vector3(0f, 1.65f, 0f), Vector3.one * 0.35f, purple);
                Part(root, PrimitiveType.Cube, new Vector3(0f, 1.3f, 0f), new Vector3(0.9f, 0.07f, 0.07f), team);

                // Everybody can see how far it reaches.
                LineRenderer range = ZoneVisuals.CreateRing(root.transform, "Jammer Range", 0.12f, purple);
                ZoneVisuals.SetRing(range, SocketPositions[index] + Vector3.up * 0.12f, JammerRange);
                break;
            }

            case GadgetType.CashMachine:
                Part(root, PrimitiveType.Cube, new Vector3(0f, 0.75f, 0f), new Vector3(0.75f, 1.3f, 0.55f), dark);
                Part(root, PrimitiveType.Cube, new Vector3(0f, 1.05f, 0.29f), new Vector3(0.5f, 0.32f, 0.04f), new Color(0.2f, 0.9f, 0.45f));
                Part(root, PrimitiveType.Cube, new Vector3(0f, 1.46f, 0f), new Vector3(0.8f, 0.14f, 0.6f), team);
                break;
            case GadgetType.JumpPad:
                Part(root, PrimitiveType.Cylinder, new Vector3(0f, 0.16f, 0f), new Vector3(1.8f, 0.06f, 1.8f), team);
                break;
        }

        return root;
    }

    /// <summary>A look without a collider: sockets never block movement.</summary>
    private void Part(GameObject root, PrimitiveType type, Vector3 position, Vector3 scale, Color color)
    {
        GameObject part = GameObject.CreatePrimitive(type);
        Collider partCollider = part.GetComponent<Collider>();
        partCollider.enabled = false;
        Destroy(partCollider);

        part.transform.SetParent(root.transform, false);
        part.transform.localPosition = position;
        part.transform.localScale = scale;
        part.GetComponent<Renderer>().material = SocketMaterial(color);
    }

    private void DestroySocketVisual(int index)
    {
        if (socketVisuals[index] == null)
            return;

        foreach (Renderer part in socketVisuals[index].GetComponentsInChildren<Renderer>())
            Destroy(part.sharedMaterial);

        Destroy(socketVisuals[index]);
        socketVisuals[index] = null;
    }

    private void DestroySockets()
    {
        for (int i = 0; i < socketVisuals.Length; i++)
            DestroySocketVisual(i);

        revealedUntil.Clear();
    }

    /// <summary>Labels, the build menu and the markers of revealed enemies.</summary>
    private void DrawSockets()
    {
        Camera view = Camera.main;
        if (view == null || sockets.Count == 0)
            return;

        if (socketStyle == null)
        {
            socketStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 14,
                fontStyle = FontStyle.Bold
            };
        }

        DrawRevealed(view);

        NetworkClient local = NetworkManager.LocalClient;
        if (local != null && local.PlayerObject != null
            && local.PlayerObject.TryGetComponent(out NetworkPlayerHealth own) && IsJammed(own))
        {
            Color previous = GUI.color;
            GUI.color = new Color(0.8f, 0.45f, 1f, 1f);
            GUI.Label(new Rect(0f, Screen.height - 185f, Screen.width, 24f), "JAMMED  -  NO ABILITIES", socketStyle);
            GUI.color = previous;
        }

        int buildable = BuildableSocket();

        for (int i = 0; i < sockets.Count && i < SocketPositions.Length; i++)
        {
            SocketState state = sockets[i];
            float distance = Vector3.Distance(view.transform.position, SocketPositions[i]);
            Vector3 screen = view.WorldToScreenPoint(SocketPositions[i] + Vector3.up * 2.7f);

            if (screen.z > 0f && distance < 30f)
            {
                string text = state.Gadget != (int)GadgetType.None
                    ? GadgetCatalog.Names[state.Gadget] + "  " + state.Health
                    : state.Owner >= 0 ? GetTeamName(state.Owner) + " SOCKET" : "SOCKET";

                if (state.Progress > 0f && state.Progress < 1f)
                    text += "  " + Mathf.RoundToInt(state.Progress * 100f) + "%";

                Color previous = GUI.color;
                GUI.color = state.Owner >= 0 ? GetTeamColor(state.Owner) : Color.white;
                GUI.Label(new Rect(screen.x - 120f, Screen.height - screen.y - 10f, 240f, 20f), text, socketStyle);
                GUI.color = previous;
            }

            if (i == buildable && GameMenus.Current == GameMenu.None)
                GUI.Label(new Rect(0f, Screen.height - 160f, Screen.width, 24f), "B: BUILD", socketStyle);
        }
    }

    /// <summary>The build menu (mouse). Needs every GUI event, not only repaint.</summary>
    private void DrawBuildMenu()
    {
        int index = GameMenus.Current == GameMenu.Build && !SettingsMenu.IsOpen ? BuildableSocket() : -1;
        if (index < 0)
            return;

        const float width = 560f;
        const float height = 320f;
        Rect panel = new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height);

        GUI.depth = -500;
        GUI.Box(panel, GUIContent.none);
        GUI.Box(panel, GUIContent.none); // drawn twice: the default box alone is hard to read
        GUI.Label(new Rect(panel.x, panel.y + 10f, width, 24f), "BUILD", socketStyle ?? GUI.skin.label);

        for (int gadget = 1; gadget < GadgetCatalog.Names.Length; gadget++)
        {
            int cell = gadget - 1;
            Rect button = new Rect(panel.x + 16f + (cell % 2) * 268f, panel.y + 44f + (cell / 2) * 56f, 260f, 50f);

            GUI.enabled = GadgetCatalog.IsUnlocked(NetworkManager.LocalClientId, (GadgetType)gadget);
            if (GUI.Button(button, GadgetCatalog.Names[gadget] + "\n" + GadgetCatalog.Descriptions[gadget]))
            {
                BuildGadgetRpc(index, gadget);
                GameMenus.Close();
            }
        }

        GUI.enabled = true;

        if (GUI.Button(new Rect(panel.x + width * 0.5f - 80f, panel.y + height - 44f, 160f, 30f), "CLOSE  [B]"))
            GameMenus.Close();
    }

    private void DrawRevealed(Camera view)
    {
        if (revealedUntil.Count == 0)
            return;

        foreach (NetworkPlayerHealth other in FindObjectsByType<NetworkPlayerHealth>(FindObjectsSortMode.None))
        {
            if (!revealedUntil.TryGetValue(other.OwnerClientId, out float until) || Time.time > until
                || other.Team == localTeam)
                continue;

            // Visible through walls: that is the point of the camera and the tripwire.
            Vector3 screen = view.WorldToScreenPoint(other.transform.position + Vector3.up * 0.4f);
            if (screen.z <= 0f)
                continue;

            Color previous = GUI.color;
            GUI.color = new Color(1f, 0.25f, 0.2f, 1f);
            GUI.Label(new Rect(screen.x - 60f, Screen.height - screen.y - 12f, 120f, 24f), "[ SPOTTED ]", socketStyle);
            GUI.color = previous;
        }
    }
}
