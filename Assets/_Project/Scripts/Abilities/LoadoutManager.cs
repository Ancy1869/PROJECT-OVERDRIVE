using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Server-side per-player state. Survives death and respawn.</summary>
public sealed class PlayerLoadout
{
    public int heroId = HeroCatalog.DefaultHeroId;
    public string name = string.Empty; // empty until the player's client has sent it
    public int credits;
    public int ultPoints;
    public bool hasWeapon;      // bought the hero weapon
    public bool weaponUnused;   // bought while dead, not carried yet
    public int kills;
    public int deaths;
    public int damage;          // dealt to enemies this match
    public int firstBloods;     // first kill of a round
    public int streak;          // kills since the last death
    public int bestStreak;
    public readonly int[] charges = new int[HeroKit.AbilityCount];
    public readonly int[] upgrades = new int[PlayerAbilities.UpgradeCount]; // mixing console
}

/// <summary>
/// One object with NetworkObject + LoadoutManager per scene (next to the MatchManager).
///
///  - Hero: chosen in the pre-match agent select (see MatchManager / HeroSelectScreen). The
///    MatchManager tells this class the final pick (ServerSetHero); it is applied to the player
///    object (health, speed, weapon, ability kit) on every spawn.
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

    public const int WeaponCost = 1000;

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
    private bool wasDead;
    private bool localHasWeapon;

    public int LocalCredits => localCredits;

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

        if (IsClient)
            SetNameRpc(PlayerName.Local);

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
        ScoreBoard.Clear();
    }

    private void HandleClientConnected(ulong clientId)
    {
        GetOrCreate(clientId);
        ServerSync(clientId);
        ServerSendScores();
    }

    private void HandleClientDisconnected(ulong clientId)
    {
        loadouts.Remove(clientId);
        ServerSendScores();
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

    /// <summary>
    /// Server only: the hero a player will play as (final result of the agent select).
    /// A different hero has a different kit, so the charges start over with its defaults.
    /// </summary>
    public void ServerSetHero(ulong clientId, int heroId)
    {
        if (!IsServer || !HeroCatalog.IsValid(heroId))
            return;

        PlayerLoadout loadout = GetOrCreate(clientId);
        loadout.heroId = heroId;
        ApplyDefaultCharges(loadout);
        ServerSync(clientId);
        ServerSendScores();
    }

    /// <summary>Server only, training room: full credits, charges and ultimate.</summary>
    public void ServerRefill(ulong clientId)
    {
        if (!IsServer)
            return;

        PlayerLoadout loadout = GetOrCreate(clientId);
        bool changed = loadout.credits < maxCredits || loadout.ultPoints < ultPointsRequired;
        loadout.credits = maxCredits;
        loadout.ultPoints = ultPointsRequired;
        for (int i = 0; i < HeroKit.AbilityCount; i++)
        {
            int max = HeroCatalog.GetAbility(loadout.heroId, i).MaxCharges;
            changed |= loadout.charges[i] < max;
            loadout.charges[i] = Mathf.Max(loadout.charges[i], max);
        }

        if (changed)
            ServerSync(clientId);
    }

    /// <summary>Server only: extra credits, e.g. from a cash machine.</summary>
    public void ServerGiveCredits(ulong clientId, int amount)
    {
        if (!IsServer || amount <= 0)
            return;

        PlayerLoadout loadout = GetOrCreate(clientId);
        loadout.credits = Mathf.Min(maxCredits, loadout.credits + amount);
        ServerSync(clientId);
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
            loadout.hasWeapon = false;
            loadout.weaponUnused = false;
            loadout.kills = 0;
            loadout.deaths = 0;
            loadout.damage = 0;
            loadout.firstBloods = 0;
            loadout.streak = 0;
            loadout.bestStreak = 0;
            System.Array.Clear(loadout.upgrades, 0, loadout.upgrades.Length);
            ApplyDefaultCharges(loadout);
        }

        ServerSyncAll();
        ServerSendScores();
    }

    private bool roundHasKill;

    public int ServerGetUpgrade(ulong clientId, int upgrade) => GetOrCreate(clientId).upgrades[upgrade];

    /// <summary>Server only: pays for one level of a mixing console upgrade.</summary>
    public bool ServerTryBuyUpgrade(ulong clientId, int upgrade, int cost)
    {
        PlayerLoadout loadout = GetOrCreate(clientId);
        if (!IsServer || loadout.credits < cost)
            return false;

        loadout.credits -= cost;
        loadout.upgrades[upgrade]++;
        ServerSync(clientId);
        return true;
    }

    public void ServerAddDamage(ulong attackerClientId, int amount)
    {
        // Only real rounds count, not the warm up.
        if (IsServer && amount > 0 && MatchManager.Instance != null && MatchManager.Instance.Phase == MatchPhase.Live)
            GetOrCreate(attackerClientId).damage += amount;
    }

    /// <summary>Sends the statistics again, e.g. for the end screen.</summary>
    public void ServerPushScores() => ServerSendScores();

    /// <summary>New round: abilities recharge to their default charges (bought extras stay).</summary>
    public void ServerBeginRound()
    {
        if (!IsServer)
            return;

        roundHasKill = false;

        foreach (PlayerLoadout loadout in loadouts.Values)
        {
            for (int i = 0; i < HeroKit.AbilityCount; i++)
            {
                int defaultCharges = HeroCatalog.GetAbility(loadout.heroId, i).DefaultCharges;
                loadout.charges[i] = Mathf.Max(loadout.charges[i], defaultCharges);
            }
        }

        ServerSyncAll();
        ServerSendScores();
    }

    /// <summary>Server only: a player object gets its weapon; true if the hero weapon was bought.</summary>
    public bool ServerTakeWeaponIntoLife(ulong clientId)
    {
        PlayerLoadout loadout = GetOrCreate(clientId);
        loadout.weaponUnused = false;
        return loadout.hasWeapon;
    }

    /// <summary>
    /// Server only, at the end of a round: whoever is dead loses the weapon (like Valorant).
    /// A weapon bought while dead and never carried is kept.
    /// </summary>
    public void ServerDropWeaponsOfDead(ICollection<ulong> survivors)
    {
        if (!IsServer)
            return;

        foreach (KeyValuePair<ulong, PlayerLoadout> entry in loadouts)
        {
            if (!survivors.Contains(entry.Key) && !entry.Value.weaponUnused)
                entry.Value.hasWeapon = false;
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

    /// <summary>
    /// A player killed another player: credits + ult points for the killer, death rewards for the
    /// victim. The victim position is needed by kill effects of the killer's hero (Soul Card, ...).
    /// </summary>
    public void ServerRegisterKill(ulong killerClientId, ulong victimClientId, Vector3 victimPosition)
    {
        if (!IsServer)
            return;

        // Training room: the dummies belong to the host, so this is a dummy, not a suicide.
        if (TrainingRoom.Active && killerClientId == victimClientId)
        {
            PlayerAbilities own = PlayerAbilities.FindFor(killerClientId);
            if (own != null)
                own.ServerOnKill(victimPosition);

            return;
        }

        PlayerLoadout killer = GetOrCreate(killerClientId);
        killer.credits = Mathf.Min(maxCredits, killer.credits + killCredits);
        killer.ultPoints = Mathf.Min(ultPointsRequired, killer.ultPoints + ultPointsPerKill);
        killer.kills++;
        killer.bestStreak = Mathf.Max(killer.bestStreak, ++killer.streak);
        if (!roundHasKill)
        {
            roundHasKill = true;
            killer.firstBloods++;
        }
        ServerSync(killerClientId);

        ServerCountDeath(victimClientId);
        ServerSendKillFeed(true, killerClientId, victimClientId);
        ServerSendScores();

        // Kill effects and voice lines of the killer's hero (nothing happens if the killer is gone).
        PlayerAbilities killerAbilities = PlayerAbilities.FindFor(killerClientId);
        if (killerAbilities != null)
            killerAbilities.ServerOnKill(victimPosition);
    }

    /// <summary>A player died (also used for deaths without a killer, e.g. the zone).</summary>
    public void ServerRegisterDeath(ulong victimClientId)
    {
        if (!IsServer)
            return;

        ServerCountDeath(victimClientId);
        ServerSendKillFeed(false, 0, victimClientId);
        ServerSendScores();
    }

    private void ServerCountDeath(ulong victimClientId)
    {
        PlayerLoadout victim = GetOrCreate(victimClientId);
        victim.deaths++;
        victim.streak = 0;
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

    // ---------------------------------------------------------- score and kill feed

    private void ServerSendKillFeed(bool hasKiller, ulong killerClientId, ulong victimClientId)
    {
        if (!IsSpawned)
            return;

        MatchManager match = MatchManager.Instance;
        KillFeedRpc(
            hasKiller,
            killerClientId,
            hasKiller ? GetOrCreate(killerClientId).heroId : 0,
            hasKiller && match != null ? match.ServerGetTeam(killerClientId) : -1,
            victimClientId,
            GetOrCreate(victimClientId).heroId,
            match != null ? match.ServerGetTeam(victimClientId) : -1);
    }

    /// <summary>Sends the whole table (a handful of players) so late joiners are never behind.</summary>
    private void ServerSendScores()
    {
        if (!IsServer || !IsSpawned)
            return;

        MatchManager match = MatchManager.Instance;
        int count = loadouts.Count;
        ulong[] ids = new ulong[count];
        int[] teams = new int[count];
        int[] heroes = new int[count];
        int[] kills = new int[count];
        int[] deaths = new int[count];
        string[] names = new string[count];
        int[] damage = new int[count];
        int[] firstBloods = new int[count];
        int[] streaks = new int[count];

        int i = 0;
        foreach (KeyValuePair<ulong, PlayerLoadout> entry in loadouts)
        {
            ids[i] = entry.Key;
            teams[i] = match != null ? match.ServerGetTeam(entry.Key) : -1;
            heroes[i] = entry.Value.heroId;
            kills[i] = entry.Value.kills;
            deaths[i] = entry.Value.deaths;
            names[i] = entry.Value.name;
            damage[i] = entry.Value.damage;
            firstBloods[i] = entry.Value.firstBloods;
            streaks[i] = entry.Value.bestStreak;
            i++;
        }

        ScoresRpc(ids, teams, heroes, kills, deaths, string.Join("\n", names), damage, firstBloods, streaks);
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Reliable)]
    private void ScoresRpc(ulong[] ids, int[] teams, int[] heroes, int[] kills, int[] deaths, string names,
        int[] damage, int[] firstBloods, int[] streaks)
    {
        ScoreBoard.SetRows(ids, teams, heroes, kills, deaths, names.Split('\n'));
        ScoreBoard.SetDetails(ids, damage, firstBloods, streaks);
    }

    [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable, RequireOwnership = false)]
    private void SetNameRpc(string requested, RpcParams rpcParams = default)
    {
        if (!IsServer)
            return;

        ulong sender = rpcParams.Receive.SenderClientId;
        string name = PlayerName.Clean(requested);

        // Two players with the same name (two windows on one PC) get a number.
        string unique = name;
        for (int number = 2; name.Length > 0 && IsNameTaken(unique, sender); number++)
            unique = name + " " + number;

        GetOrCreate(sender).name = unique;
        ServerSendScores();
    }

    private bool IsNameTaken(string name, ulong exceptClientId)
    {
        foreach (KeyValuePair<ulong, PlayerLoadout> entry in loadouts)
        {
            if (entry.Key != exceptClientId
                && string.Equals(entry.Value.name, name, System.StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Reliable)]
    private void KillFeedRpc(bool hasKiller, ulong killerId, int killerHero, int killerTeam, ulong victimId, int victimHero, int victimTeam)
    {
        ScoreBoard.AddKill(hasKiller, killerId, killerHero, killerTeam, victimId, victimHero, victimTeam);
    }

    // ---------------------------------------------------------------------- buying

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
    private void BuyWeaponRpc(RpcParams rpcParams = default)
    {
        if (!IsServer)
            return;

        ulong sender = rpcParams.Receive.SenderClientId;

        MatchManager match = MatchManager.Instance;
        if (match != null && !match.ServerCanBuy(sender))
            return;

        // While waiting for players the hero weapon is free anyway.
        if (match == null || match.Phase == MatchPhase.Waiting)
            return;

        PlayerLoadout loadout = GetOrCreate(sender);
        if (loadout.hasWeapon || loadout.credits < WeaponCost)
            return;

        loadout.credits -= WeaponCost;
        loadout.hasWeapon = true;
        loadout.weaponUnused = true;

        // Alive (round countdown): swap right away. Dead: the next spawn picks it up.
        if (NetworkManager.ConnectedClients.TryGetValue(sender, out NetworkClient client)
            && client.PlayerObject != null && client.PlayerObject.IsSpawned
            && client.PlayerObject.TryGetComponent(out NetworkHitscanWeapon weapon))
        {
            loadout.weaponUnused = false;
            weapon.ServerUnlockHeroWeapon();
        }

        ServerSync(sender);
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
            loadout.charges[2], loadout.ultPoints, loadout.hasWeapon);
    }

    private void ServerSyncAll()
    {
        foreach (ulong clientId in new List<ulong>(loadouts.Keys))
            ServerSync(clientId);
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Reliable)]
    private void SyncRpc(ulong targetClientId, int heroId, int credits, int charges0, int charges1, int charges2, int ultPoints, bool hasWeapon)
    {
        if (NetworkManager.LocalClientId != targetClientId)
            return;

        localHeroId = heroId;
        localCredits = credits;
        localCharges[0] = charges0;
        localCharges[1] = charges1;
        localCharges[2] = charges2;
        localUltPoints = ultPoints;
        localHasWeapon = hasWeapon;
    }

    // ---------------------------------------------------------- local input / UI

    private void Update()
    {
        if (!IsSpawned || Keyboard.current == null || Application.isBatchMode)
            return;

        MatchManager match = MatchManager.Instance;
        MatchPhase phase = match != null ? match.Phase : MatchPhase.Waiting;
        bool dead = !MatchManager.LocalPlayerAlive;

        // Dying in a live round opens the menu once; respawning closes it.
        bool deadInRound = dead && phase == MatchPhase.Live;
        if (deadInRound && !wasDead)
            GameMenus.Open(GameMenu.Buy);
        else if (!dead && wasDead && GameMenus.Current == GameMenu.Buy)
            GameMenus.Close();

        wasDead = dead && (wasDead || deadInRound);

        // Standing at an own build socket, B belongs to the build menu.
        bool atSocket = match != null && match.LocalCanBuildHere;

        if (Keyboard.current.bKey.wasPressedThisFrame && !SettingsMenu.IsOpen && !atSocket)
        {
            if (GameMenus.Current == GameMenu.Buy)
                GameMenus.Close();
            else if (IsChangeWindowOpen())
                GameMenus.Open(GameMenu.Buy);
        }

        if (GameMenus.Current == GameMenu.Buy && !IsChangeWindowOpen())
            GameMenus.Close();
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

    private bool IsBuyMenuVisible()
    {
        return GameMenus.Current == GameMenu.Buy && !SettingsMenu.IsOpen && IsChangeWindowOpen();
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

        // The agent select screen covers everything, the hero is not final yet.
        if (MatchManager.Instance != null && (MatchManager.Instance.Phase == MatchPhase.HeroSelect
            || MatchManager.Instance.Phase == MatchPhase.MatchEnd))
            return;

        EnsureStyles();

        ScoreBoard.Draw(NetworkManager.LocalClientId);

        GUI.Label(
            new Rect(Screen.width - 260f, 12f, 240f, 26f),
            "CREDITS  " + localCredits,
            rightStyle);

        GUI.Label(
            new Rect(Screen.width - 260f, 38f, 240f, 22f),
            HeroCatalog.Get(localHeroId).Name,
            smallRightStyle);

        DrawAbilityBar();

        if (IsBuyMenuVisible())
        {
            DrawBuyMenu();
        }
        else if (MatchManager.Instance != null && MatchManager.Instance.Phase == MatchPhase.Countdown)
        {
            GUI.Label(
                new Rect(0f, Screen.height - 130f, Screen.width, 22f),
                "B: BUY WEAPON AND ABILITIES",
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

            // Abilities without charges (Soul Card) show their own state instead of "n / max".
            string status;
            bool usable;
            if (ability.SelfManaged)
            {
                PlayerAbilities own = PlayerAbilities.Local;
                usable = own != null && own.SoulCardReady;
                status = own != null ? own.SoulCardStatus : "NO CARD";
            }
            else
            {
                usable = localCharges[i] > 0;
                status = localCharges[i] + " / " + ability.MaxCharges;
            }

            GUI.color = usable ? Color.white : new Color(1f, 1f, 1f, 0.45f);
            GUI.Box(rect, GUIContent.none);
            GUI.Label(new Rect(rect.x, rect.y + 4f, rect.width, 18f), "[" + HeroKit.SlotKeys[i] + "]  " + ability.DisplayName, smallStyle);
            GUI.Label(new Rect(rect.x, rect.y + 26f, rect.width, 28f), status, ability.SelfManaged ? smallStyle : titleStyle);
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
        const float height = 318f;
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

        GUI.Label(new Rect(panel.x, panel.y + 8f, panel.width, 28f), "BUY", titleStyle);
        GUI.Label(new Rect(panel.x, panel.y + 36f, panel.width, 22f), "CREDITS  " + localCredits, smallStyle);

        for (int i = 0; i < HeroKit.AbilityCount; i++)
        {
            AbilityDefinition ability = HeroCatalog.GetAbility(localHeroId, i);
            float rowY = panel.y + 68f + i * 48f;

            bool full = localCharges[i] >= ability.MaxCharges;
            bool affordable = localCredits >= ability.Cost;

            string counter = ability.SelfManaged ? "PASSIVE" : localCharges[i] + "/" + ability.MaxCharges;
            GUI.Label(
                new Rect(panel.x + 20f, rowY - 6f, 340f, 26f),
                ability.DisplayName + "   (" + HeroKit.SlotKeys[i] + ")   " + counter,
                rowStyle);
            GUI.Label(
                new Rect(panel.x + 44f, rowY + 16f, 340f, 18f),
                "<color=#b0b0b0>" + ability.Description + "</color>",
                smallLeftStyle);

            GUI.enabled = !full && affordable;
            string buttonText = ability.SelfManaged ? "-" : full ? "FULL" : ability.Cost + " CR";
            if (GUI.Button(new Rect(panel.x + panel.width - 140f, rowY, 120f, 34f), buttonText))
                BuyAbilityRpc(i);
            GUI.enabled = true;
        }

        DrawWeaponRow(panel, panel.y + 68f + HeroKit.AbilityCount * 48f);

        GUI.Label(
            new Rect(panel.x + 10f, panel.y + height - 44f, panel.width - 20f, 36f),
            "Click to buy. Abilities recharge every round.\nBuy while dead or during the buy phase.",
            smallStyle);

        if (GUI.Button(new Rect(panel.x + panel.width - 92f, panel.y + 8f, 80f, 26f), "CLOSE"))
            GameMenus.Close();

        GUI.depth = previousDepth;
    }

    private void DrawWeaponRow(Rect panel, float rowY)
    {
        HeroDefinition hero = HeroCatalog.Get(localHeroId);
        string name = hero.Weapon.Name;
        bool free = MatchManager.Instance == null || MatchManager.Instance.Phase == MatchPhase.Waiting;
        bool owned = free || localHasWeapon;

        GUI.Label(new Rect(panel.x + 20f, rowY - 6f, 340f, 26f), name, rowStyle);
        GUI.Label(
            new Rect(panel.x + 44f, rowY + 16f, 340f, 18f),
            "<color=#b0b0b0>Main weapon. Lost if you are dead when the round ends.</color>",
            smallLeftStyle);

        GUI.enabled = !owned && localCredits >= WeaponCost;
        string buttonText = free ? "FREE" : owned ? "OWNED" : WeaponCost + " CR";
        if (GUI.Button(new Rect(panel.x + panel.width - 140f, rowY, 120f, 34f), buttonText))
            BuyWeaponRpc();
        GUI.enabled = true;
    }
}
