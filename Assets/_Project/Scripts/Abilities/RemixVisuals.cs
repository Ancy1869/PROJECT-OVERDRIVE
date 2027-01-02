using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Looks only, built in code: everything REMIX puts into the world.</summary>
public static class RemixVisuals
{
    public static readonly Color Teal = new Color(0.1f, 0.9f, 0.8f);
    private static readonly Color Dark = new Color(0.08f, 0.09f, 0.11f);

    private static Material tealMaterial;
    private static Material darkMaterial;

    private static Material Create(Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Lit");

        return new Material(shader) { color = color };
    }

    private static Material TealMaterial => tealMaterial != null ? tealMaterial : tealMaterial = Create(Teal);
    private static Material DarkMaterial => darkMaterial != null ? darkMaterial : darkMaterial = Create(Dark);

    /// <summary>A coloured primitive without a collider: never blocks players or shots.</summary>
    public static Transform Part(Transform parent, PrimitiveType type, Vector3 position, Vector3 scale, bool glow)
    {
        GameObject part = GameObject.CreatePrimitive(type);
        Collider partCollider = part.GetComponent<Collider>();
        partCollider.enabled = false;
        Object.Destroy(partCollider);

        part.transform.SetParent(parent, false);
        part.transform.localPosition = position;
        part.transform.localScale = scale;
        part.GetComponent<Renderer>().sharedMaterial = glow ? TealMaterial : DarkMaterial;
        return part.transform;
    }

    private static LineRenderer Ring(Transform parent, float radius)
    {
        LineRenderer line = new GameObject("Ring").AddComponent<LineRenderer>();
        line.transform.SetParent(parent, false);
        line.useWorldSpace = false;
        line.loop = true;
        line.positionCount = 48;
        for (int i = 0; i < 48; i++)
        {
            float angle = i / 48f * Mathf.PI * 2f;
            line.SetPosition(i, new Vector3(Mathf.Cos(angle) * radius, 0.08f, Mathf.Sin(angle) * radius));
        }

        line.widthMultiplier = 0.08f;
        line.sharedMaterial = TealMaterial;
        return line;
    }

    public static GameObject Boombox(Vector3 from, Vector3 to, float flight, float seconds, float radius)
    {
        GameObject root = new GameObject("Boombox");
        root.transform.position = from;

        Transform box = new GameObject("Box").transform;
        box.SetParent(root.transform, false);
        Part(box, PrimitiveType.Cube, new Vector3(0f, 0.3f, 0f), new Vector3(0.9f, 0.5f, 0.35f), false);
        Part(box, PrimitiveType.Sphere, new Vector3(-0.24f, 0.3f, 0.17f), new Vector3(0.3f, 0.3f, 0.08f), true);
        Part(box, PrimitiveType.Sphere, new Vector3(0.24f, 0.3f, 0.17f), new Vector3(0.3f, 0.3f, 0.08f), true);

        LineRenderer ring = Ring(root.transform, radius);
        RemixPulse pulse = root.AddComponent<RemixPulse>();
        pulse.From = from;
        pulse.To = to;
        pulse.Flight = flight;
        pulse.Box = box;
        pulse.Ring = ring.transform;

        Object.Destroy(root, flight + seconds);
        return root;
    }

    public static GameObject Beacon(Vector3 playerPosition, float seconds)
    {
        GameObject root = new GameObject("Refrain Beacon");
        root.transform.position = playerPosition - Vector3.up;
        Part(root.transform, PrimitiveType.Cylinder, new Vector3(0f, 0.04f, 0f), new Vector3(0.9f, 0.02f, 0.9f), true);
        Part(root.transform, PrimitiveType.Cube, new Vector3(0f, 1.1f, 0f), new Vector3(0.06f, 2.2f, 0.06f), true);
        Object.Destroy(root, seconds);
        return root;
    }

