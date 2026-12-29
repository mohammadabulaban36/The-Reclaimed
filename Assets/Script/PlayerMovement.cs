using UnityEngine;

public class PlayerMovement : MonoBehaviour
{
    public CharacterController controller;
    public Transform cam;               // اسحب Main Camera هون
    public Animator animator;

    public float walkSpeed = 5f;
    public float sprintSpeed = 9f;
    public float rotationSpeed = 15f;
    public float gravity = -9.81f;
    public float jumpHeight = 1.5f;

    Vector3 velocity;
    private MouseCamLook orbitCamera;

    public bool hasKey = false;
    public GameObject ImageKey;

    [Header("إعدادات أصوات الخطوات")]
    public AudioSource audioSource;
    public AudioClip footstepSound;
    public float stepInterval = 0.45f;
    float stepTimer;

    [Header("Dungeon presentation")]
    public bool usePolishedLocomotion;
    [Min(0.1f)] public float walkAnimationRate = 0.72f;
    [Min(0.1f)] public float sprintAnimationRate = 1.06f;
    [Range(0f, 1f)] public float footstepGain = 0.9f;

    private static readonly int WalkParameter = Animator.StringToHash("isWalk");
    private static readonly int RateParameter = Animator.StringToHash("LocomotionRate");

    void Start()
    {
        if (cam != null) orbitCamera = cam.GetComponent<MouseCamLook>();
        if (controller == null) controller = GetComponent<CharacterController>();
        if (animator == null) animator = GetComponent<Animator>();
        if (audioSource == null) audioSource = GetComponent<AudioSource>();
        if (usePolishedLocomotion && animator != null)
            animator.SetFloat(RateParameter, walkAnimationRate);
    }

    void Update()
    {
        if (controller.isGrounded && velocity.y < 0)
            velocity.y = -2f;

        if (ImageKey != null)
            ImageKey.SetActive(hasKey);

        float x = Input.GetAxisRaw("Horizontal");
        float z = Input.GetAxisRaw("Vertical");

        // اتجاه الحركة نسبةً للكاميرا
        // Keep WASD aligned with the mouse when the camera dodges a wall.
        Quaternion heading = orbitCamera != null && orbitCamera.enablePolishedCamera
            ? orbitCamera.MovementHeading : cam.rotation;
        Vector3 camF = heading * Vector3.forward; camF.y = 0f; camF.Normalize();
        Vector3 camR = heading * Vector3.right; camR.y = 0f; camR.Normalize();
        Vector3 move = Vector3.ClampMagnitude(camR * x + camF * z, 1f);

        bool isMoving = move.sqrMagnitude > 0.01f;
        bool isSprinting = isMoving && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
        float currentSpeed = isSprinting ? sprintSpeed : walkSpeed;

        // اللاعب بيلف باتجاه حركته
        if (isMoving)
        {
            Quaternion target = Quaternion.LookRotation(move);
            transform.rotation = Quaternion.Slerp(transform.rotation, target, rotationSpeed * Time.deltaTime);
        }

        // خطوات
        if (!usePolishedLocomotion)
        {
            if (isMoving && controller.isGrounded)
            {
                stepTimer -= Time.deltaTime;
                if (stepTimer <= 0f)
                {
                    if (footstepSound != null && audioSource != null)
                        audioSource.PlayOneShot(footstepSound);
                    stepTimer = isSprinting ? stepInterval * 0.6f : stepInterval;
                }
            }
            else stepTimer = 0f;

            if (animator != null)
                animator.SetBool(WalkParameter, isMoving);
        }

        if (Input.GetButtonDown("Jump") && controller.isGrounded)
            velocity.y = Mathf.Sqrt(jumpHeight * -2f * gravity);

        velocity.y += gravity * Time.deltaTime;

        controller.Move((move * currentSpeed + velocity) * Time.deltaTime);

        if (usePolishedLocomotion)
            UpdateDungeonPresentation(currentSpeed, isSprinting);
    }

    private void UpdateDungeonPresentation(float requestedSpeed, bool isSprinting)
    {
        float dt = Time.deltaTime;
        if (dt <= 0f || PauseMenu.GameIsPaused) return;

        // Use the motion that actually happened rather than the requested input.
        Vector3 flatVelocity = controller.velocity;
        flatVelocity.y = 0f;
        float speed = flatVelocity.magnitude;
        bool moving = speed > 0.15f;
        float speedFraction = Mathf.Clamp01(speed / Mathf.Max(0.1f, requestedSpeed));
        float targetRate = (isSprinting ? sprintAnimationRate : walkAnimationRate)
            * Mathf.Max(0.35f, speedFraction);

        if (animator != null)
        {
            animator.SetBool(WalkParameter, moving);
            animator.SetFloat(RateParameter, targetRate, 0.14f, dt);
        }

        // The same cadence drives the animation and the grounded footsteps.
        if (!moving || !controller.isGrounded)
        {
            stepTimer = stepInterval * 0.35f;
            return;
        }

        float gaitRate = animator != null ? animator.GetFloat(RateParameter) : targetRate;
        stepTimer += dt * Mathf.Max(0.25f, gaitRate);
        if (stepTimer < stepInterval) return;

        stepTimer %= Mathf.Max(0.05f, stepInterval);
        if (audioSource == null || footstepSound == null) return;

        audioSource.pitch = Random.Range(0.94f, 1.06f);
        audioSource.PlayOneShot(footstepSound, footstepGain * Random.Range(0.84f, 1f));
    }
}
