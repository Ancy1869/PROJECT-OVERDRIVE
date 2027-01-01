using UnityEngine;

/// <summary>
/// Definition of one ability. Plain C# on purpose: effects run on the server only and
/// the same ability can be reused by several heroes (see HeroCatalog).
/// The key an ability is bound to depends on its SLOT, not on the ability (see HeroKit).
/// </summary>
public abstract class AbilityDefinition
{
    public abstract string DisplayName { get; }

    /// <summary>One short line for the hero select screen and the buy menu.</summary>
    public virtual string Description => string.Empty;

    /// <summary>Credits per extra charge in the buy menu.</summary>
    public virtual int Cost => 0;

    /// <summary>Charges every player gets for free at the start of each round.</summary>
    public virtual int DefaultCharges => 0;

    public virtual int MaxCharges => 1;

    /// <summary>
    /// True for abilities that do not use charges or the server activation (e.g. a passive that
    /// the owner operates on its own). The key press calls OwnerPressed on the owning client.
    /// </summary>
    public virtual bool SelfManaged => false;

    /// <summary>
    /// True (default): the hero's voice line for this slot is spoken when the ability is used.
    /// False: the ability decides itself when to speak (Dead Man's Hand only talks on a kill).
    /// </summary>
    public virtual bool VoiceOnCast => true;

    /// <summary>
    /// Server only, checked BEFORE a charge is spent. Return false when the ability has nothing to
    /// do right now (no target, no room to teleport) so the player keeps the charge.
    /// </summary>
    public virtual bool ServerCanActivate(PlayerAbilities user) => true;

    public abstract void ServerActivate(PlayerAbilities user);

    /// <summary>
    /// Server only, before anything else: a second press of an ability that is still running.
    /// Return true when it was handled (no charge is spent).
    /// </summary>
    public virtual bool ServerReactivate(PlayerAbilities user) => false;

    /// <summary>Owner side: the key of a SelfManaged ability was pressed.</summary>
    public virtual void OwnerPressed(PlayerAbilities user)
    {
    }

    /// <summary>Server only: the user of this kit just killed somebody (victim position given).</summary>
    public virtual void ServerOnKill(PlayerAbilities user, Vector3 victimPosition)
    {
    }
}

// ===================================================================== movement

/// <summary>Short burst of speed in the looking direction.</summary>
public sealed class DashAbility : AbilityDefinition
{
    public override string DisplayName => "DASH";
    public override string Description => "Burst forward";
    public override int Cost => 150;
    public override int DefaultCharges => 1;
    public override int MaxCharges => 2;

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerDash(22f, 0.2f);
    }
}

/// <summary>Big jump forward and up.</summary>
public sealed class LeapAbility : AbilityDefinition
{
    public override string DisplayName => "LEAP";
    public override string Description => "Jump far forward and up";
    public override int Cost => 150;
    public override int DefaultCharges => 1;
    public override int MaxCharges => 2;

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerLeap(12f, 10f);
    }
}

/// <summary>Temporary movement speed boost.</summary>
public sealed class AdrenalineAbility : AbilityDefinition
{
    public override string DisplayName => "RUSH";
    public override string Description => "+40% speed for 5 s";
    public override int Cost => 200;
    public override int DefaultCharges => 1;
    public override int MaxCharges => 2;

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerAddSpeedBoost(1.4f, 5f);
    }
}

// ======================================================================= defense

/// <summary>Instant self heal.</summary>
public sealed class HealAbility : AbilityDefinition
{
    public override string DisplayName => "STIM";
    public override string Description => "Heal 40 HP";
    public override int Cost => 300;
    public override int DefaultCharges => 1;
    public override int MaxCharges => 2;

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerHeal(40);
    }
}

/// <summary>Take half damage for a few seconds.</summary>
public sealed class FortifyAbility : AbilityDefinition
{
    public override string DisplayName => "FORTIFY";
    public override string Description => "Take 50% less damage for 4 s";
    public override int Cost => 200;
    public override int DefaultCharges => 1;
    public override int MaxCharges => 2;

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerFortify(0.5f, 4f);
    }
}

// ================================================================ offense / team

/// <summary>Shockwave around the user: damages enemies nearby.</summary>
public sealed class QuakeAbility : AbilityDefinition
{
    public override string DisplayName => "QUAKE";
    public override string Description => "Shockwave, 35 damage within 6 m";
    public override int Cost => 250;
    public override int DefaultCharges => 1;
    public override int MaxCharges => 2;

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerQuake(6f, 35);
    }
}

/// <summary>Heals the user and nearby teammates.</summary>
public sealed class PulseAbility : AbilityDefinition
{
    public override string DisplayName => "PULSE";
    public override string Description => "Heal 35 HP for you and allies within 8 m";
    public override int Cost => 250;
    public override int DefaultCharges => 1;
    public override int MaxCharges => 2;

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerPulseHeal(8f, 35);
    }
}

/// <summary>Speed boost for the user and nearby teammates.</summary>
public sealed class HasteAbility : AbilityDefinition
{
    public override string DisplayName => "HASTE";
    public override string Description => "+30% speed for you and allies within 10 m";
    public override int Cost => 200;
    public override int DefaultCharges => 1;
    public override int MaxCharges => 2;

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerHasteAllies(10f, 1.3f, 4f);
    }
}

