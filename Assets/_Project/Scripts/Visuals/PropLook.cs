using System;
using UnityEngine;

/// <summary>
/// Looks of the map objectives: build socket gadgets, doors, breakable walls, switches, ziplines
/// and jump pads. Only decoration: no part has a collider, so movement, shots and rules are
/// exactly as without it. "paint" creates an unlit material of a colour; every part gets its own.
/// </summary>
public static class PropLook
{
    private static readonly Color Dark = new Color(0.1f, 0.11f, 0.13f);
    private static readonly Color Metal = new Color(0.32f, 0.34f, 0.4f);
    private static readonly Color Red = new Color(1f, 0.22f, 0.24f);
    private static readonly Color Cyan = new Color(0.25f, 0.9f, 1f);
    private static readonly Color Green = new Color(0.3f, 1f, 0.5f);
    private static readonly Color Amber = new Color(1f, 0.72f, 0.12f);
    private static readonly Color Purple = new Color(0.72f, 0.3f, 1f);

    private static Material litBase;

    // ------------------------------------------------------------------ gadgets

    public static void Gadget(Transform root, GadgetType gadget, Color team, Vector3 axis, float wireLength,
        Func<Color, Material> paint)
    {
        Base(root, team, paint);

        switch (gadget)
        {
            case GadgetType.None:
            {
                // Empty socket: a slowly turning crystal.
                Transform crystal = Group(root, new Vector3(0f, 0.75f, 0f));
                Box(crystal, Vector3.zero, Vector3.one * 0.3f, Glow(team, paint), new Vector3(45f, 0f, 45f));
                Animate(crystal, 60f, 0.09f);
                Cylinder(root, new Vector3(0f, 0.32f, 0f), 0.05f, 0.4f, Glow(team, paint));
                break;
            }

            case GadgetType.Turret:
            {
                for (int i = 0; i < 3; i++)
                {
                    Vector3 out3 = Quaternion.Euler(0f, i * 120f + 60f, 0f) * Vector3.forward;
                    Box(root, out3 * 0.3f + Vector3.up * 0.34f, new Vector3(0.09f, 0.62f, 0.09f), Solid(Metal),
                        Quaternion.LookRotation(out3).eulerAngles + new Vector3(-34f, 0f, 0f));
                }

                Cylinder(root, new Vector3(0f, 0.72f, 0f), 0.22f, 0.36f, Solid(Dark));
                Transform head = Group(root, new Vector3(0f, 1.1f, 0f));
                Box(head, Vector3.zero, new Vector3(0.46f, 0.34f, 0.56f), Solid(Dark));
                foreach (float side in new[] { -1f, 1f })
                {
                    Box(head, new Vector3(side * 0.29f, 0.02f, -0.02f), new Vector3(0.12f, 0.4f, 0.48f), Solid(team));
                    Box(head, new Vector3(side * 0.11f, -0.03f, 0.5f), new Vector3(0.09f, 0.09f, 0.5f), Solid(Metal));
                    Box(head, new Vector3(side * 0.11f, -0.03f, 0.77f), new Vector3(0.12f, 0.12f, 0.07f), Solid(Dark));
                }

                Box(head, new Vector3(0f, 0.08f, 0.29f), new Vector3(0.2f, 0.06f, 0.03f), Glow(Red, paint));
                Box(head, new Vector3(0f, 0.22f, -0.12f), new Vector3(0.2f, 0.1f, 0.24f), Solid(Metal));
                Animate(head, 35f, 0f);
                break;
            }

            case GadgetType.Tripwire:
            {
                Vector3 half = axis * (wireLength * 0.5f);
                foreach (Vector3 end in new[] { -half, half })
                {
                    Box(root, end + Vector3.up * 0.06f, new Vector3(0.36f, 0.12f, 0.36f), Solid(Dark));
                    Box(root, end + Vector3.up * 0.34f, new Vector3(0.18f, 0.48f, 0.18f), Solid(Metal));
                    Box(root, end + Vector3.up * 0.62f, new Vector3(0.26f, 0.12f, 0.26f), Solid(team));
                    Sphere(root, end + Vector3.up * 0.4f, 0.14f, Glow(Red, paint));
                }

                Vector3 wire = axis * wireLength + Vector3.one * 0.025f;
                Box(root, Vector3.up * 0.4f, wire, Glow(team, paint));
                break;
            }

            case GadgetType.Camera:
            {
                Cylinder(root, new Vector3(0f, 1.05f, 0f), 0.12f, 1.95f, Solid(Metal));
                Cylinder(root, new Vector3(0f, 0.25f, 0f), 0.3f, 0.3f, Solid(Dark));
                Transform head = Group(root, new Vector3(0f, 2.22f, 0f));
                Box(head, Vector3.zero, new Vector3(0.34f, 0.28f, 0.52f), Solid(Dark));
                Box(head, new Vector3(0f, 0.17f, 0.04f), new Vector3(0.4f, 0.07f, 0.62f), Solid(team));
                Sphere(head, new Vector3(0f, -0.01f, 0.27f), 0.2f, Solid(Metal));
                Sphere(head, new Vector3(0f, -0.01f, 0.35f), 0.1f, Glow(Cyan, paint));
                Sphere(head, new Vector3(0.13f, 0.08f, 0.27f), 0.05f, Glow(Red, paint));
                PropMotion sweep = Animate(head, 0f, 0f);
                sweep.Sweep = 170f;
                break;
            }

            case GadgetType.AmmoBox:
            {
                Color olive = new Color(0.22f, 0.3f, 0.16f);
                Box(root, new Vector3(0f, 0.36f, 0f), new Vector3(0.95f, 0.46f, 0.6f), Solid(olive));
                Box(root, new Vector3(0f, 0.63f, 0f), new Vector3(1f, 0.09f, 0.65f), Solid(Dark));
                foreach (float side in new[] { -1f, 1f })
                {
                    Box(root, new Vector3(side * 0.32f, 0.4f, 0f), new Vector3(0.08f, 0.58f, 0.66f), Solid(Metal));
                    Box(root, new Vector3(side * 0.14f, 0.73f, 0f), new Vector3(0.04f, 0.14f, 0.05f), Solid(Metal));
                }

                Box(root, new Vector3(0f, 0.8f, 0f), new Vector3(0.32f, 0.04f, 0.06f), Solid(Metal));
                foreach (float front in new[] { -1f, 1f })
                    Box(root, new Vector3(0f, 0.38f, front * 0.305f), new Vector3(0.34f, 0.18f, 0.02f), Glow(team, paint));
                for (int i = 0; i < 3; i++)
                {
                    Transform bullet = Group(root, new Vector3(-0.16f + i * 0.16f, 1.05f, 0f));
                    Cylinder(bullet, Vector3.zero, 0.07f, 0.2f, Glow(Amber, paint));
                    Sphere(bullet, new Vector3(0f, 0.11f, 0f), 0.07f, Glow(Amber, paint));
                    Animate(bullet, 0f, 0.05f).Phase = i * 0.8f;
                }

                break;
            }

            case GadgetType.MedStation:
            {
                Color white = new Color(0.9f, 0.92f, 0.95f);
                Box(root, new Vector3(0f, 0.43f, 0f), new Vector3(0.8f, 0.6f, 0.5f), Solid(white));
                foreach (float x in new[] { -0.4f, 0.4f })
                    Box(root, new Vector3(x, 0.43f, 0f), new Vector3(0.08f, 0.66f, 0.56f), Solid(Metal));
                Box(root, new Vector3(0f, 0.76f, 0f), new Vector3(0.88f, 0.07f, 0.58f), Solid(team));
                foreach (float front in new[] { -1f, 1f })
                {
                    Box(root, new Vector3(0f, 0.43f, front * 0.26f), new Vector3(0.3f, 0.09f, 0.02f), Glow(Green, paint));
                    Box(root, new Vector3(0f, 0.43f, front * 0.26f), new Vector3(0.09f, 0.3f, 0.02f), Glow(Green, paint));
                }

                Transform cross = Group(root, new Vector3(0f, 1.28f, 0f));
                Box(cross, Vector3.zero, new Vector3(0.48f, 0.15f, 0.12f), Glow(Green, paint));
                Box(cross, Vector3.zero, new Vector3(0.15f, 0.48f, 0.12f), Glow(Green, paint));
                Animate(cross, 80f, 0.07f);
                break;
            }

            case GadgetType.Jammer:
            {
                Cylinder(root, new Vector3(0f, 0.35f, 0f), 0.34f, 0.45f, Solid(Dark));
                Cylinder(root, new Vector3(0f, 0.95f, 0f), 0.11f, 0.9f, Solid(Metal));
                Transform core = Group(root, new Vector3(0f, 1.62f, 0f));
                Sphere(core, Vector3.zero, 0.32f, Glow(Purple, paint));
                Animate(core, 0f, 0f).Beat = 0.18f;

                // Two broken rings turning against each other.
                for (int ring = 0; ring < 2; ring++)
                {
                    Transform orbit = Group(root, new Vector3(0f, 1.5f + ring * 0.24f, 0f));
                    for (int i = 0; i < 6; i++)
                    {
                        Vector3 spot = Quaternion.Euler(0f, i * 60f, 0f) * Vector3.forward * (0.44f - ring * 0.08f);
                        Box(orbit, spot, new Vector3(0.2f, 0.05f, 0.05f), ring == 0 ? Solid(team) : Glow(Purple, paint),
                            new Vector3(0f, i * 60f, 0f));
                    }

                    Animate(orbit, ring == 0 ? 90f : -140f, 0f);
                }

                break;
            }

            case GadgetType.CashMachine:
            {
                Box(root, new Vector3(0f, 0.72f, 0f), new Vector3(0.76f, 1.22f, 0.46f), Solid(Dark));
                Box(root, new Vector3(0f, 1.42f, 0f), new Vector3(0.86f, 0.16f, 0.64f), Solid(team));

                // A screen and a keypad on both sides.
                foreach (float front in new[] { -1f, 1f })
                {
                    Box(root, new Vector3(0f, 1.08f, front * 0.235f), new Vector3(0.58f, 0.38f, 0.03f), Solid(Metal));
                    Box(root, new Vector3(0f, 1.08f, front * 0.255f), new Vector3(0.48f, 0.29f, 0.02f), Glow(Green, paint));
                    Box(root, new Vector3(0f, 0.74f, front * 0.265f), new Vector3(0.5f, 0.06f, 0.14f), Solid(Metal));
                    for (int x = -1; x <= 1; x++)
                        for (int y = 0; y < 2; y++)
                            Box(root, new Vector3(x * 0.1f, 0.6f - y * 0.1f, front * 0.24f), new Vector3(0.065f, 0.065f, 0.03f), Solid(Metal));
                    Box(root, new Vector3(0f, 0.33f, front * 0.235f), new Vector3(0.36f, 0.05f, 0.03f), Glow(Amber, paint));
                }

                Transform coin = Group(root, new Vector3(0f, 1.86f, 0f));
                Transform disc = Cylinder(coin, Vector3.zero, 0.34f, 0.05f, Glow(Amber, paint));
                disc.localRotation = Quaternion.Euler(90f, 0f, 0f);
                Box(coin, Vector3.zero, new Vector3(0.05f, 0.18f, 0.09f), Solid(Dark));
                Animate(coin, 120f, 0.06f);
                break;
            }

            case GadgetType.JumpPad:
            {
                Cylinder(root, new Vector3(0f, 0.15f, 0f), 1.5f, 0.08f, Solid(Dark));
                Cylinder(root, new Vector3(0f, 0.18f, 0f), 1.15f, 0.05f, Glow(team, paint));
                Cylinder(root, new Vector3(0f, 0.2f, 0f), 0.85f, 0.05f, Solid(Dark));
                for (int i = 0; i < 3; i++)
                {
                    // Arrows that keep rising.
                    Transform arrow = Group(root, new Vector3(0f, 0.35f, 0f));
                    foreach (float side in new[] { -1f, 1f })
                        Box(arrow, new Vector3(side * 0.13f, 0f, 0f), new Vector3(0.34f, 0.07f, 0.07f),
                            Glow(team, paint), new Vector3(0f, 0f, side * -38f));
                    PropMotion rise = Animate(arrow, 45f, 0f);
                    rise.Travel = Vector3.up * 0.9f;
                    rise.Phase = i / 3f;
                }

                break;
            }
        }
    }

