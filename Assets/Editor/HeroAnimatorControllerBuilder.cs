using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// Builds the two shared Animator controllers for hero models, so nobody has to click them
/// together by hand:
///
///   Assets/_Project/Resources/Heroes/HeroLocomotion.controller   third-person body
///       base layer : Locomotion blend tree (MoveX / MoveZ), Jump, Air
///       Actions layer (upper body only): Fire, Reload, Ability, Equip
///   Assets/_Project/Resources/Heroes/HeroArms.controller          first-person arms
///       Idle, Fire, Reload, Ability, Equip
///
/// Animation clips are taken from Assets/_Project/Animations (any .anim or model/FBX with clips,
/// e.g. Mixamo downloads, in any subfolder), matched by name:
///   idle / forward-run-walk / back / left / right, fall-air, jump, fire-shoot, reload,
///   ability-cast-throw, equip-draw-switch.
/// What is not found is left empty and listed in the console, so it can be dragged in by hand in
/// the Animator window. Run it again after adding clips (it rebuilds both controllers).
/// The runtime side (parameters) is HeroAnimatorDriver.
/// </summary>
public static class HeroAnimatorControllerBuilder
{
    private const string OutputFolder = "Assets/_Project/Resources/Heroes";
    private const string ClipFolder = "Assets/_Project/Animations";

    [MenuItem("Tools/PROJECT OVERDRIVE/Build Hero Animator Controllers")]
    public static void Build()
    {
        EnsureFolder(OutputFolder);
        EnsureFolder(ClipFolder);

        List<AnimationClip> clips = FindClips(ClipFolder);
        List<string> report = new List<string>();

        BuildBodyController(clips, report);
        BuildArmsController(clips, report);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log(
            "Hero Animator Controllers built (" + clips.Count + " clips found in " + ClipFolder + ").\n"
            + string.Join("\n", report));
    }

    // ------------------------------------------------------------------ body

    private static void BuildBodyController(List<AnimationClip> clips, List<string> report)
    {
        string path = OutputFolder + "/HeroLocomotion.controller";
        AssetDatabase.DeleteAsset(path);
        AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(path);

        AddBodyParameters(controller);

        AnimatorStateMachine baseMachine = controller.layers[0].stateMachine;

        // --- locomotion blend tree (forward / back / left / right around idle)
        AnimationClip idle = Find(clips, "Body idle", report, "idle", "stand");
        AnimationClip forward = Find(clips, "Body forward", report, "forward", "fwd", "run", "jog", "walk");
        AnimationClip back = Find(clips, "Body back", report, "backward", "back");
        AnimationClip left = Find(clips, "Body left", report, "strafe left", "left");
        AnimationClip right = Find(clips, "Body right", report, "strafe right", "right");

        BlendTree tree;
        AnimatorState locomotion = controller.CreateBlendTreeInController("Locomotion", out tree, 0);
        tree.blendType = BlendTreeType.FreeformDirectional2D;
        tree.blendParameter = HeroAnimatorDriver.MoveXParameter;
        tree.blendParameterY = HeroAnimatorDriver.MoveZParameter;
        tree.useAutomaticThresholds = false;

        // Missing directions fall back to the forward clip so the body at least moves its legs.
        tree.AddChild(idle, new Vector2(0f, 0f));
        tree.AddChild(forward, new Vector2(0f, 1f));
        tree.AddChild(back != null ? back : forward, new Vector2(0f, -1f));
        tree.AddChild(left != null ? left : forward, new Vector2(-1f, 0f));
        tree.AddChild(right != null ? right : forward, new Vector2(1f, 0f));

        // --- air and jump
        AnimatorState air = baseMachine.AddState("Air");
        air.motion = Find(clips, "Body air", report, "fall", "air", "jump loop", "jump");

        AnimatorState jump = baseMachine.AddState("Jump");
        jump.motion = Find(clips, "Body jump", report, "jump start", "jump", "leap");

        AnimatorStateTransition toAir = locomotion.AddTransition(air);
        toAir.AddCondition(AnimatorConditionMode.IfNot, 0f, HeroAnimatorDriver.GroundedParameter);
        toAir.hasExitTime = false;
        toAir.duration = 0.1f;

        AnimatorStateTransition toGround = air.AddTransition(locomotion);
        toGround.AddCondition(AnimatorConditionMode.If, 0f, HeroAnimatorDriver.GroundedParameter);
        toGround.hasExitTime = false;
        toGround.duration = 0.1f;

        AnimatorStateTransition anyToJump = baseMachine.AddAnyStateTransition(jump);
        anyToJump.AddCondition(AnimatorConditionMode.If, 0f, HeroAnimatorDriver.JumpTrigger);
        anyToJump.hasExitTime = false;
        anyToJump.duration = 0.05f;

        AnimatorStateTransition jumpToAir = jump.AddTransition(air);
        jumpToAir.hasExitTime = true;
        jumpToAir.exitTime = 0.9f;
        jumpToAir.duration = 0.1f;

        // --- actions on the upper body only (legs keep running while shooting / reloading)
        AvatarMask upperBody = CreateUpperBodyMask(OutputFolder + "/HeroUpperBody.mask");

        AnimatorControllerLayer actionsLayer = new AnimatorControllerLayer
        {
            name = "Actions",
            defaultWeight = 1f,
            avatarMask = upperBody,
            stateMachine = new AnimatorStateMachine
            {
                name = "Actions",
                hideFlags = HideFlags.HideInHierarchy
            }
        };

        AssetDatabase.AddObjectToAsset(actionsLayer.stateMachine, controller);
        controller.AddLayer(actionsLayer);

        AnimatorStateMachine actions = actionsLayer.stateMachine;
        AnimatorState empty = actions.AddState("Empty");
        actions.defaultState = empty;

        AddActionState(actions, empty, "Fire", HeroAnimatorDriver.FireTrigger,
            Find(clips, "Body fire", report, "fire", "shoot", "shot", "attack"));
        AddActionState(actions, empty, "Reload", HeroAnimatorDriver.ReloadTrigger,
            Find(clips, "Body reload", report, "reload"));
        AddActionState(actions, empty, "Ability", HeroAnimatorDriver.AbilityTrigger,
            Find(clips, "Body ability", report, "ability", "cast", "throw", "skill"));
        AddActionState(actions, empty, "Equip", HeroAnimatorDriver.EquipTrigger,
            Find(clips, "Body equip", report, "equip", "draw", "switch"));

        EditorUtility.SetDirty(controller);
    }

