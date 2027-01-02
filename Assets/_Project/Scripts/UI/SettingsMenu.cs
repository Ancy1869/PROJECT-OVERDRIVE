using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>Personal settings, remembered on this PC (PlayerPrefs).</summary>
public static class GameSettings
{
    public const float DefaultSensitivity = 1f;
    public const float DefaultVolume = 1f;
    public const float DefaultFieldOfView = 90f;

    /// <summary>Multiplier on the mouse sensitivity of the player prefab.</summary>
    public static float Sensitivity { get; set; } = DefaultSensitivity;
    public static float Volume { get; set; } = DefaultVolume;
    public static float FieldOfView { get; set; } = DefaultFieldOfView;

    public static void Load()
    {
        Sensitivity = PlayerPrefs.GetFloat("overdrive.sensitivity", DefaultSensitivity);
        Volume = PlayerPrefs.GetFloat("overdrive.volume", DefaultVolume);
        FieldOfView = PlayerPrefs.GetFloat("overdrive.fov", DefaultFieldOfView);
        AudioListener.volume = Volume;
    }

    public static void Save()
    {
        PlayerPrefs.SetFloat("overdrive.sensitivity", Sensitivity);
        PlayerPrefs.SetFloat("overdrive.volume", Volume);
        PlayerPrefs.SetFloat("overdrive.fov", FieldOfView);
        PlayerPrefs.Save();
    }
}

public enum GameMenu
{
    None,
    Buy,
    Build,
    Console,
    Training
}

/// <summary>
/// Which in-game menu is open. Every menu is used with the mouse: while one is open the cursor is
/// free, so walking, shooting and abilities are off. ESC closes it.
/// </summary>
public static class GameMenus
{
    public static GameMenu Current { get; private set; }

    public static bool AnyOpen => Current != GameMenu.None || SettingsMenu.IsOpen || MatchEndScreen.IsVisible;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Current = GameMenu.None;
    }

    public static void Open(GameMenu menu)
    {
        Current = menu;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    public static void Close()
    {
        Current = GameMenu.None;
    }
}

/// <summary>
/// The ESC menu (also reachable from the lobby). Created automatically, no scene setup needed.
/// While it is open the mouse is free, so shooting and abilities are off.
/// </summary>
public sealed class SettingsMenu : MonoBehaviour
{
    public static bool IsOpen { get; private set; }

    private GUIStyle titleStyle;
    private GUIStyle labelStyle;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        IsOpen = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (Application.isBatchMode)
            return;

        GameSettings.Load();

        GameObject holder = new GameObject("SettingsMenu");
        DontDestroyOnLoad(holder);
        holder.AddComponent<SettingsMenu>();
    }

    public static void Open()
    {
        IsOpen = true;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private static void Close()
    {
        IsOpen = false;
        GameSettings.Save();
    }

    private void OnEnable()
    {
        SceneManager.sceneLoaded += HandleSceneLoaded;
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= HandleSceneLoaded;
    }

    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        GameMenus.Close();

        if (IsOpen)
            Close();
    }

    private void Update()
    {
        if (Keyboard.current == null || !Keyboard.current.escapeKey.wasPressedThisFrame)
            return;

        if (IsOpen)
            Close();
        else if (GameMenus.Current != GameMenu.None)
            GameMenus.Close();
        else
            Open();
    }

    private void OnGUI()
    {
        if (!IsOpen)
            return;

        if (titleStyle == null)
        {
            titleStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 24,
                fontStyle = FontStyle.Bold
            };
            labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 16 };
        }

        GUI.depth = -1000;

        Rect panel = new Rect((Screen.width - 460f) * 0.5f, (Screen.height - 280f) * 0.5f, 460f, 280f);
        GUI.Box(panel, GUIContent.none);
        GUI.Box(panel, GUIContent.none); // drawn twice: the default box alone is hard to read
        GUI.Label(new Rect(panel.x, panel.y + 12f, panel.width, 32f), "SETTINGS", titleStyle);

        GameSettings.Sensitivity = Slider(panel, 70f, "Mouse sensitivity  " + GameSettings.Sensitivity.ToString("0.00"),
            GameSettings.Sensitivity, 0.1f, 3f);

        GameSettings.Volume = Slider(panel, 120f, "Volume  " + Mathf.RoundToInt(GameSettings.Volume * 100f) + " %",
            GameSettings.Volume, 0f, 1f);
        AudioListener.volume = GameSettings.Volume;

        GameSettings.FieldOfView = Mathf.Round(Slider(panel, 170f, "Field of view  " + GameSettings.FieldOfView.ToString("0"),
            GameSettings.FieldOfView, 60f, 100f));

        if (GUI.Button(new Rect(panel.x + 30f, panel.y + 224f, 180f, 36f), "DEFAULTS"))
        {
            GameSettings.Sensitivity = GameSettings.DefaultSensitivity;
            GameSettings.Volume = GameSettings.DefaultVolume;
            GameSettings.FieldOfView = GameSettings.DefaultFieldOfView;
        }

        if (GUI.Button(new Rect(panel.x + 250f, panel.y + 224f, 180f, 36f), "CLOSE  [ESC]"))
            Close();
    }

    private float Slider(Rect panel, float offsetY, string label, float value, float min, float max)
    {
        GUI.Label(new Rect(panel.x + 30f, panel.y + offsetY, 220f, 26f), label, labelStyle);
        return GUI.HorizontalSlider(new Rect(panel.x + 260f, panel.y + offsetY + 7f, 170f, 20f), value, min, max);
    }
}