    /// <summary>The plate every gadget stands on, with a glowing rim in the team colour.</summary>
    private static void Base(Transform root, Color team, Func<Color, Material> paint)
    {
        Cylinder(root, new Vector3(0f, 0.025f, 0f), 1.66f, 0.05f, Solid(Dark));
        Cylinder(root, new Vector3(0f, 0.06f, 0f), 1.42f, 0.04f, Glow(team, paint));
        Cylinder(root, new Vector3(0f, 0.085f, 0f), 1.26f, 0.05f, Solid(Dark));
        for (int i = 0; i < 4; i++)
        {
            Vector3 spot = Quaternion.Euler(0f, i * 90f + 45f, 0f) * Vector3.forward * 0.74f;
            Box(root, spot + Vector3.up * 0.09f, new Vector3(0.2f, 0.09f, 0.28f), Solid(Metal),
                new Vector3(0f, i * 90f + 45f, 0f));
        }
    }

    // ------------------------------------------------------------------ doors and walls

    /// <summary>A shutter of dark slats with a glowing bar. The door object itself keeps the collider.</summary>
    public static void Door(GameObject door, Func<Color, Material> paint)
    {
        Vector3 size = door.transform.localScale;
        bool thinX = size.x < size.z;
        door.GetComponent<Renderer>().sharedMaterial = Solid(Dark);

        const int slats = 6;
        float height = size.y / slats;
        for (int i = 0; i < slats; i++)
            Face(door, thinX, 0f, -size.y * 0.5f + (i + 0.5f) * height, 1f, height * 0.72f, 0.05f, Solid(Metal));

        Face(door, thinX, 0f, 0f, 1f, 0.16f, 0.09f, Glow(Purple, paint));
        Face(door, thinX, 0f, -size.y * 0.5f + 0.15f, 1f, 0.3f, 0.08f, Solid(Dark));
        for (int i = -3; i <= 3; i++)
            Face(door, thinX, i * 0.13f, -size.y * 0.5f + 0.15f, 0.06f, 0.24f, 0.11f, Glow(Amber, paint));
        foreach (float side in new[] { -0.48f, 0.48f })
            Face(door, thinX, side, 0f, 0.045f, size.y, 0.12f, Solid(Dark));
    }

