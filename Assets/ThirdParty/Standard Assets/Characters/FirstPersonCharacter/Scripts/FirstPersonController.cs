using UnityEngine;
using UnityStandardAssets.Characters.FirstPerson;

namespace UnityStandardAssets.Characters.FirstPerson
{
    [RequireComponent(typeof(CharacterController))]
    [RequireComponent(typeof(AudioSource))]
    public class FirstPersonController : MonoBehaviour
    {
        [Header("Movement")]
        [SerializeField] private float m_WalkSpeed = 3.8f;
        [SerializeField] private float m_RunSpeed = 6.2f;
        [SerializeField] private float m_Acceleration = 12f;
        [SerializeField] private float m_Deceleration = 16f;
        [SerializeField, Range(0f, 1f)] private float m_AirControl = 0.35f;
        [SerializeField] private float m_JumpSpeed = 5.5f;
        [SerializeField] private float m_Gravity = 20f;
        [SerializeField] private float m_GroundStickForce = 5f;
        [SerializeField] private float m_SlopeLimit = 45f;

        [Header("Mouse Look")]
        [SerializeField] private MouseLook m_MouseLook = new MouseLook();
        [SerializeField] private float m_MinLookAngle = -85f;
        [SerializeField] private float m_MaxLookAngle = 85f;

        [Header("Camera - Head Bob")]
        [SerializeField] private bool m_EnableHeadBob = true;
        [SerializeField] private float m_WalkBobFrequency = 1.65f;
        [SerializeField] private float m_WalkBobAmount = 0.035f;
        [SerializeField] private float m_RunBobFrequency = 2.25f;
        [SerializeField] private float m_RunBobAmount = 0.065f;
        [SerializeField] private float m_CameraSmoothTime = 0.08f;

        [Header("Camera - Idle Breathing")]
        [SerializeField] private bool m_EnableIdleBreathing = true;
        [SerializeField] private float m_BreathingSpeed = 0.42f;
        [SerializeField] private float m_BreathingAmount = 0.018f;
        [SerializeField] private float m_BreathingForwardAmount = 0.006f;
        [SerializeField] private float m_BreathingBlendSpeed = 2.5f;

        [Header("Camera - Landing")]
        [SerializeField] private float m_LandingCameraDip = 0.055f;
        [SerializeField] private float m_LandingRecoverySpeed = 8f;

        [Header("Sprint FOV")]
        [SerializeField] private bool m_EnableSprintFOV = true;
        [SerializeField] private float m_NormalFOV = 75f;
        [SerializeField] private float m_SprintFOV = 80f;
        [SerializeField] private float m_FOVSmoothSpeed = 7f;

        [Header("Audio")]
        [SerializeField] private AudioClip[] m_FootstepSounds;
        [SerializeField] private AudioClip m_JumpSound;
        [SerializeField] private AudioClip m_LandSound;
        [SerializeField] private float m_WalkStepInterval = 2.1f;
        [SerializeField] private float m_RunStepInterval = 1.45f;
        [SerializeField, Range(0f, 1f)] private float m_FootstepVolume = 0.8f;

        [Header("Mobile Controls")]
        [SerializeField] private bool m_UseMobileControls = false;
        [SerializeField] private float m_MobileLookSensitivity = 0.12f;
        [SerializeField, Range(0f, 1f)] private float m_MobileSprintThreshold = 0.85f;

        private CharacterController m_Controller;
        private AudioSource m_AudioSource;
        private Camera m_Camera;

        private Vector2 m_Input;
        private Vector2 m_MobileMoveInput;
        private Vector2 m_MobileLookInput;

        private Vector3 m_HorizontalVelocity;
        private Vector3 m_VerticalVelocity;
        private Vector3 m_CameraBasePosition;
        private Vector3 m_CameraPositionVelocity;
        private Vector3 m_LastPosition;

        private float m_CameraPitch;
        private float m_BobTimer;
        private float m_StepDistance;
        private float m_BreathTime;
        private float m_BreathBlend;
        private float m_LandingOffset;
        private float m_FOVVelocity;
        private float m_TargetFOV;

