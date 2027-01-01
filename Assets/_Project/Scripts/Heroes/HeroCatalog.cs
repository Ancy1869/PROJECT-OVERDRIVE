using UnityEngine;

/// <summary>Which gunshot sound a weapon uses (see WeaponAudio). Append new sounds at the END.</summary>
public enum WeaponSound
{
    Rifle = 0,
    Smg = 1,
    Cannon = 2,
    Shotgun = 3,
    Sniper = 4,
    Card = 5,
    Silenced = 6,
    Chain = 7,
    Sword = 8,
    Beat = 9
}

/// <summary>Optional second fire mode on the right mouse button.</summary>
public enum WeaponAltFire
{
    None = 0,

    /// <summary>Throws every round left in the magazine at once (fan of projectiles, Jett-knife style).</summary>
    ThrowAll = 1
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
    public readonly WeaponAltFire AltFire;
    public readonly int AltDamage;         // per projectile of the alt fire
    public readonly float AltSpreadDegrees;

    /// <summary>Extra cone half angle while running at full speed (0 = accurate while moving).</summary>
    public readonly float MoveSpreadDegrees;

    /// <summary>Extra cone half angle while in the air (jumping / falling), added on top.</summary>
    public readonly float AirSpreadDegrees;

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
        float spreadDegrees = 0f,
        WeaponAltFire altFire = WeaponAltFire.None,
        int altDamage = 0,
        float altSpreadDegrees = 0f,
        float moveSpreadDegrees = 0f,
        float airSpreadDegrees = 0f)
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
        AltFire = altFire;
        AltDamage = altDamage;
        AltSpreadDegrees = altSpreadDegrees;
        MoveSpreadDegrees = moveSpreadDegrees;
        AirSpreadDegrees = airSpreadDegrees;
    }
}

/// <summary>
/// Everything that makes a hero different: stats, weapons, ability kit and voice lines.
/// Plain C# data for now. When the real heroes arrive this can be turned into a
/// ScriptableObject without touching the systems that read it.
/// </summary>
public sealed class HeroDefinition
{
    public const int MaxWeapons = 2;

    public readonly string Name;
    public readonly string Role;
    public readonly string Description;
    public readonly Color AccentColor;
    public readonly int MaxHealth;
    public readonly float SpeedMultiplier;
    public readonly WeaponStats Weapon;            // weapon slot 0 (key 1)
    public readonly bool HasSecondaryWeapon;
    public readonly WeaponStats SecondaryWeapon;   // weapon slot 1 (key 2)
    public readonly AbilityDefinition[] Abilities; // length HeroKit.AbilityCount
    public readonly AbilityDefinition Ultimate;
    public readonly VoiceLineSet Voice;            // null = this hero says nothing yet

    public HeroDefinition(
        string name,
        string role,
        string description,
        Color accentColor,
        int maxHealth,
        float speedMultiplier,
        WeaponStats weapon,
        AbilityDefinition[] abilities,
        AbilityDefinition ultimate,
        WeaponStats? secondaryWeapon = null,
        VoiceLineSet voice = null)
    {
        Name = name;
        Role = role;
        Description = description;
        AccentColor = accentColor;
        MaxHealth = maxHealth;
        SpeedMultiplier = speedMultiplier;
        Weapon = weapon;
        HasSecondaryWeapon = secondaryWeapon.HasValue;
        SecondaryWeapon = secondaryWeapon.GetValueOrDefault();
        Abilities = abilities;
        Ultimate = ultimate;
        Voice = voice;
    }

    /// <summary>
    /// Name used for folders (Resources/Heroes/Cardtrick/..., Resources/Voice/Cardtrick/...):
    /// first letter upper case, rest lower case.
    /// </summary>
    public string ResourceFolder
    {
        get
        {
            if (string.IsNullOrEmpty(Name))
                return "Hero";

            return char.ToUpperInvariant(Name[0]) + Name.Substring(1).ToLowerInvariant();
        }
    }

