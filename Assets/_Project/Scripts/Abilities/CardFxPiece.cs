using System;
using UnityEngine;

/// <summary>
/// One flying / hovering card of the Cardtrick effects. Created and configured by CardFx, not meant
/// to be added by hand. Purely visual and local (nothing here is networked, no colliders).
/// </summary>
public sealed class CardFxPiece : MonoBehaviour
{
    public enum Mode
    {
        Free = 0,          // flies on its own, falls and shrinks away
        Homing = 1,        // flies from a start point to a (moving) target
        Hover = 2,         // floats and spins in place (soul card above a corpse)
        PullToCamera = 3   // fast swoop towards the local player's view
    }

    public Mode PieceMode;
    public Vector3 Velocity;
    public Vector3 Spin;               // degrees per second
    public float Gravity;
    public float Lifetime = 1f;
    public Vector3 BaseScale = Vector3.one;

    // Homing
    public Vector3 From;
    public Transform Target;
    public Vector3 TargetOffset;
    public Vector3 LastTargetPoint;
    public float Duration = 0.5f;
    public float ArcHeight = 0.6f;     // how high the card swoops on its way
    public Action Arrived;

    // Hover
    public Vector3 Anchor;

    private float age;
    private float pullSpeed = 6f;

    private void Update()
    {
        float deltaTime = Time.deltaTime;
        age += deltaTime;

        switch (PieceMode)
        {
            case Mode.Free:
                UpdateFree(deltaTime);
                break;
            case Mode.Homing:
                UpdateHoming();
                break;
            case Mode.Hover:
                UpdateHover(deltaTime);
                break;
            case Mode.PullToCamera:
                UpdatePull(deltaTime);
                break;
        }
    }

    private void UpdateFree(float deltaTime)
    {
        Velocity.y -= Gravity * deltaTime;
        transform.position += Velocity * deltaTime;
        transform.Rotate(Spin * deltaTime, Space.Self);

        // Shrink during the last 40 % of the lifetime, then disappear.
        float t = Mathf.Clamp01(age / Mathf.Max(0.05f, Lifetime));
        float shrink = t < 0.6f ? 1f : 1f - (t - 0.6f) / 0.4f;
        transform.localScale = BaseScale * Mathf.Max(0.01f, shrink);

        if (age >= Lifetime)
            Destroy(gameObject);
    }

    private void UpdateHoming()
    {
        if (Target != null)
            LastTargetPoint = Target.position + TargetOffset;

        float t = Mathf.Clamp01(age / Mathf.Max(0.05f, Duration));
        float eased = t * t * (3f - 2f * t);

        Vector3 position = Vector3.Lerp(From, LastTargetPoint, eased);
        position.y += Mathf.Sin(t * Mathf.PI) * ArcHeight; // arc: the card swoops in
        transform.position = position;
        transform.Rotate(Spin * Time.deltaTime, Space.Self);

        if (t >= 1f)
        {
            Action callback = Arrived;
            Arrived = null;
            if (callback != null)
                callback();

            Destroy(gameObject);
        }
    }

    private void UpdateHover(float deltaTime)
    {
        transform.position = Anchor + Vector3.up * (Mathf.Sin(Time.time * 2.2f) * 0.12f);
        transform.Rotate(0f, 110f * deltaTime, 0f, Space.World);
    }

    private void UpdatePull(float deltaTime)
    {
        Camera view = Camera.main;
        if (view == null)
        {
            Destroy(gameObject);
            return;
        }

        // Flies to the lower right of the screen, where the stored card is shown.
        Transform viewTransform = view.transform;
        Vector3 goal = viewTransform.position + viewTransform.forward * 0.7f
            + viewTransform.right * 0.45f - viewTransform.up * 0.15f;

        pullSpeed += 40f * deltaTime;
        transform.position = Vector3.MoveTowards(transform.position, goal, pullSpeed * deltaTime);
        transform.Rotate(Spin * deltaTime, Space.Self);

        float distance = Vector3.Distance(transform.position, goal);
        transform.localScale = BaseScale * Mathf.Clamp01(distance / 1.5f + 0.2f);

        if (distance < 0.1f || age > 1.5f)
            Destroy(gameObject);
    }
}