    /// <summary>Boarded-up wall: planks, steel straps and warning marks show that it can be shot open.</summary>
    public static void Breakable(GameObject wall, Func<Color, Material> paint)
    {
        Vector3 size = wall.transform.localScale;
        bool thinX = size.x < size.z;
        wall.GetComponent<Renderer>().sharedMaterial = Solid(new Color(0.16f, 0.09f, 0.05f));

        int planks = Mathf.Max(3, Mathf.RoundToInt(size.y / 0.45f));
        float height = size.y / planks;
        for (int i = 0; i < planks; i++)
        {
            float shade = 0.9f + 0.18f * Mathf.Repeat(i * 0.618f, 1f);
            Color wood = new Color(0.52f * shade, 0.32f * shade, 0.16f * shade);
            float shift = (i % 2 == 0 ? 1f : -1f) * 0.012f;
            Face(wall, thinX, shift, -size.y * 0.5f + (i + 0.5f) * height, 0.97f, height * 0.86f, 0.05f, Solid(wood));
        }

        foreach (float side in new[] { -0.34f, 0.34f })
        {
            Face(wall, thinX, side, 0f, 0.07f, size.y * 1.01f, 0.1f, Solid(Metal));
            for (int i = 0; i < 3; i++)
                Face(wall, thinX, side, (i - 1) * size.y * 0.34f, 0.03f, 0.09f, 0.13f, Solid(Dark));
        }

        for (int i = -1; i <= 1; i++)
            Face(wall, thinX, i * 0.08f, 0f, 0.035f, 0.34f, 0.12f, Glow(Amber, paint));
    }

