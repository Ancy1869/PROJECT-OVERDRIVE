using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// First-person movement for an NGO player object.
///
/// Movement is OWNER-AUTHORITATIVE: the owning client moves its own CharacterController
/// immediately (no round trip, so jumping and strafing feel instant) and the NetworkTransform
/// (AuthorityMode = Owner) replicates the result to the server and the other players.
/// Everything that matters for fairness (damage, health, abilities, economy, match flow) stays
/// server-authoritative. Cheat protection for movement (speed checks) can be added later.
/// Add this component to the Player prefab alongside NetworkObject and NetworkTransform.
/// </summary>
[RequireComponent(typeof(NetworkObject))]
[RequireComponent(typeof(NetworkTransform))]
[RequireComponent(typeof(CharacterController))]
public sealed class NetworkFirstPersonController : NetworkBehaviour
{
    [Header("Movement")]
    [SerializeField, Min(0f)] private float moveSpeed = 6f;
    [SerializeField, Min(0f)] private float jumpHeight = 1.4f;
    [SerializeField] private float gravity = -22f;

    [Header("Mouse")]
    [SerializeField, Min(0.001f)] private float mouseSensitivity = 0.08f;
    [SerializeField] private float minimumPitch = -85f;
    [SerializeField] private float maximumPitch = 85f;
    [SerializeField, Min(0.1f)] private float eyeHeight = 0.7f;

    private CharacterController characterController;
    private Camera localCamera;
    private AudioListener localAudioListener;
    private Renderer[] playerRenderers;
    private bool[] rendererWasEnabled;
    private Camera[] otherCameras;
    private bool[] otherCameraWasEnabled;
    private AudioListener[] otherAudioListeners;
    private bool[] otherAudioListenerWasEnabled;

    private NetworkPlayerHealth health;
    private PlayerAbilities abilities;
    private NetworkTransform networkTransform;

    private Vector2 moveInput;
    private bool jumpRequested;
    private float jumpBufferTimer;
    private float lastGroundedTime = -100f;
    private float verticalVelocity;
    private Vector3 impulseVelocity;
    private float localYaw;
    private float localPitch;
    private bool cursorLocked;
    private bool relockAfterMenu;

    // ---- pull (Shadow Shuffle): the owner is dragged to a point, ignoring input and gravity
    private Vector3 pullTarget;
    private float pullTimeLeft;
    private float pullSpeed;
    private int pullBlockedFrames;

    private GUIStyle hintStyle;

    // recoil: how far the view is pushed (x = up, y = right), on top of where the mouse aims
    private Vector2 viewKick;

    // ---- protection against falling out of the map (movement is simulated by the owner only,
    // so nobody else can catch a client whose floor was missing)
    private const float FallRescueDepth = 15f;
    private const float FloorSearchDepth = 60f;
    private Vector3 safePosition;
    private bool waitingForFloor;
    private float lastRescueTime = -100f;

    // Where the server spawned this player (xyz) and the look direction (w). The owner puts itself
    // there once more, so a client can never start at the prefab's position inside the map.
    private readonly NetworkVariable<Vector4> spawnPose = new NetworkVariable<Vector4>();
    private bool spawnPlaced;
    private float spawnWaitUntil;

    /// <summary>Walking speed before hero and buff multipliers (m/s).</summary>
    public float BaseMoveSpeed => moveSpeed;

    /// <summary>Owner side: horizontal speed of the last movement step (m/s). Used for weapon spread.</summary>
    public float PlanarSpeed { get; private set; }

    /// <summary>Owner side: true while the character is jumping, falling or being pulled.</summary>
    public bool IsAirborne { get; private set; }

    /// <summary>Owner side: true while a Shadow Shuffle pull is dragging the player.</summary>
    public bool IsPulling => pullTimeLeft > 0f;

