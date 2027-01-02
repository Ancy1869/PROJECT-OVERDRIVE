using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Server-authoritative hitscan weapon with magazine, reserve ammo, reload and up to two weapons.
///
///  - Left click fires a ray from the owning player's first-person camera (R reloads).
///  - Heroes with a second weapon switch with 1 / 2 (or the mouse wheel). Both weapons keep their
///    own ammo. Some weapons have an alt fire on the right mouse button (ThrowAll).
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
    private const float HeadStartsAbovePivot = 0.5f; // pivot = capsule centre, top = +1 m
    private const float HeadshotMultiplier = 2f;

    private const float EquipSeconds = 0.35f;
    private const float AltFireLockSeconds = 0.6f;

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
        public string Name;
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
        public WeaponAltFire AltFire;
        public int AltDamage;
        public float AltSpreadDegrees;
        public float MoveSpreadDegrees;
        public float AirSpreadDegrees;
    }

    // ---- server owned state (readable by everybody, only the server writes)
    // NetworkVariables cannot live in an array, so the two weapon slots are written out.
    private readonly NetworkVariable<int> activeSlot = new NetworkVariable<int>(0);
    private readonly NetworkVariable<int> magazine0 = new NetworkVariable<int>(0);
    private readonly NetworkVariable<int> magazine1 = new NetworkVariable<int>(0);
    private readonly NetworkVariable<int> reserve0 = new NetworkVariable<int>(0);
    private readonly NetworkVariable<int> reserve1 = new NetworkVariable<int>(0);
    private readonly NetworkVariable<bool> reloading = new NetworkVariable<bool>(false);

    // True = the hero's main weapon (slot 0) was bought. Slot 1 (the secondary) is always carried.
    private readonly NetworkVariable<bool> heroWeaponUnlocked = new NetworkVariable<bool>(false);

    private float nextServerShotTime;

    // Shots of the beat pistol: every 4th one is "the drop" and hits twice as hard.
    private readonly NetworkVariable<int> beatCount = new NetworkVariable<int>(0);
    private bool serverAmmoReady;
    private float serverReloadEndsAt;

    // ---- server side: how fast the shooter moves, estimated from the replicated position
    // (the movement itself is owner-authoritative, so the server never sees the real input).
    private Vector3 lastTrackedPosition;
    private bool trackedOnce;
    private float serverPlanarSpeed;
    private float serverAirborneUntil;

    // ---- owner side: crosshair opening (degrees), follows the current weapon spread
    private float crosshairSpread;

    // ---- owner side: spray pattern. The view follows the pattern only half way, so during a long
    // spray the bullets land above the crosshair, like in Valorant.
    private const float ViewKickShare = 0.5f;
    private int sprayShot;
    private int spraySlot = -1;
    private float sprayEndsAt;
    private Vector2 viewKick;
    private Vector2 viewKickTarget;

    // ---- owner side prediction
    private int localSlot;
    private float lastLocalSwitchTime = -10f;
    private float nextLocalShotTime;
    private readonly int[] predictedMagazine = new int[HeroDefinition.MaxWeapons];
    private float lastLocalShotTime = -10f;
    private float localReloadStart = -10f;
    private float localReloadUntil = -10f;
    private float nextDryClickTime;
    private PlayerAbilities playerAbilities;

    private GUIStyle ammoStyle;
    private GUIStyle ammoSmallStyle;
    private GUIStyle weaponNameStyle;

    private int CurrentSlot => IsMine ? localSlot : activeSlot.Value;

    private NetworkVariable<int> MagazineVar(int slot)
    {
        return slot == 1 ? magazine1 : magazine0;
    }

    private NetworkVariable<int> ReserveVar(int slot)
    {
        return slot == 1 ? reserve1 : reserve0;
    }

    /// <summary>Magazine of the weapon in hand (own prediction for the owner).</summary>
    public int Magazine => IsMine ? predictedMagazine[CurrentSlot] : MagazineVar(CurrentSlot).Value;
    public int Reserve => ReserveVar(CurrentSlot).Value;

    /// <summary>0 = primary, 1 = secondary weapon.</summary>
    public int ActiveWeaponSlot => CurrentSlot;

    /// <summary>Slot 0 = main weapon (only if bought), slot 1 = secondary (every hero has one).</summary>
    private bool SlotAvailable(int slot)
    {
        NetworkPlayerHealth health = GetComponent<NetworkPlayerHealth>();
        if (health == null || !health.HeroApplied)
            return slot == 0;

        return slot == 1 || (slot == 0 && heroWeaponUnlocked.Value);
    }

    /// <summary>Server only (ammo box): one magazine of reserve ammo back for every carried weapon.</summary>
    public void ServerResupply()
    {
        if (!IsServer || !serverAmmoReady)
            return;

        for (int slot = 0; slot < 2; slot++)
        {
            if (!SlotAvailable(slot))
                continue;

            ActiveWeapon weapon = GetWeapon(slot);
            NetworkVariable<int> res = ReserveVar(slot);
            res.Value = Mathf.Min(weapon.Reserve, res.Value + weapon.Magazine);
        }
    }

    /// <summary>Server only: the hero weapon was just bought, hand it over with full ammo.</summary>
    public void ServerUnlockHeroWeapon()
    {
        if (!IsServer)
            return;

        heroWeaponUnlocked.Value = true;
        serverAmmoReady = false; // ServerUpdateAmmo fills the new weapon next frame
    }

    private ActiveWeapon GetWeapon()
    {
        return GetWeapon(CurrentSlot);
    }

    private ActiveWeapon GetWeapon(int slot)
    {
        ActiveWeapon weapon = new ActiveWeapon
        {
            Name = "WEAPON",
            Damage = damage,
            Rate = shotsPerSecond,
            Range = range,
            Automatic = false,
            Sound = WeaponSound.Rifle,
            Magazine = magazineSize,
            Reserve = reserveAmmo,
            ReloadSeconds = reloadSeconds,
            Pellets = 1,
            SpreadDegrees = 0f,
            AltFire = WeaponAltFire.None,
            AltDamage = 0,
            AltSpreadDegrees = 0f,
            MoveSpreadDegrees = 0f,
            AirSpreadDegrees = 0f
        };

        NetworkPlayerHealth health = GetComponent<NetworkPlayerHealth>();
        if (health == null || !health.HeroApplied)
            return weapon;

        HeroDefinition hero = HeroCatalog.Get(health.HeroId);
        WeaponStats stats = slot == 0 ? hero.Weapon
            : hero.HasSecondaryWeapon ? hero.SecondaryWeapon : HeroCatalog.Sidearm;
        weapon.Name = stats.Name;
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
        weapon.AltFire = stats.AltFire;
        weapon.AltDamage = stats.AltDamage;
        weapon.AltSpreadDegrees = stats.AltSpreadDegrees;
        weapon.MoveSpreadDegrees = stats.MoveSpreadDegrees;
        weapon.AirSpreadDegrees = stats.AirSpreadDegrees;
        return weapon;
    }

    // ------------------------------------------------------------------ lifecycle

    /// <summary>The own player (a training dummy is owned by the host too, but is nobody's).</summary>
    private bool IsMine => IsOwner && !TrainingDummy.Is(this);

    public override void OnNetworkSpawn()
    {
        localSlot = activeSlot.Value;
        predictedMagazine[0] = magazine0.Value;
        predictedMagazine[1] = magazine1.Value;

        magazine0.OnValueChanged += OnMagazine0Changed;
        magazine1.OnValueChanged += OnMagazine1Changed;
        reloading.OnValueChanged += OnReloadingChanged;
    }

    public override void OnNetworkDespawn()
    {
        magazine0.OnValueChanged -= OnMagazine0Changed;
        magazine1.OnValueChanged -= OnMagazine1Changed;
        reloading.OnValueChanged -= OnReloadingChanged;
    }

    private void OnMagazine0Changed(int previousValue, int newValue)
    {
        HandleMagazineChanged(0, newValue);
    }

    private void OnMagazine1Changed(int previousValue, int newValue)
    {
        HandleMagazineChanged(1, newValue);
    }

    private void HandleMagazineChanged(int slot, int newValue)
    {
        // Do not let an older server value overwrite shots that are still on their way.
        if (IsMine && (Time.time - lastLocalShotTime > 0.4f || newValue > predictedMagazine[slot]))
            predictedMagazine[slot] = newValue;
    }

    private void OnReloadingChanged(bool previousValue, bool newValue)
    {
        if (!IsMine)
        {
            // Other players: just the reload animation.
            if (newValue)
                NotifyModel(false);

            return;
        }

        if (newValue)
        {
            // Reload started by the server (magazine ran empty): show it too.
            if (Time.time >= localReloadUntil)
            {
                ActiveWeapon weapon = GetWeapon();
                localReloadStart = Time.time;
                localReloadUntil = Time.time + weapon.ReloadSeconds + 0.1f;
                WeaponAudio.PlayReload();
                NotifyModel(false);
            }
        }
        else
        {
            localReloadUntil = -10f;
            int slot = CurrentSlot;
            predictedMagazine[slot] = MagazineVar(slot).Value;
        }
    }

    private bool IsReloadingLocal => reloading.Value || Time.time < localReloadUntil;

    private void Update()
    {
        if (!IsSpawned)
            return;

        if (IsServer)
        {
            ServerUpdateAmmo();
            ServerTrackMovement();
        }

        if (IsMine)
        {
            // The server is the boss: if it never accepted a weapon switch, follow it again.
            if (Time.time - lastLocalSwitchTime > 0.6f && localSlot != activeSlot.Value)
                localSlot = activeSlot.Value;

            OwnerInput();
            UpdateCrosshair();
            UpdateViewKick();
        }
    }

    // ------------------------------------------------------------------ movement spread

    /// <summary>Server only: speed of the shooter, smoothed over ~70 ms.</summary>
    private void ServerTrackMovement()
    {
        float deltaTime = Time.deltaTime;
        if (deltaTime <= 0f)
            return;

        Vector3 position = transform.position;
        if (!trackedOnce)
        {
            lastTrackedPosition = position;
            trackedOnce = true;
            return;
        }

        Vector3 delta = position - lastTrackedPosition;
        lastTrackedPosition = position;

        // A teleport or a respawn is not running: ignore jumps of more than 2 m in one frame.
        if (delta.sqrMagnitude > 4f)
        {
            serverPlanarSpeed = 0f;
            return;
        }

        float planar = new Vector2(delta.x, delta.z).magnitude / deltaTime;
        float vertical = delta.y / deltaTime;

        float blend = 1f - Mathf.Exp(-14f * deltaTime);
        serverPlanarSpeed = Mathf.Lerp(serverPlanarSpeed, planar, blend);

        // Jumping or falling: stays "in the air" a moment longer so the apex of a jump
        // (where the vertical speed is almost zero) does not give a free accurate shot.
        if (Mathf.Abs(vertical) > 2f)
            serverAirborneUntil = Time.time + 0.2f;
    }

    /// <summary>Server only: cone half angle of the next shot of this weapon.</summary>
    private float ServerSpreadFor(ActiveWeapon weapon)
    {
        if (weapon.MoveSpreadDegrees <= 0f && weapon.AirSpreadDegrees <= 0f)
            return weapon.SpreadDegrees;

        NetworkFirstPersonController controller = GetComponent<NetworkFirstPersonController>();
        float reference = controller != null ? controller.BaseMoveSpeed * 0.9f : 5f;
        float moveFactor = Mathf.Clamp01(serverPlanarSpeed / Mathf.Max(0.1f, reference));

        return ComputeSpread(weapon, moveFactor, Time.time < serverAirborneUntil);
    }

    private static float ComputeSpread(ActiveWeapon weapon, float moveFactor, bool airborne)
    {
        float spread = weapon.SpreadDegrees + weapon.MoveSpreadDegrees * moveFactor;
        if (airborne)
            spread += weapon.AirSpreadDegrees;

        return spread;
    }

    /// <summary>Owner side: spread of the weapon in hand for the crosshair (uses the real movement).</summary>
    private float LocalSpreadDegrees(ActiveWeapon weapon)
    {
        NetworkFirstPersonController controller = GetComponent<NetworkFirstPersonController>();
        if (controller == null)
            return weapon.SpreadDegrees;

        float reference = controller.BaseMoveSpeed * 0.9f;
        float moveFactor = Mathf.Clamp01(controller.PlanarSpeed / Mathf.Max(0.1f, reference));
        return ComputeSpread(weapon, moveFactor, controller.IsAirborne);
    }

    private void UpdateCrosshair()
    {
        float target = LocalSpreadDegrees(GetWeapon(localSlot));

        // Opens quickly, closes a little slower (the same feel as the shot spread).
        float speed = target > crosshairSpread ? 60f : 30f;
        crosshairSpread = Mathf.MoveTowards(crosshairSpread, target, speed * Time.deltaTime);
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

            // Free practice (waiting for players) and scenes without a match give the hero weapon.
            MatchManager match = MatchManager.Instance;
            if (match == null || match.Phase == MatchPhase.Waiting)
                heroWeaponUnlocked.Value = true;
            else if (LoadoutManager.Instance != null && LoadoutManager.Instance.ServerTakeWeaponIntoLife(OwnerClientId))
                heroWeaponUnlocked.Value = true;

            for (int slot = 0; slot < HeroDefinition.MaxWeapons; slot++)
            {
                bool carried = SlotAvailable(slot);
                ActiveWeapon carriedWeapon = GetWeapon(slot);
                MagazineVar(slot).Value = carried ? carriedWeapon.Magazine : 0;
                ReserveVar(slot).Value = carried ? carriedWeapon.Reserve : 0;
            }

            activeSlot.Value = SlotAvailable(0) ? 0 : 1;
            reloading.Value = false;
            serverAmmoReady = true;
            return;
        }

        if (reloading.Value && Time.time >= serverReloadEndsAt)
        {
            int slot = activeSlot.Value;
            ActiveWeapon weapon = GetWeapon(slot);
            NetworkVariable<int> mag = MagazineVar(slot);
            NetworkVariable<int> res = ReserveVar(slot);

            int needed = weapon.Magazine - mag.Value;
            int taken = Mathf.Min(needed, res.Value);
            mag.Value += taken;
            res.Value -= taken;
            reloading.Value = false;
        }
    }

    private void ServerStartReload()
    {
        if (!serverAmmoReady || reloading.Value)
            return;

        int slot = activeSlot.Value;
        ActiveWeapon weapon = GetWeapon(slot);
        if (MagazineVar(slot).Value >= weapon.Magazine || ReserveVar(slot).Value <= 0)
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

    [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable)]
    private void SwitchWeaponRpc(int slot)
    {
        if (!IsServer || !IsSpawned || !serverAmmoReady)
            return;

        if (!SlotAvailable(slot))
            return;

        if (activeSlot.Value == slot)
            return;

        activeSlot.Value = slot;
        reloading.Value = false; // switching cancels a running reload
        nextServerShotTime = Mathf.Max(nextServerShotTime, Time.time + EquipSeconds);
    }

    // ----------------------------------------------------------------- owner input

    private void OwnerSwitch(int slot)
    {
        if (slot == localSlot)
            return;

        if (!SlotAvailable(slot))
            return;

        localSlot = slot;
        lastLocalSwitchTime = Time.time;
        localReloadUntil = -10f;
        nextLocalShotTime = Mathf.Max(nextLocalShotTime, Time.time + EquipSeconds);
        SwitchWeaponRpc(slot);
    }

    private void OwnerInput()
    {
        if (Mouse.current == null || Keyboard.current == null)
            return;

        if (Cursor.lockState != CursorLockMode.Locked)
            return;

        // No shooting (and no gunshot sound) during the countdown / after the round.
        if (!MatchManager.CombatAllowed)
            return;

        if (playerAbilities == null)
            playerAbilities = GetComponent<PlayerAbilities>();

        // Weapon switch: 1 / 2 or mouse wheel.
        if (Keyboard.current.digit1Key.wasPressedThisFrame)
            OwnerSwitch(0);
        else if (Keyboard.current.digit2Key.wasPressedThisFrame)
            OwnerSwitch(1);
        else if (Mathf.Abs(Mouse.current.scroll.ReadValue().y) > 0.1f)
            OwnerSwitch(localSlot == 0 ? 1 : 0);

        ActiveWeapon weapon = GetWeapon(localSlot);

        if (Keyboard.current.rKey.wasPressedThisFrame)
            RequestReload(weapon);

        // A held card (Soul Card) uses the mouse buttons for itself.
        if (playerAbilities != null && playerAbilities.BlocksWeaponInput)
            return;

        bool altFire = weapon.AltFire == WeaponAltFire.ThrowAll && Mouse.current.rightButton.wasPressedThisFrame;

        // Automatic weapons fire while the button is held, others once per click.
        bool wantsToFire = altFire || (weapon.Automatic
            ? Mouse.current.leftButton.isPressed
            : Mouse.current.leftButton.wasPressedThisFrame);

        if (!wantsToFire || Time.time < nextLocalShotTime)
            return;

        if (IsReloadingLocal)
            return;

        int slot = localSlot;
        if (predictedMagazine[slot] <= 0)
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

        float rateMultiplier = playerAbilities != null ? playerAbilities.FireRateMultiplier : 1f;
        float interval = altFire ? AltFireLockSeconds : 1f / (Mathf.Max(0.01f, weapon.Rate) * rateMultiplier);

        nextLocalShotTime = Time.time + interval;
        lastLocalShotTime = Time.time;
        if (!IsMelee(weapon.Sound))
            predictedMagazine[slot] = altFire ? 0 : predictedMagazine[slot] - 1;

        // The shooter hears the shot immediately, without waiting for the server.
        WeaponAudio.PlayLocal(weapon.Sound);
        NotifyModel(true);

        // The camera already contains the recoil: aim from the mouse direction plus the pattern.
        Vector3 aim = playerCamera.transform.forward;
        NetworkFirstPersonController controller = GetComponent<NetworkFirstPersonController>();
        if (controller != null)
            aim = controller.AimDirection(NextSprayOffset(weapon, slot, interval));

        FireRpc(playerCamera.transform.position, aim, altFire);

        // Last bullet gone: the server starts the reload as well, show it right away.
        if (predictedMagazine[slot] <= 0)
            RequestReload(weapon);
    }

    /// <summary>Offset of this shot from the aim, and moves the spray one step on.</summary>
    private Vector2 NextSprayOffset(ActiveWeapon weapon, int slot, float interval)
    {
        if (!SprayPattern.AppliesTo(weapon.Sound, weapon.Automatic))
            return Vector2.zero;

        // Letting go of the trigger for a moment (or switching weapons) starts over.
        if (slot != spraySlot || Time.time > sprayEndsAt)
            sprayShot = 0;

        spraySlot = slot;
        sprayEndsAt = Time.time + interval + 0.18f;

        Vector2 offset = SprayPattern.Offset(weapon.Sound, sprayShot);
        sprayShot++;
        viewKickTarget = offset * ViewKickShare;
        return offset;
    }

    private void UpdateViewKick()
    {
        bool spraying = Time.time <= sprayEndsAt && localSlot == spraySlot;
        if (!spraying)
            viewKickTarget = Vector2.zero;

        viewKick = Vector2.MoveTowards(viewKick, viewKickTarget, (spraying ? 30f : 14f) * Time.deltaTime);

        NetworkFirstPersonController controller = GetComponent<NetworkFirstPersonController>();
        if (controller != null)
            controller.SetViewKick(viewKick);
    }

    private void RequestReload(ActiveWeapon weapon)
    {
        int slot = localSlot;
        if (IsReloadingLocal || predictedMagazine[slot] >= weapon.Magazine || ReserveVar(slot).Value <= 0)
            return;

        localReloadStart = Time.time;
        localReloadUntil = Time.time + weapon.ReloadSeconds + 0.1f;
        WeaponAudio.PlayReload();
        NotifyModel(false);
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
        NotifyModel(true);
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Unreliable)]
    private void ChainLashRpc(Vector3 from, Vector3 to)
    {
        if (!Application.isBatchMode)
            ChainVisuals.Chain(transform, from, to, 0.15f);
    }

    /// <summary>Tells the hero model (if any) to play the fire / reload animation.</summary>
    private void NotifyModel(bool fire)
    {
        if (fire && TryGetComponent(out PlayerAbilities swinger))
            swinger.NotifySwing();

        HeroModelBinder binder = GetComponent<HeroModelBinder>();
        if (binder == null)
            return;

        if (fire)
            binder.NotifyFire();
        else
            binder.NotifyReload();
    }

    [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable)]
    private void FireRpc(Vector3 shotOrigin, Vector3 shotDirection, bool altFire)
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

        int slot = activeSlot.Value;
        ActiveWeapon weapon = GetWeapon(slot);
        NetworkVariable<int> mag = MagazineVar(slot);

        // Reloading or empty: no shot (an empty magazine starts the reload).
        if (reloading.Value)
            return;

        if (mag.Value <= 0)
        {
            ServerStartReload();
            return;
        }

        bool throwAll = altFire && weapon.AltFire == WeaponAltFire.ThrowAll;

        PlayerAbilities shooterAbilities = GetComponent<PlayerAbilities>();
        float rateMultiplier = shooterAbilities != null ? shooterAbilities.FireRateMultiplier : 1f;

        // Automatic weapons get a little tolerance so network jitter does not eat shots.
        float shotInterval = throwAll
            ? AltFireLockSeconds * 0.85f
            : 1f / (Mathf.Max(0.01f, weapon.Rate) * rateMultiplier) * (weapon.Automatic ? 0.85f : 1f);
        if (Time.time < nextServerShotTime)
            return;

        nextServerShotTime = Time.time + shotInterval;

        int pellets = throwAll ? mag.Value : Mathf.Max(1, weapon.Pellets);
        int pelletDamage = throwAll ? weapon.AltDamage : weapon.Damage;
        // Throwing cards stay accurate; bullet weapons open up while running or jumping.
        float spread = throwAll ? (pellets > 1 ? weapon.AltSpreadDegrees : 0f) : ServerSpreadFor(weapon);

        if (!IsMelee(weapon.Sound))
            mag.Value = throwAll ? 0 : mag.Value - 1;
        shotDirection.Normalize();

        // Everybody else hears the shot where the shooter stands.
        ShotFiredRpc(shotOrigin, weapon.Sound);

        NetworkPlayerHealth shooterHealth = GetComponent<NetworkPlayerHealth>();

        // Damage buffs: team buff from held capture zones x personal ability buff (1 = none).
        float damageMultiplier = shooterHealth != null ? CaptureZone.GetDamageMultiplier(shooterHealth.Team) : 1f;
        if (shooterAbilities != null)
            damageMultiplier *= shooterAbilities.DamageMultiplier;

        if (weapon.Sound == WeaponSound.Beat)
        {
            beatCount.Value++;
            if (beatCount.Value % 4 == 0)
                damageMultiplier *= 2f;
        }

        // A sword swing is a flat fan of short rays; every enemy in it is hit once.
        bool sword = weapon.Sound == WeaponSound.Sword;
        if (sword)
            pellets = SwingAngles.Length;

        // Every pellet is its own ray; damage is summed up per target and applied once.
        List<NetworkPlayerHealth> targets = new List<NetworkPlayerHealth>();
        List<float> targetDamage = new List<float>();

        int shooterTeam = shooterHealth != null ? shooterHealth.Team : -1;
        bool cardShot = false;

        // Where bullets hit the map (thrown cards leave no holes).
        List<Vector3> impactPoints = new List<Vector3>();
        List<Vector3> impactNormals = new List<Vector3>();

        bool anyHeadshot = false;

        for (int pellet = 0; pellet < pellets; pellet++)
        {
            Vector3 direction = sword
                ? Quaternion.AngleAxis(SwingAngles[pellet], Vector3.up) * shotDirection
                : pellets > 1 || spread > 0f
                    ? ApplySpread(shotDirection, spread)
                    : shotDirection;

            // Only the middle of a swing hits objects, otherwise they would take the damage 5 times.
            bool hitsObjects = !sword || pellet == 0;

            NetworkPlayerHealth hit = RaycastTarget(shotOrigin, direction, weapon.Range, shooterHealth,
                out float blockDistance, out bool hitWorld, out RaycastHit surface);

            // Dead Man's Hand cards can be shot down. A card in front of the first wall / player
            // takes the pellet.
            if (hitsObjects && DeadMansHandServer.TryShootCard(shotOrigin, direction, blockDistance, shooterTeam))
            {
                cardShot = true;
                continue;
            }

            // Build sockets can be shot: that takes them over or destroys the enemy gadget.
            if (hitsObjects && MatchManager.Instance != null && MatchManager.Instance.ServerShootSocket(
                shotOrigin, direction, blockDistance, shooterTeam, pelletDamage * damageMultiplier))
            {
                cardShot = true; // also confirms the hit to the shooter
                continue;
            }

            // Breakable walls take the damage; no hole is left on them.
            bool wallShot = hitsObjects && hitWorld && MatchManager.Instance != null
                && MatchManager.Instance.ServerShootWall(surface.collider, pelletDamage * damageMultiplier);

            // The chain lashes out as far as it got; it leaves no holes.
            if (weapon.Sound == WeaponSound.Chain)
                ChainLashRpc(shotOrigin - Vector3.up * 0.35f, shotOrigin + direction * blockDistance);
            else if (hitWorld && !wallShot && !sword)
            {
                impactPoints.Add(surface.point);
                impactNormals.Add(surface.normal);
            }

            if (hit == null)
                continue;

            if (sword && targets.Contains(hit))
                continue;

            // The top of the capsule is the head.
            bool head = !sword && surface.point.y - hit.transform.position.y > HeadStartsAbovePivot;
            float headFactor = head ? HeadshotMultiplier : 1f;
            anyHeadshot |= head;

            int index = targets.IndexOf(hit);
            if (index < 0)
            {
                targets.Add(hit);
                targetDamage.Add(pelletDamage * damageMultiplier * headFactor);
            }
            else
            {
                targetDamage[index] += pelletDamage * damageMultiplier * headFactor;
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
            Vector3 victimPosition = targetHealth.transform.position;

            if (!targetHealth.TryApplyDamage(finalDamage, out bool targetEliminated, OwnerClientId))
                continue;

            anyHit = true;

            if (targetEliminated)
            {
                anyKill = true;
                if (LoadoutManager.Instance != null)
                    LoadoutManager.Instance.ServerRegisterKill(OwnerClientId, victimClientId, victimPosition);
            }
        }

        if (impactPoints.Count > 0)
            BulletImpactRpc(impactPoints.ToArray(), impactNormals.ToArray(), weapon.Sound == WeaponSound.Card);

        if (anyHit || cardShot)
            ConfirmHitRpc(anyKill, anyHeadshot);

        // Last bullet fired: reload automatically.
        if (mag.Value <= 0)
            ServerStartReload();
    }

    /// <summary>
    /// Nearest enemy player hit by the ray (null for walls, friends and the shooter).
    /// blockDistance is how far the ray got: the first wall or player in the way, or maxDistance.
    /// </summary>
    private NetworkPlayerHealth RaycastTarget(
        Vector3 origin,
        Vector3 direction,
        float maxDistance,
        NetworkPlayerHealth shooterHealth,
        out float blockDistance,
        out bool hitWorld,
        out RaycastHit surface)
    {
        blockDistance = maxDistance;
        hitWorld = false;
        surface = default;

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

        blockDistance = nearestDistance;
        surface = nearestHit;
        hitWorld = nearestHit.collider.GetComponentInParent<NetworkObject>() == null;

        NetworkPlayerHealth targetHealth = nearestHit.collider.GetComponentInParent<NetworkPlayerHealth>();
        if (targetHealth == null || targetHealth == shooterHealth)
            return null;

        // No friendly fire.
        if (shooterHealth != null && shooterHealth.Team >= 0 && shooterHealth.Team == targetHealth.Team)
            return null;

        return targetHealth;
    }

    private static readonly float[] SwingAngles = { 0f, -18f, 18f, -36f, 36f };

    /// <summary>Melee weapons use no ammo.</summary>
    private static bool IsMelee(WeaponSound sound) => sound == WeaponSound.Chain || sound == WeaponSound.Sword;

    private static Vector3 ApplySpread(Vector3 direction, float spreadDegrees)
    {
        if (spreadDegrees <= 0f)
            return direction;

        Vector2 circle = Random.insideUnitCircle * Mathf.Tan(spreadDegrees * Mathf.Deg2Rad);
        Quaternion look = Quaternion.LookRotation(direction);
        return (look * new Vector3(circle.x, circle.y, 1f)).normalized;
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Unreliable)]
    private void BulletImpactRpc(Vector3[] points, Vector3[] normals, bool cards)
    {
        for (int i = 0; i < points.Length && i < normals.Length; i++)
        {
            if (cards)
                BulletHoles.AddCardSlit(points[i], normals[i]);
            else
                BulletHoles.Add(points[i], normals[i]);
        }
    }

    /// <summary>
    /// Sent by the server to the shooter only, after the server confirmed the hit.
    /// </summary>
    [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
    private void ConfirmHitRpc(bool targetEliminated, bool headshot)
    {
        if (targetEliminated)
            CombatFeedback.PlayKillConfirm();
        else if (headshot)
            CombatFeedback.PlayHeadshotConfirm();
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
        if (!IsMine || !IsSpawned || Cursor.lockState != CursorLockMode.Locked)
            return;

        DrawCrosshair();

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

            weaponNameStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.LowerRight,
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                richText = true
            };
        }

        int slot = localSlot;
        ActiveWeapon weapon = GetWeapon(slot);
        int magazineNow = predictedMagazine[slot];
        int reserveNow = ReserveVar(slot).Value;

        bool low = magazineNow <= Mathf.Max(1, weapon.Magazine / 4);
        string color = magazineNow <= 0 ? "#ff3030" : low ? "#ffb020" : "#ffffff";

        Rect area = new Rect(Screen.width - 330f, Screen.height - 130f, 310f, 60f);
        Color previousHudColor = GUI.color;
        Rect ammoPanel = new Rect(Screen.width - 342f, Screen.height - 142f, 326f, 112f);
        GUI.color = new Color(0.012f, 0.012f, 0.018f, 0.86f);
        GUI.DrawTexture(ammoPanel, Texture2D.whiteTexture);
        GUI.color = new Color(1f, 0.13f, 0.2f, 1f);
        GUI.DrawTexture(new Rect(ammoPanel.x + ammoPanel.width - 3f, ammoPanel.y, 3f, ammoPanel.height), Texture2D.whiteTexture);
        GUI.color = Color.white;
        if (!IsMelee(GetWeapon(slot).Sound))
            GUI.Label(area, "<color=" + color + ">" + magazineNow + "</color>  <size=22>/ " + reserveNow + "</size>", ammoStyle);

        string line;
        if (IsReloadingLocal)
        {
            float progress = Mathf.Clamp01((Time.time - localReloadStart) / Mathf.Max(0.1f, weapon.ReloadSeconds));
            line = "RELOADING  " + Mathf.RoundToInt(progress * 100f) + "%";
        }
        else if (magazineNow <= 0 && reserveNow <= 0)
        {
            line = "<color=#ff3030>NO AMMO</color>";
        }
        else if (low && reserveNow > 0)
        {
            line = "<color=#ffb020>RELOAD [R]</color>";
        }
        else
        {
            line = string.Empty;
        }

        if (line.Length > 0)
            GUI.Label(new Rect(Screen.width - 330f, Screen.height - 72f, 310f, 26f), line, ammoSmallStyle);

        DrawWeaponList(slot, weapon);

        if (weapon.Sound == WeaponSound.Beat)
        {
            int step = beatCount.Value % 4;
            string beats = step == 3 ? "<color=#ff5964>DROP READY  x2</color>" : "BEAT " + new string('|', step + 1);
            GUI.Label(new Rect(Screen.width - 430f, Screen.height - 180f, 410f, 22f), beats, weaponNameStyle);
        }

        GUI.color = previousHudColor;
    }

    /// <summary>
    /// Four ticks around the centre. The gap grows with the weapon spread, so the player sees how
    /// inaccurate running or jumping makes the weapon (weapons without spread stay closed).
    /// </summary>
    private void DrawCrosshair()
    {
        float centerX = Screen.width * 0.5f;
        float centerY = Screen.height * 0.5f;

        Camera view = Camera.main;
        float fieldOfView = view != null ? Mathf.Max(30f, view.fieldOfView) : 65f;
        float pixelsPerDegree = Screen.height / fieldOfView;

        float gap = 4f + crosshairSpread * pixelsPerDegree;
        const float length = 9f;
        const float thickness = 2f;

        Color previous = GUI.color;

        // Dark outline first, white tick on top: readable on any background.
        for (int pass = 0; pass < 2; pass++)
        {
            float grow = pass == 0 ? 1f : 0f;
            GUI.color = pass == 0 ? new Color(0f, 0f, 0f, 0.55f) : new Color(1f, 1f, 1f, 0.95f);

            // up, down, left, right
            DrawTick(centerX - thickness * 0.5f - grow, centerY - gap - length - grow, thickness + grow * 2f, length + grow * 2f);
            DrawTick(centerX - thickness * 0.5f - grow, centerY + gap - grow, thickness + grow * 2f, length + grow * 2f);
            DrawTick(centerX - gap - length - grow, centerY - thickness * 0.5f - grow, length + grow * 2f, thickness + grow * 2f);
            DrawTick(centerX + gap - grow, centerY - thickness * 0.5f - grow, length + grow * 2f, thickness + grow * 2f);
        }

        GUI.color = previous;
    }

    private static void DrawTick(float x, float y, float width, float height)
    {
        GUI.DrawTexture(new Rect(x, y, width, height), Texture2D.whiteTexture);
    }

    /// <summary>Weapon names above the ammo counter.</summary>
    private void DrawWeaponList(int slot, ActiveWeapon weapon)
    {
        NetworkPlayerHealth health = GetComponent<NetworkPlayerHealth>();
        if (health == null || !health.HeroApplied)
            return;

        string list = FormatWeaponName("2", GetWeapon(1).Name, slot == 1);
        if (SlotAvailable(0))
            list = FormatWeaponName("1", GetWeapon(0).Name, slot == 0) + "    " + list;

        GUI.Label(new Rect(Screen.width - 430f, Screen.height - 158f, 410f, 22f), list, weaponNameStyle);

        if (weapon.AltFire == WeaponAltFire.ThrowAll)
        {
            GUI.Label(
                new Rect(Screen.width - 430f, Screen.height - 180f, 410f, 22f),
                "<color=#b0b0b0>RIGHT CLICK: THROW ALL</color>",
                weaponNameStyle);
        }
    }

    private static string FormatWeaponName(string key, string weaponName, bool active)
    {
        return active
            ? "<color=#ffffff>[" + key + "] " + weaponName + "</color>"
            : "<color=#808080>[" + key + "] " + weaponName + "</color>";
    }
}
