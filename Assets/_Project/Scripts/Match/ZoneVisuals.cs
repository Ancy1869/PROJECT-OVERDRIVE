using UnityEngine;

/// <summary>
/// Small helper to draw flat circles (zone borders) with a LineRenderer.
/// Purely visual and local; the gameplay logic lives in MatchManager / CaptureZone.
/// </summary>
public static class ZoneVisuals
{
    private const int Segments = 72;

    public static LineRenderer CreateRing(Transform parent, string name, float width, Color color)
    {
        GameObject ringObject = new GameObject(name);
        ringObject.transform.SetParent(parent, false);

        LineRenderer line = ringObject.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.loop = true;
        line.positionCount = Segments;
        line.widthMultiplier = width;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;

        // Use whichever unlit-ish shader exists in this project (URP first).
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Lit");

        Material material = new Material(shader);
        material.color = color;
        line.sharedMaterial = material;
        return line;
    }

    public static void SetRing(LineRenderer line, Vector3 center, float radius)
    {
        if (line == null)
            return;

        for (int i = 0; i < Segments; i++)
        {
            float angle = i / (float)Segments * Mathf.PI * 2f;
            line.SetPosition(i, center + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius));
        }
    }

    public static void SetColor(LineRenderer line, Color color)
    {
        if (line != null && line.sharedMaterial != null)
            line.sharedMaterial.color = color;
    }
}
