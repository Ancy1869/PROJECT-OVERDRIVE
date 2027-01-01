using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// The look of the game (branch "visuals"): sun, sky, fog, post processing, camera quality and
/// the map skin. Creates itself at start, needs no editor setup and touches no gameplay.
/// Only active in scenes that contain one of the maps.
/// </summary>
public sealed class VisualDirector : MonoBehaviour
{
    private static readonly string[] MapRoots = { "Skirmish Map", "Foundry Map", "Harbor Map", "Citadel Map" };

    private VolumeProfile profile;
    private Material sky;
    private Camera styledCamera;
    private float nextMapCheck;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        if (Application.isBatchMode)
            return;

        GameObject holder = new GameObject("Visual Director");
        DontDestroyOnLoad(holder);
        holder.AddComponent<VisualDirector>();
    }

    private void LateUpdate()
    {
        // The map can appear at any time (scene change, Foundry is built after connecting).
        if (Time.unscaledTime >= nextMapCheck)
        {
            nextMapCheck = Time.unscaledTime + 0.25f;

            foreach (string rootName in MapRoots)
            {
                GameObject map = GameObject.Find(rootName); // active objects only
                if (map != null && map.GetComponent<MapSkin>() == null)
                {
                    map.AddComponent<MapSkin>();
                    ApplyEnvironment();
                }
            }
        }

        // Player, death and spectator cameras are created at runtime.
        Camera view = Camera.main;
        if (view != null && view != styledCamera)
        {
            styledCamera = view;
            UniversalAdditionalCameraData data = view.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            data.antialiasingQuality = AntialiasingQuality.High;
        }
    }

    private void ApplyEnvironment()
    {
        // Low warm sun with long soft shadows against a cool ambient light.
        foreach (Light light in FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if (light.type != LightType.Directional)
                continue;

            light.color = new Color(1f, 0.9f, 0.76f);
            light.intensity = 1.35f;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = 0.8f;
            light.transform.rotation = Quaternion.Euler(42f, -35f, 0f);
            RenderSettings.sun = light;
        }

        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.48f, 0.58f, 0.75f);
        RenderSettings.ambientEquatorColor = new Color(0.34f, 0.34f, 0.4f);
        RenderSettings.ambientGroundColor = new Color(0.16f, 0.13f, 0.12f);

        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = new Color(0.55f, 0.62f, 0.76f);
        RenderSettings.fogStartDistance = 35f;
        RenderSettings.fogEndDistance = 190f;

        Material current = RenderSettings.skybox;
        if (current != null && current != sky && current.HasProperty("_SkyTint"))
        {
            if (sky != null)
                Destroy(sky);

            sky = new Material(current);
            sky.SetColor("_SkyTint", new Color(0.42f, 0.5f, 0.72f));
            sky.SetColor("_GroundColor", new Color(0.32f, 0.3f, 0.32f));
            sky.SetFloat("_AtmosphereThickness", 0.85f);
            sky.SetFloat("_Exposure", 1.15f);
            RenderSettings.skybox = sky;
        }

        DynamicGI.UpdateEnvironment();
        EnsurePostProcessing();
    }

    private void EnsurePostProcessing()
    {
        if (profile != null)
            return;

        profile = ScriptableObject.CreateInstance<VolumeProfile>();

        Tonemapping tonemapping = profile.Add<Tonemapping>(true);
        tonemapping.mode.value = TonemappingMode.Neutral;

        Bloom bloom = profile.Add<Bloom>(true);
        bloom.threshold.value = 1.05f;
        bloom.intensity.value = 0.7f;
        bloom.scatter.value = 0.65f;

        ColorAdjustments color = profile.Add<ColorAdjustments>(true);
        color.postExposure.value = 0.12f;
        color.contrast.value = 14f;
        color.saturation.value = 12f;

        Vignette vignette = profile.Add<Vignette>(true);
        vignette.intensity.value = 0.22f;
        vignette.smoothness.value = 0.45f;

        Volume volume = gameObject.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 10f;
        volume.sharedProfile = profile;
    }
}