    private void Awake()
    {
        characterController = GetComponent<CharacterController>();
        characterController.height = 2f;
        characterController.radius = 0.5f;
        characterController.center = Vector3.zero;
        characterController.stepOffset = 0.3f;
        characterController.slopeLimit = 45f;
        characterController.minMoveDistance = 0f;

        health = GetComponent<NetworkPlayerHealth>();
        abilities = GetComponent<PlayerAbilities>();
        networkTransform = GetComponent<NetworkTransform>();

        // Movement is owner-authoritative. A player prefab that still has the NetworkTransform on
        // "Server" authority would snap every client back to its spawn point (the host moves, the
        // clients do not), so the mode is enforced here, before the object spawns, on every machine.
        if (networkTransform != null && networkTransform.AuthorityMode != NetworkTransform.AuthorityModes.Owner)
        {
            Debug.LogWarning("PROJECT OVERDRIVE [Move]: the player prefab's NetworkTransform was not on Owner "
                + "authority. Fixed at runtime; run Tools > PROJECT OVERDRIVE > Rebuild Test Setup to fix the prefab itself.");
            networkTransform.AuthorityMode = NetworkTransform.AuthorityModes.Owner;
        }
    }

    /// <summary>The own player (a training dummy is owned by the host too, but is nobody's).</summary>
    private bool IsMine => IsOwner && !TrainingDummy.Is(this);

    public override void OnNetworkSpawn()
    {
        localYaw = transform.eulerAngles.y;

        if (IsMine)
        {
            safePosition = transform.position;
            spawnPlaced = false;
            spawnWaitUntil = Time.time + 1f;

            Debug.Log("PROJECT OVERDRIVE [Move]: own player spawned (client " + OwnerClientId + ", host: " + IsServer
                + ", authority: " + (networkTransform != null ? networkTransform.AuthorityMode.ToString() : "none")
                + ", controller enabled: " + (characterController != null && characterController.enabled) + ")");

            SetPlayerRenderersVisible(false);
            CreateLocalCamera();
            SetCursorLocked(true);
        }
    }

    public override void OnNetworkDespawn()
    {
        if (IsMine)
        {
            SetPlayerRenderersVisible(true);
            RestoreOtherCameras();
            SetCursorLocked(false);
        }
    }

    private void Update()
    {
        if (!IsSpawned || !IsMine)
            return;

        ReadLocalInput();

        if (!PlaceAtSpawn())
        {
            UpdateLocalCamera();
            return;
        }

        // The owner moves its own character right away. NetworkTransform (owner authority)
        // replicates the position and rotation to the server and to everybody else.
        SimulateMovement(Time.deltaTime);
        UpdateLocalCamera();
    }

    /// <summary>Server only: called right after spawning the player object.</summary>
    public void ServerSetSpawnPose(Vector3 position, float yaw)
    {
        if (IsServer)
            spawnPose.Value = new Vector4(position.x, position.y, position.z, yaw);
    }

    /// <summary>Owner: false while still waiting for the spawn position from the server.</summary>
    private bool PlaceAtSpawn()
    {
        if (spawnPlaced)
            return true;

        Vector4 pose = spawnPose.Value;
        if (pose == Vector4.zero)
        {
            // Scenes without a MatchManager never send one.
            if (MatchManager.Instance != null && Time.time < spawnWaitUntil)
                return false;

            spawnPlaced = true;
            return true;
        }

        spawnPlaced = true;
        TeleportTo(pose, true, pose.w);
        return true;
    }

