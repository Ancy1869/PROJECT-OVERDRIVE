using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// The training room: the host alone on the picked map with target dummies, damage numbers,
/// endless credits / charges / ultimate and an agent switch (T). Lives on the MatchManager, which
/// stays in its "waiting for players" phase (free practice) the whole time.
/// </summary>
public sealed class TrainingRoom : MonoBehaviour
{
    /// <summary>Set by the lobby before it starts the local host.</summary>
    public static bool Active;

    private const int DummyTeam = 1;
    private const float RespawnSeconds = 2f;

    private struct Number
    {
        public Vector3 Position;
        public int Amount;
        public float Born;
    }

    private static readonly List<Number> numbers = new List<Number>();
    private static float burstDamage;
    private static float burstStarted;
    private static float burstLastHit;

    // distance from the own spawn towards the middle, sideways offset, walk width
    private static readonly Vector3[] Spots =
    {
        new Vector3(6f, -2f, 0f),
        new Vector3(11f, 3f, 0f),
        new Vector3(18f, -1f, 0f),
        new Vector3(10f, -4f, 3f),
    };

    private readonly TrainingDummy[] dummies = new TrainingDummy[4];
    private readonly float[] respawnAt = new float[4];
    private bool walking = true;
    private float nextRefill;
    private Vector3 start;
    private bool hasStart;

