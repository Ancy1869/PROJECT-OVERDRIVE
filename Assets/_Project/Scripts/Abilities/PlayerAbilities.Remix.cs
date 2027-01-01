using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// REMIX's server logic and HUD: boombox, return beacon, mixing console with its upgrades and the
/// Dark Drop ultimate, plus the sword model. The upgrades are stored in the loadout (they survive
/// death), the NetworkVariable here only mirrors them for the running life.
/// </summary>
public sealed partial class PlayerAbilities
{
    public const int UpgradeCount = 4;
    public const int MaxUpgradeLevel = 3;

    private const int UpgradeDamage = 0;
    private const int UpgradeSpeed = 1;
    private const int UpgradeHealth = 2;
    private const int UpgradeRate = 3;
    private const int HealthPerLevel = 15;

    private const float DamagePerLevel = 0.08f;
    private const float SpeedPerLevel = 0.06f;
    private const float RatePerLevel = 0.08f;

    private const float DarkSeconds = 10f;
    private const float DarkSpeed = 1.5f;
    private const float BoomboxSeconds = 7f;
    private const float BoomboxRadius = 6f;
    private const float BeaconSeconds = 8f;
    private const float ConsoleReach = 3f;

    private static readonly string[] UpgradeNames = { "BASS", "TEMPO", "SUBWOOFER", "GAIN" };
    private static readonly string[] UpgradeTexts = { "+8% damage", "+6% speed", "+15 max health", "+8% attack speed" };
    private static readonly int[] UpgradeCosts = { 300, 500, 700 };

    private readonly NetworkVariable<int> upgradeLevels = new NetworkVariable<int>();   // 4 bits each
    private readonly NetworkVariable<bool> darkActive = new NetworkVariable<bool>();
    private readonly NetworkVariable<bool> beaconUp = new NetworkVariable<bool>();
    private readonly NetworkVariable<bool> consoleUp = new NetworkVariable<bool>();
    private readonly NetworkVariable<Vector3> consolePosition = new NetworkVariable<Vector3>();

    // server
    private bool upgradesApplied;
    private float darkUntil;
    private Vector3 beaconPosition;
    private float beaconUntil;
    private Vector3 boomboxPosition;
    private float boomboxStartsAt;
    private float boomboxUntil;
    private float nextBoomboxTick;

    // every machine
    private GameObject boomboxVisual;
    private GameObject beaconVisual;
    private GameObject consoleVisual;
    private RemixBlade blade;
    private DarkForm darkForm;
    private float darkHudUntil;
    private float beaconHudUntil;
    private GUIStyle remixStyle;

    private bool IsRemix => Health != null && Health.HeroApplied
        && HeroCatalog.Get(Health.HeroId).GetSlot(HeroKit.UltimateSlot) is DarkDropUltimate;

    public int UpgradeLevel(int upgrade) => (upgradeLevels.Value >> (upgrade * 4)) & 15;

    private float RemixSpeedFactor => (1f + SpeedPerLevel * UpgradeLevel(UpgradeSpeed)) * (darkActive.Value ? DarkSpeed : 1f);
    private float RemixRateFactor => 1f + RatePerLevel * UpgradeLevel(UpgradeRate);
    private float RemixDamageFactor => 1f + DamagePerLevel * UpgradeLevel(UpgradeDamage);

    // ------------------------------------------------------------ ability effects (server)

