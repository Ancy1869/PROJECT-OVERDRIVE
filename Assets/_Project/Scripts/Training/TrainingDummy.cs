using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Marks a player object as a target of the training room. It is spawned from the player prefab
/// (so weapons and abilities hit it like a player), but has no camera, input or HUD. Added before
/// the object is spawned. The training room only runs on the host alone, so this is never synced.
/// </summary>
public sealed class TrainingDummy : MonoBehaviour
{
    public static readonly List<TrainingDummy> All = new List<TrainingDummy>();

    public static bool Is(Component component) => All.Count > 0 && component.GetComponent<TrainingDummy>() != null;

    /// <summary>Walks left and right by this many metres (0: stands still).</summary>
    public float Walk;
    public Vector3 Home;
    public Vector3 Side = Vector3.right;

    private float walked;
    private PlayerAbilities abilities;

    private void Awake()
    {
        All.Add(this);
        abilities = GetComponent<PlayerAbilities>();
    }

    private void OnDestroy() => All.Remove(this);

    private void Update()
    {
        if (Walk <= 0f || (abilities != null && abilities.IsRooted))
            return;

        walked += Time.deltaTime;
        transform.position = Home + Side * (Mathf.Sin(walked * 4f / Walk) * Walk);
    }

    /// <summary>Adds the living dummies to a list of possible targets.</summary>
    public static void AddTo(List<NetworkPlayerHealth> targets)
    {
        foreach (TrainingDummy dummy in All)
        {
            if (dummy != null && dummy.TryGetComponent(out NetworkPlayerHealth health)
                && health.IsSpawned && health.CurrentHealth > 0)
                targets.Add(health);
        }
    }
}
