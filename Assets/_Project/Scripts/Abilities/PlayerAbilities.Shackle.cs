using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// SHACKLE's abilities, plus the two states they put on others: rooted and slowed. Movement is
/// owner-authoritative, so the server tells the victim's owner, which obeys.
/// </summary>
public sealed partial class PlayerAbilities
{
    private float rootedUntil;
    private float slowUntil;
    private float slowMultiplier = 1f;

    private Vector3 pendingTrapSpot;
    private Vector3 pendingGrapplePoint;
    private Vector3 pendingGrappleDestination;
    private NetworkPlayerHealth pendingExecutionTarget;

    /// <summary>Server and owner: no walking, jumping or dashing right now.</summary>
    public bool IsRooted => Time.time < rootedUntil;

    private float SlowFactor => Time.time < slowUntil ? slowMultiplier : 1f;

    // ---------------------------------------------------------- root and slow

    public void ServerRoot(float seconds)
    {
        if (!IsServer)
            return;

        rootedUntil = Mathf.Max(rootedUntil, Time.time + seconds);
        RootRpc(seconds);
    }

    [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
    private void RootRpc(float seconds)
    {
        rootedUntil = Mathf.Max(rootedUntil, Time.time + seconds);
        dashTimeLeft = 0f;
    }

    public void ServerSlow(float multiplier, float seconds)
    {
        if (IsServer)
            SlowRpc(multiplier, seconds);
    }

    [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
    private void SlowRpc(float multiplier, float seconds)
    {
        slowMultiplier = multiplier;
        slowUntil = Time.time + seconds;
    }

    // ----------------------------------------------------------------- aiming

    /// <summary>First map surface along the aim; players do not count.</summary>
    private bool RaycastMap(Vector3 origin, Vector3 direction, float range, out RaycastHit nearest)
    {
        nearest = default;
        float best = float.MaxValue;

        foreach (RaycastHit hit in Physics.RaycastAll(
            origin, direction, range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.distance < best && hit.collider.GetComponentInParent<NetworkObject>() == null)
            {
                best = hit.distance;
                nearest = hit;
            }
        }

        return best < float.MaxValue;
    }

    public bool ServerFindTrapSpot(float range)
    {
        if (!IsServer)
            return false;

        GetAim(out Vector3 origin, out Vector3 direction);
        if (!RaycastMap(origin, direction, range, out RaycastHit hit))
            return false;

        // Aimed at a wall: the trap falls to the floor in front of it.
        Vector3 from = hit.point + hit.normal * 0.5f + Vector3.up * 0.2f;
        if (!RaycastMap(from, Vector3.down, 20f, out RaycastHit floor))
            return false;

        pendingTrapSpot = floor.point;
        return true;
    }

    public void ServerPlaceThorns()
    {
        NetworkPlayerHealth self = Health;
        if (!IsServer || self == null)
            return;

        ThornTraps.Add(pendingTrapSpot, self.Team, OwnerClientId);
        ThornsRpc(pendingTrapSpot, ThornTraps.Radius, ThornTraps.Seconds);
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Reliable)]
    private void ThornsRpc(Vector3 position, float radius, float seconds)
    {
        if (!Application.isBatchMode)
            ChainVisuals.Thorns(position, radius, seconds);
    }

    public bool ServerFindAimedEnemy(float range, float cone)
    {
        // Same rules as Dead Man's Hand: nearest to the crosshair and in line of sight.
        return ServerFindDeadMansTarget(range, cone);
    }

    public void ServerShackle(int damage, float rootSeconds)
    {
        NetworkPlayerHealth target = pendingDeadManTarget;
        pendingDeadManTarget = null;
        if (!IsServer || target == null || !target.IsSpawned)
            return;

        ChainRpc(transform.position + Vector3.up * 0.4f, target.transform.position, 0.6f);

        PlayerAbilities victim = target.GetComponent<PlayerAbilities>();
        if (!ServerChainDamage(target, damage) && victim != null)
            victim.ServerRoot(rootSeconds);
    }

    public bool ServerFindExecutionTarget(float range, float cone)
    {
        pendingExecutionTarget = null;
        if (!IsServer || IsRooted || !ServerFindDeadMansTarget(range, cone))
            return false;

        NetworkPlayerHealth target = pendingDeadManTarget;
        pendingDeadManTarget = null;

        PlayerAbilities victim = target.GetComponent<PlayerAbilities>();
        bool weak = target.CurrentHealth * 2 <= target.MaxHealth;
        if (!weak && (victim == null || !victim.IsRooted))
            return false; // the ultimate is kept

        pendingExecutionTarget = target;
        return true;
    }

    public void ServerExecute()
    {
        NetworkPlayerHealth target = pendingExecutionTarget;
        pendingExecutionTarget = null;
        if (!IsServer || target == null || !target.IsSpawned)
            return;

        Vector3 victimPosition = target.transform.position;
        Vector3 toward = (victimPosition - transform.position).normalized;

        ChainRpc(transform.position + Vector3.up * 0.4f, victimPosition, 0.5f);
        ShadowPullRpc(victimPosition - toward * 1.2f, 0.2f);
        ServerChainDamage(target, 9999);
    }

    public bool ServerFindGrapplePoint(float range)
    {
        if (!IsServer || IsRooted)
            return false;

        GetAim(out Vector3 origin, out Vector3 direction);
        if (!RaycastMap(origin, direction, range, out RaycastHit hit))
            return false;

        // Onto a surface: stand on it. Into a wall: stop just in front of it.
        Vector3 destination = hit.normal.y > 0.5f
            ? hit.point + Vector3.up * 1.1f
            : hit.point + hit.normal * 0.7f;

        // Not onto the outer walls of the big map.
        if (destination.y > 6.5f || Vector3.Distance(transform.position, destination) < 2f)
            return false;

        pendingGrapplePoint = hit.point;
        pendingGrappleDestination = destination;
        return true;
    }

    public void ServerGrapple()
    {
        if (!IsServer)
            return;

        float seconds = Mathf.Max(0.15f, Vector3.Distance(transform.position, pendingGrappleDestination) / 32f);
        ShadowPullRpc(pendingGrappleDestination, seconds); // the same owner-side pull
        ChainRpc(transform.position + Vector3.up * 0.4f, pendingGrapplePoint, seconds);
    }

    // ------------------------------------------------------------------ helpers

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Reliable)]
    private void ChainRpc(Vector3 from, Vector3 to, float seconds)
    {
        if (!Application.isBatchMode)
            ChainVisuals.Chain(transform, from, to, seconds);
    }

    /// <summary>Server only. True if the target died.</summary>
    private bool ServerChainDamage(NetworkPlayerHealth target, int damage)
    {
        ulong victim = target.OwnerClientId;
        Vector3 position = target.transform.position;

        if (!target.TryApplyDamage(damage, out bool killed, OwnerClientId))
            return false;

        AbilityHitRpc(killed);

        if (killed && LoadoutManager.Instance != null)
            LoadoutManager.Instance.ServerRegisterKill(OwnerClientId, victim, position);

        return killed;
    }
}

