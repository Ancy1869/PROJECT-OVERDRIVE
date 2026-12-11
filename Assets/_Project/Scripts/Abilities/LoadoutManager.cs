using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Server-side per-player state. Survives death and respawn.</summary>
public sealed class PlayerLoadout
{
    public int heroId = HeroCatalog.DefaultHeroId;
    public int credits;
    public int ultPoints;
    public readonly int[] charges = new int[HeroKit.AbilityCount];
}

/// <summary>
/// One object with NetworkObject + LoadoutManager per scene (next to the MatchManager).
///
///  - Hero: every player picks a hero (H). The pick is validated on the server and applied
///    to the player object (health, speed, weapon, ability kit) on the next spawn.
///  - Abilities: every player gets the hero's default charges back at the start of each round.
///    More charges (up to the max) can be bought with credits, while dead or during the
///    round countdown (and while waiting for players).
///  - Credits: start amount per match, bonus after every round (win / loss),
///    bonus per kill and a smaller one per death.
///  - Ultimate: charged by kills and deaths (like Valorant), kept across rounds.
///
/// All values are server-authoritative. The owning client only gets a copy for the HUD.
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public sealed class LoadoutManager : NetworkBehaviour
{
    public static LoadoutManager Instance { get; private set; }

    [Header("Economy")]
    [SerializeField, Min(0)] private int startCredits = 300;
    [SerializeField, Min(0)] private int roundWinCredits = 800;
    [SerializeField, Min(0)] private int roundLossCredits = 600;
    [SerializeField, Min(0)] private int killCredits = 200;
    [SerializeField, Min(0)] private int deathCredits = 100;
    [SerializeField, Min(0)] private int maxCredits = 5000;

    [Header("Ultimate")]
    [SerializeField, Min(1)] private int ultPointsRequired = 8;
    [SerializeField, Min(0)] private int ultPointsPerKill = 2;
    [SerializeField, Min(0)] private int ultPointsPerDeath = 1;

    // ---- server
    private readonly Dictionary<ulong, PlayerLoadout> loadouts = new Dictionary<ulong, PlayerLoadout>();

    // ---- local copy of this machine's own loadout (HUD / menus)
    private int localHeroId = HeroCatalog.DefaultHeroId;
    private int localCredits;
    private int localUltPoints;
    private readonly int[] localCharges = new int[HeroKit.AbilityCount];
    private bool buyMenuToggled;
    private bool heroMenuOpen;
    private bool heroMenuAutoOpened;

    private GUIStyle smallStyle;
    private GUIStyle rightStyle;
    private GUIStyle titleStyle;
    private GUIStyle rowStyle;
    private GUIStyle smallRightStyle;
    private GUIStyle smallLeftStyle;

    // ------------------------------------------------------------------ lifecycle

    public override void OnNetworkSpawn()
    {
        Instance = this;

        // Defaults for the HUD until the first sync arrives.
        for (int i = 0; i < HeroKit.AbilityCount; i++)
            localCharges[i] = HeroCatalog.GetAbility(localHeroId, i).DefaultCharges;
        localCredits = startCredits;

        if (!IsServer)
            return;

        NetworkManager.OnClientConnectedCallback += HandleClientConnected;
        NetworkManager.OnClientDisconnectCallback += HandleClientDisconnected;

        foreach (ulong clientId in new List<ulong>(NetworkManager.ConnectedClientsIds))
            HandleClientConnected(clientId);
    }

    public override void OnNetworkDespawn()
    {
        if (Instance == this)
            Instance = null;

        if (IsServer && NetworkManager != null)
        {
            NetworkManager.OnClientConnectedCallback -= HandleClientConnected;
            NetworkManager.OnClientDisconnectCallback -= HandleClientDisconnected;
        }

        loadouts.Clear();
    }

    private void HandleClientConnected(ulong clientId)
    {
        GetOrCreate(clientId);
        ServerSync(clientId);
    }

    private void HandleClientDisconnected(ulong clientId)
    {
        loadouts.Remove(clientId);
    }

    private PlayerLoadout GetOrCreate(ulong clientId)
    {
        if (loadouts.TryGetValue(clientId, out PlayerLoadout existing))
            return existing;

        PlayerLoadout created = new PlayerLoadout { credits = startCredits };
        ApplyDefaultCharges(created);

        loadouts[clientId] = created;
        return created;
    }

    private static void ApplyDefaultCharges(PlayerLoadout loadout)
    {
        for (int i = 0; i < HeroKit.AbilityCount; i++)
            loadout.charges[i] = HeroCatalog.GetAbility(loadout.heroId, i).DefaultCharges;
    }

    // ------------------------------------------------- hooks (called by the server)

    /// <summary>Hero a player will spawn as (default hero if unknown).</summary>
    public int ServerGetHeroId(ulong clientId)
    {
        return GetOrCreate(clientId).heroId;
    }

    /// <summary>New match: fresh credits, default charges, empty ultimate. Hero choice is kept.</summary>
    public void ServerResetMatch()
    {
        if (!IsServer)
            return;

        foreach (PlayerLoadout loadout in loadouts.Values)
        {
            loadout.credits = startCredits;
            loadout.ultPoints = 0;
            ApplyDefaultCharges(loadout);
        }

        ServerSyncAll();
    }

    /// <summary>New round: abilities recharge to their default charges (bought extras stay).</summary>
    public void ServerBeginRound()
    {
        if (!IsServer)
            return;

        foreach (PlayerLoadout loadout in loadouts.Values)
        {
            for (int i = 0; i < HeroKit.AbilityCount; i++)
            {
                int defaultCharges = HeroCatalog.GetAbility(loadout.heroId, i).DefaultCharges;
                loadout.charges[i] = Mathf.Max(loadout.charges[i], defaultCharges);
            }
        }

        ServerSyncAll();
    }

    /// <summary>Round over: credit bonus for winners and losers (draw counts as loss for both).</summary>
    public void ServerAwardRound(int winnerTeam)
    {
        if (!IsServer || MatchManager.Instance == null)
            return;

        foreach (KeyValuePair<ulong, PlayerLoadout> entry in loadouts)
        {
            int team = MatchManager.Instance.ServerGetTeam(entry.Key);
            if (team < 0)
                continue;

            int bonus = team == winnerTeam ? roundWinCredits : roundLossCredits;
            entry.Value.credits = Mathf.Min(maxCredits, entry.Value.credits + bonus);
        }

        ServerSyncAll();
    }

    /// <summary>A player killed another player: credits + ult points for the killer, death rewards for the victim.</summary>
    public void ServerRegisterKill(ulong killerClientId, ulong victimClientId)
    {
        if (!IsServer)
            return;

        PlayerLoadout killer = GetOrCreate(killerClientId);
        killer.credits = Mathf.Min(maxCredits, killer.credits + killCredits);
        killer.ultPoints = Mathf.Min(ultPointsRequired, killer.ultPoints + ultPointsPerKill);
        ServerSync(killerClientId);

        ServerRegisterDeath(victimClientId);
    }

    /// <summary>A player died (also used for deaths without a killer, e.g. the zone).</summary>
    public void ServerRegisterDeath(ulong victimClientId)
    {
        if (!IsServer)
            return;

        PlayerLoadout victim = GetOrCreate(victimClientId);
        victim.credits = Mathf.Min(maxCredits, victim.credits + deathCredits);
        victim.ultPoints = Mathf.Min(ultPointsRequired, victim.ultPoints + ultPointsPerDeath);
        ServerSync(victimClientId);
    }

    /// <summary>
    /// Spends one charge of slot 0-2, or the full ultimate for slot 3.
    /// Returns false (and spends nothing) if the player cannot afford it.
    /// </summary>
    public bool ServerTryConsume(ulong clientId, int slot)
    {
        if (!IsServer)
            return false;

        PlayerLoadout loadout = GetOrCreate(clientId);

        if (slot == HeroKit.UltimateSlot)
        {
            if (loadout.ultPoints < ultPointsRequired)
                return false;

            loadout.ultPoints = 0;
        }
        else if (slot >= 0 && slot < HeroKit.AbilityCount)
        {
            if (loadout.charges[slot] <= 0)
                return false;

            loadout.charges[slot]--;
        }
        else
        {
            return false;
        }

        ServerSync(clientId);
        return true;
    }

    // ------------------------------------------------------ buying and hero pick

    [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable, RequireOwnership = false)]
    private void BuyAbilityRpc(int slot, RpcParams rpcParams = default)
    {
        if (!IsServer)
            return;

        ulong sender = rpcParams.Receive.SenderClientId;

        if (slot < 0 || slot >= HeroKit.AbilityCount)
            return;

        MatchManager match = MatchManager.Instance;
        if (match != null && !match.ServerCanBuy(sender))
            return;

        PlayerLoadout loadout = GetOrCreate(sender);
        AbilityDefinition ability = HeroCatalog.GetAbility(loadout.heroId, slot);

        if (loadout.charges[slot] >= ability.MaxCharges || loadout.credits < ability.Cost)
            return;

        loadout.credits -= ability.Cost;
        loadout.charges[slot]++;
        ServerSync(sender);
    }

    [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable, RequireOwnership = false)]
    private void PickHeroRpc(int heroId, RpcParams rpcParams = default)
    {
        if (!IsServer)
            return;

        ulong sender = rpcParams.Receive.SenderClientId;

        if (!HeroCatalog.IsValid(heroId))
            return;

        // Only before the match starts (waiting / countdown of round 1).
        MatchManager match = MatchManager.Instance;
        if (match != null && !match.IsHeroPickWindowOpen)
            return;

        PlayerLoadout loadout = GetOrCreate(sender);
        if (loadout.heroId == heroId)
            return;

        // A different hero has a different kit: charges start over with its defaults.
        // (Extra charges bought for the previous hero are lost. Prototype rule.)
        loadout.heroId = heroId;
        ApplyDefaultCharges(loadout);
        ServerSync(sender);

        // Respawn right away as the new hero.
        if (match != null)
            match.ServerRespawnForHeroChange(sender);
    }

    // ------------------------------------------------------------------- sync

    public void ServerSync(ulong clientId)
    {
        if (!IsServer || !IsSpawned)
            return;

        PlayerLoadout loadout = GetOrCreate(clientId);

        // Broadcast, filtered on the receiving side. Prototype only: for release this
        // should be a targeted send so other clients never receive foreign values.
        SyncRpc(clientId, loadout.heroId, loadout.credits, loadout.charges[0], loadout.charges[1],
            loadout.charges[2], loadout.ultPoints);
    }

    private void ServerSyncAll()
    {
        foreach (ulong clientId in new List<ulong>(loadouts.Keys))
            ServerSync(clientId);
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Reliable)]
    private void SyncRpc(ulong targetClientId, int heroId, int credits, int charges0, int charges1, int charges2, int ultPoints)
    {
        if (NetworkManager.LocalClientId != targetClientId)
            return;

        localHeroId = heroId;
        localCredits = credits;
        localCharges[0] = charges0;
        localCharges[1] = charges1;
        localCharges[2] = charges2;
        localUltPoints = ultPoints;

        // First data after joining: show the hero select once.
        if (!heroMenuAutoOpened)
        {
            heroMenuAutoOpened = true;
            heroMenuOpen = true;
        }
    }

    // ---------------------------------------------------------- local input / UI

    private void Update()
    {
        if (!IsSpawned || Keyboard.current == null || Application.isBatchMode)
            return;

        MatchManager match = MatchManager.Instance;
        MatchPhase phase = match != null ? match.Phase : MatchPhase.Waiting;

        // The hero menu is only usable before the match starts.
        if (!IsHeroPickWindowOpen())
            heroMenuOpen = false;

        // Back in the round: close the menus.
        if (phase == MatchPhase.Live && MatchManager.LocalPlayerAlive)
        {
            buyMenuToggled = false;
            heroMenuOpen = false;
        }
        else
        {
            if (Keyboard.current.bKey.wasPressedThisFrame)
            {
                buyMenuToggled = !buyMenuToggled;
                if (buyMenuToggled)
                    heroMenuOpen = false;
            }

            if (Keyboard.current.hKey.wasPressedThisFrame)
            {
                heroMenuOpen = !heroMenuOpen;
                if (heroMenuOpen)
                    buyMenuToggled = false;
            }
        }

        if (IsHeroMenuVisible())
        {
            if (Keyboard.current.digit1Key.wasPressedThisFrame) PickHero(0);
            if (Keyboard.current.digit2Key.wasPressedThisFrame) PickHero(1);
            if (Keyboard.current.digit3Key.wasPressedThisFrame) PickHero(2);
        }
        else if (IsBuyMenuVisible())
        {
            if (Keyboard.current.digit1Key.wasPressedThisFrame) BuyAbilityRpc(0);
            if (Keyboard.current.digit2Key.wasPressedThisFrame) BuyAbilityRpc(1);
            if (Keyboard.current.digit3Key.wasPressedThisFrame) BuyAbilityRpc(2);
        }
    }

    private void PickHero(int heroId)
    {
        if (HeroCatalog.IsValid(heroId))
            PickHeroRpc(heroId);
    }

    /// <summary>Waiting, countdown, or dead inside a live round.</summary>
    private static bool IsChangeWindowOpen()
    {
        MatchManager match = MatchManager.Instance;
        MatchPhase phase = match != null ? match.Phase : MatchPhase.Waiting;
        bool dead = !MatchManager.LocalPlayerAlive;

        return phase == MatchPhase.Waiting
            || phase == MatchPhase.Countdown
            || (phase == MatchPhase.Live && dead);
    }

    /// <summary>Heroes can only be picked before the match (waiting, countdown of round 1).</summary>
    private static bool IsHeroPickWindowOpen()
    {
        MatchManager match = MatchManager.Instance;
        return match == null || match.IsHeroPickWindowOpen;
    }

    private bool IsHeroMenuVisible()
    {
        return heroMenuOpen && IsHeroPickWindowOpen();
    }

    private bool IsBuyMenuVisible()
    {
        if (IsHeroMenuVisible() || !IsChangeWindowOpen())
            return false;

        MatchManager match = MatchManager.Instance;
        MatchPhase phase = match != null ? match.Phase : MatchPhase.Waiting;
        bool dead = !MatchManager.LocalPlayerAlive;

        // Dead in a live round: opens by itself. Otherwise B toggles it.
        return buyMenuToggled || (dead && phase == MatchPhase.Live);
    }

    private void EnsureStyles()
    {
        if (smallStyle != null)
            return;

        smallStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 12,
            fontStyle = FontStyle.Bold,
            richText = true
        };

        rightStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleRight,
            fontSize = 18,
            fontStyle = FontStyle.Bold,
            richText = true
        };

        titleStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 20,
            fontStyle = FontStyle.Bold,
            richText = true
        };

        rowStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleLeft,
            fontSize = 15,
            fontStyle = FontStyle.Bold,
            richText = true
        };

        smallRightStyle = new GUIStyle(smallStyle) { alignment = TextAnchor.MiddleRight };
        smallLeftStyle = new GUIStyle(smallStyle) { alignment = TextAnchor.MiddleLeft };
    }

    private void OnGUI()
    {
        if (!IsSpawned || Application.isBatchMode)
            return;

        EnsureStyles();

        GUI.Label(
            new Rect(Screen.width - 260f, 12f, 240f, 26f),
            "CREDITS  " + localCredits,
            rightStyle);

        GUI.Label(
            new Rect(Screen.width - 260f, 38f, 240f, 22f),
            HeroCatalog.Get(localHeroId).Name + "  [H]",
            smallRightStyle);

        DrawAbilityBar();

        if (IsHeroMenuVisible())
        {
            DrawHeroMenu();
        }
        else if (IsBuyMenuVisible())
        {
            DrawBuyMenu();
        }
        else if (MatchManager.Instance != null && MatchManager.Instance.Phase == MatchPhase.Countdown)
        {
            GUI.Label(
                new Rect(0f, Screen.height - 130f, Screen.width, 22f),
                IsHeroPickWindowOpen() ? "B: BUY ABILITIES    H: CHOOSE HERO" : "B: BUY ABILITIES",
                smallStyle);
        }
    }

    private void DrawAbilityBar()
    {
        const float boxWidth = 112f;
        const float boxHeight = 62f;
        const float gap = 8f;

        float totalWidth = (HeroKit.AbilityCount + 1) * boxWidth + HeroKit.AbilityCount * gap;
        float startX = Screen.width * 0.5f - totalWidth * 0.5f;
        float y = Screen.height - boxHeight - 24f;

        Color previousColor = GUI.color;

        for (int i = 0; i < HeroKit.AbilityCount; i++)
        {
            AbilityDefinition ability = HeroCatalog.GetAbility(localHeroId, i);
            Rect rect = new Rect(startX + i * (boxWidth + gap), y, boxWidth, boxHeight);

            GUI.color = localCharges[i] > 0 ? Color.white : new Color(1f, 1f, 1f, 0.45f);
            GUI.Box(rect, GUIContent.none);
            GUI.Label(new Rect(rect.x, rect.y + 4f, rect.width, 18f), "[" + HeroKit.SlotKeys[i] + "]  " + ability.DisplayName, smallStyle);
            GUI.Label(new Rect(rect.x, rect.y + 26f, rect.width, 28f), localCharges[i] + " / " + ability.MaxCharges, titleStyle);
        }

        // Ultimate
        AbilityDefinition ultimate = HeroCatalog.GetAbility(localHeroId, HeroKit.UltimateSlot);
        Rect ultRect = new Rect(startX + HeroKit.AbilityCount * (boxWidth + gap), y, boxWidth, boxHeight);
        bool ultReady = localUltPoints >= ultPointsRequired;

        GUI.color = Color.white;
        GUI.Box(ultRect, GUIContent.none);
        GUI.Label(new Rect(ultRect.x, ultRect.y + 4f, ultRect.width, 18f), "[" + HeroKit.SlotKeys[HeroKit.UltimateSlot] + "]  " + ultimate.DisplayName, smallStyle);

        float fill = Mathf.Clamp01((float)localUltPoints / ultPointsRequired);
        GUI.color = new Color(0.1f, 0.1f, 0.1f, 0.9f);
        GUI.Box(new Rect(ultRect.x + 8f, ultRect.y + 30f, ultRect.width - 16f, 10f), GUIContent.none);
        GUI.color = ultReady ? new Color(1f, 0.85f, 0.1f, 1f) : new Color(0.2f, 0.8f, 1f, 1f);
        GUI.Box(new Rect(ultRect.x + 10f, ultRect.y + 32f, (ultRect.width - 20f) * fill, 6f), GUIContent.none);

        GUI.color = Color.white;
        GUI.Label(
            new Rect(ultRect.x, ultRect.y + 42f, ultRect.width, 18f),
            ultReady ? "<color=#ffd91a>READY</color>" : localUltPoints + " / " + ultPointsRequired,
            smallStyle);

        GUI.color = previousColor;
    }

    private void DrawBuyMenu()
    {
        const float width = 520f;
        const float height = 270f;
        Rect panel = new Rect(
            Screen.width * 0.5f - width * 0.5f,
            Screen.height * 0.5f - height * 0.5f - 40f,
            width,
            height);

        Color previousColor = GUI.color;
        int previousDepth = GUI.depth;
        GUI.depth = -500;

        GUI.color = new Color(1f, 1f, 1f, 0.97f);
        GUI.Box(panel, GUIContent.none);
        GUI.color = previousColor;

        GUI.Label(new Rect(panel.x, panel.y + 8f, panel.width, 28f), "BUY ABILITIES", titleStyle);
        GUI.Label(new Rect(panel.x, panel.y + 36f, panel.width, 22f), "CREDITS  " + localCredits, smallStyle);

        for (int i = 0; i < HeroKit.AbilityCount; i++)
        {
            AbilityDefinition ability = HeroCatalog.GetAbility(localHeroId, i);
            float rowY = panel.y + 68f + i * 48f;

            bool full = localCharges[i] >= ability.MaxCharges;
            bool affordable = localCredits >= ability.Cost;

            GUI.Label(
                new Rect(panel.x + 20f, rowY, 300f, 36f),
                "[" + (i + 1) + "]  " + ability.DisplayName + "   (" + HeroKit.SlotKeys[i] + ")   "
                    + localCharges[i] + "/" + ability.MaxCharges,
                rowStyle);

            GUI.enabled = !full && affordable;
            string buttonText = full ? "FULL" : ability.Cost + " CR";
            if (GUI.Button(new Rect(panel.x + panel.width - 140f, rowY, 120f, 34f), buttonText))
                BuyAbilityRpc(i);
            GUI.enabled = true;
        }

        GUI.Label(
            new Rect(panel.x + 10f, panel.y + height - 44f, panel.width - 20f, 36f),
            "Number keys also buy. Abilities recharge every round.\nBuy while dead or during the countdown. B closes the menu, H opens hero select.",
            smallStyle);

        GUI.depth = previousDepth;
    }

    private void DrawHeroMenu()
    {
        const float width = 620f;
        const float rowHeight = 62f;
        float height = 90f + HeroCatalog.Count * rowHeight + 50f;
        Rect panel = new Rect(
            Screen.width * 0.5f - width * 0.5f,
            Screen.height * 0.5f - height * 0.5f - 30f,
            width,
            height);

        Color previousColor = GUI.color;
        int previousDepth = GUI.depth;
        GUI.depth = -500;

        GUI.color = new Color(1f, 1f, 1f, 0.97f);
        GUI.Box(panel, GUIContent.none);
        GUI.color = previousColor;

        GUI.Label(new Rect(panel.x, panel.y + 8f, panel.width, 28f), "CHOOSE YOUR HERO", titleStyle);

        for (int i = 0; i < HeroCatalog.Count; i++)
        {
            HeroDefinition hero = HeroCatalog.Get(i);
            float rowY = panel.y + 48f + i * rowHeight;
            bool picked = i == localHeroId;

            string stats = "HP " + hero.MaxHealth
                + "   SPEED x" + hero.SpeedMultiplier.ToString("0.0")
                + "   " + hero.Weapon.Name + " " + hero.Weapon.Damage + " dmg, "
                + hero.Weapon.ShotsPerSecond.ToString("0.#") + "/s" + (hero.Weapon.Automatic ? " AUTO" : string.Empty);

            string kit = hero.Abilities[0].DisplayName + " / " + hero.Abilities[1].DisplayName
                + " / " + hero.Abilities[2].DisplayName + "   ULT " + hero.Ultimate.DisplayName;

            GUI.Label(
                new Rect(panel.x + 20f, rowY, 430f, 24f),
                "[" + (i + 1) + "]  " + hero.Name + "  -  " + hero.Role,
                rowStyle);
            GUI.Label(new Rect(panel.x + 20f, rowY + 22f, 440f, 18f), stats, smallLeftStyle);
            GUI.Label(new Rect(panel.x + 20f, rowY + 38f, 440f, 18f), kit, smallLeftStyle);

            GUI.enabled = !picked;
            if (GUI.Button(new Rect(panel.x + panel.width - 140f, rowY + 8f, 120f, 34f), picked ? "PICKED" : "PICK"))
                PickHero(i);
            GUI.enabled = true;
        }

        GUI.Label(
            new Rect(panel.x + 10f, panel.y + height - 44f, panel.width - 20f, 36f),
            "Number keys also pick. Heroes can only be chosen before the match starts.\nExtra ability charges are lost on a hero change. H closes this menu, B opens the buy menu.",
            smallStyle);

        GUI.depth = previousDepth;
    }
}
