using System.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Server-authoritative health, death/despawn and respawn for a networked player.
/// The local player sees their own health at the bottom-left; other players see
/// this player's health above their head.
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public sealed class NetworkPlayerHealth : NetworkBehaviour
{
    [Header("Health")]
    [SerializeField, Min(1)] private int maximumHealth = 100;
    [SerializeField, Min(0.5f)] private float respawnDelay = 3.5f;

    private readonly NetworkVariable<int> currentHealth = new NetworkVariable<int>(
        100,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    // -1 = no team (legacy free-for-all test without a MatchManager).
    private readonly NetworkVariable<int> team = new NetworkVariable<int>(
        -1,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    // Hero values, set by the server right after spawning (see ServerApplyHero).
    private readonly NetworkVariable<int> heroId = new NetworkVariable<int>(
        HeroCatalog.DefaultHeroId,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    // 0 = no hero applied yet (legacy scenes) -> fall back to the serialized value.
    private readonly NetworkVariable<int> heroMaxHealth = new NetworkVariable<int>(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    private bool deathSequenceStarted;
    private GUIStyle nameStyle;
    private static readonly RaycastHit[] visibilityHits = new RaycastHit[24];

    public int CurrentHealth => currentHealth.Value;
    public int MaximumHealth => MaxHealth;
    public int MaxHealth => heroMaxHealth.Value > 0 ? heroMaxHealth.Value : maximumHealth;
    public int Team => team.Value;
    public int HeroId => heroId.Value;

    /// <summary>True once the server assigned a hero (match mode). Legacy scenes keep their own values.</summary>
    public bool HeroApplied => heroMaxHealth.Value > 0;

    /// <summary>Server only. Called by the MatchManager right after spawning the player.</summary>
    public void ServerSetTeam(int teamIndex)
    {
        if (IsServer)
            team.Value = teamIndex;
    }

    /// <summary>
    /// Server only. Called by the MatchManager right after spawning the player:
    /// stores the hero and starts the player with that hero's full health.
    /// </summary>
    public void ServerApplyHero(int selectedHeroId)
    {
        if (!IsServer)
            return;

        HeroDefinition hero = HeroCatalog.Get(selectedHeroId);
        heroId.Value = HeroCatalog.IsValid(selectedHeroId) ? selectedHeroId : HeroCatalog.DefaultHeroId;
        heroMaxHealth.Value = hero.MaxHealth;
        currentHealth.Value = hero.MaxHealth;
    }

    /// <summary>Server only: a bought upgrade raises the maximum (and fills the new part).</summary>
    public void ServerAddMaxHealth(int amount)
    {
        if (!IsServer || amount <= 0 || !HeroApplied || currentHealth.Value <= 0)
            return;

        heroMaxHealth.Value += amount;
        currentHealth.Value += amount;
    }

    /// <summary>The own player (a training dummy is owned by the host too, but is nobody's).</summary>
    private bool IsMine => IsOwner && !TrainingDummy.Is(this);

    public override void OnNetworkSpawn()
    {
        deathSequenceStarted = false;

        if (IsServer)
            currentHealth.Value = MaxHealth;

        currentHealth.OnValueChanged += OnHealthChanged;
        team.OnValueChanged += OnTeamChanged;
        heroMaxHealth.OnValueChanged += OnHeroMaxHealthChanged;

        ApplyTeamColor(team.Value);

        if (IsMine)
        {
            CombatFeedback.SetLocalHealth(currentHealth.Value, MaxHealth);
            MatchManager.SetLocalPlayerAlive(true);
            MatchManager.SetLocalTeam(team.Value);
        }
    }

    public override void OnNetworkDespawn()
    {
        currentHealth.OnValueChanged -= OnHealthChanged;
        team.OnValueChanged -= OnTeamChanged;
        heroMaxHealth.OnValueChanged -= OnHeroMaxHealthChanged;

        if (IsMine)
        {
            CombatFeedback.ClearLocalHealth();
            MatchManager.SetLocalPlayerAlive(false);
        }
    }

    private void OnHeroMaxHealthChanged(int previousValue, int newValue)
    {
        if (IsMine)
            CombatFeedback.SetLocalHealth(currentHealth.Value, MaxHealth);
    }

    private void OnTeamChanged(int previousValue, int newValue)
    {
        ApplyTeamColor(newValue);

        if (IsMine)
            MatchManager.SetLocalTeam(newValue);
    }

    private void ApplyTeamColor(int teamIndex)
    {
        if (teamIndex < 0)
            return;

        Color color = MatchManager.GetTeamColor(teamIndex);
        foreach (Renderer rendererComponent in GetComponentsInChildren<Renderer>(true))
        {
            // A real hero model keeps its own look (HeroModelBinder tints its "TeamColor" materials).
            if (rendererComponent != null && rendererComponent.GetComponentInParent<HeroModelRoot>() == null)
                rendererComponent.material.color = color;
        }
    }

    public void ApplyDamage(int amount)
    {
        TryApplyDamage(amount, out _);
    }

    /// <summary>Server only. Heals a living player up to the maximum health.</summary>
    public void ServerHeal(int amount)
    {
        if (!IsServer || amount <= 0 || deathSequenceStarted || currentHealth.Value <= 0)
            return;

        currentHealth.Value = Mathf.Min(MaxHealth, currentHealth.Value + amount);
    }

    /// <summary>
    /// Server only. Returns true if damage was actually applied;
    /// <paramref name="killed"/> tells whether this hit eliminated the player.
    /// The player object is despawned on death, so do not use this component afterwards.
    /// </summary>
    public bool TryApplyDamage(int amount, out bool killed, ulong attackerId = ulong.MaxValue)
    {
        killed = false;

        if (!IsServer || amount <= 0 || currentHealth.Value <= 0 || deathSequenceStarted)
            return false;

        // No damage during countdown / round end (only while waiting or live).
        if (!MatchManager.CombatAllowed)
            return false;

        // Protection from abilities (e.g. FORTIFY / TITAN): reduces incoming damage.
        PlayerAbilities abilities = GetComponent<PlayerAbilities>();
        if (abilities != null)
            amount = Mathf.Max(1, Mathf.RoundToInt(amount * abilities.DamageTakenMultiplier));

        // Damage statistic for the end screen; overkill does not count.
        if (attackerId != ulong.MaxValue && attackerId != OwnerClientId && LoadoutManager.Instance != null)
            LoadoutManager.Instance.ServerAddDamage(attackerId, Mathf.Min(amount, currentHealth.Value));

        if (TrainingDummy.Is(this))
            TrainingRoom.Record(transform.position, amount);

        currentHealth.Value = Mathf.Max(0, currentHealth.Value - amount);

        if (currentHealth.Value <= 0)
        {
            killed = true;
            BeginDeathSequence();
        }

        return true;
    }

    private void BeginDeathSequence()
    {
        if (deathSequenceStarted || !IsServer)
            return;

        deathSequenceStarted = true;

        ulong clientId = OwnerClientId;

        // Sent before the despawn below, so every machine still has the object to copy the look from.
        DiedRpc(transform.position, transform.eulerAngles.y);

        // A training dummy just disappears; the training room puts up a new one.
        if (TrainingDummy.Is(this))
        {
            NetworkObject.Despawn(true);
            return;
        }

        // Match mode: the MatchManager decides if and when this player respawns
        // (growing respawn time, round win check).
        MatchManager match = MatchManager.Instance;
        if (match != null)
        {
            match.ServerHandlePlayerDeath(clientId);
            NetworkObject.Despawn(true);
            return;
        }

        // Legacy mode (scene without MatchManager): fixed respawn delay below.
        Vector3 fallbackPosition = transform.position;
        Quaternion fallbackRotation = transform.rotation;

        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null)
        {
            NetworkObject.Despawn(true);
            return;
        }

        // Run the coroutine on NetworkManager because this player object is
        // destroyed by Despawn(true).
        manager.StartCoroutine(DespawnAndRespawn(
            manager, clientId, fallbackPosition, fallbackRotation, respawnDelay));
        NetworkObject.Despawn(true);
    }

    /// <summary>Cosmetic: the body falls; the player who died gets the death camera.</summary>
    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Reliable)]
    private void DiedRpc(Vector3 position, float yaw)
    {
        PlayerCorpse.Spawn(gameObject, position, yaw);

        if (IsMine)
            DeathCamera.Show(position, yaw);
    }

    private static IEnumerator DespawnAndRespawn(
        NetworkManager manager,
        ulong clientId,
        Vector3 fallbackPosition,
        Quaternion fallbackRotation,
        float delay)
    {
        yield return new WaitForSeconds(delay);

        if (manager == null || !manager.IsListening ||
            !manager.ConnectedClients.ContainsKey(clientId))
            yield break;

        GameObject playerPrefab = manager.NetworkConfig.PlayerPrefab;
        if (playerPrefab == null)
        {
            Debug.LogError("PROJECT OVERDRIVE: Player Prefab is not assigned in NetworkManager.");
            yield break;
        }

        Vector3 spawnPosition = fallbackPosition;
        Quaternion spawnRotation = fallbackRotation;

        GameObject[] spawnPoints = GameObject.FindGameObjectsWithTag("Respawn");
        if (spawnPoints.Length > 0)
        {
            Transform point = spawnPoints[Random.Range(0, spawnPoints.Length)].transform;
            spawnPosition = point.position;
            spawnRotation = point.rotation;
        }

        GameObject newPlayer = Instantiate(playerPrefab, spawnPosition, spawnRotation);
        NetworkObject networkObject = newPlayer.GetComponent<NetworkObject>();

        if (networkObject == null)
        {
            Debug.LogError("PROJECT OVERDRIVE: Player Prefab has no NetworkObject component.");
            Destroy(newPlayer);
            yield break;
        }

        networkObject.SpawnAsPlayerObject(clientId, true);
    }

    private void OnHealthChanged(int previousValue, int newValue)
    {
        // Feedback is local to the owning player; the value itself is server-confirmed.
        if (!IsMine)
            return;

        CombatFeedback.SetLocalHealth(newValue, MaxHealth);

        // The lethal hit is covered by the death/despawn flow, not the damage cue.
        if (newValue < previousValue && newValue > 0)
            CombatFeedback.PlayDamageTaken(previousValue - newValue, newValue, MaxHealth);
    }

    private void OnGUI()
    {
        if (!IsSpawned || currentHealth.Value < 0)
            return;

        if (IsMine)
            DrawOwnHealthBar();
        else
            DrawOverheadHealthBar();
    }


    private bool IsHealthBarOccluded(Camera viewCamera, Vector3 targetPoint)
    {
        Vector3 origin = viewCamera.transform.position;
        Vector3 direction = targetPoint - origin;
        float distance = direction.magnitude;
        if (distance <= 0.01f)
            return false;

        int hitCount = Physics.RaycastNonAlloc(
            origin, direction / distance, visibilityHits, distance,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < hitCount; i++)
        {
            Transform hitTransform = visibilityHits[i].transform;
            if (hitTransform == null)
                continue;

            // Ignore the target player's own body; other solid colliders occlude the bar.
            if (hitTransform == transform || hitTransform.IsChildOf(transform))
                continue;

            return true;
        }

        return false;
    }

    private void DrawOwnHealthBar()
    {
        const float width = 268f;
        const float height = 48f;
        const float x = 28f;
        float y = Screen.height - 78f;
        float fill = MaxHealth > 0
            ? Mathf.Clamp01((float)currentHealth.Value / MaxHealth)
            : 0f;

        Color previousColor = GUI.color;
        GUI.color = new Color(0.012f, 0.012f, 0.018f, 0.92f);
        GUI.DrawTexture(new Rect(x, y, width, height), Texture2D.whiteTexture);
        GUI.color = new Color(1f, 0.13f, 0.2f, 1f);
        GUI.DrawTexture(new Rect(x, y, 3f, height), Texture2D.whiteTexture);

        GUI.color = new Color(0.18f, 0.025f, 0.04f, 1f);
        GUI.DrawTexture(new Rect(x + 12f, y + 29f, width - 24f, 7f), Texture2D.whiteTexture);
        GUI.color = fill <= 0.3f ? new Color(1f, 0.22f, 0.18f) : new Color(0.92f, 0.12f, 0.2f);
        if (fill > 0f)
            GUI.DrawTexture(new Rect(x + 12f, y + 29f, (width - 24f) * fill, 7f), Texture2D.whiteTexture);

        GUIStyle label = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleLeft,
            fontSize = 11,
            fontStyle = FontStyle.Bold
        };
        label.normal.textColor = new Color(0.72f, 0.69f, 0.72f);
        GUI.color = Color.white;
        GUI.Label(new Rect(x + 12f, y + 5f, 110f, 18f), "VITALS", label);
        GUIStyle value = new GUIStyle(label)
        {
            alignment = TextAnchor.MiddleRight,
            fontSize = 16
        };
        value.normal.textColor = Color.white;
        value.richText = true;
        GUI.Label(new Rect(x + 126f, y + 2f, width - 138f, 22f),
            currentHealth.Value + " <color=#77747b>/ " + MaxHealth + "</color>", value);
        GUI.color = previousColor;
    }

    private void DrawOverheadHealthBar()
    {
        if (currentHealth.Value <= 0)
            return;

        Camera viewCamera = Camera.main;
        if (viewCamera == null)
            return;

        Vector3 screenPosition = viewCamera.WorldToScreenPoint(
            transform.position + Vector3.up * 1.35f);

        if (screenPosition.z <= 0f || IsHealthBarOccluded(viewCamera, transform.position + Vector3.up * 1.35f))
            return;

        const float width = 110f;
        const float height = 28f;
        float x = screenPosition.x - width * 0.5f;
        float y = Screen.height - screenPosition.y - height * 0.5f;
        float fill = MaxHealth > 0
            ? Mathf.Clamp01((float)currentHealth.Value / MaxHealth)
            : 0f;

        Color previousColor = GUI.color;

        // Names are only shown over teammates.
        if (MatchManager.LocalTeam >= 0 && Team == MatchManager.LocalTeam)
        {
            if (nameStyle == null)
            {
                nameStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.LowerCenter,
                    fontSize = 13,
                    fontStyle = FontStyle.Bold
                };
            }

            GUI.color = MatchManager.GetTeamColor(Team);
            GUI.Label(new Rect(x - 40f, y - 21f, width + 80f, 20f), ScoreBoard.NameOf(OwnerClientId), nameStyle);
        }

        GUI.color = new Color(0.16f, 0.025f, 0.025f, 0.95f);
        GUI.Box(new Rect(x, y, width, 11f), GUIContent.none);

        GUI.color = new Color(0.9f, 0.08f, 0.08f, 1f);
        GUI.Box(new Rect(x + 2f, y + 2f, (width - 4f) * fill, 7f), GUIContent.none);

        GUI.color = Color.white;
        GUI.Label(new Rect(x, y + 11f, width, 16f),
            $"{currentHealth.Value} / {MaxHealth}");
        GUI.color = previousColor;
    }
}
