using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Server-authoritative health for a networked player.
/// Add this component to the root Player prefab.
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
        if (!IsOwner || !IsSpawned)
            return;

        const float barWidth = 240f;
        const float barHeight = 22f;
        const float left = 20f;
        const float top = 20f;

        GUI.Box(new Rect(left, top, barWidth, barHeight), GUIContent.none);

        float fill = maximumHealth > 0
            ? Mathf.Clamp01((float)currentHealth.Value / maximumHealth)
            : 0f;

        GUI.Box(new Rect(left + 2f, top + 2f, (barWidth - 4f) * fill, barHeight - 4f), GUIContent.none);

        GUI.Label(
            new Rect(left, top + barHeight + 4f, barWidth, 24f),
            $"HP: {currentHealth.Value} / {maximumHealth}");
    }
}
