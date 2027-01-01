using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// The moving parts of the code-built maps: doors with switches, breakable walls, ziplines and
/// jump pads. Doors and walls are decided by the server; ziplines and pads only move the local
/// player (movement is owner-authoritative).
/// </summary>
public sealed partial class MatchManager
{
    private const float DoorClosedSeconds = 10f;
    private const float DoorCooldownSeconds = 2f;
    private const float SwitchReach = 2.5f;
    private const float WallHealth = 220f;
    private const float ZiplineReach = 2.5f;
    private const float ZiplineSpeed = 16f;

    private readonly NetworkVariable<int> closedDoors = new NetworkVariable<int>();
    private readonly NetworkVariable<int> brokenWalls = new NetworkVariable<int>();

    // built on every machine
    private MapLayout layout;
    public MapLayout Layout => layout;
    private GameObject[] doorObjects = new GameObject[0];
    private GameObject[] breakableObjects = new GameObject[0];
    private Renderer[] switchLamps = new Renderer[0];

    // server only
    private double[] doorOpensAt = new double[0];
    private double[] doorReadyAt = new double[0];
    private float[] wallHealth = new float[0];

    // local player
    private NetworkFirstPersonController riding;
    private Vector3 rideTarget;
    private int rideStage; // 0 = not riding, 1 = up to the rope, 2 = along the rope
    private float nextPadTime;
    private string mapPrompt = string.Empty;

    // ------------------------------------------------------------------ building

    private void BuildMapProps(GameObject map)
    {
        Renderer template = map.transform.Find("Center Block") != null
            ? map.transform.Find("Center Block").GetComponent<Renderer>()
            : map.GetComponentInChildren<Renderer>();
        Material material = template != null ? template.sharedMaterial : null;

        breakableObjects = new GameObject[layout.Breakables.Count];
        wallHealth = new float[layout.Breakables.Count];
        for (int i = 0; i < layout.Breakables.Count; i++)
        {
            MapBox box = layout.Breakables[i];
            breakableObjects[i] = MapBuilder.Box(map.transform, box.Name, box.Center, box.Size, material);
            breakableObjects[i].GetComponent<Renderer>().material.color = new Color(0.85f, 0.55f, 0.25f);
            wallHealth[i] = WallHealth;
        }

        doorObjects = new GameObject[layout.Doors.Count];
        switchLamps = new Renderer[layout.Doors.Count * 2];
        doorOpensAt = new double[layout.Doors.Count];
        doorReadyAt = new double[layout.Doors.Count];
        for (int i = 0; i < layout.Doors.Count; i++)
        {
            MapDoor door = layout.Doors[i];
            doorObjects[i] = MapBuilder.Box(map.transform, "Prop Door", door.Center, door.Size, material);
            doorObjects[i].GetComponent<Renderer>().material.color = new Color(0.75f, 0.2f, 0.65f);
            doorObjects[i].SetActive(false);

            // The line on the floor shows where the door will be.
            Decoration(map, PrimitiveType.Cube, new Vector3(door.Center.x, 0.02f, door.Center.z),
                new Vector3(door.Size.x, 0.02f, door.Size.z), new Color(0.75f, 0.2f, 0.65f));

            for (int s = 0; s < door.Switches.Length && s < 2; s++)
            {
                Decoration(map, PrimitiveType.Cube, door.Switches[s] + Vector3.up * 0.55f,
                    new Vector3(0.25f, 1.1f, 0.25f), new Color(0.2f, 0.2f, 0.24f));
                switchLamps[i * 2 + s] = Decoration(map, PrimitiveType.Sphere, door.Switches[s] + Vector3.up * 1.25f,
                    Vector3.one * 0.35f, new Color(0.2f, 0.95f, 0.4f));
            }
        }

        Color rope = new Color(0.25f, 0.85f, 0.9f);
        foreach (MapZipline zip in layout.Ziplines)
        {
            Vector3 along = zip.B - zip.A;
            GameObject line = Decoration(map, PrimitiveType.Cube, (zip.A + zip.B) * 0.5f + Vector3.up * 1.2f,
                new Vector3(0.08f, 0.08f, along.magnitude), rope).gameObject;
            line.transform.rotation = Quaternion.LookRotation(along);

            foreach (Vector3 end in new[] { zip.A, zip.B })
            {
                Decoration(map, PrimitiveType.Cylinder, new Vector3(end.x, (end.y + 1.2f) * 0.5f, end.z),
                    new Vector3(0.14f, (end.y + 1.2f) * 0.5f, 0.14f), new Color(0.3f, 0.32f, 0.38f));
                Decoration(map, PrimitiveType.Cylinder, new Vector3(end.x, 0.05f, end.z),
                    new Vector3(1.4f, 0.04f, 1.4f), rope);
            }
        }

        foreach (MapPad pad in layout.Pads)
        {
            Color green = new Color(0.35f, 0.95f, 0.5f);
            Decoration(map, PrimitiveType.Cylinder, pad.Position + Vector3.up * 0.06f, new Vector3(2f, 0.05f, 2f), green);
            GameObject arrow = Decoration(map, PrimitiveType.Cube, pad.Position + Vector3.up * 0.14f + pad.Forward * 0.4f,
                new Vector3(0.25f, 0.05f, 0.9f), Color.white).gameObject;
            arrow.transform.rotation = Quaternion.LookRotation(pad.Forward);
        }

        Physics.SyncTransforms();
    }

