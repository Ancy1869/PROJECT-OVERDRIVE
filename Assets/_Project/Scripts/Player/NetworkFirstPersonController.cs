using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Server-simulated first-person movement for an NGO player object.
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

    private Vector2 receivedMoveInput;
    private float receivedYaw;
    private bool jumpRequested;
    private float jumpBufferTimer;
    private float lastGroundedTime = -100f;
    private float verticalVelocity;
    private float localYaw;
    private float localPitch;
    private bool cursorLocked;

    private void Awake()
    {
        characterController = GetComponent<CharacterController>();
        characterController.height = 2f;
        characterController.radius = 0.5f;
        characterController.center = Vector3.zero;
        characterController.stepOffset = 0.3f;
        characterController.slopeLimit = 45f;
        characterController.minMoveDistance = 0f;
    }

    public override void OnNetworkSpawn()
    {
        receivedYaw = transform.eulerAngles.y;
        localYaw = receivedYaw;

        if (IsOwner)
        {
            SetPlayerRenderersVisible(false);
            CreateLocalCamera();
            SetCursorLocked(true);
        }
    }

    public override void OnNetworkDespawn()
    {
        if (IsOwner)
        {
            SetPlayerRenderersVisible(true);
            RestoreOtherCameras();
            SetCursorLocked(false);
        }
    }

    private void Update()
    {
        if (!IsSpawned)
            return;

        if (IsOwner)
            ReadLocalInput();

        // The server is the only machine that moves the CharacterController.
        // NetworkTransform then replicates the resulting position and rotation.
        if (IsServer)
            SimulateMovement(Time.deltaTime);

        if (IsOwner)
            UpdateLocalCamera();
    }

    private void ReadLocalInput()
    {
        if (Keyboard.current == null)
            return;

        if (Keyboard.current.escapeKey.wasPressedThisFrame)
            SetCursorLocked(false);
        else if (!cursorLocked && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            SetCursorLocked(true);

        Vector2 moveInput = Vector2.zero;
        bool jumpPressed = false;

        if (cursorLocked)
        {
            if (Keyboard.current.wKey.isPressed) moveInput.y += 1f;
            if (Keyboard.current.sKey.isPressed) moveInput.y -= 1f;
            if (Keyboard.current.dKey.isPressed) moveInput.x += 1f;
            if (Keyboard.current.aKey.isPressed) moveInput.x -= 1f;

            moveInput = Vector2.ClampMagnitude(moveInput, 1f);
            jumpPressed = Keyboard.current.spaceKey.wasPressedThisFrame;

            if (Mouse.current != null)
            {
                Vector2 mouseDelta = Mouse.current.delta.ReadValue();
                localYaw += mouseDelta.x * mouseSensitivity;
                localPitch -= mouseDelta.y * mouseSensitivity;
                localPitch = Mathf.Clamp(localPitch, minimumPitch, maximumPitch);
            }
        }

        if (IsServer)
            StoreInput(moveInput, localYaw);
        else
            SubmitInputRpc(moveInput, localYaw);

        // Send jump as a reliable one-shot event; continuous movement stays unreliable.
        if (jumpPressed)
        {
            if (IsServer) QueueJump();
            else SubmitJumpRpc();
        }
    }

    [Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable)]
    private void SubmitInputRpc(Vector2 moveInput, float yaw)
    {
        if (!float.IsFinite(yaw))
            return;

        StoreInput(Vector2.ClampMagnitude(moveInput, 1f), yaw);
    }

    private void StoreInput(Vector2 moveInput, float yaw)
    {
        receivedMoveInput = Vector2.ClampMagnitude(moveInput, 1f);
        receivedYaw = yaw;
    }

    [Rpc(SendTo.Server)]
    private void SubmitJumpRpc() => QueueJump();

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

        transform.rotation = Quaternion.Euler(0f, receivedYaw, 0f);

        // Frozen during the round countdown (looking around stays possible).
        bool movementAllowed = MatchManager.MovementAllowed;
        Vector2 moveInput = movementAllowed ? receivedMoveInput : Vector2.zero;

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
        if (jumpRequested && jumpBufferTimer > 0f && movementAllowed && canJump)
        {
            verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
            jumpBufferTimer = 0f;
            lastGroundedTime = -100f;
        }

        jumpRequested = false;
        verticalVelocity += gravity * deltaTime;

        Vector3 horizontal = Quaternion.Euler(0f, receivedYaw, 0f)
            * new Vector3(moveInput.x, 0f, moveInput.y);

        // Team speed buff from held capture zones (1 = no buff).
        NetworkPlayerHealth health = GetComponent<NetworkPlayerHealth>();
        float speedMultiplier = health != null ? CaptureZone.GetSpeedMultiplier(health.Team) : 1f;

        // Hero base speed (match mode only).
        if (health != null && health.HeroApplied)
            speedMultiplier *= HeroCatalog.Get(health.HeroId).SpeedMultiplier;

        // Personal ability effects: speed boosts and dash.
        PlayerAbilities abilities = GetComponent<PlayerAbilities>();
        Vector3 dashMotion = Vector3.zero;
        if (abilities != null)
        {
            speedMultiplier *= abilities.SpeedMultiplier;
            dashMotion = abilities.ServerConsumeExternalMotion(deltaTime);
        }

        Vector3 velocity = horizontal * (moveSpeed * speedMultiplier) + dashMotion + Vector3.up * verticalVelocity;
        characterController.Move(velocity * deltaTime);
    }

    private void CreateLocalCamera()
    {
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
        localCamera.fieldOfView = 90f;

        localAudioListener = cameraObject.AddComponent<AudioListener>();
    }

    private void UpdateLocalCamera()
    {
        if (localCamera == null)
            return;

        localCamera.transform.SetPositionAndRotation(
            transform.position + Vector3.up * eyeHeight,
            Quaternion.Euler(localPitch, localYaw, 0f));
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
}
