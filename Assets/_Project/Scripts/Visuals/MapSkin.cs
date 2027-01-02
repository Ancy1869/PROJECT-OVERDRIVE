using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Gives the box maps surfaces and detail: generated panel textures that keep their size on
/// every box, glowing trims on walls and cover, team light at the spawns. Looks only: nothing
/// added here has a collider, so movement and bullets stay exactly as on the prototype.
/// </summary>
public sealed class MapSkin : MonoBehaviour
{
    private enum Surface { Floor, Wall, Cover, PadAlpha, PadBravo }

    private static readonly Color Alpha = new Color(0.2f, 0.65f, 1f);
    private static readonly Color Bravo = new Color(1f, 0.38f, 0.22f);
    private static readonly Color Neutral = new Color(1f, 0.82f, 0.45f);

    private readonly Dictionary<Surface, Material> materials = new Dictionary<Surface, Material>();
    private readonly Dictionary<Color, Material> glows = new Dictionary<Color, Material>();
    private readonly List<Object> created = new List<Object>();

    private void Start()
    {
        List<MeshFilter> boxes = new List<MeshFilter>();
        foreach (MeshFilter filter in GetComponentsInChildren<MeshFilter>())
        {
            if (filter.sharedMesh != null && filter.sharedMesh.name.StartsWith("Cube")
                && !filter.name.StartsWith("Prop ") // doors, breakable walls, ropes keep their colour
                && filter.transform.Find("Prop Part") == null // already dressed by PropLook
                && filter.GetComponent<Renderer>() != null)
                boxes.Add(filter);
        }

        foreach (MeshFilter box in boxes)
            Skin(box);

        AddTeamLight(Alpha, -1f);
        AddTeamLight(Bravo, 1f);
    }

    private void OnDestroy()
    {
        foreach (Object item in created)
            Destroy(item);
    }

    private void Skin(MeshFilter box)
    {
        string boxName = box.name;
        Surface surface = boxName.StartsWith("Floor") ? Surface.Floor
            : boxName.StartsWith("Spawn Pad ALPHA") ? Surface.PadAlpha
            : boxName.StartsWith("Spawn Pad BRAVO") ? Surface.PadBravo
            : boxName.Contains("Wall") ? Surface.Wall
            : Surface.Cover;

        Renderer view = box.GetComponent<Renderer>();
        view.sharedMaterial = MaterialFor(surface, view.sharedMaterial);

        Vector3 size = box.transform.lossyScale;
        float tile = surface == Surface.Cover ? 2f : 4f;
        if (box.sharedMesh.isReadable)
        {
            box.mesh = WorldScaledCopy(box.sharedMesh, size, tile);
            created.Add(box.sharedMesh);
        }

        if (surface != Surface.Wall && surface != Surface.Cover)
            return;

        // A glowing trim just below the top edge, in the colour of that side of the map.
        Bounds bounds = view.bounds;
        float x = bounds.center.x;
        Color color = x < -8f ? Alpha : x > 8f ? Bravo : Neutral;
        float y = bounds.max.y - (surface == Surface.Wall ? 0.3f : 0.14f);
        float thickness = surface == Surface.Wall ? 0.09f : 0.05f;

        Trim(new Vector3(x, y, bounds.center.z), new Vector3(bounds.size.x + 0.04f, thickness, bounds.size.z + 0.04f), color);
    }

    private Material MaterialFor(Surface surface, Material template)
    {
        if (materials.TryGetValue(surface, out Material material))
            return material;

        // A copy of a material the build already contains, so its shader is there for sure.
        material = new Material(template);
        Texture2D texture = PanelTexture(surface);
        created.Add(material);
        created.Add(texture);

        Color tint = surface == Surface.Floor ? new Color(0.46f, 0.48f, 0.55f)
            : surface == Surface.Wall ? new Color(0.8f, 0.78f, 0.76f)
            : surface == Surface.Cover ? new Color(0.36f, 0.47f, 0.6f)
            : surface == Surface.PadAlpha ? Color.Lerp(Alpha, Color.black, 0.3f)
            : Color.Lerp(Bravo, Color.black, 0.3f);

        material.SetTexture("_BaseMap", texture);
        material.SetTextureScale("_BaseMap", Vector2.one);
        material.SetColor("_BaseColor", tint);
        material.SetFloat("_Smoothness", surface == Surface.Floor ? 0.3f : surface == Surface.Cover ? 0.42f : 0.15f);
        material.SetFloat("_Metallic", surface == Surface.Cover ? 0.35f : 0f);

        materials[surface] = material;
        return material;
    }

