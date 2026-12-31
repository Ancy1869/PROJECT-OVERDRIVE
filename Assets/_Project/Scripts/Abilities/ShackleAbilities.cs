using UnityEngine;

// ============================================================== SHACKLE kit (chain assassin)

/// <summary>Trap: a patch of thorns where you aim. Enemies inside take damage and are slowed.</summary>
public sealed class ThornTrapAbility : AbilityDefinition
{
    public const float Range = 20f;

    public override string DisplayName => "THORNS";
    public override string Description => "Thorn trap: damages and slows for 12 s";
    public override int Cost => 200;
    public override int DefaultCharges => 1;
    public override int MaxCharges => 2;

    public override bool ServerCanActivate(PlayerAbilities user)
    {
        return user.ServerFindTrapSpot(Range);
    }

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerPlaceThorns();
    }
}

/// <summary>A chain at the aimed enemy: some damage and no moving for a moment.</summary>
public sealed class ShackleShotAbility : AbilityDefinition
{
    public const float Range = 25f;
    public const float AimConeDegrees = 8f;
    public const int Damage = 30;
    public const float RootSeconds = 1.5f;

    public override string DisplayName => "SHACKLE";
    public override string Description => "Chain an aimed enemy: 30 damage, rooted 1.5 s";
    public override int Cost => 250;
    public override int DefaultCharges => 1;
    public override int MaxCharges => 2;

    public override bool ServerCanActivate(PlayerAbilities user)
    {
        return user.ServerFindAimedEnemy(Range, AimConeDegrees);
    }

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerShackle(Damage, RootSeconds);
    }
}

/// <summary>Hook at whatever you aim at and get pulled there.</summary>
public sealed class GrappleAbility : AbilityDefinition
{
    public const float Range = 30f;

    public override string DisplayName => "GRAPPLE";
    public override string Description => "Hook a wall or the floor and get pulled there";
    public override int Cost => 150;
    public override int DefaultCharges => 2;
    public override int MaxCharges => 3;

    public override bool ServerCanActivate(PlayerAbilities user)
    {
        return user.ServerFindGrapplePoint(Range);
    }

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerGrapple();
    }
}

/// <summary>Ultimate: dash to an aimed enemy who is rooted or below half health and kill them.</summary>
public sealed class ExecutionUltimate : AbilityDefinition
{
    public const float Range = 14f;
    public const float AimConeDegrees = 12f;

    public override string DisplayName => "EXECUTION";
    public override string Description => "Kill a rooted or half-dead enemy within 14 m";

    public override bool ServerCanActivate(PlayerAbilities user)
    {
        return user.ServerFindExecutionTarget(Range, AimConeDegrees);
    }

    public override void ServerActivate(PlayerAbilities user)
    {
        user.ServerExecute();
    }
}
