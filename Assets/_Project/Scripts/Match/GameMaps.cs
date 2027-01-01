using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The playable maps. All use the Skirmish scene: map 0 is what is saved in the scene, the others
/// are built in code on top of it (see MapLayouts), so no editor tool has to be run.
/// </summary>
public static class GameMaps
{
    public const int Skirmish = 0;
    public const int Foundry = 1;
    public const int Harbor = 2;
    public const int Citadel = 3;

    public static readonly string[] Names =
    {
        "SKIRMISH  1v1", "FOUNDRY  3v3", "HARBOR  3v3", "CITADEL  6v6"
    };

    private static readonly int[] Players = { 2, 6, 6, 12 };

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

    public static int PlayersOn(int map) => Players[Mathf.Clamp(map, 0, Players.Length - 1)];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        selected = -1;
    }
}

/// <summary>A box of a map that is built in code. Y is the middle, size is in metres.</summary>
public struct MapBox
{
    public string Name;
    public Vector3 Center;
    public Vector3 Size;
}

/// <summary>Two anchors at the same height; players ride from one to the other.</summary>
public struct MapZipline
{
    public Vector3 A;
    public Vector3 B;
}

/// <summary>Launches whoever steps on it.</summary>
public struct MapPad
{
    public Vector3 Position;
    public Vector3 Forward;
}

/// <summary>A door that can be closed with its switches.</summary>
public struct MapDoor
{
    public Vector3 Center;
    public Vector3 Size;
    public Vector3[] Switches;
}

/// <summary>Everything that makes up one code-built map.</summary>
public sealed class MapLayout
{
    public const float RideHeight = 6.8f;

    public string RootName;
    public Vector2 HalfSize;
    public float SpawnX;
    public float SpawnWallX;
    public float ExitWidth = 6f;
    public float[] ExitZ;
    public float[] SpawnZ;
    public float CaptureZoneZ;
    public float ZoneStartRadius;
    public float ZoneEndRadius;
    public float ZoneStartDelaySeconds;
    public float ZoneShrinkSeconds;

    public readonly List<MapBox> Boxes = new List<MapBox>();
    public readonly List<MapBox> Breakables = new List<MapBox>();
    public readonly List<MapDoor> Doors = new List<MapDoor>();
    public readonly List<MapZipline> Ziplines = new List<MapZipline>();
    public readonly List<MapPad> Pads = new List<MapPad>();
    public Vector3[] Sockets;
    public Vector3[] SocketAxes; // direction a tripwire spans

    /// <summary>One box, mirrored into all four quarters (only once across a zero axis).</summary>
    public void Quad(string name, float x, float z, float sizeX, float height, float sizeZ)
    {
        Mirror(Boxes, name, x, z, sizeX, height, sizeZ);
    }

    public void Breakable(float x, float z, float sizeX, float height, float sizeZ)
    {
        Mirror(Breakables, "Prop Breakable", x, z, sizeX, height, sizeZ);
    }

    private static void Mirror(List<MapBox> list, string name, float x, float z, float sizeX, float height, float sizeZ)
    {
        for (int sx = 1; sx >= (x == 0f ? 1 : -1); sx -= 2)
        {
            for (int sz = 1; sz >= (z == 0f ? 1 : -1); sz -= 2)
            {
                list.Add(new MapBox
                {
                    Name = name,
                    Center = new Vector3(x * sx, height * 0.5f, z * sz),
                    Size = new Vector3(sizeX, height, sizeZ)
                });
            }
        }
    }

    public void Door(float x, float z, float sizeX, float sizeZ, float switchX1, float switchZ1, float switchX2, float switchZ2)
    {
        Doors.Add(new MapDoor
        {
            Center = new Vector3(x, 2f, z),
            Size = new Vector3(sizeX, 4f, sizeZ),
            Switches = new[] { new Vector3(switchX1, 0f, switchZ1), new Vector3(switchX2, 0f, switchZ2) }
        });
    }

    public void Zip(float x1, float z1, float x2, float z2)
    {
        Ziplines.Add(new MapZipline { A = new Vector3(x1, RideHeight, z1), B = new Vector3(x2, RideHeight, z2) });
    }

    public void Pad(float x, float z, float directionX, float directionZ)
    {
        Pads.Add(new MapPad
        {
            Position = new Vector3(x, 0f, z),
            Forward = new Vector3(directionX, 0f, directionZ).normalized
        });
    }