    private static void AddBodyParameters(AnimatorController controller)
    {
        controller.AddParameter(HeroAnimatorDriver.MoveXParameter, AnimatorControllerParameterType.Float);
        controller.AddParameter(HeroAnimatorDriver.MoveZParameter, AnimatorControllerParameterType.Float);
        controller.AddParameter(HeroAnimatorDriver.SpeedParameter, AnimatorControllerParameterType.Float);
        controller.AddParameter(HeroAnimatorDriver.GroundedParameter, AnimatorControllerParameterType.Bool);
        controller.AddParameter(HeroAnimatorDriver.WeaponSlotParameter, AnimatorControllerParameterType.Int);
        controller.AddParameter(HeroAnimatorDriver.AbilitySlotParameter, AnimatorControllerParameterType.Int);
        controller.AddParameter(HeroAnimatorDriver.JumpTrigger, AnimatorControllerParameterType.Trigger);
        controller.AddParameter(HeroAnimatorDriver.FireTrigger, AnimatorControllerParameterType.Trigger);
        controller.AddParameter(HeroAnimatorDriver.ReloadTrigger, AnimatorControllerParameterType.Trigger);
        controller.AddParameter(HeroAnimatorDriver.AbilityTrigger, AnimatorControllerParameterType.Trigger);
        controller.AddParameter(HeroAnimatorDriver.EquipTrigger, AnimatorControllerParameterType.Trigger);

        // Grounded starts true, otherwise the body would begin in the air state.
        AnimatorControllerParameter[] parameters = controller.parameters;
        for (int i = 0; i < parameters.Length; i++)
        {
            if (parameters[i].name == HeroAnimatorDriver.GroundedParameter)
                parameters[i].defaultBool = true;
        }

        controller.parameters = parameters;
    }

    // ------------------------------------------------------------------- arms

