using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Minimap in the style of tactical shooters: the map as a drawn plan (top left, M = large),
/// agent icons with view cones, capture zones A / B, sockets, doors and ziplines. Enemies show
/// while a teammate can see them or a camera reveals them, then as "?" where they were last.
/// The own spawn is always on the left. Local UI, added by the MatchManager.
/// </summary>
public sealed class Minimap : MonoBehaviour
{
    private const float PixelsPerMetre = 5f;   // of the drawn plan
    private const float SmallSize = 310f;      // longer side at 1080p
    private const float SightRange = 60f;
    private const float SightHalfAngle = 50f;
    private const float LastSeenSeconds = 4f;
    private static readonly string[] MapRoots = { "Skirmish Map", "Foundry Map", "Citadel Map" };

    private struct Seen
    {
        public Vector3 Position;
        public float At;
        public int Hero;
    }

    private readonly Dictionary<ulong, Seen> enemies = new Dictionary<ulong, Seen>();
    private readonly List<Vector3> switches = new List<Vector3>();
    private readonly List<BoxCollider> dynamicBoxes = new List<BoxCollider>(); // doors, breakable walls
    private GameObject map;
    private Rect bounds; // x / z of the floor in metres
    private Texture2D plan;
    private Texture2D disc;
    private Texture2D ring;
    private Texture2D arrow;
    private Texture2D cone;
    private NetworkPlayerHealth[] players = new NetworkPlayerHealth[0];
    private float nextRefresh;
    private bool large;
    private GUIStyle textStyle;

    // set while drawing
    private Rect panel;
    private float scale;
    private bool flipped;
    private float ui;

    private void Update()
    {
        if (Keyboard.current != null && Keyboard.current.mKey.wasPressedThisFrame && !GameMenus.AnyOpen)
            large = !large;

        if (Time.unscaledTime < nextRefresh)
            return;

        nextRefresh = Time.unscaledTime + 0.15f;
        players = FindObjectsByType<NetworkPlayerHealth>(FindObjectsSortMode.None);

        if (map == null || !map.activeInHierarchy)
            ReadMap();

        LookForEnemies();
    }

    private void OnDestroy()
    {
        foreach (Texture2D texture in new[] { plan, disc, ring, arrow, cone })
        {
            if (texture != null)
                Destroy(texture);
        }
    }

    // ------------------------------------------------------------------- plan

