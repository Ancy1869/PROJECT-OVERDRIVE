using UnityEngine;

/// <summary>
/// The code-built maps. Coordinates are metres; x runs from team ALPHA (-) to BRAVO (+). Quad()
/// takes one quarter and mirrors it, so both teams always get the same map.
/// </summary>
public static class MapLayouts
{
    public static MapLayout Get(int map)
    {
        switch (map)
        {
            case GameMaps.Foundry: return Foundry();
            case GameMaps.Harbor: return Harbor();
            case GameMaps.Citadel: return Citadel();
            default: return null; // the small map is the scene itself
        }
    }

    // ------------------------------------------------------------ 3v3, classic

    private static MapLayout Foundry()
    {
        MapLayout m = new MapLayout
        {
            RootName = "Foundry Map",
            HalfSize = new Vector2(48f, 33f),
            SpawnX = 42f,
            SpawnWallX = 36f,
            ExitZ = new[] { -22f, 0f, 22f },
            SpawnZ = new[] { -6f, 0f, 6f },
            CaptureZoneZ = 23f,
            ZoneStartRadius = 60f,
            ZoneEndRadius = 8f,
            ZoneStartDelaySeconds = 40f,
            ZoneShrinkSeconds = 120f
        };

        m.Quad("Spawn Wall", 36f, 11f, 1f, 4f, 16f);
        m.Quad("Spawn Wall", 36f, 29f, 1f, 4f, 8f);
        m.Quad("Center Block", 0f, 0f, 6f, 3.5f, 6f);
        m.Quad("Exit Cover", 29f, 0f, 2f, 2.5f, 5f);

        m.Quad("Lane Wall", 10f, 11f, 12f, 5f, 1.5f);
        m.Quad("Lane Wall", 25f, 11f, 8f, 5f, 1.5f);
        m.Quad("Mid Wall", 15.5f, 8.5f, 1f, 4f, 5f);
        m.Quad("Mid Wall", 10.5f, 4.5f, 1f, 3.5f, 3f);
        m.Quad("Low Cover", 20f, 3f, 3f, 1.2f, 2f);
        m.Quad("Side Wall", 21f, 14.5f, 1f, 4f, 6f);
        m.Quad("Side Wall", 10f, 29.5f, 1f, 4f, 7f);
        m.Quad("Side Wall", 26f, 16.5f, 1f, 4f, 9.5f);
        m.Quad("Back Wall", 30f, 23f, 4f, 4f, 1f);

        m.Quad("Crate", 13f, 18f, 3f, 1.2f, 3f);
        m.Quad("Pillar", 6f, 29f, 2f, 4f, 2f);
        m.Quad("Container", 18f, 28f, 5f, 3f, 3f);
        m.Quad("Platform", 32f, 29f, 4f, 1f, 4f);
        m.Quad("Corner Cover", 31f, 16f, 1.5f, 4f, 4f);

        m.Breakable(18.5f, 11f, 5f, 4f, 0.8f);
        m.Pad(33f, 6f, -1f, 0f);
        m.Pad(-33f, 6f, 1f, 0f);
        m.Pad(33f, -6f, -1f, 0f);
        m.Pad(-33f, -6f, 1f, 0f);

        m.SetSockets(
            new Vector3(0f, 0f, -8f), new Vector3(0f, 0f, 8f),
            new Vector3(-15.5f, 0f, -23f), new Vector3(15.5f, 0f, -23f),
            new Vector3(-15.5f, 0f, 23f), new Vector3(15.5f, 0f, 23f));
        return m;
    }

    // ------------------------------------------- 3v3, main map with all features