    /// <summary>A look without a collider.</summary>
    private Renderer Decoration(GameObject map, PrimitiveType type, Vector3 position, Vector3 scale, Color color)
    {
        Part(map, type, position, scale, color);
        Transform part = map.transform.GetChild(map.transform.childCount - 1);
        part.name = "Prop Decoration";
        return part.GetComponent<Renderer>();
    }

    // ------------------------------------------------------------------ server

    private void ServerResetMapProps()
    {
        if (!IsServer)
            return;

        closedDoors.Value = 0;
        brokenWalls.Value = 0;
        for (int i = 0; i < wallHealth.Length; i++)
            wallHealth[i] = WallHealth;
        for (int i = 0; i < doorReadyAt.Length; i++)
            doorReadyAt[i] = 0d;
    }

    private void ServerTickMapProps(double now)
    {
        for (int i = 0; i < doorOpensAt.Length; i++)
        {
            if ((closedDoors.Value & (1 << i)) != 0 && now >= doorOpensAt[i])
                closedDoors.Value &= ~(1 << i);
        }
    }

    /// <summary>Server: a bullet hit the world. True if that was a breakable wall.</summary>
    public bool ServerShootWall(Collider hit, float damage)
    {
        if (!IsServer || hit == null)
            return false;

        for (int i = 0; i < breakableObjects.Length; i++)
        {
            if (breakableObjects[i] == null || hit.gameObject != breakableObjects[i])
                continue;

            if (CombatAllowed)
            {
                wallHealth[i] -= damage;
                if (wallHealth[i] <= 0f)
                    brokenWalls.Value |= 1 << i;
            }

            return true;
        }

        return false;
    }