    /// <summary>Grey panel with grooves, grain and, on cover, a raised frame. Tinted by the material.</summary>
    private static Texture2D PanelTexture(Surface surface)
    {
        const int size = 256;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            wrapMode = TextureWrapMode.Repeat,
            anisoLevel = 8
        };

        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float grain = Mathf.PerlinNoise(x * 0.045f, y * 0.045f) * 0.12f
                    + Mathf.PerlinNoise(x * 0.31f + 40f, y * 0.31f) * 0.06f;
                float value = 0.82f + grain;

                int edge = Mathf.Min(Mathf.Min(x, size - 1 - x), Mathf.Min(y, size - 1 - y));

                if (surface == Surface.Cover)
                {
                    if (edge < 4) value *= 0.45f;
                    else if (edge < 22) value *= 1.1f;
                    else if (edge < 26) value *= 0.6f;
                    else if ((x + y) % 64 < 3) value *= 0.9f;
                }
                else
                {
                    if (edge < 2) value *= 0.55f;
                    else if (edge < 5) value *= 1.08f;

                    // Floor: four tiles per panel. Wall: two rows of offset bricks.
                    if (surface == Surface.Wall)
                    {
                        if (Mathf.Abs(y - size / 2) < 2) value *= 0.65f;
                        int joint = y < size / 2 ? size / 4 : size * 3 / 4;
                        if (Mathf.Abs(x - joint) < 2) value *= 0.65f;
                    }
                    else if (Mathf.Abs(x - size / 2) < 1 || Mathf.Abs(y - size / 2) < 1)
                    {
                        value *= 0.75f;
                    }
                }

                byte grey = (byte)(Mathf.Clamp01(value) * 255f);
                pixels[y * size + x] = new Color32(grey, grey, grey, 255);
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(true);
        return texture;
    }

    /// <summary>The cube mesh with UVs in metres, so textures are not stretched on long boxes.</summary>
    private static Mesh WorldScaledCopy(Mesh source, Vector3 size, float tile)
    {
        Mesh mesh = Instantiate(source);
        Vector3[] vertices = mesh.vertices;
        Vector3[] normals = mesh.normals;
        Vector2[] uv = new Vector2[vertices.Length];

        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 point = Vector3.Scale(vertices[i] + Vector3.one * 0.5f, size);
            Vector3 normal = normals[i];
            uv[i] = Mathf.Abs(normal.y) > 0.5f ? new Vector2(point.x, point.z)
                : Mathf.Abs(normal.x) > 0.5f ? new Vector2(point.z, point.y)
                : new Vector2(point.x, point.y);
            uv[i] /= tile;
        }

        mesh.uv = uv;
        return mesh;
    }

    private void Trim(Vector3 position, Vector3 size, Color color)
    {
        if (!glows.TryGetValue(color, out Material material))
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
                shader = Shader.Find("Sprites/Default");
            if (shader == null)
                shader = Shader.Find("Universal Render Pipeline/Lit");

            material = new Material(shader);
            // Brighter than white, so the bloom picks it up.
            Color bright = color * 2.2f;
            bright.a = 1f;
            if (material.HasProperty("_BaseColor"))
                material.SetColor("_BaseColor", bright);
            else
                material.color = bright;

            glows[color] = material;
            created.Add(material);
        }

        GameObject strip = GameObject.CreatePrimitive(PrimitiveType.Cube);
        strip.name = "Trim";
        Collider strikeThrough = strip.GetComponent<Collider>();
        strikeThrough.enabled = false;
        Destroy(strikeThrough);

        strip.transform.SetParent(transform, true);
        strip.transform.position = position;
        strip.transform.localScale = size;

        Renderer view = strip.GetComponent<Renderer>();
        view.sharedMaterial = material;
        view.shadowCastingMode = ShadowCastingMode.Off;
    }

    private void AddTeamLight(Color color, float side)
    {
        // Above the spawn of that team: x from the size of the map.
        float spawnX = 0f;
        foreach (TeamSpawnPoint spawn in FindObjectsByType<TeamSpawnPoint>(FindObjectsSortMode.None))
        {
            if (spawnX == 0f && spawn.transform.position.x * side > 0f)
                spawnX = Mathf.Abs(spawn.transform.position.x);
        }

        GameObject holder = new GameObject("Team Light");
        holder.transform.SetParent(transform, true);
        holder.transform.position = new Vector3(side * spawnX, 4f, 0f);

        Light light = holder.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = color;
        light.intensity = 14f;
        light.range = 18f;
        light.shadows = LightShadows.None;
    }
}
