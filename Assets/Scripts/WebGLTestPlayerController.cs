using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(CharacterController))]
public sealed class WebGLTestPlayerController : MonoBehaviour
{
    [Header("Movement")]
    [SerializeField] float moveSpeed = 4.5f;
    [SerializeField] float runSpeed = 7f;
    [SerializeField] float jumpHeight = 1.4f;
    [SerializeField] float gravity = -22f;
    [SerializeField] float rotationSpeed = 12f;

    [Header("Quarter View Camera")]
    [SerializeField] Transform followCamera;
    [SerializeField] Vector3 cameraOffset = new(9f, 12f, -9f);
    [SerializeField] float cameraFieldOfView = 45f;
    [SerializeField] float cameraSmoothTime = 0.12f;

    [Header("Animation")]
    [SerializeField] Animator animator;
    [SerializeField] float animationDampTime = 0.1f;

    static readonly int SpeedParameter = Animator.StringToHash("Speed");

    CharacterController characterController;
    Vector3 smoothedCameraFocusPoint;
    Vector3 cameraVelocity;
    float verticalVelocity;
    float smoothedDeltaTime;
    GUIStyle titleStyle;
    GUIStyle labelStyle;
#if UNITY_EDITOR
    Vector2? editorMovementOverride;
#endif

    public void AssignCamera(Transform cameraTransform)
    {
        followCamera = cameraTransform;
    }

    public void AssignAnimator(Animator targetAnimator)
    {
        animator = targetAnimator;
    }

#if UNITY_EDITOR
    public void SetEditorMovementOverride(Vector2? movement)
    {
        editorMovementOverride = movement;
    }
#endif

    void Awake()
    {
        characterController = GetComponent<CharacterController>();

        if (followCamera == null && Camera.main != null)
            followCamera = Camera.main.transform;

        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        SnapCamera();
    }

    void Update()
    {
        smoothedDeltaTime = Mathf.Lerp(
            smoothedDeltaTime <= 0f ? Time.unscaledDeltaTime : smoothedDeltaTime,
            Time.unscaledDeltaTime,
            0.08f);

        Vector2 input = ReadMovementInput();
        Vector3 moveDirection = GetCameraRelativeDirection(input);

        if (characterController.isGrounded)
        {
            if (verticalVelocity < 0f)
                verticalVelocity = -2f;

            if (Keyboard.current?.spaceKey.wasPressedThisFrame == true)
                verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
        }

        verticalVelocity += gravity * Time.deltaTime;

        bool isRunning =
            Keyboard.current?.leftShiftKey.isPressed == true ||
            Keyboard.current?.rightShiftKey.isPressed == true;
        float speed = isRunning ? runSpeed : moveSpeed;
        Vector3 velocity = moveDirection * speed + Vector3.up * verticalVelocity;
        characterController.Move(velocity * Time.deltaTime);

        bool isMoving = moveDirection.sqrMagnitude > 0.001f;
        UpdateAnimation(isMoving);

        if (isMoving)
        {
            Quaternion targetRotation = Quaternion.LookRotation(moveDirection);
            transform.rotation = Quaternion.Slerp(
                transform.rotation,
                targetRotation,
                rotationSpeed * Time.deltaTime);
        }
    }

    void UpdateAnimation(bool isMoving)
    {
        if (animator == null)
            return;

        animator.SetFloat(
            SpeedParameter,
            isMoving ? 1f : 0f,
            animationDampTime,
            Time.deltaTime);
    }

    void LateUpdate()
    {
        if (followCamera == null)
            return;

        Vector3 targetFocusPoint = transform.position + Vector3.up * 0.8f;
        smoothedCameraFocusPoint = Vector3.SmoothDamp(
            smoothedCameraFocusPoint,
            targetFocusPoint,
            ref cameraVelocity,
            cameraSmoothTime);
        followCamera.position = smoothedCameraFocusPoint + cameraOffset;
        followCamera.rotation = GetFixedCameraRotation();
    }

    Vector2 ReadMovementInput()
    {
#if UNITY_EDITOR
        if (editorMovementOverride.HasValue)
            return Vector2.ClampMagnitude(editorMovementOverride.Value, 1f);
#endif

        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
            return Vector2.zero;

        float horizontal = 0f;
        float vertical = 0f;

        if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed)
            horizontal -= 1f;
        if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed)
            horizontal += 1f;
        if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed)
            vertical -= 1f;
        if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed)
            vertical += 1f;

        return Vector2.ClampMagnitude(new Vector2(horizontal, vertical), 1f);
    }

    Vector3 GetCameraRelativeDirection(Vector2 input)
    {
        if (input.sqrMagnitude <= 0f)
            return Vector3.zero;

        Vector3 forward = followCamera != null ? followCamera.forward : Vector3.forward;
        Vector3 right = followCamera != null ? followCamera.right : Vector3.right;
        forward.y = 0f;
        right.y = 0f;
        forward.Normalize();
        right.Normalize();

        return (forward * input.y + right * input.x).normalized;
    }

    void SnapCamera()
    {
        if (followCamera == null)
            return;

        Camera camera = followCamera.GetComponent<Camera>();
        if (camera != null)
            camera.fieldOfView = cameraFieldOfView;

        Vector3 focusPoint = transform.position + Vector3.up * 0.8f;
        smoothedCameraFocusPoint = focusPoint;
        cameraVelocity = Vector3.zero;
        followCamera.position = smoothedCameraFocusPoint + cameraOffset;
        followCamera.rotation = GetFixedCameraRotation();
    }

    Quaternion GetFixedCameraRotation()
    {
        Vector3 lookDirection = -cameraOffset;
        if (lookDirection.sqrMagnitude <= 0.0001f)
            return followCamera != null
                ? followCamera.rotation
                : Quaternion.identity;

        return Quaternion.LookRotation(lookDirection, Vector3.up);
    }

    void OnGUI()
    {
        EnsureGuiStyles();

        const float panelWidth = 330f;
        const float panelHeight = 112f;
        Rect panel = new(16f, 16f, panelWidth, panelHeight);

        Color previousColor = GUI.color;
        GUI.color = new Color(0.03f, 0.05f, 0.08f, 0.88f);
        GUI.Box(panel, GUIContent.none);
        GUI.color = previousColor;

        GUI.Label(new Rect(30f, 26f, 290f, 26f), "WEBGL QUALITY TEST", titleStyle);
        GUI.Label(new Rect(30f, 55f, 290f, 24f), "Move: WASD / Arrow Keys   Jump: Space", labelStyle);

        float fps = smoothedDeltaTime > 0f ? 1f / smoothedDeltaTime : 0f;
        string status =
            $"{Screen.width} x {Screen.height}   {fps:0} FPS   Quality: {QualitySettings.names[QualitySettings.GetQualityLevel()]}";
        GUI.Label(new Rect(30f, 82f, 290f, 24f), status, labelStyle);
    }

    void EnsureGuiStyles()
    {
        if (titleStyle != null)
            return;

        titleStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 18,
            fontStyle = FontStyle.Bold
        };
        titleStyle.normal.textColor = new Color(0.45f, 0.82f, 1f);

        labelStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 14
        };
        labelStyle.normal.textColor = Color.white;
    }
}