        private bool m_JumpRequested;
        private bool m_MobileJumpRequested;
        private bool m_PreviouslyGrounded;
        private bool m_IsSprinting;
        private bool m_CursorIsLocked = true;

        private void Start()
        {
            // Automatically use touch controls on Android/iOS.
            // The Inspector toggle can also enable mobile controls for Editor testing.
            //m_UseMobileControls = Application.isMobilePlatform || m_UseMobileControls;

            m_Controller = GetComponent<CharacterController>();
            m_AudioSource = GetComponent<AudioSource>();
            m_Camera = GetComponentInChildren<Camera>();

            if (m_Camera == null)
                m_Camera = Camera.main;

            if (m_Camera == null)
            {
                Debug.LogError("FirstPersonController: No camera found.");
                enabled = false;
                return;
            }

            m_CameraBasePosition = m_Camera.transform.localPosition;
            m_CameraPitch = m_Camera.transform.localEulerAngles.x;
            if (m_CameraPitch > 180f)
                m_CameraPitch -= 360f;

            m_Camera.fieldOfView = m_NormalFOV;
            m_TargetFOV = m_NormalFOV;
            m_LastPosition = transform.position;
            m_PreviouslyGrounded = m_Controller.isGrounded;

            m_MouseLook.Init(transform, m_Camera.transform);
            ApplyCursorState();
        }

        private void Update()
        {
            if (m_UseMobileControls)
            {
                UpdateMobileLook();
                m_Input = Vector2.ClampMagnitude(m_MobileMoveInput, 1f);

                if (m_MobileJumpRequested)
                {
                    m_JumpRequested = true;
                    m_MobileJumpRequested = false;
                }
            }
            else
            {
                m_Input = new Vector2(
                    Input.GetAxisRaw("Horizontal"),
                    Input.GetAxisRaw("Vertical")
                );
                m_Input = Vector2.ClampMagnitude(m_Input, 1f);

                if (Input.GetButtonDown("Jump"))
                    m_JumpRequested = true;

                RotateView();
            }

            m_IsSprinting = m_UseMobileControls
                ? m_MobileMoveInput.y >= m_MobileSprintThreshold
                : Input.GetKey(KeyCode.LeftShift) && m_Input.y > 0.1f;

            HandleMovement();
            HandleCamera();
            HandleFOV();
            HandleFootsteps();

            if (Input.GetKeyDown(KeyCode.Escape) && !m_UseMobileControls)
            {
                m_CursorIsLocked = !m_CursorIsLocked;
                ApplyCursorState();
            }
        }

        private void HandleMovement()
        {
            bool grounded = m_Controller.isGrounded;

            if (grounded && !m_PreviouslyGrounded)
            {
                m_LandingOffset = -m_LandingCameraDip;
                PlayLandingSound();
            }

            // Frame-rate guard: this controller integrates gravity directly
            // in Update(), so an unclamped Time.deltaTime on a stalling
            // device produces huge per-frame Move steps that can tunnel the
            // CharacterController straight through thin floor colliders
            // (the endless-fall bug). Clamping the integration step keeps
            // every Move call small and sweepable; on a 60 FPS PC the clamp
            // value (0.05 = 20 FPS) is never reached, so PC behaviour is
            // unchanged.
            float dt = Mathf.Min(Time.deltaTime, 0.05f);

            Vector3 desiredDirection =
                transform.right * m_Input.x +
                transform.forward * m_Input.y;

            desiredDirection = Vector3.ClampMagnitude(desiredDirection, 1f);

            if (grounded)
            {
                RaycastHit hit;
                Vector3 origin = transform.position + Vector3.up * 0.1f;

                if (Physics.SphereCast(
                    origin,
                    Mathf.Max(0.05f, m_Controller.radius * 0.9f),
                    Vector3.down,
                    out hit,
                    m_Controller.height * 0.5f,
                    Physics.AllLayers,
                    QueryTriggerInteraction.Ignore))
                {
                    if (Vector3.Angle(hit.normal, Vector3.up) <= m_SlopeLimit)
                        desiredDirection = Vector3.ProjectOnPlane(desiredDirection, hit.normal).normalized;
                }
            }

            float targetSpeed = m_IsSprinting ? m_RunSpeed : m_WalkSpeed;
            Vector3 targetVelocity = desiredDirection * targetSpeed;

            float control = grounded ? 1f : m_AirControl;
            float rate = m_Input.sqrMagnitude > 0.001f ? m_Acceleration : m_Deceleration;
            m_HorizontalVelocity = Vector3.MoveTowards(
                m_HorizontalVelocity,
                targetVelocity,
                rate * control * dt
            );

            if (grounded)
            {
                if (m_VerticalVelocity.y < 0f)
                    m_VerticalVelocity.y = -m_GroundStickForce;

                if (m_JumpRequested)
                {
                    m_VerticalVelocity.y = m_JumpSpeed;
                    PlayJumpSound();
                }
            }
            else
            {
                m_VerticalVelocity.y -= m_Gravity * dt;
            }

            m_JumpRequested = false;

            // Terminal velocity: never integrate a fall speed so large that
            // one Move call could skip past geometry in a single frame.
            if (m_VerticalVelocity.y < -25f)
                m_VerticalVelocity.y = -25f;

            Vector3 motion = m_HorizontalVelocity + m_VerticalVelocity;
            m_Controller.Move(motion * dt);

            m_PreviouslyGrounded = m_Controller.isGrounded;
        }