    private static void BuildArmsController(List<AnimationClip> clips, List<string> report)
    {
        string path = OutputFolder + "/HeroArms.controller";
        AssetDatabase.DeleteAsset(path);
        AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(path);

        controller.AddParameter(HeroAnimatorDriver.SpeedParameter, AnimatorControllerParameterType.Float);
        controller.AddParameter(HeroAnimatorDriver.GroundedParameter, AnimatorControllerParameterType.Bool);
        controller.AddParameter(HeroAnimatorDriver.WeaponSlotParameter, AnimatorControllerParameterType.Int);
        controller.AddParameter(HeroAnimatorDriver.AbilitySlotParameter, AnimatorControllerParameterType.Int);
        controller.AddParameter(HeroAnimatorDriver.FireTrigger, AnimatorControllerParameterType.Trigger);
        controller.AddParameter(HeroAnimatorDriver.ReloadTrigger, AnimatorControllerParameterType.Trigger);
        controller.AddParameter(HeroAnimatorDriver.AbilityTrigger, AnimatorControllerParameterType.Trigger);
        controller.AddParameter(HeroAnimatorDriver.EquipTrigger, AnimatorControllerParameterType.Trigger);

        AnimatorStateMachine machine = controller.layers[0].stateMachine;

        AnimatorState idle = machine.AddState("Idle");
        idle.motion = Find(clips, "Arms idle", report, "arms idle", "idle");
        machine.defaultState = idle;

        AddActionState(machine, idle, "Fire", HeroAnimatorDriver.FireTrigger,
            Find(clips, "Arms fire", report, "arms fire", "fire", "shoot"));
        AddActionState(machine, idle, "Reload", HeroAnimatorDriver.ReloadTrigger,
            Find(clips, "Arms reload", report, "arms reload", "reload"));
        AddActionState(machine, idle, "Ability", HeroAnimatorDriver.AbilityTrigger,
            Find(clips, "Arms ability", report, "arms ability", "ability", "cast", "throw"));
        AddActionState(machine, idle, "Equip", HeroAnimatorDriver.EquipTrigger,
            Find(clips, "Arms equip", report, "arms equip", "equip", "draw"));

        EditorUtility.SetDirty(controller);
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>Any State -> action state on a trigger, back to the rest state when it is over.</summary>
    private static void AddActionState(
        AnimatorStateMachine machine,
        AnimatorState restState,
        string stateName,
        string triggerName,
        AnimationClip clip)
    {
        AnimatorState state = machine.AddState(stateName);
        state.motion = clip;

        AnimatorStateTransition enter = machine.AddAnyStateTransition(state);
        enter.AddCondition(AnimatorConditionMode.If, 0f, triggerName);
        enter.hasExitTime = false;
        enter.duration = 0.05f;
        enter.canTransitionToSelf = true; // fast fire restarts the animation

        AnimatorStateTransition exit = state.AddTransition(restState);
        exit.hasExitTime = true;
        exit.exitTime = 0.95f;
        exit.duration = 0.1f;
    }

    private static AvatarMask CreateUpperBodyMask(string path)
    {
        AssetDatabase.DeleteAsset(path);

        AvatarMask mask = new AvatarMask();
        foreach (AvatarMaskBodyPart part in System.Enum.GetValues(typeof(AvatarMaskBodyPart)))
        {
            if (part == AvatarMaskBodyPart.LastBodyPart)
                continue;

            bool upper = part == AvatarMaskBodyPart.Body
                || part == AvatarMaskBodyPart.Head
                || part == AvatarMaskBodyPart.LeftArm
                || part == AvatarMaskBodyPart.RightArm
                || part == AvatarMaskBodyPart.LeftFingers
                || part == AvatarMaskBodyPart.RightFingers
                || part == AvatarMaskBodyPart.LeftHandIK
                || part == AvatarMaskBodyPart.RightHandIK;

            mask.SetHumanoidBodyPartActive(part, upper);
        }

        AssetDatabase.CreateAsset(mask, path);
        return mask;
    }

    /// <summary>First clip whose name contains one of the keywords (earlier keywords win).</summary>
    private static AnimationClip Find(List<AnimationClip> clips, string label, List<string> report, params string[] keywords)
    {
        foreach (string keyword in keywords)
        {
            foreach (AnimationClip clip in clips)
            {
                if (clip.name.ToLowerInvariant().Contains(keyword))
                {
                    report.Add("  " + label + ": " + clip.name);
                    return clip;
                }
            }
        }

        report.Add("  " + label + ": MISSING (assign by hand in the Animator window)");
        return null;
    }

    private static List<AnimationClip> FindClips(string folder)
    {
        List<AnimationClip> result = new List<AnimationClip>();
        HashSet<string> seenPaths = new HashSet<string>();

        // .anim files and models (FBX) that carry clips.
        List<string> guids = new List<string>();
        guids.AddRange(AssetDatabase.FindAssets("t:AnimationClip", new[] { folder }));
        guids.AddRange(AssetDatabase.FindAssets("t:Model", new[] { folder }));

        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!seenPaths.Add(path))
                continue;

            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                AnimationClip clip = asset as AnimationClip;

                // Models contain hidden "__preview__" clips next to the real ones.
                if (clip != null && !clip.name.StartsWith("__preview__"))
                    result.Add(clip);
            }
        }

        return result;
    }

    private static void EnsureFolder(string folder)
    {
        if (AssetDatabase.IsValidFolder(folder))
            return;

        string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
    }
}
