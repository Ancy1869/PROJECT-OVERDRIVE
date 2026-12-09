/// <summary>
/// Definition of one ability. Plain C# on purpose: effects run on the server only and
/// can later be moved into per-hero data (ScriptableObjects) without touching the
/// charge / economy / input systems.
/// </summary>
public abstract class AbilityDefinition
{
    public abstract string DisplayName { get; }
    public abstract string KeyLabel { get; }

    /// <summary>Credits per extra charge in the buy menu.</summary>
    public virtual int Cost => 0;

    /// <summary>Charges every player gets for free at the start of each round.</summary>
    public virtual int DefaultCharges => 0;

    public virtual int MaxCharges => 1;

    public abstract void ServerActivate(PlayerAbilities user);
}

/// <summary>Short burst of speed in the looking direction.</summary>
public sealed class DashAbility : AbilityDefinition
{
    public override string DisplayName => "DASH";
    public override string KeyLabel => "Q";
    public override int Cost => 150;
    public override int DefaultCharges => 1;
    public override int MaxCharges => 2;

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerDash(22f, 0.2f);
    }
}

/// <summary>Instant self heal.</summary>
public sealed class HealAbility : AbilityDefinition
{
    public override string DisplayName => "STIM";
    public override string KeyLabel => "E";
    public override int Cost => 200;
    public override int DefaultCharges => 1;
    public override int MaxCharges => 2;

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerHeal(40);
    }
}

/// <summary>Temporary movement speed boost.</summary>
public sealed class AdrenalineAbility : AbilityDefinition
{
    public override string DisplayName => "RUSH";
    public override string KeyLabel => "C";
    public override int Cost => 150;
    public override int DefaultCharges => 1;
    public override int MaxCharges => 2;

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerAddSpeedBoost(1.4f, 5f);
    }
}

/// <summary>Ultimate: charged by kills and deaths. Speed and damage boost.</summary>
public sealed class OverdriveUltimate : AbilityDefinition
{
    public override string DisplayName => "OVERDRIVE";
    public override string KeyLabel => "X";

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerAddSpeedBoost(1.25f, 8f);
        user.ServerAddDamageBoost(1.5f, 8f);
        user.ServerHeal(25);
    }
}

/// <summary>
/// The kit every player uses for now: 3 abilities (slots 0-2) + ultimate (slot 3).
/// Replace <see cref="Get"/> with a lookup by hero once heroes exist.
/// </summary>
public static class HeroKit
{
    public const int AbilityCount = 3;
    public const int UltimateSlot = 3;

    private static readonly AbilityDefinition[] slots =
    {
        new DashAbility(),
        new HealAbility(),
        new AdrenalineAbility(),
        new OverdriveUltimate()
    };

    public static AbilityDefinition Get(int slot)
    {
        return slots[slot];
    }
}
