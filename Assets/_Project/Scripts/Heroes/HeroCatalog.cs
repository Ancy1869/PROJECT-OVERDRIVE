using UnityEngine;

/// <summary>Which gunshot sound a weapon uses (see WeaponAudio).</summary>
public enum WeaponSound
{
    Rifle = 0,
    Smg = 1,
    Cannon = 2,
    Shotgun = 3,
    Sniper = 4
}

/// <summary>Weapon values of a hero. Used by NetworkHitscanWeapon.</summary>
public readonly struct WeaponStats
{
    public readonly string Name;
    public readonly int Damage;            // per pellet
    public readonly float ShotsPerSecond;
    public readonly float Range;
    public readonly bool Automatic;
    public readonly WeaponSound Sound;
    public readonly int MagazineSize;
    public readonly int ReserveAmmo;       // bullets on top of the full magazine
    public readonly float ReloadSeconds;
    public readonly int Pellets;           // 1 = normal weapon, more = shotgun
    public readonly float SpreadDegrees;   // cone half angle for pellets

    public WeaponStats(
        string name,
        int damage,
        float shotsPerSecond,
        float range,
        bool automatic,
        WeaponSound sound,
        int magazineSize,
        int reserveAmmo,
        float reloadSeconds,
        int pellets = 1,
        float spreadDegrees = 0f)
    {
        Name = name;
        Damage = damage;
        ShotsPerSecond = shotsPerSecond;
        Range = range;
        Automatic = automatic;
        Sound = sound;
        MagazineSize = magazineSize;
        ReserveAmmo = reserveAmmo;
        ReloadSeconds = reloadSeconds;
        Pellets = pellets;
        SpreadDegrees = spreadDegrees;
    }
}

/// <summary>
/// Everything that makes a hero different: stats, weapon and ability kit.
/// Plain C# data for now. When the real heroes arrive this can be turned into a
/// ScriptableObject without touching the systems that read it.
/// </summary>
public sealed class HeroDefinition
{
    public readonly string Name;
    public readonly string Role;
    public readonly int MaxHealth;
    public readonly float SpeedMultiplier;
    public readonly WeaponStats Weapon;
    public readonly AbilityDefinition[] Abilities; // length HeroKit.AbilityCount
    public readonly AbilityDefinition Ultimate;

    public HeroDefinition(
        string name,
        string role,
        int maxHealth,
        float speedMultiplier,
        WeaponStats weapon,
        AbilityDefinition[] abilities,
        AbilityDefinition ultimate)
    {
        Name = name;
        Role = role;
        MaxHealth = maxHealth;
        SpeedMultiplier = speedMultiplier;
        Weapon = weapon;
        Abilities = abilities;
        Ultimate = ultimate;
    }

    /// <summary>Slot 0-2 = abilities, slot 3 = ultimate.</summary>
    public AbilityDefinition GetSlot(int slot)
    {
        return slot == HeroKit.UltimateSlot ? Ultimate : Abilities[slot];
    }
}

/// <summary>
/// All selectable heroes. The three below are PLACEHOLDERS to test the pick system
/// (different health, speed, weapon feel and ability order). Real heroes replace them later.
/// A hero is identified by its index in this list.
/// </summary>
public static class HeroCatalog
{
    public const int DefaultHeroId = 0;

    private static readonly HeroDefinition[] heroes =
    {
        new HeroDefinition(
            "VANGUARD", "ALL-ROUNDER",
            100, 1.0f,
            new WeaponStats("RIFLE", 25, 4f, 100f, false, WeaponSound.Rifle, 12, 36, 1.8f),
            new AbilityDefinition[] { new DashAbility(), new HealAbility(), new AdrenalineAbility() },
            new OverdriveUltimate()),

        new HeroDefinition(
            "STRIKER", "FAST / FRAGILE",
            80, 1.1f,
            new WeaponStats("SMG", 14, 8f, 70f, true, WeaponSound.Smg, 30, 90, 2.2f),
            new AbilityDefinition[] { new AdrenalineAbility(), new DashAbility(), new HealAbility() },
            new OverdriveUltimate()),

        new HeroDefinition(
            "BULWARK", "TANK / SLOW",
            130, 0.9f,
            new WeaponStats("CANNON", 55, 1.5f, 120f, false, WeaponSound.Cannon, 4, 16, 2.6f),
            new AbilityDefinition[] { new HealAbility(), new AdrenalineAbility(), new DashAbility() },
            new OverdriveUltimate())
    };

    public static int Count => heroes.Length;

    /// <summary>Invalid ids fall back to the default hero.</summary>
    public static HeroDefinition Get(int heroId)
    {
        if (heroId < 0 || heroId >= heroes.Length)
            heroId = DefaultHeroId;

        return heroes[heroId];
    }

    public static bool IsValid(int heroId)
    {
        return heroId >= 0 && heroId < heroes.Length;
    }

    public static AbilityDefinition GetAbility(int heroId, int slot)
    {
        return Get(heroId).GetSlot(slot);
    }
}
