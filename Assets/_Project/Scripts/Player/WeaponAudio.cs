using UnityEngine;

/// <summary>
/// Gunshot sounds, local only (nothing here is networked).
///  - PlayLocal: the shooter hears their own shot at once (2D, no network delay).
///  - PlayAt: everybody else hears the shot positioned at the shooter (3D).
///
/// The component creates itself automatically (no scene or prefab changes needed).
/// Placeholder sounds are synthesized at runtime. To replace them with real audio,
/// drop AudioClips into any Resources folder:
///   Resources/Feedback/Shot_Rifle, Resources/Feedback/Shot_Smg, Resources/Feedback/Shot_Cannon
/// </summary>
public sealed class WeaponAudio : MonoBehaviour
{
    private static WeaponAudio instance;

    private AudioSource localSource;
    private readonly AudioClip[] clips = new AudioClip[3];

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

    /// <summary>Somebody else's shot: positional sound at the shooter.</summary>
    public static void PlayAt(Vector3 position, WeaponSound sound)
    {
        if (instance == null)
            return;

        AudioClip clip = instance.clips[(int)sound];
        if (clip != null)
            AudioSource.PlayClipAtPoint(clip, position, 1f);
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
}
