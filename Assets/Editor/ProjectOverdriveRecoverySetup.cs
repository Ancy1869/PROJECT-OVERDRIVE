#if UNITY_EDITOR
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Unity.Netcode;
using Unity.Netcode.Components;
using Unity.Netcode.Transports.UTP;

/// <summary>
/// Recreates the PROJECT OVERDRIVE test player prefab and scene setup.
/// Run via Tools > PROJECT OVERDRIVE > Rebuild Test Setup.
/// </summary>
public static class ProjectOverdriveRecoverySetup
{
    private const string PlayerPrefabPath = "Assets/_Project/Prefabs/Players/Player.prefab";
    private const string ScenePath = "Assets/Scenes/Test Arena.unity";

    [MenuItem("Tools/PROJECT OVERDRIVE/Rebuild Test Setup")]
    public static void RebuildTestSetup()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        GameObject playerPrefab = CreatePlayerPrefab();
        if (playerPrefab == null)
            return;

        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || scene.path != ScenePath)
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            scene = SceneManager.GetActiveScene();
        }

        CreateOrUpdateGround();
        ConfigureNetworkManager(playerPrefab);
        ConfigureNetworkUI();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);

        EditorBuildSettingsScene[] buildScenes = EditorBuildSettings.scenes;
        if (!buildScenes.Any(s => s.path == ScenePath))
        {
            EditorBuildSettings.scenes = buildScenes
                .Concat(new[] { new EditorBuildSettingsScene(ScenePath, true) })
                .ToArray();
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        EditorUtility.DisplayDialog(
            "PROJECT OVERDRIVE",
            "Test setup rebuilt. NetworkManager now has an explicitly assigned UnityTransport.",
            "OK");
    }

    private static GameObject CreatePlayerPrefab()
    {
        GameObject player = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        player.name = "Player";

        CapsuleCollider oldCollider = player.GetComponent<CapsuleCollider>();
        Object.DestroyImmediate(oldCollider);

        CharacterController characterController = player.AddComponent<CharacterController>();
        characterController.height = 2f;
        characterController.radius = 0.5f;
        characterController.center = Vector3.zero;
        characterController.stepOffset = 0.3f;
        characterController.slopeLimit = 45f;

        player.AddComponent<NetworkObject>();
        // Movement is owner-authoritative: the owning client moves its player immediately.
        NetworkTransform networkTransform = player.AddComponent<NetworkTransform>();
        networkTransform.AuthorityMode = NetworkTransform.AuthorityModes.Owner;
        player.AddComponent<NetworkFirstPersonController>();
        player.AddComponent<NetworkPlayerHealth>();
        player.AddComponent<NetworkHitscanWeapon>();
        player.AddComponent<PlayerAbilities>();

        PrefabUtility.SaveAsPrefabAsset(player, PlayerPrefabPath);
        Object.DestroyImmediate(player);

        AssetDatabase.SaveAssets();
        return AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
    }

    private static void CreateOrUpdateGround()
    {
        GameObject ground = GameObject.Find("Ground");
        if (ground == null)
            ground = GameObject.CreatePrimitive(PrimitiveType.Plane);

        ground.name = "Ground";
        ground.transform.position = new Vector3(0f, -1f, 0f);
        ground.transform.rotation = Quaternion.identity;
        ground.transform.localScale = new Vector3(5f, 1f, 5f);

        if (ground.GetComponent<Collider>() == null)
            ground.AddComponent<MeshCollider>();
    }

    private static void ConfigureNetworkManager(GameObject playerPrefab)
    {
        NetworkManager manager = Object.FindFirstObjectByType<NetworkManager>();
        if (manager == null)
        {
            GameObject managerObject = new GameObject("Network Manager");
            manager = managerObject.AddComponent<NetworkManager>();
        }

        // Always ensure the transport exists and is the transport selected by NGO.
        UnityTransport transport = manager.GetComponent<UnityTransport>();
        if (transport == null)
            transport = manager.gameObject.AddComponent<UnityTransport>();

        manager.NetworkConfig.NetworkTransport = transport;
        manager.NetworkConfig.PlayerPrefab = playerPrefab;

        EditorUtility.SetDirty(transport);
        EditorUtility.SetDirty(manager);
    }

    private static void ConfigureNetworkUI()
    {
        GameObject uiObject = GameObject.Find("NetworkUI");
        if (uiObject == null)
            uiObject = new GameObject("NetworkUI");

        if (uiObject.GetComponent<NetworkSessionUI>() == null)
            uiObject.AddComponent<NetworkSessionUI>();
    }
}
#endif
