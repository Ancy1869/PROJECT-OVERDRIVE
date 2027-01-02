using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// The card-table arena of the CARDTRICK ultimate "House of Cards".
/// The geometry is built at runtime on EVERY machine at the same world position, far below the
/// map: the owner walks on it (its CharacterController), the server raycasts into it. One arena
/// per team index, so both teams can use the ultimate at the same time.
/// </summary>
public static class HouseOfCardsArena
{
    public const int ArenaCount = 2;
    public const float Size = 40f;

    private const float WallHeight = 14f;
    private const float Spacing = 150f;
    private const float BaseHeight = -300f;
    private const float StandHeight = 1.1f; // player pivot above the floor (capsule is 2 m tall)

    private static GameObject root;

    public static Vector3 GetOrigin(int index)
    {
        return new Vector3(index * Spacing, BaseHeight, 0f);
    }

    /// <summary>True if a position is inside (or right above) one of the arenas.</summary>
    public static bool Contains(Vector3 position)
    {
        if (position.y > BaseHeight + 60f || position.y < BaseHeight - 30f)
            return false;

        for (int i = 0; i < ArenaCount; i++)
        {
            Vector3 delta = position - GetOrigin(i);
            if (Mathf.Abs(delta.x) <= Size * 0.5f + 5f && Mathf.Abs(delta.z) <= Size * 0.5f + 5f)
                return true;
        }

        return false;
    }

    /// <summary>Where the ultimate's user stands (south end, looks north).</summary>
    public static Vector3 GetCasterSpot(int index)
    {
        return GetOrigin(index) + new Vector3(0f, StandHeight, -Size * 0.5f + 5f);
    }

    /// <summary>Where the pulled-in enemies stand (north end in a row, look south).</summary>
    public static Vector3 GetEnemySpot(int index, int number, int count)
    {
        float x = (number - (count - 1) * 0.5f) * 4f;
        return GetOrigin(index) + new Vector3(x, StandHeight, Size * 0.5f - 5f);
    }

    /// <summary>Builds the arenas once per scene (cheap to call repeatedly).</summary>
    public static void EnsureBuilt()
    {
        if (root != null)
            return;

        root = new GameObject("House of Cards Arenas");
        for (int i = 0; i < ArenaCount; i++)
            BuildArena(i, root.transform);
    }

    private static void BuildArena(int index, Transform parent)
    {
        GameObject arena = new GameObject("Arena " + index);
        arena.transform.SetParent(parent, false);
        arena.transform.position = GetOrigin(index);

        Color felt = new Color(0.05f, 0.33f, 0.16f);
        Color wall = new Color(0.28f, 0.05f, 0.09f);
        Color card = new Color(0.95f, 0.93f, 0.88f);

        // Table: the top surface is at the arena origin height.
        CreateBlock("Table", arena.transform, new Vector3(0f, -0.5f, 0f), new Vector3(Size, 1f, Size), 0f, felt);

        // Walls all around, too high to jump or leap over.
        float half = Size * 0.5f + 0.5f;
        CreateBlock("Wall N", arena.transform, new Vector3(0f, WallHeight * 0.5f, half), new Vector3(Size + 2f, WallHeight, 1f), 0f, wall);
        CreateBlock("Wall S", arena.transform, new Vector3(0f, WallHeight * 0.5f, -half), new Vector3(Size + 2f, WallHeight, 1f), 0f, wall);
        CreateBlock("Wall E", arena.transform, new Vector3(half, WallHeight * 0.5f, 0f), new Vector3(1f, WallHeight, Size + 2f), 0f, wall);
        CreateBlock("Wall W", arena.transform, new Vector3(-half, WallHeight * 0.5f, 0f), new Vector3(1f, WallHeight, Size + 2f), 0f, wall);

        // Giant playing cards standing up as cover.
        CreateBlock("Cover Card 1", arena.transform, new Vector3(-8f, 2.3f, 0f), new Vector3(3.4f, 4.6f, 0.35f), 20f, card);
        CreateBlock("Cover Card 2", arena.transform, new Vector3(8f, 2.3f, 0f), new Vector3(3.4f, 4.6f, 0.35f), -20f, card);
        CreateBlock("Cover Card 3", arena.transform, new Vector3(0f, 0.9f, 1f), new Vector3(4.4f, 1.8f, 0.35f), 0f, card);

        // Warm light above the table so the arena does not look like a hole in the sky.
        if (!Application.isBatchMode)
        {
            GameObject lightObject = new GameObject("Table Light");
            lightObject.transform.SetParent(arena.transform, false);
            lightObject.transform.localPosition = new Vector3(0f, 10f, 0f);

            Light tableLight = lightObject.AddComponent<Light>();
            tableLight.type = LightType.Point;
            tableLight.range = 50f;
            tableLight.intensity = 3f;
            tableLight.color = new Color(1f, 0.85f, 0.65f);
            tableLight.shadows = LightShadows.None;
        }
    }

