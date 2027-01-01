using UnityEngine;

/// <summary>
/// Gunshot sounds, local only (nothing here is networked).
///  - PlayLocal: the shooter hears their own shot at once (2D, no network delay).
///  - PlayAt: everybody else hears the shot positioned at the shooter (3D).
///
/// The component creates itself automatically (no scene or prefab changes needed).
/// Placeholder sounds are synthesized at runtime. To replace them with real audio,
/// drop AudioClips into any Resources folder:
///   Resources/Feedback/Shot_Rifle, Shot_Smg, Shot_Cannon, Shot_Shotgun, Shot_Sniper, Shot_Card,
///   Resources/Feedback/Weapon_Dry, Resources/Feedback/Weapon_Reload
/// </summary>
public sealed class WeaponAudio : MonoBehaviour
{
    private static WeaponAudio instance;

    private AudioSource localSource;
    private readonly AudioClip[] clips = new AudioClip[10];
    private AudioClip dryClip;
    private AudioClip reloadClip;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        // Dedicated servers / batch mode have no audio device.
        if (instance != null || Application.isBatchMode)
            return;

        GameObject host = new GameObject("WeaponAudio");
        DontDestroyOnLoad(host);
        host.AddComponent<WeaponAudio>();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
    }

    // ---------------------------------------------------------------- public API

    /// <summary>Own shot: plays immediately, not positional.</summary>
    public static void PlayLocal(WeaponSound sound)
    {
        if (instance == null)
            return;

        AudioClip clip = instance.clips[(int)sound];
        if (clip != null)
            instance.localSource.PlayOneShot(clip, 0.7f);
    }

    /// <summary>Trigger pulled with an empty magazine.</summary>
    public static void PlayDryFire()
    {
        if (instance != null && instance.dryClip != null)
            instance.localSource.PlayOneShot(instance.dryClip, 0.6f);
    }

    /// <summary>Start of a reload (magazine out, magazine in).</summary>
    public static void PlayReload()
    {
        if (instance != null && instance.reloadClip != null)
            instance.localSource.PlayOneShot(instance.reloadClip, 0.6f);
    }

    /// <summary>Somebody else's shot: positional sound at the shooter.</summary>
    public static void PlayAt(Vector3 position, WeaponSound sound)
    {
        if (instance == null)
            return;

        AudioClip clip = instance.clips[(int)sound];
        if (clip != null)
            // A silenced weapon is hard to hear for everybody else.
            AudioSource.PlayClipAtPoint(clip, position, sound == WeaponSound.Silenced ? 0.2f : 1f);
    }

    // ------------------------------------------------------------------ lifecycle

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;

        localSource = gameObject.AddComponent<AudioSource>();
        localSource.playOnAwake = false;
        localSource.spatialBlend = 0f;

        int rate = AudioSettings.outputSampleRate;
        clips[(int)WeaponSound.Rifle] = Resources.Load<AudioClip>("Feedback/Shot_Rifle") ?? SynthRifle(rate);
        clips[(int)WeaponSound.Smg] = Resources.Load<AudioClip>("Feedback/Shot_Smg") ?? SynthSmg(rate);
        clips[(int)WeaponSound.Cannon] = Resources.Load<AudioClip>("Feedback/Shot_Cannon") ?? SynthCannon(rate);
        clips[(int)WeaponSound.Shotgun] = Resources.Load<AudioClip>("Feedback/Shot_Shotgun") ?? SynthShotgun(rate);
        clips[(int)WeaponSound.Sniper] = Resources.Load<AudioClip>("Feedback/Shot_Sniper") ?? SynthSniper(rate);
        clips[(int)WeaponSound.Card] = Resources.Load<AudioClip>("Feedback/Shot_Card") ?? SynthCard(rate);
        clips[(int)WeaponSound.Silenced] = Resources.Load<AudioClip>("Feedback/Shot_Silenced") ?? SynthSilenced(rate);
        clips[(int)WeaponSound.Chain] = Resources.Load<AudioClip>("Feedback/Shot_Chain") ?? SynthChain(rate);
        clips[(int)WeaponSound.Sword] = Resources.Load<AudioClip>("Feedback/Shot_Sword") ?? SynthSword(rate);
        clips[(int)WeaponSound.Beat] = Resources.Load<AudioClip>("Feedback/Shot_Beat") ?? SynthBeat(rate);
        dryClip = Resources.Load<AudioClip>("Feedback/Weapon_Dry") ?? SynthDry(rate);
        reloadClip = Resources.Load<AudioClip>("Feedback/Weapon_Reload") ?? SynthReload(rate);
    }

    private void OnDestroy()
    {
        if (instance == this)
            instance = null;
    }

    // ----------------------------------------------- synthesized placeholder sounds

    private delegate float Generator(float t);

    private static AudioClip Synth(string name, float duration, int rate, Generator generator)
    {
        int samples = Mathf.Max(1, Mathf.CeilToInt(duration * rate));
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
            data[i] = Mathf.Clamp(generator(i / (float)rate), -1f, 1f);

        AudioClip clip = AudioClip.Create(name, samples, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    // Sharp crack (noise burst) on top of a short low thump.
    private static AudioClip SynthRifle(int rate)
    {
        System.Random rng = new System.Random(11);
        return Synth("ShotRifle", 0.2f, rate, t =>
        {
            float noise = ((float)rng.NextDouble() * 2f - 1f) * Mathf.Exp(-t * 38f);
            float thump = Mathf.Sin(2f * Mathf.PI * (170f * t - 600f * t * t)) * Mathf.Exp(-t * 26f);
            return noise * 0.75f + thump * 0.7f;
        });
    }

    // Short and bright, so a fast burst does not turn into mush.
    private static AudioClip SynthSmg(int rate)
    {
        System.Random rng = new System.Random(12);
        return Synth("ShotSmg", 0.1f, rate, t =>
        {
            float noise = ((float)rng.NextDouble() * 2f - 1f) * Mathf.Exp(-t * 75f);
            float thump = Mathf.Sin(2f * Mathf.PI * (240f * t - 1400f * t * t)) * Mathf.Exp(-t * 50f);
            return noise * 0.65f + thump * 0.5f;
        });
    }

    // Heavy boom: low-passed noise, deep sweeping sine and a long tail.
    private static AudioClip SynthCannon(int rate)
    {
        System.Random rng = new System.Random(13);
        float lowPassed = 0f;
        return Synth("ShotCannon", 0.55f, rate, t =>
        {
            float noise = (float)rng.NextDouble() * 2f - 1f;
            lowPassed += (noise - lowPassed) * 0.12f;
            float rumble = lowPassed * Mathf.Exp(-t * 9f) * 2.2f;
            float boom = Mathf.Sin(2f * Mathf.PI * (95f * t - 110f * t * t)) * Mathf.Exp(-t * 7f);
            float click = t < 0.004f ? noise * 0.6f : 0f;
            return rumble * 0.6f + boom * 0.8f + click;
        });
    }

    // Wide, short blast: loud noise with a mid thump.
    private static AudioClip SynthShotgun(int rate)
    {
        System.Random rng = new System.Random(15);
        float lowPassed = 0f;
        return Synth("ShotShotgun", 0.35f, rate, t =>
        {
            float noise = (float)rng.NextDouble() * 2f - 1f;
            lowPassed += (noise - lowPassed) * 0.35f;
            float blast = lowPassed * Mathf.Exp(-t * 16f) * 1.8f;
            float thump = Mathf.Sin(2f * Mathf.PI * (130f * t - 250f * t * t)) * Mathf.Exp(-t * 14f);
            return blast * 0.7f + thump * 0.7f;
        });
    }

    // Very sharp crack with a long, thin tail.
    private static AudioClip SynthSniper(int rate)
    {
        System.Random rng = new System.Random(16);
        return Synth("ShotSniper", 0.7f, rate, t =>
        {
            float noise = ((float)rng.NextDouble() * 2f - 1f) * Mathf.Exp(-t * 28f);
            float crack = Mathf.Sin(2f * Mathf.PI * (900f * t - 2500f * t * t)) * Mathf.Exp(-t * 40f);
            float tail = Mathf.Sin(2f * Mathf.PI * (110f * t)) * Mathf.Exp(-t * 6f);
            return noise * 0.7f + crack * 0.5f + tail * 0.5f;
        });
    }

    // Thrown card: airy flick (short rising swish) with a thin high whistle.
    private static AudioClip SynthCard(int rate)
    {
        System.Random rng = new System.Random(17);
        float previousNoise = 0f;
        return Synth("ShotCard", 0.16f, rate, t =>
        {
            float noise = (float)rng.NextDouble() * 2f - 1f;
            float highPassed = noise - previousNoise * 0.85f;
            previousNoise = noise;

            float attack = Mathf.Clamp01(t / 0.015f);
            float swish = highPassed * attack * Mathf.Exp(-t * 24f) * 0.45f;
            float whistle = Mathf.Sin(2f * Mathf.PI * (2600f * t - 5000f * t * t)) * attack * Mathf.Exp(-t * 30f) * 0.25f;
            return swish + whistle;
        });
    }

    // Silenced blast: dull, short, only low-passed noise.
    private static AudioClip SynthSilenced(int rate)
    {
        System.Random rng = new System.Random(18);
        float lowPassed = 0f;
        return Synth("ShotSilenced", 0.2f, rate, t =>
        {
            float noise = (float)rng.NextDouble() * 2f - 1f;
            lowPassed += (noise - lowPassed) * 0.1f;
            return lowPassed * Mathf.Exp(-t * 24f) * 1.6f;
        });
    }

    // Chain: a few metallic clinks in quick succession.
    private static AudioClip SynthChain(int rate)
    {
        return Synth("ShotChain", 0.25f, rate, t =>
        {
            float local = t % 0.045f;
            return (Mathf.Sin(2f * Mathf.PI * 2300f * local) + Mathf.Sin(2f * Mathf.PI * 3700f * local))
                * Mathf.Exp(-local * 130f) * Mathf.Exp(-t * 7f) * 0.35f;
        });
    }

    // Sword: a soft swoosh that swells and dies away.
    private static AudioClip SynthSword(int rate)
    {
        System.Random rng = new System.Random(19);
        float lowPassed = 0f;
        return Synth("ShotSword", 0.25f, rate, t =>
        {
            float noise = (float)rng.NextDouble() * 2f - 1f;
            lowPassed += (noise - lowPassed) * Mathf.Clamp01(0.05f + t * 2f);
            return lowPassed * Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / 0.25f)) * 0.9f;
        });
    }

    // Beat pistol: a kick drum with a short electronic blip.
    private static AudioClip SynthBeat(int rate)
    {
        return Synth("ShotBeat", 0.18f, rate, t =>
        {
            float kick = Mathf.Sin(2f * Mathf.PI * (150f * t - 350f * t * t)) * Mathf.Exp(-t * 20f);
            float blip = Mathf.Sin(2f * Mathf.PI * 880f * t) * Mathf.Exp(-t * 60f);
            return kick * 0.9f + blip * 0.35f;
        });
    }

    // Dry click: short metallic tick.
    private static AudioClip SynthDry(int rate)
    {
        return Synth("WeaponDry", 0.06f, rate, t =>
            Mathf.Sin(2f * Mathf.PI * 1900f * t) * Mathf.Exp(-t * 110f) * 0.6f);
    }

    // Two mechanical clicks: magazine out, magazine in.
    private static AudioClip SynthReload(int rate)
    {
        System.Random rng = new System.Random(14);
        return Synth("WeaponReload", 0.9f, rate, t =>
        {
            float first = Click(t, 0.00f, rng);
            float second = Click(t, 0.62f, rng) * 1.3f;
            return first + second;
        });
    }

    private static float Click(float t, float start, System.Random rng)
    {
        float local = t - start;
        if (local < 0f || local > 0.12f)
            return 0f;

        float noise = ((float)rng.NextDouble() * 2f - 1f) * Mathf.Exp(-local * 70f);
        float tick = Mathf.Sin(2f * Mathf.PI * 650f * local) * Mathf.Exp(-local * 55f);
        return noise * 0.35f + tick * 0.5f;
    }
}