    private void ReadLocalInput()
    {
        moveInput = Vector2.zero;

        if (Keyboard.current == null)
            return;

        // ESC opens the settings menu (SettingsMenu); the mouse stays free until it is closed.
        if (GameMenus.AnyOpen)
        {
            if (cursorLocked || Cursor.lockState == CursorLockMode.Locked)
                SetCursorLocked(false);

            relockAfterMenu = true;
            return;
        }

        if (relockAfterMenu)
        {
            relockAfterMenu = false;
            SetCursorLocked(true);
        }

        if (!cursorLocked && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            SetCursorLocked(true);
        else if (cursorLocked && Cursor.lockState != CursorLockMode.Locked
            && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            SetCursorLocked(true); // Unity dropped the lock (alt-tab to the other window): take it back

        if (!cursorLocked)
            return;

        if (Keyboard.current.wKey.isPressed) moveInput.y += 1f;
        if (Keyboard.current.sKey.isPressed) moveInput.y -= 1f;
        if (Keyboard.current.dKey.isPressed) moveInput.x += 1f;
        if (Keyboard.current.aKey.isPressed) moveInput.x -= 1f;
        moveInput = Vector2.ClampMagnitude(moveInput, 1f);

        if (Keyboard.current.spaceKey.wasPressedThisFrame)
            QueueJump();

        if (Mouse.current != null)
        {
            Vector2 mouseDelta = Mouse.current.delta.ReadValue();
            localYaw += mouseDelta.x * mouseSensitivity * GameSettings.Sensitivity;
            localPitch -= mouseDelta.y * mouseSensitivity * GameSettings.Sensitivity;
            localPitch = Mathf.Clamp(localPitch, minimumPitch, maximumPitch);
        }
    }

    /// <summary>
    /// Owner only (called through PlayerAbilities): a push such as a leap. The horizontal part
    /// fades out over time, the vertical part replaces the current vertical speed.
    /// </summary>
    public void AddImpulse(Vector3 horizontalVelocity, float upVelocity)
    {
        horizontalVelocity.y = 0f;
        impulseVelocity += horizontalVelocity;
        verticalVelocity = upVelocity;
        lastGroundedTime = -100f;
    }

    /// <summary>Owner only: stops a pull, e.g. letting go of a zipline.</summary>
    public void CancelPull() => pullTimeLeft = 0f;

    /// <summary>
    /// Owner only (called through PlayerAbilities): drags the player to a point in a short time
    /// (Shadow Shuffle). Input and gravity are ignored meanwhile; walls stop the pull because the
    /// CharacterController still collides.
    /// </summary>
    public void PullTo(Vector3 destination, float seconds)
    {
        if (characterController == null)
            return;

        pullTarget = destination;
        pullTimeLeft = Mathf.Max(0.05f, seconds);
        pullSpeed = Mathf.Max(1f, Vector3.Distance(transform.position, destination) / pullTimeLeft);
        pullBlockedFrames = 0;

        verticalVelocity = 0f;
        impulseVelocity = Vector3.zero;
    }

    private void SimulatePull(float deltaTime)
    {
        pullTimeLeft -= deltaTime;

        Vector3 toTarget = pullTarget - transform.position;
        float distance = toTarget.magnitude;

        // Arrived, or the time ran out (small grace period for frame hitches).
        if (distance < 0.25f || pullTimeLeft < -0.15f)
        {
            EndPull(toTarget);
            return;
        }

        Vector3 step = toTarget / distance * Mathf.Min(distance, pullSpeed * deltaTime * 1.15f);
        Vector3 before = transform.position;
        characterController.Move(step);

        // Stuck behind something solid: do not push against it for the whole pull.
        float moved = (transform.position - before).magnitude;
        if (moved < step.magnitude * 0.25f)
        {
            pullBlockedFrames++;
            if (pullBlockedFrames >= 3)
            {
                EndPull(toTarget);
                return;
            }
        }
        else
        {
            pullBlockedFrames = 0;
        }

        verticalVelocity = 0f;
        lastGroundedTime = Time.time;
        PlanarSpeed = pullSpeed;
        IsAirborne = true;
    }

    /// <summary>Is there any world geometry under the player? Other players do not count.</summary>
    private bool HasFloorBelow()
    {
        RaycastHit[] hits = Physics.RaycastAll(
            transform.position + Vector3.up * 0.5f, Vector3.down, FloorSearchDepth,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i].collider.GetComponentInParent<NetworkObject>() == null)
                return true;
        }

        return false;
    }

