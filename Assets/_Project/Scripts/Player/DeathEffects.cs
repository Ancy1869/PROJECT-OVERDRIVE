using System.Collections.Generic;
using UnityEngine;
using Unity.Netcode;
using UnityEngine.InputSystem;

// What a death looks like. Purely cosmetic and local on every machine (nothing here is networked
// or has a collider): NetworkPlayerHealth sends one message right before the player object is
// despawned.

/// <summary>The body of a dead player: tips over backwards and disappears after a few seconds.</summary>
public sealed class PlayerCorpse : MonoBehaviour
{
    private const float FallSeconds = 0.55f;
    private const float LifetimeSeconds = 8f;
    private const float FeetBelowPivot = 1f; // the player pivot is the capsule centre

    private Quaternion standing;
    private float age;

    /// <summary>Copies the look of the player (hero model if there is one, otherwise the capsule).</summary>
    public static void Spawn(GameObject player, Vector3 position, float yaw)
    {
        if (Application.isBatchMode || player == null)
            return;

        GameObject pivot = new GameObject("Corpse");
        pivot.transform.SetPositionAndRotation(position - Vector3.up * FeetBelowPivot, Quaternion.Euler(0f, yaw, 0f));

        GameObject body;
        HeroModelRoot model = player.GetComponentInChildren<HeroModelRoot>();
        if (model != null)
        {
            body = Instantiate(model.gameObject, model.transform.position, model.transform.rotation);

            foreach (Animator animator in body.GetComponentsInChildren<Animator>())
                animator.speed = 0f; // keep the last pose
        }
        else
        {
            body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.transform.SetPositionAndRotation(position, pivot.transform.rotation);

            Renderer source = player.GetComponentInChildren<Renderer>(true);
            if (source != null)
                body.GetComponent<Renderer>().sharedMaterial = source.sharedMaterial;
        }

        foreach (Collider part in body.GetComponentsInChildren<Collider>())
            DestroyImmediate(part);

        // The own body is invisible in first person ("shadows only"): the corpse must be visible.
        foreach (Renderer part in body.GetComponentsInChildren<Renderer>(true))
        {
            part.enabled = true;
            part.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        }

        body.transform.SetParent(pivot.transform, true);

        PlayerCorpse corpse = pivot.AddComponent<PlayerCorpse>();
        corpse.standing = pivot.transform.rotation;
        Destroy(pivot, LifetimeSeconds);
    }

    private void Update()
    {
        if (age >= FallSeconds)
            return;

        age += Time.deltaTime;
        float t = Mathf.Clamp01(age / FallSeconds);
        transform.rotation = standing * Quaternion.Euler(-88f * t * t, 0f, 0f);
    }
}

/// <summary>
/// The view of the local player while dead: moves from the eyes up and back and looks at the body,
/// then follows a living teammate during the round (SPACE: next one). Never an enemy.
/// Removed as soon as the next own player creates its camera.
/// </summary>
public sealed class DeathCamera : MonoBehaviour
{
    private const float MoveSeconds = 0.9f;
    private const float SpectateAfterSeconds = 2f;
    private const float FollowSharpness = 14f;

    private static DeathCamera current;

    private readonly List<Camera> switchedOff = new List<Camera>();
    private Camera view;
    private Vector3 from;
    private Vector3 to;
    private Vector3 lookAt;
    private Quaternion startRotation;
    private float age;
    private NetworkPlayerHealth watched;
    private GUIStyle spectateStyle;

    public static void Show(Vector3 position, float yaw)
    {
        Dismiss();
        if (Application.isBatchMode)
            return;

        GameObject holder = new GameObject("Death Camera");
        DeathCamera death = holder.AddComponent<DeathCamera>();

        Vector3 forward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
        death.lookAt = position - Vector3.up * 0.6f;
        death.from = position + Vector3.up * 0.6f;
        death.to = BeforeWall(death.from, position + Vector3.up * 2.4f - forward * 3.2f);
        death.startRotation = Quaternion.Euler(0f, yaw, 0f);
        holder.transform.SetPositionAndRotation(death.from, death.startRotation);

        death.view = holder.AddComponent<Camera>();
        death.view.tag = "MainCamera";
        death.view.nearClipPlane = 0.05f;
        death.view.fieldOfView = 75f;
        death.view.depth = 10f;

        current = death;
    }

