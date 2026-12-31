using UnityEngine;

/// <summary>
/// Local-only combat feedback for the player sitting at this machine:
/// hit / kill confirmation sounds, damage sound, red screen-edge pulse and
/// intensified low-health feedback (vignette + heartbeat).
///
/// Nothing in here is networked. The server confirms hits and health changes;
/// this component only reacts locally to those confirmed events.
///
/// The component creates itself automatically (no scene or prefab changes needed).
/// Placeholder sounds are synthesized at runtime. To replace them with real audio,
/// drop AudioClips into any Resources folder:
///   Resources/Feedback/Hit, Resources/Feedback/Kill,
///   Resources/Feedback/Damage, Resources/Feedback/Heartbeat
/// </summary>
public sealed class CombatFeedback : MonoBehaviour
{
    private const float LowHealthThreshold = 0.3f;
    private const float MaxPulseAlpha = 0.6f;

    private static CombatFeedback instance;

    private AudioSource audioSource;
    private AudioSource headSource; // own source because of the different pitch
    private AudioClip hitClip;
    private AudioClip killClip;
    private AudioClip damageClip;
    private AudioClip heartbeatClip;
    private Texture2D vignetteTexture;

    private int currentHealth;
    private int maximumHealth = 100;
    private bool hasLocalPlayer;

    private float damagePulse;
    private float heartbeatPulse;
    private float heartbeatTimer;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        // Dedicated servers / batch mode have no screen and no audio device.
        if (instance != null || Application.isBatchMode)
            return;