    public static GameObject Console(Vector3 floor)
    {
        GameObject root = new GameObject("Mix Console");
        root.transform.position = floor;
        Part(root.transform, PrimitiveType.Cube, new Vector3(0f, 0.45f, 0f), new Vector3(0.4f, 0.9f, 0.4f), false);
        Part(root.transform, PrimitiveType.Cube, new Vector3(0f, 0.95f, 0f), new Vector3(1.4f, 0.14f, 0.7f), false);
        Part(root.transform, PrimitiveType.Cylinder, new Vector3(-0.4f, 1.04f, 0f), new Vector3(0.42f, 0.02f, 0.42f), true);
        Part(root.transform, PrimitiveType.Cylinder, new Vector3(0.4f, 1.04f, 0f), new Vector3(0.42f, 0.02f, 0.42f), true);
        for (int i = -1; i <= 1; i++)
            Part(root.transform, PrimitiveType.Cube, new Vector3(i * 0.08f, 1.06f, 0.05f * i), new Vector3(0.04f, 0.05f, 0.14f), true);
        Ring(root.transform, 3f);
        return root;
    }

    public static void Streak(Vector3 from, Vector3 to)
    {
        GameObject root = new GameObject("Refrain Streak");
        LineRenderer line = root.AddComponent<LineRenderer>();
        line.positionCount = 2;
        line.SetPosition(0, from);
        line.SetPosition(1, to);
        line.widthMultiplier = 0.25f;
        line.sharedMaterial = TealMaterial;
        Object.Destroy(root, 0.25f);
    }
}

/// <summary>Flies the boombox to its spot, then lets it bounce to the beat.</summary>
public sealed class RemixPulse : MonoBehaviour
{
    public Vector3 From;
    public Vector3 To;
    public float Flight;
    public Transform Box;
    public Transform Ring;

    private float age;

    private void Update()
    {
        age += Time.deltaTime;
        float t = Mathf.Clamp01(age / Mathf.Max(0.01f, Flight));
        bool landed = t >= 1f;

        transform.position = Vector3.Lerp(From, To, t) + Vector3.up * (Mathf.Sin(t * Mathf.PI) * 2f);
        Ring.gameObject.SetActive(landed);

        float beat = landed ? Mathf.Pow(Mathf.Abs(Mathf.Sin(age * Mathf.PI * 2f)), 4f) : 0f;
        Box.localScale = Vector3.one * (1f + 0.15f * beat);
    }
}

/// <summary>
/// REMIX's sword, the "Gold Cut": a curved single-edged blade with a dark steel body and a golden
/// edge, a small record as guard. Own animations: it flips into the hand, slash, backhand and
/// thrust form a combo, and V twirls it (own view only). Looks only: hits are decided by the weapon.
/// </summary>
public sealed class RemixBlade : MonoBehaviour
{
    private const float SwingSeconds = 0.3f;
    private const float ComboWindow = 1.1f;
    private const float EquipSeconds = 0.55f;
    private const float InspectSeconds = 2.8f;
    private const float Thickness = 0.009f;

    // Outline of the blade from the guard to the tip: height, back, edge.
    private static readonly Vector3[] Outline =
    {
        new Vector3(0.04f, -0.026f, 0.036f), new Vector3(0.16f, -0.028f, 0.042f), new Vector3(0.34f, -0.030f, 0.048f),
        new Vector3(0.52f, -0.030f, 0.056f), new Vector3(0.66f, -0.027f, 0.068f), new Vector3(0.77f, -0.018f, 0.076f),
        new Vector3(0.86f, -0.002f, 0.077f), new Vector3(0.93f, 0.022f, 0.071f), new Vector3(0.99f, 0.052f, 0.054f)
    };

    private static Material steelMaterial;
    private static Material ridgeMaterial;
    private static Material goldMaterial;

    private Transform record;
    private TrailRenderer trail;
    private bool ownView;
    private Vector3 restPosition;
    private Vector3 restAngles;
    private float swingStart = -10f;
    private float equipStart;
    private float inspectStart = -10f;
    private int combo = -1;

    public static RemixBlade Create(Transform parent, bool firstPerson)
    {
        GameObject root = new GameObject("Gold Cut");
        root.transform.SetParent(parent, false);
        // Marks it as a real model: not hidden with the placeholder capsule, not team coloured.
        root.AddComponent<HeroModelRoot>();

        RemixBlade blade = root.AddComponent<RemixBlade>();
        blade.ownView = firstPerson;
        blade.Build();
        blade.restPosition = firstPerson ? new Vector3(0.34f, -0.32f, 0.6f) : new Vector3(0.52f, 0f, 0.25f);
        blade.restAngles = firstPerson ? new Vector3(30f, -18f, -24f) : new Vector3(55f, 0f, -10f);
        blade.Pose(blade.restPosition, blade.restAngles);
        return blade;
    }

