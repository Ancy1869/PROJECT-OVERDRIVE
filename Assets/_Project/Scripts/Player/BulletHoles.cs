using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Holes that bullets leave in walls and floors. Cosmetic and local on every machine; the positions
/// come from the server's own rays (NetworkHitscanWeapon). Uses sprites, so no material or shader
/// setup is needed. The oldest hole goes when there are too many.
/// </summary>
public static class BulletHoles
{
    private const int MaxHoles = 150;
    private const float LifetimeSeconds = 25f;
    private const float Size = 0.14f;   // metres across, including the soft dust ring

    private static readonly Queue<GameObject> holes = new Queue<GameObject>();
    private static Sprite sprite;
    private static Sprite slitSprite;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        holes.Clear();
        sprite = null;
        slitSprite = null;
    }

    public static void Add(Vector3 point, Vector3 normal)
    {
        if (Application.isBatchMode || normal.sqrMagnitude < 0.5f)
            return;

        if (sprite == null)
            sprite = CreateSprite();

        Place(sprite, point, normal, Random.Range(0f, 360f), Vector3.one * (Size * Random.Range(0.85f, 1.15f)));
    }

    /// <summary>A thrown card does not punch a round hole but leaves a narrow cut.</summary>
    public static void AddCardSlit(Vector3 point, Vector3 normal)
    {
        if (Application.isBatchMode || normal.sqrMagnitude < 0.5f)
            return;

        if (slitSprite == null)
            slitSprite = CreateSlitSprite();

        Place(slitSprite, point, normal, Random.Range(-35f, 35f), Vector3.one * (0.26f * Random.Range(0.85f, 1.15f)));
    }

    private static void Place(Sprite look, Vector3 point, Vector3 normal, float roll, Vector3 scale)
    {
        GameObject hole = new GameObject("Bullet Hole");

        // A little off the surface (no flickering), turned randomly so they do not all look alike.
        hole.transform.SetPositionAndRotation(
            point + normal * 0.006f,
            Quaternion.LookRotation(-normal) * Quaternion.Euler(0f, 0f, roll));
        hole.transform.localScale = scale;

        hole.AddComponent<SpriteRenderer>().sprite = look;
        Object.Destroy(hole, LifetimeSeconds);

        holes.Enqueue(hole);
        while (holes.Count > MaxHoles)
        {
            GameObject oldest = holes.Dequeue();
            if (oldest != null)
                Object.Destroy(oldest);
        }
    }

    /// <summary>A thin pointed cut with a light paper-like edge, 1 unit long at scale 1.</summary>
    private static Sprite CreateSlitSprite()
    {
        const int size = 64;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.wrapMode = TextureWrapMode.Clamp;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f; // along the cut
                float dy = (y + 0.5f) / size * 2f - 1f; // across
                float halfWidth = 0.17f * Mathf.Max(0f, 1f - dx * dx);
                float across = Mathf.Abs(dy);

                Color color = Color.clear;
                if (across < halfWidth * 0.6f)
                    color = new Color(0.02f, 0.02f, 0.02f, 1f);
                else if (across < halfWidth)
                    color = new Color(0.85f, 0.82f, 0.75f, 0.85f);

                texture.SetPixel(x, y, color);
            }
        }

        texture.Apply();
        return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), size);
    }

    /// <summary>Dark core, ragged edge, faint dust ring. Drawn in code, 1 unit wide at scale 1.</summary>
    private static Sprite CreateSprite()
    {
        const int size = 64;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.wrapMode = TextureWrapMode.Clamp;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f;
                float dy = (y + 0.5f) / size * 2f - 1f;
                float angle = Mathf.Atan2(dy, dx);
                float radius = Mathf.Sqrt(dx * dx + dy * dy)
                    * (1f + 0.14f * Mathf.Sin(angle * 7f) + 0.09f * Mathf.Sin(angle * 13f + 1.3f));

                Color color;
                if (radius < 0.38f)
                    color = new Color(0.02f, 0.02f, 0.02f, 1f);
                else if (radius < 0.55f)
                    color = new Color(0.12f, 0.11f, 0.1f, 0.95f);
                else
                    color = new Color(0.08f, 0.07f, 0.06f, Mathf.Clamp01((1f - radius) / 0.45f) * 0.55f);

                texture.SetPixel(x, y, color);
            }
        }

        texture.Apply();
        return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), size);
    }
}
