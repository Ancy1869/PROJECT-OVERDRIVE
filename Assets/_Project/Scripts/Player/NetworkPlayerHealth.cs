using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Server-authoritative health for a networked player.
/// Add this component to the root Player prefab.
/// Other clients see this player's health above their head.
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public sealed class NetworkPlayerHealth : NetworkBehaviour
{
    [Header("Health")]
    [SerializeField, Min(1)] private int maximumHealth = 100;

    [Header("World Health Bar")]
    [SerializeField, Min(0.1f)] private float barHeight = 2.2f;
    [SerializeField, Min(0.1f)] private float barWidth = 1.2f;

    private readonly NetworkVariable<int> currentHealth = new NetworkVariable<int>(
        100,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    public int CurrentHealth => currentHealth.Value;
    public int MaximumHealth => maximumHealth;

    public override void OnNetworkSpawn()
    {
        if (IsServer)
            currentHealth.Value = maximumHealth;

        currentHealth.OnValueChanged += OnHealthChanged;
    }

    public override void OnNetworkDespawn()
    {
        currentHealth.OnValueChanged -= OnHealthChanged;
    }

    /// <summary>Call this only on the server when a valid hit is confirmed.</summary>
    public void ApplyDamage(int amount)
    {
        if (!IsServer || amount <= 0 || currentHealth.Value <= 0)
            return;

        currentHealth.Value = Mathf.Max(0, currentHealth.Value - amount);
    }

    private void OnHealthChanged(int previousValue, int newValue)
    {
        // Reserved for hit reactions, sound and death handling.
    }

    private void OnGUI()
    {
        // Only show other players: your own health bar would sit behind your first-person camera.
        if (!IsSpawned || IsOwner)
            return;

        Camera viewCamera = Camera.main;
        if (viewCamera == null)
            return;

        Vector3 worldPosition = transform.position + Vector3.up * barHeight;
        Vector3 screenPosition = viewCamera.WorldToScreenPoint(worldPosition);

        if (screenPosition.z <= 0f)
            return;

        float width = barWidth * 100f;
        const float height = 12f;
        float x = screenPosition.x - width * 0.5f;
        float y = Screen.height - screenPosition.y;

        float healthPercent = maximumHealth > 0
            ? Mathf.Clamp01((float)currentHealth.Value / maximumHealth)
            : 0f;

        Color previousColor = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.8f);
        GUI.DrawTexture(new Rect(x - 1f, y - 1f, width + 2f, height + 2f), Texture2D.whiteTexture);

        GUI.color = Color.red;
        GUI.DrawTexture(new Rect(x, y, width, height), Texture2D.whiteTexture);

        GUI.color = Color.Lerp(Color.red, Color.green, healthPercent);
        GUI.DrawTexture(new Rect(x, y, width * healthPercent, height), Texture2D.whiteTexture);

        GUI.color = Color.white;
        GUIStyle labelStyle = GUI.skin.label;
        labelStyle.alignment = TextAnchor.MiddleCenter;
        labelStyle.fontSize = 12;
        GUI.Label(new Rect(x - 10f, y - 20f, width + 20f, 18f),
            $"{currentHealth.Value} / {maximumHealth}", labelStyle);

        GUI.color = previousColor;
    }
}
