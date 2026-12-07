using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Server-authoritative health for a networked player.
/// Other players see this player's health above their head.
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public sealed class NetworkPlayerHealth : NetworkBehaviour
{
    [Header("Health")]
    [SerializeField, Min(1)] private int maximumHealth = 100;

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

    public void ApplyDamage(int amount)
    {
        if (!IsServer || amount <= 0 || currentHealth.Value <= 0)
            return;

        currentHealth.Value = Mathf.Max(0, currentHealth.Value - amount);
    }

    private void OnHealthChanged(int previousValue, int newValue)
    {
    }

    private void OnGUI()
    {
        if (!IsSpawned || IsOwner || currentHealth.Value <= 0)
            return;

        Camera viewCamera = Camera.main;
        if (viewCamera == null)
            return;

        Vector3 screenPosition = viewCamera.WorldToScreenPoint(
            transform.position + Vector3.up * 1.35f);

        if (screenPosition.z <= 0f)
            return;

        const float width = 110f;
        const float height = 28f;
        float x = screenPosition.x - width * 0.5f;
        float y = Screen.height - screenPosition.y - height * 0.5f;

        GUI.Box(new Rect(x, y, width, height), GUIContent.none);

        float fill = maximumHealth > 0
            ? Mathf.Clamp01((float)currentHealth.Value / maximumHealth)
            : 0f;

        Color previousColor = GUI.color;
        GUI.color = Color.green;
        GUI.Box(new Rect(x + 3f, y + 3f, (width - 6f) * fill, 8f), GUIContent.none);
        GUI.color = previousColor;

        GUI.Label(
            new Rect(x, y + 11f, width, 16f),
            $"{currentHealth.Value} / {maximumHealth}");
    }
}