    /// <summary>
    /// A part on both faces of a scaled box. along and length are fractions of the width, y and
    /// height are metres, proud is how far it stands out.
    /// </summary>
    private static void Face(GameObject box, bool thinX, float along, float y, float length, float height,
        float proud, Material material)
    {
        Vector3 size = box.transform.localScale;
        float depth = (thinX ? size.x : size.z) + proud * 2f;
        Vector3 position = thinX ? new Vector3(0f, y / size.y, along) : new Vector3(along, y / size.y, 0f);
        Vector3 scale = thinX
            ? new Vector3(depth / size.x, height / size.y, length)
            : new Vector3(length, height / size.y, depth / size.z);
        Box(box.transform, position, scale, material);
    }

    // ------------------------------------------------------------------ switches, ziplines, pads

    /// <summary>The console under a door switch lamp. The lamp itself is made by the caller.</summary>
    public static void Switch(Transform map, Vector3 spot, Func<Color, Material> paint)
    {
        Box(map, spot + Vector3.up * 0.04f, new Vector3(0.7f, 0.08f, 0.7f), Solid(Dark));
        Box(map, spot + Vector3.up * 0.5f, new Vector3(0.24f, 0.9f, 0.24f), Solid(Metal));
        Box(map, spot + Vector3.up * 0.98f, new Vector3(0.52f, 0.2f, 0.52f), Solid(Dark));
        Box(map, spot + Vector3.up * 1.085f, new Vector3(0.54f, 0.025f, 0.54f), Glow(Purple, paint));
        Box(map, spot + Vector3.up * 1.1f, new Vector3(0.44f, 0.03f, 0.44f), Solid(Dark));
    }

