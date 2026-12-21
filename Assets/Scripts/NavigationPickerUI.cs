using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

/// <summary>
/// Komponen UI Navigasi Interaktif:
/// 1. Tombol Mengambang (Floating Pill Button) "Pilih Tujuan Navigasi" / "Menuju: [Gedung]".
/// 2. Panel Bottom-Sheet Modal berisi daftar seluruh jurusan/gedung Polsri dengan info jarak fisik real-time.
/// 3. Otomatis On-Destroy Panel: Saat rute dipilih atau modal ditutup, panel langsung di-Destroy secara tuntas dari memori & Hierarchy.
/// 4. Anti-Jitter ScrollRect dan proteksi overlap tap.
/// </summary>
public class NavigationPickerUI : MonoBehaviour
{
    public static NavigationPickerUI Instance { get; private set; }

    [Header("Referensi UI Parent (Otomatis)")]
    [Tooltip("Transform GameObject 'Body' (anak dari SafeArea). Script otomatis mencari 'Body' di Hierarchy.")]
    public RectTransform bodyTransform;

    [Header("Referensi Canvas (Otomatis)")]
    public Canvas targetCanvas;

    [Header("Posisi & Ukuran Tombol")]
    [Tooltip("Posisi tombol navigasi relatif terhadap titik Body (Top-Center mengambang di bawah TopBar)")]
    public Vector2 buttonAnchoredPosition = new Vector2(0f, 0f);
    public Vector2 buttonSize = new Vector2(580f, 78f);

    [Header("Bentuk Sudut Tombol (Rounded)")]
    [Tooltip("Kelengkungan sudut tepi tombol (pixel). Default 18 = sedikit rounded modern (tidak lonjong/kapsul).")]
    [Range(6, 38)]
    public int buttonCornerRadius = 18;

    [Header("Sprite / Gambar Ikon (Bukan Teks)")]
    [Tooltip("Sprite gambar untuk ikon navigasi (misal Assets/UI/blue-circle-icon-on-transparent-background-png.png). Jika kosong, otomatis terisi dari Assets/UI/Location.png atau digenerate otomatis.")]
    public Sprite navigationIconSprite;

    [Tooltip("Sprite gambar untuk ikon navigasi saat aktif (opsional).")]
    public Sprite navigationActiveSprite;

    [Tooltip("Sprite gambar untuk chevron panah bawah (opsional).")]
    public Sprite chevronDownSprite;

    [Tooltip("Sprite gambar untuk tombol silang / batalkan (opsional).")]
    public Sprite closeCancelSprite;

    [Tooltip("Sprite gambar untuk panah kanan di daftar gedung (opsional).")]
    public Sprite chevronRightSprite;

    // Komponen UI Runtime Material 3
    private GameObject rootUIObj;
    private GameObject floatingButtonObj;
    private RectTransform floatingButtonRect;
    private Image floatingButtonBg;
    private Text floatingButtonText;
    private Text floatingButtonSubtitleText;
    private Image leadingBadgeBg;
    private Image leadingBadgeIcon;
    private GameObject trailingChevronObj;
    private Outline buttonOutline;
    private Button floatingButton;
    private Button cancelButton;

    // Sprites Material 3 (Procedural 9-Slice, Circles & Vector Icons)
    private Sprite pillSprite;
    private Sprite circleSprite;
    private Sprite cardSprite;
    private Sprite locationPinSprite;
    private Sprite chevronDownSpriteCache;
    private Sprite chevronRightSpriteCache;
    private Sprite closeCrossSpriteCache;
    private Sprite checkmarkSpriteCache;

    // Modal Popup / Bottom Sheet
    private GameObject modalRootObj;
    private GameObject backdropObj;
    private RectTransform modalContentRect;
    private Transform listContainer;
    private GameObject cancelNavCardObj;

    public bool IsModalOpen => modalRootObj != null && modalRootObj.activeSelf;

    private bool isBlockedByGeofence = false;

    /// <summary>
    /// Mengontrol visibilitas tombol navigasi dari luar (misal saat pengguna di luar area kampus).
    /// </summary>
    public void SetNavigationUIVisible(bool visible)
    {
        isBlockedByGeofence = !visible;
        if (!visible)
        {
            if (floatingButtonObj != null && floatingButtonObj.activeSelf)
            {
                floatingButtonObj.SetActive(false);
            }
            if (IsModalOpen)
            {
                CloseDestinationModal();
            }
        }
        else
        {
            if (floatingButtonObj != null && !floatingButtonObj.activeSelf && !IsModalOpen)
            {
                floatingButtonObj.SetActive(true);
            }
        }
    }

    /// <summary>
    /// Mengontrol tampilan tombol floating saat peta diperbesar (Expanded Map)
    /// </summary>
    public void SetFloatingButtonVisible(bool visible)
    {
        if (floatingButtonObj != null)
        {
            floatingButtonObj.SetActive(visible && !isBlockedByGeofence && !IsModalOpen);
        }
    }

    private Font uiFont;
    private float lastModalCloseTime = 0f;
    private Coroutine enableButtonCoroutine;

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else if (Instance != this)
        {
            Destroy(gameObject);
            return;
        }

#if UNITY_EDITOR
        if (navigationIconSprite == null)
        {
            navigationIconSprite = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>("Assets/UI/blue-circle-icon-on-transparent-background-png.png");
            if (navigationIconSprite == null)
            {
                navigationIconSprite = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>("Assets/UI/blue-circle-icon-on-transparent-background-png");
            }
        }
#endif

