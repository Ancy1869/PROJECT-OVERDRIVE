using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public enum ZoneBuff
{
    Speed = 0,
    Damage = 1
}

/// <summary>
/// A capture zone placed in the scene (NetworkObject + CaptureZone).
/// A team that stands alone inside captures it; while a team holds the zone it
/// receives the zone's buff. Capturing a zone does NOT win the round.
///
/// Capture rules (server-authoritative, only while the round is live):
///  - only one team inside: that team's progress fills up (captureSeconds)
///  - both teams inside: contested, nothing changes
///  - nobody inside: nothing changes (the owner keeps the zone)
///  - taking a zone from the enemy means draining their progress first, then filling yours
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public sealed class CaptureZone : NetworkBehaviour
{
    private static readonly List<CaptureZone> all = new List<CaptureZone>();

    [SerializeField] private ZoneBuff buff = ZoneBuff.Speed;
    [SerializeField, Min(0.5f)] private float radius = 2.2f;
    [SerializeField, Min(0.5f)] private float captureSeconds = 6f;
    [SerializeField, Min(1f)] private float speedMultiplier = 1.25f;
    [SerializeField, Min(1f)] private float damageMultiplier = 1.2f;

    private readonly NetworkVariable<int> ownerTeam = new NetworkVariable<int>(-1);
    private readonly NetworkVariable<int> capturingTeam = new NetworkVariable<int>(-1);
    private readonly NetworkVariable<float> progress = new NetworkVariable<float>(0f);

    private LineRenderer ring;
    private GUIStyle labelStyle;

    public static IReadOnlyList<CaptureZone> All => all;
    public int OwnerTeam => ownerTeam.Value;
    public ZoneBuff Buff => buff;

    public string BuffText
    {
        get
        {
            return buff == ZoneBuff.Speed
                ? "SPEED +" + Mathf.RoundToInt((speedMultiplier - 1f) * 100f) + "%"
                : "DAMAGE +" + Mathf.RoundToInt((damageMultiplier - 1f) * 100f) + "%";
        }
    }

    public void Configure(ZoneBuff zoneBuff, float zoneRadius)
    {
        buff = zoneBuff;
        radius = Mathf.Max(0.5f, zoneRadius);
    }

    /// <summary>Local: used when another map than the one saved in the scene is played.</summary>
    public void MoveTo(Vector3 position)
    {
        transform.position = position;

        if (ring != null)
            ZoneVisuals.SetRing(ring, position + Vector3.up * 0.15f, radius);
    }

    // ------------------------------------------------- buffs (read on the server)

    public static float GetSpeedMultiplier(int team)
    {
        return GetMultiplier(team, ZoneBuff.Speed);
    }

    public static float GetDamageMultiplier(int team)
    {
        return GetMultiplier(team, ZoneBuff.Damage);
    }

    private static float GetMultiplier(int team, ZoneBuff wanted)
    {
        float result = 1f;
        if (team < 0)
            return result;

        foreach (CaptureZone zone in all)
        {
            if (zone == null || zone.buff != wanted || zone.ownerTeam.Value != team)
                continue;

            result *= wanted == ZoneBuff.Speed ? zone.speedMultiplier : zone.damageMultiplier;
        }

        return result;
    }

    public static void ServerResetAll()
    {
        foreach (CaptureZone zone in all)
        {
            if (zone != null)
                zone.ServerResetState();
        }
    }

    private void ServerResetState()
    {
        if (!IsServer || !IsSpawned)
            return;

        ownerTeam.Value = -1;
        capturingTeam.Value = -1;
        progress.Value = 0f;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        all.Clear();
    }

    // ---------------------------------------------------------------- lifecycle

    public override void OnNetworkSpawn()
    {
        if (!all.Contains(this))
            all.Add(this);

        if (!Application.isBatchMode)
        {
            ring = ZoneVisuals.CreateRing(transform, "Zone Ring", 0.2f, Color.white);
            ZoneVisuals.SetRing(ring, transform.position + Vector3.up * 0.15f, radius);
        }
    }

    public override void OnNetworkDespawn()
    {
        all.Remove(this);

        if (ring != null)
            Destroy(ring.gameObject);
    }

    private void Update()
    {
        if (!IsSpawned)
            return;

        UpdateRing();

        if (IsServer)
            ServerUpdateCapture();
    }

    private void ServerUpdateCapture()
    {
        MatchManager match = MatchManager.Instance;
        if (match == null || match.Phase != MatchPhase.Live)
            return;

        match.ServerGetTeamPresence(transform.position, radius, out bool team0Inside, out bool team1Inside);

        // Empty or contested: nothing changes.
        if (team0Inside == team1Inside)
            return;

        int team = team0Inside ? 0 : 1;

        // Already fully held by this team.
        if (ownerTeam.Value == team && capturingTeam.Value == team && progress.Value >= 1f)
            return;

        float step = Time.deltaTime / captureSeconds;

        if (capturingTeam.Value != team)
        {
            // Drain the other team's progress first.
            progress.Value = Mathf.Max(0f, progress.Value - step);
            if (progress.Value <= 0f)
                capturingTeam.Value = team;
        }
        else
        {
            progress.Value = Mathf.Min(1f, progress.Value + step);
            if (progress.Value >= 1f)
                ownerTeam.Value = team;
        }
    }

    // ----------------------------------------------------------- visuals / HUD

    private bool IsVisiblePhase()
    {
        MatchManager match = MatchManager.Instance;
        return match != null
            && (match.Phase == MatchPhase.Countdown || match.Phase == MatchPhase.Live);
    }

    private void UpdateRing()
    {
        if (ring == null)
            return;

        bool visible = IsVisiblePhase();
        ring.enabled = visible;
        if (!visible)
            return;

        Color neutral = new Color(0.85f, 0.85f, 0.85f, 1f);
        Color color = neutral;

        if (ownerTeam.Value >= 0)
            color = MatchManager.GetTeamColor(ownerTeam.Value);
        else if (capturingTeam.Value >= 0)
            color = Color.Lerp(neutral, MatchManager.GetTeamColor(capturingTeam.Value), progress.Value);

        ZoneVisuals.SetColor(ring, color);
    }

    private void OnGUI()
    {
        if (!IsSpawned || Event.current.type != EventType.Repaint || !IsVisiblePhase())
            return;

        Camera viewCamera = Camera.main;
        if (viewCamera == null)
            return;

        Vector3 screenPosition = viewCamera.WorldToScreenPoint(transform.position + Vector3.up * 2.2f);
        if (screenPosition.z <= 0f)
            return;

        if (labelStyle == null)
        {
            labelStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                richText = true
            };
        }

        string status;
        if (ownerTeam.Value >= 0)
        {
            string hex = ColorUtility.ToHtmlStringRGB(MatchManager.GetTeamColor(ownerTeam.Value));
            status = "<color=#" + hex + ">HELD BY " + MatchManager.GetTeamName(ownerTeam.Value) + "</color>";
        }
        else if (capturingTeam.Value >= 0 && progress.Value > 0f)
        {
            status = "CAPTURING " + Mathf.RoundToInt(progress.Value * 100f) + "%";
        }
        else
        {
            status = "NEUTRAL";
        }

        float x = screenPosition.x - 100f;
        float y = Screen.height - screenPosition.y - 18f;
        GUI.Label(new Rect(x, y, 200f, 20f), BuffText, labelStyle);
        GUI.Label(new Rect(x, y + 16f, 200f, 20f), status, labelStyle);
    }
}