    public static void Dismiss()
    {
        if (current == null)
            return;

        foreach (Camera other in current.switchedOff)
        {
            if (other != null)
                other.enabled = true;
        }

        current.view.enabled = false;
        Destroy(current.gameObject);
        current = null;
    }

    private static Vector3 BeforeWall(Vector3 start, Vector3 wanted)
    {
        Vector3 delta = wanted - start;
        float distance = delta.magnitude;
        float allowed = distance;

        foreach (RaycastHit hit in Physics.RaycastAll(
            start, delta / distance, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.GetComponentInParent<NetworkObject>() == null)
                allowed = Mathf.Min(allowed, Mathf.Max(0f, hit.distance - 0.2f));
        }

        return start + delta / distance * allowed;
    }

    private void LateUpdate()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsListening)
        {
            Dismiss();
            return;
        }

        // The despawned player turns the scene camera back on: keep only this one active, so
        // Camera.main (name tags, markers) means the view the player actually sees.
        foreach (Camera other in Camera.allCameras)
        {
            if (other != view)
            {
                other.enabled = false;
                switchedOff.Add(other);
            }
        }

        age += Time.deltaTime;
        if (Spectate())
            return;

        float t = Mathf.SmoothStep(0f, 1f, age / MoveSeconds);
        transform.position = Vector3.Lerp(from, to, t);

        Vector3 toBody = lookAt - transform.position;
        if (toBody.sqrMagnitude > 0.01f)
            transform.rotation = Quaternion.Slerp(startRotation, Quaternion.LookRotation(toBody), t);
    }

    /// <summary>Follow camera behind a living teammate. False: keep looking at the own body.</summary>
    private bool Spectate()
    {
        MatchManager match = MatchManager.Instance;
        if (age < SpectateAfterSeconds || match == null || MatchManager.LocalTeam < 0
            || (match.Phase != MatchPhase.Live && match.Phase != MatchPhase.RoundEnd))
        {
            watched = null;
            return false;
        }

        bool next = Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame;
        bool jumpCut = false;

        if (next || !CanWatch(watched))
        {
            NetworkPlayerHealth previous = watched;
            watched = FindTeammate();
            jumpCut = watched != previous;
        }

        if (watched == null)
            return false;

        // Only the yaw of other players is replicated, so the view stays level behind them.
        Quaternion facing = Quaternion.Euler(0f, watched.transform.eulerAngles.y, 0f);
        Vector3 head = watched.transform.position + Vector3.up * 0.8f;
        Vector3 wanted = BeforeWall(head, head + facing * new Vector3(0.6f, 0.5f, -2.8f));
        Quaternion look = facing * Quaternion.Euler(6f, 0f, 0f);

        float blend = jumpCut ? 1f : 1f - Mathf.Exp(-FollowSharpness * Time.deltaTime);
        transform.SetPositionAndRotation(
            Vector3.Lerp(transform.position, wanted, blend),
            Quaternion.Slerp(transform.rotation, look, blend));
        return true;
    }

    private static bool CanWatch(NetworkPlayerHealth player)
    {
        return player != null && player.IsSpawned && !player.IsOwner
            && player.Team == MatchManager.LocalTeam && player.CurrentHealth > 0;
    }

    private NetworkPlayerHealth FindTeammate()
    {
        List<NetworkPlayerHealth> mates = new List<NetworkPlayerHealth>();
        foreach (NetworkPlayerHealth player in FindObjectsByType<NetworkPlayerHealth>(FindObjectsSortMode.None))
        {
            if (CanWatch(player))
                mates.Add(player);
        }

        if (mates.Count == 0)
            return null;

        // Fixed order, so SPACE walks through everybody.
        mates.Sort((a, b) => a.OwnerClientId.CompareTo(b.OwnerClientId));
        // IndexOf is -1 without a current target, which starts at the first one.
        return mates[(mates.IndexOf(watched) + 1) % mates.Count];
    }

    private void OnGUI()
    {
        if (watched == null)
            return;

        if (spectateStyle == null)
        {
            spectateStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 18,
                fontStyle = FontStyle.Bold
            };
        }

        GUI.Label(new Rect(0f, Screen.height * 0.6f + 50f, Screen.width, 28f),
            "SPECTATING " + ScoreBoard.NameOf(watched.OwnerClientId) + "  -  SPACE: NEXT", spectateStyle);
    }
}