        private void HandleCamera()
        {
            float horizontalSpeed = new Vector3(
                m_Controller.velocity.x, 0f, m_Controller.velocity.z
            ).magnitude;

            bool moving = m_Controller.isGrounded && horizontalSpeed > 0.15f;
            bool sprinting = moving && m_IsSprinting;

            Vector3 targetPosition = m_CameraBasePosition;

            if (m_EnableHeadBob && moving)
            {
                float frequency = sprinting ? m_RunBobFrequency : m_WalkBobFrequency;
                float amount = sprinting ? m_RunBobAmount : m_WalkBobAmount;

                m_BobTimer += Time.deltaTime * frequency * Mathf.Clamp(horizontalSpeed / m_WalkSpeed, 0.5f, 1.8f);

                float verticalBob = Mathf.Abs(Mathf.Sin(m_BobTimer * Mathf.PI * 2f)) * amount;
                float horizontalBob = Mathf.Cos(m_BobTimer * Mathf.PI) * amount * 0.45f;

                targetPosition += new Vector3(horizontalBob, verticalBob, 0f);
            }
            else
            {
                m_BobTimer = 0f;
            }

            float breathTarget = m_EnableIdleBreathing && !moving && m_Controller.isGrounded ? 1f : 0f;
            m_BreathBlend = Mathf.MoveTowards(
                m_BreathBlend,
                breathTarget,
                m_BreathingBlendSpeed * Time.deltaTime
            );

            if (m_BreathBlend > 0f)
            {
                m_BreathTime += Time.deltaTime * m_BreathingSpeed * Mathf.PI * 2f;

                float breath = Mathf.Sin(m_BreathTime);
                float gentleSway = Mathf.Sin(m_BreathTime * 0.5f);

                targetPosition.y += breath * m_BreathingAmount * m_BreathBlend;
                targetPosition.z += gentleSway * m_BreathingForwardAmount * m_BreathBlend;
            }

            m_LandingOffset = Mathf.Lerp(
                m_LandingOffset, 0f, m_LandingRecoverySpeed * Time.deltaTime
            );
            targetPosition.y += m_LandingOffset;

            m_Camera.transform.localPosition = Vector3.SmoothDamp(
                m_Camera.transform.localPosition,
                targetPosition,
                ref m_CameraPositionVelocity,
                m_CameraSmoothTime
            );
        }

        private void HandleFOV()
        {
            if (!m_EnableSprintFOV)
                return;

            m_TargetFOV = m_IsSprinting && m_Input.y > 0.1f
                ? m_SprintFOV
                : m_NormalFOV;

            m_Camera.fieldOfView = Mathf.SmoothDamp(
                m_Camera.fieldOfView,
                m_TargetFOV,
                ref m_FOVVelocity,
                1f / Mathf.Max(0.01f, m_FOVSmoothSpeed)
            );
        }