    [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable, RequireOwnership = false)]
    private void UseSwitchRpc(int door, RpcParams rpcParams = default)
    {
        if (!IsServer || layout == null || door < 0 || door >= layout.Doors.Count)
            return;

        ulong sender = rpcParams.Receive.SenderClientId;
        double now = NetworkManager.ServerTime.Time;
        if (now < doorReadyAt[door]
            || !NetworkManager.ConnectedClients.TryGetValue(sender, out NetworkClient client)
            || client.PlayerObject == null || !client.PlayerObject.IsSpawned)
            return;

        MapDoor data = layout.Doors[door];
        Vector3 user = client.PlayerObject.transform.position;
        bool near = false;
        foreach (Vector3 position in data.Switches)
            near |= FlatDistance(user, position) <= SwitchReach + 0.5f;

        if (!near)
            return;

        int bit = 1 << door;
        if ((closedDoors.Value & bit) == 0)
        {
            // Never close a door on somebody.
            Bounds doorway = new Bounds(data.Center, data.Size + new Vector3(1.2f, 2f, 1.2f));
            foreach (NetworkClient other in NetworkManager.ConnectedClientsList)
            {
                if (other.PlayerObject != null && doorway.Contains(other.PlayerObject.transform.position))
                    return;
            }

            closedDoors.Value |= bit;
            doorOpensAt[door] = now + DoorClosedSeconds;
        }
        else
        {
            closedDoors.Value &= ~bit;
        }

        doorReadyAt[door] = now + DoorCooldownSeconds;
    }

    // ------------------------------------------------------------------ every machine

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        float x = a.x - b.x;
        float z = a.z - b.z;
        return Mathf.Sqrt(x * x + z * z);
    }

    private void UpdateMapProps()
    {
        mapPrompt = string.Empty;
        if (layout == null)
            return;

        for (int i = 0; i < doorObjects.Length; i++)
        {
            bool closed = (closedDoors.Value & (1 << i)) != 0;
            if (doorObjects[i] == null || doorObjects[i].activeSelf == closed)
                continue;

            doorObjects[i].SetActive(closed);
            for (int s = 0; s < 2; s++)
            {
                if (switchLamps[i * 2 + s] != null)
                    switchLamps[i * 2 + s].material.color = closed ? new Color(1f, 0.25f, 0.2f) : new Color(0.2f, 0.95f, 0.4f);
            }
        }

        for (int i = 0; i < breakableObjects.Length; i++)
        {
            bool intact = (brokenWalls.Value & (1 << i)) == 0;
            if (breakableObjects[i] != null && breakableObjects[i].activeSelf != intact)
                breakableObjects[i].SetActive(intact);
        }

        UpdateLocalMapUse();
    }

    private void UpdateLocalMapUse()
    {
        NetworkObject player = NetworkManager.SpawnManager != null
            ? NetworkManager.SpawnManager.GetLocalPlayerObject()
            : null;

        if (player == null || !localPlayerAlive || !player.TryGetComponent(out NetworkFirstPersonController controller))
        {
            rideStage = 0;
            return;
        }

        bool rooted = PlayerAbilities.Local != null && PlayerAbilities.Local.IsRooted;
        bool keys = Keyboard.current != null && !GameMenus.AnyOpen;

        if (rideStage != 0)
        {
            if (controller != riding)
            {
                rideStage = 0;
            }
            else if (rooted || (keys && Keyboard.current.spaceKey.wasPressedThisFrame))
            {
                controller.CancelPull(); // let go
                rideStage = 0;
            }
            else if (!controller.IsPulling)
            {
                if (rideStage == 1)
                {
                    float distance = Vector3.Distance(player.transform.position, rideTarget);
                    controller.PullTo(rideTarget, distance / ZiplineSpeed);
                    rideStage = 2;
                }
                else
                {
                    rideStage = 0;
                }
            }

            return;
        }

        Vector3 position = player.transform.position;

        foreach (MapPad pad in layout.Pads)
        {
            if (Time.time >= nextPadTime && position.y < 1.6f && FlatDistance(position, pad.Position) < 1.2f && !rooted)
            {
                nextPadTime = Time.time + 1f;
                controller.AddImpulse(pad.Forward * 9f, 15f);
            }
        }

        if (!CombatAllowed || rooted || position.y > 3f)
            return;

        foreach (MapZipline zip in layout.Ziplines)
        {
            bool atA = FlatDistance(position, zip.A) < ZiplineReach;
            if (!atA && FlatDistance(position, zip.B) >= ZiplineReach)
                continue;

            mapPrompt = "F: ZIPLINE   (SPACE lets go)";
            if (keys && Keyboard.current.fKey.wasPressedThisFrame)
            {
                riding = controller;
                rideTarget = atA ? zip.B : zip.A;
                rideStage = 1;
                controller.PullTo(atA ? zip.A : zip.B, 0.4f);
            }

            return;
        }

        for (int i = 0; i < layout.Doors.Count; i++)
        {
            foreach (Vector3 lever in layout.Doors[i].Switches)
            {
                if (FlatDistance(position, lever) > SwitchReach)
                    continue;

                mapPrompt = (closedDoors.Value & (1 << i)) != 0 ? "F: OPEN DOOR" : "F: CLOSE DOOR";
                if (keys && Keyboard.current.fKey.wasPressedThisFrame)
                    UseSwitchRpc(i);

                return;
            }
        }
    }

    private void DrawMapPrompt()
    {
        if (mapPrompt.Length > 0)
            GUI.Label(new Rect(0f, Screen.height * 0.62f, Screen.width, 26f), mapPrompt, statusStyle);
    }
}
