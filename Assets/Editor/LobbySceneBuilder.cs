#if UNITY_EDITOR
using System.Linq;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Builds the "Lobby" scene: the entry point of the game. It only contains a camera and the
/// NetworkManager; the menu itself is drawn by MatchmakingFlow (created automatically).
/// The scene is put first in the Build Settings.
/// Run via Tools > PROJECT OVERDRIVE > Build Lobby Scene.
/// </summary>
public static class LobbySceneBuilder
{
    private const string PlayerPrefabPath = "Assets/_Project/Prefabs/Players/Player.prefab";
    private const string ScenePath = "Assets/Scenes/Lobby.unity";
    private const string GameScenePath = "Assets/Scenes/Skirmish.unity";

    [MenuItem("Tools/PROJECT OVERDRIVE/Build Lobby Scene")]
    public static void Build()
    {
        GameObject playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        if (playerPrefab == null)
        {
            EditorUtility.DisplayDialog(
                "PROJECT OVERDRIVE",
                "Player.prefab was not found.\nRun Tools > PROJECT OVERDRIVE > Rebuild Test Setup first, then try again.",
                "OK");
            return;
        }

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // Plain dark background for the menu.
        Camera camera = Camera.main;
        if (camera != null)
        {
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.04f, 0.05f, 0.08f, 1f);
        }

        GameObject managerObject = new GameObject("Network Manager");
        NetworkManager manager = managerObject.AddComponent<NetworkManager>();
        Unity.Netcode.Transports.UTP.UnityTransport transport =
            managerObject.AddComponent<Unity.Netcode.Transports.UTP.UnityTransport>();
        manager.NetworkConfig.NetworkTransport = transport;
        manager.NetworkConfig.PlayerPrefab = playerPrefab;

        // Players are spawned by the MatchManager in the game scene, not in the lobby
        // (MatchmakingFlow sets the approval callback at runtime).
        manager.NetworkConfig.ConnectionApproval = true;

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);

        // Lobby first, then the other scenes that were already in the Build Settings.
        EditorBuildSettingsScene[] existing = EditorBuildSettings.scenes
            .Where(s => s.path != ScenePath)
            .ToArray();

        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) }
            .Concat(existing)
            .ToArray();

        bool gameSceneListed = EditorBuildSettings.scenes.Any(s => s.path == GameScenePath);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        string hint = gameSceneListed
            ? string.Empty
            : "\n\nWARNING: " + GameScenePath + " is not in the Build Settings yet. Run Tools > PROJECT OVERDRIVE > Build Skirmish Test Map.";

        EditorUtility.DisplayDialog(
            "PROJECT OVERDRIVE",
            "Lobby scene created: " + ScenePath +
            "\nIt is now the first scene in the Build Settings." +
            "\n\nBefore the first test: link the project to a Unity project (Project Settings > Services) " +
            "and make sure Lobby and Relay are enabled in the Unity dashboard." + hint,
            "OK");
    }
}
#endif
