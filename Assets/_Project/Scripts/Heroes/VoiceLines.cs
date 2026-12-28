using System;
using UnityEngine;

/// <summary>
/// Moments in which a hero can say something. The text lives in HeroCatalog (per hero), the
/// optional audio files are found by name (see VoiceLineSystem). Append new events at the END.
/// </summary>
public enum VoiceEvent
{
    Pick = 0,        // locking in the hero in the agent select
    Kill = 1,        // killed an enemy
    Ace = 2,         // killed the whole enemy team in one round
    Ability0 = 3,    // slot 0 ability used (Q)
    Ability1 = 4,    // slot 1 ability used (E)
    Ability2 = 5,    // slot 2 ability used (C)
    Ultimate = 6,    // ultimate activated
    UltimateWin = 7  // ultimate "success" line (a hero decides when, e.g. House of Cards duel won)
}

/// <summary>
/// All lines of one hero, several variants per event. A line is picked at random (never the same
/// one twice in a row). Plain C# data like the rest of the hero definition.
/// </summary>
public sealed class VoiceLineSet
{
    private static readonly string[] None = new string[0];

    private readonly string[][] lines = new string[Enum.GetValues(typeof(VoiceEvent)).Length][];

    /// <summary>Adds the variants of one event. Chainable.</summary>
    public VoiceLineSet Add(VoiceEvent voiceEvent, params string[] variants)
    {
        lines[(int)voiceEvent] = variants;
        return this;
    }

    public string[] Get(VoiceEvent voiceEvent)
    {
        int index = (int)voiceEvent;
        if (index < 0 || index >= lines.Length || lines[index] == null)
            return None;

        return lines[index];
    }

    public bool Has(VoiceEvent voiceEvent)
    {
        return Get(voiceEvent).Length > 0;
    }

    /// <summary>Ability slot 0-2 -> VoiceEvent.Ability0-2, slot 3 (ultimate) -> VoiceEvent.Ultimate.</summary>
    public static VoiceEvent ForSlot(int slot)
    {
        switch (slot)
        {
            case 0: return VoiceEvent.Ability0;
            case 1: return VoiceEvent.Ability1;
            case 2: return VoiceEvent.Ability2;
            default: return VoiceEvent.Ultimate;
        }
    }
}
