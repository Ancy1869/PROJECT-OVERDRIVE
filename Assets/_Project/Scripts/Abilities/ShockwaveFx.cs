using UnityEngine;

/// <summary>
/// Purely visual expanding ring (shockwave / pulse). Local only, nothing is networked here:
/// the server tells every client to spawn one (see PlayerAbilities).
/// </summary>
public sealed class ShockwaveFx : MonoBehaviour
{
    private LineRenderer ring;
    private Vector3 center;
    private float maxRadius;
    private float duration;
    private float age;

    public static void Spawn(Vector3 position, float radius, Color color)
    {
        // Dedicated servers / batch mode render nothing.
        if (Application.isBatchMode)
            return;

        GameObject host = new GameObject("Shockwave Fx");
        host.transform.position = position;

        ShockwaveFx fx = host.AddComponent<ShockwaveFx>();
        fx.ring = ZoneVisuals.CreateRing(host.transform, "Ring", 0.3f, color);
        fx.center = position + Vector3.up * 0.2f;
        fx.maxRadius = Mathf.Max(0.5f, radius);
        fx.duration = 0.45f;
        ZoneVisuals.SetRing(fx.ring, fx.center, 0.5f);
    }

    private void Update()
    {
        age += Time.deltaTime;
        float t = Mathf.Clamp01(age / duration);

        // Fast at first, slowing down towards the edge.
        float eased = 1f - (1f - t) * (1f - t);
        ZoneVisuals.SetRing(ring, center, Mathf.Lerp(0.5f, maxRadius, eased));

        if (t >= 1f)
            Destroy(gameObject);
    }

    private void OnDestroy()
    {
        if (ring != null && ring.sharedMaterial != null)
            Destroy(ring.sharedMaterial);
    }
}