    private static void CreateBlock(string name, Transform parent, Vector3 localPosition, Vector3 size, float yaw, Color color)
    {
        GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
        block.name = name;
        block.transform.SetParent(parent, false);
        block.transform.localPosition = localPosition;
        block.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        block.transform.localScale = size;

        Renderer blockRenderer = block.GetComponent<Renderer>();
        if (blockRenderer != null)
            blockRenderer.sharedMaterial = RuntimeMaterials.Unlit(color);
    }
}

/// <summary>
/// Server-side logic of the "House of Cards" ultimate: pulls the enemies around the user into the
/// arena, runs the duel, and sends everybody who is still alive back to where they were.
/// </summary>
public static class HouseOfCards
{
    private sealed class Participant
    {
        public ulong ClientId;
        public NetworkPlayerHealth Health;
        public Vector3 ReturnPosition;
        public float ReturnYaw;
        public bool IsCaster;
    }

    private sealed class Session
    {
        public int ArenaIndex;
        public float EndsAt;
        public Coroutine Routine;
        public readonly List<Participant> Participants = new List<Participant>();
    }

    // key = arena index (= team of the user)
    private static readonly Dictionary<int, Session> sessions = new Dictionary<int, Session>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        sessions.Clear();
    }

    private static int ArenaFor(int team)
    {
        return Mathf.Clamp(team, 0, HouseOfCardsArena.ArenaCount - 1);
    }

    private static bool IsParticipant(ulong clientId)
    {
        foreach (Session session in sessions.Values)
        {
            foreach (Participant participant in session.Participants)
            {
                if (participant.ClientId == clientId)
                    return true;
            }
        }

        return false;
    }

    private static bool IsAlive(Participant participant)
    {
        // A dead player's object is despawned and destroyed, so the reference turns null.
        return participant.Health != null
            && participant.Health.IsSpawned
            && participant.Health.CurrentHealth > 0;
    }

    private static List<NetworkPlayerHealth> CollectEnemies(NetworkManager manager, NetworkPlayerHealth caster, float radius)
    {
        List<NetworkPlayerHealth> result = new List<NetworkPlayerHealth>();
        Vector3 center = caster.transform.position;

        foreach (NetworkClient client in manager.ConnectedClientsList)
        {
            NetworkObject playerObject = client.PlayerObject;
            if (playerObject == null || !playerObject.IsSpawned)
                continue;

            NetworkPlayerHealth health = playerObject.GetComponent<NetworkPlayerHealth>();
            if (health == null || health == caster || health.CurrentHealth <= 0)
                continue;

            if (health.Team == caster.Team)
                continue;

            if (IsParticipant(health.OwnerClientId))
                continue;

            if (Vector3.Distance(center, health.transform.position) <= radius)
                result.Add(health);
        }

        return result;
    }

    /// <summary>True if the ultimate would catch at least one enemy (so it is not wasted).</summary>
    public static bool ServerCanBegin(PlayerAbilities user, float radius)
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer || user == null)
            return false;

        NetworkPlayerHealth casterHealth = user.GetComponent<NetworkPlayerHealth>();
        if (casterHealth == null)
            return false;

        if (sessions.ContainsKey(ArenaFor(casterHealth.Team)) || IsParticipant(casterHealth.OwnerClientId))
            return false;

        return CollectEnemies(manager, casterHealth, radius).Count > 0;
    }

    public static void ServerBegin(PlayerAbilities user, float radius, float seconds)
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer || user == null)
            return;

        NetworkPlayerHealth casterHealth = user.GetComponent<NetworkPlayerHealth>();
        if (casterHealth == null)
            return;

        int arena = ArenaFor(casterHealth.Team);
        if (sessions.ContainsKey(arena) || IsParticipant(casterHealth.OwnerClientId))
            return;

        List<NetworkPlayerHealth> enemies = CollectEnemies(manager, casterHealth, radius);
        if (enemies.Count == 0)
            return;

        Session session = new Session
        {
            ArenaIndex = arena,
            EndsAt = Time.time + seconds
        };

        // The user first: index 0 is always the caster.
        session.Participants.Add(new Participant
        {
            ClientId = casterHealth.OwnerClientId,
            Health = casterHealth,
            ReturnPosition = casterHealth.transform.position,
            ReturnYaw = casterHealth.transform.eulerAngles.y,
            IsCaster = true
        });

        for (int i = 0; i < enemies.Count; i++)
        {
            session.Participants.Add(new Participant
            {
                ClientId = enemies[i].OwnerClientId,
                Health = enemies[i],
                ReturnPosition = enemies[i].transform.position,
                ReturnYaw = enemies[i].transform.eulerAngles.y,
                IsCaster = false
            });
        }

        sessions[arena] = session;

        // Everybody goes to the table: the caster at one end, the enemies facing him.
        int enemyNumber = 0;
        foreach (Participant participant in session.Participants)
        {
            PlayerAbilities abilities = participant.Health.GetComponent<PlayerAbilities>();
            if (abilities == null)
                continue;

            Vector3 spot;
            float yaw;
            if (participant.IsCaster)
            {
                spot = HouseOfCardsArena.GetCasterSpot(arena);
                yaw = 0f;
            }
            else
            {
                spot = HouseOfCardsArena.GetEnemySpot(arena, enemyNumber, enemies.Count);
                yaw = 180f;
                enemyNumber++;
            }

            abilities.ServerCardSwirl(participant.ReturnPosition);
            abilities.ServerTeleport(spot, yaw);
            abilities.ServerShowArenaBanner(seconds, participant.IsCaster);
        }

        session.Routine = manager.StartCoroutine(Run(manager, session));
    }

    private static IEnumerator Run(NetworkManager manager, Session session)
    {
        bool casterWon = false;

        while (true)
        {
            yield return new WaitForSeconds(0.1f);

            if (manager == null || !manager.IsListening || !manager.IsServer)
                yield break;

            // The duel is over when the caster is dead, every enemy is dead, or the time is up.
            if (!IsAlive(session.Participants[0]))
                break;

            int enemiesAlive = 0;
            for (int i = 1; i < session.Participants.Count; i++)
            {
                if (IsAlive(session.Participants[i]))
                    enemiesAlive++;
            }

            if (enemiesAlive == 0)
            {
                casterWon = true;
                break;
            }

            if (Time.time >= session.EndsAt)
                break;
        }

        if (casterWon)
        {
            PlayerAbilities casterAbilities = PlayerAbilities.FindFor(session.Participants[0].ClientId);
            if (casterAbilities != null)
                casterAbilities.ServerSay(VoiceEvent.UltimateWin);

            yield return new WaitForSeconds(1.2f);
        }

        Finish(session);
    }

    /// <summary>Everybody who is still alive goes back to where the ultimate was used.</summary>
    private static void Finish(Session session)
    {
        if (!sessions.TryGetValue(session.ArenaIndex, out Session current) || current != session)
            return; // already aborted

        sessions.Remove(session.ArenaIndex);

        foreach (Participant participant in session.Participants)
        {
            if (!IsAlive(participant))
                continue;

            PlayerAbilities abilities = participant.Health.GetComponent<PlayerAbilities>();
            if (abilities == null)
                continue;

            abilities.ServerCardSwirl(participant.Health.transform.position);
            abilities.ServerTeleport(participant.ReturnPosition, participant.ReturnYaw);
            if (participant.IsCaster)
                abilities.ServerRecoverSoulDrops(participant.ReturnPosition);
            abilities.ServerShowArenaBanner(0f, participant.IsCaster);
            abilities.ServerCardSwirl(participant.ReturnPosition);
        }
    }

    /// <summary>New round / new match: stop everything (players get fresh objects anyway).</summary>
    public static void ServerAbortAll()
    {
        NetworkManager manager = NetworkManager.Singleton;

        foreach (Session session in sessions.Values)
        {
            if (manager != null && session.Routine != null)
                manager.StopCoroutine(session.Routine);
        }

        sessions.Clear();
    }
}