    public void SetSockets(params Vector3[] positions)
    {
        Sockets = positions;
        SocketAxes = new Vector3[positions.Length];

        // Middle of the map: across to the sides. Outer lanes: across the lane.
        for (int i = 0; i < positions.Length; i++)
            SocketAxes[i] = Mathf.Abs(positions[i].x) < 1f ? Vector3.right : Vector3.forward;
    }
}

/// <summary>Builds a layout into the game scene. Every machine does this on its own.</summary>
public static class MapBuilder
{
    private const float SpawnHeight = 1.05f;

    public static GameObject Build(Scene scene, MapLayout layout)
    {
        Dictionary<string, Material> materials = new Dictionary<string, Material>();
        Transform oldMap = null;

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == layout.RootName)
                return root;

            if (root.name == "Skirmish Map")
                oldMap = root.transform;
            else if (root.name == "Team Spawns")
                root.SetActive(false);
            else if (root.name == "Overview Camera")
            {
                float height = layout.HalfSize.x * 1.3f;
                root.transform.SetPositionAndRotation(new Vector3(0f, height, -height * 0.75f), Quaternion.Euler(55f, 0f, 0f));
            }
        }

        // Take over the materials of the small map: they are guaranteed to exist in a build.
        if (oldMap != null)
        {
            foreach (Renderer renderer in oldMap.GetComponentsInChildren<Renderer>(true))
                materials[renderer.name] = renderer.sharedMaterial;

            oldMap.gameObject.SetActive(false);
        }

        GameObject map = new GameObject(layout.RootName);
        SceneManager.MoveGameObjectToScene(map, scene);

        materials.TryGetValue("Floor", out Material floor);
        materials.TryGetValue("Wall North", out Material wall);
        materials.TryGetValue("Center Block", out Material cover);
        materials.TryGetValue("Spawn Pad ALPHA", out Material alpha);
        materials.TryGetValue("Spawn Pad BRAVO", out Material bravo);

        float halfX = layout.HalfSize.x;
        float halfZ = layout.HalfSize.y;
        Box(map.transform, "Floor", new Vector3(0f, -0.5f, 0f), new Vector3(halfX * 2f, 1f, halfZ * 2f), floor);
        Box(map.transform, "Wall North", new Vector3(0f, 3.5f, halfZ + 0.5f), new Vector3(halfX * 2f + 2f, 7f, 1f), wall);
        Box(map.transform, "Wall South", new Vector3(0f, 3.5f, -halfZ - 0.5f), new Vector3(halfX * 2f + 2f, 7f, 1f), wall);
        Box(map.transform, "Wall West", new Vector3(-halfX - 0.5f, 3.5f, 0f), new Vector3(1f, 7f, halfZ * 2f + 2f), wall);
        Box(map.transform, "Wall East", new Vector3(halfX + 0.5f, 3.5f, 0f), new Vector3(1f, 7f, halfZ * 2f + 2f), wall);

        float padDepth = (halfX - layout.SpawnWallX) * 0.7f;
        float padWidth = Mathf.Abs(layout.SpawnZ[0]) * 2f + 8f;
        Box(map.transform, "Spawn Pad ALPHA", new Vector3(-layout.SpawnX, 0.025f, 0f), new Vector3(padDepth, 0.05f, padWidth), alpha);
        Box(map.transform, "Spawn Pad BRAVO", new Vector3(layout.SpawnX, 0.025f, 0f), new Vector3(padDepth, 0.05f, padWidth), bravo);

        foreach (MapBox box in layout.Boxes)
            Box(map.transform, box.Name, box.Center, box.Size, box.Name.Contains("Wall") ? wall : cover);

        foreach (float z in layout.SpawnZ)
        {
            Spawn(map.transform, "Spawn ALPHA", 0, -layout.SpawnX, z, 90f);
            Spawn(map.transform, "Spawn BRAVO", 1, layout.SpawnX, z, -90f);
        }

        // Bullets and movement must see the new colliders right away.
        Physics.SyncTransforms();
        return map;
    }

    private static void Spawn(Transform map, string name, int team, float x, float z, float yaw)
    {
        GameObject spawn = new GameObject(name);
        spawn.transform.SetParent(map, false);
        spawn.transform.SetPositionAndRotation(new Vector3(x, SpawnHeight, z), Quaternion.Euler(0f, yaw, 0f));
        spawn.AddComponent<TeamSpawnPoint>().Configure(team);
    }

    public static GameObject Box(Transform map, string name, Vector3 center, Vector3 size, Material material)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        box.transform.SetParent(map, false);
        box.transform.localPosition = center;
        box.transform.localScale = size;

        if (material != null)
            box.GetComponent<Renderer>().sharedMaterial = material;

        return box;
    }
}
