using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Feeds an Animator (third-person body or first-person arms) with what the player is doing.
/// Nothing is networked here: every machine reads the replicated position / rotation of the player
/// and the replicated weapon state, so the animation looks right for everybody without
/// NetworkAnimator.
///
/// Animator parameters (all optional - a parameter that does not exist is simply skipped):
///   float MoveX, MoveZ   local-space move direction, -1..1 (strafe / forward-back)
///   float Speed          0..1 how fast the player runs
///   bool  Grounded       standing on something
///   int   WeaponSlot     0 = primary, 1 = secondary weapon
///   int   AbilitySlot    slot of the last used ability (0-2, 3 = ultimate)
///   trigger Jump, Fire, Reload, Ability, Equip
/// The controller can be generated with Tools > PROJECT OVERDRIVE > Build Hero Animator Controllers.
/// </summary>
public sealed class HeroAnimatorDriver : MonoBehaviour
{
    /// <summary>Move speed that counts as "full speed" for the blend values.</summary>
    private const float ReferenceSpeed = 6f;

    public const string MoveXParameter = "MoveX";
    public const string MoveZParameter = "MoveZ";
    public const string SpeedParameter = "Speed";
    public const string GroundedParameter = "Grounded";
    public const string WeaponSlotParameter = "WeaponSlot";
    public const string AbilitySlotParameter = "AbilitySlot";
    public const string JumpTrigger = "Jump";
    public const string FireTrigger = "Fire";
    public const string ReloadTrigger = "Reload";
    public const string AbilityTrigger = "Ability";
    public const string EquipTrigger = "Equip";

    private readonly HashSet<string> parameters = new HashSet<string>();

    private Animator animator;
    private Transform body;
    private NetworkHitscanWeapon weapon;

    private Vector3 lastPosition;
    private Vector3 smoothedVelocity;
    private bool grounded = true;
    private int lastWeaponSlot = -1;

    /// <summary>bodyRoot = the player object (position / rotation source).</summary>
    public void Initialize(Transform bodyRoot, Animator targetAnimator)
    {
        body = bodyRoot;
        animator = targetAnimator;
        weapon = bodyRoot != null ? bodyRoot.GetComponent<NetworkHitscanWeapon>() : null;
        lastPosition = bodyRoot != null ? bodyRoot.position : Vector3.zero;
        smoothedVelocity = Vector3.zero;
        lastWeaponSlot = -1;

        parameters.Clear();
        if (animator != null && animator.runtimeAnimatorController != null)
        {
            foreach (AnimatorControllerParameter parameter in animator.parameters)
                parameters.Add(parameter.name);
        }
    }

    // ------------------------------------------------------------- events from the game

    public void TriggerFire()
    {
        SetTrigger(FireTrigger);
    }

    public void TriggerReload()
    {
        SetTrigger(ReloadTrigger);
    }

    public void TriggerAbility(int slot)
    {
        SetInt(AbilitySlotParameter, slot);
        SetTrigger(AbilityTrigger);
    }

    // ------------------------------------------------------------------- per frame

    private void Update()
    {
        if (animator == null || body == null || animator.runtimeAnimatorController == null)
            return;

        float deltaTime = Time.deltaTime;
        if (deltaTime < 0.0001f)
            return;

        // Velocity from the position change: works the same for the own player (moved by its
        // controller) and for remote players (moved by the interpolating NetworkTransform).
        Vector3 velocity = (body.position - lastPosition) / deltaTime;
        lastPosition = body.position;

        // A teleport (Shadow Shuffle, arena) is not running: ignore the spike.
        if (velocity.magnitude > 40f)
            velocity = Vector3.zero;

        smoothedVelocity = Vector3.Lerp(smoothedVelocity, velocity, 1f - Mathf.Exp(-12f * deltaTime));

        Vector3 flat = new Vector3(smoothedVelocity.x, 0f, smoothedVelocity.z);
        Vector3 local = Quaternion.Inverse(Quaternion.Euler(0f, body.eulerAngles.y, 0f)) * flat;

        SetFloat(MoveXParameter, Mathf.Clamp(local.x / ReferenceSpeed, -1f, 1f));
        SetFloat(MoveZParameter, Mathf.Clamp(local.z / ReferenceSpeed, -1f, 1f));
        SetFloat(SpeedParameter, Mathf.Clamp01(flat.magnitude / ReferenceSpeed));

        // The ray starts inside the player's own capsule, which a ray ignores.
        bool groundedNow = Physics.Raycast(
            body.position,
            Vector3.down,
            1.25f,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        if (grounded && !groundedNow && smoothedVelocity.y > 1.5f)
            SetTrigger(JumpTrigger);

        grounded = groundedNow;
        SetBool(GroundedParameter, grounded);

        if (weapon != null && weapon.IsSpawned)
        {
            int slot = weapon.ActiveWeaponSlot;
            SetInt(WeaponSlotParameter, slot);

            if (lastWeaponSlot >= 0 && slot != lastWeaponSlot)
                SetTrigger(EquipTrigger);

            lastWeaponSlot = slot;
        }
    }

    // ----------------------------------------------------------------------- helpers

    private void SetFloat(string name, float value)
    {
        if (parameters.Contains(name))
            animator.SetFloat(name, value);
    }

    private void SetBool(string name, bool value)
    {
        if (parameters.Contains(name))
            animator.SetBool(name, value);
    }

    private void SetInt(string name, int value)
    {
        if (parameters.Contains(name))
            animator.SetInteger(name, value);
    }

    private void SetTrigger(string name)
    {
        if (parameters.Contains(name))
            animator.SetTrigger(name);
    }
}
