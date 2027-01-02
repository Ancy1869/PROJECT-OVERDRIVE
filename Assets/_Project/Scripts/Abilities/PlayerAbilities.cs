using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// On the player prefab. The owner presses Q / E / C (abilities) or X (ultimate);
/// the server checks charges through the LoadoutManager and applies the effect.
/// Movement effects (dash, speed boost, teleport) are executed by the OWNING client, because
/// movement is owner-authoritative: the server only decides THAT it happens and tells the owner.
/// The damage boost stays on the server (damage is calculated there).
///
/// Also hosts the CARDTRICK kit (Dead Man's Hand, Shadow Shuffle, Soul Card) and the voice line
/// trigger (ServerSay), because they all need the same aim data, kill events and cosmetic RPCs.
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public sealed partial class PlayerAbilities : NetworkBehaviour
{
    private const float EyeHeight = 0.7f;

    // ---- Soul Card tuning
    private const float SoulPullRange = 30f;          // F while aiming at a card pulls it in (like Hush's Telekinesis)
    private const float SoulTouchRadius = 1.5f;       // walking over a card picks it up too
    private const float SoulDropLifetime = 14f;
    private const float SoulCardHoldSeconds = 10f;

    // ---- Shadow Shuffle tuning: throw the card, it hangs in the air, then the player is pulled to it
    private const float ShuffleCardSpeed = 40f;        // m/s of the thrown card
    private const float ShuffleHoverSeconds = 0.4f;    // how long the card hangs before it pulls
    private const float ShufflePullSpeed = 55f;        // m/s of the pull

    public static PlayerAbilities Local { get; private set; }

    private NetworkPlayerHealth cachedHealth;

    private float nextLocalUseTime;
    private float nextServerUseTime;

    // ---- owner-side movement effect state
    private float dashSpeed;
    private float dashTimeLeft;
    private float speedBoostMultiplier = 1f;
    private float speedBoostUntil;
    private float fireRateMultiplier = 1f;
    private float fireRateUntil;

    // ---- server-side effect state
    private float damageBoostMultiplier = 1f;
    private float damageBoostUntil;
    private float damageTakenMultiplier = 1f;
    private float damageTakenUntil;

    // ---- server-side aim of the last ability use (sent by the owner with the request)
    private Vector3 aimOrigin;
    private Vector3 aimDirection = Vector3.forward;
    private bool aimValid;

    // ---- server-side: targets found by ServerCanActivate, used by ServerActivate right after
    private NetworkPlayerHealth pendingDeadManTarget;
    private Vector3 pendingShuffleDestination;
    private static readonly Collider[] overlapBuffer = new Collider[16];

    // ---- server-side Shadow Shuffle: the card is in the air, the pull follows after a short wait
    private bool shufflePending;
    private float shufflePullAt;
    private Vector3 shuffleDestination;

    // ---- server-side Soul Card state
    private struct SoulDrop
    {
        public int Id;
        public Vector3 Position;
        public float ExpiresAt;
    }

    private readonly List<SoulDrop> soulDrops = new List<SoulDrop>();
    private int nextSoulDropId = 1;
    private bool serverHasCard;
    private float serverCardExpiresAt;

    // ---- owner-side Soul Card state
    private bool hasCard;
    private float cardExpiresAt;
    private bool cardInHand;
    private int cardMode;              // 0 = heal, 1 = buff
    private int soulInputFrame = -1;
    private bool waitForMouseRelease;
    private readonly Dictionary<int, GameObject> localDrops = new Dictionary<int, GameObject>();
    private int aimedSoulDrop = -1;   // owner side: the card under the crosshair

    // ---- owner-side House of Cards banner
    private float arenaHudUntil;
    private bool arenaHudCaster;

    // ---- server-side kill / voice bookkeeping
    private int roundKills;
    private float voiceBusyUntil;
    private readonly int[] lastVoiceVariant = new int[32];

    // ---- owner-side sonar markers
    private ulong[] sonarTargets = new ulong[0];
    private float sonarUntil;

    private GUIStyle cardTitleStyle;
    private GUIStyle cardTextStyle;
    private GUIStyle bannerStyle;

    /// <summary>Owner side: current speed boost (1 = none).</summary>
    public float SpeedMultiplier => IsRooted ? 0f
        : (Time.time < speedBoostUntil ? speedBoostMultiplier : 1f) * SlowFactor * RemixSpeedFactor;
    public float DamageMultiplier => (Time.time < damageBoostUntil ? damageBoostMultiplier : 1f) * RemixDamageFactor;

    /// <summary>Shots per second factor (server and owner), 1 = normal. Used by the weapon.</summary>
    public float FireRateMultiplier => (Time.time < fireRateUntil ? fireRateMultiplier : 1f) * RemixRateFactor;

    /// <summary>Server side: factor applied to damage this player receives (1 = normal).</summary>
    public float DamageTakenMultiplier => Time.time < damageTakenUntil ? damageTakenMultiplier : 1f;

    /// <summary>Owner side: true while a Soul Card in hand uses the mouse buttons (weapon must not fire).</summary>
    public bool BlocksWeaponInput
    {
        get
        {
            if (cardInHand || Time.frameCount == soulInputFrame)
                return true;

            if (waitForMouseRelease)
            {
                // The click that used the card must not turn into a shot while the button is held.
                if (Mouse.current != null && (Mouse.current.leftButton.isPressed || Mouse.current.rightButton.isPressed))
                    return true;

                waitForMouseRelease = false;
            }

            return false;
        }
    }

    /// <summary>Owner side: short text for the ability bar slot of the Soul Card.</summary>
    public string SoulCardStatus
    {
        get
        {
            if (cardInHand)
                return "IN HAND";

            if (SoulCardReady)
                return "CARD " + Mathf.CeilToInt(cardExpiresAt - Time.time) + "s";

            return "NO CARD";
        }
    }

    public bool SoulCardReady => hasCard && Time.time < cardExpiresAt;

    private NetworkPlayerHealth Health
    {
        get
        {
            if (cachedHealth == null)
                cachedHealth = GetComponent<NetworkPlayerHealth>();

            return cachedHealth;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Local = null;
    }

    /// <summary>The own player (a training dummy is owned by the host too, but is nobody's).</summary>
    private bool IsMine => IsOwner && !TrainingDummy.Is(this);

    public override void OnNetworkSpawn()
    {
        if (IsMine)
            Local = this;

        for (int i = 0; i < lastVoiceVariant.Length; i++)
            lastVoiceVariant[i] = -1;

        // Same arena geometry on every machine (the owner walks on it, the server shoots into it).
        HouseOfCardsArena.EnsureBuilt();

        // Shows the hero's 3D model once one exists (the capsule stays until then). Not needed
        // on a machine without graphics.
        if (!Application.isBatchMode && GetComponent<HeroModelBinder>() == null)
            gameObject.AddComponent<HeroModelBinder>();

        // Make sure the owner's HUD has the current loadout after every (re)spawn.
        if (IsServer && LoadoutManager.Instance != null)
            LoadoutManager.Instance.ServerSync(OwnerClientId);
    }

    public override void OnNetworkDespawn()
    {
        if (Local == this)
            Local = null;

        foreach (GameObject visual in localDrops.Values)
        {
            if (visual != null)
                Destroy(visual);
        }

        localDrops.Clear();
        RemixCleanup();
    }

    /// <summary>Server only: the player object of a client (null if it has none right now).</summary>
    public static PlayerAbilities FindFor(ulong clientId)
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer)
            return null;

        if (!manager.ConnectedClients.TryGetValue(clientId, out NetworkClient client))
            return null;

        NetworkObject playerObject = client.PlayerObject;
        if (playerObject == null || !playerObject.IsSpawned)
            return null;

        return playerObject.GetComponent<PlayerAbilities>();
    }

    // ---------------------------------------------------------------- input

    private void Update()
    {
        if (!IsSpawned)
            return;

        if (IsServer)
        {
            ServerUpdateSoulCards();
            ServerUpdateShuffle();
        }

        RemixUpdate();

        if (!IsMine || Keyboard.current == null)
            return;

        // Only while playing (cursor locked), not while a menu / the editor has the mouse.
        if (Cursor.lockState != CursorLockMode.Locked)
            return;

        // Inside an enemy jammer nothing works; a card in hand is put away so the weapon stays usable.
        if (MatchManager.Instance != null && MatchManager.Instance.IsJammed(Health))
        {
            cardInHand = false;
            return;
        }

        if (Keyboard.current.qKey.wasPressedThisFrame) RequestUse(0);
        if (Keyboard.current.eKey.wasPressedThisFrame) RequestUse(1);
        if (Keyboard.current.cKey.wasPressedThisFrame) RequestUse(2);
        if (Keyboard.current.xKey.wasPressedThisFrame) RequestUse(HeroKit.UltimateSlot);

        OwnerUpdateSoulPull();
        OwnerUpdateSoulCard();
    }

    private void RequestUse(int slot)
    {
        if (Time.time < nextLocalUseTime)
            return;

        NetworkPlayerHealth health = Health;
        AbilityDefinition ability = health != null && health.HeroApplied
            ? HeroCatalog.GetAbility(health.HeroId, slot)
            : null;

        // Abilities without charges (Soul Card) are run by this client alone.
        if (ability != null && ability.SelfManaged)
        {
            nextLocalUseTime = Time.time + 0.1f;
            ability.OwnerPressed(this);
            return;
        }

        nextLocalUseTime = Time.time + 0.25f;

        // Aimed abilities (Dead Man's Hand, Shadow Shuffle) need to know where the player looks.
        Camera view = Camera.main;
        Vector3 origin = view != null ? view.transform.position : transform.position + Vector3.up * EyeHeight;
        Vector3 direction = view != null ? view.transform.forward : transform.forward;

        UseAbilityRpc(slot, origin, direction);
    }

    [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable)]
    private void UseAbilityRpc(int slot, Vector3 originValue, Vector3 directionValue)
    {
        if (!IsServer || !IsSpawned)
            return;

        if (slot < 0 || slot > HeroKit.UltimateSlot)
            return;

        // No abilities during countdown / round end.
        if (!MatchManager.CombatAllowed)
            return;

        if (MatchManager.Instance != null && MatchManager.Instance.IsJammed(Health))
            return;

        NetworkPlayerHealth health = Health;
        if (health == null || health.CurrentHealth <= 0)
            return;

        LoadoutManager loadout = LoadoutManager.Instance;
        if (loadout == null)
            return;

        if (Time.time < nextServerUseTime)
            return;

        // The ability in this slot depends on the hero the player spawned as.
        AbilityDefinition ability = HeroCatalog.GetAbility(health.HeroId, slot);
        if (ability.SelfManaged)
            return;

        ServerStoreAim(originValue, directionValue);

        if (ability.ServerReactivate(this))
        {
            nextServerUseTime = Time.time + 0.2f;
            AbilityUsedRpc(slot);
            return;
        }

        // Nothing to do (no target, no room): the player keeps the charge.
        if (!ability.ServerCanActivate(this))
            return;

        nextServerUseTime = Time.time + 0.2f;

        // Spends the charge (or the full ultimate) only if the player really has it.
        if (!loadout.ServerTryConsume(OwnerClientId, slot))
            return;

        ability.ServerActivate(this);

        // Some abilities speak later, only when they succeed (Dead Man's Hand: on a kill).
        if (ability.VoiceOnCast)
            ServerSay(VoiceLineSet.ForSlot(slot));

        AbilityUsedRpc(slot);
    }

    /// <summary>Cosmetic: everybody sees the cast animation of this player.</summary>
    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Unreliable)]
    private void AbilityUsedRpc(int slot)
    {
        HeroModelBinder binder = GetComponent<HeroModelBinder>();
        if (binder != null)
            binder.NotifyAbility(slot);
    }

    private void ServerStoreAim(Vector3 origin, Vector3 direction)
    {
        aimValid = false;

        if (!IsFinite(origin) || !IsFinite(direction) || direction.sqrMagnitude < 0.9f)
            return;

        // Same plausibility check as for shots: must be close to where the server knows the player.
        Vector3 serverEye = transform.position + Vector3.up * EyeHeight;
        if (Vector3.Distance(origin, serverEye) > 4f)
            return;

        aimOrigin = origin;
        aimDirection = direction.normalized;
        aimValid = true;
    }

    private void GetAim(out Vector3 origin, out Vector3 direction)
    {
        if (aimValid)
        {
            origin = aimOrigin;
            direction = aimDirection;
            return;
        }

        origin = transform.position + Vector3.up * EyeHeight;
        direction = transform.forward;
    }

    private static bool IsFinite(Vector3 value)
    {
        return float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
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

        NetworkPlayerHealth health = Health;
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

    /// <summary>Shots per second x multiplier for a while. The server and the owner both need it.</summary>
    public void ServerAddFireRateBoost(float multiplier, float seconds)
    {
        if (!IsServer)
            return;

        ApplyFireRateBoost(multiplier, seconds);
        FireRateBoostRpc(multiplier, seconds);
    }

    [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
    private void FireRateBoostRpc(float multiplier, float seconds)
    {
        ApplyFireRateBoost(multiplier, seconds);
    }

    private void ApplyFireRateBoost(float multiplier, float seconds)
    {
        if (Time.time >= fireRateUntil || multiplier >= fireRateMultiplier)
            fireRateMultiplier = multiplier;

        fireRateUntil = Mathf.Max(fireRateUntil, Time.time + seconds);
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

        NetworkPlayerHealth self = Health;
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
            Vector3 victimPosition = target.transform.position;

            if (!target.TryApplyDamage(amount, out bool killed, OwnerClientId))
                continue;

            anyHit = true;

            if (killed)
            {
                anyKill = true;
                if (LoadoutManager.Instance != null)
                    LoadoutManager.Instance.ServerRegisterKill(OwnerClientId, victimClientId, victimPosition);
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

        NetworkPlayerHealth self = Health;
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

        NetworkPlayerHealth self = Health;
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

        NetworkPlayerHealth self = Health;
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

        NetworkPlayerHealth self = Health;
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

        TrainingDummy.AddTo(result);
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

    // ------------------------------------------------------------ teleport (owner moves)

    /// <summary>Server only: moves the owning player to a position (and optionally turns them).</summary>
    public void ServerTeleport(Vector3 position, float yaw)
    {
        if (!IsServer)
            return;

        TeleportRpc(position, true, yaw);
    }

    [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
    private void TeleportRpc(Vector3 position, bool setYaw, float yaw)
    {
        dashTimeLeft = 0f;

        NetworkFirstPersonController controller = GetComponent<NetworkFirstPersonController>();
        if (controller != null)
            controller.TeleportTo(position, setYaw, yaw);
    }

    /// <summary>Server only: swirl of cards at a position, visible for everybody (teleport effect).</summary>
    public void ServerCardSwirl(Vector3 position)
    {
        if (!IsServer)
            return;

        CardSwirlFxRpc(position);
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Unreliable)]
    private void CardSwirlFxRpc(Vector3 position)
    {
        CardFx.Swirl(position);
    }

    /// <summary>Server only: shows the House of Cards banner on the owner's screen (0 s = hide).</summary>
    public void ServerShowArenaBanner(float seconds, bool isCaster)
    {
        if (!IsServer)
            return;

        ArenaBannerRpc(seconds, isCaster);
    }

    [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
    private void ArenaBannerRpc(float seconds, bool isCaster)
    {
        arenaHudUntil = seconds > 0f ? Time.time + seconds : 0f;
        arenaHudCaster = isCaster;
    }

    // ===================================================== CARDTRICK: Shadow Shuffle

    /// <summary>
    /// Server only: finds where the card would take the player (the aimed point, pulled back from
    /// walls). False if there is no free spot at least 2.5 m away. The result is used by
    /// ServerShadowShuffle right after.
    /// </summary>
    public bool ServerFindShuffleDestination(float maxDistance)
    {
        pendingShuffleDestination = Vector3.zero;

        if (!IsServer)
            return false;

        GetAim(out Vector3 origin, out Vector3 direction);

        // Only the map blocks the card: players (they carry a NetworkObject) do not.
        float reach = maxDistance;
        RaycastHit[] hits = Physics.RaycastAll(
            origin, direction, maxDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i].collider.GetComponentInParent<NetworkObject>() != null)
                continue;

            reach = Mathf.Min(reach, hits[i].distance);
        }

        // Start at the end of the card's flight and step back until the player fits.
        for (float distance = reach - 0.6f; distance >= 2.5f; distance -= 0.75f)
        {
            Vector3 center = origin + direction * distance - Vector3.up * EyeHeight;
            if (!IsStandingSpotFree(center))
                continue;

            pendingShuffleDestination = center;
            return true;
        }

        return false;
    }

    private bool IsStandingSpotFree(Vector3 center)
    {
        Vector3 top = center + Vector3.up * 0.5f;
        Vector3 bottom = center - Vector3.up * 0.5f;

        int count = Physics.OverlapCapsuleNonAlloc(
            top, bottom, 0.45f, overlapBuffer, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            NetworkObject other = overlapBuffer[i].GetComponentInParent<NetworkObject>();
            if (other != null && other == NetworkObject)
                continue; // the player's own capsule

            return false;
        }

        return true;
    }

    /// <summary>
    /// Throws the card high into the air at the destination. It hangs there for a moment; then
    /// ServerUpdateShuffle pulls the player to it (like Hush: throw, wait, get pulled).
    /// </summary>
    public void ServerShadowShuffle()
    {
        if (!IsServer)
            return;

        Vector3 to = pendingShuffleDestination;
        pendingShuffleDestination = Vector3.zero;
        if (to == Vector3.zero)
            return;

        GetAim(out Vector3 origin, out Vector3 direction);
        Vector3 hand = origin + direction * 0.4f - Vector3.up * 0.2f;

        // The card hangs where the player's eyes will be after the pull.
        Vector3 cardPoint = to + Vector3.up * EyeHeight;
        float throwSeconds = Mathf.Clamp(Vector3.Distance(hand, cardPoint) / ShuffleCardSpeed, 0.12f, 0.4f);

        shuffleDestination = to;
        shufflePullAt = Time.time + throwSeconds + ShuffleHoverSeconds;
        shufflePending = true;

        ShadowShuffleThrowFxRpc(hand, cardPoint, throwSeconds, ShuffleHoverSeconds);
    }

    /// <summary>Server only (every frame): when the card has hung long enough, the pull starts.</summary>
    private void ServerUpdateShuffle()
    {
        if (!shufflePending || Time.time < shufflePullAt)
            return;

        shufflePending = false;

        NetworkPlayerHealth health = Health;
        if (health == null || health.CurrentHealth <= 0 || !MatchManager.CombatAllowed)
            return;

        // The player may have walked on meanwhile: pull from wherever they are now.
        Vector3 from = transform.position;
        Vector3 to = shuffleDestination;
        float seconds = Mathf.Clamp(Vector3.Distance(from, to) / ShufflePullSpeed, 0.12f, 0.3f);

        ShadowPullFxRpc(from, to);
        ShadowPullRpc(to, seconds);
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Reliable)]
    private void ShadowShuffleThrowFxRpc(Vector3 hand, Vector3 cardPoint, float throwSeconds, float hoverSeconds)
    {
        CardFx.ThrowMarker(hand, cardPoint, throwSeconds, hoverSeconds);
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Reliable)]
    private void ShadowPullFxRpc(Vector3 from, Vector3 to)
    {
        CardFx.Swirl(from);
        CardFx.Burst(to + Vector3.up * EyeHeight, 6, 4f);
        CardFx.Swirl(to);
    }

    /// <summary>The owner moves itself: the server only says where to and how fast.</summary>
    [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
    private void ShadowPullRpc(Vector3 destination, float seconds)
    {
        dashTimeLeft = 0f;

        NetworkFirstPersonController controller = GetComponent<NetworkFirstPersonController>();
        if (controller != null)
            controller.PullTo(destination, seconds);
    }

    // ==================================================== CARDTRICK: Dead Man's Hand

    /// <summary>
    /// Server only: best enemy in front of the player (inside the aim cone, in line of sight,
    /// within range). False if there is none. The result is used by ServerDeadMansHand right after.
    /// </summary>
    public bool ServerFindDeadMansTarget(float maxRange, float coneDegrees)
    {
        pendingDeadManTarget = null;

        if (!IsServer)
            return false;

        NetworkPlayerHealth self = Health;
        if (self == null)
            return false;

        GetAim(out Vector3 origin, out Vector3 direction);

        float bestAngle = coneDegrees;
        foreach (NetworkPlayerHealth enemy in ServerCollectPlayers())
        {
            if (enemy == self || enemy.Team == self.Team)
                continue;

            Vector3 headPoint = enemy.transform.position + Vector3.up * 0.6f;
            Vector3 toTarget = headPoint - origin;
            float distance = toTarget.magnitude;
            if (distance < 0.5f || distance > maxRange)
                continue;

            float angle = Vector3.Angle(direction, toTarget);
            if (angle > bestAngle)
                continue;

            if (!HasLineOfSight(origin, headPoint, enemy))
                continue;

            bestAngle = angle;
            pendingDeadManTarget = enemy;
        }

        return pendingDeadManTarget != null;
    }

    /// <summary>True if nothing but the target itself is between the two points.</summary>
    private bool HasLineOfSight(Vector3 origin, Vector3 point, NetworkPlayerHealth target)
    {
        Vector3 delta = point - origin;
        float distance = delta.magnitude;
        if (distance < 0.01f)
            return true;

        RaycastHit[] hits = Physics.RaycastAll(
            origin, delta / distance, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

        float nearestDistance = float.MaxValue;
        NetworkPlayerHealth nearestHealth = null;
        bool found = false;

        for (int i = 0; i < hits.Length; i++)
        {
            NetworkObject hitObject = hits[i].collider.GetComponentInParent<NetworkObject>();
            if (hitObject != null && hitObject == NetworkObject)
                continue; // own body

            if (hits[i].distance < nearestDistance)
            {
                nearestDistance = hits[i].distance;
                nearestHealth = hits[i].collider.GetComponentInParent<NetworkPlayerHealth>();
                found = true;
            }
        }

        return !found || nearestHealth == target;
    }

    /// <summary>
    /// The homing card flies to the victim's head, pops, and a swarm of razor cards bounces off the
    /// victim and flies back onto him (see DeadMansHandCards.cs). The cards can be shot down.
    /// </summary>
    public void ServerDeadMansHand()
    {
        if (!IsServer)
            return;

        NetworkPlayerHealth target = pendingDeadManTarget;
        pendingDeadManTarget = null;
        if (target == null || !target.IsSpawned)
            return;

        NetworkPlayerHealth self = Health;

        GetAim(out Vector3 origin, out Vector3 direction);
        Vector3 hand = origin + direction * 0.4f - Vector3.up * 0.2f;

        float distance = Vector3.Distance(hand, target.transform.position);
        float travelSeconds = Mathf.Clamp(distance / 30f, 0.2f, 1.5f);
        int cards = Random.Range(3, 6); // 3, 4 or 5 razor cards

        float damageMultiplier = DamageMultiplier;
        if (self != null)
            damageMultiplier *= CaptureZone.GetDamageMultiplier(self.Team);

        // The cards pop out when the homing card arrives. From then on the server owns them: it
        // applies the damage when a card comes back and lets shots destroy cards. The swarm keeps
        // going even if the thrower dies meanwhile.
        int swarmId = DeadMansHandServer.Begin(this, target, cards, travelSeconds, damageMultiplier, out int seed);
        if (swarmId == 0)
            return;

        DeadMansHandFxRpc(target.NetworkObjectId, hand, travelSeconds, cards, swarmId, seed);
    }

    /// <summary>
    /// Server only: one returning card of a Dead Man's Hand swarm hits the target. True if that
    /// killed the target. The ability's voice line is only spoken on a kill, and it goes first so it
    /// wins over the generic kill line.
    /// </summary>
    public static bool ServerDeadMansDamage(ulong attackerClientId, NetworkPlayerHealth target, int damage)
    {
        if (target == null || !target.IsSpawned)
            return false;

        // After a lethal hit the target object is despawned, so read what we need first.
        ulong victimClientId = target.OwnerClientId;
        Vector3 victimPosition = target.transform.position;

        if (!target.TryApplyDamage(damage, out bool killed, attackerClientId))
            return false;

        PlayerAbilities attacker = FindFor(attackerClientId);
        if (attacker != null)
            attacker.AbilityHitRpc(killed);

        if (killed)
        {
            if (attacker != null)
                attacker.ServerSay(VoiceEvent.Ability0);

            if (LoadoutManager.Instance != null)
                LoadoutManager.Instance.ServerRegisterKill(attackerClientId, victimClientId, victimPosition);
        }

        return killed;
    }

    /// <summary>Server only: tells everybody that one card of a swarm was shot down.</summary>
    public void ServerSendCardShot(int swarmId, int cardIndex)
    {
        if (!IsServer)
            return;

        DeadMansCardShotRpc(swarmId, cardIndex);
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Reliable)]
    private void DeadMansCardShotRpc(int swarmId, int cardIndex)
    {
        DeadMansSwarmView.CardShot(swarmId, cardIndex);
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Reliable)]
    private void DeadMansHandFxRpc(ulong targetObjectId, Vector3 from, float travelSeconds, int cardCount, int swarmId, int seed)
    {
        Transform targetTransform = null;
        if (NetworkManager != null && NetworkManager.SpawnManager != null
            && NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(targetObjectId, out NetworkObject targetObject)
            && targetObject != null)
        {
            targetTransform = targetObject.transform;
        }

        DeadMansSwarmView.PlayCast(from, targetTransform, travelSeconds, cardCount, swarmId, seed);
    }

    // ========================================================== CARDTRICK: Soul Card

    /// <summary>Server only: a kill by this player drops a card above the corpse.</summary>
    public void ServerSpawnSoulCard(Vector3 victimPosition)
    {
        if (!IsServer)
            return;

        SoulDrop drop = new SoulDrop
        {
            Id = nextSoulDropId++,
            Position = victimPosition + Vector3.up * 1.1f,
            ExpiresAt = Time.time + SoulDropLifetime
        };

        soulDrops.Add(drop);
        SoulCardDropRpc(drop.Id, drop.Position);
    }

    private void ServerUpdateSoulCards()
    {
        // The stored card runs out after its select time.
        if (serverHasCard && Time.time >= serverCardExpiresAt)
        {
            serverHasCard = false;
            SoulCardStateRpc(false, 0f);
        }

        if (soulDrops.Count == 0)
            return;

        Vector3 myPosition = transform.position;

        for (int i = soulDrops.Count - 1; i >= 0; i--)
        {
            SoulDrop drop = soulDrops[i];

            if (Time.time >= drop.ExpiresAt)
            {
                soulDrops.RemoveAt(i);
                SoulCardRemovedRpc(drop.Id, false);
                continue;
            }

            // One stored card at a time; further cards wait on the ground until the slot is free.
            if (serverHasCard)
                continue;

            if (Vector3.Distance(myPosition, drop.Position) <= SoulTouchRadius)
                ServerTakeSoulDrop(i);
        }
    }

    private void ServerTakeSoulDrop(int index)
    {
        SoulDrop drop = soulDrops[index];
        soulDrops.RemoveAt(index);

        serverHasCard = true;
        serverCardExpiresAt = Time.time + SoulCardHoldSeconds;

        SoulCardRemovedRpc(drop.Id, true);
        SoulCardStateRpc(true, SoulCardHoldSeconds);
        ServerSay(VoiceEvent.Ability1);
    }

    /// <summary>The owner aimed at a card and pressed F: the server checks it and pulls the card in.</summary>
    [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable)]
    private void PullSoulCardRpc(int id, Vector3 origin, Vector3 direction)
    {
        if (!IsServer || !IsSpawned || serverHasCard || !MatchManager.CombatAllowed)
            return;

        if (MatchManager.Instance != null && MatchManager.Instance.IsJammed(Health))
            return;

        NetworkPlayerHealth health = Health;
        if (health == null || health.CurrentHealth <= 0)
            return;

        // The eye position comes from the owner, so it has to be close to where the server sees them.
        if (Vector3.Distance(origin, transform.position + Vector3.up * EyeHeight) > 4f)
            return;

        for (int i = 0; i < soulDrops.Count; i++)
        {
            if (soulDrops[i].Id != id)
                continue;

            // A little more generous than the client, the card bobs and messages take time.
            if (IsAimingAtCard(origin, direction.normalized, soulDrops[i].Position, 1.5f, out _))
                ServerTakeSoulDrop(i);

            return;
        }
    }

    /// <summary>
    /// Server only: cards from kills inside a House of Cards arena come home with the winner,
    /// otherwise they would lie unreachable far below the map.
    /// </summary>
    public void ServerRecoverSoulDrops(Vector3 returnPosition)
    {
        if (!IsServer || !IsSpawned)
            return;

        int recovered = 0;
        for (int i = 0; i < soulDrops.Count; i++)
        {
            SoulDrop drop = soulDrops[i];
            if (!HouseOfCardsArena.Contains(drop.Position))
                continue;

            float angle = recovered * 2.1f;
            recovered++;

            drop.Position = returnPosition + new Vector3(Mathf.Cos(angle) * 0.9f, 0.5f, Mathf.Sin(angle) * 0.9f);
            drop.ExpiresAt = Time.time + SoulDropLifetime;
            soulDrops[i] = drop;

            SoulCardMovedRpc(drop.Id, drop.Position);
        }
    }

    [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
    private void SoulCardMovedRpc(int id, Vector3 position)
    {
        if (!localDrops.TryGetValue(id, out GameObject visual) || visual == null)
            return;

        visual.transform.position = position;

        CardFxPiece piece = visual.GetComponent<CardFxPiece>();
        if (piece != null)
            piece.Anchor = position;
    }

    /// <summary>Is the card within range, close to the view ray and not behind a wall?</summary>
    private bool IsAimingAtCard(Vector3 origin, Vector3 direction, Vector3 card, float tolerance, out float offRay)
    {
        offRay = float.MaxValue;

        Vector3 toCard = card - origin;
        float along = Vector3.Dot(toCard, direction);
        if (along <= 0f || toCard.magnitude > SoulPullRange)
            return false;

        offRay = (toCard - direction * along).magnitude;
        if (offRay > tolerance)
            return false;

        // Only the world blocks (players are NetworkObjects and do not hide a card).
        RaycastHit[] hits = Physics.RaycastAll(
            origin, toCard.normalized, toCard.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i].collider.GetComponentInParent<NetworkObject>() == null)
                return false;
        }

        return true;
    }

    private void OwnerUpdateSoulPull()
    {
        aimedSoulDrop = -1;

        Camera view = Camera.main;
        if (view == null || localDrops.Count == 0)
            return;

        Vector3 origin = view.transform.position;
        Vector3 direction = view.transform.forward;
        float best = float.MaxValue;

        foreach (KeyValuePair<int, GameObject> entry in localDrops)
        {
            if (entry.Value == null)
                continue;

            if (IsAimingAtCard(origin, direction, entry.Value.transform.position, 0.9f, out float offRay) && offRay < best)
            {
                best = offRay;
                aimedSoulDrop = entry.Key;
            }
        }

        if (aimedSoulDrop >= 0 && !SoulCardReady && Keyboard.current.fKey.wasPressedThisFrame)
            PullSoulCardRpc(aimedSoulDrop, origin, direction);
    }

    private void DrawSoulDropPrompts()
    {
        Camera view = Camera.main;
        if (view == null || localDrops.Count == 0)
            return;

        EnsureCardStyles();
        cardTitleStyle.fontSize = Mathf.RoundToInt(14f * Mathf.Clamp(Screen.height / 720f, 0.7f, 2f));

        foreach (KeyValuePair<int, GameObject> entry in localDrops)
        {
            if (entry.Value == null)
                continue;

            Vector3 world = entry.Value.transform.position;
            Vector3 screen = view.WorldToScreenPoint(world + Vector3.up * 0.6f);
            if (screen.z <= 0f)
                continue;

            string text = Mathf.RoundToInt(Vector3.Distance(view.transform.position, world)) + " m";
            if (entry.Key == aimedSoulDrop)
                text = SoulCardReady ? "USE YOUR CARD FIRST" : "[F] PULL IN";

            GUI.Label(new Rect(screen.x - 100f, Screen.height - screen.y - 14f, 200f, 28f), text, cardTitleStyle);
        }
    }

    [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
    private void SoulCardDropRpc(int id, Vector3 position)
    {
        GameObject visual = CardFx.Hover(position);
        if (visual != null)
            localDrops[id] = visual;
    }

    [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
    private void SoulCardRemovedRpc(int id, bool pulledIn)
    {
        if (!localDrops.TryGetValue(id, out GameObject visual))
            return;

        localDrops.Remove(id);

        if (pulledIn)
            CardFx.PullToCamera(visual);
        else if (visual != null)
            Destroy(visual);
    }

    [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
    private void SoulCardStateRpc(bool hasStoredCard, float secondsLeft)
    {
        hasCard = hasStoredCard;
        cardExpiresAt = Time.time + secondsLeft;

        if (!hasStoredCard)
            cardInHand = false;
    }

    /// <summary>Owner side: E. Takes the stored card in hand, or puts it back.</summary>
    public void OwnerToggleSoulCard()
    {
        if (!SoulCardReady)
        {
            cardInHand = false;
            return;
        }

        cardInHand = !cardInHand;
        if (cardInHand)
            cardMode = 0;

        soulInputFrame = Time.frameCount;
    }

    private void OwnerUpdateSoulCard()
    {
        if (!cardInHand)
            return;

        if (!SoulCardReady)
        {
            // Ran out while in hand.
            cardInHand = false;
            hasCard = false;
            return;
        }

        if (Mouse.current == null)
            return;

        if (Mouse.current.rightButton.wasPressedThisFrame)
        {
            cardMode = 1 - cardMode;
            soulInputFrame = Time.frameCount;
            waitForMouseRelease = true;
        }

        if (Mouse.current.leftButton.wasPressedThisFrame)
        {
            soulInputFrame = Time.frameCount;
            waitForMouseRelease = true;

            UseSoulCardRpc(cardMode);
            hasCard = false;
            cardInHand = false;
        }
    }

    [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable)]
    private void UseSoulCardRpc(int mode)
    {
        if (!IsServer || !IsSpawned || !serverHasCard)
            return;

        if (Time.time >= serverCardExpiresAt)
        {
            serverHasCard = false;
            SoulCardStateRpc(false, 0f);
            return;
        }

        if (MatchManager.Instance != null && MatchManager.Instance.IsJammed(Health))
            return;

        NetworkPlayerHealth health = Health;
        if (health == null || health.CurrentHealth <= 0 || !MatchManager.CombatAllowed)
            return;

        serverHasCard = false;
        SoulCardStateRpc(false, 0f);

        if (mode == 0)
        {
            ServerHeal(SoulCardAbility.HealAmount);
            ShockwaveFxRpc(transform.position, 2.5f, new Color(0.4f, 1f, 0.55f));
        }
        else
        {
            ServerAddDamageBoost(SoulCardAbility.DamageBuff, SoulCardAbility.BuffSeconds);
            ServerAddSpeedBoost(SoulCardAbility.SpeedBuff, SoulCardAbility.BuffSeconds);
            ServerAddFireRateBoost(SoulCardAbility.FireRateBuff, SoulCardAbility.BuffSeconds);
            ShockwaveFxRpc(transform.position, 2.5f, new Color(1f, 0.35f, 0.4f));
        }
    }

    // ============================================================ kills and voice lines

    /// <summary>Server only (called by the LoadoutManager): this player just killed somebody.</summary>
    public void ServerOnKill(Vector3 victimPosition)
    {
        if (!IsServer || !IsSpawned)
            return;

        NetworkPlayerHealth health = Health;
        if (health == null)
            return;

        roundKills++;

        // Hero hooks (Soul Card drops a card, ...).
        HeroDefinition hero = HeroCatalog.Get(health.HeroId);
        for (int slot = 0; slot <= HeroKit.UltimateSlot; slot++)
            hero.GetSlot(slot).ServerOnKill(this, victimPosition);

        // ACE: the whole enemy team (at least 2 players) went down to this player alone.
        bool ace = false;
        MatchManager match = MatchManager.Instance;
        if (match != null && health.Team >= 0)
        {
            int enemyTeam = 1 - health.Team;
            int enemyCount = match.ServerTeamSize(enemyTeam);
            ace = enemyCount >= 2 && roundKills >= enemyCount && match.ServerCountAlive(enemyTeam) == 0;
        }

        ServerSay(ace ? VoiceEvent.Ace : VoiceEvent.Kill);
    }

    /// <summary>
    /// Server only: this player's hero says one of its lines for the event (if it has any).
    /// Everybody hears / sees the same variant. Low priority chatter (kills) does not talk
    /// over a line that is still running.
    /// </summary>
    public void ServerSay(VoiceEvent voiceEvent)
    {
        if (!IsServer || !IsSpawned)
            return;

        NetworkPlayerHealth health = Health;
        if (health == null)
            return;

        VoiceLineSet voice = HeroCatalog.Get(health.HeroId).Voice;
        if (voice == null)
            return;

        string[] variants = voice.Get(voiceEvent);
        if (variants.Length == 0)
            return;

        if (VoiceLineSystem.GetPriority(voiceEvent) < 2 && Time.time < voiceBusyUntil)
            return;

        int eventIndex = (int)voiceEvent;
        int variant = Random.Range(0, variants.Length);
        if (variants.Length > 1 && eventIndex < lastVoiceVariant.Length && variant == lastVoiceVariant[eventIndex])
            variant = (variant + 1) % variants.Length;

        if (eventIndex < lastVoiceVariant.Length)
            lastVoiceVariant[eventIndex] = variant;

        voiceBusyUntil = Time.time + VoiceLineSystem.EstimateSeconds(variants[variant]) + 0.4f;
        VoiceLineRpc(health.HeroId, eventIndex, variant);
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Reliable)]
    private void VoiceLineRpc(int heroId, int eventIndex, int variant)
    {
        VoiceLineSystem.Play(heroId, (VoiceEvent)eventIndex, variant, transform.position, IsMine);
    }

    // ------------------------------------------------------------ HUD

    private void OnGUI()
    {
        if (!IsMine || !IsSpawned)
            return;

        DrawSonarMarkers();
        DrawSoulDropPrompts();
        DrawSoulCard();
        DrawArenaBanner();
        DrawRemixHud();
    }

    private void DrawSonarMarkers()
    {
        if (Time.time >= sonarUntil || sonarTargets.Length == 0)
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

    private static void FillRect(Rect rect, Color color)
    {
        Color previous = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = previous;
    }

    private static void Frame(Rect rect, Color color, float thickness)
    {
        FillRect(new Rect(rect.x, rect.y, rect.width, thickness), color);
        FillRect(new Rect(rect.x, rect.yMax - thickness, rect.width, thickness), color);
        FillRect(new Rect(rect.x, rect.y, thickness, rect.height), color);
        FillRect(new Rect(rect.xMax - thickness, rect.y, thickness, rect.height), color);
    }

    private void EnsureCardStyles()
    {
        if (cardTitleStyle != null)
            return;

        cardTitleStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontStyle = FontStyle.Bold,
            richText = true
        };

        cardTextStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleLeft,
            fontStyle = FontStyle.Bold,
            richText = true,
            wordWrap = true
        };

        bannerStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontStyle = FontStyle.Bold,
            richText = true
        };
    }

    private void DrawSoulCard()
    {
        if (!SoulCardReady)
            return;

        EnsureCardStyles();

        float ui = Mathf.Clamp(Screen.height / 720f, 0.7f, 2f);
        float secondsLeft = cardExpiresAt - Time.time;
        Color purple = CardFx.SoulPurple;

        if (!cardInHand)
        {
            // Laid aside at the right edge of the screen.
            Rect card = new Rect(Screen.width - 112f * ui, Screen.height * 0.5f - 70f * ui, 88f * ui, 124f * ui);
            FillRect(card, new Color(purple.r, purple.g, purple.b, 0.9f));
            Frame(card, Color.white, 2f);

            cardTitleStyle.fontSize = Mathf.RoundToInt(15f * ui);
            GUI.Label(new Rect(card.x, card.y + 10f * ui, card.width, 44f * ui), "SOUL\nCARD", cardTitleStyle);

            cardTitleStyle.fontSize = Mathf.RoundToInt(20f * ui);
            GUI.Label(new Rect(card.x, card.y + 56f * ui, card.width, 30f * ui), Mathf.CeilToInt(secondsLeft) + "s", cardTitleStyle);

            cardTitleStyle.fontSize = Mathf.RoundToInt(14f * ui);
            GUI.Label(new Rect(card.x, card.yMax - 28f * ui, card.width, 24f * ui), "[E]", cardTitleStyle);

            // Time bar along the bottom edge.
            float fill = Mathf.Clamp01(secondsLeft / SoulCardHoldSeconds);
            FillRect(new Rect(card.x + 4f * ui, card.yMax - 6f * ui, (card.width - 8f * ui) * fill, 3f * ui), Color.white);
            return;
        }

        // In hand: big card with the two choices.
        Rect panel = new Rect(Screen.width * 0.5f + 150f * ui, Screen.height - 270f * ui, 290f * ui, 190f * ui);
        FillRect(panel, new Color(0.08f, 0.05f, 0.12f, 0.92f));
        Frame(panel, purple, 3f);

        cardTitleStyle.fontSize = Mathf.RoundToInt(18f * ui);
        GUI.Label(new Rect(panel.x, panel.y + 6f * ui, panel.width, 28f * ui), "SOUL CARD   " + Mathf.CeilToInt(secondsLeft) + "s", cardTitleStyle);

        DrawCardOption(
            new Rect(panel.x + 12f * ui, panel.y + 44f * ui, panel.width - 24f * ui, 52f * ui),
            "HEAL", "+" + SoulCardAbility.HealAmount + " HP", cardMode == 0, ui);

        DrawCardOption(
            new Rect(panel.x + 12f * ui, panel.y + 102f * ui, panel.width - 24f * ui, 52f * ui),
            "BUFF  " + SoulCardAbility.BuffSeconds.ToString("0") + " s",
            "+30% damage  +15% speed  +20% fire rate", cardMode == 1, ui);

        cardTitleStyle.fontSize = Mathf.RoundToInt(12f * ui);
        GUI.Label(
            new Rect(panel.x, panel.yMax - 30f * ui, panel.width, 24f * ui),
            "LEFT CLICK use    RIGHT CLICK switch    E put away",
            cardTitleStyle);
    }

    private void DrawCardOption(Rect rect, string title, string detail, bool selected, float ui)
    {
        Color purple = CardFx.SoulPurple;
        FillRect(rect, selected ? new Color(purple.r, purple.g, purple.b, 0.55f) : new Color(1f, 1f, 1f, 0.07f));
        if (selected)
            Frame(rect, Color.white, 2f);

        cardTextStyle.fontSize = Mathf.RoundToInt(17f * ui);
        GUI.Label(new Rect(rect.x + 10f * ui, rect.y + 2f * ui, rect.width - 20f * ui, 24f * ui), title, cardTextStyle);

        cardTextStyle.fontSize = Mathf.RoundToInt(12f * ui);
        GUI.Label(new Rect(rect.x + 10f * ui, rect.y + 26f * ui, rect.width - 20f * ui, 24f * ui), "<color=#d0d0d0>" + detail + "</color>", cardTextStyle);
    }

    private void DrawArenaBanner()
    {
        if (Time.time >= arenaHudUntil)
            return;

        EnsureCardStyles();

        float ui = Mathf.Clamp(Screen.height / 720f, 0.7f, 2f);
        bannerStyle.fontSize = Mathf.RoundToInt(34f * ui);
        GUI.Label(
            new Rect(0f, 70f * ui, Screen.width, 50f * ui),
            "<color=#ff4057>HOUSE OF CARDS</color>   " + Mathf.CeilToInt(arenaHudUntil - Time.time),
            bannerStyle);

        bannerStyle.fontSize = Mathf.RoundToInt(16f * ui);
        GUI.Label(
            new Rect(0f, 118f * ui, Screen.width, 26f * ui),
            arenaHudCaster ? "ALL IN - win the duel" : "Survive until the cards are back on the table",
            bannerStyle);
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
