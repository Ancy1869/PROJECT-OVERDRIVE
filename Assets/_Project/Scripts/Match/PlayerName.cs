using UnityEngine;

/// <summary>
/// The name this player typed into the lobby, remembered on this PC. The LoadoutManager sends it
/// to the server, which hands it to everybody together with the score.
/// </summary>
public static class PlayerName
{
    public const int MaxLength = 16;
    private const string PrefsKey = "overdrive.playerName";

    private static string local;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        local = null;
    }

    public static string Local
    {
        get
        {
            if (local == null)
                local = PlayerPrefs.GetString(PrefsKey, string.Empty);

            return local;
        }
        set
        {
            if (value == local)
                return;

            local = value ?? string.Empty;
            PlayerPrefs.SetString(PrefsKey, local);
        }
    }

    /// <summary>Safe to show: no rich text tags or line breaks, not too long. May be empty.</summary>
    public static string Clean(string name)
    {
        if (string.IsNullOrEmpty(name))
            return string.Empty;

        name = name.Replace("<", "").Replace(">", "").Replace("\n", "").Replace("\r", "").Trim();
        return name.Length > MaxLength ? name.Substring(0, MaxLength).Trim() : name;
    }
}