    private void EndPull(Vector3 lastDirection)
    {
        pullTimeLeft = 0f;
        pullBlockedFrames = 0;

        // A little forward momentum so the pull flows into normal movement instead of stopping dead.
        lastDirection.y = 0f;
        impulseVelocity = lastDirection.sqrMagnitude > 0.0001f ? lastDirection.normalized * 3f : Vector3.zero;
        verticalVelocity = 0f;
    }

    /// <summary>
    /// Owner only (called through PlayerAbilities): instantly moves the player, e.g. the trip into /
    /// out of the House of Cards arena. Other machines see a jump, not a slide.
    /// </summary>
    public void TeleportTo(Vector3 position, bool setYaw, float yaw)
    {
        if (characterController == null)
            return;

        safePosition = position;

        pullTimeLeft = 0f;

        // A CharacterController overrides transform.position changes unless it is switched off.
        characterController.enabled = false;
        transform.position = position;

        if (setYaw)
        {
            localYaw = yaw;
            localPitch = 0f;
        }

        transform.rotation = Quaternion.Euler(0f, localYaw, 0f);
        characterController.enabled = true;

        verticalVelocity = 0f;
        impulseVelocity = Vector3.zero;
        lastGroundedTime = -100f;

        // Owner-authoritative NetworkTransform: tell everybody this is a teleport (no interpolation).
        if (networkTransform != null && IsMine)
            networkTransform.Teleport(position, transform.rotation, transform.localScale);

        UpdateLocalCamera();
    }

    private void QueueJump()
    {
        jumpRequested = true;
        jumpBufferTimer = 0.15f;
    }

