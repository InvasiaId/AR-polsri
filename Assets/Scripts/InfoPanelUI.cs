using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Mengatur panel informasi profil jurusan yang mengambang (Floating Info Panel).
/// Mendukung pemindahan posisi (Offset X, Y, Z), skala, ukuran, tombol close,
/// serta opsi Custom Canvas yang bisa dipindahkan secara bebas langsung di Scene/Hierarchy.
/// </summary>
public class InfoPanelUI : MonoBehaviour
{
    public static InfoPanelUI Instance;

    [Header("Pengaturan Posisi Canvas (Bisa Dipindahkan)")]
    [Tooltip("Offset posisi panel relatif terhadap maskot: X (Kanan/Kiri), Y (Tinggi/Atas), Z (Maju ke Kamera)")]
    public Vector3 offsetFromMascot = new Vector3(0.6f, 1.0f, 0.4f);

    [Tooltip("Ukuran skala panel 3D di dunia AR")]
    public Vector3 panelScale = new Vector3(0.0035f, 0.0035f, 0.0035f);

    [Tooltip("Ukuran pixel canvas (Lebar, Tinggi)")]
    public Vector2 panelSize = new Vector2(550f, 320f);

    [Tooltip("Kecepatan lerp mengikuti gerakan kamera / maskot")]
    public float followSpeed = 8f;

    [Header("Custom Canvas di Scene (Opsional)")]
    [Tooltip("Jika Anda ingin mendesain atau memindahkan Canvas sendiri langsung di Hierarchy / Scene View, masukkan GameObject Canvas Anda ke sini!")]
    public GameObject customFloatingCanvas;

    private GameObject floatingCanvasObj;
    private Canvas floatingCanvas;
    private Text titleText;
    private Text descText;
    private ScrollRect descScrollRect;
    private Font createdOsFont;
    private bool ownsRuntimeCanvas;
    private Camera cachedMainCamera;

    private Transform _trackedMascot;