    public static void Zipline(Transform map, Vector3 a, Vector3 b, Func<Color, Material> paint)
    {
        Vector3 lift = Vector3.up * 1.2f;
        Vector3 along = b - a;
        Vector3 angles = Quaternion.LookRotation(along).eulerAngles;

        Box(map, (a + b) * 0.5f + lift, new Vector3(0.055f, 0.055f, along.magnitude), Glow(Cyan, paint), angles);

        // Lights running along the rope.
        int lights = Mathf.Max(2, Mathf.RoundToInt(along.magnitude / 4f));
        for (int i = 0; i < lights; i++)
        {
            Transform carrier = Group(map, a + lift);
            Box(carrier, Vector3.zero, new Vector3(0.12f, 0.12f, 0.4f), Glow(Color.white, paint), angles);
            PropMotion run = Animate(carrier, 0f, 0f);
            run.Travel = along;
            run.Speed = 3f / Mathf.Max(1f, along.magnitude);
            run.Phase = i / (float)lights;
        }

        foreach (Vector3 end in new[] { a, b })
        {
            float top = end.y + 1.2f;
            Vector3 foot = new Vector3(end.x, 0f, end.z);
            Cylinder(map, foot + Vector3.up * 0.1f, 0.6f, 0.2f, Solid(Dark));
            Cylinder(map, foot + Vector3.up * (top * 0.5f), 0.16f, top, Solid(Metal));
            Cylinder(map, foot + Vector3.up * (top * 0.35f), 0.23f, 0.12f, Solid(Dark));
            Box(map, foot + Vector3.up * top, new Vector3(0.34f, 0.3f, 0.42f), Solid(Dark), angles);
            Sphere(map, foot + Vector3.up * (top + 0.28f), 0.18f, Glow(Cyan, paint));

            // A ring of lights where you grab the rope.
            for (int i = 0; i < 10; i++)
            {
                Vector3 spot = Quaternion.Euler(0f, i * 36f, 0f) * Vector3.forward * 0.72f;
                Box(map, foot + spot + Vector3.up * 0.04f, new Vector3(0.28f, 0.05f, 0.09f), Glow(Cyan, paint),
                    new Vector3(0f, i * 36f, 0f));
            }
        }
    }

