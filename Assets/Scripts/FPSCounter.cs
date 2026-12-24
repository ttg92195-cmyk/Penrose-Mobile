using UnityEngine;

public class FPSCounter : MonoBehaviour
{
    public enum FPSLimit
    {
        Uncapped = 0,
        FPS30 = 30,
        FPS60 = 60,
        FPS90 = 90,
        FPS120 = 120
    }

    [Header("FPS Settings")]
    public FPSLimit fpsLimit = FPSLimit.FPS60;
    public float updateInterval = 0.5f;

    private float elapsedTime;
    private int frameCount;
    private float fps;

    private GUIStyle textStyle;
    private GUIStyle shadowStyle;

    private void Awake()
    {
        Debug.Log("Device Name: " + SystemInfo.deviceName);
        QualitySettings.vSyncCount = 0;

        // On mobile the target frame rate is owned by MobileSettings: the
        // AUTO device tier (Low -> 45, else 60) or the player's Target Frame
        // Rate choice in Settings. This scene component used to force 60 FPS
        // in Awake, which silently overrode the AUTO preset right after
        // MobileSettings had applied it. Only standalone builds keep the
        // serialized cap here.
        if (Application.isMobilePlatform)
            return;

        Application.targetFrameRate = fpsLimit == FPSLimit.Uncapped
            ? -1
            : (int)fpsLimit;
    }

    private void Update()
    {
        elapsedTime += Time.unscaledDeltaTime;
        frameCount++;

        if (elapsedTime >= updateInterval)
        {
            fps = frameCount / elapsedTime;

            elapsedTime = 0f;
            frameCount = 0;
        }
    }

    private void OnGUI()
    {
        // The FPS HUD is hidden by default and can be toggled in Settings
        // (HomeMenu / pause menu -> SHOW FPS COUNTER). Keeping it off during
        // normal play preserves the horror atmosphere and clears the screen;
        // when enabled it is a small, quiet corner label instead of the old
        // large boxed counter.
        if (!MobileSettings.ShowFpsHud)
            return;

        if (textStyle == null)
        {
            int size = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 40f), 24, 30);
            textStyle = new GUIStyle(GUI.skin.label);
            textStyle.fontSize = size;
            textStyle.fontStyle = FontStyle.Bold;

            shadowStyle = new GUIStyle(textStyle);
            shadowStyle.normal.textColor = new Color(0f, 0f, 0f, 0.85f);
        }

        string fpsText = $"FPS: {fps:0}";

        textStyle.normal.textColor =
            fps >= 50 ? Color.green :
            fps >= 30 ? Color.yellow :
            Color.red;

        // Top-left corner, no background panel - just text with a soft shadow.
        Rect rect = new Rect(14f, 10f, 220f, 34f);
        GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height),
            fpsText, shadowStyle);
        GUI.Label(rect, fpsText, textStyle);
    }
}
