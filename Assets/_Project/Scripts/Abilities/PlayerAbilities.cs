using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// On the player prefab. The owner presses Q / E / C (abilities) or X (ultimate);
/// the server checks charges through the LoadoutManager and applies the effect.
/// All effect state (dash, speed and damage boosts) lives on the server only.
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public sealed class PlayerAbilities : NetworkBehaviour
{
    private float nextLocalUseTime;
    private float nextServerUseTime;

    // ---- server-side effect state
    private float dashSpeed;
    private float dashTimeLeft;
    private float speedBoostMultiplier = 1f;
    private float speedBoostUntil;
    private float damageBoostMultiplier = 1f;
    private float damageBoostUntil;

    public float SpeedMultiplier => Time.time < speedBoostUntil ? speedBoostMultiplier : 1f;
    public float DamageMultiplier => Time.time < damageBoostUntil ? damageBoostMultiplier : 1f;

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

    /// <summary>
    /// Server only. Extra velocity (dash) that the movement controller adds on top of
    /// normal movement for this frame.
    /// </summary>
    public Vector3 ServerConsumeExternalMotion(float deltaTime)
    {
        if (dashTimeLeft <= 0f)
            return Vector3.zero;

        dashTimeLeft -= deltaTime;

        Vector3 forward = transform.forward;
        forward.y = 0f;
        return forward.normalized * dashSpeed;
    }
}