        GameObject host = new GameObject("CombatFeedback");
        DontDestroyOnLoad(host);
        host.AddComponent<CombatFeedback>();
    }

    // ---------------------------------------------------------------- public API

    /// <summary>Shooter: server confirmed a hit on an enemy.</summary>
    public static void PlayHitConfirm()
    {
        if (instance != null)
            instance.Play(instance.hitClip, 0.8f);
    }

    /// <summary>Shooter: server confirmed a hit on an enemy's head (higher pitched "ding").</summary>
    public static void PlayHeadshotConfirm()
    {
        if (instance != null)
            instance.headSource.PlayOneShot(instance.hitClip, 1f);
    }

    /// <summary>Shooter: server confirmed that the hit eliminated the enemy.</summary>
    public static void PlayKillConfirm()
    {
        if (instance != null)
            instance.Play(instance.killClip, 1f);
    }

    /// <summary>Victim: the server-confirmed health of the local player dropped.</summary>
    public static void PlayDamageTaken(int damage, int healthAfter, int maxHealth)
    {
        if (instance == null)
            return;

        float ratio = maxHealth > 0 ? (float)healthAfter / maxHealth : 0f;
        bool critical = ratio <= LowHealthThreshold;

        instance.Play(instance.damageClip, critical ? 1f : 0.7f);

        float severity = maxHealth > 0 ? (float)damage / maxHealth : 0f;
        float pulse = Mathf.Clamp(0.3f + severity, 0.3f, MaxPulseAlpha);
        instance.damagePulse = Mathf.Max(instance.damagePulse, pulse);
    }

    /// <summary>Keeps the low-health feedback in sync with the local player's health.</summary>
    public static void SetLocalHealth(int health, int maxHealth)
    {
        if (instance == null)
            return;

        instance.currentHealth = health;
        instance.maximumHealth = Mathf.Max(1, maxHealth);
        instance.hasLocalPlayer = health > 0;
    }

    /// <summary>Local player despawned (death, disconnect): stop all persistent feedback.</summary>
    public static void ClearLocalHealth()
    {
        if (instance == null)
            return;

        instance.hasLocalPlayer = false;
        instance.heartbeatTimer = 0f;
        instance.heartbeatPulse = 0f;
        instance.damagePulse = 0f;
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

        audioSource = gameObject.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;
        audioSource.spatialBlend = 0f; // 2D: feedback is not positional.

        headSource = gameObject.AddComponent<AudioSource>();
        headSource.playOnAwake = false;
        headSource.spatialBlend = 0f;
        headSource.pitch = 1.7f;

        int rate = AudioSettings.outputSampleRate;
        hitClip = Resources.Load<AudioClip>("Feedback/Hit") ?? SynthHit(rate);
        killClip = Resources.Load<AudioClip>("Feedback/Kill") ?? SynthKill(rate);
        damageClip = Resources.Load<AudioClip>("Feedback/Damage") ?? SynthDamage(rate);
        heartbeatClip = Resources.Load<AudioClip>("Feedback/Heartbeat") ?? SynthHeartbeat(rate);

        vignetteTexture = CreateVignetteTexture();
    }

    private void OnDestroy()
    {
        if (instance == this)
            instance = null;
    }

    private void Update()
    {
        float dt = Time.unscaledDeltaTime;

        damagePulse = Mathf.Max(0f, damagePulse - dt * 1.8f);
        heartbeatPulse = Mathf.Max(0f, heartbeatPulse - dt * 4f);

        float lowIntensity = GetLowHealthIntensity();
        if (lowIntensity <= 0f)
        {
            heartbeatTimer = 0f;
            return;
        }

        heartbeatTimer -= dt;
        if (heartbeatTimer <= 0f)
        {
            // The lower the health, the faster the heartbeat.
            heartbeatTimer = Mathf.Lerp(1.0f, 0.55f, lowIntensity);
            heartbeatPulse = 1f;
            Play(heartbeatClip, Mathf.Lerp(0.4f, 0.9f, lowIntensity));
        }
    }

    private void OnGUI()
    {
        if (Event.current.type != EventType.Repaint || vignetteTexture == null)
            return;

        float lowIntensity = GetLowHealthIntensity();
        float lowAlpha = 0f;
        if (lowIntensity > 0f)
        {
            float baseAlpha = 0.15f + 0.2f * lowIntensity;
            float beat = heartbeatPulse * (0.15f + 0.2f * lowIntensity);
            lowAlpha = baseAlpha + beat;
        }

        float alpha = Mathf.Clamp(Mathf.Max(damagePulse, lowAlpha), 0f, 0.85f);
        if (alpha <= 0.01f)
            return;

        Color previousColor = GUI.color;
        int previousDepth = GUI.depth;

        GUI.depth = -1000; // draw above the other OnGUI elements
        GUI.color = new Color(0.9f, 0.03f, 0.03f, alpha);
        GUI.DrawTexture(
            new Rect(0f, 0f, Screen.width, Screen.height),
            vignetteTexture,
            ScaleMode.StretchToFill,
            true);

        GUI.color = previousColor;
        GUI.depth = previousDepth;
    }

    // -------------------------------------------------------------------- helpers

    /// <summary>0 = healthy, up to 1 = almost dead.</summary>
    private float GetLowHealthIntensity()
    {
        if (!hasLocalPlayer || currentHealth <= 0)
            return 0f;

        float ratio = (float)currentHealth / maximumHealth;
        if (ratio > LowHealthThreshold)
            return 0f;

        return Mathf.Clamp01(1f - ratio / LowHealthThreshold);
    }

    private void Play(AudioClip clip, float volume)
    {
        if (clip != null && audioSource != null)
            audioSource.PlayOneShot(clip, volume);
    }

    private static Texture2D CreateVignetteTexture()
    {
        const int size = 128;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };

        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f;
                float dy = (y + 0.5f) / size * 2f - 1f;
                float distance = Mathf.Sqrt(dx * dx + dy * dy) / 1.4142135f;
                float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.35f, 1f, distance));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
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

    private static float Tone(float frequency, float t)
    {
        return Mathf.Sin(2f * Mathf.PI * frequency * t);
    }

    // Short, crisp tick.
    private static AudioClip SynthHit(int rate)
    {
        System.Random rng = new System.Random(1);
        return Synth("HitConfirm", 0.07f, rate, t =>
        {
            float env = Mathf.Exp(-t * 70f);
            float noise = t < 0.004f ? ((float)rng.NextDouble() * 2f - 1f) * 0.5f : 0f;
            return (Tone(1900f, t) * 0.6f + Tone(3800f, t) * 0.2f + noise) * env;
        });
    }

    // Two rising tones plus a low thump: clearly different from the hit tick.
    private static AudioClip SynthKill(int rate)
    {
        return Synth("KillConfirm", 0.38f, rate, t =>
        {
            float thump = Tone(90f, t) * Mathf.Exp(-t * 18f) * 0.7f;

            float first = t < 0.11f ? Tone(740f, t) * Mathf.Exp(-t * 14f) : 0f;
            float t2 = t - 0.11f;
            float second = t2 >= 0f ? Tone(1110f, t2) * Mathf.Exp(-t2 * 9f) : 0f;

            return thump + (first + second) * 0.55f;
        });
    }

    // Dull downward-sweeping thud with a little grit.
    private static AudioClip SynthDamage(int rate)
    {
        System.Random rng = new System.Random(2);
        return Synth("DamageTaken", 0.2f, rate, t =>
        {
            float phase = 2f * Mathf.PI * (190f * t - 330f * t * t);
            float body = Mathf.Sin(phase) * Mathf.Exp(-t * 16f);
            float grit = ((float)rng.NextDouble() * 2f - 1f) * Mathf.Exp(-t * 55f) * 0.3f;
            return body * 0.85f + grit;
        });
    }

    // Classic "lub-dub".
    private static AudioClip SynthHeartbeat(int rate)
    {
        return Synth("Heartbeat", 0.45f, rate, t =>
        {
            float lub = Tone(55f, t) * Mathf.Exp(-t * 28f);
            float t2 = t - 0.18f;
            float dub = t2 >= 0f ? Tone(48f, t2) * Mathf.Exp(-t2 * 32f) * 0.8f : 0f;
            return (lub + dub) * 0.9f;
        });
    }
}