        uiFont = GetSafeDefaultFont();
    }

    private void Start()
    {
        if (EventSystem.current != null && Screen.dpi > 0f)
        {
            int dpiThreshold = Mathf.RoundToInt(Screen.dpi * 0.14f);
            EventSystem.current.pixelDragThreshold = Mathf.Max(EventSystem.current.pixelDragThreshold, dpiThreshold);
        }

        ResolveTargetCanvas();
        ResolveBodyTransform();

        // Normalkan scale Body jika tidak sengaja ter-scale di Hierarchy (misal scale 0.68)
        if (bodyTransform != null && bodyTransform.localScale != Vector3.one)
        {
            bodyTransform.localScale = Vector3.one;
        }

        // Jika Body adalah titik anchor marker (misal ukuran 100x100 pada y=707), pusatkan tombol di (0, 0) titik tersebut
        if (bodyTransform != null && bodyTransform.rect.height > 0 && bodyTransform.rect.height <= 250f)
        {
            if (Mathf.Approximately(buttonAnchoredPosition.y, -140f) || Mathf.Approximately(buttonAnchoredPosition.y, -20f))
            {
                buttonAnchoredPosition = Vector2.zero;
            }
        }
        else if (Mathf.Approximately(buttonAnchoredPosition.y, -140f))
        {
            buttonAnchoredPosition = new Vector2(buttonAnchoredPosition.x, -20f);
        }

        BuildRuntimeUI();

        // Hubungkan event saat target navigasi di minimap berubah
        if (OSMMinimapManager.Instance != null)
        {
            OSMMinimapManager.Instance.OnNavigationTargetChanged += OnTargetChanged;
            UpdateButtonDisplay(OSMMinimapManager.Instance.CurrentTarget);
        }
    }

    public void ResolveTargetCanvas()
    {
        if (targetCanvas != null) return;

        Canvas[] allCanvases = FindObjectsOfType<Canvas>(true);
        foreach (var c in allCanvases)
        {
            if (c.name == "Canvas" || (c.isRootCanvas && c.renderMode != RenderMode.WorldSpace))
            {
                targetCanvas = c;
                break;
            }
        }
        if (targetCanvas == null && allCanvases.Length > 0)
        {
            targetCanvas = allCanvases[0];
        }
    }

    public void ResolveBodyTransform()
    {
        if (bodyTransform != null) return;

        // 1. Cek jika script ini sendiri ditempel langsung di GameObject Body
        if (gameObject.name.Equals("Body", System.StringComparison.OrdinalIgnoreCase))
        {
            bodyTransform = GetComponent<RectTransform>();
            if (bodyTransform != null) return;
        }

        // 2. Cari anak "Body" di dalam SafeArea
        GameObject safeAreaObj = GameObject.Find("SafeArea");
        if (safeAreaObj != null)
        {
            Transform bChild = safeAreaObj.transform.Find("Body");
            if (bChild != null)
            {
                bodyTransform = bChild.GetComponent<RectTransform>();
                if (bodyTransform != null) return;
            }
        }

        // 3. Cari GameObject bernama "Body" di seluruh scene
        GameObject bodyObj = GameObject.Find("Body");
        if (bodyObj != null)
        {
            bodyTransform = bodyObj.GetComponent<RectTransform>();
            if (bodyTransform != null) return;
        }

        // 4. Cari di dalam hierarki targetCanvas (termasuk inactive)
        if (targetCanvas != null)
        {
            Transform[] allChildren = targetCanvas.GetComponentsInChildren<Transform>(true);
            foreach (var child in allChildren)
            {
                if (child.name.Equals("Body", System.StringComparison.OrdinalIgnoreCase))
                {
                    bodyTransform = child.GetComponent<RectTransform>();
                    if (bodyTransform != null) return;
                }
            }
        }

        // 5. Fallback aman jika 'Body' tidak ditemukan sama sekali di Hierarchy
        if (safeAreaObj != null)
        {
            bodyTransform = safeAreaObj.GetComponent<RectTransform>();
            Debug.LogWarning("[NavigationPickerUI] 'Body' tidak ditemukan, fallback ke SafeArea.");
        }
        else if (targetCanvas != null)
        {
            bodyTransform = targetCanvas.GetComponent<RectTransform>();
            Debug.LogWarning("[NavigationPickerUI] 'Body' tidak ditemukan, fallback ke targetCanvas.");
        }
    }

    private Sprite activeBadgeSprite;
    private RectTransform modalScrollRectTransform;
    private string activeSearchQuery = string.Empty;
    private string lastSubtitleRendered;

    private void OnDestroy()
    {
        if (OSMMinimapManager.Instance != null)
        {
            OSMMinimapManager.Instance.OnNavigationTargetChanged -= OnTargetChanged;
        }

        if (floatingButtonObj != null) Destroy(floatingButtonObj);
        if (modalRootObj != null) Destroy(modalRootObj);

        DestroyTrackedSprite(ref pillSprite);
        DestroyTrackedSprite(ref circleSprite);
        DestroyTrackedSprite(ref cardSprite);
        DestroyTrackedSprite(ref activeBadgeSprite);
        DestroyTrackedSprite(ref chevronDownSpriteCache);
        DestroyTrackedSprite(ref closeCrossSpriteCache);
        DestroyTrackedSprite(ref chevronRightSpriteCache);
        DestroyTrackedSprite(ref checkmarkSpriteCache);
        DestroyTrackedSprite(ref locationPinSprite);

        if (Instance == this)
        {
            Instance = null;
        }
    }

    private static void DestroyTrackedSprite(ref Sprite sprite)
    {
        if (sprite == null) return;
        Texture2D tex = sprite.texture;
        Destroy(sprite);
        if (tex != null) Destroy(tex);
        sprite = null;
    }

    private float navDistanceUpdateTimer = 0f;

    private void Update()
    {
        // Perbarui sisa jarak ke gedung tujuan secara berkala (setiap 0.4 detik) agar live saat pengguna berjalan
        DataMascot currentTarget = OSMMinimapManager.Instance != null ? OSMMinimapManager.Instance.CurrentTarget : null;
        if (currentTarget != null && floatingButtonSubtitleText != null)
        {
            navDistanceUpdateTimer += Time.deltaTime;
            if (navDistanceUpdateTimer >= 0.4f)
            {
                navDistanceUpdateTimer = 0f;
                UpdateLiveDistance(currentTarget);
            }
        }
    }

    private void UpdateLiveDistance(DataMascot target)
    {
        if (floatingButtonSubtitleText == null || target == null) return;

        float dist = (GPSManager.Instance != null && GPSManager.Instance.isGPSReady)
            ? GPSManager.Instance.CalculateDistanceToTarget(target.latitude, target.longitude)
            : -1f;

        if (dist < 0f)
        {
            SetSubtitleCached("Menunggu GPS yang akurat...", new Color(0.65f, 0.4f, 0.08f, 1f));
            return;
        }

        string distText = dist >= 1000f ? $"{dist / 1000f:F1} km" : $"{dist:F0} m";
        OSMMinimapManager map = OSMMinimapManager.Instance;
        if (map != null && map.IsDirectGuidance)
        {
            SetSubtitleCached($"{distText} lurus - arah tujuan saja", new Color(0.8f, 0.42f, 0.05f, 1f));
        }
        else if (dist <= 5f)
        {
            SetSubtitleCached("Anda berada di dekat titik tujuan", new Color(0.12f, 0.72f, 0.36f, 1f));
        }
        else if (map != null && map.CurrentRouteDistanceMeters > 1d && !string.IsNullOrEmpty(map.RouteStatus))
        {
            SetSubtitleCached(map.RouteStatus, new Color(0.06f, 0.44f, 0.88f, 1f));
        }
        else
        {
            string status = map != null && !string.IsNullOrEmpty(map.RouteStatus) ? map.RouteStatus : "Arah tujuan";
            SetSubtitleCached($"{distText} - {status}", new Color(0.06f, 0.44f, 0.88f, 1f));
        }
    }

    private void SetSubtitleCached(string text, Color color)
    {
        if (floatingButtonSubtitleText == null) return;
        if (lastSubtitleRendered != text)
        {
            floatingButtonSubtitleText.text = text;
            lastSubtitleRendered = text;
        }
        floatingButtonSubtitleText.color = color;
    }

    private Font GetSafeDefaultFont()
    {
        Font font = null;
        try { font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { }
        if (font == null)
        {
            try { font = Resources.GetBuiltinResource<Font>("Arial.ttf"); } catch { }
        }
        if (font == null)
        {
            Font[] allFonts = Resources.FindObjectsOfTypeAll<Font>();
            if (allFonts != null && allFonts.Length > 0)
            {
                font = allFonts[0];
            }
        }
        if (font == null)
        {
            try
            {
                string[] fonts = Font.GetOSInstalledFontNames();
                if (fonts != null && fonts.Length > 0)
                {
                    font = Font.CreateDynamicFontFromOSFont(fonts[0], 16);
                }
            }
            catch { }
        }
        return font;
    }

    private Sprite CreateRoundedRectSprite(int width, int height, int cornerRadius)
    {
        Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;

        Color[] colors = new Color[width * height];
        float r = cornerRadius;

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                float dx = 0f;
                if (x < r) dx = r - x;
                else if (x >= width - r) dx = x - (width - r - 1);

                float dy = 0f;
                if (y < r) dy = r - y;
                else if (y >= height - r) dy = y - (height - r - 1);

                float alpha = 1f;
                if (dx > 0 && dy > 0)
                {
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    alpha = Mathf.Clamp01(r - dist + 0.5f);
                }

                colors[y * width + x] = new Color(1f, 1f, 1f, alpha);
            }
        }

        tex.SetPixels(colors);
        tex.Apply();

        Vector4 border = new Vector4(cornerRadius, cornerRadius, cornerRadius, cornerRadius);
        return Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
    }

    #region Procedural Vector Sprite Generators

    private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float lenSq = ab.sqrMagnitude;
        if (lenSq < 0.0001f) return Vector2.Distance(p, a);
        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
        Vector2 proj = a + t * ab;
        return Vector2.Distance(p, proj);
    }

    private Sprite CreateChevronDownSprite(int size = 64)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;

        Color[] colors = new Color[size * size];
        float stroke = size * 0.085f;
        Vector2 a = new Vector2(size * 0.22f, size * 0.62f);
        Vector2 b = new Vector2(size * 0.50f, size * 0.34f);
        Vector2 c = new Vector2(size * 0.78f, size * 0.62f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                float d = Mathf.Min(DistanceToSegment(p, a, b), DistanceToSegment(p, b, c));
                float alpha = Mathf.Clamp01(stroke - d + 0.5f);
                colors[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
        }
        tex.SetPixels(colors);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    private Sprite CreateChevronRightSprite(int size = 64)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;

        Color[] colors = new Color[size * size];
        float stroke = size * 0.085f;
        Vector2 a = new Vector2(size * 0.36f, size * 0.78f);
        Vector2 b = new Vector2(size * 0.64f, size * 0.50f);
        Vector2 c = new Vector2(size * 0.36f, size * 0.22f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                float d = Mathf.Min(DistanceToSegment(p, a, b), DistanceToSegment(p, b, c));
                float alpha = Mathf.Clamp01(stroke - d + 0.5f);
                colors[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
        }
        tex.SetPixels(colors);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    private Sprite CreateCloseCrossSprite(int size = 64)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;

        Color[] colors = new Color[size * size];
        float stroke = size * 0.09f;
        Vector2 a1 = new Vector2(size * 0.26f, size * 0.26f);
        Vector2 a2 = new Vector2(size * 0.74f, size * 0.74f);
        Vector2 b1 = new Vector2(size * 0.26f, size * 0.74f);
        Vector2 b2 = new Vector2(size * 0.74f, size * 0.26f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                float d = Mathf.Min(DistanceToSegment(p, a1, a2), DistanceToSegment(p, b1, b2));
                float alpha = Mathf.Clamp01(stroke - d + 0.5f);
                colors[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
        }
        tex.SetPixels(colors);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    private Sprite CreateCheckmarkSprite(int size = 64)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;

        Color[] colors = new Color[size * size];
        float stroke = size * 0.09f;
        Vector2 a = new Vector2(size * 0.22f, size * 0.48f);
        Vector2 b = new Vector2(size * 0.42f, size * 0.26f);
        Vector2 c = new Vector2(size * 0.78f, size * 0.72f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                float d = Mathf.Min(DistanceToSegment(p, a, b), DistanceToSegment(p, b, c));
                float alpha = Mathf.Clamp01(stroke - d + 0.5f);
                colors[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
        }
        tex.SetPixels(colors);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    private Sprite CreateLocationPinSprite(int size = 64)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;

        Color[] colors = new Color[size * size];
        Vector2 center = new Vector2(size * 0.5f, size * 0.60f);
        float outerRadius = size * 0.28f;
        float innerRadius = size * 0.11f;
        Vector2 tip = new Vector2(size * 0.5f, size * 0.12f);

        float distTipCenter = center.y - tip.y;
        float sinTheta = Mathf.Clamp01(outerRadius / distTipCenter);
        float cosTheta = Mathf.Sqrt(Mathf.Max(0f, 1f - sinTheta * sinTheta));
        Vector2 tangentL = center + new Vector2(-outerRadius * cosTheta, -outerRadius * sinTheta);
        Vector2 tangentR = center + new Vector2(outerRadius * cosTheta, -outerRadius * sinTheta);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                float distCenter = Vector2.Distance(p, center);
                float alphaCircle = Mathf.Clamp01(outerRadius - distCenter + 0.5f);

                float alphaTriangle = 0f;
                if (p.y <= center.y && p.y >= tip.y)
                {
                    float sideL = (tangentL.x - tip.x) * (p.y - tip.y) - (tangentL.y - tip.y) * (p.x - tip.x);
                    float sideR = (tangentR.x - tip.x) * (p.y - tip.y) - (tangentR.y - tip.y) * (p.x - tip.x);
                    if (sideL >= -0.5f && sideR <= 0.5f)
                    {
                        float dL = DistanceToSegment(p, tip, tangentL);
                        float dR = DistanceToSegment(p, tip, tangentR);
                        if (p.x < tip.x) alphaTriangle = Mathf.Clamp01(dL + 0.5f);
                        else if (p.x > tip.x) alphaTriangle = Mathf.Clamp01(dR + 0.5f);
                        else alphaTriangle = 1f;
                    }
                }

                float alphaSolid = Mathf.Max(alphaCircle, alphaTriangle);
                float alphaHole = Mathf.Clamp01(distCenter - innerRadius + 0.5f);
                float finalAlpha = Mathf.Min(alphaSolid, alphaHole);

                colors[y * size + x] = new Color(1f, 1f, 1f, finalAlpha);
            }
        }
        tex.SetPixels(colors);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    public Sprite GetNavigationSprite()
    {
        if (navigationIconSprite != null) return navigationIconSprite;

#if UNITY_EDITOR
        navigationIconSprite = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>("Assets/UI/blue-circle-icon-on-transparent-background-png.png");
        if (navigationIconSprite == null)
        {
            navigationIconSprite = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>("Assets/UI/blue-circle-icon-on-transparent-background-png");
        }
        if (navigationIconSprite != null) return navigationIconSprite;
#endif

        if (locationPinSprite == null)
        {
            locationPinSprite = CreateLocationPinSprite(64);
        }
        return locationPinSprite;
    }

    public Sprite GetChevronDownSprite()
    {
        if (chevronDownSprite != null) return chevronDownSprite;
        if (chevronDownSpriteCache == null) chevronDownSpriteCache = CreateChevronDownSprite(64);
        return chevronDownSpriteCache;
    }

    public Sprite GetCloseCancelSprite()
    {
        if (closeCancelSprite != null) return closeCancelSprite;
        if (closeCrossSpriteCache == null) closeCrossSpriteCache = CreateCloseCrossSprite(64);
        return closeCrossSpriteCache;
    }

    public Sprite GetChevronRightSprite()
    {
        if (chevronRightSprite != null) return chevronRightSprite;
        if (chevronRightSpriteCache == null) chevronRightSpriteCache = CreateChevronRightSprite(64);
        return chevronRightSpriteCache;
    }

    public Sprite GetCheckmarkSprite()
    {
        if (checkmarkSpriteCache == null) checkmarkSpriteCache = CreateCheckmarkSprite(64);
        return checkmarkSpriteCache;
    }

    #endregion

#if UNITY_EDITOR
    private void OnValidate()
    {
        if (navigationIconSprite == null)
        {
            navigationIconSprite = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>("Assets/UI/blue-circle-icon-on-transparent-background-png.png");
            if (navigationIconSprite == null)
            {
                navigationIconSprite = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>("Assets/UI/blue-circle-icon-on-transparent-background-png");
            }
        }

        // Memungkinkan Anda mengubah posisi X & Y langsung di Inspector saat Play mode dan tombol langsung bergerak
        if (floatingButtonRect != null)
        {
            floatingButtonRect.anchoredPosition = buttonAnchoredPosition;
            floatingButtonRect.sizeDelta = buttonSize;
        }

        if (floatingButtonBg != null && buttonCornerRadius > 0)
        {
            pillSprite = CreateRoundedRectSprite(128, 128, buttonCornerRadius);
            floatingButtonBg.sprite = pillSprite;
        }

        if (leadingBadgeIcon != null)
        {
            leadingBadgeIcon.sprite = GetNavigationSprite();
        }
    }

    [ContextMenu("Rebuild Navigation UI")]
    public void RebuildNavigationUI()
    {
        if (floatingButtonObj != null)
        {
            DestroyImmediate(floatingButtonObj);
            floatingButtonObj = null;
        }
        if (modalRootObj != null)
        {
            DestroyImmediate(modalRootObj);
            modalRootObj = null;
        }
        BuildRuntimeUI();
    }
#endif

    #region Runtime UI Construction

    private void BuildRuntimeUI()
    {
        ResolveTargetCanvas();
        ResolveBodyTransform();

        // 1. Bersihkan tombol NavFloatingButton lama atau tombol manual di Body jika ada
        if (bodyTransform != null)
        {
            for (int i = bodyTransform.childCount - 1; i >= 0; i--)
            {
                Transform child = bodyTransform.GetChild(i);
                if (child.name == "NavFloatingButton")
                {
                    Destroy(child.gameObject);
                }
                else if (child.GetComponent<Button>() != null || child.name.ToLower().Contains("button") || child.name.ToLower().Contains("tombol") || child.name.ToLower().Contains("navigasi"))
                {
                    child.gameObject.SetActive(false);
                }
            }
        }

        // 2. Siapkan Sprite Material 3 otomatis dengan sudut sedikit rounded (bukan lonjong)
        if (pillSprite == null) pillSprite = CreateRoundedRectSprite(128, 128, buttonCornerRadius);
        if (circleSprite == null) circleSprite = CreateRoundedRectSprite(64, 64, 31);
        if (cardSprite == null) cardSprite = CreateRoundedRectSprite(64, 64, 18);

        // 3. Pasang tombol mengambang langsung di bawah titik 'Body' (SafeArea -> Body)
        Transform buttonParent = bodyTransform != null ? bodyTransform : (targetCanvas != null ? targetCanvas.transform : transform);

        CreateFloatingButton(buttonParent);

        Debug.Log($"[NavigationPickerUI] Berhasil membuat tombol navigasi Material 3 (Zero Setup) pada titik '{buttonParent.name}'!");
    }

    private void CreateFloatingButton(Transform parent)
    {
        // 1. KUNCI UTAMA: Normalkan localScale parent jika tidak sengaja ter-scale di Scene (misal scale 0.68)
        if (parent != null && parent.localScale != Vector3.one)
        {
            parent.localScale = Vector3.one;
        }

        if (pillSprite == null) pillSprite = CreateRoundedRectSprite(128, 128, buttonCornerRadius);
        if (circleSprite == null) circleSprite = CreateRoundedRectSprite(64, 64, 31);

        floatingButtonObj = new GameObject("NavFloatingButton", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
        floatingButtonObj.transform.SetParent(parent, false);

        // Abaikan auto layout dari Body (jika Body menggunakan VerticalLayoutGroup / LayoutGroup lain)
        LayoutElement layoutElement = floatingButtonObj.GetComponent<LayoutElement>();
        if (layoutElement != null)
        {
            layoutElement.ignoreLayout = true;
        }

        rootUIObj = floatingButtonObj; // Simpan referensi backward-compatibility

        floatingButtonRect = floatingButtonObj.GetComponent<RectTransform>();

        // Deteksi apakah parent adalah titik marker (seperti Body ukuran 100x100 pada y=707) atau container layar
        RectTransform parentRect = parent as RectTransform;
        bool isPointAnchor = parentRect != null && parentRect.rect.height > 0 && parentRect.rect.height <= 250f;

        if (isPointAnchor)
        {
            // Jika Body adalah titik anchor, pusatkan tombol tepat di titik Body
            floatingButtonRect.anchorMin = new Vector2(0.5f, 0.5f);
            floatingButtonRect.anchorMax = new Vector2(0.5f, 0.5f);
            floatingButtonRect.pivot = new Vector2(0.5f, 0.5f);
        }
        else
        {
            // Jika Body adalah panel/container besar, tempatkan di bagian atas
            floatingButtonRect.anchorMin = new Vector2(0.5f, 1f);
            floatingButtonRect.anchorMax = new Vector2(0.5f, 1f);
            floatingButtonRect.pivot = new Vector2(0.5f, 1f);
        }

        floatingButtonRect.anchoredPosition = buttonAnchoredPosition;
        floatingButtonRect.sizeDelta = buttonSize;
        floatingButtonRect.localScale = Vector3.one;
        floatingButtonRect.SetAsLastSibling(); // Pastikan tampil di layer terdepan dalam Body

        floatingButtonBg = floatingButtonObj.GetComponent<Image>();
        floatingButtonBg.sprite = pillSprite;
        floatingButtonBg.type = Image.Type.Sliced;
        floatingButtonBg.color = new Color(1.0f, 1.0f, 1.0f, 0.98f);

        // Bayangan Diffused Halus M3
        Shadow shadow = floatingButtonObj.AddComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, 0.16f);
        shadow.effectDistance = new Vector2(0f, -4f);

        // Stroke Hairline Border Halus M3
        buttonOutline = floatingButtonObj.AddComponent<Outline>();
        buttonOutline.effectColor = new Color(0.82f, 0.86f, 0.92f, 0.90f);
        buttonOutline.effectDistance = new Vector2(1f, -1f);

        floatingButton = floatingButtonObj.GetComponent<Button>();
        floatingButton.onClick.AddListener(() =>
        {
            // Proteksi debounce: minimal 0.35s setelah modal ditutup
            if (Time.unscaledTime >= lastModalCloseTime + 0.35f)
            {
                OpenDestinationModal();
            }
        });

        ColorBlock cb = floatingButton.colors;
        cb.normalColor = Color.white;
        cb.highlightedColor = new Color(0.96f, 0.98f, 1f, 1f);
        cb.pressedColor = new Color(0.90f, 0.94f, 0.99f, 1f);
        floatingButton.colors = cb;

        // 1. LEADING ICON BADGE (Lingkaran Tonal M3 di sebelah kiri dengan Gambar Sprite)
        GameObject badgeObj = new GameObject("LeadingBadge", typeof(RectTransform), typeof(Image));
        badgeObj.transform.SetParent(floatingButtonObj.transform, false);
        RectTransform badgeRect = badgeObj.GetComponent<RectTransform>();
        badgeRect.anchorMin = new Vector2(0f, 0.5f);
        badgeRect.anchorMax = new Vector2(0f, 0.5f);
        badgeRect.pivot = new Vector2(0.5f, 0.5f);
        badgeRect.anchoredPosition = new Vector2(32f, 0f);
        badgeRect.sizeDelta = new Vector2(46f, 46f);

        leadingBadgeBg = badgeObj.GetComponent<Image>();
        leadingBadgeBg.sprite = circleSprite;
        leadingBadgeBg.color = new Color(0.91f, 0.94f, 1.0f, 1.0f);
        leadingBadgeBg.raycastTarget = false;

        GameObject badgeIconObj = new GameObject("Icon", typeof(RectTransform), typeof(Image));
        badgeIconObj.transform.SetParent(badgeObj.transform, false);
        RectTransform btr = badgeIconObj.GetComponent<RectTransform>();
        btr.anchorMin = new Vector2(0.18f, 0.18f);
        btr.anchorMax = new Vector2(0.82f, 0.82f);
        btr.sizeDelta = Vector2.zero;

        leadingBadgeIcon = badgeIconObj.GetComponent<Image>();
        leadingBadgeIcon.sprite = GetNavigationSprite();
        leadingBadgeIcon.preserveAspect = true;
        leadingBadgeIcon.color = (navigationIconSprite != null) ? Color.white : new Color(0.08f, 0.44f, 0.88f, 1.0f);
        leadingBadgeIcon.raycastTarget = false;

        // 2. TEXT CONTAINER (Title & Subtitle kolom dua baris)
        GameObject textColObj = new GameObject("TextColumn", typeof(RectTransform));
        textColObj.transform.SetParent(floatingButtonObj.transform, false);
        RectTransform colRect = textColObj.GetComponent<RectTransform>();
        colRect.anchorMin = Vector2.zero;
        colRect.anchorMax = Vector2.one;
        colRect.offsetMin = new Vector2(68f, 8f);
        colRect.offsetMax = new Vector2(-75f, -8f);

        // Baris 1: Judul Utama
        GameObject titleObj = new GameObject("Title", typeof(RectTransform), typeof(Text));
        titleObj.transform.SetParent(textColObj.transform, false);
        RectTransform titleRect = titleObj.GetComponent<RectTransform>();
        titleRect.anchorMin = new Vector2(0f, 0.45f);
        titleRect.anchorMax = new Vector2(1f, 1f);
        titleRect.offsetMin = Vector2.zero;
        titleRect.offsetMax = Vector2.zero;
        floatingButtonText = titleObj.GetComponent<Text>();
        floatingButtonText.font = uiFont;
        floatingButtonText.fontSize = 17;
        floatingButtonText.horizontalOverflow = HorizontalWrapMode.Wrap;
        floatingButtonText.verticalOverflow = VerticalWrapMode.Truncate;
        floatingButtonText.resizeTextForBestFit = true;
        floatingButtonText.resizeTextMinSize = 13;
        floatingButtonText.resizeTextMaxSize = 18;
        floatingButtonText.fontStyle = FontStyle.Bold;
        floatingButtonText.color = new Color(0.12f, 0.15f, 0.22f, 1.0f);
        floatingButtonText.alignment = TextAnchor.MiddleLeft;
        floatingButtonText.text = "Navigasi";
        floatingButtonText.raycastTarget = false;

        // Baris 2: Subtitle Informasi
        GameObject subObj = new GameObject("Subtitle", typeof(RectTransform), typeof(Text));
        subObj.transform.SetParent(textColObj.transform, false);
        RectTransform subRect = subObj.GetComponent<RectTransform>();
        subRect.anchorMin = new Vector2(0f, 0f);
        subRect.anchorMax = new Vector2(1f, 0.48f);
        subRect.offsetMin = Vector2.zero;
        subRect.offsetMax = Vector2.zero;
        floatingButtonSubtitleText = subObj.GetComponent<Text>();
        floatingButtonSubtitleText.font = uiFont;
        floatingButtonSubtitleText.fontSize = 13;
        floatingButtonSubtitleText.horizontalOverflow = HorizontalWrapMode.Wrap;
        floatingButtonSubtitleText.verticalOverflow = VerticalWrapMode.Truncate;
        floatingButtonSubtitleText.resizeTextForBestFit = true;
        floatingButtonSubtitleText.resizeTextMinSize = 10;
        floatingButtonSubtitleText.resizeTextMaxSize = 14;
        floatingButtonSubtitleText.fontStyle = FontStyle.Normal;
        floatingButtonSubtitleText.color = new Color(0.42f, 0.48f, 0.58f, 1.0f);
        floatingButtonSubtitleText.alignment = TextAnchor.MiddleLeft;
        floatingButtonSubtitleText.text = "Ketuk untuk melihat denah kampus";
        floatingButtonSubtitleText.raycastTarget = false;

        // 3. TRAILING CHEVRON (Gambar Sprite Panah Bawah)
        trailingChevronObj = new GameObject("TrailingChevron", typeof(RectTransform), typeof(Image));
        trailingChevronObj.transform.SetParent(floatingButtonObj.transform, false);
        RectTransform chevRect = trailingChevronObj.GetComponent<RectTransform>();
        chevRect.anchorMin = new Vector2(1f, 0.5f);
        chevRect.anchorMax = new Vector2(1f, 0.5f);
        chevRect.pivot = new Vector2(0.5f, 0.5f);
        chevRect.anchoredPosition = new Vector2(-26f, 0f);
        chevRect.sizeDelta = new Vector2(30f, 30f);

        Image chevImg = trailingChevronObj.GetComponent<Image>();
        chevImg.sprite = circleSprite;
        chevImg.color = new Color(0.93f, 0.95f, 0.98f, 1.0f);
        chevImg.raycastTarget = false;

        GameObject chevIconObj = new GameObject("Icon", typeof(RectTransform), typeof(Image));
        chevIconObj.transform.SetParent(trailingChevronObj.transform, false);
        RectTransform ctRect = chevIconObj.GetComponent<RectTransform>();
        ctRect.anchorMin = new Vector2(0.24f, 0.24f);
        ctRect.anchorMax = new Vector2(0.76f, 0.76f);
        ctRect.sizeDelta = Vector2.zero;
        Image chevIcon = chevIconObj.GetComponent<Image>();
        chevIcon.sprite = GetChevronDownSprite();
        chevIcon.preserveAspect = true;
        chevIcon.color = new Color(0.38f, 0.44f, 0.54f, 1.0f);
        chevIcon.raycastTarget = false;

        // 4. TOMBOL CANCEL (Gambar Sprite Silang X, Hitbox Besar 64x64 px)
        GameObject cancelObj = new GameObject("QuickCancelBtn", typeof(RectTransform), typeof(Image), typeof(Button));
        cancelObj.transform.SetParent(floatingButtonObj.transform, false);
        RectTransform cancelRect = cancelObj.GetComponent<RectTransform>();
        cancelRect.anchorMin = new Vector2(1f, 0.5f);
        cancelRect.anchorMax = new Vector2(1f, 0.5f);
        cancelRect.pivot = new Vector2(1f, 0.5f);
        cancelRect.anchoredPosition = new Vector2(-8f, 0f);
        cancelRect.sizeDelta = new Vector2(64f, 64f);

        Image cancelImg = cancelObj.GetComponent<Image>();
        cancelImg.sprite = circleSprite;
        cancelImg.color = new Color(0.95f, 0.26f, 0.32f, 0.96f);

        Shadow cancelShadow = cancelObj.AddComponent<Shadow>();
        cancelShadow.effectColor = new Color(0f, 0f, 0f, 0.25f);
        cancelShadow.effectDistance = new Vector2(0f, -2f);

        cancelButton = cancelObj.GetComponent<Button>();
        cancelButton.onClick.AddListener(CancelActiveNavigation);

        GameObject cancelIconObj = new GameObject("Icon", typeof(RectTransform), typeof(Image));
        cancelIconObj.transform.SetParent(cancelObj.transform, false);
        RectTransform cTxtRect = cancelIconObj.GetComponent<RectTransform>();
        cTxtRect.anchorMin = new Vector2(0.30f, 0.30f);
        cTxtRect.anchorMax = new Vector2(0.70f, 0.70f);
        cTxtRect.sizeDelta = Vector2.zero;
        Image cancelIcon = cancelIconObj.GetComponent<Image>();
        cancelIcon.sprite = GetCloseCancelSprite();
        cancelIcon.preserveAspect = true;
        cancelIcon.color = Color.white;
        cancelIcon.raycastTarget = false;

        cancelObj.SetActive(false);
    }

    private void CreateModalDialog(RectTransform parent)
    {
        if (modalRootObj != null) return;

        // 1. Root Modal Container
        modalRootObj = new GameObject("ModalDialogRoot", typeof(RectTransform));
        modalRootObj.transform.SetParent(parent, false);
        RectTransform modalRootRect = modalRootObj.GetComponent<RectTransform>();
        modalRootRect.anchorMin = Vector2.zero;
        modalRootRect.anchorMax = Vector2.one;
        modalRootRect.sizeDelta = Vector2.zero;

        // 2. Backdrop Dimmer (Menutup & Destroy ketika klik di luar kartu)
        backdropObj = new GameObject("Backdrop", typeof(RectTransform), typeof(Image), typeof(Button));
        backdropObj.transform.SetParent(modalRootObj.transform, false);
        RectTransform bdRect = backdropObj.GetComponent<RectTransform>();
        bdRect.anchorMin = Vector2.zero;
        bdRect.anchorMax = Vector2.one;
        bdRect.sizeDelta = Vector2.zero;

        Image bdImg = backdropObj.GetComponent<Image>();
        bdImg.color = new Color(0f, 0f, 0f, 0.60f);

        Button bdBtn = backdropObj.GetComponent<Button>();
        bdBtn.onClick.AddListener(CloseDestinationModal);

        // 3. Card Content (Bottom Sheet / Center Dialog yang responsif)
        GameObject contentObj = new GameObject("ModalContent", typeof(RectTransform), typeof(Image));
        contentObj.transform.SetParent(modalRootObj.transform, false);
        modalContentRect = contentObj.GetComponent<RectTransform>();
        modalContentRect.anchorMin = new Vector2(0.04f, 0.08f);
        modalContentRect.anchorMax = new Vector2(0.96f, 0.85f);
        modalContentRect.offsetMin = Vector2.zero;
        modalContentRect.offsetMax = Vector2.zero;

        Image contentImg = contentObj.GetComponent<Image>();
        if (cardSprite == null) cardSprite = CreateRoundedRectSprite(64, 64, 18);
        contentImg.sprite = cardSprite;
        contentImg.type = Image.Type.Sliced;
        contentImg.color = new Color(1.0f, 1.0f, 1.0f, 0.99f);

        Shadow cardShadow = contentObj.AddComponent<Shadow>();
        cardShadow.effectColor = new Color(0f, 0f, 0f, 0.20f);
        cardShadow.effectDistance = new Vector2(0f, -6f);

        Outline cardOutline = contentObj.AddComponent<Outline>();
        cardOutline.effectColor = new Color(0.84f, 0.88f, 0.94f, 0.90f);
        cardOutline.effectDistance = new Vector2(1f, -1f);

        // Header Panel
        GameObject headerObj = new GameObject("Header", typeof(RectTransform));
        headerObj.transform.SetParent(contentObj.transform, false);
        RectTransform headerRect = headerObj.GetComponent<RectTransform>();
        headerRect.anchorMin = new Vector2(0f, 1f);
        headerRect.anchorMax = new Vector2(1f, 1f);
        headerRect.pivot = new Vector2(0.5f, 1f);
        headerRect.anchoredPosition = Vector2.zero;
        headerRect.sizeDelta = new Vector2(0f, 110f);

        // Title
        GameObject titleObj = new GameObject("TitleText", typeof(RectTransform), typeof(Text));
        titleObj.transform.SetParent(headerObj.transform, false);
        Text titleTxt = titleObj.GetComponent<Text>();
        titleTxt.font = uiFont;
        titleTxt.fontSize = 28;
        titleTxt.fontStyle = FontStyle.Bold;
        titleTxt.color = new Color(0.10f, 0.14f, 0.22f, 1.0f);
        titleTxt.text = "Navigasi";
        titleTxt.raycastTarget = false;
        RectTransform titleRect = titleObj.GetComponent<RectTransform>();
        titleRect.anchorMin = new Vector2(0f, 0.5f); titleRect.anchorMax = new Vector2(1f, 1f);
        titleRect.offsetMin = new Vector2(25f, 0f); titleRect.offsetMax = new Vector2(-85f, -12f);

        // Subtitle
        GameObject subObj = new GameObject("SubtitleText", typeof(RectTransform), typeof(Text));
        subObj.transform.SetParent(headerObj.transform, false);
        Text subTxt = subObj.GetComponent<Text>();
        subTxt.font = uiFont;
        subTxt.fontSize = 18;
        subTxt.color = new Color(0.42f, 0.48f, 0.58f, 1.0f);
        subTxt.text = "Pilih jurusan atau gedung Politeknik Negeri Sriwijaya:";
        subTxt.raycastTarget = false;
        RectTransform subRect = subObj.GetComponent<RectTransform>();
        subRect.anchorMin = new Vector2(0f, 0f); subRect.anchorMax = new Vector2(1f, 0.5f);
        subRect.offsetMin = new Vector2(25f, 10f); subRect.offsetMax = new Vector2(-85f, 0f);

        // Tombol Close (X) di Header (Hitbox Besar 72x72 px)
        GameObject closeObj = new GameObject("CloseBtn", typeof(RectTransform), typeof(Image), typeof(Button));
        closeObj.transform.SetParent(headerObj.transform, false);
        RectTransform closeRect = closeObj.GetComponent<RectTransform>();
        closeRect.anchorMin = new Vector2(1f, 1f); closeRect.anchorMax = new Vector2(1f, 1f);
        closeRect.pivot = new Vector2(1f, 1f);
        closeRect.anchoredPosition = new Vector2(-15f, -15f);
        closeRect.sizeDelta = new Vector2(72f, 72f);

        Image closeImg = closeObj.GetComponent<Image>();
        if (circleSprite == null) circleSprite = CreateRoundedRectSprite(64, 64, 31);
        closeImg.sprite = circleSprite;
        closeImg.color = new Color(0.92f, 0.94f, 0.98f, 1.0f);

        Button closeBtn = closeObj.GetComponent<Button>();
        closeBtn.onClick.AddListener(CloseDestinationModal);

        GameObject cIconObj = new GameObject("Icon", typeof(RectTransform), typeof(Image));
        cIconObj.transform.SetParent(closeObj.transform, false);
        RectTransform ciRect = cIconObj.GetComponent<RectTransform>();
        ciRect.anchorMin = new Vector2(0.28f, 0.28f);
        ciRect.anchorMax = new Vector2(0.72f, 0.72f);
        ciRect.sizeDelta = Vector2.zero;

        Image cIcon = cIconObj.GetComponent<Image>();
        cIcon.sprite = GetCloseCancelSprite();
        cIcon.preserveAspect = true;
        cIcon.color = new Color(0.25f, 0.30f, 0.40f, 1.0f);
        cIcon.raycastTarget = false;

        // Separator Header
        GameObject sepObj = new GameObject("Separator", typeof(RectTransform), typeof(Image));
        sepObj.transform.SetParent(contentObj.transform, false);
        RectTransform sepRect = sepObj.GetComponent<RectTransform>();
        sepRect.anchorMin = new Vector2(0.03f, 1f); sepRect.anchorMax = new Vector2(0.97f, 1f);
        sepRect.anchoredPosition = new Vector2(0f, -112f);
        sepRect.sizeDelta = new Vector2(0f, 1.5f);
        sepObj.GetComponent<Image>().color = new Color(0.88f, 0.91f, 0.95f, 1.0f);

        // Tombol "Batalkan Navigasi Aktif" (Hanya muncul jika sedang bernavigasi)
        // Kolom Pencarian Gedung / Jurusan
        BuildSearchBar(contentObj.transform);

        cancelNavCardObj = new GameObject("CancelNavBanner", typeof(RectTransform), typeof(Image), typeof(Button));
        cancelNavCardObj.transform.SetParent(contentObj.transform, false);
        RectTransform cNavRect = cancelNavCardObj.GetComponent<RectTransform>();
        cNavRect.anchorMin = new Vector2(0.03f, 1f); cNavRect.anchorMax = new Vector2(0.97f, 1f);
        cNavRect.pivot = new Vector2(0.5f, 1f);
        cNavRect.anchoredPosition = new Vector2(0f, -172f);
        cNavRect.sizeDelta = new Vector2(0f, 52f);

        if (cardSprite == null) cardSprite = CreateRoundedRectSprite(64, 64, 18);
        Image cancelNavImg = cancelNavCardObj.GetComponent<Image>();
        cancelNavImg.sprite = cardSprite;
        cancelNavImg.type = Image.Type.Sliced;
        cancelNavImg.color = new Color(1.0f, 0.92f, 0.92f, 1.0f);

        Outline cancelNavOutline = cancelNavCardObj.AddComponent<Outline>();
        cancelNavOutline.effectColor = new Color(0.92f, 0.35f, 0.38f, 0.60f);
        cancelNavOutline.effectDistance = new Vector2(1f, -1f);

        Button cancelNavBtn = cancelNavCardObj.GetComponent<Button>();
        cancelNavBtn.onClick.AddListener(CancelActiveNavigation);

        GameObject cNavContent = new GameObject("Content", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        cNavContent.transform.SetParent(cancelNavCardObj.transform, false);
        RectTransform cncRect = cNavContent.GetComponent<RectTransform>();
        cncRect.anchorMin = Vector2.zero;
        cncRect.anchorMax = Vector2.one;
        cncRect.offsetMin = new Vector2(16f, 0f);
        cncRect.offsetMax = new Vector2(-16f, 0f);

        HorizontalLayoutGroup hlg = cNavContent.GetComponent<HorizontalLayoutGroup>();
        hlg.childAlignment = TextAnchor.MiddleCenter;
        hlg.spacing = 10f;
        hlg.childControlWidth = false;
        hlg.childControlHeight = false;
        hlg.childForceExpandWidth = false;
        hlg.childForceExpandHeight = false;

        GameObject cNavIconObj = new GameObject("Icon", typeof(RectTransform), typeof(Image));
        cNavIconObj.transform.SetParent(cNavContent.transform, false);
        RectTransform cniRect = cNavIconObj.GetComponent<RectTransform>();
        cniRect.sizeDelta = new Vector2(20f, 20f);
        Image cniImg = cNavIconObj.GetComponent<Image>();
        cniImg.sprite = GetCloseCancelSprite();
        cniImg.preserveAspect = true;
        cniImg.color = new Color(0.85f, 0.15f, 0.18f, 1.0f);
        cniImg.raycastTarget = false;

        GameObject cNavTxtObj = new GameObject("Text", typeof(RectTransform), typeof(Text));
        cNavTxtObj.transform.SetParent(cNavContent.transform, false);
        Text cNavTxt = cNavTxtObj.GetComponent<Text>();
        cNavTxt.font = uiFont;
        cNavTxt.fontSize = 14;
        cNavTxt.fontStyle = FontStyle.Bold;
        cNavTxt.color = new Color(0.85f, 0.15f, 0.18f, 1.0f);
        cNavTxt.alignment = TextAnchor.MiddleLeft;
        cNavTxt.text = "Hentikan Rute Navigasi";
        cNavTxt.raycastTarget = false;

        // 4. Scrollable Viewport & Content Container
        GameObject scrollObj = new GameObject("ScrollView", typeof(RectTransform), typeof(ScrollRect), typeof(RectMask2D), typeof(Image));
        scrollObj.transform.SetParent(contentObj.transform, false);
        RectTransform scrollRect = scrollObj.GetComponent<RectTransform>();
        modalScrollRectTransform = scrollRect;
        scrollRect.anchorMin = new Vector2(0.03f, 0.02f);
        scrollRect.anchorMax = new Vector2(0.97f, 1f);
        scrollRect.offsetMin = new Vector2(0f, 15f);
        scrollRect.offsetMax = new Vector2(0f, -172f);

        // Graphic transparan sebagai target raycast drag di seluruh viewport (termasuk jeda antar kartu)
        Image scrollImg = scrollObj.GetComponent<Image>();
        scrollImg.color = Color.clear;
        scrollImg.raycastTarget = true;

        ScrollRect sr = scrollObj.GetComponent<ScrollRect>();
        sr.viewport = scrollRect;
        sr.horizontal = false;
        sr.vertical = true;
        sr.movementType = ScrollRect.MovementType.Clamped;
        sr.scrollSensitivity = 30f;

        GameObject containerObj = new GameObject("ListContainer", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        containerObj.transform.SetParent(scrollObj.transform, false);
        listContainer = containerObj.transform;

        RectTransform contRect = containerObj.GetComponent<RectTransform>();
        contRect.anchorMin = new Vector2(0f, 1f);
        contRect.anchorMax = new Vector2(1f, 1f);
        contRect.pivot = new Vector2(0.5f, 1f);
        contRect.sizeDelta = Vector2.zero;

        VerticalLayoutGroup vlg = containerObj.GetComponent<VerticalLayoutGroup>();
        vlg.spacing = 12;
        vlg.padding = new RectOffset(5, 5, 8, 20);
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        ContentSizeFitter csf = containerObj.GetComponent<ContentSizeFitter>();
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        sr.content = contRect;
    }

    #endregion

    #region Modal Interaction & List Populating

    public void OpenDestinationModal()
    {
        // Proteksi geofence: jangan buka modal jika pengguna sedang berada di luar area kampus
        if (isBlockedByGeofence) return;

        if (enableButtonCoroutine != null)
        {
            StopCoroutine(enableButtonCoroutine);
            enableButtonCoroutine = null;
        }

        // Jika modal belum ada atau sudah di-destroy sebelumnya, buat baru pada Canvas layar penuh
        if (modalRootObj == null)
        {
            RectTransform parentRect = targetCanvas != null ? targetCanvas.GetComponent<RectTransform>() : (bodyTransform != null ? bodyTransform : null);
            if (parentRect != null)
            {
                CreateModalDialog(parentRect);
            }
        }

        if (modalRootObj != null)
        {
            modalRootObj.SetActive(true);
            modalRootObj.transform.SetAsLastSibling();
            PopulateDestinationList();
        }

        // Sembunyikan tombol floating saat modal dibuka agar tidak menumpuk
        if (floatingButtonObj != null)
        {
            floatingButtonObj.SetActive(false);
        }
    }

    public void CloseDestinationModal()
    {
        lastModalCloseTime = Time.unscaledTime;

        // KUNCI UTAMA: Otomatis On-Destroy panel modal secara tuntas dari memori & Hierarchy
        if (modalRootObj != null)
        {
            Destroy(modalRootObj);
            modalRootObj = null;
            listContainer = null;
            cancelNavCardObj = null;
            backdropObj = null;
            Debug.Log("[NavigationPickerUI] Modal panel berhasil di-Destroy secara tuntas.");
        }

        // Tampilkan kembali tombol floating dengan delay aman (0.25s) dan menunggu jari user diangkat
        if (floatingButtonObj != null)
        {
            if (enableButtonCoroutine != null) StopCoroutine(enableButtonCoroutine);
            enableButtonCoroutine = StartCoroutine(EnableFloatingButtonDelayed());
        }
    }

    private IEnumerator EnableFloatingButtonDelayed()
    {
        yield return new WaitForSecondsRealtime(0.25f);

        // Tunggu hingga sentuhan jari / mouse benar-benar selesai dilepas
        while (Input.touchCount > 0 || Input.GetMouseButton(0))
        {
            yield return null;
        }

        bool minimapExpanded = OSMMinimapManager.Instance != null && OSMMinimapManager.Instance.IsExpanded;
        if (floatingButtonObj != null && modalRootObj == null && !isBlockedByGeofence && !minimapExpanded)
        {
            floatingButtonObj.SetActive(true);
        }
    }

    private void BuildSearchBar(Transform parentTransform)
    {
        activeSearchQuery = string.Empty;

        GameObject searchObj = new GameObject("SearchBar", typeof(RectTransform), typeof(Image));
        searchObj.transform.SetParent(parentTransform, false);
        RectTransform sRect = searchObj.GetComponent<RectTransform>();
        sRect.anchorMin = new Vector2(0.03f, 1f);
        sRect.anchorMax = new Vector2(0.97f, 1f);
        sRect.pivot = new Vector2(0.5f, 1f);
        sRect.anchoredPosition = new Vector2(0f, -114f);
        sRect.sizeDelta = new Vector2(0f, 48f);

        if (cardSprite == null) cardSprite = CreateRoundedRectSprite(64, 64, 18);
        Image sBg = searchObj.GetComponent<Image>();
        sBg.sprite = cardSprite;
        sBg.type = Image.Type.Sliced;
        sBg.color = new Color(0.94f, 0.96f, 0.99f, 1f);

        GameObject inputObj = new GameObject("SearchInput", typeof(RectTransform), typeof(InputField));
        inputObj.transform.SetParent(searchObj.transform, false);
        RectTransform inRect = inputObj.GetComponent<RectTransform>();
        inRect.anchorMin = Vector2.zero;
        inRect.anchorMax = Vector2.one;
        inRect.offsetMin = new Vector2(18f, 4f);
        inRect.offsetMax = new Vector2(-18f, -4f);

        GameObject placeholderObj = new GameObject("Placeholder", typeof(RectTransform), typeof(Text));
        placeholderObj.transform.SetParent(inputObj.transform, false);
        RectTransform phRect = placeholderObj.GetComponent<RectTransform>();
        phRect.anchorMin = Vector2.zero;
        phRect.anchorMax = Vector2.one;
        phRect.sizeDelta = Vector2.zero;
        Text phText = placeholderObj.GetComponent<Text>();
        phText.font = uiFont;
        phText.fontSize = 18;
        phText.fontStyle = FontStyle.Italic;
        phText.color = new Color(0.50f, 0.56f, 0.65f, 1f);
        phText.alignment = TextAnchor.MiddleLeft;
        phText.text = "Cari jurusan atau gedung POLSRI...";
        phText.raycastTarget = false;

        GameObject textObj = new GameObject("Text", typeof(RectTransform), typeof(Text));
        textObj.transform.SetParent(inputObj.transform, false);
        RectTransform tRect = textObj.GetComponent<RectTransform>();
        tRect.anchorMin = Vector2.zero;
        tRect.anchorMax = Vector2.one;
        tRect.sizeDelta = Vector2.zero;
        Text inputText = textObj.GetComponent<Text>();
        inputText.font = uiFont;
        inputText.fontSize = 18;
        inputText.color = new Color(0.10f, 0.14f, 0.22f, 1f);
        inputText.alignment = TextAnchor.MiddleLeft;
        inputText.supportRichText = false;

        InputField input = inputObj.GetComponent<InputField>();
        input.textComponent = inputText;
        input.placeholder = phText;
        input.onValueChanged.AddListener(query =>
        {
            activeSearchQuery = query != null ? query.Trim() : string.Empty;
            PopulateDestinationList();
        });
    }

    private void PopulateDestinationList()
    {
        if (listContainer == null) return;

        // Bersihkan item lama
        for (int i = listContainer.childCount - 1; i >= 0; i--)
        {
            Destroy(listContainer.GetChild(i).gameObject);
        }

        DataMascot currentTarget = OSMMinimapManager.Instance != null ? OSMMinimapManager.Instance.CurrentTarget : null;
        if (cancelNavCardObj != null)
        {
            cancelNavCardObj.SetActive(currentTarget != null);
        }

        if (modalScrollRectTransform != null)
        {
            modalScrollRectTransform.offsetMax = new Vector2(0f, currentTarget != null ? -232f : -172f);
        }

        DataMascot[] mascots = null;
        if (OSMMinimapManager.Instance != null)
        {
            mascots = OSMMinimapManager.Instance.GetAllDestinations();
        }
        else
        {
            mascots = FindObjectsOfType<DataMascot>(true);
        }

        if (mascots == null || mascots.Length == 0)
        {
            CreateEmptyStateNotice("Tidak ada data gedung atau jurusan yang terdeteksi di scene.");
            return;
        }

        // Urutkan berdasarkan jarak dari posisi pengguna (terdekat pertama)
        // Dan lakukan deduplikasi berdasarkan koordinat fisik nyata agar menampilkan seluruh 14 lokasi gedung POLSRI
        var sortedQuery = mascots
            .Where(m => m != null && (m.latitude != 0 || m.longitude != 0))
            .Select(m => new
            {
                Mascot = m,
                Title = m.GetDisplayTitle(),
                Distance = (GPSManager.Instance != null && GPSManager.Instance.isGPSReady)
                    ? GPSManager.Instance.CalculateDistanceToTarget(m.latitude, m.longitude)
                    : float.MaxValue
            })
            .OrderBy(item => item.Distance)
            .GroupBy(item => $"{item.Mascot.latitude:F5}_{item.Mascot.longitude:F5}")
            .Select(group => group.First());

        if (!string.IsNullOrEmpty(activeSearchQuery))
        {
            string q = activeSearchQuery;
            sortedQuery = sortedQuery.Where(item =>
                item.Title.IndexOf(q, System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                (!string.IsNullOrEmpty(item.Mascot.mascotId) && item.Mascot.mascotId.IndexOf(q, System.StringComparison.OrdinalIgnoreCase) >= 0));
        }

        var sortedList = sortedQuery.ToList();

        if (sortedList.Count == 0)
        {
            CreateEmptyStateNotice(string.IsNullOrEmpty(activeSearchQuery)
                ? "Semua koordinat gedung belum diatur (0,0)."
                : $"Tidak ada gedung yang cocok dengan \"{activeSearchQuery}\".");
            return;
        }

        Debug.Log($"[NavigationPickerUI] Menampilkan {sortedList.Count} gedung di Polsri (Unik tanpa duplikasi).");

        foreach (var item in sortedList)
        {
            CreateDestinationCard(item.Mascot, item.Distance, item.Mascot == currentTarget);
        }

        // Paksa pembaruan tata letak layout dan set posisi scroll ke puncak atas
        Canvas.ForceUpdateCanvases();
        RectTransform contRect = listContainer.GetComponent<RectTransform>();
        if (contRect != null)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(contRect);
        }
        ScrollRect listSr = listContainer.parent != null ? listContainer.parent.GetComponent<ScrollRect>() : null;
        if (listSr != null)
        {
            listSr.verticalNormalizedPosition = 1f;
        }
    }

    private void CreateDestinationCard(DataMascot mascot, float distanceMeters, bool isCurrentlyTarget)
    {
        GameObject cardObj = new GameObject($"Card_{mascot.mascotId}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
        cardObj.transform.SetParent(listContainer, false);

        LayoutElement le = cardObj.GetComponent<LayoutElement>();
        le.minHeight = 85f;
        le.preferredHeight = 85f;
        le.flexibleWidth = 1f;

        Image cardImg = cardObj.GetComponent<Image>();
        if (cardSprite == null) cardSprite = CreateRoundedRectSprite(64, 64, 18);
        cardImg.sprite = cardSprite;
        cardImg.type = Image.Type.Sliced;
        cardImg.color = isCurrentlyTarget
            ? new Color(0.90f, 0.94f, 1.0f, 1.0f)
            : new Color(0.97f, 0.98f, 1.0f, 1.0f);

        Outline cardOutline = cardObj.AddComponent<Outline>();
        cardOutline.effectColor = isCurrentlyTarget
            ? new Color(0.12f, 0.50f, 0.95f, 0.80f)
            : new Color(0.86f, 0.89f, 0.94f, 0.85f);
        cardOutline.effectDistance = new Vector2(1f, -1f);

        DataMascot target = mascot;

        // Standar Unity UI Button onClick: mendukung drag dan scroll pass-through ke ScrollRect
        Button cardBtn = cardObj.GetComponent<Button>();
        cardBtn.onClick.AddListener(() =>
        {
            SelectDestination(target);
        });

        string displayName = mascot.GetDisplayTitle();

        // 1. Badge Kiri (44x44 circular badge dengan inisial gedung/jurusan)
        GameObject iconObj = new GameObject("IconBadge", typeof(RectTransform), typeof(Image));
        iconObj.transform.SetParent(cardObj.transform, false);
        RectTransform iconRect = iconObj.GetComponent<RectTransform>();
        iconRect.anchorMin = new Vector2(0f, 0.5f);
        iconRect.anchorMax = new Vector2(0f, 0.5f);
        iconRect.pivot = new Vector2(0f, 0.5f);
        iconRect.anchoredPosition = new Vector2(18f, 0f);
        iconRect.sizeDelta = new Vector2(44f, 44f);

        Image iconImg = iconObj.GetComponent<Image>();
        if (circleSprite == null) circleSprite = CreateRoundedRectSprite(64, 64, 31);
        iconImg.sprite = circleSprite;
        iconImg.color = isCurrentlyTarget
            ? new Color(0.08f, 0.44f, 0.88f, 1.0f)
            : new Color(0.92f, 0.94f, 0.98f, 1.0f);
        iconImg.raycastTarget = false;

        GameObject badgeIconObj = new GameObject("Icon", typeof(RectTransform), typeof(Image));
        badgeIconObj.transform.SetParent(iconObj.transform, false);
        RectTransform btRect = badgeIconObj.GetComponent<RectTransform>();
        btRect.anchorMin = new Vector2(0.20f, 0.20f);
        btRect.anchorMax = new Vector2(0.80f, 0.80f);
        btRect.sizeDelta = Vector2.zero;

        Image cardIcon = badgeIconObj.GetComponent<Image>();
        cardIcon.sprite = isCurrentlyTarget ? GetCheckmarkSprite() : GetNavigationSprite();
        cardIcon.preserveAspect = true;
        cardIcon.color = isCurrentlyTarget ? Color.white : (navigationIconSprite != null ? Color.white : new Color(0.08f, 0.44f, 0.88f, 1.0f));
        cardIcon.raycastTarget = false;

        // 2. Judul Gedung / Jurusan
        GameObject nameObj = new GameObject("NameText", typeof(RectTransform), typeof(Text));
        nameObj.transform.SetParent(cardObj.transform, false);
        RectTransform nameRect = nameObj.GetComponent<RectTransform>();
        nameRect.anchorMin = new Vector2(0f, 0.5f);
        nameRect.anchorMax = new Vector2(1f, 1f);
        nameRect.offsetMin = new Vector2(76f, 0f);
        nameRect.offsetMax = new Vector2(-70f, -8f);

        Text nameTxt = nameObj.GetComponent<Text>();
        nameTxt.font = uiFont;
        nameTxt.fontSize = 22;
        nameTxt.fontStyle = FontStyle.Bold;
        nameTxt.color = isCurrentlyTarget
            ? new Color(0.06f, 0.32f, 0.75f, 1.0f)
            : new Color(0.10f, 0.14f, 0.22f, 1.0f);
        nameTxt.alignment = TextAnchor.MiddleLeft;
        nameTxt.text = displayName;
        nameTxt.raycastTarget = false;

        // 3. Subtitle Jarak
        string distString = distanceMeters < float.MaxValue
            ? (distanceMeters >= 1000f ? $"{(distanceMeters / 1000f):F1} km dari lokasi Anda" : $"{distanceMeters:F0} meter dari lokasi Anda")
            : "GPS mencari lokasi...";
        if (isCurrentlyTarget) distString = "Target Aktif - " + distString;

        GameObject distObj = new GameObject("DistText", typeof(RectTransform), typeof(Text));
        distObj.transform.SetParent(cardObj.transform, false);
        RectTransform distRect = distObj.GetComponent<RectTransform>();
        distRect.anchorMin = new Vector2(0f, 0f);
        distRect.anchorMax = new Vector2(1f, 0.5f);
        distRect.offsetMin = new Vector2(76f, 8f);
        distRect.offsetMax = new Vector2(-70f, 0f);

        Text distTxt = distObj.GetComponent<Text>();
        distTxt.font = uiFont;
        distTxt.fontSize = 16;
        distTxt.color = isCurrentlyTarget
            ? new Color(0.08f, 0.44f, 0.88f, 1.0f)
            : new Color(0.42f, 0.48f, 0.58f, 1.0f);
        distTxt.alignment = TextAnchor.MiddleLeft;
        distTxt.text = distString;
        distTxt.raycastTarget = false;

        // 4. Tombol / Status Kanan (Sprite Chevron Panah Kanan atau Badge Aktif)
        if (isCurrentlyTarget)
        {
            GameObject activeBadgeObj = new GameObject("ActiveBadge", typeof(RectTransform), typeof(Image));
            activeBadgeObj.transform.SetParent(cardObj.transform, false);
            RectTransform abRect = activeBadgeObj.GetComponent<RectTransform>();
            abRect.anchorMin = new Vector2(1f, 0.5f);
            abRect.anchorMax = new Vector2(1f, 0.5f);
            abRect.pivot = new Vector2(1f, 0.5f);
            abRect.anchoredPosition = new Vector2(-16f, 0f);
            abRect.sizeDelta = new Vector2(62f, 26f);

            Image abImg = activeBadgeObj.GetComponent<Image>();
            if (activeBadgeSprite == null)
            {
                activeBadgeSprite = CreateRoundedRectSprite(48, 24, 12);
            }
            abImg.sprite = activeBadgeSprite;
            abImg.type = Image.Type.Sliced;
            abImg.color = new Color(0.08f, 0.44f, 0.88f, 1.0f);

            GameObject atObj = new GameObject("Text", typeof(RectTransform), typeof(Text));
            atObj.transform.SetParent(activeBadgeObj.transform, false);
            RectTransform atRect = atObj.GetComponent<RectTransform>();
            atRect.anchorMin = Vector2.zero;
            atRect.anchorMax = Vector2.one;
            atRect.sizeDelta = Vector2.zero;
            Text atTxt = atObj.GetComponent<Text>();
            atTxt.font = uiFont;
            atTxt.fontSize = 11;
            atTxt.fontStyle = FontStyle.Bold;
            atTxt.color = Color.white;
            atTxt.alignment = TextAnchor.MiddleCenter;
            atTxt.text = "AKTIF";
            atTxt.raycastTarget = false;
        }
        else
        {
            GameObject arrowObj = new GameObject("ArrowIcon", typeof(RectTransform), typeof(Image));
            arrowObj.transform.SetParent(cardObj.transform, false);
            RectTransform arrowRect = arrowObj.GetComponent<RectTransform>();
            arrowRect.anchorMin = new Vector2(1f, 0.5f);
            arrowRect.anchorMax = new Vector2(1f, 0.5f);
            arrowRect.pivot = new Vector2(1f, 0.5f);
            arrowRect.anchoredPosition = new Vector2(-18f, 0f);
            arrowRect.sizeDelta = new Vector2(24f, 24f);

            Image arrowImg = arrowObj.GetComponent<Image>();
            arrowImg.sprite = GetChevronRightSprite();
            arrowImg.preserveAspect = true;
            arrowImg.color = new Color(0.48f, 0.56f, 0.68f, 1.0f);
            arrowImg.raycastTarget = false;
        }
    }

    private void CreateEmptyStateNotice(string message)
    {
        GameObject noticeObj = new GameObject("Notice", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
        noticeObj.transform.SetParent(listContainer, false);
        LayoutElement le = noticeObj.GetComponent<LayoutElement>();
        le.minHeight = 80f;
        le.preferredHeight = 80f;
        Text t = noticeObj.GetComponent<Text>();
        t.font = uiFont; t.fontSize = 20;
        t.color = new Color(0.45f, 0.50f, 0.60f, 1.0f);
        t.alignment = TextAnchor.MiddleCenter;
        t.text = message;
    }

    #endregion

    #region Navigation Control Actions

    public void SelectDestination(DataMascot mascot)
    {
        // 1. KUNCI UTAMA: Otomatis On Destroy panel modal seketika saat rute dipilih
        CloseDestinationModal();

        if (mascot == null) return;

        try
        {
            if (OSMMinimapManager.Instance != null)
            {
                OSMMinimapManager.Instance.SetNavigationTarget(mascot);
            }
            else if (ARManager.Instance != null)
            {
                ARManager.Instance.SetNavigationTarget(mascot);
            }
        }
        catch (System.Exception ex)
        {
            Debug.LogError("[NavigationPickerUI] Error saat set target navigasi: " + ex.Message);
        }
    }

    public void CancelActiveNavigation()
    {
        // Tutup & Destroy modal jika masih terbuka
        CloseDestinationModal();

        if (OSMMinimapManager.Instance != null)
        {
            OSMMinimapManager.Instance.ClearNavigation();
        }
        else if (ARManager.Instance != null)
        {
            ARManager.Instance.ClearNavigationTarget();
        }

        UpdateButtonDisplay(null);
    }

    private void OnTargetChanged(DataMascot newTarget)
    {
        UpdateButtonDisplay(newTarget);
    }

    private void UpdateButtonDisplay(DataMascot target)
    {
        if (floatingButtonText == null) return;

        if (target == null)
        {
            // --- MODE DEFAULT / IDLE (CLEAN WHITE MATERIAL 3 PILL) ---
            if (floatingButtonBg != null) floatingButtonBg.color = new Color(1.0f, 1.0f, 1.0f, 0.98f);
            if (buttonOutline != null)
            {
                buttonOutline.effectColor = new Color(0.82f, 0.86f, 0.92f, 0.90f);
            }

            if (leadingBadgeBg != null) leadingBadgeBg.color = new Color(0.91f, 0.94f, 1.0f, 1.0f);
            if (leadingBadgeIcon != null)
            {
                leadingBadgeIcon.sprite = GetNavigationSprite();
                leadingBadgeIcon.color = (navigationIconSprite != null) ? Color.white : new Color(0.08f, 0.44f, 0.88f, 1.0f);
            }

            floatingButtonText.text = "Navigasi";
            floatingButtonText.color = new Color(0.12f, 0.15f, 0.22f, 1.0f);

            if (floatingButtonSubtitleText != null)
            {
                floatingButtonSubtitleText.text = "Ketuk untuk melihat denah kampus";
                floatingButtonSubtitleText.color = new Color(0.42f, 0.48f, 0.58f, 1.0f);
            }

            if (trailingChevronObj != null) trailingChevronObj.SetActive(true);
            if (cancelButton != null) cancelButton.gameObject.SetActive(false);
            floatingButtonRect.sizeDelta = buttonSize;
        }
        else
        {
            // --- MODE NAVIGASI AKTIF (CLEAN WHITE DENGAN ACCENT BIRU MATERIAL 3) ---
            string name = target.GetDisplayTitle();

            floatingButtonBg.color = new Color(1.0f, 1.0f, 1.0f, 0.99f);
            if (buttonOutline != null)
            {
                buttonOutline.effectColor = new Color(0.12f, 0.50f, 0.95f, 0.70f);
            }

            if (leadingBadgeBg != null) leadingBadgeBg.color = new Color(0.08f, 0.44f, 0.88f, 1.0f);
            if (leadingBadgeIcon != null)
            {
                leadingBadgeIcon.sprite = (navigationActiveSprite != null) ? navigationActiveSprite : GetNavigationSprite();
                leadingBadgeIcon.color = Color.white;
            }

            floatingButtonText.text = $"Menuju: {name}";
            floatingButtonText.color = new Color(0.08f, 0.12f, 0.20f, 1.0f);

            // Perbarui teks jarak dan indikator kedatangan secara live
            UpdateLiveDistance(target);

            if (trailingChevronObj != null) trailingChevronObj.SetActive(false);
            if (cancelButton != null) cancelButton.gameObject.SetActive(true);
            floatingButtonRect.sizeDelta = new Vector2(buttonSize.x + 20f, buttonSize.y);
        }
    }

    #endregion
}