    private GUIStyle textStyle;
    private GUIStyle numberStyle;
    private GUIStyle buttonStyle;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Active = false;
        numbers.Clear();
        burstDamage = 0f;
    }

    /// <summary>Server: a dummy took damage.</summary>
    public static void Record(Vector3 position, int amount)
    {
        numbers.Add(new Number { Position = position + Vector3.up * 1.3f, Amount = amount, Born = Time.time });

        if (Time.time - burstLastHit > 2f)
        {
            burstDamage = 0f;
            burstStarted = Time.time;
        }

        burstDamage += amount;
        burstLastHit = Time.time;
    }

    private void Update()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer)
            return;

        if (Keyboard.current != null && Keyboard.current.tKey.wasPressedThisFrame && !SettingsMenu.IsOpen)
        {
            if (GameMenus.Current == GameMenu.Training)
                GameMenus.Close();
            else if (GameMenus.Current == GameMenu.None)
                GameMenus.Open(GameMenu.Training);
        }

        if (!hasStart)
        {
            NetworkObject player = manager.LocalClient != null ? manager.LocalClient.PlayerObject : null;
            if (player == null || !player.IsSpawned)
                return;

            start = player.transform.position;
            hasStart = true;
        }

        if (Time.time >= nextRefill && LoadoutManager.Instance != null)
        {
            nextRefill = Time.time + 0.5f;
            LoadoutManager.Instance.ServerRefill(manager.LocalClientId);
        }

        for (int i = 0; i < dummies.Length; i++)
        {
            if (dummies[i] != null)
            {
                respawnAt[i] = Time.time + RespawnSeconds;
                continue;
            }

            if (Time.time >= respawnAt[i])
                dummies[i] = Spawn(manager, i);
        }

        numbers.RemoveAll(number => Time.time - number.Born > 0.9f);
    }

    private TrainingDummy Spawn(NetworkManager manager, int index)
    {
        GameObject prefab = manager.NetworkConfig.PlayerPrefab;
        if (prefab == null)
            return null;

        Vector3 forward = new Vector3(-start.x, 0f, -start.z);
        forward = forward.sqrMagnitude > 1f ? forward.normalized : Vector3.forward;
        Vector3 side = new Vector3(forward.z, 0f, -forward.x);

        Vector3 spot = Spots[index];
        Vector3 position = FreeSpot(start + forward * spot.x + side * spot.y, side);

        GameObject instance = Instantiate(prefab, position, Quaternion.LookRotation(-forward));
        TrainingDummy dummy = instance.AddComponent<TrainingDummy>();
        dummy.Home = position;
        dummy.Side = side;
        dummy.Walk = walking ? spot.z : 0f;

        instance.GetComponent<NetworkObject>().Spawn(true);

        NetworkPlayerHealth health = instance.GetComponent<NetworkPlayerHealth>();
        health.ServerSetTeam(DummyTeam);
        health.ServerApplyHero(HeroCatalog.DefaultHeroId);
        return dummy;
    }

    /// <summary>The wanted point, or the closest one nearby where a body does not stick in a box.</summary>
    private static Vector3 FreeSpot(Vector3 wanted, Vector3 side)
    {
        Vector3 forward = new Vector3(-side.z, 0f, side.x);
        for (int ring = 0; ring < 6; ring++)
        {
            for (int step = 0; step < 8; step++)
            {
                Vector3 offset = Quaternion.Euler(0f, step * 45f, 0f) * forward * (ring * 1.2f);
                Vector3 point = wanted + offset;
                if (!Physics.CheckCapsule(point - Vector3.up * 0.4f, point + Vector3.up * 0.5f, 0.5f,
                        Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    return point;
            }
        }

        return wanted;
    }

    private void SwitchAgent(int heroId)
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (LoadoutManager.Instance == null || MatchManager.Instance == null)
            return;

        LoadoutManager.Instance.ServerSetHero(manager.LocalClientId, heroId);
        MatchManager.Instance.ServerRespawnNow(manager.LocalClientId);
        GameMenus.Close();
    }

    private void OnGUI()
    {
        if (textStyle == null)
        {
            textStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            numberStyle = new GUIStyle(GUI.skin.label) { fontSize = 24, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 16, fontStyle = FontStyle.Bold };
        }

        DrawNumbers();

        float seconds = Mathf.Max(1f, burstLastHit - burstStarted);
        string stats = burstDamage > 0f
            ? "DAMAGE " + Mathf.RoundToInt(burstDamage) + "   |   PER SECOND " + Mathf.RoundToInt(burstDamage / seconds)
            : "Shoot a dummy to see your damage.";
        GUI.Box(new Rect(Screen.width - 340f, 120f, 328f, 78f), string.Empty);
        GUI.Label(new Rect(Screen.width - 328f, 124f, 310f, 22f), "TRAINING   T: menu   F10: lobby", textStyle);
        GUI.Label(new Rect(Screen.width - 328f, 148f, 310f, 22f), stats, textStyle);
        GUI.Label(new Rect(Screen.width - 328f, 172f, 310f, 22f), "Endless credits, charges and ultimate", textStyle);

        if (GameMenus.Current == GameMenu.Training)
            DrawMenu();
    }

    private void DrawNumbers()
    {
        Camera view = Camera.main;
        if (view == null)
            return;

        Color previous = GUI.color;
        foreach (Number number in numbers)
        {
            float age = Time.time - number.Born;
            Vector3 screen = view.WorldToScreenPoint(number.Position + Vector3.up * age);
            if (screen.z <= 0f)
                continue;

            GUI.color = new Color(1f, 0.85f, 0.2f, 1f - age);
            GUI.Label(new Rect(screen.x - 40f, Screen.height - screen.y - 16f, 80f, 32f), number.Amount.ToString(), numberStyle);
        }

        GUI.color = previous;
    }

    private void DrawMenu()
    {
        const float width = 460f;
        int rows = (HeroCatalog.Count + 1) / 2;
        float height = 150f + rows * 44f;
        float x = (Screen.width - width) * 0.5f;
        float y = (Screen.height - height) * 0.5f;

        GUI.Box(new Rect(x, y, width, height), "TRAINING");
        GUI.Label(new Rect(x + 16f, y + 28f, width - 32f, 22f), "Switch agent", textStyle);

        for (int i = 0; i < HeroCatalog.Count; i++)
        {
            Rect button = new Rect(x + 16f + (i % 2) * 218f, y + 54f + (i / 2) * 44f, 210f, 38f);
            if (GUI.Button(button, HeroCatalog.Get(i).Name.ToUpperInvariant(), buttonStyle))
                SwitchAgent(i);
        }

        float bottom = y + 62f + rows * 44f;
        if (GUI.Button(new Rect(x + 16f, bottom, 210f, 34f), walking ? "DUMMY: WALKING" : "DUMMY: STANDING", buttonStyle))
        {
            walking = !walking;
            for (int i = 0; i < dummies.Length; i++)
            {
                if (dummies[i] == null)
                    continue;

                dummies[i].Walk = walking ? Spots[i].z : 0f;
            }
        }

        if (GUI.Button(new Rect(x + 234f, bottom, 210f, 34f), "CLOSE", buttonStyle))
            GameMenus.Close();

        if (GUI.Button(new Rect(x + 16f, bottom + 42f, width - 32f, 34f), "BACK TO LOBBY", buttonStyle))
        {
            GameMenus.Close();
            MatchmakingFlow.LeaveMatch();
        }
    }
}
