/// <summary>
/// Definition of one ability. Plain C# on purpose: effects run on the server only and
/// the same ability can be reused by several heroes (see HeroCatalog).
/// The key an ability is bound to depends on its SLOT, not on the ability (see HeroKit).
/// </summary>
public abstract class AbilityDefinition
{
    public abstract string DisplayName { get; }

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
    public override int Cost => 300;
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
    public override int Cost => 200;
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

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerAddSpeedBoost(1.25f, 8f);
        user.ServerAddDamageBoost(1.5f, 8f);
        user.ServerHeal(25);
    }
}

/// <summary>
/// Slot layout shared by every hero: 3 abilities (slots 0-2) + ultimate (slot 3).
/// Which ability sits in which slot is decided per hero in HeroCatalog.
/// </summary>
public static class HeroKit
{
    public const int AbilityCount = 3;
    public const int UltimateSlot = 3;

    /// <summary>Key bound to each slot (matches the input handling in PlayerAbilities).</summary>
    public static readonly string[] SlotKeys = { "Q", "E", "C", "X" };
}
