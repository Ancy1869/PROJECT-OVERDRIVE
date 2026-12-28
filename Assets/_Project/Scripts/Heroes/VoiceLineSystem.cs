using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Plays hero voice lines. Self-bootstrapping local module (like CombatFeedback), no scene setup.
///
///  - The text of every line comes from the hero (HeroCatalog / VoiceLineSet) and is ALWAYS shown as
///    a subtitle, so the lines are readable even before any audio exists.
///  - Audio is optional: drop a clip at
///        Assets/_Project/Resources/Voice/[Hero]/[Event]_[Number].wav   (or .mp3 / .ogg)
///    e.g. Resources/Voice/Cardtrick/Kill_1.wav, Kill_2.wav, ... Ability0_1.wav, Ultimate_1.wav.
///    [Number] counts from 1 in the order of the lines in HeroCatalog. Clips are found by name,
///    no code change is needed when the recordings arrive.
///  - Own lines play flat (2D), lines of other players play from where they stand and are only
///    heard / shown within a certain distance.
///  - The server decides WHEN a hero speaks and WHICH variant (PlayerAbilities.ServerSay), so
///    everybody hears and reads the same line.
/// </summary>
public sealed class VoiceLineSystem : MonoBehaviour
{
    /// <summary>Other players' lines are only heard / shown within this distance (meters).</summary>
    private const float HearDistance = 35f;

    /// <summary>Subtitles can be switched off here (settings menu later).</summary>
    public static bool ShowSubtitles = true;

    private static VoiceLineSystem instance;

    private readonly Dictionary<string, AudioClip> clipCache = new Dictionary<string, AudioClip>();
    private AudioSource localSource;

    private string subtitleSpeaker = string.Empty;
    private string subtitleText = string.Empty;
    private Color subtitleColor = Color.white;
    private float subtitleUntil;
    private bool subtitleIsLocal;

    private GUIStyle subtitleStyle;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        // No sound or text on machines without graphics (dedicated server / tests).
        if (Application.isBatchMode || instance != null)
            return;

        GameObject host = new GameObject("VoiceLineSystem");
        DontDestroyOnLoad(host);
        instance = host.AddComponent<VoiceLineSystem>();
    }

    private void Awake()
    {
        localSource = gameObject.AddComponent<AudioSource>();
        localSource.playOnAwake = false;
        localSource.spatialBlend = 0f;
    }

    // ------------------------------------------------------------------ public API

    /// <summary>Higher = more important. Low priority lines (kills) never interrupt a running line.</summary>
    public static int GetPriority(VoiceEvent voiceEvent)
    {
        switch (voiceEvent)
        {
            case VoiceEvent.Kill:
                return 1;
            case VoiceEvent.Ace:
            case VoiceEvent.Ultimate:
            case VoiceEvent.UltimateWin:
                return 3;
            default:
                return 2;
        }
    }

    /// <summary>How long a line is shown / blocks the next one when there is no audio clip.</summary>
    public static float EstimateSeconds(string text)
    {
        if (string.IsNullOrEmpty(text))
            return 1.5f;

        return Mathf.Clamp(text.Length * 0.06f, 1.6f, 6f);
    }

    /// <summary>
    /// Plays one variant of an event of a hero. <paramref name="isLocal"/> = the speaker is the
    /// local player (flat sound, always shown). Unknown heroes / events / variants are ignored.
    /// </summary>
    public static void Play(int heroId, VoiceEvent voiceEvent, int variant, Vector3 position, bool isLocal)
    {
        if (instance == null)
            return;

        HeroDefinition hero = HeroCatalog.Get(heroId);
        if (hero.Voice == null)
            return;

        string[] variants = hero.Voice.Get(voiceEvent);
        if (variants.Length == 0)
            return;

        if (variant < 0 || variant >= variants.Length)
            variant = 0;

        instance.PlayInternal(hero, voiceEvent, variant, variants[variant], position, isLocal);
    }

    /// <summary>Local only: the hero line for locking in the agent select.</summary>
    public static void PlayPick(int heroId)
    {
        HeroDefinition hero = HeroCatalog.Get(heroId);
        if (hero.Voice == null)
            return;

        string[] variants = hero.Voice.Get(VoiceEvent.Pick);
        if (variants.Length == 0)
            return;

        Play(heroId, VoiceEvent.Pick, Random.Range(0, variants.Length), Vector3.zero, true);
    }

    // ------------------------------------------------------------------- internals

    private void PlayInternal(HeroDefinition hero, VoiceEvent voiceEvent, int variant, string text, Vector3 position, bool isLocal)
    {
        bool audible = isLocal;
        if (!isLocal)
        {
            Camera listener = Camera.main;
            audible = listener != null
                && Vector3.Distance(listener.transform.position, position) <= HearDistance;
        }

        if (!audible)
            return;

        AudioClip clip = LoadClip(hero, voiceEvent, variant);
        float seconds = clip != null ? clip.length : EstimateSeconds(text);

        if (clip != null)
        {
            if (isLocal)
            {
                localSource.Stop();
                localSource.PlayOneShot(clip, 1f);
            }
            else
            {
                AudioSource.PlayClipAtPoint(clip, position, 1f);
            }
        }

        if (!ShowSubtitles)
            return;

        // The own line is more important than the chatter of others.
        if (!isLocal && subtitleIsLocal && Time.time < subtitleUntil)
            return;

        subtitleSpeaker = hero.Name;
        subtitleText = text;
        subtitleColor = hero.AccentColor;
        subtitleUntil = Time.time + Mathf.Max(1.6f, seconds) + 0.3f;
        subtitleIsLocal = isLocal;
    }

    private AudioClip LoadClip(HeroDefinition hero, VoiceEvent voiceEvent, int variant)
    {
        string path = "Voice/" + hero.ResourceFolder + "/" + voiceEvent + "_" + (variant + 1);

        if (clipCache.TryGetValue(path, out AudioClip cached))
            return cached;

        AudioClip clip = Resources.Load<AudioClip>(path); // null when no recording exists yet
        clipCache[path] = clip;
        return clip;
    }

    private void OnGUI()
    {
        if (Time.time >= subtitleUntil || string.IsNullOrEmpty(subtitleText))
            return;

        if (subtitleStyle == null)
        {
            subtitleStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold,
                richText = true,
                wordWrap = true
            };
        }

        float ui = Mathf.Clamp(Screen.height / 720f, 0.7f, 2f);
        subtitleStyle.fontSize = Mathf.RoundToInt(20f * ui);

        float width = Mathf.Min(Screen.width * 0.7f, 900f * ui);
        Rect area = new Rect((Screen.width - width) * 0.5f, Screen.height * 0.76f, width, 36f * ui);

        string speakerHex = ColorUtility.ToHtmlStringRGB(subtitleColor);
        string line = "<color=#" + speakerHex + ">" + subtitleSpeaker + "</color>   \"" + subtitleText + "\"";

        // Dark backdrop keeps the text readable on any map.
        Color previous = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.45f);
        GUI.DrawTexture(new Rect(area.x - 12f * ui, area.y - 2f * ui, area.width + 24f * ui, area.height + 4f * ui), Texture2D.whiteTexture);
        GUI.color = previous;

        GUI.Label(area, line, subtitleStyle);
    }
}
