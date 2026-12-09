using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Marks a spawn position for one team. The MatchManager picks from these.
/// Forward direction (blue arrow in the Scene view) is the spawn look direction.
/// </summary>
public sealed class TeamSpawnPoint : MonoBehaviour
{
    private static readonly List<TeamSpawnPoint> all = new List<TeamSpawnPoint>();

    [SerializeField, Range(0, 1)] private int team;

    public static IReadOnlyList<TeamSpawnPoint> All => all;
    public int Team => team;

    public void Configure(int teamIndex)
    {
        team = Mathf.Clamp(teamIndex, 0, 1);
    }

    private void OnEnable()
    {
        if (!all.Contains(this))
            all.Add(this);
    }

    private void OnDisable()
    {
        all.Remove(this);
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = MatchManager.GetTeamColor(team);
        Gizmos.DrawWireSphere(transform.position, 0.5f);
        Gizmos.DrawRay(transform.position, transform.forward * 1.5f);
    }
}
