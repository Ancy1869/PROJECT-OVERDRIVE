using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Server-authoritative hitscan weapon with magazine, reserve ammo and reload.
///
///  - Left click fires a ray from the owning player's first-person camera (R reloads).
///  - Ammo lives on the server (NetworkVariables). The shooter predicts its own magazine so the
///    weapon reacts instantly, and the server value corrects it.
///  - The hero decides the weapon values (see HeroCatalog). Legacy scenes without a hero keep the
///    values from the Inspector.
///  - Weapons with several pellets (shotgun) fire all pellets as one shot; damage per target is
///    summed up and applied once.
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public sealed class NetworkHitscanWeapon : NetworkBehaviour
{
    [Header("Weapon (used when no hero is applied)")]
    [SerializeField, Min(1)] private int damage = 25;
    [SerializeField, Min(0.01f)] private float shotsPerSecond = 4f;
    [SerializeField, Min(1f)] private float range = 100f;
    [SerializeField, Min(0.1f)] private float eyeHeight = 0.7f;
    [SerializeField, Min(1)] private int magazineSize = 12;
    [SerializeField, Min(0)] private int reserveAmmo = 36;
    [SerializeField, Min(0.1f)] private float reloadSeconds = 1.8f;

    private struct ActiveWeapon
    {
        public int Damage;
        public float Rate;
        public float Range;
        public bool Automatic;
        public WeaponSound Sound;
        public int Magazine;
        public int Reserve;
        public float ReloadSeconds;
        public int Pellets;
        public float SpreadDegrees;
    }

    // ---- server owned ammo state (readable by everybody, only the server writes)
    private readonly NetworkVariable<int> magazine = new NetworkVariable<int>(0);
    private readonly NetworkVariable<int> reserve = new NetworkVariable<int>(0);
    private readonly NetworkVariable<bool> reloading = new NetworkVariable<bool>(false);

    private float nextServerShotTime;
    private bool serverAmmoReady;
    private float serverReloadEndsAt;

    // ---- owner side prediction
    private float nextLocalShotTime;
    private int predictedMagazine;
    private float lastLocalShotTime = -10f;
    private float localReloadStart = -10f;
    private float localReloadUntil = -10f;
    private float nextDryClickTime;

    private GUIStyle ammoStyle;
    private GUIStyle ammoSmallStyle;

    public int Magazine => IsOwner ? predictedMagazine : magazine.Value;
    public int Reserve => reserve.Value;

    private ActiveWeapon GetWeapon()
    {
        ActiveWeapon weapon = new ActiveWeapon
        {
            Damage = damage,
            Rate = shotsPerSecond,
            Range = range,
            Automatic = false,
            Sound = WeaponSound.Rifle,
            Magazine = magazineSize,
            Reserve = reserveAmmo,
            ReloadSeconds = reloadSeconds,
            Pellets = 1,
            SpreadDegrees = 0f
        };

        NetworkPlayerHealth health = GetComponent<NetworkPlayerHealth>();
        if (health == null || !health.HeroApplied)
            return weapon;

        WeaponStats stats = HeroCatalog.Get(health.HeroId).Weapon;
        weapon.Damage = stats.Damage;
        weapon.Rate = stats.ShotsPerSecond;
        weapon.Range = stats.Range;
        weapon.Automatic = stats.Automatic;
        weapon.Sound = stats.Sound;
        weapon.Magazine = stats.MagazineSize;
        weapon.Reserve = stats.ReserveAmmo;
        weapon.ReloadSeconds = stats.ReloadSeconds;
        weapon.Pellets = stats.Pellets;
        weapon.SpreadDegrees = stats.SpreadDegrees;
        return weapon;
    }

    // ------------------------------------------------------------------ lifecycle

    public override void OnNetworkSpawn()
    {
        predictedMagazine = magazine.Value;
        magazine.OnValueChanged += OnMagazineChanged;
        reloading.OnValueChanged += OnReloadingChanged;
    }

    public override void OnNetworkDespawn()
    {
        magazine.OnValueChanged -= OnMagazineChanged;
        reloading.OnValueChanged -= OnReloadingChanged;
    }

    private void OnMagazineChanged(int previousValue, int newValue)
    {
        // Do not let an older server value overwrite shots that are still on their way.
        if (IsOwner && (Time.time - lastLocalShotTime > 0.4f || newValue > predictedMagazine))
            predictedMagazine = newValue;
    }

    private void OnReloadingChanged(bool previousValue, bool newValue)
    {
        if (!IsOwner)
            return;

        if (newValue)
        {
            // Reload started by the server (magazine ran empty): show it too.
            if (Time.time >= localReloadUntil)
            {
                ActiveWeapon weapon = GetWeapon();
                localReloadStart = Time.time;
                localReloadUntil = Time.time + weapon.ReloadSeconds + 0.1f;
                WeaponAudio.PlayReload();
            }
        }
        else
        {
            localReloadUntil = -10f;
            predictedMagazine = magazine.Value;
        }
    }

    private bool IsReloadingLocal => reloading.Value || Time.time < localReloadUntil;

    private void Update()
    {
        if (!IsSpawned)
            return;

        if (IsServer)
            ServerUpdateAmmo();

        if (IsOwner)
            OwnerInput();
    }

    // ------------------------------------------------------------------ server ammo

    private void ServerUpdateAmmo()
    {
        if (!serverAmmoReady)
        {
            // The hero is applied right after the player spawned: wait until the weapon is known.
            NetworkPlayerHealth health = GetComponent<NetworkPlayerHealth>();
            bool weaponKnown = (health != null && health.HeroApplied) || MatchManager.Instance == null;
            if (!weaponKnown)
                return;

            ActiveWeapon weapon = GetWeapon();
            magazine.Value = weapon.Magazine;
            reserve.Value = weapon.Reserve;
            reloading.Value = false;
            serverAmmoReady = true;
            return;
        }

        if (reloading.Value && Time.time >= serverReloadEndsAt)
        {
            ActiveWeapon weapon = GetWeapon();
            int needed = weapon.Magazine - magazine.Value;
            int taken = Mathf.Min(needed, reserve.Value);
            magazine.Value += taken;
            reserve.Value -= taken;
            reloading.Value = false;
        }
    }

    private void ServerStartReload()
    {
        if (!serverAmmoReady || reloading.Value)
            return;

        ActiveWeapon weapon = GetWeapon();
        if (magazine.Value >= weapon.Magazine || reserve.Value <= 0)
            return;

        reloading.Value = true;
        serverReloadEndsAt = Time.time + weapon.ReloadSeconds;
    }

    [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable)]
    private void ReloadRpc()
    {
        if (!IsServer || !IsSpawned)
            return;

        ServerStartReload();
    }

    // ----------------------------------------------------------------- owner input

    private void OwnerInput()
    {
        if (Mouse.current == null || Keyboard.current == null)
            return;

        if (Cursor.lockState != CursorLockMode.Locked)
            return;

        // No shooting (and no gunshot sound) during the countdown / after the round.
        if (!MatchManager.CombatAllowed)
            return;

        ActiveWeapon weapon = GetWeapon();

        if (Keyboard.current.rKey.wasPressedThisFrame)
            RequestReload(weapon);

        // Automatic weapons fire while the button is held, others once per click.
        bool wantsToFire = weapon.Automatic
            ? Mouse.current.leftButton.isPressed
            : Mouse.current.leftButton.wasPressedThisFrame;

        if (!wantsToFire || Time.time < nextLocalShotTime)
            return;

        if (IsReloadingLocal)
            return;

        if (predictedMagazine <= 0)
        {
            // Empty: click and reload.
            if (Time.time >= nextDryClickTime)
            {
                nextDryClickTime = Time.time + 0.3f;
                WeaponAudio.PlayDryFire();
            }

            RequestReload(weapon);
            return;
        }

        Camera playerCamera = Camera.main;
        if (playerCamera == null)
            return;

        nextLocalShotTime = Time.time + 1f / Mathf.Max(0.01f, weapon.Rate);
        lastLocalShotTime = Time.time;
        predictedMagazine--;

        // The shooter hears the shot immediately, without waiting for the server.
        WeaponAudio.PlayLocal(weapon.Sound);

        FireRpc(playerCamera.transform.position, playerCamera.transform.forward);

        // Last bullet gone: the server starts the reload as well, show it right away.
        if (predictedMagazine <= 0)
            RequestReload(weapon);
    }

    private void RequestReload(ActiveWeapon weapon)
    {
        if (IsReloadingLocal || predictedMagazine >= weapon.Magazine || reserve.Value <= 0)
            return;

        localReloadStart = Time.time;
        localReloadUntil = Time.time + weapon.ReloadSeconds + 0.1f;
        WeaponAudio.PlayReload();
        ReloadRpc();
    }

    // ------------------------------------------------------------------ shooting

    /// <summary>
    /// Server -> everybody except the shooter: positional gunshot sound.
    /// Purely cosmetic, so it may be dropped under load.
    /// </summary>
    [Rpc(SendTo.NotOwner, Delivery = RpcDelivery.Unreliable)]
    private void ShotFiredRpc(Vector3 position, WeaponSound sound)
    {
        WeaponAudio.PlayAt(position, sound);
    }

    [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable)]
    private void FireRpc(Vector3 shotOrigin, Vector3 shotDirection)
    {
        if (!IsServer || !IsSpawned || !serverAmmoReady)
            return;

        if (!IsFinite(shotOrigin) || !IsFinite(shotDirection) || shotDirection.sqrMagnitude < 0.9f)
            return;

        // Countdown / round end: no shooting.
        if (!MatchManager.CombatAllowed)
            return;

        // Movement is owner-authoritative, so the server sees the shooter a little in the past.
        // The shot starts at the position the shooter reported, as long as it is close enough to
        // where the server knows the player (generous because of latency and dashes).
        Vector3 serverOrigin = transform.position + Vector3.up * eyeHeight;
        if (Vector3.Distance(shotOrigin, serverOrigin) > 4f)
            return;

        ActiveWeapon weapon = GetWeapon();

        // Reloading or empty: no shot (an empty magazine starts the reload).
        if (reloading.Value)
            return;

        if (magazine.Value <= 0)
        {
            ServerStartReload();
            return;
        }

        // Automatic weapons get a little tolerance so network jitter does not eat shots.
        float shotInterval = 1f / Mathf.Max(0.01f, weapon.Rate) * (weapon.Automatic ? 0.85f : 1f);
        if (Time.time < nextServerShotTime)
            return;

        nextServerShotTime = Time.time + shotInterval;
        magazine.Value--;
        shotDirection.Normalize();

        // Everybody else hears the shot where the shooter stands.
        ShotFiredRpc(shotOrigin, weapon.Sound);

        NetworkPlayerHealth shooterHealth = GetComponent<NetworkPlayerHealth>();

        // Damage buffs: team buff from held capture zones x personal ability buff (1 = none).
        float damageMultiplier = shooterHealth != null ? CaptureZone.GetDamageMultiplier(shooterHealth.Team) : 1f;
        PlayerAbilities shooterAbilities = GetComponent<PlayerAbilities>();
        if (shooterAbilities != null)
            damageMultiplier *= shooterAbilities.DamageMultiplier;

        // Every pellet is its own ray; damage is summed up per target and applied once.
        List<NetworkPlayerHealth> targets = new List<NetworkPlayerHealth>();
        List<float> targetDamage = new List<float>();

        int pellets = Mathf.Max(1, weapon.Pellets);
        for (int pellet = 0; pellet < pellets; pellet++)
        {
            Vector3 direction = pellets > 1 || weapon.SpreadDegrees > 0f
                ? ApplySpread(shotDirection, weapon.SpreadDegrees)
                : shotDirection;

            NetworkPlayerHealth hit = RaycastTarget(shotOrigin, direction, weapon.Range, shooterHealth);
            if (hit == null)
                continue;

            int index = targets.IndexOf(hit);
            if (index < 0)
            {
                targets.Add(hit);
                targetDamage.Add(weapon.Damage * damageMultiplier);
            }
            else
            {
                targetDamage[index] += weapon.Damage * damageMultiplier;
            }
        }

        bool anyHit = false;
        bool anyKill = false;

        for (int i = 0; i < targets.Count; i++)
        {
            NetworkPlayerHealth targetHealth = targets[i];
            if (targetHealth == null || !targetHealth.IsSpawned)
                continue;

            int finalDamage = Mathf.Max(1, Mathf.RoundToInt(targetDamage[i]));

            // After a lethal hit the target object is despawned, so read what we need first.
            ulong victimClientId = targetHealth.OwnerClientId;

            if (!targetHealth.TryApplyDamage(finalDamage, out bool targetEliminated))
                continue;

            anyHit = true;

            if (targetEliminated)
            {
                anyKill = true;
                if (LoadoutManager.Instance != null)
                    LoadoutManager.Instance.ServerRegisterKill(OwnerClientId, victimClientId);
            }
        }

        if (anyHit)
            ConfirmHitRpc(anyKill);

        // Last bullet fired: reload automatically.
        if (magazine.Value <= 0)
            ServerStartReload();
    }

    /// <summary>Nearest enemy player hit by the ray (null for walls, friends and the shooter).</summary>
    private NetworkPlayerHealth RaycastTarget(
        Vector3 origin,
        Vector3 direction,
        float maxDistance,
        NetworkPlayerHealth shooterHealth)
    {
        RaycastHit[] hits = Physics.RaycastAll(
            origin,
            direction,
            maxDistance,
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
            return null;

        NetworkPlayerHealth targetHealth = nearestHit.collider.GetComponentInParent<NetworkPlayerHealth>();
        if (targetHealth == null || targetHealth == shooterHealth)
            return null;

        // No friendly fire.
        if (shooterHealth != null && shooterHealth.Team >= 0 && shooterHealth.Team == targetHealth.Team)
            return null;

        return targetHealth;
    }

    private static Vector3 ApplySpread(Vector3 direction, float spreadDegrees)
    {
        if (spreadDegrees <= 0f)
            return direction;

        Vector2 circle = Random.insideUnitCircle * Mathf.Tan(spreadDegrees * Mathf.Deg2Rad);
        Quaternion look = Quaternion.LookRotation(direction);
        return (look * new Vector3(circle.x, circle.y, 1f)).normalized;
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

    // ------------------------------------------------------------------------ HUD

    private void OnGUI()
    {
        if (!IsOwner || !IsSpawned || Cursor.lockState != CursorLockMode.Locked)
            return;

        GUI.Label(
            new Rect(Screen.width * 0.5f - 8f, Screen.height * 0.5f - 12f, 20f, 24f),
            "+");

        if (ammoStyle == null)
        {
            ammoStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.LowerRight,
                fontSize = 42,
                fontStyle = FontStyle.Bold,
                richText = true
            };

            ammoSmallStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.LowerRight,
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                richText = true
            };
        }

        ActiveWeapon weapon = GetWeapon();
        bool low = predictedMagazine <= Mathf.Max(1, weapon.Magazine / 4);
        string color = predictedMagazine <= 0 ? "#ff3030" : low ? "#ffb020" : "#ffffff";

        Rect area = new Rect(Screen.width - 330f, Screen.height - 130f, 310f, 60f);
        GUI.Label(area, "<color=" + color + ">" + predictedMagazine + "</color>  <size=22>/ " + reserve.Value + "</size>", ammoStyle);

        string line;
        if (IsReloadingLocal)
        {
            float progress = Mathf.Clamp01((Time.time - localReloadStart) / Mathf.Max(0.1f, weapon.ReloadSeconds));
            line = "RELOADING  " + Mathf.RoundToInt(progress * 100f) + "%";
        }
        else if (predictedMagazine <= 0 && reserve.Value <= 0)
        {
            line = "<color=#ff3030>NO AMMO</color>";
        }
        else if (low && reserve.Value > 0)
        {
            line = "<color=#ffb020>RELOAD [R]</color>";
        }
        else
        {
            line = string.Empty;
        }

        if (line.Length > 0)
            GUI.Label(new Rect(Screen.width - 330f, Screen.height - 72f, 310f, 26f), line, ammoSmallStyle);
    }
}
