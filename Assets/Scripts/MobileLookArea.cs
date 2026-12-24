using UnityEngine;
using UnityEngine.EventSystems;
using UnityStandardAssets.Characters.FirstPerson;

/// <summary>
/// Attach to a transparent UI Image covering the right side of the screen.
/// The Image must have Raycast Target enabled.
/// </summary>
public class MobileLookArea : MonoBehaviour,
    IDragHandler, IPointerDownHandler, IPointerUpHandler
{
    [Header("References")]
    [SerializeField] private FirstPersonController player;
    [SerializeField] private PlayerBehaviour playerBehaviour;
    [SerializeField] private AnomalyDetector anomalyDetector;
    [SerializeField] private WeaponMotion weaponMotion;

    [Header("Look Settings")]
    [Tooltip("Optional multiplier applied to touch delta before it reaches the controller.")]
    [SerializeField, Min(0.01f)] private float lookInputMultiplier = 1f;

    /// <summary>Camera degrees turned per physical inch of finger travel at
    /// sensitivity 1.0. The controller adds its own 0.12 deg/pixel base
    /// (FirstPersonController.m_MobileLookSensitivity), so the DPI scale
    /// below is LookDegreesPerInch / 0.12 / dpi.
    ///
    /// Raw touch deltas are screen PIXELS, and the old setup turned only
    /// 0.12 deg per pixel - on a 400+ DPI phone one comfortable finger swipe
    /// rotated the camera by just ~45 degrees, so players had to swipe again
    /// and again. Normalising by DPI makes one inch of finger travel turn
    /// the camera by a constant 120 degrees on EVERY device (~2.5x faster on
    /// a typical phone) and the Settings sensitivity slider still scales it.</summary>
    private const float LookDegreesPerInch = 120f;
    private const float ControllerDegPerPx = 0.12f;

    [Header("Double Tap Settings")]
    [SerializeField] private float doubleTapTime = 0.3f;
    [SerializeField] private float tapMovementThreshold = 20f;

    private float lastTapTime = -1f;
    private Vector2 pointerDownPosition;
    private bool movedFinger;
    private int activePointerId = int.MinValue;

    private void Awake()
    {
        // if (player != null)
        //player.SetMobileControls(true);
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (activePointerId != int.MinValue)
            return;

        activePointerId = eventData.pointerId;
        pointerDownPosition = eventData.position;
        movedFinger = false;

        if (player != null)
            player.SetMobileControls(true);

        if (anomalyDetector != null)
            anomalyDetector.StartMobileAbsorption();
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (eventData.pointerId != activePointerId)
            return;

        if (Vector2.Distance(pointerDownPosition, eventData.position) > tapMovementThreshold)
            movedFinger = true;

        // lookInputMultiplier is the scene-tuned base; MobileSettings adds
        // the player's own sensitivity choice from the Settings panel.
        // dpiScale normalises raw pixel deltas by screen density so look
        // speed feels identical on every phone resolution (see the constant
        // docs above for the full explanation).
        float dpi = Screen.dpi > 0f ? Screen.dpi : 400f;
        float dpiScale = LookDegreesPerInch /
                         (ControllerDegPerPx * Mathf.Max(96f, dpi));

        Vector2 delta = eventData.delta
            * lookInputMultiplier
            * MobileSettings.LookSensitivity
            * dpiScale;

        if (player != null)
            player.AddMobileLookInput(delta);

        if (weaponMotion != null)
            weaponMotion.AddMobileLookInput(delta);
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData.pointerId != activePointerId)
            return;

        float movement = Vector2.Distance(pointerDownPosition, eventData.position);

        if (anomalyDetector != null)
            anomalyDetector.StopMobileAbsorption();

        if (!movedFinger && movement <= tapMovementThreshold)
        {
            float now = Time.unscaledTime;

            if (lastTapTime >= 0f && now - lastTapTime <= doubleTapTime)
            {
                if (playerBehaviour != null)
                    playerBehaviour.ToggleFlashlightMobile();

                lastTapTime = -1f;
            }
            else
            {
                lastTapTime = now;
            }
        }
        else
        {
            lastTapTime = -1f;
        }

        activePointerId = int.MinValue;
    }

    private void OnDisable()
    {
        if (anomalyDetector != null)
            anomalyDetector.StopMobileAbsorption();

        activePointerId = int.MinValue;
        lastTapTime = -1f;
    }
}