    public bool IsVisible => floatingCanvasObj != null && floatingCanvasObj.activeInHierarchy;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        if (customFloatingCanvas != null)
        {
            // Gunakan Canvas yang sudah dibuat/dipindahkan manual oleh user di Scene
            floatingCanvasObj = customFloatingCanvas;
            floatingCanvas = floatingCanvasObj.GetComponent<Canvas>();
            if (floatingCanvas != null && floatingCanvas.renderMode == RenderMode.WorldSpace)
            {
                if (floatingCanvasObj.GetComponent<GraphicRaycaster>() == null)
                {
                    floatingCanvasObj.AddComponent<GraphicRaycaster>();
                }
                floatingCanvas.worldCamera = GetActiveCamera();
            }
            Text[] texts = floatingCanvasObj.GetComponentsInChildren<Text>(true);
            if (texts.Length > 0) titleText = texts[0];
            if (texts.Length > 1) descText = texts[1];
            descScrollRect = floatingCanvasObj.GetComponentInChildren<ScrollRect>(true);
        }
        else
        {
            ownsRuntimeCanvas = true;
            CreateWorldSpaceCanvas();
        }
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
        }

        if (ownsRuntimeCanvas && floatingCanvasObj != null)
        {
            Destroy(floatingCanvasObj);
            floatingCanvasObj = null;
        }

        if (createdOsFont != null)
        {
            Destroy(createdOsFont);
            createdOsFont = null;
        }
    }

    private void CreateWorldSpaceCanvas()
    {
        floatingCanvasObj = new GameObject("FloatingInfoPanel");
        floatingCanvasObj.layer = 5;
        floatingCanvas = floatingCanvasObj.AddComponent<Canvas>();
        floatingCanvas.renderMode = RenderMode.WorldSpace;
        floatingCanvas.sortingOrder = 10;
        floatingCanvas.worldCamera = GetActiveCamera();

        // KUNCI KETAJAMAN TEXT: Tambahkan CanvasScaler agar font tidak buram/pecah di AR!
        CanvasScaler scaler = floatingCanvasObj.AddComponent<CanvasScaler>();
        scaler.dynamicPixelsPerUnit = 10f;

        floatingCanvasObj.AddComponent<GraphicRaycaster>();

        RectTransform canvasRect = floatingCanvasObj.GetComponent<RectTransform>();
        canvasRect.sizeDelta = panelSize;
        floatingCanvasObj.transform.localScale = panelScale;

        Font font = GetSafeFont();

        // 1. Background: Hitam Glassmorphism Modern
        GameObject bgObj = new GameObject("Background");
        bgObj.layer = 5;
        bgObj.transform.SetParent(floatingCanvasObj.transform, false);
        Image bgImg = bgObj.AddComponent<Image>();
        bgImg.color = new Color(0.05f, 0.05f, 0.05f, 0.88f);
        RectTransform bgRect = bgObj.GetComponent<RectTransform>();
        bgRect.anchorMin = Vector2.zero; bgRect.anchorMax = Vector2.one;
        bgRect.sizeDelta = Vector2.zero;

        // 2. Garis Aksen Kiri: Putih Abu-abu Terang
        GameObject accentObj = new GameObject("Accent");
        accentObj.layer = 5;
        accentObj.transform.SetParent(floatingCanvasObj.transform, false);
        Image accentImg = accentObj.AddComponent<Image>();
        accentImg.color = new Color(0.85f, 0.85f, 0.85f, 0.85f);
        accentImg.raycastTarget = false;
        RectTransform accRect = accentObj.GetComponent<RectTransform>();
        accRect.anchorMin = new Vector2(0f, 0f); accRect.anchorMax = new Vector2(0.015f, 1f);
        accRect.sizeDelta = Vector2.zero;

        // 3. Teks Judul
        GameObject titleObj = new GameObject("Title");
        titleObj.layer = 5;
        titleObj.transform.SetParent(floatingCanvasObj.transform, false);
        titleText = titleObj.AddComponent<Text>();
        titleText.font = font;
        titleText.fontSize = 30;
        titleText.fontStyle = FontStyle.Bold;
        titleText.color = new Color(1f, 1f, 1f, 1f);
        titleText.alignment = TextAnchor.UpperLeft;
        titleText.horizontalOverflow = HorizontalWrapMode.Wrap;
        titleText.verticalOverflow = VerticalWrapMode.Truncate;
        titleText.resizeTextForBestFit = true;
        titleText.resizeTextMinSize = 18;
        titleText.resizeTextMaxSize = 32;
        titleText.raycastTarget = false;
        RectTransform tRect = titleObj.GetComponent<RectTransform>();
        tRect.anchorMin = new Vector2(0.08f, 0.75f); tRect.anchorMax = new Vector2(0.83f, 0.95f);
        tRect.sizeDelta = Vector2.zero;

        // Tombol Close (X) di Pojok Kanan Atas
        GameObject closeObj = new GameObject("CloseBtn", typeof(RectTransform), typeof(Image), typeof(Button));
        closeObj.layer = 5;
        closeObj.transform.SetParent(floatingCanvasObj.transform, false);
        RectTransform cRect = closeObj.GetComponent<RectTransform>();
        cRect.anchorMin = new Vector2(1f, 1f); cRect.anchorMax = new Vector2(1f, 1f);
        cRect.pivot = new Vector2(1f, 1f);
        cRect.anchoredPosition = new Vector2(-12f, -12f);
        cRect.sizeDelta = new Vector2(54f, 54f);

        closeObj.GetComponent<Image>().color = new Color(0.28f, 0.32f, 0.4f, 0.92f);
        Button cBtn = closeObj.GetComponent<Button>();
        cBtn.onClick.AddListener(HideInfo);

        GameObject cTxtObj = new GameObject("Icon", typeof(RectTransform), typeof(Text));
        cTxtObj.layer = 5;
        cTxtObj.transform.SetParent(closeObj.transform, false);
        Text cTxt = cTxtObj.GetComponent<Text>();
        cTxt.font = font; cTxt.fontSize = 24; cTxt.fontStyle = FontStyle.Bold;
        cTxt.color = Color.white; cTxt.alignment = TextAnchor.MiddleCenter; cTxt.text = "X";
        cTxt.raycastTarget = false;
        RectTransform ctRect = cTxtObj.GetComponent<RectTransform>();
        ctRect.anchorMin = Vector2.zero; ctRect.anchorMax = Vector2.one; ctRect.sizeDelta = Vector2.zero;

        // 4. Garis Pemisah (Separator)
        GameObject lineObj = new GameObject("Separator");
        lineObj.layer = 5;
        lineObj.transform.SetParent(floatingCanvasObj.transform, false);
        Image lineImg = lineObj.AddComponent<Image>();
        lineImg.color = new Color(1f, 1f, 1f, 0.3f);
        lineImg.raycastTarget = false;
        RectTransform lRect = lineObj.GetComponent<RectTransform>();
        lRect.anchorMin = new Vector2(0.08f, 0.72f); lRect.anchorMax = new Vector2(0.95f, 0.73f);
        lRect.sizeDelta = Vector2.zero;

        // 5. Area Scroll + Teks Deskripsi
        GameObject scrollObj = new GameObject("DescriptionScroll", typeof(RectTransform), typeof(RectMask2D), typeof(Image), typeof(ScrollRect));
        scrollObj.layer = 5;
        scrollObj.transform.SetParent(floatingCanvasObj.transform, false);
        RectTransform scrollRectTransform = scrollObj.GetComponent<RectTransform>();
        scrollRectTransform.anchorMin = new Vector2(0.08f, 0.06f);
        scrollRectTransform.anchorMax = new Vector2(0.95f, 0.68f);
        scrollRectTransform.sizeDelta = Vector2.zero;

        Image scrollBg = scrollObj.GetComponent<Image>();
        scrollBg.color = new Color(0f, 0f, 0f, 0.01f);

        GameObject contentObj = new GameObject("Content", typeof(RectTransform), typeof(Text), typeof(ContentSizeFitter));
        contentObj.layer = 5;
        contentObj.transform.SetParent(scrollObj.transform, false);
        RectTransform contentRect = contentObj.GetComponent<RectTransform>();
        contentRect.anchorMin = new Vector2(0f, 1f);
        contentRect.anchorMax = new Vector2(1f, 1f);
        contentRect.pivot = new Vector2(0.5f, 1f);
        contentRect.anchoredPosition = Vector2.zero;
        contentRect.sizeDelta = Vector2.zero;

        descText = contentObj.GetComponent<Text>();
        descText.font = font;
        descText.fontSize = 21;
        descText.color = new Color(0.92f, 0.94f, 0.98f);
        descText.alignment = TextAnchor.UpperLeft;
        descText.horizontalOverflow = HorizontalWrapMode.Wrap;
        descText.verticalOverflow = VerticalWrapMode.Overflow;
        descText.raycastTarget = false;

        ContentSizeFitter fitter = contentObj.GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        descScrollRect = scrollObj.GetComponent<ScrollRect>();
        descScrollRect.viewport = scrollRectTransform;
        descScrollRect.content = contentRect;
        descScrollRect.horizontal = false;
        descScrollRect.vertical = true;
        descScrollRect.movementType = ScrollRect.MovementType.Clamped;
        descScrollRect.scrollSensitivity = 20f;

        floatingCanvasObj.SetActive(false);
    }

    private Font GetSafeFont()
    {
        Font font = null;
        try { font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { }
        if (font == null)
        {
            Font[] allFonts = Resources.FindObjectsOfTypeAll<Font>();
            if (allFonts != null && allFonts.Length > 0) font = allFonts[0];
        }
        if (font == null)
        {
            try
            {
                createdOsFont = Font.CreateDynamicFontFromOSFont("Arial", 32);
                font = createdOsFont;
            }
            catch { }
        }
        return font;
    }

    public void ShowInfo(string title, string desc, Transform mascotTransform)
    {
        if (titleText != null)
        {
            titleText.text = string.IsNullOrWhiteSpace(title) ? "INFO JURUSAN" : title.Trim().ToUpper();
        }
        if (descText != null)
        {
            descText.text = desc ?? string.Empty;
        }
        _trackedMascot = mascotTransform;

        if (floatingCanvas != null)
        {
            floatingCanvas.worldCamera = GetActiveCamera();
        }

        // Eksekusi peletakan paksa di detik pertama agar tidak melayang dari nol
        CanvasFollowLogic(1f);

        if (floatingCanvasObj != null) floatingCanvasObj.SetActive(true);

        if (descScrollRect != null)
        {
            Canvas.ForceUpdateCanvases();
            descScrollRect.verticalNormalizedPosition = 1f;
        }
    }

    private void Update()
    {
        if (floatingCanvasObj == null || !floatingCanvasObj.activeSelf) return;

        if (_trackedMascot == null || !_trackedMascot.gameObject.activeInHierarchy)
        {
            HideInfo();
            return;
        }

        Camera cam = GetActiveCamera();
        if (cam == null) return;

        if (floatingCanvas != null && floatingCanvas.worldCamera != cam)
        {
            floatingCanvas.worldCamera = cam;
        }

        floatingCanvasObj.transform.localScale = panelScale;
        float smoothT = 1f - Mathf.Exp(-followSpeed * Time.deltaTime);
        CanvasFollowLogic(smoothT);
    }

    private void CanvasFollowLogic(float lerpSpeed)
    {
        Camera cam = GetActiveCamera();
        if (cam == null || _trackedMascot == null || floatingCanvasObj == null) return;

        // Vektor arah dari Maskot ke Kamera
        Vector3 mascotToCam = cam.transform.position - _trackedMascot.position;
        mascotToCam.y = 0f;
        if (mascotToCam.sqrMagnitude < 0.0001f) mascotToCam = _trackedMascot.forward;
        mascotToCam.Normalize();

        // Vektor Kanan relatif dari pandangan mata kamera ke Maskot
        Vector3 camRight = Vector3.Cross(mascotToCam, Vector3.up).normalized;

        Vector3 targetPos = _trackedMascot.position
            + (camRight * offsetFromMascot.x)
            + (Vector3.up * offsetFromMascot.y)
            + (mascotToCam * offsetFromMascot.z);

        floatingCanvasObj.transform.position = Vector3.Lerp(floatingCanvasObj.transform.position, targetPos, Mathf.Clamp01(lerpSpeed));
        floatingCanvasObj.transform.rotation = cam.transform.rotation;
    }

    private Camera GetActiveCamera()
    {
        if (cachedMainCamera != null && cachedMainCamera.isActiveAndEnabled)
        {
            return cachedMainCamera;
        }

        cachedMainCamera = Camera.main;
        return cachedMainCamera;
    }

    public void HideInfo()
    {
        if (floatingCanvasObj != null) floatingCanvasObj.SetActive(false);
    }
}
