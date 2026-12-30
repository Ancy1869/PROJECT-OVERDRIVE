using UnityEngine;

/// <summary>
/// The fixed recoil pattern of automatic SMGs and rifles (like Valorant): the first shot goes where
/// you aim, the next ones climb, then sway left and right. It is the same every time, so it can be
/// learned and pulled down with the mouse. Every new automatic weapon with the Smg or Rifle sound
/// gets it without further setup.
/// </summary>
public static class SprayPattern
{
    public static bool AppliesTo(WeaponSound sound, bool automatic)
    {
        return automatic && (sound == WeaponSound.Smg || sound == WeaponSound.Rifle);
    }

    /// <summary>x = degrees upwards, y = degrees to the right, for the shot with this index (0 = first).</summary>
    public static Vector2 Offset(WeaponSound sound, int shot)
    {
        bool rifle = sound == WeaponSound.Rifle;
        float climb = rifle ? 6f : 4.2f;    // highest point
        float sway = rifle ? 1.8f : 1.5f;   // left / right once at the top

        float rise = Mathf.Clamp01(shot / 10f);
        float up = climb * rise * (1.5f - 0.5f * rise);

        float side = 0.12f * Mathf.Sin(shot * 1.9f) * Mathf.Min(shot, 3) / 3f;
        if (shot > 7)
            side += sway * Mathf.Sin((shot - 7) * 0.42f) * Mathf.Clamp01((shot - 7) / 3f);

        return new Vector2(up, side);
    }
}
