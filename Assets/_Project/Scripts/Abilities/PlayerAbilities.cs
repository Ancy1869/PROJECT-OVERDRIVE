using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// On the player prefab. The owner presses Q / E / C (abilities) or X (ultimate);
/// the server checks charges through the LoadoutManager and applies the effect.
/// Movement effects (dash, speed boost) are executed by the OWNING client, because movement is
/// owner-authoritative: the server only decides THAT it happens and tells the owner.
/// The damage boost stays on the server (damage is calculated there).
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public sealed class PlayerAbilities : NetworkBehaviour
{
    private float nextLocalUseTime;
    private float nextServerUseTime;

    // ---- owner-side movement effect state
    private float dashSpeed;
    private float dashTimeLeft;
    private float speedBoostMultiplier = 1f;
    private float speedBoostUntil;

    // ---- server-side effect state
    private float damageBoostMultiplier = 1f;
    private float damageBoostUntil;
    private float damageTakenMultiplier = 1f;
    private float damageTakenUntil;

    // ---- owner-side sonar markers
    private ulong[] sonarTargets = new ulong[0];
    private float sonarUntil;

    /// <summary>Owner side: current speed boost (1 = none).</summary>
    public float SpeedMultiplier => Time.time < speedBoostUntil ? speedBoostMultiplier : 1f;
    public float DamageMultiplier => Time.time < damageBoostUntil ? damageBoostMultiplier : 1f;

    /// <summary>Server side: factor applied to damage this player receives (1 = normal).</summary>
    public float DamageTakenMultiplier => Time.time < damageTakenUntil ? damageTakenMultiplier : 1f;

    public override void OnNetworkSpawn()
    {
        // Make sure the owner's HUD has the current loadout after every (re)spawn.
        if (IsServer && LoadoutManager.Instance != null)
            LoadoutManager.Instance.ServerSync(OwnerClientId);
    }

    // ---------------------------------------------------------------- input

    private void Update()
    {
        if (!IsSpawned || !IsOwner || Keyboard.current == null)
            return;

        // Only while playing (cursor locked), not while a menu / the editor has the mouse.
        if (Cursor.lockState != CursorLockMode.Locked)
            return;

        if (Keyboard.current.qKey.wasPressedThisFrame) RequestUse(0);
        if (Keyboard.current.eKey.wasPressedThisFrame) RequestUse(1);
        if (Keyboard.current.cKey.wasPressedThisFrame) RequestUse(2);
        if (Keyboard.current.xKey.wasPressedThisFrame) RequestUse(HeroKit.UltimateSlot);
    }

    private void RequestUse(int slot)
    {
        if (Time.time < nextLocalUseTime)
            return;

        nextLocalUseTime = Time.time + 0.25f;
        UseAbilityRpc(slot);
    }

    [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable)]
    private void UseAbilityRpc(int slot)
    {
        if (!IsServer || !IsSpawned)
            return;

        if (slot < 0 || slot > HeroKit.UltimateSlot)
            return;

        // No abilities during countdown / round end.
        if (!MatchManager.CombatAllowed)
            return;

        NetworkPlayerHealth health = GetComponent<NetworkPlayerHealth>();
        if (health == null || health.CurrentHealth <= 0)
            return;

        LoadoutManager loadout = LoadoutManager.Instance;
        if (loadout == null)
            return;

        if (Time.time < nextServerUseTime)
            return;

        nextServerUseTime = Time.time + 0.2f;

        // Spends the charge (or the full ultimate) only if the player really has it.
        if (!loadout.ServerTryConsume(OwnerClientId, slot))
            return;

        // The ability in this slot depends on the hero the player spawned as.
        HeroCatalog.GetAbility(health.HeroId, slot).ServerActivate(this);
    }

    // ------------------------------------------------ effect API (server only)

    public void ServerDash(float speed, float duration)
    {
        if (!IsServer)
            return;

        DashRpc(speed, duration);
    }

    [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
    private void DashRpc(float speed, float duration)
    {
        dashSpeed = speed;
        dashTimeLeft = duration;
    }

    public void ServerHeal(int amount)
    {
        if (!IsServer)
            return;

        NetworkPlayerHealth health = GetComponent<NetworkPlayerHealth>();
        if (health != null)
            health.ServerHeal(amount);
    }

    public void ServerAddSpeedBoost(float multiplier, float seconds)
    {
        if (!IsServer)
            return;

        SpeedBoostRpc(multiplier, seconds);
    }

    [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
    private void SpeedBoostRpc(float multiplier, float seconds)
    {
        // A running stronger boost is not weakened by a new weaker one.
        if (Time.time >= speedBoostUntil || multiplier >= speedBoostMultiplier)
            speedBoostMultiplier = multiplier;

        speedBoostUntil = Mathf.Max(speedBoostUntil, Time.time + seconds);
    }

    public void ServerAddDamageBoost(float multiplier, float seconds)
    {
        if (!IsServer)
            return;

        if (Time.time >= damageBoostUntil || multiplier >= damageBoostMultiplier)
            damageBoostMultiplier = multiplier;

        damageBoostUntil = Mathf.Max(damageBoostUntil, Time.time + seconds);
    }

    public void ServerLeap(float forwardSpeed, float upSpeed)
    {
        if (!IsServer)
            return;

        LeapRpc(forwardSpeed, upSpeed);
    }

    [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
    private void LeapRpc(float forwardSpeed, float upSpeed)
    {
        NetworkFirstPersonController controller = GetComponent<NetworkFirstPersonController>();
        if (controller != null)
            controller.AddImpulse(transform.forward * forwardSpeed, upSpeed);
    }

    /// <summary>Takes <paramref name="multiplier"/> x damage (0.5 = half) for a number of seconds.</summary>
    public void ServerFortify(float multiplier, float seconds)
    {
        if (!IsServer)
            return;

        // A running stronger protection is not weakened by a new weaker one.
        if (Time.time >= damageTakenUntil || multiplier <= damageTakenMultiplier)
            damageTakenMultiplier = multiplier;

        damageTakenUntil = Mathf.Max(damageTakenUntil, Time.time + seconds);
    }

    /// <summary>Shockwave around the user: damages every enemy within the radius (less at the edge).</summary>
    public void ServerQuake(float radius, int damage)
    {
        if (!IsServer)
            return;

        NetworkPlayerHealth self = GetComponent<NetworkPlayerHealth>();
        if (self == null)
            return;

        Vector3 center = transform.position;
        ShockwaveFxRpc(center, radius, new Color(1f, 0.55f, 0.15f));

        bool anyHit = false;
        bool anyKill = false;

        foreach (NetworkPlayerHealth target in ServerCollectPlayers())
        {
            if (target == self || target.Team == self.Team)
                continue;

            float distance = Vector3.Distance(center, target.transform.position);
            if (distance > radius)
                continue;

            float falloff = Mathf.Lerp(1f, 0.5f, distance / radius);
            int amount = Mathf.Max(1, Mathf.RoundToInt(damage * falloff * DamageMultiplier));

            // After a lethal hit the target object is despawned, so read what we need first.
            ulong victimClientId = target.OwnerClientId;

            if (!target.TryApplyDamage(amount, out bool killed))
                continue;

            anyHit = true;

            if (killed)
            {
                anyKill = true;
                if (LoadoutManager.Instance != null)
                    LoadoutManager.Instance.ServerRegisterKill(OwnerClientId, victimClientId);
            }
        }

        if (anyHit)
            AbilityHitRpc(anyKill);
    }

    /// <summary>Heals the user and every living teammate within the radius.</summary>
    public void ServerPulseHeal(float radius, int amount)
    {
        if (!IsServer)
            return;

        NetworkPlayerHealth self = GetComponent<NetworkPlayerHealth>();
        if (self == null)
            return;

        Vector3 center = transform.position;
        ShockwaveFxRpc(center, radius, new Color(0.4f, 1f, 0.55f));

        foreach (NetworkPlayerHealth ally in ServerCollectPlayers())
        {
            if (ally.Team != self.Team)
                continue;

            if (Vector3.Distance(center, ally.transform.position) <= radius)
                ally.ServerHeal(amount);
        }
    }

    /// <summary>Speed boost for the user and every living teammate within the radius.</summary>
    public void ServerHasteAllies(float radius, float multiplier, float seconds)
    {
        if (!IsServer)
            return;

        NetworkPlayerHealth self = GetComponent<NetworkPlayerHealth>();
        if (self == null)
            return;

        Vector3 center = transform.position;
        ShockwaveFxRpc(center, radius, new Color(0.3f, 0.9f, 1f));

        foreach (NetworkPlayerHealth ally in ServerCollectPlayers())
        {
            if (ally.Team != self.Team)
                continue;

            if (Vector3.Distance(center, ally.transform.position) > radius)
                continue;

            PlayerAbilities allyAbilities = ally.GetComponent<PlayerAbilities>();
            if (allyAbilities != null)
                allyAbilities.ServerAddSpeedBoost(multiplier, seconds);
        }
    }

    /// <summary>Fully heals every living teammate and boosts their damage for a while.</summary>
    public void ServerSanctuary(float damageMultiplier, float seconds)
    {
        if (!IsServer)
            return;

        NetworkPlayerHealth self = GetComponent<NetworkPlayerHealth>();
        if (self == null)
            return;

        foreach (NetworkPlayerHealth ally in ServerCollectPlayers())
        {
            if (ally.Team != self.Team)
                continue;

            ally.ServerHeal(ally.MaxHealth);

            PlayerAbilities allyAbilities = ally.GetComponent<PlayerAbilities>();
            if (allyAbilities == null)
                continue;

            allyAbilities.ServerAddDamageBoost(damageMultiplier, seconds);
            allyAbilities.ShockwaveFxRpc(ally.transform.position, 3f, new Color(1f, 0.9f, 0.4f));
        }
    }

    /// <summary>
    /// Marks enemies for the user: within <paramref name="radius"/> (0 = everybody) for a number
    /// of seconds. Only the user is told about the targets.
    /// </summary>
    public void ServerSonar(float radius, float seconds)
    {
        if (!IsServer)
            return;

        NetworkPlayerHealth self = GetComponent<NetworkPlayerHealth>();
        if (self == null)
            return;

        List<ulong> ids = new List<ulong>();
        foreach (NetworkPlayerHealth enemy in ServerCollectPlayers())
        {
            if (enemy.Team == self.Team)
                continue;

            if (radius > 0f && Vector3.Distance(transform.position, enemy.transform.position) > radius)
                continue;

            ids.Add(enemy.NetworkObjectId);
        }

        SonarRpc(ids.ToArray(), seconds);

        if (radius > 0f)
            ShockwaveFxRpc(transform.position, radius, new Color(0.75f, 0.5f, 1f));
    }

    /// <summary>All living players (copied, so a lethal hit while iterating is safe).</summary>
    private List<NetworkPlayerHealth> ServerCollectPlayers()
    {
        List<NetworkPlayerHealth> result = new List<NetworkPlayerHealth>();

        foreach (NetworkClient client in NetworkManager.ConnectedClientsList)
        {
            NetworkObject playerObject = client.PlayerObject;
            if (playerObject == null || !playerObject.IsSpawned)
                continue;

            NetworkPlayerHealth health = playerObject.GetComponent<NetworkPlayerHealth>();
            if (health != null && health.CurrentHealth > 0)
                result.Add(health);
        }

        return result;
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Unreliable)]
    private void ShockwaveFxRpc(Vector3 center, float radius, Color color)
    {
        ShockwaveFx.Spawn(center, radius, color);
    }

    /// <summary>Hit / kill marker for the player whose ability damaged somebody.</summary>
    [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
    private void AbilityHitRpc(bool targetEliminated)
    {
        if (targetEliminated)
            CombatFeedback.PlayKillConfirm();
        else
            CombatFeedback.PlayHitConfirm();
    }

    [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
    private void SonarRpc(ulong[] targetObjectIds, float seconds)
    {
        sonarTargets = targetObjectIds ?? new ulong[0];
        sonarUntil = Time.time + seconds;
    }

    // ------------------------------------------------------------ sonar markers

    private void OnGUI()
    {
        if (!IsOwner || !IsSpawned || Time.time >= sonarUntil || sonarTargets.Length == 0)
            return;

        Camera view = Camera.main;
        if (view == null || NetworkManager == null || NetworkManager.SpawnManager == null)
            return;

        Color previous = GUI.color;

        foreach (ulong id in sonarTargets)
        {
            if (!NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(id, out NetworkObject target) || target == null)
                continue;

            // Marker follows the target live for as long as the sonar lasts.
            Vector3 world = target.transform.position;
            Vector3 head = view.WorldToScreenPoint(world + Vector3.up * 1.1f);
            Vector3 feet = view.WorldToScreenPoint(world - Vector3.up * 1.0f);
            if (head.z <= 0f || feet.z <= 0f)
                continue;

            float height = Mathf.Abs(head.y - feet.y);
            float width = height * 0.5f;
            float centerX = head.x;
            float top = Screen.height - head.y;

            GUI.color = new Color(1f, 0.2f, 0.2f, 0.35f);
            GUI.Box(new Rect(centerX - width * 0.5f, top, width, height), GUIContent.none);

            GUI.color = new Color(1f, 0.35f, 0.35f, 1f);
            float distance = Vector3.Distance(view.transform.position, world);
            GUI.Label(new Rect(centerX - 40f, top - 20f, 80f, 20f), Mathf.RoundToInt(distance) + " m");
        }

        GUI.color = previous;
    }

    /// <summary>
    /// Owner only. Extra velocity (dash) that the movement controller adds on top of
    /// normal movement for this frame. The dash goes where the player looks (flat).
    /// </summary>
    public Vector3 ConsumeDashMotion(float deltaTime, Vector3 lookDirection)
    {
        if (dashTimeLeft <= 0f)
            return Vector3.zero;

        dashTimeLeft -= deltaTime;

        lookDirection.y = 0f;
        return lookDirection.sqrMagnitude < 0.0001f ? Vector3.zero : lookDirection.normalized * dashSpeed;
    }
}
