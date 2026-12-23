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
        Vector2 delta = eventData.delta
            * lookInputMultiplier
            * MobileSettings.LookSensitivity;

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
