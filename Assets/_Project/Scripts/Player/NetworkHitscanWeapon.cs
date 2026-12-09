using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Simple server-authoritative prototype weapon.
/// Left click fires a ray from the owning player's first-person camera.
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public sealed class NetworkHitscanWeapon : NetworkBehaviour
{
    [Header("Weapon")]
    [SerializeField, Min(1)] private int damage = 25;
    [SerializeField, Min(0.01f)] private float shotsPerSecond = 4f;
    [SerializeField, Min(1f)] private float range = 100f;
    [SerializeField, Min(0.1f)] private float eyeHeight = 0.7f;

    private float nextServerShotTime;

    private void Update()
    {
        if (!IsSpawned || !IsOwner || Mouse.current == null)
            return;

        if (Cursor.lockState != CursorLockMode.Locked)
            return;

        if (!Mouse.current.leftButton.wasPressedThisFrame)
            return;

        Camera playerCamera = Camera.main;
        if (playerCamera == null)
            return;

        FireRpc(playerCamera.transform.position, playerCamera.transform.forward);
    }

    [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable)]
    private void FireRpc(Vector3 shotOrigin, Vector3 shotDirection)
    {
        if (!IsServer || !IsSpawned)
            return;

        if (!IsFinite(shotOrigin) || !IsFinite(shotDirection) || shotDirection.sqrMagnitude < 0.9f)
            return;

        // Countdown / round end: no shooting.
        if (!MatchManager.CombatAllowed)
            return;

        // Prevent clients from firing from arbitrary positions.
        Vector3 expectedOrigin = transform.position + Vector3.up * eyeHeight;
        if (Vector3.Distance(shotOrigin, expectedOrigin) > 1.5f)
            return;

        float shotInterval = 1f / Mathf.Max(0.01f, shotsPerSecond);
        if (Time.time < nextServerShotTime)
            return;

        nextServerShotTime = Time.time + shotInterval;
        shotDirection.Normalize();

        RaycastHit[] hits = Physics.RaycastAll(
            expectedOrigin,
            shotDirection,
            range,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        float nearestDistance = float.MaxValue;
        RaycastHit nearestHit = default;
        bool foundHit = false;

        for (int i = 0; i < hits.Length; i++)
        {
            NetworkObject hitNetworkObject = hits[i].collider.GetComponentInParent<NetworkObject>();

            // Ignore every collider belonging to the shooter.
            if (hitNetworkObject != null && hitNetworkObject == NetworkObject)
                continue;

            if (hits[i].distance < nearestDistance)
            {
                nearestDistance = hits[i].distance;
                nearestHit = hits[i];
                foundHit = true;
            }
        }

        if (!foundHit)
            return;

        NetworkPlayerHealth targetHealth =
            nearestHit.collider.GetComponentInParent<NetworkPlayerHealth>();

        NetworkPlayerHealth shooterHealth = GetComponent<NetworkPlayerHealth>();
        if (targetHealth == null || targetHealth == shooterHealth)
            return;

        // No friendly fire.
        if (shooterHealth != null && shooterHealth.Team >= 0 && shooterHealth.Team == targetHealth.Team)
            return;

        // Damage buffs: team buff from held capture zones x personal ability buff (1 = none).
        float damageMultiplier = shooterHealth != null ? CaptureZone.GetDamageMultiplier(shooterHealth.Team) : 1f;
        PlayerAbilities shooterAbilities = GetComponent<PlayerAbilities>();
        if (shooterAbilities != null)
            damageMultiplier *= shooterAbilities.DamageMultiplier;

        int finalDamage = Mathf.Max(1, Mathf.RoundToInt(damage * damageMultiplier));

        // After a lethal hit the target object is despawned, so read what we need first.
        ulong victimClientId = targetHealth.OwnerClientId;

        if (!targetHealth.TryApplyDamage(finalDamage, out bool targetEliminated))
            return;

        if (targetEliminated && LoadoutManager.Instance != null)
            LoadoutManager.Instance.ServerRegisterKill(OwnerClientId, victimClientId);

        ConfirmHitRpc(targetEliminated);
    }

    /// <summary>
    /// Sent by the server to the shooter only, after the server confirmed the hit.
    /// </summary>
    [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
    private void ConfirmHitRpc(bool targetEliminated)
    {
        if (targetEliminated)
            CombatFeedback.PlayKillConfirm();
        else
            CombatFeedback.PlayHitConfirm();
    }

    private static bool IsFinite(Vector3 value)
    {
        return float.IsFinite(value.x)
            && float.IsFinite(value.y)
            && float.IsFinite(value.z);
    }

    private void OnGUI()
    {
        if (!IsOwner || !IsSpawned || Cursor.lockState != CursorLockMode.Locked)
            return;

        const float centerX = 0f;
        const float centerY = 0f;
        GUI.Label(
            new Rect(Screen.width * 0.5f - 8f + centerX, Screen.height * 0.5f - 12f + centerY, 20f, 24f),
            "+");
    }
}
