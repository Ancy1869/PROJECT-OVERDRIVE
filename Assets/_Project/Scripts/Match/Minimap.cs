using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Top left: the map from above (north up) with walls, teammates, zone, capture zones and build
/// sockets. Enemies only show while a camera reveals them. Local UI, added by the MatchManager.
/// </summary>
public sealed class Minimap : MonoBehaviour
{
    private const float Size = 250f;
    private static readonly string[] MapRoots = { "Skirmish Map", "Foundry Map", "Harbor Map", "Citadel Map" };

    private struct Shape
    {
        public Collider Collider;
        public Rect World; // x / z in metres
        public bool Tall;
    }

    private readonly List<Shape> shapes = new List<Shape>();
    private GameObject map;
    private Rect bounds;
    private NetworkPlayerHealth[] players = new NetworkPlayerHealth[0];
    private float nextRefresh;

    private void Update()
    {
        if (Time.unscaledTime < nextRefresh)
            return;

        nextRefresh = Time.unscaledTime + 0.2f;
        players = FindObjectsByType<NetworkPlayerHealth>(FindObjectsSortMode.None);

        if (map == null || !map.activeInHierarchy)
            ReadMap();
    }

    private void ReadMap()
    {
        shapes.Clear();
        map = null;
        foreach (string rootName in MapRoots)
        {
            map = GameObject.Find(rootName);
            if (map != null)
                break;
        }

        if (map == null)
            return;

        bool first = true;
        foreach (BoxCollider box in map.GetComponentsInChildren<BoxCollider>(true))
        {
            // Bounds of an inactive door are empty, so compute them from the transform.
            Vector3 center = box.transform.position;
            Vector3 size = box.transform.rotation * Vector3.Scale(box.size, box.transform.lossyScale);
            Rect rect = new Rect(0f, 0f, Mathf.Abs(size.x), Mathf.Abs(size.z))
            {
                center = new Vector2(center.x, center.z)
            };

            if (box.name.StartsWith("Floor"))
            {
                bounds = rect;
                first = false;
                continue;
            }

            if (box.name.StartsWith("Spawn Pad") || box.name == "Prop Decoration" || box.name == "Trim")
                continue;

            shapes.Add(new Shape { Collider = box, World = rect, Tall = Mathf.Abs(size.y) >= 3f });
        }

        if (first)
            map = null;
    }

    private void OnGUI()
    {
        MatchManager match = MatchManager.Instance;
        if (Event.current.type != EventType.Repaint || map == null || match == null || !match.IsSpawned
            || match.Phase == MatchPhase.HeroSelect || match.Phase == MatchPhase.MatchEnd
            || NetworkManager.Singleton == null || NetworkManager.Singleton.SpawnManager == null)
            return;

        float scale = Size / Mathf.Max(bounds.width, bounds.height);
        Rect panel = new Rect(12f, 12f, bounds.width * scale, bounds.height * scale);
        Fill(panel, new Color(0.04f, 0.05f, 0.08f, 0.78f));

        foreach (Shape shape in shapes)
        {
            if (shape.Collider == null || !shape.Collider.gameObject.activeInHierarchy)
                continue; // open door, broken wall

            Vector2 a = ToMap(panel, scale, shape.World.xMin, shape.World.yMax);
            Color color = shape.Collider.name == "Prop Door" ? new Color(0.9f, 0.3f, 0.8f)
                : shape.Collider.name == "Prop Breakable" ? new Color(0.95f, 0.65f, 0.25f)
                : shape.Tall ? new Color(0.85f, 0.87f, 0.92f, 0.9f) : new Color(0.5f, 0.62f, 0.75f, 0.8f);
            Fill(new Rect(a.x, a.y, Mathf.Max(1f, shape.World.width * scale), Mathf.Max(1f, shape.World.height * scale)), color);
        }

        foreach (CaptureZone zone in CaptureZone.All)
        {
            if (zone != null)
            {
                Dot(panel, scale, zone.transform.position, 12f,
                    zone.OwnerTeam >= 0 ? MatchManager.GetTeamColor(zone.OwnerTeam) : new Color(0.4f, 0.9f, 0.5f, 0.8f));
            }
        }

        match.ForEachSocket((position, owner) => Dot(panel, scale, position, 6f,
            owner >= 0 ? MatchManager.GetTeamColor(owner) : new Color(1f, 0.82f, 0.2f)));

        if (match.Phase == MatchPhase.Live)
            DrawZone(panel, scale, match);

        DrawPlayers(panel, scale, match);
    }

    private void DrawPlayers(Rect panel, float scale, MatchManager match)
    {
        NetworkObject local = NetworkManager.Singleton.SpawnManager.GetLocalPlayerObject();

        foreach (NetworkPlayerHealth player in players)
        {
            if (player == null || !player.IsSpawned || player.CurrentHealth <= 0)
                continue;

            if (local != null && player.NetworkObject == local)
            {
                // Yourself: white, with a short line where you look.
                Dot(panel, scale, player.transform.position, 8f, Color.white);
                for (int step = 1; step <= 4; step++)
                    Dot(panel, scale, player.transform.position + player.transform.forward * (step * 2.5f / scale), 2f, Color.white);
            }
            else if (player.Team == match.LocalTeam)
            {
                Dot(panel, scale, player.transform.position, 7f, MatchManager.GetTeamColor(player.Team));
            }
            else if (match.IsRevealed(player.OwnerClientId))
            {
                Dot(panel, scale, player.transform.position, 7f, new Color(1f, 0.2f, 0.2f));
            }
        }
    }

    private void DrawZone(Rect panel, float scale, MatchManager match)
    {
        float radius = match.GetZoneRadius();
        const int points = 90;
        for (int i = 0; i < points; i++)
        {
            float angle = i * Mathf.PI * 2f / points;
            Vector3 position = new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
            if (bounds.Contains(new Vector2(position.x, position.z)))
                Dot(panel, scale, position, 2f, new Color(0.8f, 0.4f, 1f));
        }
    }

    private Vector2 ToMap(Rect panel, float scale, float x, float z)
    {
        return new Vector2(panel.x + (x - bounds.xMin) * scale, panel.y + (bounds.yMax - z) * scale);
    }

    private void Dot(Rect panel, float scale, Vector3 world, float size, Color color)
    {
        Vector2 point = ToMap(panel, scale, world.x, world.z);
        Fill(new Rect(point.x - size * 0.5f, point.y - size * 0.5f, size, size), color);
    }

    private static void Fill(Rect rect, Color color)
    {
        Color previous = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = previous;
    }
}
