using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Local, purely visual card effects for the CARDTRICK kit (teleport swirl, homing card, burst,
/// soul card). Nothing here is networked: the gameplay code sends a cosmetic RPC and every
/// machine calls these methods. Cards are cheap primitives without colliders, so they can never
/// block a shot. Skipped completely on machines without graphics (batch mode / dedicated server).
/// </summary>
public static class CardFx
{
    public static readonly Color CardWhite = new Color(0.96f, 0.95f, 0.9f);
    public static readonly Color CardRed = new Color(0.9f, 0.12f, 0.2f);
    public static readonly Color CardBlack = new Color(0.1f, 0.1f, 0.13f);
    public static readonly Color SoulPurple = new Color(0.7f, 0.45f, 1f);

    private static readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();
    private static Shader shader;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        materials.Clear();
        shader = null;
    }

    // --------------------------------------------------------------- public API

    /// <summary>Cards fly out of a point, fall and shrink away (impact / pop).</summary>
    public static void Burst(Vector3 center, int count, float speed = 4f)
    {
        if (Application.isBatchMode)
            return;

        for (int i = 0; i < count; i++)
        {
            Color mark = UnityEngine.Random.value < 0.5f ? CardRed : CardBlack;
            CardFxPiece piece = CreatePiece(center, CardWhite, mark, 0.35f);

            piece.PieceMode = CardFxPiece.Mode.Free;
            piece.Velocity = UnityEngine.Random.onUnitSphere * speed * UnityEngine.Random.Range(0.6f, 1.2f);
            piece.Velocity.y = Mathf.Abs(piece.Velocity.y) * 0.6f + 1f;
            piece.Gravity = 9f;
            piece.Spin = UnityEngine.Random.onUnitSphere * 720f;
            piece.Lifetime = UnityEngine.Random.Range(0.55f, 0.85f);
        }
    }

    /// <summary>Ring of cards that spiral upwards: teleport start / end.</summary>
    public static void Swirl(Vector3 center)
    {
        if (Application.isBatchMode)
            return;

        const int cardCount = 12;
        for (int i = 0; i < cardCount; i++)
        {
            float angle = i / (float)cardCount * Mathf.PI * 2f;
            Vector3 radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            Vector3 tangent = new Vector3(-radial.z, 0f, radial.x);

            Color mark = i % 2 == 0 ? CardRed : CardBlack;
            CardFxPiece piece = CreatePiece(center + radial * 0.9f + Vector3.up * (i % 3) * 0.35f, CardWhite, mark, 0.32f);

            piece.PieceMode = CardFxPiece.Mode.Free;
            piece.Velocity = tangent * 5f + Vector3.up * 3.2f - radial * 0.8f;
            piece.Gravity = 0f;
            piece.Spin = new Vector3(0f, 540f, 360f);
            piece.Lifetime = 0.6f;
        }
    }

    /// <summary>
    /// One card flying from a point to a point in an arc (the thrown card of Shadow Shuffle).
    /// The callback runs when it arrives (the card is gone then; the caller may leave a marker).
    /// </summary>
    public static void Flight(Vector3 from, Vector3 to, float seconds, Action arrived = null, float arcHeight = 0.6f)
    {
        if (Application.isBatchMode)
        {
            if (arrived != null)
                arrived();

            return;
        }

        CardFxPiece piece = CreatePiece(from, CardWhite, CardRed, 0.5f);
        piece.PieceMode = CardFxPiece.Mode.Homing;
        piece.From = from;
        piece.LastTargetPoint = to;
        piece.Duration = Mathf.Max(0.05f, seconds);
        piece.ArcHeight = arcHeight;
        piece.Spin = new Vector3(0f, 0f, 900f);
        piece.Arrived = arrived;
    }

    /// <summary>
    /// Shadow Shuffle: a card is thrown high into the air to a point, hangs there for a moment
    /// and pops. (The callback lives here, not in the RPC method that calls this.)
    /// </summary>
    public static void ThrowMarker(Vector3 from, Vector3 to, float flightSeconds, float hoverSeconds)
    {
        Flight(from, to, flightSeconds, () => Marker(to, hoverSeconds), 1.4f);
    }

    /// <summary>
    /// A card that hangs in the air for a moment and then pops: the marker Shadow Shuffle pulls
    /// the player towards.
    /// </summary>
    public static void Marker(Vector3 position, float seconds)
    {
        if (Application.isBatchMode)
            return;

        CardFxPiece piece = CreatePiece(position, CardWhite, CardRed, 0.75f);
        piece.PieceMode = CardFxPiece.Mode.Hover;
        piece.Anchor = position;
        UnityEngine.Object.Destroy(piece.gameObject, Mathf.Max(0.05f, seconds));
    }

    /// <summary>
    /// A plain card object (no effect component, no collider) for effects that move their cards
    /// themselves, like the Dead Man's Hand swarm. The caller destroys it.
    /// </summary>
    public static GameObject CreateLooseCard(bool red, float size)
    {
        if (Application.isBatchMode)
            return null;

        return CreateCard(CardWhite, red ? CardRed : CardBlack, size);
    }

    /// <summary>
    /// A card flying from a point to a moving target (Dead Man's Hand). The callback runs when it
    /// arrives (used to pop the card into several smaller ones).
    /// </summary>
    public static void HomingFlight(Vector3 from, Transform target, Vector3 targetOffset, float seconds, Action arrived)
    {
        if (Application.isBatchMode)
        {
            if (arrived != null)
                arrived();

            return;
        }

        CardFxPiece piece = CreatePiece(from, CardBlack, CardRed, 0.6f);
        piece.PieceMode = CardFxPiece.Mode.Homing;
        piece.From = from;
        piece.Target = target;
        piece.TargetOffset = targetOffset;
        piece.LastTargetPoint = target != null ? target.position + targetOffset : from;
        piece.Duration = Mathf.Max(0.05f, seconds);
        piece.Spin = new Vector3(0f, 0f, 1100f);
        piece.Arrived = arrived;
    }

    /// <summary>The soul card floating above a corpse. Returns the object so the caller can remove it.</summary>
    public static GameObject Hover(Vector3 position)
    {
        if (Application.isBatchMode)
            return null;

        CardFxPiece piece = CreatePiece(position, SoulPurple, CardWhite, 0.9f);
        piece.PieceMode = CardFxPiece.Mode.Hover;
        piece.Anchor = position;
        return piece.gameObject;
    }

    /// <summary>The soul card is pulled in: it swoops to the player's view and vanishes.</summary>
    public static void PullToCamera(GameObject card)
    {
        if (card == null)
            return;

        CardFxPiece piece = card.GetComponent<CardFxPiece>();
        if (piece == null)
        {
            UnityEngine.Object.Destroy(card);
            return;
        }

        piece.PieceMode = CardFxPiece.Mode.PullToCamera;
        piece.Spin = new Vector3(0f, 540f, 0f);
    }

    // ------------------------------------------------------------------ internals

    private static CardFxPiece CreatePiece(Vector3 position, Color face, Color mark, float size)
    {
        GameObject card = CreateCard(face, mark, size);
        card.transform.position = position;
        card.transform.rotation = UnityEngine.Random.rotation;

        CardFxPiece piece = card.AddComponent<CardFxPiece>();
        piece.BaseScale = card.transform.localScale;
        return piece;
    }

    private static GameObject CreateCard(Color face, Color mark, float size)
    {
        GameObject card = GameObject.CreatePrimitive(PrimitiveType.Cube);
        card.name = "Card FX";
        PrepareVisual(card, face);

        // Playing card proportions: 5 : 7 : thin.
        card.transform.localScale = new Vector3(0.5f, 0.7f, 0.03f) * size;

        // Coloured mark in the middle, sticks out on both faces.
        GameObject symbol = GameObject.CreatePrimitive(PrimitiveType.Cube);
        symbol.name = "Mark";
        PrepareVisual(symbol, mark);
        symbol.transform.SetParent(card.transform, false);
        symbol.transform.localScale = new Vector3(0.45f, 0.35f, 1.6f);
        return card;
    }

    private static void PrepareVisual(GameObject visual, Color color)
    {
        // The primitive comes with a collider: remove it right now so it can never block a ray.
        Collider collider = visual.GetComponent<Collider>();
        if (collider != null)
            UnityEngine.Object.DestroyImmediate(collider);

        Renderer cardRenderer = visual.GetComponent<Renderer>();
        cardRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        cardRenderer.receiveShadows = false;

        Material material = GetMaterial(color);
        if (material != null)
            cardRenderer.sharedMaterial = material;
        else
            cardRenderer.material.color = color;
    }

    private static Material GetMaterial(Color color)
    {
        string key = ColorUtility.ToHtmlStringRGBA(color);
        if (materials.TryGetValue(key, out Material cached) && cached != null)
            return cached;

        if (shader == null)
        {
            // Use whichever unlit-ish shader exists in this project (URP first).
            shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
        }

        if (shader == null)
            return null;

        Material material = new Material(shader);
        material.color = color;
        materials[key] = material;
        return material;
    }
}
