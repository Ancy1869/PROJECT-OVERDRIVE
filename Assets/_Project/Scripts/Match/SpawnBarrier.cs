using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The wall that keeps a team inside its spawn during the buy phase (like in Valorant).
/// Built at runtime on every machine: movement is simulated by the owner, so a local collider is
/// all that is needed. Shooting and abilities are locked while it stands, nothing else has to
/// know about it. Drawn as a see-through grid in the team colour.
/// </summary>
public static class SpawnBarrier
{
    private const float BarThickness = 0.06f;
    private const float BarSpacing = 0.75f;

    /// <param name="bottomCenter">Point on the floor in the middle of the opening.</param>
    /// <param name="width">Width of the opening along the z axis.</param>
    public static GameObject Create(Scene scene, string name, Vector3 bottomCenter, float width, float height, Color color)
    {
        GameObject barrier = new GameObject(name);
        SceneManager.MoveGameObjectToScene(barrier, scene);
        barrier.transform.position = bottomCenter;

        BoxCollider wall = barrier.AddComponent<BoxCollider>();
        wall.center = new Vector3(0f, height * 0.5f, 0f);
        wall.size = new Vector3(0.3f, height, width);

        // Use whichever unlit-ish shader exists in this project (URP first).
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Lit");

        Material material = new Material(shader);
        material.color = color;

        int rows = Mathf.RoundToInt(height / BarSpacing);
        for (int i = 0; i <= rows; i++)
            AddBar(barrier.transform, material, new Vector3(0f, height * i / rows, 0f),
                new Vector3(BarThickness, BarThickness, width));

        int columns = Mathf.RoundToInt(width / BarSpacing);
        for (int i = 0; i <= columns; i++)
            AddBar(barrier.transform, material, new Vector3(0f, height * 0.5f, width * ((float)i / columns - 0.5f)),
                new Vector3(BarThickness, height, BarThickness));

        return barrier;
    }

    private static void AddBar(Transform parent, Material material, Vector3 position, Vector3 scale)
    {
        GameObject bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
        bar.name = "Bar";

        // Only the one big collider on the parent blocks.
        Collider barCollider = bar.GetComponent<Collider>();
        barCollider.enabled = false;
        Object.Destroy(barCollider);

        bar.transform.SetParent(parent, false);
        bar.transform.localPosition = position;
        bar.transform.localScale = scale;

        Renderer renderer = bar.GetComponent<Renderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }
}