/// <summary>Server only: the thorn patches on the map. They stay when their owner dies.</summary>
public static class ThornTraps
{
    public const float Radius = 3.5f;
    public const float Seconds = 12f;

    private const float TickSeconds = 0.5f;
    private const int DamagePerTick = 6;
    private const float SlowTo = 0.55f;

    private struct Trap
    {
        public Vector3 Position;
        public int Team;
        public ulong Owner;
        public float ExpiresAt;
    }

    private static readonly List<Trap> traps = new List<Trap>();
    private static float nextTick;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void Clear()
    {
        traps.Clear();
        nextTick = 0f;
    }

    public static void Add(Vector3 position, int team, ulong owner)
    {
        traps.Add(new Trap { Position = position, Team = team, Owner = owner, ExpiresAt = Time.time + Seconds });
    }

    public static void ServerTick()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (traps.Count == 0 || manager == null || !manager.IsServer || Time.time < nextTick)
            return;

        nextTick = Time.time + TickSeconds;
        traps.RemoveAll(trap => Time.time >= trap.ExpiresAt);

        if (!MatchManager.CombatAllowed)
            return;

        // A snapshot: damage can kill.
        List<NetworkPlayerHealth> players = new List<NetworkPlayerHealth>();
        foreach (NetworkClient client in manager.ConnectedClientsList)
        {
            if (client.PlayerObject != null && client.PlayerObject.IsSpawned
                && client.PlayerObject.TryGetComponent(out NetworkPlayerHealth health))
                players.Add(health);
        }

        TrainingDummy.AddTo(players);

        foreach (NetworkPlayerHealth player in players)
        {
            foreach (Trap trap in traps)
            {
                if (player == null || !player.IsSpawned || player.CurrentHealth <= 0 || player.Team == trap.Team)
                    continue;

                Vector3 delta = player.transform.position - trap.Position;
                if (delta.y > 2.2f || delta.y < -0.5f || delta.x * delta.x + delta.z * delta.z > Radius * Radius)
                    continue;

                if (player.TryGetComponent(out PlayerAbilities abilities))
                    abilities.ServerSlow(SlowTo, TickSeconds + 0.2f);

                ulong victim = player.OwnerClientId;
                Vector3 position = player.transform.position;
                if (player.TryApplyDamage(DamagePerTick, out bool killed, trap.Owner) && killed && LoadoutManager.Instance != null)
                {
                    if (manager.ConnectedClients.ContainsKey(trap.Owner))
                        LoadoutManager.Instance.ServerRegisterKill(trap.Owner, victim, position);
                    else
                        LoadoutManager.Instance.ServerRegisterDeath(victim);
                }

                break; // overlapping traps do not stack
            }
        }
    }
}