    /// <summary>Weapon slot 0 or 1. Slot 1 falls back to slot 0 for heroes with a single weapon.</summary>
    public WeaponStats GetWeapon(int weaponSlot)
    {
        return weaponSlot == 1 && HasSecondaryWeapon ? SecondaryWeapon : Weapon;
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
    /// <summary>Secondary weapon of every hero that has none of its own yet.</summary>
    public static readonly WeaponStats Sidearm = new WeaponStats(
        "SIDEARM", 18, 4f, 50f, false, WeaponSound.Rifle, 12, 36, 1.6f,
        1, 0.3f, WeaponAltFire.None, 0, 0f, 1.5f, 2.5f);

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
            new OverwatchUltimate()),

        // Card magician. Slots: Q Dead Man's Hand, E Soul Card, C Shadow Shuffle, X House of Cards.
        // Weapons: 1 Rapid Deal (card SMG, inaccurate while running or jumping), 2 Razor Cards
        // (throwing cards like Jett's knives: always accurate, right click = throw all).
        new HeroDefinition(
            "CARDTRICK", "TRICKSTER",
            "Card magician. Sprays cards, teleports and gambles it all.",
            new Color(0.95f, 0.22f, 0.35f),
            90, 1.05f,
            new WeaponStats(
                "RAPID DEAL", 11, 10f, 50f, true, WeaponSound.Smg, 30, 90, 1.9f,
                1, 0.4f, WeaponAltFire.None, 0, 0f, 3.2f, 2.8f),
            new AbilityDefinition[] { new DeadMansHandAbility(), new SoulCardAbility(), new ShadowShuffleAbility() },
            new HouseOfCardsUltimate(),
            new WeaponStats(
                "RAZOR CARDS", 40, 2.2f, 70f, false, WeaponSound.Card, 5, 10, 2.2f,
                1, 0f, WeaponAltFire.ThrowAll, 22, 4f),
            new VoiceLineSet()
                .Add(VoiceEvent.Pick, "I'm the one with an ace up my sleeve.")
                .Add(VoiceEvent.Kill,
                    "Fold.",
                    "Read you like an open hand.",
                    "Bad draw.",
                    "Never bet against the dealer.",
                    "Pick a card. Any card. Oh - that's the death one.")
                .Add(VoiceEvent.Ability0, "Dead man's hand. Literally.")
                .Add(VoiceEvent.Ability1, "One more for the deck.", "I'll be keeping this one.")
                // No line in the voice sheet yet for Shadow Shuffle (C): add it here when it exists.
                .Add(VoiceEvent.Ultimate, "Let's bring the house down!")
                .Add(VoiceEvent.UltimateWin, "The house always wins.")
                .Add(VoiceEvent.Ace, "Royal flush.", "Clean sweep. Deal 'em again.")),

        // Chain assassin. Slots: Q Thorns, E Shackle, C Grapple, X Execution.
        // Weapons: 1 silenced shotgun, 2 chains (short reach, no ammo).
        new HeroDefinition(
            "SHACKLE", "ASSASSIN",
            "Chain assassin. Hooks in, pins you down and finishes the job.",
            new Color(0.72f, 0.72f, 0.8f),
            95, 1.05f,
            new WeaponStats("HUSH SHOTGUN", 11, 1.2f, 28f, false, WeaponSound.Silenced, 5, 20, 2.4f, 8, 4.5f),
            new AbilityDefinition[] { new ThornTrapAbility(), new ShackleShotAbility(), new GrappleAbility() },
            new ExecutionUltimate(),
            new WeaponStats("CHAINS", 40, 1.4f, 6f, false, WeaponSound.Chain, 1, 0, 0.1f)),

        new HeroDefinition(
            "REMIX", "DUELIST",
            "Sword-swinging DJ. Bends the tempo of the fight and drops into the dark.",
            new Color(0.1f, 0.9f, 0.8f),
            100, 1.08f,
            new WeaponStats("WAVE BLADE", 60, 1.7f, 3.2f, true, WeaponSound.Sword, 1, 0, 0.1f),
            new AbilityDefinition[] { new BoomboxAbility(), new RefrainAbility(), new MixConsoleAbility() },
            new DarkDropUltimate(),
            new WeaponStats("BEAT PISTOL", 17, 3.6f, 45f, false, WeaponSound.Beat, 12, 36, 1.5f,
                1, 0.2f, WeaponAltFire.None, 0, 0f, 1.2f, 2.5f))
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