    public void ServerThrowBoombox()
    {
        if (!IsServer)
            return;

        Vector3 hand = transform.position + Vector3.up * EyeHeight;
        float flight = Mathf.Clamp(Vector3.Distance(hand, pendingTrapSpot) / 22f, 0.15f, 0.8f);

        boomboxPosition = pendingTrapSpot;
        boomboxStartsAt = Time.time + flight;
        boomboxUntil = boomboxStartsAt + BoomboxSeconds;
        BoomboxRpc(hand, pendingTrapSpot, flight);
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Reliable)]
    private void BoomboxRpc(Vector3 from, Vector3 to, float flight)
    {
        if (boomboxVisual != null)
            Destroy(boomboxVisual);

        boomboxVisual = RemixVisuals.Boombox(from, to, flight, BoomboxSeconds, BoomboxRadius);
    }

    public void ServerPlaceBeacon()
    {
        if (!IsServer)
            return;

        beaconPosition = transform.position;
        beaconUntil = Time.time + BeaconSeconds;
        beaconUp.Value = true;
        BeaconRpc(beaconPosition);
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Reliable)]
    private void BeaconRpc(Vector3 position)
    {
        if (beaconVisual != null)
            Destroy(beaconVisual);

        beaconVisual = RemixVisuals.Beacon(position, BeaconSeconds);
        if (IsOwner)
            beaconHudUntil = Time.time + BeaconSeconds;
    }

    /// <summary>Second press of REFRAIN: true if it brought the player back (costs no charge).</summary>
    public bool ServerReturnToBeacon()
    {
        if (!IsServer || !beaconUp.Value || IsRooted)
            return false;

        beaconUp.Value = false;
        ServerFortify(0.3f, 0.4f);
        ReturnFxRpc(transform.position, beaconPosition);
        TeleportRpc(beaconPosition, false, 0f);
        return true;
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Reliable)]
    private void ReturnFxRpc(Vector3 from, Vector3 to)
    {
        if (beaconVisual != null)
            Destroy(beaconVisual);

        beaconHudUntil = 0f;
        RemixVisuals.Streak(from, to);
    }

    public void ServerPlaceConsole()
    {
        if (!IsServer)
            return;

        // In front of the player on the floor, or right here if a wall is in the way.
        Vector3 feet = transform.position - Vector3.up;
        Vector3 ahead = transform.forward;
        if (!RaycastMap(transform.position, ahead, 1.8f, out _))
            feet += ahead * 1.4f;

        consolePosition.Value = feet;
        consoleUp.Value = true;
    }

    public void ServerDarkDrop()
    {
        if (!IsServer)
            return;

        darkUntil = Time.time + DarkSeconds;
        darkActive.Value = true;
        DarkStartRpc();
    }

    [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
    private void DarkStartRpc()
    {
        darkHudUntil = Time.time + DarkSeconds;
    }

    // ------------------------------------------------------------ upgrades

    [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable)]
    private void BuyUpgradeRpc(int upgrade)
    {
        if (!IsServer || upgrade < 0 || upgrade >= UpgradeCount || !consoleUp.Value)
            return;

        NetworkPlayerHealth health = Health;
        LoadoutManager loadout = LoadoutManager.Instance;
        if (health == null || health.CurrentHealth <= 0 || loadout == null)
            return;

        if (Vector3.Distance(transform.position, consolePosition.Value) > ConsoleReach + 2f)
            return;

        int level = loadout.ServerGetUpgrade(OwnerClientId, upgrade);
        if (level >= MaxUpgradeLevel || !loadout.ServerTryBuyUpgrade(OwnerClientId, upgrade, UpgradeCosts[level]))
            return;

        ServerMirrorUpgrades();
        if (upgrade == UpgradeHealth)
            health.ServerAddMaxHealth(HealthPerLevel);
    }

    private void ServerMirrorUpgrades()
    {
        int packed = 0;
        for (int i = 0; i < UpgradeCount; i++)
            packed |= LoadoutManager.Instance.ServerGetUpgrade(OwnerClientId, i) << (i * 4);

        upgradeLevels.Value = packed;
    }

    // ------------------------------------------------------------ per frame

    private void RemixUpdate()
    {
        if (IsServer)
            ServerUpdateRemix();

        if (Application.isBatchMode || !IsRemix)
            return;

        UpdateRemixVisuals();

        if (IsOwner)
            OwnerUpdateConsole();
    }

    private void ServerUpdateRemix()
    {
        // The hero is applied right after spawning: put the bought upgrades back on.
        if (!upgradesApplied && Health != null && Health.HeroApplied && LoadoutManager.Instance != null)
        {
            upgradesApplied = true;
            if (IsRemix)
            {
                ServerMirrorUpgrades();
                int extra = HealthPerLevel * UpgradeLevel(UpgradeHealth);
                if (extra > 0)
                    Health.ServerAddMaxHealth(extra);
            }
        }

        bool over = !MatchManager.CombatAllowed;

        if (darkActive.Value && (over || Time.time >= darkUntil))
            darkActive.Value = false;

        if (beaconUp.Value && (over || Time.time >= beaconUntil))
            beaconUp.Value = false;

        if (consoleUp.Value && over)
            consoleUp.Value = false;

        if (over)
            boomboxUntil = 0f;

        if (Time.time < boomboxStartsAt || Time.time >= boomboxUntil || Time.time < nextBoomboxTick)
            return;

        nextBoomboxTick = Time.time + 0.2f;
        NetworkPlayerHealth self = Health;
        if (self == null)
            return;

        foreach (NetworkPlayerHealth target in ServerCollectPlayers())
        {
            if (Vector3.Distance(boomboxPosition, target.transform.position - Vector3.up) > BoomboxRadius)
                continue;

            PlayerAbilities other = target.GetComponent<PlayerAbilities>();
            if (other == null)
                continue;

            if (target == self || (self.Team >= 0 && target.Team == self.Team))
                other.ServerAddSpeedBoost(1.25f, 0.4f);
            else
                other.ServerSlow(0.65f, 0.4f);
        }
    }

    private void UpdateRemixVisuals()
    {
        NetworkHitscanWeapon weapon = GetComponent<NetworkHitscanWeapon>();
        bool holdsBlade = weapon != null && weapon.ActiveWeaponSlot == 0;

        // The owner sees the blade in front of the camera, everybody else at the body.
        if (blade == null)
        {
            Camera view = Camera.main;
            if (!IsOwner)
                blade = RemixBlade.Create(transform, false);
            else if (view != null && view.transform.IsChildOf(transform))
                blade = RemixBlade.Create(view.transform, true);
        }

        if (blade != null && blade.gameObject.activeSelf != holdsBlade)
            blade.gameObject.SetActive(holdsBlade);

        if (consoleUp.Value && consoleVisual == null)
            consoleVisual = RemixVisuals.Console(consolePosition.Value);
        else if (!consoleUp.Value && consoleVisual != null)
            Destroy(consoleVisual);

        // Not tied to beaconUp: the value can arrive after the RPC that builds the beacon.
        if (beaconVisual != null && !MatchManager.CombatAllowed)
            Destroy(beaconVisual);

        if (darkActive.Value && darkForm == null)
            darkForm = DarkForm.Begin(gameObject, IsOwner);
        else if (!darkActive.Value && darkForm != null)
        {
            darkForm.End();
            darkForm = null;
            darkHudUntil = 0f;
        }
    }

    /// <summary>Called by the weapon for every shot or swing of this player.</summary>
    public void NotifySwing()
    {
        if (blade != null && blade.gameObject.activeSelf)
            blade.Swing();
    }

    private bool NearConsole => consoleUp.Value && Health != null && Health.CurrentHealth > 0
        && Vector3.Distance(transform.position, consolePosition.Value) <= ConsoleReach;

    private void OwnerUpdateConsole()
    {
        bool open = GameMenus.Current == GameMenu.Console;
        if (open && !NearConsole)
        {
            GameMenus.Close();
            return;
        }

        if (Keyboard.current == null || SettingsMenu.IsOpen || !Keyboard.current.fKey.wasPressedThisFrame)
            return;

        if (open)
            GameMenus.Close();
        else if (GameMenus.Current == GameMenu.None && NearConsole && Cursor.lockState == CursorLockMode.Locked)
            GameMenus.Open(GameMenu.Console);
    }

    private void RemixCleanup()
    {
        if (boomboxVisual != null) Destroy(boomboxVisual);
        if (beaconVisual != null) Destroy(beaconVisual);
        if (consoleVisual != null) Destroy(consoleVisual);
        if (blade != null) Destroy(blade.gameObject);
        if (darkForm != null) darkForm.End();

        if (IsOwner && GameMenus.Current == GameMenu.Console)
            GameMenus.Close();
    }

    // ------------------------------------------------------------ HUD

    private void DrawRemixHud()
    {
        if (!IsRemix)
            return;

        if (remixStyle == null)
            remixStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 18, fontStyle = FontStyle.Bold };

        float line = Screen.height * 0.66f;
        if (Time.time < darkHudUntil)
            GUI.Label(new Rect(0f, line, Screen.width, 26f), "DARK DROP  " + Mathf.CeilToInt(darkHudUntil - Time.time) + "s", remixStyle);
        if (Time.time < beaconHudUntil)
            GUI.Label(new Rect(0f, line + 26f, Screen.width, 26f), "E: BACK TO BEACON  " + Mathf.CeilToInt(beaconHudUntil - Time.time) + "s", remixStyle);
        if (NearConsole && GameMenus.Current == GameMenu.None)
            GUI.Label(new Rect(0f, line + 52f, Screen.width, 26f), "F: MIX CONSOLE", remixStyle);

        if (GameMenus.Current == GameMenu.Console && !SettingsMenu.IsOpen)
            DrawConsoleMenu();
    }

    private void DrawConsoleMenu()
    {
        const float width = 460f;
        const float row = 58f;
        float height = 110f + UpgradeCount * row;
        Rect panel = new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height);

        Color previous = GUI.color;
        GUI.color = new Color(0.03f, 0.07f, 0.08f, 0.94f);
        GUI.DrawTexture(panel, Texture2D.whiteTexture);
        GUI.color = previous;

        int credits = LoadoutManager.Instance != null ? LoadoutManager.Instance.LocalCredits : 0;
        GUI.Label(new Rect(panel.x, panel.y + 10f, width, 30f), "MIX CONSOLE   -   " + credits + " CREDITS", remixStyle);

        for (int i = 0; i < UpgradeCount; i++)
        {
            int level = UpgradeLevel(i);
            bool maxed = level >= MaxUpgradeLevel;
            Rect button = new Rect(panel.x + 20f, panel.y + 50f + i * row, width - 40f, row - 8f);
            string label = UpgradeNames[i] + "  " + UpgradeTexts[i] + "    " + level + "/" + MaxUpgradeLevel
                + "    " + (maxed ? "MAX" : UpgradeCosts[level] + " C");

            bool enabled = GUI.enabled;
            GUI.enabled = !maxed && credits >= UpgradeCosts[Mathf.Min(level, MaxUpgradeLevel - 1)];
            if (GUI.Button(button, label))
                BuyUpgradeRpc(i);
            GUI.enabled = enabled;
        }

        if (GUI.Button(new Rect(panel.x + 160f, panel.yMax - 46f, width - 320f, 32f), "CLOSE"))
            GameMenus.Close();
    }
}
