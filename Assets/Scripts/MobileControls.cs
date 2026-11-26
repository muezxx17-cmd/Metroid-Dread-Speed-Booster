using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem.EnhancedTouch;
using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

// Touch overlay only. Original scene, animation, physics and effects remain unchanged.
[DefaultExecutionOrder(-100)]
public sealed class MobileControls : MonoBehaviour
{
    public static bool Active { get; private set; }
    public static Vector2 Move { get; private set; }
    public static bool JumpPressed { get; private set; }
    public static bool SlidePressed { get; private set; }
    public static bool BoostPressed { get; private set; }
    public static bool StorePressed { get; private set; }
    public static bool DashPressed { get; private set; }
    public static bool FireHeld { get; private set; }

    private Rect safe;
    private Vector2 center;
    private float unit;
    private readonly Vector2[] centers = new Vector2[6];
    private readonly bool[] held = new bool[6];
    private readonly bool[] current = new bool[6];
    private readonly Image[] faces = new Image[6];
    private RectTransform root, pad, knob;
    private Sprite circle;
    private Texture2D circleTexture;
    private Font font;
    private bool enabledTouch;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (!Application.isMobilePlatform || Active) return;
        var obj = new GameObject("Mobile touch controls");
        DontDestroyOnLoad(obj);
        obj.AddComponent<MobileControls>();
    }

    private void Awake()
    {
        Active = true;
        EnhancedTouchSupport.Enable();
        enabledTouch = true;
        var canvasObject = new GameObject("Touch overlay", typeof(RectTransform), typeof(Canvas));
        canvasObject.transform.SetParent(transform, false);
        var canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1000;
        root = canvasObject.GetComponent<RectTransform>();
        font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        circleTexture = new Texture2D(64, 64, TextureFormat.RGBA32, false);
        var pixels = new Color32[64 * 64];
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
        {
            float d = Vector2.Distance(new Vector2(x, y), new Vector2(31.5f,31.5f));
            pixels[y * 64 + x] = new Color32(255,255,255,(byte)Mathf.RoundToInt(Mathf.Clamp01(32f-d)*255));
        }
        circleTexture.SetPixels32(pixels);
        circleTexture.Apply();
        circle = Sprite.Create(circleTexture, new Rect(0,0,64,64), new Vector2(.5f,.5f));
        pad = MakeCircle("Direction", new Color(.04f,.10f,.16f,.48f)).rectTransform;
        knob = MakeCircle("Stick", new Color(.62f,.89f,1f,.75f)).rectTransform;
        string[] labels = { "JUMP", "SLIDE", "BOOST", "STORE", "DASH", "FIRE" };
        for (int i = 0; i < faces.Length; i++)
        {
            faces[i] = MakeCircle(labels[i], new Color(.04f,.10f,.16f,.68f));
            var label = new GameObject("Label", typeof(RectTransform), typeof(Text));
            label.transform.SetParent(faces[i].transform, false);
            var rt = label.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            var text = label.GetComponent<Text>();
            text.font = font; text.text = labels[i]; text.color = Color.white;
            text.alignment = TextAnchor.MiddleCenter; text.raycastTarget = false;
            text.resizeTextForBestFit = true; text.resizeTextMinSize = 8; text.resizeTextMaxSize = 30;
        }
        Layout();
    }

    private Image MakeCircle(string label, Color tint)
    {
        var obj = new GameObject(label, typeof(RectTransform), typeof(Image));
        obj.transform.SetParent(root, false);
        var img = obj.GetComponent<Image>();
        img.sprite = circle; img.color = tint; img.raycastTarget = false;
        return img;
    }

    private static void Place(RectTransform r, Vector2 p, float diameter)
    {
        r.anchorMin = Vector2.zero; r.anchorMax = Vector2.zero; r.pivot = new Vector2(.5f,.5f);
        r.anchoredPosition = p; r.sizeDelta = Vector2.one * diameter;
    }

    private void Layout()
    {
        safe = Screen.safeArea;
        if (safe.width <= 0 || safe.height <= 0) safe = new Rect(0,0,Screen.width,Screen.height);
        unit = Mathf.Min(safe.height, safe.width * .60f);
        center = new Vector2(safe.xMin + unit*.19f, safe.yMin + unit*.20f);
        float right = safe.xMax;
        float bottom = safe.yMin;
        centers[0] = new Vector2(right-unit*.16f,bottom+unit*.31f);
        centers[1] = new Vector2(right-unit*.16f,bottom+unit*.12f);
        centers[2] = new Vector2(right-unit*.36f,bottom+unit*.31f);
        centers[3] = new Vector2(right-unit*.36f,bottom+unit*.12f);
        centers[4] = new Vector2(right-unit*.55f,bottom+unit*.20f);
        centers[5] = new Vector2(right-unit*.16f,bottom+unit*.50f);
        Place(pad,center,unit*.32f); Place(knob,center,unit*.115f);
        for (int i=0;i<faces.Length;i++) Place(faces[i].rectTransform,centers[i],unit*.16f);
    }

    private void Update()
    {
        if (safe != Screen.safeArea) Layout();
        Move = Vector2.zero;
        for(int i=0;i<current.Length;i++) current[i] = false;
        foreach (var touch in Touch.activeTouches)
        {
            if (touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled) continue;
            Vector2 start = touch.startScreenPosition;
            if ((start-center).sqrMagnitude <= unit*unit*.18f*.18f)
            {
                Vector2 v = Vector2.ClampMagnitude((touch.screenPosition-center)/(unit*.115f),1f);
                if (v.magnitude < .18f) v = Vector2.zero;
                if(v.sqrMagnitude > Move.sqrMagnitude) Move = v;
                continue;
            }
            for (int i=0;i<centers.Length;i++)
            {
                if ((start-centers[i]).sqrMagnitude <= unit*unit*.085f*.085f)
                { current[i] = true; break; }
            }
        }
        JumpPressed = current[0] && !held[0];
        SlidePressed = current[1] && !held[1];
        BoostPressed = current[2] && !held[2];
        StorePressed = current[3] && !held[3];
        DashPressed = current[4] && !held[4];
        FireHeld = current[5];
        for (int i=0;i<held.Length;i++)
        {
            if (held[i] != current[i]) faces[i].color = current[i] ? new Color(.12f,.60f,.82f,.85f) : new Color(.04f,.10f,.16f,.68f);
            held[i] = current[i];
        }
        knob.anchoredPosition = center + Move*unit*.105f;
    }

    private void ResetInput()
    {
        Move = Vector2.zero;
        JumpPressed = SlidePressed = BoostPressed = StorePressed = DashPressed = FireHeld = false;
        for(int i=0;i<held.Length;i++) { held[i]=false; current[i]=false; }
    }
    private void OnApplicationPause(bool pause) { if(pause) ResetInput(); }
    private void OnDestroy()
    {
        ResetInput(); Active = false;
        if(enabledTouch) EnhancedTouchSupport.Disable();
        if(circle != null) Destroy(circle);
        if(circleTexture != null) Destroy(circleTexture);
    }
}