    private static Material Flat(ref Material cache, float r, float g, float b)
    {
        if (cache != null)
            return cache;

        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Lit");

        return cache = new Material(shader) { color = new Color(r, g, b) };
    }

    private void Piece(Transform parent, PrimitiveType type, Vector3 position, Vector3 scale, Material material, float tilt = 0f)
    {
        Transform piece = RemixVisuals.Part(parent, type, position, scale, false);
        piece.localRotation = Quaternion.Euler(tilt, 0f, 0f);
        if (material != null)
            piece.GetComponent<Renderer>().sharedMaterial = material;
    }

    /// <summary>A band of triangles between two lines of points, visible from both sides.</summary>
    private void Strip(string name, Vector3[] left, Vector3[] right, Material material)
    {
        int count = left.Length;
        Vector3[] vertices = new Vector3[count * 2];
        for (int i = 0; i < count; i++)
        {
            vertices[i * 2] = left[i];
            vertices[i * 2 + 1] = right[i];
        }

        int[] triangles = new int[(count - 1) * 12];
        for (int i = 0; i < count - 1; i++)
        {
            int v = i * 2;
            int[] quad = { v, v + 2, v + 1, v + 1, v + 2, v + 3, v, v + 1, v + 2, v + 1, v + 3, v + 2 };
            quad.CopyTo(triangles, i * 12);
        }

        Mesh mesh = new Mesh { vertices = vertices, triangles = triangles };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        GameObject strip = new GameObject(name);
        strip.transform.SetParent(transform, false);
        strip.AddComponent<MeshFilter>().sharedMesh = mesh;
        strip.AddComponent<MeshRenderer>().sharedMaterial = material;
    }

    /// <summary>The blade curves back towards its spine.</summary>
    private static Vector3 Point(float x, float y, float z) => new Vector3(x - 0.07f * y * y, y, z);