    private void ReadMap()
    {
        map = null;
        foreach (string rootName in MapRoots)
        {
            map = GameObject.Find(rootName);
            if (map != null)
                break;
        }

        if (map == null)
            return;

        BoxCollider[] boxes = map.GetComponentsInChildren<BoxCollider>(true);
        BoxCollider floor = null;
        foreach (BoxCollider box in boxes)
        {
            if (box.name.StartsWith("Floor"))
                floor = box;
        }

        if (floor == null)
        {
            map = null;
            return;
        }

        bounds = WorldRect(floor, out _);
        enemies.Clear();
        dynamicBoxes.Clear();

        int width = Mathf.RoundToInt(bounds.width * PixelsPerMetre);
        int height = Mathf.RoundToInt(bounds.height * PixelsPerMetre);
        Color32[] pixels = new Color32[width * height];
        Fill(pixels, width, height, bounds, 0, 0, new Color32(70, 76, 90, 235));

        // A faint 10 m grid helps judging distances.
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (x % 50 == 0 || y % 50 == 0)
                    pixels[y * width + x] = new Color32(80, 87, 102, 235);
            }
        }

        List<Rect> low = new List<Rect>();
        List<Rect> tall = new List<Rect>();
        foreach (BoxCollider box in boxes)
        {
            if (box == floor || box.name == "Prop Decoration" || box.name == "Trim")
                continue;

            if (box.name == "Prop Door" || box.name == "Prop Breakable")
            {
                dynamicBoxes.Add(box);
                continue;
            }

            Rect rect = WorldRect(box, out float boxHeight);
            if (box.name.StartsWith("Spawn Pad"))
            {
                Color32 tint = rect.center.x < 0f ? new Color32(48, 92, 140, 235) : new Color32(140, 70, 58, 235);
                Fill(pixels, width, height, rect, 0, 0, tint);
            }
            else if (boxHeight >= 3f)
            {
                tall.Add(rect);
            }
            else
            {
                low.Add(rect);
            }
        }

        // Shadows first, then dark outlines, then the faces: overlapping walls merge cleanly.
        foreach (Rect rect in tall)
            Fill(pixels, width, height, rect, 0, 5, new Color32(34, 37, 46, 235));
        foreach (Rect rect in low)
            Fill(pixels, width, height, rect, 2, 0, new Color32(40, 44, 54, 255));
        foreach (Rect rect in low)
            Fill(pixels, width, height, rect, 0, 0, new Color32(128, 137, 156, 255));
        foreach (Rect rect in tall)
            Fill(pixels, width, height, rect, 2, 0, new Color32(28, 30, 38, 255));
        foreach (Rect rect in tall)
            Fill(pixels, width, height, rect, 0, 0, new Color32(214, 218, 228, 255));

        if (plan != null)
            Destroy(plan);

        plan = new Texture2D(width, height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        plan.SetPixels32(pixels);
        plan.Apply();
    }

    /// <summary>Footprint from the transform, so inactive doors work too.</summary>
    private static Rect WorldRect(BoxCollider box, out float height)
    {
        Vector3 center = box.transform.position;
        Vector3 size = box.transform.rotation * Vector3.Scale(box.size, box.transform.lossyScale);
        height = Mathf.Abs(size.y);
        return new Rect(center.x - Mathf.Abs(size.x) * 0.5f, center.z - Mathf.Abs(size.z) * 0.5f,
            Mathf.Abs(size.x), Mathf.Abs(size.z));
    }

    private void Fill(Color32[] pixels, int width, int height, Rect world, int grow, int shadowDrop, Color32 color)
    {
        int x0 = Mathf.RoundToInt((world.x - bounds.x) * PixelsPerMetre) - grow;
        int y0 = Mathf.RoundToInt((world.y - bounds.y) * PixelsPerMetre) - grow;
        int x1 = Mathf.RoundToInt((world.x + world.width - bounds.x) * PixelsPerMetre) + grow;
        int y1 = Mathf.RoundToInt((world.y + world.height - bounds.y) * PixelsPerMetre) + grow;

        if (shadowDrop > 0)
        {
            x0 += shadowDrop;
            x1 += shadowDrop;
            y0 -= shadowDrop;
            y1 -= shadowDrop;
        }

        for (int y = Mathf.Max(0, y0); y < Mathf.Min(height, y1); y++)
        {
            for (int x = Mathf.Max(0, x0); x < Mathf.Min(width, x1); x++)
                pixels[y * width + x] = color;
        }
    }

    // ---------------------------------------------------------------- spotting

    private void LookForEnemies()
    {
        MatchManager match = MatchManager.Instance;
        if (match == null || !match.IsSpawned)
            return;

        foreach (NetworkPlayerHealth enemy in players)
        {
            if (enemy == null || !enemy.IsSpawned || enemy.Team == MatchManager.LocalTeam || enemy.Team < 0)
                continue;

            if (enemy.CurrentHealth <= 0)
            {
                enemies.Remove(enemy.OwnerClientId);
                continue;
            }

            bool spotted = match.IsRevealed(enemy.OwnerClientId);
            foreach (NetworkPlayerHealth ally in players)
            {
                if (spotted)
                    break;

                if (ally != null && ally.IsSpawned && ally.CurrentHealth > 0 && ally.Team == MatchManager.LocalTeam)
                    spotted = CanSee(ally.transform, enemy.transform.position);
            }

            if (spotted)
            {
                enemies[enemy.OwnerClientId] = new Seen
                {
                    Position = enemy.transform.position,
                    At = Time.time,
                    Hero = enemy.HeroId
                };
            }
        }
    }

    private static bool CanSee(Transform viewer, Vector3 target)
    {
        Vector3 from = viewer.position + Vector3.up * 0.6f;
        Vector3 delta = target + Vector3.up * 0.4f - from;
        float distance = delta.magnitude;
        if (distance > SightRange || distance < 0.1f
            || Vector3.Angle(viewer.forward, new Vector3(delta.x, 0f, delta.z)) > SightHalfAngle)
            return false;

        foreach (RaycastHit hit in Physics.RaycastAll(
            from, delta / distance, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.GetComponentInParent<NetworkObject>() == null)
                return false; // a wall is in the way
        }

        return true;
    }

    // ----------------------------------------------------------------- drawing

    private void OnGUI()
    {
        MatchManager match = MatchManager.Instance;
        if (Event.current.type != EventType.Repaint || plan == null || match == null || !match.IsSpawned
            || match.Phase == MatchPhase.HeroSelect || match.Phase == MatchPhase.MatchEnd
            || NetworkManager.Singleton == null || NetworkManager.Singleton.SpawnManager == null)
            return;

        EnsureIcons();

        ui = Mathf.Max(0.6f, Screen.height / 1080f);
        flipped = MatchManager.LocalTeam == 1;
        scale = large
            ? Mathf.Min(Screen.width * 0.7f / bounds.width, Screen.height * 0.75f / bounds.height)
            : SmallSize * ui / Mathf.Max(bounds.width, bounds.height);

        float width = bounds.width * scale;
        float height = bounds.height * scale;
        panel = large
            ? new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height)
            : new Rect(18f * ui, 18f * ui, width, height);

        float size = large ? ui * 1.5f : ui; // icons and text

        Box(new Rect(panel.x - 8f, panel.y - 8f, panel.width + 16f, panel.height + 16f), new Color(0.05f, 0.06f, 0.09f, 0.8f));
        GUI.DrawTextureWithTexCoords(panel, plan, flipped ? new Rect(1f, 1f, -1f, -1f) : new Rect(0f, 0f, 1f, 1f));

        DrawObjects(match, size);
        DrawLabels(size);

        if (match.Phase == MatchPhase.Live)
            DrawZone(match, size);

        DrawPlayers(size);

        if (!large)
            Text(new Vector2(panel.x + panel.width * 0.5f, panel.y + panel.height + 20f * ui), "M  -  LARGE MAP",
                11f * ui, new Color(1f, 1f, 1f, 0.5f));
    }

    private void DrawObjects(MatchManager match, float size)
    {
        MapLayout layout = match.Layout;
        if (layout != null)
        {
            foreach (MapZipline zip in layout.Ziplines)
            {
                Line(ToMap(zip.A), ToMap(zip.B), 2f * size, new Color(0.3f, 0.9f, 0.95f, 0.75f));
                Icon(disc, ToMap(zip.A), 7f * size, new Color(0.3f, 0.9f, 0.95f));
                Icon(disc, ToMap(zip.B), 7f * size, new Color(0.3f, 0.9f, 0.95f));
            }

            foreach (MapPad pad in layout.Pads)
            {
                Vector3 ahead = pad.Position + pad.Forward * 2f;
                Vector2 direction = ToMap(ahead) - ToMap(pad.Position);
                Icon(arrow, ToMap(pad.Position), 13f * size, new Color(0.4f, 1f, 0.55f),
                    Mathf.Atan2(direction.x, -direction.y) * Mathf.Rad2Deg);
            }

            foreach (MapDoor door in layout.Doors)
            {
                foreach (Vector3 lever in door.Switches)
                    Icon(disc, ToMap(lever), 5f * size, new Color(0.95f, 0.4f, 0.85f));
            }
        }

        foreach (BoxCollider box in dynamicBoxes)
        {
            if (box == null || !box.gameObject.activeInHierarchy)
                continue; // open door, broken wall

            Rect world = WorldRect(box, out _);
            Vector2 a = ToMap(new Vector3(world.x, 0f, world.y));
            Vector2 b = ToMap(new Vector3(world.x + world.width, 0f, world.y + world.height));
            Rect rect = new Rect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y),
                Mathf.Max(3f, Mathf.Abs(a.x - b.x)), Mathf.Max(3f, Mathf.Abs(a.y - b.y)));
            Box(rect, box.name == "Prop Door" ? new Color(0.95f, 0.35f, 0.82f) : new Color(1f, 0.68f, 0.25f));
        }

        // Build sockets as diamonds.
        match.ForEachSocket((position, owner) =>
        {
            Vector2 point = ToMap(position);
            Diamond(point, 11f * size, new Color(0.05f, 0.06f, 0.09f));
            Diamond(point, 7f * size, owner >= 0 ? MatchManager.GetTeamColor(owner) : new Color(1f, 0.83f, 0.25f));
        });
    }

    private void DrawLabels(float size)
    {
        // Capture zones: A is the upper one on screen, B the lower one.
        foreach (CaptureZone zone in CaptureZone.All)
        {
            if (zone == null)
                continue;

            Vector2 point = ToMap(zone.transform.position);
            Color color = zone.OwnerTeam >= 0 ? MatchManager.GetTeamColor(zone.OwnerTeam) : new Color(0.45f, 0.95f, 0.6f);
            Icon(disc, point, 30f * size, new Color(color.r, color.g, color.b, 0.28f));
            Icon(ring, point, 30f * size, color);
            Text(point, point.y < panel.center.y ? "A" : "B", 16f * size, Color.white);
        }

        Text(ToMap(Vector3.zero), "MID", 12f * size, new Color(1f, 1f, 1f, 0.55f));
    }

    private void DrawZone(MatchManager match, float size)
    {
        float radius = match.GetZoneRadius();
        int points = large ? 260 : 150;
        for (int i = 0; i < points; i++)
        {
            float angle = i * Mathf.PI * 2f / points;
            Vector3 position = new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
            if (bounds.Contains(new Vector2(position.x, position.z)))
                Icon(disc, ToMap(position), 3.5f * size, new Color(0.82f, 0.42f, 1f));
        }
    }

    private void DrawPlayers(float size)
    {
        NetworkObject local = NetworkManager.Singleton.SpawnManager.GetLocalPlayerObject();
        NetworkPlayerHealth self = null;

        foreach (NetworkPlayerHealth player in players)
        {
            if (player == null || !player.IsSpawned || player.CurrentHealth <= 0 || player.Team != MatchManager.LocalTeam)
                continue;

            if (local != null && player.NetworkObject == local)
                self = player;
            else
                Agent(player, MatchManager.GetTeamColor(player.Team), size);
        }

        // Enemies: a red icon while seen, a fading "?" afterwards.
        foreach (Seen seen in enemies.Values)
        {
            float age = Time.time - seen.At;
            Vector2 point = ToMap(seen.Position);
            if (age < 0.4f)
            {
                Icon(disc, point, 19f * size, new Color(1f, 0.25f, 0.25f));
                Icon(disc, point, 14f * size, new Color(0.22f, 0.05f, 0.07f));
                Text(point, HeroCatalog.Get(seen.Hero).Name.Substring(0, 1), 11f * size, Color.white);
            }
            else if (age < LastSeenSeconds)
            {
                Text(point, "?", 19f * size, new Color(1f, 0.3f, 0.3f, 1f - age / LastSeenSeconds));
            }
        }

        if (self != null)
            Agent(self, Color.white, size * 1.15f); // on top of everything
    }

    private void Agent(NetworkPlayerHealth player, Color edge, float size)
    {
        Vector2 point = ToMap(player.transform.position);
        Vector2 look = ToMap(player.transform.position + player.transform.forward) - point;
        float angle = Mathf.Atan2(look.x, -look.y) * Mathf.Rad2Deg;
        HeroDefinition hero = HeroCatalog.Get(player.HeroId);

        Icon(cone, point, 74f * size, new Color(edge.r, edge.g, edge.b, 0.3f), angle);

        // A pointer on the rim, then the round portrait.
        float radians = angle * Mathf.Deg2Rad;
        Icon(arrow, point + new Vector2(Mathf.Sin(radians), -Mathf.Cos(radians)) * 12f * size, 9f * size, edge, angle);
        Icon(disc, point, 19f * size, edge);
        Color fill = hero.AccentColor * 0.55f;
        fill.a = 1f;
        Icon(disc, point, 14f * size, fill);
        Text(point, hero.Name.Substring(0, 1), 11f * size, Color.white);
    }

    // ----------------------------------------------------------------- helpers

    private Vector2 ToMap(Vector3 world)
    {
        float x = (world.x - bounds.x) * scale;
        float y = (world.z - bounds.y) * scale;
        return flipped
            ? new Vector2(panel.x + panel.width - x, panel.y + y)
            : new Vector2(panel.x + x, panel.y + panel.height - y);
    }

    private static void Box(Rect rect, Color color)
    {
        Color previous = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = previous;
    }

    private static void Icon(Texture2D texture, Vector2 center, float size, Color color, float angle = 0f)
    {
        Matrix4x4 matrix = GUI.matrix;
        if (angle != 0f)
            GUIUtility.RotateAroundPivot(angle, center);

        Color previous = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(new Rect(center.x - size * 0.5f, center.y - size * 0.5f, size, size), texture);
        GUI.color = previous;
        GUI.matrix = matrix;
    }

    private static void Diamond(Vector2 center, float size, Color color)
    {
        Icon(Texture2D.whiteTexture, center, size, color, 45f);
    }

    private static void Line(Vector2 from, Vector2 to, float thickness, Color color)
    {
        Vector2 delta = to - from;
        Vector2 middle = (from + to) * 0.5f;
        Matrix4x4 matrix = GUI.matrix;
        GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, middle);
        Box(new Rect(middle.x - delta.magnitude * 0.5f, middle.y - thickness * 0.5f, delta.magnitude, thickness), color);
        GUI.matrix = matrix;
    }

    private void Text(Vector2 center, string text, float size, Color color)
    {
        if (textStyle == null)
        {
            textStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold,
                clipping = TextClipping.Overflow,
                wordWrap = false,
                padding = new RectOffset(0, 0, 0, 0)
            };
            textStyle.normal.textColor = Color.white;
        }

        textStyle.fontSize = Mathf.Max(8, Mathf.RoundToInt(size));
        Color previous = GUI.contentColor;
        GUI.contentColor = color;
        GUI.Label(new Rect(center.x - 100f, center.y - 20f, 200f, 40f), text, textStyle);
        GUI.contentColor = previous;
    }

    /// <summary>Small generated white shapes, tinted when drawn.</summary>
    private void EnsureIcons()
    {
        if (disc != null)
            return;

        // x and y run from -1 to 1, y up (= forward on screen).
        disc = Shape((x, y) => (1f - Mathf.Sqrt(x * x + y * y)) * 30f);
        ring = Shape((x, y) => Mathf.Min(1f - Mathf.Sqrt(x * x + y * y), Mathf.Sqrt(x * x + y * y) - 0.84f) * 30f);
        arrow = Shape((x, y) => Mathf.Min(y + 0.6f, (0.9f - y) * 0.55f - Mathf.Abs(x)) * 30f);
        cone = Shape((x, y) =>
        {
            float distance = Mathf.Sqrt(x * x + y * y);
            return y > 0f && Mathf.Abs(x) < y * 0.9f ? Mathf.Clamp01(1f - distance) * 1.4f : 0f;
        });
    }

    private static Texture2D Shape(System.Func<float, float, float> alpha)
    {
        const int size = 64;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float a = Mathf.Clamp01(alpha((x + 0.5f) / size * 2f - 1f, (y + 0.5f) / size * 2f - 1f));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply();
        return texture;
    }
}
