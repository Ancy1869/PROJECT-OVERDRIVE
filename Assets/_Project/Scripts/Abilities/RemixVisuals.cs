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
/// REMIX's sword, the "Wave Blade": a blade of equalizer bars that pulse to a beat, on a spinning
/// record as crossguard. The bars build up when it is drawn, three different swings form a combo
/// and V shows it off (own view only). Looks only: hits are decided by the weapon.
/// </summary>
public sealed class RemixBlade : MonoBehaviour
{
    private const float SwingSeconds = 0.3f;
    private const float ComboWindow = 1.1f;
    private const float EquipSeconds = 0.5f;
    private const float InspectSeconds = 2.4f;
    private const float BeatsPerSecond = 2f;
    private const int Bars = 10;
    private const float BarHeight = 0.068f;
    private const float BladeBase = 0.06f;

    private static readonly Color Yellow = new Color(1f, 0.82f, 0.08f);
    private static readonly Color Pale = new Color(1f, 0.97f, 0.7f);
    private static Material yellowMaterial;
    private static Material paleMaterial;

    private readonly Transform[] bars = new Transform[Bars];
    private Transform spine;
    private Transform tip;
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
        GameObject root = new GameObject("Wave Blade");
        root.transform.SetParent(parent, false);
        // Marks it as a real model: not hidden with the placeholder capsule, not team coloured.
        root.AddComponent<HeroModelRoot>();