    private void Build()
    {
        Material steel = Flat(ref steelMaterial, 0.12f, 0.13f, 0.17f);
        Material ridge = Flat(ref ridgeMaterial, 0.42f, 0.44f, 0.5f);
        Material gold = Flat(ref goldMaterial, 1f, 0.78f, 0.1f);

        int rows = Outline.Length;
        for (int side = -1; side <= 1; side += 2)
        {
            Vector3[] back = new Vector3[rows];
            Vector3[] ridgeLine = new Vector3[rows];
            Vector3[] bevel = new Vector3[rows];
            Vector3[] edge = new Vector3[rows];
            for (int i = 0; i < rows; i++)
            {
                float y = Outline[i].x;
                float spine = Outline[i].y;
                float sharp = Outline[i].z;
                float z = side * Thickness;
                back[i] = Point(spine, y, z);
                ridgeLine[i] = Point(Mathf.Min(spine + 0.014f, sharp), y, z);
                bevel[i] = Point(Mathf.Max(sharp - 0.024f, Mathf.Min(spine + 0.014f, sharp)), y, z);
                edge[i] = Point(sharp, y, 0f);
            }

            Strip("Spine", back, ridgeLine, ridge);
            Strip("Body", ridgeLine, bevel, steel);
            Strip("Edge", bevel, edge, gold);

            // A thin golden groove along the lower half.
            Vector3[] grooveA = new Vector3[5];
            Vector3[] grooveB = new Vector3[5];
            for (int i = 0; i < 5; i++)
            {
                float y = 0.1f + i * 0.12f;
                grooveA[i] = Point(-0.006f, y, side * (Thickness + 0.001f));
                grooveB[i] = Point(i == 4 ? -0.005f : 0.001f, y, side * (Thickness + 0.001f));
            }

            Strip("Groove", grooveA, grooveB, gold);
        }

        // Back of the blade.
        Vector3[] spineA = new Vector3[rows];
        Vector3[] spineB = new Vector3[rows];
        for (int i = 0; i < rows; i++)
        {
            spineA[i] = Point(Outline[i].y, Outline[i].x, -Thickness);
            spineB[i] = Point(Outline[i].y, Outline[i].x, Thickness);
        }

        Strip("Back", spineA, spineB, ridge);

        // Grip with golden wraps and a pommel.
        Piece(transform, PrimitiveType.Cylinder, new Vector3(0f, -0.11f, 0f), new Vector3(0.042f, 0.1f, 0.042f), steel);
        for (int i = 0; i < 4; i++)
            Piece(transform, PrimitiveType.Cylinder, new Vector3(0f, -0.055f - i * 0.04f, 0f), new Vector3(0.048f, 0.006f, 0.048f), gold);
        Piece(transform, PrimitiveType.Sphere, new Vector3(0f, -0.225f, 0f), new Vector3(0.062f, 0.045f, 0.062f), ridge);
        Piece(transform, PrimitiveType.Cube, new Vector3(0.008f, 0.025f, 0f), new Vector3(0.13f, 0.022f, 0.045f), ridge);

        // The record on the guard turns; the mark shows it.
        record = new GameObject("Record").transform;
        record.SetParent(transform, false);
        record.localPosition = new Vector3(0f, 0.025f, 0f);
        Piece(record, PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.1f, 0.027f, 0.1f), steel, 90f);
        Piece(record, PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.042f, 0.029f, 0.042f), gold, 90f);
        Piece(record, PrimitiveType.Cube, new Vector3(0.033f, 0f, 0f), new Vector3(0.018f, 0.006f, 0.058f), gold);

        GameObject streak = new GameObject("Streak");
        streak.transform.SetParent(transform, false);
        streak.transform.localPosition = Point(0.05f, 0.95f, 0f);
        trail = streak.AddComponent<TrailRenderer>();
        trail.time = 0.14f;
        trail.startWidth = 0.1f;
        trail.endWidth = 0f;
        trail.sharedMaterial = gold;
        trail.emitting = false;
    }

    private void OnEnable()
    {
        equipStart = Time.time;
        swingStart = -10f;
        inspectStart = -10f;
        if (trail != null)
            trail.Clear();
    }

    public void Swing()
    {
        combo = Time.time - swingStart > ComboWindow ? 0 : (combo + 1) % 3;
        swingStart = Time.time;
        inspectStart = -10f;
    }

    private void Update()
    {
        if (ownView && Keyboard.current != null && Keyboard.current.vKey.wasPressedThisFrame && !GameMenus.AnyOpen)
            inspectStart = Time.time;

        bool swinging = Time.time - swingStart < SwingSeconds;
        bool inspecting = Time.time - inspectStart < InspectSeconds;
        record.Rotate(0f, 0f, (inspecting ? 720f : swinging ? 1400f : 80f) * Time.deltaTime);
        trail.emitting = swinging;
        Move();
    }

    private void Move()
    {
        float t = (Time.time - swingStart) / SwingSeconds;
        if (t < 1f)
        {
            float cut = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 0.12f) / 0.5f));
            float weight = Mathf.Clamp01(Mathf.Sin(Mathf.Clamp01(t) * Mathf.PI) * 1.7f);
            Vector3 from;
            Vector3 to;
            Vector3 fromAngles;
            Vector3 toAngles;
            if (combo == 0) // diagonal slash from the upper right
            {
                from = new Vector3(0.12f, 0.28f, 0f);
                to = new Vector3(-0.58f, -0.08f, 0.14f);
                fromAngles = new Vector3(5f, 0f, -45f);
                toAngles = new Vector3(100f, -30f, 70f);
            }
            else if (combo == 1) // flat backhand
            {
                from = new Vector3(-0.62f, 0.08f, 0.08f);
                to = new Vector3(0.18f, 0.12f, 0.12f);
                fromAngles = new Vector3(85f, -40f, 95f);
                toAngles = new Vector3(85f, 40f, -95f);
            }
            else // thrust
            {
                from = new Vector3(-0.1f, 0.08f, -0.22f);
                to = new Vector3(-0.28f, 0.14f, 0.42f);
                fromAngles = new Vector3(88f, -6f, -90f);
                toAngles = new Vector3(88f, -6f, -90f);
            }

            Pose(
                Vector3.Lerp(restPosition, restPosition + Vector3.Lerp(from, to, cut), weight),
                Vector3.Lerp(restAngles, Vector3.Lerp(fromAngles, toAngles, cut), weight));
            return;
        }

        float look = (Time.time - inspectStart) / InspectSeconds;
        if (look < 1f)
        {
            // Twirl it twice, then hold it flat and show both sides.
            float held = Mathf.Clamp01(Mathf.Sin(look * Mathf.PI) * 2f);
            float twirl = Mathf.SmoothStep(0f, 720f, Mathf.Clamp01(look / 0.4f));
            float turn = look > 0.4f ? Mathf.Sin((look - 0.4f) / 0.6f * Mathf.PI * 2f) * 70f : 0f;
            Pose(
                Vector3.Lerp(restPosition, new Vector3(0.2f, -0.1f, 0.66f), held),
                Vector3.Lerp(restAngles, new Vector3(0f, turn, -68f), held) + new Vector3(0f, 0f, twirl));
            return;
        }

        // Drawing: flips up into the hand. Afterwards it breathes.
        float rest = Mathf.Clamp01((Time.time - equipStart) / EquipSeconds);
        float missing = (1f - rest) * (1f - rest);
        float sway = Mathf.Sin(Time.time * 1.8f);
        Pose(
            restPosition + new Vector3(0f, -0.4f * missing + 0.006f * sway, 0f),
            restAngles + new Vector3(0f, 0f, -360f * missing + sway * 1.2f));
    }

    private void Pose(Vector3 position, Vector3 angles)
    {
        transform.localPosition = position;
        transform.localRotation = Quaternion.Euler(angles);
    }
}

