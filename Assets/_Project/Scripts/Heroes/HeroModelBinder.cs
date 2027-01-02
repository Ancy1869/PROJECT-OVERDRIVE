using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Puts the 3D model of the player's hero onto the player. Added automatically by PlayerAbilities
/// (no prefab change needed). As long as a hero has NO model the grey/team-colored capsule stays,
/// so the game keeps working while the art is not finished.
///
/// Where the art goes (all optional, found by name, no code change when they arrive):
///   Resources/Heroes/[Hero]/Model        third-person body prefab (feet at its origin, Humanoid rig)
///   Resources/Heroes/[Hero]/Arms         first-person arms prefab (only the owner sees it)
///   Resources/Heroes/[Hero]/Controller   (optional) Animator controller for the body
///   Resources/Heroes/[Hero]/ArmsController (optional) Animator controller for the arms
///   Resources/Heroes/HeroLocomotion      shared body controller (Build Hero Animator Controllers)
///   Resources/Heroes/HeroArms            shared arms controller (Build Hero Animator Controllers)
/// [Hero] is the hero name with a capital first letter, e.g. Cardtrick.
///
/// Material convention for the model: material slots whose name starts with "TeamColor" are tinted
/// in the team color (so friend and foe can be told apart); everything else keeps its look.
/// </summary>
[DisallowMultipleComponent]
public sealed class HeroModelBinder : MonoBehaviour
{
    /// <summary>The player object's pivot is the capsule center, the feet are 1 m below it.</summary>
    private const float FeetOffset = -1f;

    private NetworkObject networkObject;
    private NetworkPlayerHealth health;

    private int boundHeroId = -1;
    private int appliedTeam = -999;

    private GameObject modelInstance;
    private GameObject armsInstance;
    private bool armsResolved;
    private HeroAnimatorDriver bodyDriver;
    private HeroAnimatorDriver armsDriver;

    private void Awake()
    {
        networkObject = GetComponent<NetworkObject>();
        health = GetComponent<NetworkPlayerHealth>();
    }

    private void Update()
    {
        if (networkObject == null || health == null || !networkObject.IsSpawned || !health.HeroApplied)
            return;

        if (health.HeroId != boundHeroId)
            Bind(health.HeroId);

        if (modelInstance != null && health.Team != appliedTeam)
            ApplyTeamTint();

        // The first-person arms hang on the camera, which is created a moment after the player.
        if (!armsResolved && (networkObject.IsOwner && !TrainingDummy.Is(this)) && boundHeroId >= 0)
            TryAttachArms();
    }

    private void OnDestroy()
    {
        if (modelInstance != null)
            Destroy(modelInstance);

        if (armsInstance != null)
            Destroy(armsInstance);
    }

    // ------------------------------------------------------------------ events

    public void NotifyFire()
    {
        if (bodyDriver != null) bodyDriver.TriggerFire();
        if (armsDriver != null) armsDriver.TriggerFire();
    }

    public void NotifyReload()
    {
        if (bodyDriver != null) bodyDriver.TriggerReload();
        if (armsDriver != null) armsDriver.TriggerReload();
    }

    public void NotifyAbility(int slot)
    {
        if (bodyDriver != null) bodyDriver.TriggerAbility(slot);
        if (armsDriver != null) armsDriver.TriggerAbility(slot);
    }

    // ------------------------------------------------------------------ binding

