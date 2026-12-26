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
    public readonly string Description;
    public readonly Color AccentColor;
    public readonly int MaxHealth;
    public readonly float SpeedMultiplier;
    public readonly WeaponStats Weapon;
    public readonly AbilityDefinition[] Abilities; // length HeroKit.AbilityCount
    public readonly AbilityDefinition Ultimate;

    public HeroDefinition(
        string name,
        string role,
        string description,
        Color accentColor,
        int maxHealth,
        float speedMultiplier,
        WeaponStats weapon,
        AbilityDefinition[] abilities,
        AbilityDefinition ultimate)
    {
        Name = name;
        Role = role;
        Description = description;
        AccentColor = accentColor;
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
/// All selectable heroes. A hero is identified by its index in this list, so add new
/// heroes at the END to keep existing ids stable.
/// </summary>
public static class HeroCatalog
{
    public const int DefaultHeroId = 0;

    private static readonly HeroDefinition[] heroes =
    {
        new HeroDefinition(
            "KESTREL", "DUELIST",
            "Fast and fragile. Wins fights with speed, jumps and an automatic carbine.",
            new Color(0.25f, 0.85f, 1f),
            85, 1.1f,
            new WeaponStats("CARBINE", 20, 6f, 90f, true, WeaponSound.Smg, 25, 75, 2.0f),
            new AbilityDefinition[] { new DashAbility(), new LeapAbility(), new AdrenalineAbility() },
            new OverdriveUltimate()),

        new HeroDefinition(
            "GOLIATH", "TANK",
            "Slow and tough. Brutal at close range with a shotgun, shrugs off damage.",
            new Color(1f, 0.55f, 0.15f),
            150, 0.85f,
            new WeaponStats("BREACHER", 9, 1.1f, 30f, false, WeaponSound.Shotgun, 6, 24, 2.8f, 9, 4f),
            new AbilityDefinition[] { new FortifyAbility(), new QuakeAbility(), new HealAbility() },
            new TitanUltimate()),

        new HeroDefinition(
            "LUMEN", "SUPPORT",
            "Keeps the team alive and moving. Reliable semi-automatic rifle.",
            new Color(0.4f, 1f, 0.55f),
            100, 1.0f,
            new WeaponStats("PULSE RIFLE", 24, 4.5f, 100f, false, WeaponSound.Rifle, 14, 42, 1.7f),
            new AbilityDefinition[] { new PulseAbility(), new HasteAbility(), new DashAbility() },
            new SanctuaryUltimate()),

        new HeroDefinition(
            "VANTAGE", "RECON",
            "Finds the enemy first. Long range rifle, hits hard, reveals targets through walls.",
            new Color(0.75f, 0.5f, 1f),
            90, 1.0f,
            new WeaponStats("LONGBOW", 78, 1f, 200f, false, WeaponSound.Sniper, 5, 15, 2.6f),
            new AbilityDefinition[] { new SonarAbility(), new AdrenalineAbility(), new HealAbility() },
            new OverwatchUltimate())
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
