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
/// The large test map: 112 x 76 m, three lanes, mirrored so both sides are equal. Team ALPHA
/// spawns west (-x), BRAVO east (+x), each spawn has three exits.
/// </summary>
public static class FoundryMap
{
    public const string RootName = "Foundry Map";

    public const float SpawnWallX = 42f;
    public const float ExitWidth = 6f;
    public static readonly float[] ExitZ = { -26f, 0f, 26f };

    public const float CaptureZoneZ = 27f;

    public const float ZoneStartRadius = 70f; // covers the corners
    public const float ZoneEndRadius = 9f;
    public const float ZoneStartDelaySeconds = 45f;
    public const float ZoneShrinkSeconds = 140f;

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
                root.transform.SetPositionAndRotation(new Vector3(0f, 72f, -55f), Quaternion.Euler(55f, 0f, 0f));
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
        Box(map, "Floor", 0f, -0.5f, 0f, 112f, 1f, 76f, floor);
        Box(map, "Spawn Pad ALPHA", -49f, 0.025f, 0f, 10f, 0.05f, 30f, alpha);
        Box(map, "Spawn Pad BRAVO", 49f, 0.025f, 0f, 10f, 0.05f, 30f, bravo);

        Box(map, "Wall North", 0f, 3.5f, 38.5f, 114f, 7f, 1f, wall);
        Box(map, "Wall South", 0f, 3.5f, -38.5f, 114f, 7f, 1f, wall);
        Box(map, "Wall West", -56.5f, 3.5f, 0f, 1f, 7f, 78f, wall);
        Box(map, "Wall East", 56.5f, 3.5f, 0f, 1f, 7f, 78f, wall);

        // Center: full cover in the middle of the mid lane.
        Box(map, "Center Block", 0f, 1.75f, 0f, 6f, 3.5f, 6f, cover);

        foreach (float sx in new[] { -1f, 1f })
        {
            // Spawn front with three exits (see ExitZ).
            Box(map, "Spawn Wall", sx * SpawnWallX, 2f, -33.5f, 1f, 4f, 9f, wall);
            Box(map, "Spawn Wall", sx * SpawnWallX, 2f, -13f, 1f, 4f, 20f, wall);
            Box(map, "Spawn Wall", sx * SpawnWallX, 2f, 13f, 1f, 4f, 20f, wall);
            Box(map, "Spawn Wall", sx * SpawnWallX, 2f, 33.5f, 1f, 4f, 9f, wall);

            // Cover in front of the middle exit.
            Box(map, "Exit Cover", sx * 34f, 1.25f, 0f, 2f, 2.5f, 5f, cover);

            foreach (float sz in new[] { -1f, 1f })
            {
                // Lane dividers with gaps in the middle, at 18-24 m and in front of the spawns.
                Box(map, "Lane Wall", sx * 11f, 2.5f, sz * 13f, 14f, 5f, 1.5f, wall);
                Box(map, "Lane Wall", sx * 29f, 2.5f, sz * 13f, 10f, 5f, 1.5f, wall);

                // Mid lane: short walls that break the long sight lines.
                Box(map, "Mid Wall", sx * 18f, 2f, sz * 10f, 1f, 4f, 5f, wall);
                Box(map, "Mid Wall", sx * 12f, 1.75f, sz * 5f, 1f, 3.5f, 4f, wall);
                Box(map, "Low Cover", sx * 23f, 0.6f, sz * 3.5f, 3f, 1.2f, 2f, cover);

                // Connector: a wall reaching from the divider into the side lane.
                Box(map, "Side Wall", sx * 24f, 2f, sz * 17f, 1f, 4f, 7f, wall);

                // Side lanes: walls from alternating sides make a zig-zag.
                Box(map, "Side Wall", sx * 12f, 2f, sz * 34f, 1f, 4f, 8f, wall);
                Box(map, "Side Wall", sx * 30f, 2f, sz * 19f, 1f, 4f, 10.5f, wall);
                Box(map, "Back Wall", sx * 35f, 2f, sz * 27f, 5f, 4f, 1f, wall);

                Box(map, "Crate", sx * 15f, 0.6f, sz * 21f, 3f, 1.2f, 3f, cover);
                Box(map, "Pillar", sx * 7f, 2f, sz * 34f, 2f, 4f, 2f, cover);
                Box(map, "Container", sx * 21f, 1.5f, sz * 32f, 6f, 3f, 3f, cover);
                Box(map, "Platform", sx * 37f, 0.5f, sz * 34f, 4f, 1f, 4f, cover);
                Box(map, "Corner Cover", sx * 36f, 2f, sz * 19f, 1.5f, 4f, 4f, cover);
            }
        }
    }

    private static void BuildSpawns(Transform map)
    {
        foreach (float z in new[] { -9f, -3f, 3f, 9f })
        {
            Spawn(map, "Spawn ALPHA", 0, -49f, z, 90f);
            Spawn(map, "Spawn BRAVO", 1, 49f, z, -90f);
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
