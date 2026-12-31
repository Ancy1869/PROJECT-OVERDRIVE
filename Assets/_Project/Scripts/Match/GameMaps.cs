using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The playable maps. Both use the Skirmish scene: map 0 is what is saved in the scene, map 1 is
/// built in code on top of it, so no editor tool has to be run and no extra scene is needed.
/// </summary>
public static class GameMaps
{
    public const int Skirmish = 0;
    public const int Foundry = 1;

    public static readonly string[] Names = { "SKIRMISH (small)", "FOUNDRY (large)" };

    private const string PrefsKey = "overdrive.map";
    private static int selected = -1;

    /// <summary>Picked in the lobby. The host's choice is the map that gets played.</summary>
    public static int Selected
    {
        get
        {
            if (selected < 0)
                selected = Mathf.Clamp(PlayerPrefs.GetInt(PrefsKey, Skirmish), 0, Names.Length - 1);

            return selected;
        }
        set
        {
            selected = Mathf.Clamp(value, 0, Names.Length - 1);
            PlayerPrefs.SetInt(PrefsKey, selected);
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        selected = -1;
    }
}

/// <summary>
/// The large test map: 80 x 56 m, three lanes, mirrored so both sides are equal. Team ALPHA
/// spawns west (-x), BRAVO east (+x), each spawn has three exits.
/// </summary>
public static class FoundryMap
{
    public const string RootName = "Foundry Map";

    public const float SpawnWallX = 28f;
    public const float ExitWidth = 6f;
    public static readonly float[] ExitZ = { -18f, 0f, 18f };

    public const float CaptureZoneZ = 19f;

    public const float ZoneStartRadius = 50f; // covers the corners
    public const float ZoneEndRadius = 7f;
    public const float ZoneStartDelaySeconds = 30f;
    public const float ZoneShrinkSeconds = 100f;

    private const float SpawnHeight = 1.05f;

    /// <summary>Swaps the small map of the scene for this one. Safe to call more than once.</summary>
    public static void Build(Scene scene)
    {
        Dictionary<string, Material> materials = new Dictionary<string, Material>();
        Transform oldMap = null;

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == RootName)
                return;

            if (root.name == "Skirmish Map")
                oldMap = root.transform;
            else if (root.name == "Team Spawns")
                root.SetActive(false);
            else if (root.name == "Overview Camera")
                root.transform.SetPositionAndRotation(new Vector3(0f, 52f, -40f), Quaternion.Euler(55f, 0f, 0f));
        }

        // Take over the materials of the small map: they are guaranteed to exist in a build.
        if (oldMap != null)
        {
            foreach (Renderer renderer in oldMap.GetComponentsInChildren<Renderer>(true))
                materials[renderer.name] = renderer.sharedMaterial;

            oldMap.gameObject.SetActive(false);
        }

        GameObject map = new GameObject(RootName);
        SceneManager.MoveGameObjectToScene(map, scene);

        materials.TryGetValue("Floor", out Material floor);
        materials.TryGetValue("Wall North", out Material wall);
        materials.TryGetValue("Center Block", out Material cover);
        materials.TryGetValue("Spawn Pad ALPHA", out Material alpha);
        materials.TryGetValue("Spawn Pad BRAVO", out Material bravo);

        BuildGeometry(map.transform, floor, wall, cover, alpha, bravo);
        BuildSpawns(map.transform);

        // Bullets and movement must see the new colliders right away.
        Physics.SyncTransforms();
    }

    private static void BuildGeometry(Transform map, Material floor, Material wall, Material cover, Material alpha, Material bravo)
    {
        Box(map, "Floor", 0f, -0.5f, 0f, 80f, 1f, 56f, floor);
        Box(map, "Spawn Pad ALPHA", -35f, 0.025f, 0f, 8f, 0.05f, 24f, alpha);
        Box(map, "Spawn Pad BRAVO", 35f, 0.025f, 0f, 8f, 0.05f, 24f, bravo);

        Box(map, "Wall North", 0f, 3.5f, 28.5f, 82f, 7f, 1f, wall);
        Box(map, "Wall South", 0f, 3.5f, -28.5f, 82f, 7f, 1f, wall);
        Box(map, "Wall West", -40.5f, 3.5f, 0f, 1f, 7f, 58f, wall);
        Box(map, "Wall East", 40.5f, 3.5f, 0f, 1f, 7f, 58f, wall);

        // Center: full cover in the middle of the mid lane.
        Box(map, "Center Block", 0f, 1.5f, 0f, 5f, 3f, 5f, cover);

        foreach (float sx in new[] { -1f, 1f })
        {
            // Spawn front with three exits (see ExitZ).
            Box(map, "Spawn Wall", sx * SpawnWallX, 2f, -24.5f, 1f, 4f, 7f, wall);
            Box(map, "Spawn Wall", sx * SpawnWallX, 2f, -9f, 1f, 4f, 12f, wall);
            Box(map, "Spawn Wall", sx * SpawnWallX, 2f, 9f, 1f, 4f, 12f, wall);
            Box(map, "Spawn Wall", sx * SpawnWallX, 2f, 24.5f, 1f, 4f, 7f, wall);

            // Cover in front of the middle exit.
            Box(map, "Exit Cover", sx * 21f, 1.25f, 0f, 2f, 2.5f, 4f, cover);

            foreach (float sz in new[] { -1f, 1f })
            {
                // Lane dividers, open in the middle and at both ends.
                Box(map, "Lane Wall", sx * 10f, 2f, sz * 10f, 12f, 4f, 1f, wall);

                // Mid lane.
                Box(map, "Low Cover", sx * 9f, 0.6f, sz * 4f, 2f, 1.2f, 3f, cover);

                // Side lanes.
                Box(map, "Crate", sx * 10f, 0.6f, sz * 18f, 3f, 1.2f, 3f, cover);
                Box(map, "Pillar", sx * 5f, 2f, sz * 24f, 2f, 4f, 2f, cover);
                Box(map, "Container", sx * 19f, 1.5f, sz * 21f, 3f, 3f, 6f, cover);
                Box(map, "Platform", sx * 17f, 0.5f, sz * 14.5f, 4f, 1f, 3f, cover);
                Box(map, "Corner Cover", sx * 23f, 2f, sz * 12f, 1.5f, 4f, 4f, cover);
            }
        }
    }

    private static void BuildSpawns(Transform map)
    {
        foreach (float z in new[] { -6f, -2f, 2f, 6f })
        {
            Spawn(map, "Spawn ALPHA", 0, -35f, z, 90f);
            Spawn(map, "Spawn BRAVO", 1, 35f, z, -90f);
        }
    }

    private static void Spawn(Transform map, string name, int team, float x, float z, float yaw)
    {
        GameObject spawn = new GameObject(name);
        spawn.transform.SetParent(map, false);
        spawn.transform.SetPositionAndRotation(new Vector3(x, SpawnHeight, z), Quaternion.Euler(0f, yaw, 0f));
        spawn.AddComponent<TeamSpawnPoint>().Configure(team);
    }

    private static void Box(Transform map, string name, float x, float y, float z, float sizeX, float sizeY, float sizeZ, Material material)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        box.transform.SetParent(map, false);
        box.transform.localPosition = new Vector3(x, y, z);
        box.transform.localScale = new Vector3(sizeX, sizeY, sizeZ);

        if (material != null)
            box.GetComponent<Renderer>().sharedMaterial = material;
    }
}