    private bool IsGroundedReliable()
    {
        if (characterController.isGrounded)
            return true;

        // isGrounded may briefly flicker false on flat ground.
        Vector3 origin = transform.position + Vector3.up * 0.05f;
        float groundDistance = characterController.height * 0.5f
            + characterController.skinWidth + 0.12f;
        return Physics.Raycast(origin, Vector3.down, groundDistance,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
    }

    private void SimulateMovement(float deltaTime)
    {
        if (characterController == null || !characterController.enabled)
            return;

        transform.rotation = Quaternion.Euler(0f, localYaw, 0f);

        // Being pulled by Shadow Shuffle: no walking, no gravity, until the pull is over.
        if (pullTimeLeft > 0f)
        {
            if (MatchManager.CombatAllowed)
            {
                SimulatePull(deltaTime);
                return;
            }

            pullTimeLeft = 0f; // round over / countdown: cancel the pull
        }

        bool floorBelow = characterController.isGrounded || HasFloorBelow();

        // Fell out of the map: far below the last solid ground, or a bit below it with nothing
        // underneath (= inside or under the floor).
        float drop = safePosition.y - transform.position.y;
        if (drop > FallRescueDepth || (drop > 0.6f && !floorBelow))
        {
            RescueFromFall();
            return;
        }

        // No ground anywhere below (the map is still loading on this machine): do not start falling.
        if (!floorBelow)
        {
            if (!waitingForFloor)
                Debug.LogWarning("PROJECT OVERDRIVE [Move]: no floor below " + transform.position + ", waiting.");

            waitingForFloor = true;
            verticalVelocity = 0f;
            return;
        }

        waitingForFloor = false;

        jumpBufferTimer = Mathf.Max(0f, jumpBufferTimer - deltaTime);
        bool grounded = IsGroundedReliable();
        if (grounded)
        {
            lastGroundedTime = Time.time;
            if (verticalVelocity < 0f)
                verticalVelocity = -2f;
        }

        // Brief input buffer and coyote window smooth out grounded-state flicker.
        bool canJump = Time.time - lastGroundedTime <= 0.12f;
        if (jumpRequested && jumpBufferTimer > 0f && canJump && (abilities == null || !abilities.IsRooted))
        {
            verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
            jumpBufferTimer = 0f;
            lastGroundedTime = -100f;
        }

        jumpRequested = false;
        verticalVelocity += gravity * deltaTime;

        Vector3 horizontal = Quaternion.Euler(0f, localYaw, 0f)
            * new Vector3(moveInput.x, 0f, moveInput.y);

        // Team speed buff from held capture zones (1 = no buff).
        float speedMultiplier = health != null ? CaptureZone.GetSpeedMultiplier(health.Team) : 1f;

        // Hero base speed (match mode only).
        if (health != null && health.HeroApplied)
            speedMultiplier *= HeroCatalog.Get(health.HeroId).SpeedMultiplier;

        // Personal ability effects: speed boosts and dash (state lives on the owner).
        Vector3 dashMotion = Vector3.zero;
        if (abilities != null)
        {
            speedMultiplier *= abilities.SpeedMultiplier;
            dashMotion = abilities.ConsumeDashMotion(deltaTime, transform.forward);

            // Rooted: nothing carries the player on either.
            if (abilities.IsRooted)
            {
                dashMotion = Vector3.zero;
                impulseVelocity = Vector3.zero;
            }
        }

        impulseVelocity = Vector3.MoveTowards(impulseVelocity, Vector3.zero, 14f * deltaTime);

        Vector3 velocity = horizontal * (moveSpeed * speedMultiplier) + dashMotion + impulseVelocity + Vector3.up * verticalVelocity;
        characterController.Move(velocity * deltaTime);

        // What the weapon needs to know (spread while running / jumping).
        Vector3 actual = characterController.velocity;
        PlanarSpeed = new Vector2(actual.x, actual.z).magnitude;
        IsAirborne = !grounded;

        if (characterController.isGrounded && HasFloorBelow())
            safePosition = transform.position;
    }

    private void RescueFromFall()
    {
        Vector3 target = safePosition;

        // Falling again right away: the remembered spot is no good, take the spawn instead.
        Vector4 pose = spawnPose.Value;
        if (Time.time - lastRescueTime < 3f && pose != Vector4.zero)
            target = pose;

        lastRescueTime = Time.time;

        Debug.LogWarning("PROJECT OVERDRIVE [Move]: fell out of the map at " + transform.position
            + " (scene " + gameObject.scene.name + "), putting the player back to " + target);

        TeleportTo(target + Vector3.up * 0.3f, false, 0f);
        safePosition = target;
    }

    private void CreateLocalCamera()
    {
        // Back alive: hand the screen back before remembering which cameras were on.
        DeathCamera.Dismiss();

        playerRenderers = GetComponentsInChildren<Renderer>(true);
        rendererWasEnabled = new bool[playerRenderers.Length];

        for (int i = 0; i < playerRenderers.Length; i++)
        {
            rendererWasEnabled[i] = playerRenderers[i].enabled;
            playerRenderers[i].enabled = false;
        }

        otherCameras = FindObjectsByType<Camera>(FindObjectsSortMode.None);
        otherCameraWasEnabled = new bool[otherCameras.Length];

        for (int i = 0; i < otherCameras.Length; i++)
        {
            otherCameraWasEnabled[i] = otherCameras[i].enabled;
            otherCameras[i].enabled = false;
        }

        otherAudioListeners = FindObjectsByType<AudioListener>(FindObjectsSortMode.None);
        otherAudioListenerWasEnabled = new bool[otherAudioListeners.Length];

        for (int i = 0; i < otherAudioListeners.Length; i++)
        {
            otherAudioListenerWasEnabled[i] = otherAudioListeners[i].enabled;
            otherAudioListeners[i].enabled = false;
        }

        GameObject cameraObject = new GameObject("Local First Person Camera");
        cameraObject.transform.SetParent(transform, false);

        localCamera = cameraObject.AddComponent<Camera>();
        localCamera.tag = "MainCamera";
        localCamera.nearClipPlane = 0.03f;
        localCamera.fieldOfView = GameSettings.FieldOfView;

        localAudioListener = cameraObject.AddComponent<AudioListener>();
    }

    /// <summary>Owner side: recoil moves the camera but not the aim the mouse controls.</summary>
    public void SetViewKick(Vector2 kick)
    {
        viewKick = kick;
    }

    /// <summary>Where the mouse aims, plus an offset in degrees (x = up, y = right).</summary>
    public Vector3 AimDirection(Vector2 offset)
    {
        return Quaternion.Euler(localPitch - offset.x, localYaw + offset.y, 0f) * Vector3.forward;
    }

    private void UpdateLocalCamera()
    {
        if (localCamera == null)
            return;

        localCamera.fieldOfView = GameSettings.FieldOfView;
        localCamera.transform.SetPositionAndRotation(
            transform.position + Vector3.up * eyeHeight,
            Quaternion.Euler(localPitch - viewKick.x, localYaw + viewKick.y, 0f));
    }

    private void SetPlayerRenderersVisible(bool visible)
    {
        if (playerRenderers == null)
            return;

        for (int i = 0; i < playerRenderers.Length; i++)
        {
            if (playerRenderers[i] != null)
                playerRenderers[i].enabled = visible ? rendererWasEnabled[i] : false;
        }
    }

    private void RestoreOtherCameras()
    {
        if (otherCameras != null)
        {
            for (int i = 0; i < otherCameras.Length; i++)
            {
                if (otherCameras[i] != null)
                    otherCameras[i].enabled = otherCameraWasEnabled[i];
            }
        }

        if (otherAudioListeners != null)
        {
            for (int i = 0; i < otherAudioListeners.Length; i++)
            {
                if (otherAudioListeners[i] != null)
                    otherAudioListeners[i].enabled = otherAudioListenerWasEnabled[i];
            }
        }

        if (localCamera != null)
            Destroy(localCamera.gameObject);
    }

    private void SetCursorLocked(bool locked)
    {
        cursorLocked = locked;
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }

    /// <summary>
    /// Unity drops the cursor lock when the window loses focus (alt-tab to the second game
    /// window). When the window comes back and the player did not press ESC, lock it again.
    /// </summary>
    private void OnApplicationFocus(bool hasFocus)
    {
        if (hasFocus && IsSpawned && IsMine && cursorLocked)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
    }

    /// <summary>
    /// Owner only: a short hint at the top of the screen whenever the keyboard would not move the
    /// character, so "I cannot move" always comes with the reason (testing two windows on one PC:
    /// only the window with focus receives keys).
    /// </summary>
    private void OnGUI()
    {
        if (!IsSpawned || !IsMine || GameMenus.AnyOpen)
            return;

        string hint = null;
        if (!Application.isFocused)
            hint = "WINDOW HAS NO FOCUS - click into this window to move";
        else if (!cursorLocked)
            hint = "MOUSE IS FREE - click into the game to move (ESC opens the settings)";
        else if (characterController == null || !characterController.enabled)
            hint = "MOVEMENT OFF - character controller is disabled";

        if (hint == null)
            return;

        if (hintStyle == null)
        {
            hintStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 16,
                fontStyle = FontStyle.Bold
            };
        }

        Rect area = new Rect(0f, Screen.height * 0.18f, Screen.width, 28f);
        Color previous = GUI.color;

        GUI.color = new Color(0f, 0f, 0f, 0.85f);
        GUI.Label(new Rect(area.x + 1f, area.y + 1f, area.width, area.height), hint, hintStyle);

        GUI.color = new Color(1f, 0.85f, 0.2f, 1f);
        GUI.Label(area, hint, hintStyle);

        GUI.color = previous;
    }
}