    private static MapLayout Harbor()
    {
        MapLayout m = new MapLayout
        {
            RootName = "Harbor Map",
            HalfSize = new Vector2(50f, 35f),
            SpawnX = 44f,
            SpawnWallX = 38f,
            ExitZ = new[] { -24f, 0f, 24f },
            SpawnZ = new[] { -6f, 0f, 6f },
            CaptureZoneZ = 25f,
            ZoneStartRadius = 63f,
            ZoneEndRadius = 8f,
            ZoneStartDelaySeconds = 40f,
            ZoneShrinkSeconds = 120f
        };

        m.Quad("Spawn Wall", 38f, 12f, 1f, 4f, 18f);
        m.Quad("Spawn Wall", 38f, 31f, 1f, 4f, 8f);

        // The warehouse in the middle: four doors, cover inside.
        m.Quad("Warehouse Wall", 8.5f, 12f, 11f, 5f, 1f);
        m.Quad("Warehouse Wall", 14f, 8f, 1f, 5f, 8f);
        m.Quad("Pillar", 0f, 0f, 3f, 4f, 3f);
        m.Quad("Crate", 7f, 5.5f, 3f, 1.4f, 2f);

        m.Quad("Lane Wall", 26f, 15f, 12f, 4f, 1f);
        m.Quad("Mid Wall", 24f, 5f, 1f, 3.5f, 6f);
        m.Quad("Exit Cover", 32f, 0f, 2f, 2.5f, 5f);
        m.Quad("Crate", 19.5f, 8f, 3f, 1.2f, 3f);
        m.Quad("Side Wall", 16f, 31.5f, 1f, 4f, 7f);
        m.Quad("Side Wall", 28f, 19f, 1f, 4f, 7f);
        m.Quad("Container", 22f, 30f, 6f, 3f, 3f);
        m.Quad("Cover", 33f, 31f, 3f, 2f, 3f);
        m.Quad("Low Cover", 7f, 19f, 3f, 1.2f, 2f);

        m.Breakable(10f, 25f, 1f, 4f, 8f);
        m.Breakable(20f, 19f, 1f, 4f, 7f);

        m.Door(0f, 12f, 6f, 0.6f, 4.5f, 10.3f, -4.5f, 13.7f);
        m.Door(0f, -12f, 6f, 0.6f, -4.5f, -10.3f, 4.5f, -13.7f);
        m.Door(14f, 0f, 0.6f, 8f, 12.3f, 5.5f, 15.7f, -5.5f);
        m.Door(-14f, 0f, 0.6f, 8f, -12.3f, -5.5f, -15.7f, 5.5f);

        m.Zip(34f, 27f, 6f, 29f);
        m.Zip(-34f, 27f, -6f, 29f);
        m.Zip(34f, -27f, 6f, -29f);
        m.Zip(-34f, -27f, -6f, -29f);
        m.Zip(0f, -20f, 0f, 20f); // over the warehouse

        m.Pad(20f, 0f, -1f, 0f);
        m.Pad(-20f, 0f, 1f, 0f);

        m.SetSockets(
            new Vector3(0f, 0f, -6f), new Vector3(0f, 0f, 6f),
            new Vector3(-22f, 0f, -24f), new Vector3(22f, 0f, -24f),
            new Vector3(-22f, 0f, 24f), new Vector3(22f, 0f, 24f));
        return m;
    }

    // --------------------------------------------------------------- 6v6, XXL