/// <summary>Marks enemies within range for a few seconds, also through walls.</summary>
public sealed class SonarAbility : AbilityDefinition
{
    public override string DisplayName => "SONAR";
    public override string Description => "Reveal enemies within 30 m for 5 s";
    public override int Cost => 200;
    public override int DefaultCharges => 1;
    public override int MaxCharges => 2;

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerSonar(30f, 5f);
    }
}

// ============================================================== CARDTRICK kit

/// <summary>
/// Homing card on an enemy in front of you. It pops at the head into 3-5 razor cards that bounce
/// off the victim and fly back onto him (2 hits each, 18-30 damage). They can be shot down.
/// The voice line is only spoken when the cards finish the victim.
/// </summary>
public sealed class DeadMansHandAbility : AbilityDefinition
{
    public const float Range = 45f;
    public const float AimConeDegrees = 22f;

    public override string DisplayName => "DEAD MAN'S HAND";
    public override string Description => "Homing card pops into 3-5 cards: shoot them down";
    public override int Cost => 200;
    public override int DefaultCharges => 1;
    public override int MaxCharges => 2;
    public override bool VoiceOnCast => false;

    public override bool ServerCanActivate(PlayerAbilities user)
    {
        return user.ServerFindDeadMansTarget(Range, AimConeDegrees);
    }

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerDeadMansHand();
    }
}

/// <summary>
/// Passive-like: every kill drops a card above the corpse. The card is pulled in when Cardtrick is
/// near, waits at the side of the screen for 10 s, and E takes it in hand. Right click switches
/// between HEAL and BUFF, left click uses the chosen effect. Needs no charges and costs nothing.
/// </summary>
public sealed class SoulCardAbility : AbilityDefinition
{
    public const int HealAmount = 70;
    public const float BuffSeconds = 6f;
    public const float DamageBuff = 1.3f;
    public const float SpeedBuff = 1.15f;
    public const float FireRateBuff = 1.2f;

    public override string DisplayName => "SOUL CARD";
    public override string Description => "Kills drop a card (F pulls it): heal or buff";
    public override int Cost => 0;
    public override int DefaultCharges => 0;
    public override int MaxCharges => 0;
    public override bool SelfManaged => true;

    public override void ServerActivate(PlayerAbilities user)
    {
        // Never called: the owner handles the card (see OwnerPressed), the server only validates.
    }

    public override void OwnerPressed(PlayerAbilities user)
    {
        user.OwnerToggleSoulCard();
    }

    public override void ServerOnKill(PlayerAbilities user, Vector3 victimPosition)
    {
        user.ServerSpawnSoulCard(victimPosition);
    }
}

/// <summary>
/// Throws a card high into the air where you aim, waits a moment and then pulls you to it in a
/// swirl of cards.
/// </summary>
public sealed class ShadowShuffleAbility : AbilityDefinition
{
    public const float MaxDistance = 14f;

    public override string DisplayName => "SHADOW SHUFFLE";
    public override string Description => "Throw a card, then get pulled to it";
    public override int Cost => 150;
    public override int DefaultCharges => 1;
    public override int MaxCharges => 2;

    public override bool ServerCanActivate(PlayerAbilities user)
    {
        return user.ServerFindShuffleDestination(MaxDistance);
    }

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerShadowShuffle();
    }
}

// ================================================================== ultimates

/// <summary>
/// Ultimate: all in. Every enemy close to the user is pulled into a card-table arena together with
/// the user for a short duel. When it ends (time, or one side is gone) everybody who is still
/// alive returns to the spot where the ultimate was used.
/// </summary>
public sealed class HouseOfCardsUltimate : AbilityDefinition
{
    public const float Radius = 14f;
    public const float DuelSeconds = 12f;

    public override string DisplayName => "HOUSE OF CARDS";
    public override string Description => "Pull enemies within 14 m into a 12 s card duel";

    public override bool ServerCanActivate(PlayerAbilities user)
    {
        return HouseOfCards.ServerCanBegin(user, Radius);
    }

    public override void ServerActivate(PlayerAbilities user)
    {
        HouseOfCards.ServerBegin(user, Radius, DuelSeconds);
    }
}

/// <summary>Ultimate: speed and damage boost plus a little healing.</summary>
public sealed class OverdriveUltimate : AbilityDefinition
{
    public override string DisplayName => "OVERDRIVE";
    public override string Description => "+25% speed, +50% damage and 25 HP for 8 s";

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerAddSpeedBoost(1.25f, 8f);
        user.ServerAddDamageBoost(1.5f, 8f);
        user.ServerHeal(25);
    }
}

/// <summary>Ultimate: heavy armor for a while.</summary>
public sealed class TitanUltimate : AbilityDefinition
{
    public override string DisplayName => "TITAN";
    public override string Description => "Take 60% less damage for 8 s, heal 50 HP";

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerFortify(0.4f, 8f);
        user.ServerHeal(50);
        user.ServerAddSpeedBoost(1.1f, 8f);
    }
}

/// <summary>Ultimate: fully heals the whole team and boosts their damage.</summary>
public sealed class SanctuaryUltimate : AbilityDefinition
{
    public override string DisplayName => "SANCTUARY";
    public override string Description => "Fully heal all allies, +25% damage for 6 s";

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerSanctuary(1.25f, 6f);
    }
}

/// <summary>Ultimate: reveals every enemy on the map for a while.</summary>
public sealed class OverwatchUltimate : AbilityDefinition
{
    public override string DisplayName => "OVERWATCH";
    public override string Description => "Reveal ALL enemies for 8 s";

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerSonar(0f, 8f);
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