        RemixBlade blade = root.AddComponent<RemixBlade>();
        blade.ownView = firstPerson;
        blade.Build();
        blade.restPosition = firstPerson ? new Vector3(0.36f, -0.34f, 0.6f) : new Vector3(0.52f, 0f, 0.25f);
        blade.restAngles = firstPerson ? new Vector3(28f, -10f, -22f) : new Vector3(55f, 0f, -10f);
        blade.Pose(blade.restPosition, blade.restAngles);
        return blade;
    }

    private static Material Glow(ref Material cache, Color color)
    {
        if (cache != null)
            return cache;

        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Lit");

        return cache = new Material(shader) { color = color };
    }

    private Transform Piece(Transform parent, PrimitiveType type, Vector3 position, Vector3 scale, Material material)
    {
        Transform piece = RemixVisuals.Part(parent, type, position, scale, false);
        if (material != null)
            piece.GetComponent<Renderer>().sharedMaterial = material;

        return piece;
    }

    private void Build()
    {
        Material yellow = Glow(ref yellowMaterial, Yellow);
        Material pale = Glow(ref paleMaterial, Pale);

        // Grip with two rings and a pommel.
        Piece(transform, PrimitiveType.Cylinder, new Vector3(0f, -0.1f, 0f), new Vector3(0.045f, 0.09f, 0.045f), null);
        Piece(transform, PrimitiveType.Cylinder, new Vector3(0f, -0.06f, 0f), new Vector3(0.052f, 0.008f, 0.052f), yellow);
        Piece(transform, PrimitiveType.Cylinder, new Vector3(0f, -0.14f, 0f), new Vector3(0.052f, 0.008f, 0.052f), yellow);
        Piece(transform, PrimitiveType.Sphere, new Vector3(0f, -0.2f, 0f), new Vector3(0.065f, 0.045f, 0.065f), null);

        // The crossguard is a small record facing the player; the mark shows that it turns.
        record = new GameObject("Record").transform;
        record.SetParent(transform, false);
        record.localPosition = new Vector3(0f, 0.01f, 0f);
        Transform disc = Piece(record, PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.17f, 0.012f, 0.17f), null);
        disc.localRotation = Quaternion.Euler(90f, 0f, 0f);
        Transform label = Piece(record, PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.065f, 0.015f, 0.065f), yellow);
        label.localRotation = Quaternion.Euler(90f, 0f, 0f);
        Piece(record, PrimitiveType.Cube, new Vector3(0.058f, 0f, 0f), new Vector3(0.03f, 0.008f, 0.032f), pale);

        spine = Piece(transform, PrimitiveType.Cube, Vector3.zero, Vector3.one, pale);
        for (int i = 0; i < Bars; i++)
            bars[i] = Piece(transform, PrimitiveType.Cube, Vector3.zero, Vector3.one, yellow);

        tip = Piece(transform, PrimitiveType.Cube, Vector3.zero, Vector3.one, yellow);
        tip.localRotation = Quaternion.Euler(0f, 0f, 45f);

        // A short streak behind the tip while swinging.
        GameObject streak = new GameObject("Streak");
        streak.transform.SetParent(transform, false);
        streak.transform.localPosition = new Vector3(0f, BladeBase + Bars * BarHeight, 0f);
        trail = streak.AddComponent<TrailRenderer>();
        trail.time = 0.13f;
        trail.startWidth = 0.09f;
        trail.endWidth = 0f;
        trail.sharedMaterial = yellow;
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

        Animate();
        Move();
    }

    /// <summary>The bars: built up one after the other when drawn, then dancing to the beat.</summary>
    private void Animate()
    {
        float drawn = (Time.time - equipStart) / EquipSeconds;
        float beat = Mathf.Pow(Mathf.Abs(Mathf.Sin(Time.time * Mathf.PI * BeatsPerSecond)), 3f);
        bool swinging = Time.time - swingStart < SwingSeconds;

        float length = 0f;
        for (int i = 0; i < Bars; i++)
        {
            float grown = Mathf.Clamp01(drawn * (Bars + 2) - i);
            float wave = Mathf.Sin(Time.time * 7f - i * 0.9f) * 0.5f + 0.5f;
            float width = Mathf.Lerp(0.05f, 0.105f, wave * (0.35f + 0.65f * beat)) * (swinging ? 1.25f : 1f);
            bars[i].localScale = new Vector3(width, BarHeight * 0.72f, 0.018f) * grown;
            bars[i].localPosition = new Vector3(0f, BladeBase + (i + 0.5f) * BarHeight * grown, 0f);
            length += BarHeight * grown;
        }

        spine.localScale = new Vector3(0.018f, length, 0.026f);
        spine.localPosition = new Vector3(0f, BladeBase + length * 0.5f, 0f);

        float point = Mathf.Clamp01(drawn * (Bars + 2) - Bars);
        tip.localScale = new Vector3(0.048f, 0.048f, 0.018f) * point;
        tip.localPosition = new Vector3(0f, BladeBase + length + 0.022f, 0f);

        float spin = Time.time - inspectStart < InspectSeconds ? 900f : swinging ? 1400f : 90f;
        record.Rotate(0f, 0f, spin * Time.deltaTime);
        trail.emitting = swinging;
    }

    private void Move()
    {
        float t = (Time.time - swingStart) / SwingSeconds;
        if (t < 1f)
        {
            // Wind up shortly, then cut through fast and come back.
            float cut = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 0.15f) / 0.55f));
            float weight = Mathf.Sin(Mathf.Clamp01(t) * Mathf.PI);
            Vector3 from;
            Vector3 to;
            Vector3 fromAngles;
            Vector3 toAngles;
            if (combo == 0) // right to left
            {
                from = new Vector3(0.18f, 0.08f, 0f);
                to = new Vector3(-0.6f, 0f, 0.14f);
                fromAngles = new Vector3(45f, 0f, -75f);
                toAngles = new Vector3(85f, 0f, 85f);
            }
            else if (combo == 1) // back, left to right and rising
            {
                from = new Vector3(-0.6f, -0.05f, 0.1f);
                to = new Vector3(0.15f, 0.2f, 0.1f);
                fromAngles = new Vector3(95f, 0f, 90f);
                toAngles = new Vector3(40f, 0f, -70f);
            }
            else // overhead chop
            {
                from = new Vector3(-0.28f, 0.35f, -0.05f);
                to = new Vector3(-0.3f, -0.18f, 0.22f);
                fromAngles = new Vector3(-35f, 0f, 5f);
                toAngles = new Vector3(120f, 0f, 5f);
            }

            float blend = Mathf.Clamp01(weight * 1.6f);
            Pose(
                Vector3.Lerp(restPosition, restPosition + Vector3.Lerp(from, to, cut), blend),
                Vector3.Lerp(restAngles, Vector3.Lerp(fromAngles, toAngles, cut), blend));
            return;
        }

        float look = (Time.time - inspectStart) / InspectSeconds;
        if (look < 1f)
        {
            // Lift it in front of the eyes, turn it once around its own axis, put it back.
            float held = Mathf.Clamp01(Mathf.Sin(look * Mathf.PI) * 1.8f);
            Vector3 angles = new Vector3(5f, Mathf.SmoothStep(0f, 360f, look), -62f);
            Pose(
                Vector3.Lerp(restPosition, new Vector3(0.18f, -0.14f, 0.62f), held),
                Vector3.Lerp(restAngles, angles, held));
            return;
        }

        // Drawing: comes up from below. Afterwards a calm sway.
        float rise = 1f - Mathf.Clamp01((Time.time - equipStart) / EquipSeconds);
        float sway = Mathf.Sin(Time.time * Mathf.PI * BeatsPerSecond * 0.5f);
        Pose(
            restPosition + new Vector3(0f, -0.35f * rise * rise + 0.006f * sway, 0f),
            restAngles + new Vector3(50f * rise * rise, 0f, sway * 1.2f));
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
