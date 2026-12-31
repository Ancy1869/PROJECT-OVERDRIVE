using UnityEngine;

/// <summary>Looks only, built in code: chain lines and thorn patches.</summary>
public static class ChainVisuals
{
    private static readonly Color Steel = new Color(0.55f, 0.57f, 0.62f);
    private static readonly Color Thorn = new Color(0.55f, 0.08f, 0.14f);

    private static Material steelMaterial;
    private static Material thornMaterial;

    private static Material Create(Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Lit");

        return new Material(shader) { color = color };
    }

    /// <param name="follow">The start of the chain moves with this (the user), may be null.</param>
    public static void Chain(Transform follow, Vector3 from, Vector3 to, float seconds)
    {
        if (steelMaterial == null)
            steelMaterial = Create(Steel);

        GameObject chain = new GameObject("Chain");
        LineRenderer line = chain.AddComponent<LineRenderer>();
        line.positionCount = 2;
        line.SetPosition(0, from);
        line.SetPosition(1, to);
        line.widthMultiplier = 0.09f;
        line.sharedMaterial = steelMaterial;

        ChainLine mover = chain.AddComponent<ChainLine>();
        mover.Follow = follow;
        mover.Offset = follow != null ? from - follow.position : Vector3.zero;

        Object.Destroy(chain, seconds);
    }

    public static void Thorns(Vector3 position, float radius, float seconds)
    {
        if (thornMaterial == null)
            thornMaterial = Create(Thorn);

        GameObject patch = new GameObject("Thorn Patch");
        patch.transform.position = position;
        patch.AddComponent<RoundObject>();

        System.Random random = new System.Random(position.GetHashCode());
        for (int i = 0; i < 70; i++)
        {
            float angle = (float)random.NextDouble() * Mathf.PI * 2f;
            float distance = Mathf.Sqrt((float)random.NextDouble()) * radius;
            float height = 0.25f + (float)random.NextDouble() * 0.35f;

            GameObject spike = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Collider spikeCollider = spike.GetComponent<Collider>();
            spikeCollider.enabled = false; // thorns never block
            Object.Destroy(spikeCollider);

            spike.transform.SetParent(patch.transform, false);
            spike.transform.localPosition = new Vector3(Mathf.Cos(angle) * distance, height * 0.4f, Mathf.Sin(angle) * distance);
            spike.transform.localRotation = Quaternion.Euler(random.Next(-40, 40), random.Next(0, 360), random.Next(-40, 40));
            spike.transform.localScale = new Vector3(0.07f, height, 0.07f);
            spike.GetComponent<Renderer>().sharedMaterial = thornMaterial;
        }

        Object.Destroy(patch, seconds);
    }

    /// <summary>Removes itself when the round is over.</summary>
    private sealed class RoundObject : MonoBehaviour
    {
        private void Update()
        {
            MatchManager match = MatchManager.Instance;
            if (match != null && (match.Phase == MatchPhase.Countdown || match.Phase == MatchPhase.HeroSelect))
                Destroy(gameObject);
        }
    }

    private sealed class ChainLine : MonoBehaviour
    {
        public Transform Follow;
        public Vector3 Offset;

        private void LateUpdate()
        {
            if (Follow != null)
                GetComponent<LineRenderer>().SetPosition(0, Follow.position + Offset);
        }
    }
}
