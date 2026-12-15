#if UNITY_EDITOR
using System.Linq;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Builds the "Skirmish" test map scene: a symmetric arena (two team spawn rooms,
/// a central block and cover), team spawn points, NetworkManager, session UI and
/// the MatchManager.
/// Run via Tools > PROJECT OVERDRIVE > Build Skirmish Test Map.
/// The Player prefab must exist first (Tools > PROJECT OVERDRIVE > Rebuild Test Setup).
/// </summary>
public static class SkirmishMapBuilder
{
    private const string PlayerPrefabPath = "Assets/_Project/Prefabs/Players/Player.prefab";
    private const string ScenePath = "Assets/Scenes/Skirmish.unity";
    private const string MaterialFolder = "Assets/_Project/Materials/Skirmish";

    // Floor top is y = 0. Player capsule (height 2) is centered, so spawn at y ~ 1.05.
    private const float SpawnHeight = 1.05f;

    [MenuItem("Tools/PROJECT OVERDRIVE/Build Skirmish Test Map")]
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

        EnsureFolder(MaterialFolder);
        Material floorMat = GetMaterial("Floor", new Color(0.22f, 0.23f, 0.26f));
        Material wallMat = GetMaterial("Wall", new Color(0.55f, 0.57f, 0.62f));
        Material coverMat = GetMaterial("Cover", new Color(0.38f, 0.40f, 0.45f));
        Material alphaMat = GetMaterial("SpawnAlpha", new Color(0.1f, 0.5f, 0.7f));
        Material bravoMat = GetMaterial("SpawnBravo", new Color(0.75f, 0.4f, 0.08f));

        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.55f, 0.57f, 0.62f);

        GameObject map = new GameObject("Skirmish Map");

        BuildArena(map.transform, floorMat, wallMat, coverMat, alphaMat, bravoMat);
        BuildSpawnPoints(new GameObject("Team Spawns").transform);
        SetupOverviewCamera();

        ConfigureNetworking(playerPrefab);

        // Capture zones: only buffs, they do not win rounds.
        CreateCaptureZone("Capture Zone Speed", new Vector3(0f, 0.05f, -6.5f), ZoneBuff.Speed);
        CreateCaptureZone("Capture Zone Damage", new Vector3(0f, 0.05f, 6.5f), ZoneBuff.Damage);

        GameObject loadoutObject = new GameObject("LoadoutManager");
        loadoutObject.AddComponent<NetworkObject>();
        loadoutObject.AddComponent<LoadoutManager>();

        GameObject matchObject = new GameObject("MatchManager");
        matchObject.AddComponent<NetworkObject>();
        matchObject.AddComponent<MatchManager>();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);

        EditorBuildSettingsScene[] buildScenes = EditorBuildSettings.scenes;
        if (!buildScenes.Any(s => s.path == ScenePath))
        {
            EditorBuildSettings.scenes = buildScenes
                .Concat(new[] { new EditorBuildSettingsScene(ScenePath, true) })
                .ToArray();
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        // The NetworkObjects only get their hash / in-scene flag once the scene is saved AND listed
        // in the Build Settings, so reopen it now and save it again (see NetworkSceneFixer).
        NetworkSceneFixer.ReopenRefreshAndSave(ScenePath);

        EditorUtility.DisplayDialog(
            "PROJECT OVERDRIVE",
            "Skirmish test map created: " + ScenePath +
            "\n\nPlay it, start a Host, then join with a second client. " +
            "The match starts as soon as there is one player per team.",
            "OK");
    }

    // ------------------------------------------------------------------- layout

    private static void BuildArena(
        Transform parent,
        Material floorMat,
        Material wallMat,
        Material coverMat,
        Material alphaMat,
        Material bravoMat)
    {
        // Small test arena: 40 x 24 m. Team ALPHA spawns west (-x), team BRAVO east (+x).
        Box("Floor", parent, new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 24f), floorMat);

        // Colored spawn pads
        Box("Spawn Pad ALPHA", parent, new Vector3(-16f, 0.025f, 0f), new Vector3(6f, 0.05f, 16f), alphaMat);
        Box("Spawn Pad BRAVO", parent, new Vector3(16f, 0.025f, 0f), new Vector3(6f, 0.05f, 16f), bravoMat);

        // Outer walls
        Box("Wall North", parent, new Vector3(0f, 3f, 12.5f), new Vector3(42f, 6f, 1f), wallMat);
        Box("Wall South", parent, new Vector3(0f, 3f, -12.5f), new Vector3(42f, 6f, 1f), wallMat);
        Box("Wall West", parent, new Vector3(-20.5f, 3f, 0f), new Vector3(1f, 6f, 26f), wallMat);
        Box("Wall East", parent, new Vector3(20.5f, 3f, 0f), new Vector3(1f, 6f, 26f), wallMat);

        // Spawn room fronts: two wall segments each with a 6 m opening in the middle.
        foreach (float side in new[] { -1f, 1f })
        {
            float x = side * 10f;
            Box("Spawn Wall N " + side, parent, new Vector3(x, 2f, 7.5f), new Vector3(1f, 4f, 9f), wallMat);
            Box("Spawn Wall S " + side, parent, new Vector3(x, 2f, -7.5f), new Vector3(1f, 4f, 9f), wallMat);
        }

        // Central block (full cover)
        Box("Center Block", parent, new Vector3(0f, 1.5f, 0f), new Vector3(4f, 3f, 4f), coverMat);

        // Low cover (can be jumped over), pillars and platforms - mirrored for fairness
        foreach (float sx in new[] { -1f, 1f })
        {
            foreach (float sz in new[] { -1f, 1f })
            {
                Box("Low Cover", parent, new Vector3(sx * 5f, 0.6f, sz * 5f), new Vector3(2f, 1.2f, 4f), coverMat);
                Box("Pillar", parent, new Vector3(sx * 7f, 2f, sz * 9f), new Vector3(1.5f, 4f, 1.5f), coverMat);
                Box("Platform", parent, new Vector3(sx * 3f, 0.5f, sz * 9f), new Vector3(5f, 1f, 3f), coverMat);
            }
        }
    }

    private static void BuildSpawnPoints(Transform parent)
    {
        float[] zPositions = { -6f, -2f, 2f, 6f };

        foreach (float z in zPositions)
        {
            CreateSpawn(parent, "Spawn ALPHA", 0, new Vector3(-16f, SpawnHeight, z), 90f);
            CreateSpawn(parent, "Spawn BRAVO", 1, new Vector3(16f, SpawnHeight, z), -90f);
        }
    }

    private static void CreateSpawn(Transform parent, string name, int team, Vector3 position, float yaw)
    {
        GameObject spawn = new GameObject(name);
        spawn.transform.SetParent(parent, false);
        spawn.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
        spawn.AddComponent<TeamSpawnPoint>().Configure(team);
    }

    private static void CreateCaptureZone(string name, Vector3 position, ZoneBuff buff)
    {
        GameObject zoneObject = new GameObject(name);
        zoneObject.transform.position = position;
        zoneObject.AddComponent<NetworkObject>();
        zoneObject.AddComponent<CaptureZone>().Configure(buff, 2.2f);
    }

    private static void SetupOverviewCamera()
    {
        // Seen by players while they are dead (their own camera is destroyed then).
        Camera overview = Camera.main;
        if (overview == null)
            return;

        overview.name = "Overview Camera";
        overview.transform.SetPositionAndRotation(
            new Vector3(0f, 20f, -17f),
            Quaternion.Euler(55f, 0f, 0f));
    }

    private static void ConfigureNetworking(GameObject playerPrefab)
    {
        GameObject managerObject = new GameObject("Network Manager");
        NetworkManager manager = managerObject.AddComponent<NetworkManager>();
        Unity.Netcode.Transports.UTP.UnityTransport transport =
            managerObject.AddComponent<Unity.Netcode.Transports.UTP.UnityTransport>();
        manager.NetworkConfig.NetworkTransport = transport;
        manager.NetworkConfig.PlayerPrefab = playerPrefab;

        new GameObject("NetworkUI").AddComponent<NetworkSessionUI>();

        // Inactive on purpose: the game is entered from the Lobby scene, whose persistent
        // NetworkManager is the real one. A second active NetworkManager in this scene
        // stops the scene objects (MatchManager etc.) from being spawned.
        // Enable both objects only to test this scene directly without the lobby.
        managerObject.SetActive(false);
        GameObject.Find("NetworkUI").SetActive(false);
    }

    // ------------------------------------------------------------------ helpers

    private static GameObject Box(string name, Transform parent, Vector3 position, Vector3 scale, Material material)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        box.transform.SetParent(parent, false);
        box.transform.position = position;
        box.transform.localScale = scale;
        box.GetComponent<Renderer>().sharedMaterial = material;
        return box;
    }

    private static Material GetMaterial(string name, Color color)
    {
        string path = $"{MaterialFolder}/{name}.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null)
            return material;

        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            shader = Shader.Find("Standard");

        material = new Material(shader);
        material.color = color;
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    private static void EnsureFolder(string folderPath)
    {
        string[] parts = folderPath.Split('/');
        string current = parts[0];

        for (int i = 1; i < parts.Length; i++)
        {
            string next = current + "/" + parts[i];
            if (!AssetDatabase.IsValidFolder(next))
                AssetDatabase.CreateFolder(current, parts[i]);

            current = next;
        }
    }
}
#endif
