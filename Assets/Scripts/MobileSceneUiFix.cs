using UnityEngine;

/// <summary>
/// Runtime fix-ups for scene-authored HUD/UI that does not fit modern phone
/// aspect ratios. Nothing in the scenes is modified - everything here is
/// applied at runtime after a scene loads.
///
/// This commit - the Game scene "CameraRenderer" UI. That object is a
/// 1097.9 x 1080 camera-viewfinder frame (REC dot, battery icon and corner
/// brackets) authored at the 1920x1080 reference resolution. On 16:9/20:9
/// phones the CanvasScaler (match 0.5) makes the live canvas SHORTER than
/// 1080 units, so the frame is taller than the screen: its corner brackets
/// and REC/battery icons end up cut off at the screen edges. This script
/// keeps the frame proportionally fitted inside the live canvas with
/// comfortable margins, re-evaluated whenever the canvas size changes.
/// </summary>
public class MobileSceneUiFix : MonoBehaviour
{
    /// <summary>Portion of the live canvas height the viewfinder may use.</summary>
    private const float FrameHeightRatio = 0.88f;

    /// <summary>Portion of the live canvas width the viewfinder may use.</summary>
    private const float FrameWidthRatio = 0.94f;

    private RectTransform _frameRect;
    private RectTransform _canvasRect;
    private Vector2 _authoredSize = Vector2.zero;
    private float _appliedScale = -1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        ApplyToActiveScene();
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(
        UnityEngine.SceneManagement.Scene scene,
        UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        ApplyToActiveScene();
    }

    private static void ApplyToActiveScene()
    {
        // One fixer per scene is enough; a scene object dies with its scene,
        // so every scene load installs a fresh one for that scene's UI.
        Object[] existing = Object.FindObjectsByType<MobileSceneUiFix>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        if (existing != null && existing.Length > 0)
            return;

        new GameObject("MobileSceneUiFix").AddComponent<MobileSceneUiFix>();
    }

    private void Start()
    {
        _frameRect = FindHudFrameRect();
        if (_frameRect != null)
        {
            Canvas canvas = _frameRect.GetComponentInParent<Canvas>();
            if (canvas != null)
                _canvasRect = canvas.GetComponent<RectTransform>();

            // rect.size is the authored (scale-independent) size of the frame.
            _authoredSize = _frameRect.rect.size;
        }
    }

    /// <summary>
    /// Finds the "CameraRenderer" UI frame. It must live under a Canvas -
    /// the Game scene also has a world object with the same name, so a plain
    /// GameObject.Find is not safe.
    /// </summary>
    private static RectTransform FindHudFrameRect()
    {
        RectTransform[] all = Object.FindObjectsByType<RectTransform>(
            FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (RectTransform rt in all)
        {
            if (rt.name == "CameraRenderer" &&
                rt.GetComponentInParent<Canvas>() != null)
            {
                return rt;
            }
        }

        return null;
    }

    private void LateUpdate()
    {
        if (_frameRect == null || _canvasRect == null || _authoredSize.x <= 0f)
            return;

        Vector2 canvasSize = _canvasRect.rect;
        if (canvasSize.x <= 0f || canvasSize.y <= 0f)
            return;

        // Uniform scale keeps the frame's proportions and the child battery
        // slider aligned with its edges. Never scale up beyond the authored
        // size - only shrink when the screen is too small for it.
        float scale = Mathf.Min(
            canvasSize.y * FrameHeightRatio / Mathf.Max(1f, _authoredSize.y),
            canvasSize.x * FrameWidthRatio / Mathf.Max(1f, _authoredSize.x));
        scale = Mathf.Min(scale, 1f);

        if (Mathf.Abs(scale - _appliedScale) > 0.001f)
        {
            _appliedScale = scale;
            _frameRect.localScale = new Vector3(scale, scale, 1f);
        }
    }
}