    private void Bind(int heroId)
    {
        boundHeroId = heroId;
        appliedTeam = -999;

        if (modelInstance != null)
            Destroy(modelInstance);

        modelInstance = null;
        bodyDriver = null;

        HeroDefinition hero = HeroCatalog.Get(heroId);
        string folder = "Heroes/" + hero.ResourceFolder;

        GameObject modelPrefab = Resources.Load<GameObject>(folder + "/Model");
        if (modelPrefab == null)
            return; // no art yet: the capsule stays

        modelInstance = Instantiate(modelPrefab, transform);
        modelInstance.name = "Hero Model";
        modelInstance.transform.localPosition = new Vector3(0f, FeetOffset, 0f);
        modelInstance.transform.localRotation = Quaternion.identity;
        modelInstance.AddComponent<HeroModelRoot>();

        // Hits are checked against the player's capsule. Colliders on the model would only get in
        // the way of the character controller and of shots.
        foreach (Collider modelCollider in modelInstance.GetComponentsInChildren<Collider>(true))
            DestroyImmediate(modelCollider);

        // The placeholder capsule is hidden as soon as the real model exists.
        foreach (Renderer placeholder in GetComponentsInChildren<Renderer>(true))
        {
            if (placeholder.GetComponentInParent<HeroModelRoot>() == null)
                placeholder.enabled = false;
        }

        // Own body: not drawn into the own camera (the head would block the view), but it still
        // casts a shadow so you see yourself on the ground.
        if ((networkObject.IsOwner && !TrainingDummy.Is(this)))
        {
            foreach (Renderer bodyRenderer in modelInstance.GetComponentsInChildren<Renderer>(true))
                bodyRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
        }

        Animator animator = modelInstance.GetComponentInChildren<Animator>(true);
        if (animator != null)
        {
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            RuntimeAnimatorController controller = Resources.Load<RuntimeAnimatorController>(folder + "/Controller");
            if (controller == null && animator.runtimeAnimatorController == null)
                controller = Resources.Load<RuntimeAnimatorController>("Heroes/HeroLocomotion");

            if (controller != null)
                animator.runtimeAnimatorController = controller;

            bodyDriver = modelInstance.AddComponent<HeroAnimatorDriver>();
            bodyDriver.Initialize(transform, animator);
        }
        else
        {
            Debug.LogWarning("Hero model '" + hero.Name + "' has no Animator: it will be shown without animation.");
        }
    }

    private void TryAttachArms()
    {
        if (!(networkObject.IsOwner && !TrainingDummy.Is(this)) || boundHeroId < 0)
            return;

        Camera view = Camera.main;
        if (view == null)
            return;

        HeroDefinition hero = HeroCatalog.Get(boundHeroId);
        string folder = "Heroes/" + hero.ResourceFolder;

        // Decide once per hero: either the arms exist and get attached, or there is nothing to do.
        armsResolved = true;

        GameObject armsPrefab = Resources.Load<GameObject>(folder + "/Arms");
        if (armsPrefab == null)
            return;

        armsInstance = Instantiate(armsPrefab, view.transform);
        armsInstance.name = "Hero Arms";
        armsInstance.transform.localPosition = Vector3.zero;
        armsInstance.transform.localRotation = Quaternion.identity;

        foreach (Collider armsCollider in armsInstance.GetComponentsInChildren<Collider>(true))
            DestroyImmediate(armsCollider);

        Animator animator = armsInstance.GetComponentInChildren<Animator>(true);
        if (animator == null)
            return;

        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        RuntimeAnimatorController controller = Resources.Load<RuntimeAnimatorController>(folder + "/ArmsController");
        if (controller == null && animator.runtimeAnimatorController == null)
            controller = Resources.Load<RuntimeAnimatorController>("Heroes/HeroArms");

        if (controller != null)
            animator.runtimeAnimatorController = controller;

        armsDriver = armsInstance.AddComponent<HeroAnimatorDriver>();
        armsDriver.Initialize(transform, animator);
    }

    private void ApplyTeamTint()
    {
        appliedTeam = health.Team;
        if (appliedTeam < 0)
            return;

        Color teamColor = MatchManager.GetTeamColor(appliedTeam);

        foreach (Renderer modelRenderer in modelInstance.GetComponentsInChildren<Renderer>(true))
        {
            Material[] materials = modelRenderer.materials; // instances, so shared assets stay untouched
            bool changed = false;

            for (int i = 0; i < materials.Length; i++)
            {
                if (materials[i] != null && materials[i].name.StartsWith("TeamColor"))
                {
                    materials[i].color = teamColor;
                    changed = true;
                }
            }

            if (changed)
                modelRenderer.materials = materials;
        }
    }
}
