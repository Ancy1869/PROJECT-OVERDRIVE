using UnityEngine;

/// <summary>
/// Materials for objects that are built while the game runs. A primitive keeps Unity's built-in
/// material in a build, which the render pipeline cannot draw (everything turns pink), so each one
/// needs a material with a URP shader.
/// </summary>
public static class RuntimeMaterials
{
    private static Shader lit;
    private static Shader unlit;

    /// <summary>Shows the colour as it is, whatever the light does. Every call makes a new material.</summary>
    public static Material Unlit(Color color)
    {
        if (unlit == null)
        {
            unlit = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlit == null)
                unlit = Shader.Find("Sprites/Default"); // always part of a build
        }

        return new Material(unlit) { color = color };
    }

    /// <summary>Shaded by the scene lights.</summary>
    public static Material Lit(Color color)
    {
        if (lit == null)
            lit = Shader.Find("Universal Render Pipeline/Lit");

        return lit != null ? new Material(lit) { color = color } : Unlit(color);
    }
}
