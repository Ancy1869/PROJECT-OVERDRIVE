// ============================================================== REMIX kit (DJ duelist)

/// <summary>Music box thrown at the aimed spot: team mates run faster, enemies are slowed.</summary>
public sealed class BoomboxAbility : AbilityDefinition
{
    public const float Range = 18f;

    public override string DisplayName => "BOOMBOX";
    public override string Description => "Thrown music box: speeds up mates, slows enemies (7 s)";
    public override int Cost => 200;
    public override int DefaultCharges => 1;
    public override int MaxCharges => 2;

    public override bool ServerCanActivate(PlayerAbilities user) => user.ServerFindTrapSpot(Range);

    public override void ServerActivate(PlayerAbilities user) => user.ServerThrowBoombox();
}

/// <summary>Leaves a beacon where you stand; press again to snap back to it.</summary>
public sealed class RefrainAbility : AbilityDefinition
{
    public override string DisplayName => "REFRAIN";
    public override string Description => "Drop a beacon, press E again within 8 s to return";
    public override int Cost => 200;
    public override int DefaultCharges => 1;
    public override int MaxCharges => 2;

    public override bool ServerReactivate(PlayerAbilities user) => user.ServerReturnToBeacon();

    public override void ServerActivate(PlayerAbilities user) => user.ServerPlaceBeacon();
}

/// <summary>A mixing console. Stand next to it and press F to upgrade your own stats for the match.</summary>
public sealed class MixConsoleAbility : AbilityDefinition
{
    public override string DisplayName => "MIX CONSOLE";
    public override string Description => "Set up a console, press F: upgrades that last all match";
    public override int Cost => 100;
    public override int DefaultCharges => 1;
    public override int MaxCharges => 1;

    public override void ServerActivate(PlayerAbilities user) => user.ServerPlaceConsole();
}

/// <summary>Ultimate: turns pitch black and gets a lot faster.</summary>
public sealed class DarkDropUltimate : AbilityDefinition
{
    public override string DisplayName => "DARK DROP";
    public override string Description => "10 s pitch black and much faster";

    public override void ServerActivate(PlayerAbilities user) => user.ServerDarkDrop();
}