/// <summary>
/// Dark Drop: everything of this player turns black. The player using it also sees the world
/// darkened with purple edges.
/// </summary>
public sealed class DarkForm : MonoBehaviour
{
    private Material[] materials = new Material[0];
    private Color[] colors = new Color[0];
    private GameObject aura;
    private bool screen;
    private float age;

    public static DarkForm Begin(GameObject player, bool ownScreen)
    {
        DarkForm form = player.AddComponent<DarkForm>();
        form.screen = ownScreen;

        System.Collections.Generic.List<Material> found = new System.Collections.Generic.List<Material>();
        foreach (Renderer rendererComponent in player.GetComponentsInChildren<Renderer>(true))
        {
            if (!(rendererComponent is LineRenderer))
                found.AddRange(rendererComponent.materials);
        }

        form.materials = found.ToArray();
        form.colors = new Color[form.materials.Length];
        for (int i = 0; i < form.materials.Length; i++)
        {
            form.colors[i] = form.materials[i].color;
            form.materials[i].color = new Color(0.015f, 0.01f, 0.025f);
        }

        if (!ownScreen)
        {
            form.aura = new GameObject("Dark Aura");
            form.aura.transform.SetParent(player.transform, false);
            for (int i = 0; i < 10; i++)
                RemixVisuals.Part(form.aura.transform, PrimitiveType.Cube, Vector3.zero, Vector3.one * 0.12f, false);
        }

        return form;
    }

    public void End()
    {
        for (int i = 0; i < materials.Length; i++)
        {
            if (materials[i] != null)
                materials[i].color = colors[i];
        }

        if (aura != null)
            Destroy(aura);

        Destroy(this);
    }

    private void Update()
    {
        age += Time.deltaTime;
        if (aura == null)
            return;

        // Black shards rising around the body.
        for (int i = 0; i < aura.transform.childCount; i++)
        {
            float phase = age * 0.8f + i * 0.37f;
            float angle = i * 0.628f + age * 2f;
            aura.transform.GetChild(i).localPosition = new Vector3(
                Mathf.Cos(angle) * 0.65f, Mathf.Repeat(phase, 1f) * 2.2f - 1f, Mathf.Sin(angle) * 0.65f);
        }
    }

    private void OnGUI()
    {
        if (!screen)
            return;

        GUI.depth = 100; // under the rest of the HUD
        Color previous = GUI.color;
        GUI.color = new Color(0.03f, 0f, 0.06f, 0.33f);
        GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);

        // Soft purple frame, stronger towards the border.
        GUI.color = new Color(0.22f, 0.02f, 0.35f, 0.13f);
        for (int step = 1; step <= 6; step++)
        {
            float edge = Screen.height * 0.028f * step;
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, edge), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(0f, Screen.height - edge, Screen.width, edge), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(0f, 0f, edge, Screen.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(Screen.width - edge, 0f, edge, Screen.height), Texture2D.whiteTexture);
        }

        GUI.color = previous;
    }
}