        private void HandleFootsteps()
        {
            if (!m_Controller.isGrounded)
            {
                m_LastPosition = transform.position;
                return;
            }

            float distance = Vector3.Distance(transform.position, m_LastPosition);
            m_LastPosition = transform.position;

            if (m_Input.sqrMagnitude < 0.01f || m_HorizontalVelocity.magnitude < 0.2f)
                return;

            m_StepDistance += distance;

            float interval = m_IsSprinting ? m_RunStepInterval : m_WalkStepInterval;

            if (m_StepDistance >= interval)
            {
                m_StepDistance = 0f;
                PlayFootstep();
            }
        }

        private void RotateView()
        {
            m_MouseLook.LookRotation(transform, m_Camera.transform);
        }

        private void UpdateMobileLook()
        {
            if (m_MobileLookInput.sqrMagnitude < 0.0001f)
                return;

            float yaw = m_MobileLookInput.x * m_MobileLookSensitivity;
            float pitch = m_MobileLookInput.y * m_MobileLookSensitivity;

            transform.Rotate(0f, yaw, 0f);

            m_CameraPitch -= pitch;
            m_CameraPitch = Mathf.Clamp(m_CameraPitch, m_MinLookAngle, m_MaxLookAngle);
            m_Camera.transform.localRotation = Quaternion.Euler(m_CameraPitch, 0f, 0f);

            m_MobileLookInput = Vector2.zero;
        }

        private void PlayFootstep()
        {
            if (m_FootstepSounds == null || m_FootstepSounds.Length == 0)
                return;

            AudioClip clip = m_FootstepSounds[Random.Range(0, m_FootstepSounds.Length)];
            if (clip != null)
                m_AudioSource.PlayOneShot(clip, m_FootstepVolume);
        }

        private void PlayJumpSound()
        {
            if (m_JumpSound != null)
                m_AudioSource.PlayOneShot(m_JumpSound);
        }

        private void PlayLandingSound()
        {
            if (m_LandSound != null)
                m_AudioSource.PlayOneShot(m_LandSound);
        }

        private void ApplyCursorState()
        {
            Cursor.lockState = m_CursorIsLocked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !m_CursorIsLocked;
        }

        public void SetMobileMoveInput(Vector2 input)
        {
            m_MobileMoveInput = Vector2.ClampMagnitude(input, 1f);
        }

        public void AddMobileLookInput(Vector2 delta)
        {
            if (m_UseMobileControls)
                m_MobileLookInput += delta;
        }

        public void MobileJump()
        {
            if (m_UseMobileControls)
                m_MobileJumpRequested = true;
        }

        public void SetMobileSprintAmount(float amount, bool sprinting)
        {
            m_IsSprinting = sprinting;
        }

        public bool IsUsingMobileControls()
        {
            return m_UseMobileControls;
        }

        public void SetMobileControls(bool enabled)
        {
            m_UseMobileControls = enabled;
            m_CursorIsLocked = !enabled;
            ApplyCursorState();
        }

        public void SetCursorLock(bool value)
        {
            m_CursorIsLocked = value;
            ApplyCursorState();
        }

        public void ResetView()
        {
            if (m_Camera == null)
                return;

            m_MouseLook.Init(transform, m_Camera.transform);
            m_CameraPitch = 0f;
        }

        public void TeleportTo(Vector3 position)
        {
            TeleportTo(position, transform.rotation);
        }

        public void TeleportTo(Vector3 position, Quaternion rotation)
        {
            if (m_Controller == null)
                m_Controller = GetComponent<CharacterController>();

            m_Controller.enabled = false;
            transform.SetPositionAndRotation(position, rotation);

            m_HorizontalVelocity = Vector3.zero;
            m_VerticalVelocity = Vector3.zero;
            m_Input = Vector2.zero;
            m_MobileMoveInput = Vector2.zero;
            m_MobileLookInput = Vector2.zero;
            m_JumpRequested = false;
            m_MobileJumpRequested = false;
            m_StepDistance = 0f;
            m_LandingOffset = 0f;

            m_Controller.enabled = true;

            if (m_Camera != null)
            {
                m_MouseLook.Init(transform, m_Camera.transform);
                m_CameraPitch = 0f;
                m_Camera.transform.localPosition = m_CameraBasePosition;
            }

            m_LastPosition = transform.position;
        }
    }
}