    private static MapLayout Citadel()
    {
        MapLayout m = new MapLayout
        {
            RootName = "Citadel Map",
            HalfSize = new Vector2(80f, 55f),
            SpawnX = 72f,
            SpawnWallX = 64f,
            ExitZ = new[] { -42f, -20f, 0f, 20f, 42f },
            SpawnZ = new[] { -15f, -9f, -3f, 3f, 9f, 15f },
            CaptureZoneZ = 40f,
            ZoneStartRadius = 100f,
            ZoneEndRadius = 11f,
            ZoneStartDelaySeconds = 60f,
            ZoneShrinkSeconds = 180f
        };

        m.Quad("Spawn Wall", 64f, 10f, 1f, 4f, 14f);
        m.Quad("Spawn Wall", 64f, 31f, 1f, 4f, 16f);
        m.Quad("Spawn Wall", 64f, 50f, 1f, 4f, 10f);

        // The citadel: walls with a gate on every side, towers on the corners.
        m.Quad("Citadel Wall", 10.5f, 16f, 15f, 5f, 1.5f);
        m.Quad("Citadel Wall", 18f, 9.5f, 1.5f, 5f, 13f);
        m.Quad("Tower Wall", 18f, 16f, 4f, 7f, 4f);
        m.Quad("Center Block", 0f, 0f, 8f, 3f, 8f);
        m.Quad("Crate", 10f, 8f, 3f, 1.4f, 3f);

        m.Quad("Lane Wall", 16f, 30f, 20f, 5f, 1.5f);
        m.Quad("Lane Wall", 44f, 30f, 16f, 5f, 1.5f);
        m.Quad("Mid Wall", 32f, 14f, 1f, 4f, 16f);
        m.Quad("Mid Wall", 46f, 9f, 1f, 4f, 9f);
        m.Quad("Mid Wall", 40f, 22f, 8f, 4f, 1f);
        m.Quad("Side Wall", 46f, 37f, 1f, 4f, 12f);
        m.Quad("Side Wall", 20f, 48.5f, 1f, 4f, 13f);
        m.Quad("Side Wall", 34f, 34f, 1f, 4f, 8f);
        m.Quad("Back Wall", 55f, 27f, 6f, 4f, 1f);

        m.Quad("Low Cover", 25f, 5f, 4f, 1.2f, 2f);
        m.Quad("Exit Cover", 56f, 0f, 2f, 2.5f, 6f);
        m.Quad("Container", 30f, 47f, 7f, 3f, 3f);
        m.Quad("Container", 55f, 13f, 3f, 3f, 7f);
        m.Quad("Crate", 26f, 23f, 3f, 1.4f, 3f);
        m.Quad("Pillar", 8f, 48f, 2.5f, 4f, 2.5f);
        m.Quad("Platform", 56f, 48f, 5f, 1f, 5f);
        m.Quad("Cover", 39f, 45f, 3f, 2f, 3f);

        m.Breakable(31f, 30f, 10f, 4f, 0.8f);
        m.Breakable(32f, 3f, 0.8f, 4f, 6f);

        m.Door(0f, 16f, 6f, 0.8f, 4.5f, 14f, -4.5f, 18f);
        m.Door(0f, -16f, 6f, 0.8f, -4.5f, -14f, 4.5f, -18f);
        m.Door(18f, 0f, 0.8f, 6f, 16f, 4.5f, 20f, -4.5f);
        m.Door(-18f, 0f, 0.8f, 6f, -16f, -4.5f, -20f, 4.5f);

        m.Zip(60f, 44f, 14f, 43f);
        m.Zip(-60f, 44f, -14f, 43f);
        m.Zip(60f, -44f, 14f, -43f);
        m.Zip(-60f, -44f, -14f, -43f);
        m.Zip(0f, -26f, 0f, 26f); // over the citadel

        m.Pad(24f, 0f, -1f, 0f);
        m.Pad(-24f, 0f, 1f, 0f);
        m.Pad(10f, 25f, 0f, 1f);
        m.Pad(-10f, 25f, 0f, 1f);
        m.Pad(10f, -25f, 0f, -1f);
        m.Pad(-10f, -25f, 0f, -1f);

        m.SetSockets(
            new Vector3(0f, 0f, -10f), new Vector3(0f, 0f, 10f),
            new Vector3(-26f, 0f, -40f), new Vector3(26f, 0f, -40f),
            new Vector3(-26f, 0f, 40f), new Vector3(26f, 0f, 40f),
            new Vector3(-40f, 0f, 0f), new Vector3(40f, 0f, 0f));
        return m;
    }
}
