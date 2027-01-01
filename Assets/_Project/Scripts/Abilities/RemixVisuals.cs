using UnityEngine;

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

/// <summary>REMIX's sword: a simple model that swings.</summary>
public sealed class RemixBlade : MonoBehaviour
{
    private const float SwingSeconds = 0.28f;

    private Vector3 restPosition;
    private Vector3 restAngles;
    private float swingStart = -10f;
    private float side = 1f;

    public static RemixBlade Create(Transform parent, bool firstPerson)
    {
        GameObject root = new GameObject("Exo Blade");
        root.transform.SetParent(parent, false);
        // Marks it as a real model: not hidden with the placeholder capsule, not team coloured.
        root.AddComponent<HeroModelRoot>();

        RemixVisuals.Part(root.transform, PrimitiveType.Cube, new Vector3(0f, -0.08f, 0f), new Vector3(0.05f, 0.18f, 0.05f), false);
        RemixVisuals.Part(root.transform, PrimitiveType.Cube, new Vector3(0f, 0.02f, 0f), new Vector3(0.18f, 0.035f, 0.07f), false);
        RemixVisuals.Part(root.transform, PrimitiveType.Cube, new Vector3(0f, 0.45f, 0f), new Vector3(0.07f, 0.82f, 0.018f), false);
        RemixVisuals.Part(root.transform, PrimitiveType.Cube, new Vector3(0.042f, 0.45f, 0f), new Vector3(0.016f, 0.82f, 0.022f), true);

        RemixBlade blade = root.AddComponent<RemixBlade>();
        blade.restPosition = firstPerson ? new Vector3(0.36f, -0.34f, 0.6f) : new Vector3(0.52f, 0f, 0.25f);
        blade.restAngles = firstPerson ? new Vector3(28f, -10f, -22f) : new Vector3(55f, 0f, -10f);
        blade.Pose(blade.restPosition, blade.restAngles);
        return blade;
    }

    public void Swing()
    {
        swingStart = Time.time;
        side = -side; // left, right, left ...
    }

    private void Update()
    {
        float t = (Time.time - swingStart) / SwingSeconds;
        if (t >= 1f)
        {
            Pose(restPosition, restAngles);
            return;
        }

        float sweep = Mathf.Sin(Mathf.Clamp01(t) * Mathf.PI * 0.5f);
        float weight = Mathf.Sin(Mathf.Clamp01(t) * Mathf.PI);
        Vector3 position = restPosition + new Vector3(Mathf.Lerp(0.15f, -0.55f, side > 0f ? sweep : 1f - sweep), 0.1f, 0.1f) * weight;
        Vector3 angles = Vector3.Lerp(restAngles, new Vector3(80f, 0f, Mathf.Lerp(-80f, 80f, side > 0f ? sweep : 1f - sweep)), weight);
        Pose(position, angles);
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