    public static void Pad(Transform map, Vector3 position, Vector3 forward, Func<Color, Material> paint)
    {
        Quaternion facing = Quaternion.LookRotation(forward);
        Vector3 angles = facing.eulerAngles;

        Cylinder(map, position + Vector3.up * 0.035f, 2.15f, 0.07f, Solid(Dark));
        Cylinder(map, position + Vector3.up * 0.075f, 1.9f, 0.03f, Glow(Green, paint));
        Cylinder(map, position + Vector3.up * 0.095f, 1.7f, 0.03f, Solid(Dark));
        foreach (float side in new[] { -1f, 1f })
            Box(map, position + facing * new Vector3(side * 0.95f, 0.12f, 0f), new Vector3(0.14f, 0.12f, 1f),
                Solid(Metal), angles);

        // Three chevrons that slide towards where the pad throws you.
        for (int i = 0; i < 3; i++)
        {
            Transform chevron = Group(map, position + Vector3.up * 0.13f - forward * 0.55f);
            chevron.localRotation = facing;
            foreach (float side in new[] { -1f, 1f })
                Box(chevron, new Vector3(side * 0.22f, 0f, 0f), new Vector3(0.56f, 0.035f, 0.15f),
                    Glow(Green, paint), new Vector3(0f, side * 35f, 0f));
            PropMotion slide = Animate(chevron, 0f, 0f);
            slide.Travel = forward * 1.15f;
            slide.Speed = 0.8f;
            slide.Phase = i / 3f;
        }
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>A light: unlit and brighter than white, so the bloom picks it up.</summary>
    private static Material Glow(Color color, Func<Color, Material> paint)
    {
        Color bright = color * 1.7f;
        bright.a = 1f;
        return paint(bright);
    }

    /// <summary>
    /// A surface the scene lights shade. Copied from the material of a primitive, so its shader
    /// is there in builds for sure.
    /// </summary>
    private static Material Solid(Color color)
    {
        if (litBase == null)
        {
            GameObject probe = GameObject.CreatePrimitive(PrimitiveType.Cube);
            litBase = new Material(probe.GetComponent<Renderer>().sharedMaterial);
            probe.SetActive(false);
            UnityEngine.Object.Destroy(probe);
        }

        return new Material(litBase) { color = color };
    }

    private static Transform Group(Transform parent, Vector3 position)
    {
        // "Prop " keeps the map skin away from everything made here.
        Transform group = new GameObject("Prop Part").transform;
        group.SetParent(parent, false);
        group.localPosition = position;
        return group;
    }

    private static Transform Part(Transform parent, PrimitiveType type, Vector3 position, Vector3 scale, Material material)
    {
        GameObject part = GameObject.CreatePrimitive(type);
        part.name = "Prop Part";
        Collider partCollider = part.GetComponent<Collider>();
        partCollider.enabled = false;
        UnityEngine.Object.Destroy(partCollider);

        part.transform.SetParent(parent, false);
        part.transform.localPosition = position;
        part.transform.localScale = scale;
        part.GetComponent<Renderer>().sharedMaterial = material;
        return part.transform;
    }

    private static Transform Box(Transform parent, Vector3 position, Vector3 size, Material material)
        => Part(parent, PrimitiveType.Cube, position, size, material);

    private static Transform Box(Transform parent, Vector3 position, Vector3 size, Material material, Vector3 angles)
    {
        Transform part = Box(parent, position, size, material);
        part.localRotation = Quaternion.Euler(angles);
        return part;
    }

    /// <summary>A cylinder by its real diameter and height (the primitive is 2 units tall).</summary>
    private static Transform Cylinder(Transform parent, Vector3 position, float diameter, float height, Material material)
        => Part(parent, PrimitiveType.Cylinder, position, new Vector3(diameter, height * 0.5f, diameter), material);

    private static Transform Sphere(Transform parent, Vector3 position, float diameter, Material material)
        => Part(parent, PrimitiveType.Sphere, position, Vector3.one * diameter, material);

    private static PropMotion Animate(Transform target, float spin, float bob)
    {
        PropMotion motion = target.gameObject.AddComponent<PropMotion>();
        motion.Spin = spin;
        motion.Bob = bob;
        return motion;
    }
}
