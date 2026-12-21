using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;
using UnityEngine.EventSystems;

/// <summary>
/// Sistem Minimap Dinamis OpenStreetMap (OSM) & OSRM Routing (Gaya Gojek / Google Maps Navigation).
/// - Mengunduh potongan peta real-time dari server OpenStreetMap / CartoDB.
/// - Menghitung rute belokan jalan kaki (Walking Route) via OSRM API publik secara gratis.
/// - Memutar dan menggeser peta mengikuti arah hadap Kompas HP (trueHeading).
/// - Mendukung pembesaran peta ke mode Peta Lebar (Expanded Fullscreen Map) dengan gesture drag pan & zoom.
/// </summary>
public class OSMMinimapManager : MonoBehaviour, IPointerClickHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    public static OSMMinimapManager Instance { get; private set; }

    public enum MapStyle
    {
        [Tooltip("Peta OpenStreetMap Humanitarian (Warna bersih, sangat jelas untuk kampus & pejalan kaki, 100% GRATIS TANPA API KEY)")]
        OpenStreetMap_HOT,
        [Tooltip("Peta standar resmi OpenStreetMap (100% GRATIS TANPA API KEY)")]
        OpenStreetMap_Standard,
        [Tooltip("Peta jalan dunia Esri ArcGIS (100% GRATIS TANPA API KEY)")]
        Esri_WorldStreetMap,
        [Tooltip("CartoDB Voyager (Membutuhkan API Key dari carto.com)")]
        CartoDB_Voyager
    }

    [Header("Gaya Peta & Tampilan")]
    [Tooltip("Pilih penyedia peta. Default OpenStreetMap_HOT 100% gratis tanpa butuh API key apa pun!")]
    public MapStyle mapStyle = MapStyle.OpenStreetMap_HOT;
    [Tooltip("Opsional: Hanya diisi jika Anda memilih MapStyle CartoDB_Voyager")]
    [HideInInspector]
    public string cartoApiKey = "";
    [Range(16, 20)]
    [Tooltip("Level Zoom OSM: 18 standar, 19 dekat, 20 sangat dekat (close-up)")]
    public int zoomLevel = 19;
    [Range(1.0f, 3.0f)]
    [Tooltip("Pengali Skala Zoom Minimap: 1.0x normal, 1.5x lebih dekat, 2.0x sangat dekat, 2.5x super dekat")]
    public float mapScaleMultiplier = 1.6f;
    public float tilePixelSize = 256f;

    [Header("Referensi UI")]
    [Tooltip("Container tempat tile peta diletakkan (objek yang akan digeser & diputar)")]
    public RectTransform mapContainer;
    [Tooltip("Titik / Icon Biru pengguna yang terkunci di tengah radar")]
    public RectTransform userPin;
    [Tooltip("Komponen penggambar garis rute polyline")]
    public OSMRouteRenderer routeRenderer;
    [Tooltip("Prefab titik gedung / maskot di peta")]
    public GameObject buildingPinPrefab;

    [Header("Ukuran & Posisi Pin")]
    public Vector2 userPinSize = new Vector2(32f, 42f);
    [Tooltip("Titik tumpu Pin Pengguna. Set (0.5, 0.5) untuk tepat di tengah icon, atau (0.5, 0) untuk ujung bawah")]
    public Vector2 userPinPivot = new Vector2(0.5f, 0.5f);
    [Tooltip("Koreksi geser manual posisi pin pengguna jika ingin naik/turun")]
    public Vector2 userPinOffset = Vector2.zero;

    public Vector2 buildingPinSize = new Vector2(22f, 32f);
    [Tooltip("Titik tumpu Pin Gedung. Set (0.5, 0.5) untuk tepat di tengah")]
    public Vector2 buildingPinPivot = new Vector2(0.5f, 0.5f);
    [Tooltip("Koreksi geser manual posisi pin gedung")]
    public Vector2 buildingPinOffset = Vector2.zero;

    [Header("Navigasi & Rute")]
    [Tooltip("Maskot / Gedung tujuan aktif saat ini (Jika kosong, otomatis memilih terdekat)")]
    public DataMascot targetMascot;
    [Tooltip("Putar peta otomatis mengikuti kompas HP")]
    public bool followCompass = true;
    [Tooltip("Jika dicentang, peta tetap diam (Utara di atas) dan hanya icon panah User Pin yang berputar mengikuti arah kompas")]
    public bool rotateUserPinInsteadOfMap = true;
    [Tooltip("Seberapa sering rute diperbarui saat pengguna berjalan (detik)")]
    public float routeRefreshInterval = 6f;
    [Min(1)] public float routeMovementThresholdMeters = 8f;
    [Min(1)] public float maximumRouteSnapMeters = 25f;
    [Min(1)] public float maximumRouteDetourRatio = 3f;
    [Min(0)] public float routeDetourAllowanceMeters = 30f;
    public bool IsDirectGuidance { get; private set; }
    public string RouteStatus { get; private set; } = "";

    [Header("Testing Dari Rumah (Simulasi)")]
    [Tooltip("Centang ini jika menguji di rumah atau di Editor Unity agar minimap membaca koordinat")]
    public bool debugTestModeFromHome = false;

    [Header("Bentuk Bulat & Indikator Radar Game")]
    [Tooltip("Ubah minimap menjadi berbentuk lingkaran bulat anti-aliased modern")]
    public bool makeMinimapCircular = true;
    [Tooltip("Tampilkan pin indikator penunjuk arah di pinggiran lingkaran minimap jika gedung berada di luar pandangan (seperti game RPG/Open-world)")]
    public bool showEdgeIndicators = true;
    [Tooltip("Jika dicentang, hanya menampilkan target navigasi aktif di pinggir lingkaran")]
    public bool showOnlyTargetOnEdge = false;
    [Tooltip("Jarak inset pin dari tepi luar lingkaran (pixel)")]
    public float edgeRingPadding = 24f;

    // Circle Masking & Edge Indicators
    private Sprite circleMaskSprite;
    private Sprite circleBorderSprite;
    private GameObject edgeIndicatorsContainer;
    private Font radarFont;

    [Header("Auto Refresh & Cakupan Peta Kampus")]
    [Tooltip("Radius jangkauan tile di sekeliling user (3 = 7x7 tiles/534m, 4 = 9x9 tiles/687m)")]
    [Range(2, 5)]
    public int gridRadius = 4;

    [Tooltip("Otomatis memperbarui dan memuat ulang tile yang belum selesai terunduh")]
    public bool enableAutoRefresh = true;

    [Tooltip("Interval pengecekan auto-refresh dalam detik")]
    public float autoRefreshInterval = 3.5f;

    [Tooltip("Batas maksimal drag pan agar tepi peta kampus tidak keluar dari viewport")]
    public bool clampPanToMapBounds = true;

    public int GridSize => gridRadius * 2 + 1;
    private RawImage[,] tileImages;
    private int currentCenterTileX = -1;
    private int currentCenterTileY = -1;
    private int currentTileZoom = -1;
    private readonly Dictionary<RawImage, string> requestedTiles = new Dictionary<RawImage, string>();
    private readonly Dictionary<string, Texture2D> tileCache = new Dictionary<string, Texture2D>();
    private OsmTileCacheService tileCacheService;
    private CampusWalkingRouter walkingRouter;
    private RadarEdgeIndicatorView edgeIndicatorView;
    private Font sharedRadarFont;
    private readonly List<Sprite> ownedRuntimeSprites = new List<Sprite>();
    private double currentRouteDistanceMeters;
    private double currentRouteDurationSeconds;
    private UnityWebRequest activeRouteRequest;

    public double CurrentRouteDistanceMeters => currentRouteDistanceMeters;
    public double CurrentRouteDurationSeconds => currentRouteDurationSeconds;
    private Coroutine autoRefreshCoroutine;

    // Pin Gedung
    private Dictionary<DataMascot, RectTransform> spawnedPins = new Dictionary<DataMascot, RectTransform>();
    private DataMascot[] allMascots;

    // Rute Waypoints
    private List<GeoCoordinate> currentRouteLatLons = new List<GeoCoordinate>();
    private Coroutine routeCoroutine;
    private float routeTimer = 0f;
    private GeoCoordinate lastRouteUserPos;
    private bool hasRouteRequestPosition;
    private int routeRequestVersion;
    private bool navigationCancelled;
    private float nextRouteRetryAt;

    // Rotasi Kompas & Stabilitas Posisi
    private float currentRotZ = 0f;
    private Vector2 smoothedUserLocalPos = Vector2.zero;
    private bool isUserPosInitialized = false;

    public enum MinimapViewMode { Mini, Expanded }

    [Header("Mode Tampilan Peta")]
    public MinimapViewMode currentViewMode = MinimapViewMode.Mini;
    public bool IsExpanded => currentViewMode == MinimapViewMode.Expanded;

    // Snapshot layout awal untuk restore saat minimize
    private Transform originalParent;
    private int originalSiblingIndex;
    private Vector3 originalLocalScale;
    private Vector3 originalLocalPosition;
    private Quaternion originalLocalRotation;
    private Vector2 originalAnchorMin;
    private Vector2 originalAnchorMax;
    private Vector2 originalPivot;
    private Vector2 originalAnchoredPosition;
    private Vector2 originalSizeDelta;
    private bool layoutSnapshotTaken = false;

    // Free-Panning di mode expanded
    private Vector2 panOffset = Vector2.zero;
    private bool isDraggingMap = false;

    // UI Dialog Peta Lebar
    private GameObject expandedBackdropObj;
    private GameObject expandedControlsObj;
    private Text toastText;
    private Coroutine toastCoroutine;
    private Sprite roundedRectSprite;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else if (Instance != this)
        {
            Destroy(this);
            return;
        }

        // Inisialisasi layanan cache LRU + disk dan router jalur kampus luring
        tileCacheService = new OsmTileCacheService(maxRamTiles: 48, maxConcurrentDownloads: 2);
        walkingRouter = new CampusWalkingRouter();

        // Inisialisasi array tile sesuai radius yang diset
        tileImages = new RawImage[GridSize, GridSize];

        // Matikan script minimap lama sedini mungkin (di Awake) agar Start() miliknya tidak sempat jalan
        MinimapRadarUI oldRadar = GetComponent<MinimapRadarUI>();
        if (oldRadar != null && oldRadar.enabled)
        {
            oldRadar.enabled = false;
        }

        TakeLayoutSnapshot();
    }

    private void Start()
    {
        SetupHierarchy();
        SpawnBuildingPins();
        if (walkingRouter != null)
        {
            StartCoroutine(walkingRouter.LoadFromStreamingAssetsAsync());
        }
        StartCoroutine(InitialMapLoadRoutine());

        // Jalankan background worker auto-refresh map
        if (autoRefreshCoroutine == null && gameObject.activeInHierarchy)
        {
            autoRefreshCoroutine = StartCoroutine(AutoRefreshMapRoutine());
        }

        // Otomatis pasang NavigationPickerUI jika belum ada di scene
        if (FindObjectOfType<NavigationPickerUI>() == null)
        {
            GameObject navPickerObj = new GameObject("[NavigationPickerUI]");
            navPickerObj.AddComponent<NavigationPickerUI>();
        }
    }

    private void OnEnable()
    {
        if (autoRefreshCoroutine == null && isUserPosInitialized && gameObject.activeInHierarchy)
        {
            autoRefreshCoroutine = StartCoroutine(AutoRefreshMapRoutine());
        }
    }

    private void OnDisable()
    {
        CancelRouteRequest();
        if (autoRefreshCoroutine != null)
        {
            StopCoroutine(autoRefreshCoroutine);
            autoRefreshCoroutine = null;
        }
    }

    private void SetupHierarchy()
    {
        // Matikan script minimap lama jika terpasang di objek yang sama agar tidak bertabrakan
        MinimapRadarUI oldRadar = GetComponent<MinimapRadarUI>();
        if (oldRadar != null)
        {
            if (oldRadar.enabled)
            {
                oldRadar.enabled = false;
            }
        }

        // Selaraskan warna background Viewport agar senada dengan peta (tidak ada putih silau di pinggir)
        Image vpImg = GetComponent<Image>();
        if (vpImg != null)
        {
            vpImg.color = new Color(0.93f, 0.92f, 0.90f, 1f);
        }

        if (makeMinimapCircular)
        {
            MakeMinimapCircular();
        }

        // 1. Kunci User Pin di tengah (0,0)
        if (userPin != null)
        {
            if (mapContainer != null && userPin.parent == mapContainer)
            {
                userPin.SetParent(mapContainer.parent, true);
            }
            userPin.anchorMin = new Vector2(0.5f, 0.5f);
            userPin.anchorMax = new Vector2(0.5f, 0.5f);
            userPin.pivot = userPinPivot;
            userPin.anchoredPosition = userPinOffset;
            userPin.sizeDelta = userPinSize;
            userPin.localScale = Vector3.one;
            userPin.SetAsLastSibling();
            Image upImg = userPin.GetComponent<Image>();
            if (upImg != null) upImg.raycastTarget = false;
        }

        // 2. Setup mapContainer pivot di tengah
        if (mapContainer != null)
        {
            // Matikan gambar screenshot statis lama pada MapContainer jika ada
            Image oldImg = mapContainer.GetComponent<Image>();
            if (oldImg != null)
            {
                oldImg.enabled = false;
            }

            mapContainer.anchorMin = new Vector2(0.5f, 0.5f);
            mapContainer.anchorMax = new Vector2(0.5f, 0.5f);
            mapContainer.pivot = new Vector2(0.5f, 0.5f);

            // Hapus TileGrid lama jika sudah ada agar tidak menumpuk saat reload
            Transform oldGrid = mapContainer.Find("TileGrid");
            if (oldGrid != null)
            {
                if (Application.isPlaying) Destroy(oldGrid.gameObject);
                else DestroyImmediate(oldGrid.gameObject);
            }

            int gSize = GridSize;
            tileImages = new RawImage[gSize, gSize];

            // Buat Grid RawImage untuk tile peta kampus
            GameObject gridParent = new GameObject("TileGrid", typeof(RectTransform));
            gridParent.transform.SetParent(mapContainer, false);
            RectTransform gridRect = gridParent.GetComponent<RectTransform>();
            gridRect.anchorMin = new Vector2(0.5f, 0.5f);
            gridRect.anchorMax = new Vector2(0.5f, 0.5f);
            gridRect.pivot = new Vector2(0.5f, 0.5f);
            gridRect.anchoredPosition = Vector2.zero;

            for (int r = -gridRadius; r <= gridRadius; r++)
            {
                for (int c = -gridRadius; c <= gridRadius; c++)
                {
                    GameObject tileObj = new GameObject($"Tile_{c}_{r}", typeof(RectTransform), typeof(RawImage));
                    tileObj.transform.SetParent(gridParent.transform, false);
                    RectTransform rt = tileObj.GetComponent<RectTransform>();
                    rt.sizeDelta = new Vector2(tilePixelSize, tilePixelSize);
                    rt.anchorMin = new Vector2(0.5f, 0.5f);
                    rt.anchorMax = new Vector2(0.5f, 0.5f);
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.anchoredPosition = new Vector2(c * tilePixelSize, -r * tilePixelSize);
                    rt.localScale = Vector3.one;

                    RawImage raw = tileObj.GetComponent<RawImage>();
                    raw.color = Color.clear; // Transparan hingga texture dimuat
                    raw.raycastTarget = false;

                    tileImages[c + gridRadius, r + gridRadius] = raw;
                }
            }

            // Setup Route Renderer sebagai anak mapContainer (agar ikut berputar & bergeser)
            Transform oldRoute = mapContainer.Find("OSM_RouteLine");
            if (oldRoute != null)
            {
                routeRenderer = oldRoute.GetComponent<OSMRouteRenderer>();
            }
            if (routeRenderer == null)
            {
                GameObject routeObj = new GameObject("OSM_RouteLine", typeof(RectTransform), typeof(OSMRouteRenderer));
                routeObj.transform.SetParent(mapContainer, false);
                routeRenderer = routeObj.GetComponent<OSMRouteRenderer>();
            }
            routeRenderer.transform.SetAsLastSibling();
        }
    }

    private void SpawnBuildingPins()
    {
        allMascots = FindObjectsOfType<DataMascot>(true);
        if (buildingPinPrefab == null || mapContainer == null) return;

        // Bersihkan pin lama jika sudah ada
        foreach (var pin in spawnedPins.Values)
        {
            if (pin != null) SafeDestroyObject(pin.gameObject);
        }
        spawnedPins.Clear();

        // Ambil daftar 14 titik lokasi fisik unik di seluruh kampus
        var uniqueMascots = new List<DataMascot>();
        if (ARManager.Instance != null)
        {
            uniqueMascots = ARManager.Instance.GetUniqueLocationMascots();
        }
        else if (allMascots != null)
        {
            var grouped = System.Linq.Enumerable.GroupBy(
                System.Linq.Enumerable.Where(allMascots, m => m != null && (m.latitude != 0 || m.longitude != 0)),
                m => $"{m.latitude:F5}_{m.longitude:F5}"
            );
            foreach (var g in grouped)
            {
                uniqueMascots.Add(System.Linq.Enumerable.First(g));
            }
        }

        foreach (var mascot in uniqueMascots)
        {
            if (mascot == null) continue;

            GameObject pinObj = Instantiate(buildingPinPrefab, mapContainer);
            pinObj.name = $"Pin_{mascot.mascotId}";
            RectTransform pinRect = pinObj.GetComponent<RectTransform>();
            if (pinRect != null)
            {
                pinRect.anchorMin = new Vector2(0.5f, 0.5f);
                pinRect.anchorMax = new Vector2(0.5f, 0.5f);
                pinRect.pivot = buildingPinPivot;
                pinRect.sizeDelta = buildingPinSize;
                pinRect.localScale = Vector3.one;
                spawnedPins[mascot] = pinRect;

                // Tambahkan listener klik untuk memilih target navigasi
                Button btn = pinObj.GetComponent<Button>();
                if (btn == null) btn = pinObj.AddComponent<Button>();
                DataMascot m = mascot;
                btn.onClick.AddListener(() =>
                {
                    if (currentViewMode == MinimapViewMode.Mini)
                    {
                        ExpandMap();
                    }
                    else
                    {
                        SetNavigationTarget(m);
                        string displayName = !string.IsNullOrEmpty(m.namaJurusan) ? m.namaJurusan : m.mascotId;
                        ShowToast($"Rute menuju {displayName} dipilih 🚶");
                    }
                });
            }
        }
    }

    private IEnumerator InitialMapLoadRoutine()
    {
        // Tunggu hingga GPS siap
        while (GPSManager.Instance == null || (!GPSManager.Instance.isGPSReady && !debugTestModeFromHome))
        {
            yield return new WaitForSeconds(0.5f);
        }

        double userLat = GPSManager.Instance.currentLatitude;
        double userLon = GPSManager.Instance.currentLongitude;

        if (userLat != 0 && userLon != 0)
        {
            UpdateTiles(userLat, userLon, true);
        }
    }

    private CanvasGroup minimapCanvasGroup;

    public void SetMinimapVisibility(bool visible)
    {
        if (minimapCanvasGroup == null)
        {
            minimapCanvasGroup = GetComponent<CanvasGroup>();
            if (minimapCanvasGroup == null)
            {
                minimapCanvasGroup = gameObject.AddComponent<CanvasGroup>();
            }
        }

        minimapCanvasGroup.alpha = visible ? 1f : 0f;
        minimapCanvasGroup.blocksRaycasts = visible;
        minimapCanvasGroup.interactable = visible;

        Transform borderParent = originalParent != null ? originalParent : transform.parent;
        Transform borderTrans = borderParent != null ? borderParent.Find("MinimapRadarBorder") : null;
        if (borderTrans != null)
        {
            borderTrans.gameObject.SetActive(visible && makeMinimapCircular && currentViewMode != MinimapViewMode.Expanded);
        }

        if (edgeIndicatorsContainer != null)
        {
            edgeIndicatorsContainer.SetActive(visible && makeMinimapCircular && showEdgeIndicators && currentViewMode != MinimapViewMode.Expanded);
        }

        if (!visible && expandedBackdropObj != null && expandedBackdropObj.activeSelf)
        {
            expandedBackdropObj.SetActive(false);
        }

        if (!visible && currentViewMode == MinimapViewMode.Expanded)
        {
            MinimizeMap();
        }
    }

    private float lastPinchDistance;

    private void HandleExpandedPinchZoom()
    {
        if (Input.touchCount != 2)
        {
            lastPinchDistance = 0f;
            return;
        }

        Touch t0 = Input.GetTouch(0);
        Touch t1 = Input.GetTouch(1);
        float currentDist = Vector2.Distance(t0.position, t1.position);

        if (t0.phase == TouchPhase.Began || t1.phase == TouchPhase.Began || lastPinchDistance <= 0.01f)
        {
            lastPinchDistance = currentDist;
            return;
        }

        float delta = currentDist - lastPinchDistance;
        lastPinchDistance = currentDist;

        if (Mathf.Abs(delta) > 1.5f)
        {
            AdjustZoom(delta * 0.0045f);
        }
    }

    private void Update()
    {
        if (GPSManager.Instance == null || (!GPSManager.Instance.isGPSReady && !debugTestModeFromHome))
        {
            SetMinimapVisibility(false);
            if (routeCoroutine != null) CancelRouteRequest();
            return;
        }

        double userLat = GPSManager.Instance.currentLatitude;
        double userLon = GPSManager.Instance.currentLongitude;

        if (userLat == 0 || userLon == 0) return;

        // Pengecekan Batas Kampus: Jika user di luar area POLSRI, sembunyikan visual radar minimap
        bool isInside = true;
        if (CampusMapManager.Instance != null && !debugTestModeFromHome)
        {
            isInside = CampusMapManager.Instance.IsInsideCampus(userLat, userLon);
        }

        SetMinimapVisibility(isInside);

        if (!isInside)
        {
            if (routeCoroutine != null) CancelRouteRequest();
            if (routeRenderer != null) routeRenderer.ClearRoute();
            return;
        }

        if (currentViewMode == MinimapViewMode.Expanded)
        {
            HandleExpandedPinchZoom();
        }
        else
        {
            lastPinchDistance = 0f;
        }

        // 1. Cek & Muat Tile Peta jika berpindah grid
        UpdateTiles(userLat, userLon, false);

        // 2. Hitung Posisi Pixel User di atas Peta (Kompensasi -0.5f karena pivot tile berada di tengah)
        Vector2 userLocalPosOnMap = ToLocalMapPosition(userLat, userLon);

        if (!isUserPosInitialized)
        {
            smoothedUserLocalPos = userLocalPosOnMap;
            isUserPosInitialized = true;
        }
        else
        {
            smoothedUserLocalPos = Vector2.Lerp(smoothedUserLocalPos, userLocalPosOnMap, Time.deltaTime * 6f);
        }

        // 3. Rotasi Kompas & Geser Peta
        float effectiveScale = Mathf.Max(0.5f, mapScaleMultiplier);
        mapContainer.localScale = new Vector3(effectiveScale, effectiveScale, 1f);

        if (currentViewMode == MinimapViewMode.Expanded)
        {
            // MODE EXPANDED (North-Up): Peta lurus menghadap Utara, posisi digeser panOffset
            mapContainer.localRotation = Quaternion.identity;

            if (clampPanToMapBounds)
            {
                // Batasi drag agar tepi peta kampus tidak keluar dari batas tile yang sudah dimuat
                float maxPan = (gridRadius - 0.8f) * tilePixelSize * effectiveScale;
                panOffset.x = Mathf.Clamp(panOffset.x, -maxPan, maxPan);
                panOffset.y = Mathf.Clamp(panOffset.y, -maxPan, maxPan);
            }

            mapContainer.anchoredPosition = -smoothedUserLocalPos * effectiveScale + panOffset;

            // Icon pin user berputar sesuai arah hadap kompas HP
            if (userPin != null)
            {
                float targetHeading = GPSManager.Instance.trueHeading;
                userPin.localRotation = Quaternion.Euler(0, 0, -targetHeading);
                userPin.anchoredPosition = userPinOffset + panOffset;
            }
        }
        else
        {
            // MODE MINI: Mengikuti kompas / heading
            if (followCompass)
            {
                if (rotateUserPinInsteadOfMap)
                {
                    // Mode 1: Peta tetap menghadap Utara, icon User Pin yang berputar
                    mapContainer.localRotation = Quaternion.identity;
                    mapContainer.anchoredPosition = -smoothedUserLocalPos * effectiveScale;

                    float targetHeading = GPSManager.Instance.trueHeading;
                    currentRotZ = Mathf.LerpAngle(currentRotZ, targetHeading, Time.deltaTime * 6f);
                    if (userPin != null)
                    {
                        userPin.localRotation = Quaternion.Euler(0, 0, -currentRotZ);
                        userPin.anchoredPosition = userPinOffset;
                    }
                }
                else
                {
                    // Mode 2 (Default / Heading Up): Peta berputar mulus tepat di poros titik user
                    float targetRotationZ = GPSManager.Instance.trueHeading;
                    currentRotZ = Mathf.LerpAngle(currentRotZ, targetRotationZ, Time.deltaTime * 6f);
                    mapContainer.localRotation = Quaternion.Euler(0, 0, currentRotZ);

                    // KUNCI: targetAnchoredPos dihitung sinkron langsung dari currentRotZ pada frame yang sama persis
                    // Tanpa lerp kedua pada posisi terrotasi, sehingga titik user di layar 100% terkunci di tengah radar!
                    Vector3 rotatedOffset = Quaternion.Euler(0, 0, currentRotZ) * new Vector3(smoothedUserLocalPos.x * effectiveScale, smoothedUserLocalPos.y * effectiveScale, 0f);
                    mapContainer.anchoredPosition = new Vector2(-rotatedOffset.x, -rotatedOffset.y);

                    if (userPin != null)
                    {
                        userPin.localRotation = Quaternion.identity; // Pin tetap tegak ke atas
                        userPin.anchoredPosition = userPinOffset;
                    }
                }
            }
            else
            {
                mapContainer.localRotation = Quaternion.identity;
                mapContainer.anchoredPosition = -smoothedUserLocalPos * effectiveScale;
                if (userPin != null)
                {
                    userPin.localRotation = Quaternion.identity;
                    userPin.anchoredPosition = userPinOffset;
                }
            }
        }

        // Pastikan User Pin tetap terkunci di tengah radar dan tidak berada di dalam mapContainer
        if (userPin != null)
        {
            if (mapContainer != null && userPin.parent == mapContainer)
            {
                userPin.SetParent(mapContainer.parent, false);
            }
            userPin.anchorMin = new Vector2(0.5f, 0.5f);
            userPin.anchorMax = new Vector2(0.5f, 0.5f);
            userPin.pivot = userPinPivot;
            if (currentViewMode == MinimapViewMode.Expanded)
            {
                userPin.anchoredPosition = userPinOffset + panOffset;
            }
            else
            {
                userPin.anchoredPosition = userPinOffset;
                userPin.SetAsLastSibling();
            }
        }

        // 4. Perbarui Posisi Titik Gedung di atas Peta
        UpdateBuildingPinPositions();

        // 4b. Perbarui Indikator Penunjuk Arah di Pinggir Lingkaran Minimap (Radar Edge Indicators)
        if (makeMinimapCircular && showEdgeIndicators && currentViewMode != MinimapViewMode.Expanded)
        {
            UpdateEdgeIndicators(userLat, userLon, effectiveScale);
        }
        else if (edgeIndicatorsContainer != null && edgeIndicatorsContainer.activeSelf)
        {
            edgeIndicatorsContainer.SetActive(false);
        }

        // 5. Perbarui Titik Garis Rute di atas Peta
        UpdateRouteMeshPositions();

        // 6. Refresh Rute OSRM secara berkala
        routeTimer += Time.deltaTime;
        if (routeTimer >= Mathf.Max(3f, routeRefreshInterval) && !navigationCancelled && routeCoroutine == null)
        {
            routeTimer = 0f;
            GeoCoordinate currentUserPos = new GeoCoordinate(userLat, userLon);
            if (!hasRouteRequestPosition || GeoNavigation.Distance(currentUserPos, lastRouteUserPos) >= routeMovementThresholdMeters
                || IsDirectGuidance && Time.unscaledTime >= nextRouteRetryAt)
            {
                RequestRouteUpdate();
            }
        }
    }

    #region Tile Management & Auto Refresh

    private IEnumerator AutoRefreshMapRoutine()
    {
        while (true)
        {
            yield return new WaitForSeconds(autoRefreshInterval);

            if (!enableAutoRefresh) continue;
            if (GPSManager.Instance == null || (!GPSManager.Instance.isGPSReady && !debugTestModeFromHome)) continue;

            double userLat = GPSManager.Instance.currentLatitude;
            double userLon = GPSManager.Instance.currentLongitude;
            if (userLat == 0 || userLon == 0) continue;

            // Periksa apakah ada tile di area kampus yang masih kosong / belum selesai terunduh
            if (tileImages != null && currentCenterTileX >= 0)
            {
                int gSize = GridSize;
                int refreshedCount = 0;

                for (int r = -gridRadius; r <= gridRadius; r++)
                {
                    for (int c = -gridRadius; c <= gridRadius; c++)
                    {
                        int idxC = c + gridRadius;
                        int idxR = r + gridRadius;
                        if (idxC < 0 || idxC >= gSize || idxR < 0 || idxR >= gSize) continue;

                        RawImage rawImg = tileImages[idxC, idxR];
                        if (rawImg != null && (rawImg.texture == null || rawImg.color.a < 0.1f))
                        {
                            int tileX = currentCenterTileX + c;
                            int tileY = currentCenterTileY + r;
                            StartCoroutine(LoadTileRoutine(tileX, tileY, rawImg, 0));
                            refreshedCount++;
                        }
                    }
                }

                if (refreshedCount > 0)
                {
                    Debug.Log($"[OSMMinimap] Auto-refresh memuat ulang {refreshedCount} tile kampus yang belum terunduh.");
                }
            }
        }
    }

    public void RefreshMap(bool forceReload = false)
    {
        if (GPSManager.Instance == null) return;
        double userLat = GPSManager.Instance.currentLatitude;
        double userLon = GPSManager.Instance.currentLongitude;
        if (userLat == 0 || userLon == 0) return;

        if (forceReload)
        {
            if (tileCacheService != null)
            {
                tileCacheService.Dispose();
                tileCacheService = new OsmTileCacheService(maxRamTiles: 48, maxConcurrentDownloads: 2);
            }

            foreach (var tex in tileCache.Values)
            {
                if (tex != null) Destroy(tex);
            }
            tileCache.Clear();
        }

        UpdateTiles(userLat, userLon, forceReload);
        ShowToast(forceReload ? "Peta kampus dimuat ulang penuh" : "Memperbarui peta kampus");
    }

    private void UpdateTiles(double lat, double lon, bool forceReload)
    {
        MapTileCoordinate tilePos = WorldToTilePos(lat, lon, zoomLevel);
        int centerX = (int)Math.Floor(tilePos.x);
        int centerY = (int)Math.Floor(tilePos.y);

        if (!forceReload && currentTileZoom == zoomLevel && centerX == currentCenterTileX && centerY == currentCenterTileY)
            return;

        int diffX = centerX - currentCenterTileX;
        int diffY = centerY - currentCenterTileY;
        if (currentTileZoom != zoomLevel) isUserPosInitialized = false;
        if (isUserPosInitialized && currentCenterTileX >= 0 && (diffX != 0 || diffY != 0))
        {
            smoothedUserLocalPos.x -= diffX * tilePixelSize;
            smoothedUserLocalPos.y += diffY * tilePixelSize;
        }

        currentCenterTileX = centerX;
        currentCenterTileY = centerY;
        currentTileZoom = zoomLevel;

        if (tileImages == null) return;
        int gSize = GridSize;

        // Urutkan pemuatan tile dari tengah (spiral/outward) agar titik user muncul seketika
        var loadOffsets = new System.Collections.Generic.List<Vector2Int>();
        for (int r = -gridRadius; r <= gridRadius; r++)
        {
            for (int c = -gridRadius; c <= gridRadius; c++)
            {
                loadOffsets.Add(new Vector2Int(c, r));
            }
        }
        loadOffsets.Sort((a, b) => (a.x * a.x + a.y * a.y).CompareTo(b.x * b.x + b.y * b.y));

        foreach (var offset in loadOffsets)
        {
            int c = offset.x;
            int r = offset.y;
            int idxC = c + gridRadius;
            int idxR = r + gridRadius;
            if (idxC < 0 || idxC >= gSize || idxR < 0 || idxR >= gSize) continue;

            int tileX = centerX + c;
            int tileY = centerY + r;
            RawImage rawImg = tileImages[idxC, idxR];
            if (rawImg != null)
            {
                if (forceReload)
                {
                    rawImg.texture = null;
                    rawImg.color = Color.clear;
                }
                StartCoroutine(LoadTileRoutine(tileX, tileY, rawImg, 0));
            }
        }
    }

    private IEnumerator LoadTileRoutine(int x, int y, RawImage targetImage, int retryCount = 0)
    {
        string cacheKey = $"{zoomLevel}_{x}_{y}_{mapStyle}";
        string tileUrl = GetTileUrlWithFallback(x, y, zoomLevel, retryCount);

        if (!OsmTileCacheService.IsSafeHttpsUrl(tileUrl))
        {
            Debug.LogWarning($"[OSMMinimap] URL tile ditolak karena bukan HTTPS: {tileUrl}");
            yield break;
        }

        if (targetImage == null) yield break;
        if (retryCount == 0) requestedTiles[targetImage] = cacheKey;
        if (!requestedTiles.TryGetValue(targetImage, out string requestedKey) || requestedKey != cacheKey) yield break;

        targetImage.texture = null;
        targetImage.color = Color.clear;

        if (tileCacheService == null)
        {
            tileCacheService = new OsmTileCacheService(maxRamTiles: 48, maxConcurrentDownloads: 2);
        }

        if (tileCacheService.TryGetCachedTile(cacheKey, out Texture2D ramTex) ||
            tileCacheService.TryLoadFromDisk(cacheKey, out ramTex))
        {
            if (targetImage != null && ramTex != null)
            {
                targetImage.texture = ramTex;
                targetImage.color = Color.white;
            }
            yield break;
        }

        while (!tileCacheService.TryAcquireDownloadSlot(cacheKey))
        {
            if (tileCacheService.TryGetCachedTile(cacheKey, out Texture2D sharedTex))
            {
                if (targetImage != null && sharedTex != null &&
                    requestedTiles.TryGetValue(targetImage, out string matchKey) && matchKey == cacheKey)
                {
                    targetImage.texture = sharedTex;
                    targetImage.color = Color.white;
                }
                yield break;
            }
            yield return null;
        }

        Texture2D loadedTex = null;
        try
        {
            using (UnityWebRequest uwr = tileCacheService.CreateTileWebRequest(tileUrl))
            {
                yield return uwr.SendWebRequest();
                loadedTex = tileCacheService.CompleteDownloadFromRequest(cacheKey, uwr);
            }
        }
        finally
        {
            tileCacheService.ReleaseDownloadSlot(cacheKey);
        }

        if (loadedTex != null)
        {
            if (targetImage != null && requestedTiles.TryGetValue(targetImage, out string currentKey) && currentKey == cacheKey)
            {
                targetImage.texture = loadedTex;
                targetImage.color = Color.white;
            }
            yield break;
        }

        if (retryCount < 3 && targetImage != null &&
            requestedTiles.TryGetValue(targetImage, out string retryKey) && retryKey == cacheKey)
        {
            yield return new WaitForSeconds(0.6f * (retryCount + 1));
            if (targetImage != null && (targetImage.texture == null || targetImage.color.a < 0.1f))
            {
                StartCoroutine(LoadTileRoutine(x, y, targetImage, retryCount + 1));
            }
        }
    }

    private string GetTileUrlWithFallback(int x, int y, int z, int retryCount)
    {
        // Percobaan 0: Coba server mapStyle yang dipilih user di Inspector
        if (retryCount == 0)
        {
            return GetTileUrl(x, y, z, mapStyle);
        }

        // Percobaan 1: Fallback ke OpenStreetMap HOT (Sangat jelas & cepat untuk pejalan kaki)
        if (retryCount == 1)
        {
            string[] hotSub = { "a", "b", "c" };
            string s = hotSub[UnityEngine.Random.Range(0, hotSub.Length)];
            return $"https://{s}.tile.openstreetmap.fr/hot/{z}/{x}/{y}.png";
        }

        // Percobaan 2: Fallback ke OpenStreetMap Standard
        if (retryCount == 2)
        {
            string[] osmSub = { "a", "b", "c" };
            string s = osmSub[UnityEngine.Random.Range(0, osmSub.Length)];
            return $"https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png";
        }

        // Percobaan 3+: Fallback ke Esri World Street Map
        return $"https://server.arcgisonline.com/ArcGIS/rest/services/World_Street_Map/MapServer/tile/{z}/{y}/{x}";
    }

    private string GetTileUrl(int x, int y, int z, MapStyle style)
    {
        switch (style)
        {
            case MapStyle.OpenStreetMap_HOT:
                string[] hotSub = { "a", "b", "c" };
                string sHot = hotSub[UnityEngine.Random.Range(0, hotSub.Length)];
                return $"https://{sHot}.tile.openstreetmap.fr/hot/{z}/{x}/{y}.png";

            case MapStyle.OpenStreetMap_Standard:
                string[] osmSub = { "a", "b", "c" };
                string sOsm = osmSub[UnityEngine.Random.Range(0, osmSub.Length)];
                return $"https://{sOsm}.tile.openstreetmap.org/{z}/{x}/{y}.png";

            case MapStyle.Esri_WorldStreetMap:
                return $"https://server.arcgisonline.com/ArcGIS/rest/services/World_Street_Map/MapServer/tile/{z}/{y}/{x}";

            case MapStyle.CartoDB_Voyager:
                string[] subdomains = { "a", "b", "c", "d" };
                string sub = subdomains[UnityEngine.Random.Range(0, subdomains.Length)];
                return $"https://{sub}.basemaps.cartocdn.com/rastertiles/voyager/{z}/{x}/{y}.png";

            default:
                return $"https://tile.openstreetmap.org/{z}/{x}/{y}.png";
        }
    }

    #endregion

    #region Building Pins & Navigation Target

    public event System.Action<DataMascot> OnNavigationTargetChanged;
    public DataMascot CurrentTarget => targetMascot;

    public void SetNavigationTarget(DataMascot mascot)
    {
        if (mascot == null)
        {
            ClearNavigation();
            return;
        }
        if (ARManager.Instance != null) mascot = ARManager.Instance.ResolveCanonicalMascot(mascot);
        if (targetMascot == mascot) return;
        CancelRouteRequest();
        navigationCancelled = false;
        hasRouteRequestPosition = false;
        currentRouteLatLons.Clear();
        if (routeRenderer != null) routeRenderer.ClearRoute();
        IsDirectGuidance = false;
        RouteStatus = "Mencari rute jalan...";
        targetMascot = mascot;
        Debug.Log($"[OSMMinimap] Target navigasi diubah ke: {(mascot != null ? mascot.mascotId : "None")}");
        OnNavigationTargetChanged?.Invoke(targetMascot);
        RequestRouteUpdate();
    }

    public void ClearNavigation()
    {
        targetMascot = null;
        navigationCancelled = true;
        CancelRouteRequest();
        IsDirectGuidance = false;
        RouteStatus = "";
        currentRouteDistanceMeters = 0d;
        currentRouteDurationSeconds = 0d;
        currentRouteLatLons.Clear();
        if (routeRenderer != null) routeRenderer.ClearRoute();
        Debug.Log("[OSMMinimap] Navigasi dibatalkan.");
        OnNavigationTargetChanged?.Invoke(null);
    }

    public DataMascot[] GetAllDestinations()
    {
        if (ARManager.Instance != null)
        {
            var uniques = ARManager.Instance.GetUniqueLocationMascots();
            if (uniques != null && uniques.Count > 0) return uniques.ToArray();
        }

        if (allMascots == null || allMascots.Length == 0)
        {
            allMascots = FindObjectsOfType<DataMascot>(true);
        }
        return allMascots;
    }

    private void UpdateBuildingPinPositions()
    {
        if (currentCenterTileX < 0) return;

        foreach (var pair in spawnedPins)
        {
            DataMascot mascot = pair.Key;
            RectTransform pinRect = pair.Value;

            if (mascot == null || pinRect == null) continue;

            pinRect.pivot = buildingPinPivot;
            pinRect.anchoredPosition = ToLocalMapPosition(mascot.latitude, mascot.longitude) + buildingPinOffset;

            // Lawan arah putaran dan pengali skala agar ukuran pin tetap proporsional
            float invScale = 1f / Mathf.Max(0.5f, mapScaleMultiplier);
            pinRect.localScale = new Vector3(invScale, invScale, 1f);

            if (currentViewMode == MinimapViewMode.Expanded)
            {
                pinRect.localRotation = Quaternion.identity;
            }
            else if (followCompass && !rotateUserPinInsteadOfMap)
            {
                pinRect.localRotation = Quaternion.Euler(0, 0, -currentRotZ);
            }
            else
            {
                pinRect.localRotation = Quaternion.identity;
            }
        }
    }

    #endregion

    #region Expanded Map Modal & Controls

    private Canvas GetRootCanvas()
    {
        Canvas canvas = GetComponentInParent<Canvas>();
        if (canvas != null)
        {
            Canvas root = canvas.rootCanvas;
            if (root != null) return root;
            return canvas;
        }
        return FindObjectOfType<Canvas>();
    }

    private void TakeLayoutSnapshot()
    {
        if (layoutSnapshotTaken) return;

        RectTransform rt = GetComponent<RectTransform>();
        if (rt == null) return;

        originalParent = transform.parent;
        originalSiblingIndex = transform.GetSiblingIndex();
        originalLocalScale = transform.localScale;
        originalLocalPosition = transform.localPosition;
        originalLocalRotation = transform.localRotation;
        originalAnchorMin = rt.anchorMin;
        originalAnchorMax = rt.anchorMax;
        originalPivot = rt.pivot;
        originalAnchoredPosition = rt.anchoredPosition;
        originalSizeDelta = rt.sizeDelta;

        layoutSnapshotTaken = true;
    }

    private void RestoreLayoutSnapshot()
    {
        if (!layoutSnapshotTaken) return;

        RectTransform rt = GetComponent<RectTransform>();
        if (rt == null) return;

        if (originalParent != null && transform.parent != originalParent)
        {
            transform.SetParent(originalParent, false);
        }
        transform.SetSiblingIndex(originalSiblingIndex);
        transform.localScale = originalLocalScale;
        transform.localPosition = originalLocalPosition;
        transform.localRotation = originalLocalRotation;

        rt.anchorMin = originalAnchorMin;
        rt.anchorMax = originalAnchorMax;
        rt.pivot = originalPivot;
        rt.anchoredPosition = originalAnchoredPosition;
        rt.sizeDelta = originalSizeDelta;
    }

    private void CreateExpandedUI()
    {
        if (expandedBackdropObj != null) return;

        Canvas rootCanvas = GetRootCanvas();
        Transform canvasTrans = rootCanvas != null ? rootCanvas.transform : (originalParent != null ? originalParent : transform.parent);

        // 1. Backdrop Dimmer Hitam Transparan langsung di bawah Root Canvas
        expandedBackdropObj = new GameObject("ExpandedMapBackdrop", typeof(RectTransform), typeof(Image), typeof(Button));
        expandedBackdropObj.transform.SetParent(canvasTrans, false);

        RectTransform bdRect = expandedBackdropObj.GetComponent<RectTransform>();
        bdRect.anchorMin = Vector2.zero;
        bdRect.anchorMax = Vector2.one;
        bdRect.pivot = new Vector2(0.5f, 0.5f);
        bdRect.offsetMin = Vector2.zero;
        bdRect.offsetMax = Vector2.zero;

        Image bdImg = expandedBackdropObj.GetComponent<Image>();
        bdImg.color = new Color(0f, 0f, 0f, 0.70f);

        Button bdBtn = expandedBackdropObj.GetComponent<Button>();
        bdBtn.onClick.AddListener(MinimizeMap);

        expandedBackdropObj.SetActive(false);

        // 2. Controls Overlay Container (sebagai anak dari RadarViewPort agar ikut bergerak dan tampil di layer terdepan)
        expandedControlsObj = new GameObject("ExpandedMapControls", typeof(RectTransform));
        expandedControlsObj.transform.SetParent(transform, false);
        RectTransform ecRect = expandedControlsObj.GetComponent<RectTransform>();
        ecRect.anchorMin = Vector2.zero;
        ecRect.anchorMax = Vector2.one;
        ecRect.pivot = new Vector2(0.5f, 0.5f);
        ecRect.offsetMin = Vector2.zero;
        ecRect.offsetMax = Vector2.zero;

        Font uiFont = GetUiFont();

        // A. Header Bar
        GameObject headerObj = new GameObject("HeaderBar", typeof(RectTransform), typeof(Image));
        headerObj.transform.SetParent(expandedControlsObj.transform, false);
        RectTransform headerRect = headerObj.GetComponent<RectTransform>();
        headerRect.anchorMin = new Vector2(0f, 1f);
        headerRect.anchorMax = new Vector2(1f, 1f);
        headerRect.pivot = new Vector2(0.5f, 1f);
        headerRect.anchoredPosition = Vector2.zero;
        headerRect.sizeDelta = new Vector2(0f, 60f);

        Image headerImg = headerObj.GetComponent<Image>();
        headerImg.color = new Color(0.10f, 0.15f, 0.22f, 0.95f);

        // Judul Header
        GameObject titleObj = new GameObject("Title", typeof(RectTransform), typeof(Text));
        titleObj.transform.SetParent(headerObj.transform, false);
        RectTransform titleRect = titleObj.GetComponent<RectTransform>();
        titleRect.anchorMin = new Vector2(0f, 0f);
        titleRect.anchorMax = new Vector2(1f, 1f);
        titleRect.offsetMin = new Vector2(20f, 0f);
        titleRect.offsetMax = new Vector2(-120f, 0f);

        Text titleTxt = titleObj.GetComponent<Text>();
        titleTxt.font = uiFont;
        titleTxt.fontSize = 20;
        titleTxt.fontStyle = FontStyle.Bold;
        titleTxt.color = Color.white;
        titleTxt.alignment = TextAnchor.MiddleLeft;
        titleTxt.text = "Peta Kampus POLSRI";

        // Tombol Auto/Manual Refresh (🔄) di Header
        GameObject refreshBtnObj = new GameObject("RefreshBtn", typeof(RectTransform), typeof(Image), typeof(Button));
        refreshBtnObj.transform.SetParent(headerObj.transform, false);
        RectTransform refRect = refreshBtnObj.GetComponent<RectTransform>();
        refRect.anchorMin = new Vector2(1f, 0.5f);
        refRect.anchorMax = new Vector2(1f, 0.5f);
        refRect.pivot = new Vector2(1f, 0.5f);
        refRect.anchoredPosition = new Vector2(-60f, 0f);
        refRect.sizeDelta = new Vector2(40f, 40f);

        Image refImg = refreshBtnObj.GetComponent<Image>();
        if (circleMaskSprite != null) refImg.sprite = circleMaskSprite;
        refImg.color = new Color(0.24f, 0.30f, 0.42f, 0.90f);

        Button refBtn = refreshBtnObj.GetComponent<Button>();
        refBtn.onClick.AddListener(() => RefreshMap(true));

        GameObject refTxtObj = new GameObject("Text", typeof(RectTransform), typeof(Text));
        refTxtObj.transform.SetParent(refreshBtnObj.transform, false);
        RectTransform rftRect = refTxtObj.GetComponent<RectTransform>();
        rftRect.anchorMin = Vector2.zero; rftRect.anchorMax = Vector2.one; rftRect.sizeDelta = Vector2.zero;

        Text refTxt = refTxtObj.GetComponent<Text>();
        refTxt.font = uiFont;
        refTxt.fontSize = 18;
        refTxt.color = Color.white;
        refTxt.alignment = TextAnchor.MiddleCenter;
        refTxt.text = "🔄";

        // Tombol Close (X) di Header (44x44 px)
        GameObject closeBtnObj = new GameObject("CloseBtn", typeof(RectTransform), typeof(Image), typeof(Button));
        closeBtnObj.transform.SetParent(headerObj.transform, false);
        RectTransform closeRect = closeBtnObj.GetComponent<RectTransform>();
        closeRect.anchorMin = new Vector2(1f, 0.5f);
        closeRect.anchorMax = new Vector2(1f, 0.5f);
        closeRect.pivot = new Vector2(1f, 0.5f);
        closeRect.anchoredPosition = new Vector2(-10f, 0f);
        closeRect.sizeDelta = new Vector2(44f, 44f);

        Image closeImg = closeBtnObj.GetComponent<Image>();
        if (circleMaskSprite != null) closeImg.sprite = circleMaskSprite;
        closeImg.color = new Color(0.24f, 0.30f, 0.42f, 0.90f);

        Button closeBtn = closeBtnObj.GetComponent<Button>();
        closeBtn.onClick.AddListener(MinimizeMap);

        GameObject closeTxtObj = new GameObject("Text", typeof(RectTransform), typeof(Text));
        closeTxtObj.transform.SetParent(closeBtnObj.transform, false);
        RectTransform ctRect = closeTxtObj.GetComponent<RectTransform>();
        ctRect.anchorMin = Vector2.zero; ctRect.anchorMax = Vector2.one; ctRect.sizeDelta = Vector2.zero;

        Text ctTxt = closeTxtObj.GetComponent<Text>();
        ctTxt.font = uiFont;
        ctTxt.fontSize = 20;
        ctTxt.fontStyle = FontStyle.Bold;
        ctTxt.color = Color.white;
        ctTxt.alignment = TextAnchor.MiddleCenter;
        ctTxt.text = "✕";

        // B. Tombol Recenter (🎯) di kanan bawah
        GameObject recenterObj = new GameObject("RecenterBtn", typeof(RectTransform), typeof(Image), typeof(Button));
        recenterObj.transform.SetParent(expandedControlsObj.transform, false);
        RectTransform rcRect = recenterObj.GetComponent<RectTransform>();
        rcRect.anchorMin = new Vector2(1f, 0f);
        rcRect.anchorMax = new Vector2(1f, 0f);
        rcRect.pivot = new Vector2(1f, 0f);
        rcRect.anchoredPosition = new Vector2(-16f, 16f);
        rcRect.sizeDelta = new Vector2(52f, 52f);

        Image rcImg = recenterObj.GetComponent<Image>();
        if (circleMaskSprite != null) rcImg.sprite = circleMaskSprite;
        rcImg.color = new Color(1f, 1f, 1f, 0.96f);

        Shadow rcShadow = recenterObj.AddComponent<Shadow>();
        rcShadow.effectColor = new Color(0f, 0f, 0f, 0.25f);
        rcShadow.effectDistance = new Vector2(0f, -3f);

        Button rcBtn = recenterObj.GetComponent<Button>();
        rcBtn.onClick.AddListener(RecenterMap);

        GameObject rcTxtObj = new GameObject("Icon", typeof(RectTransform), typeof(Text));
        rcTxtObj.transform.SetParent(recenterObj.transform, false);
        RectTransform rctRect = rcTxtObj.GetComponent<RectTransform>();
        rctRect.anchorMin = Vector2.zero; rctRect.anchorMax = Vector2.one; rctRect.sizeDelta = Vector2.zero;

        Text rcTxt = rcTxtObj.GetComponent<Text>();
        rcTxt.font = uiFont;
        rcTxt.fontSize = 26;
        rcTxt.color = new Color(0.08f, 0.44f, 0.95f, 1f);
        rcTxt.alignment = TextAnchor.MiddleCenter;
        rcTxt.text = "🎯";

        // C. Zoom Control Stack (+ / -) di kiri bawah
        GameObject zoomStack = new GameObject("ZoomStack", typeof(RectTransform), typeof(VerticalLayoutGroup));
        zoomStack.transform.SetParent(expandedControlsObj.transform, false);
        RectTransform zsRect = zoomStack.GetComponent<RectTransform>();
        zsRect.anchorMin = new Vector2(0f, 0f);
        zsRect.anchorMax = new Vector2(0f, 0f);
        zsRect.pivot = new Vector2(0f, 0f);
        zsRect.anchoredPosition = new Vector2(16f, 16f);
        zsRect.sizeDelta = new Vector2(48f, 102f);

        VerticalLayoutGroup vlg = zoomStack.GetComponent<VerticalLayoutGroup>();
        vlg.spacing = 6;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = true;

        // Zoom In Button (+)
        GameObject zoomInObj = new GameObject("ZoomInBtn", typeof(RectTransform), typeof(Image), typeof(Button));
        zoomInObj.transform.SetParent(zoomStack.transform, false);
        Image ziImg = zoomInObj.GetComponent<Image>();
        if (circleMaskSprite != null) ziImg.sprite = circleMaskSprite;
        ziImg.color = new Color(1f, 1f, 1f, 0.96f);
        zoomInObj.AddComponent<Shadow>().effectColor = new Color(0, 0, 0, 0.2f);
        Button ziBtn = zoomInObj.GetComponent<Button>();
        ziBtn.onClick.AddListener(() => AdjustZoom(0.35f));

        GameObject ziTxtObj = new GameObject("Text", typeof(RectTransform), typeof(Text));
        ziTxtObj.transform.SetParent(zoomInObj.transform, false);
        RectTransform zitRect = ziTxtObj.GetComponent<RectTransform>();
        zitRect.anchorMin = Vector2.zero; zitRect.anchorMax = Vector2.one; zitRect.sizeDelta = Vector2.zero;
        Text ziTxt = ziTxtObj.GetComponent<Text>();
        ziTxt.font = uiFont; ziTxt.fontSize = 24; ziTxt.fontStyle = FontStyle.Bold;
        ziTxt.color = new Color(0.15f, 0.2f, 0.3f, 1f); ziTxt.alignment = TextAnchor.MiddleCenter;
        ziTxt.text = "+";

        // Zoom Out Button (-)
        GameObject zoomOutObj = new GameObject("ZoomOutBtn", typeof(RectTransform), typeof(Image), typeof(Button));
        zoomOutObj.transform.SetParent(zoomStack.transform, false);
        Image zoImg = zoomOutObj.GetComponent<Image>();
        if (circleMaskSprite != null) zoImg.sprite = circleMaskSprite;
        zoImg.color = new Color(1f, 1f, 1f, 0.96f);
        zoomOutObj.AddComponent<Shadow>().effectColor = new Color(0, 0, 0, 0.2f);
        Button zoBtn = zoomOutObj.GetComponent<Button>();
        zoBtn.onClick.AddListener(() => AdjustZoom(-0.35f));

        GameObject zoTxtObj = new GameObject("Text", typeof(RectTransform), typeof(Text));
        zoTxtObj.transform.SetParent(zoomOutObj.transform, false);
        RectTransform zotRect = zoTxtObj.GetComponent<RectTransform>();
        zotRect.anchorMin = Vector2.zero; zotRect.anchorMax = Vector2.one; zotRect.sizeDelta = Vector2.zero;
        Text zoTxt = zoTxtObj.GetComponent<Text>();
        zoTxt.font = uiFont; zoTxt.fontSize = 26; zoTxt.fontStyle = FontStyle.Bold;
        zoTxt.color = new Color(0.15f, 0.2f, 0.3f, 1f); zoTxt.alignment = TextAnchor.MiddleCenter;
        zoTxt.text = "-";

        // D. Toast Notification (saat pin gedung dipilih)
        GameObject toastObj = new GameObject("ToastNotice", typeof(RectTransform), typeof(Image));
        toastObj.transform.SetParent(expandedControlsObj.transform, false);
        RectTransform toastRect = toastObj.GetComponent<RectTransform>();
        toastRect.anchorMin = new Vector2(0.1f, 0f);
        toastRect.anchorMax = new Vector2(0.9f, 0f);
        toastRect.pivot = new Vector2(0.5f, 0f);
        toastRect.anchoredPosition = new Vector2(0f, 20f);
        toastRect.sizeDelta = new Vector2(0f, 44f);

        Image toastImg = toastObj.GetComponent<Image>();
        if (roundedRectSprite == null) roundedRectSprite = CreateRoundedRectSprite(64, 64, 16);
        toastImg.sprite = roundedRectSprite;
        toastImg.type = Image.Type.Sliced;
        toastImg.color = new Color(0.08f, 0.12f, 0.18f, 0.90f);

        GameObject toastTxtObj = new GameObject("Text", typeof(RectTransform), typeof(Text));
        toastTxtObj.transform.SetParent(toastObj.transform, false);
        RectTransform ttRect = toastTxtObj.GetComponent<RectTransform>();
        ttRect.anchorMin = Vector2.zero; ttRect.anchorMax = Vector2.one; ttRect.sizeDelta = Vector2.zero;
        toastText = toastTxtObj.GetComponent<Text>();
        toastText.font = uiFont;
        toastText.fontSize = 15;
        toastText.color = Color.white;
        toastText.alignment = TextAnchor.MiddleCenter;
        toastText.text = "";

        toastObj.SetActive(false);

        expandedControlsObj.SetActive(false);
    }

    private Font GetUiFont()
    {
        if (radarFont != null) return radarFont;
        try { radarFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { }
        if (radarFont == null)
        {
            try { radarFont = Font.CreateDynamicFontFromOSFont("Arial", 24); } catch { }
        }
        return radarFont;
    }

    private static void SafeDestroyObject(UnityEngine.Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Destroy(obj);
        else DestroyImmediate(obj);
    }

    public void ExpandMap()
    {
        if (currentViewMode == MinimapViewMode.Expanded) return;

        TakeLayoutSnapshot();
        CreateExpandedUI();

        currentViewMode = MinimapViewMode.Expanded;
        panOffset = Vector2.zero;

        Canvas rootCanvas = GetRootCanvas();
        Transform canvasTrans = rootCanvas != null ? rootCanvas.transform : (originalParent != null ? originalParent : transform.parent);

        // 1. Tampilkan backdrop dimmer dan posisikan di Canvas
        if (expandedBackdropObj != null)
        {
            expandedBackdropObj.transform.SetParent(canvasTrans, false);
            expandedBackdropObj.SetActive(true);
            expandedBackdropObj.transform.SetAsLastSibling();
        }

        // 2. Reparent Viewport langsung ke root Canvas di depan backdrop
        transform.SetParent(canvasTrans, false);
        transform.SetAsLastSibling();
        transform.localScale = Vector3.one;
        transform.localRotation = Quaternion.identity;

        // 3. Ubah RectTransform menjadi modal lebar (92% lebar layar, 76% tinggi layar)
        RectTransform vpRect = GetComponent<RectTransform>();
        vpRect.anchorMin = new Vector2(0.04f, 0.12f);
        vpRect.anchorMax = new Vector2(0.96f, 0.88f);
        vpRect.pivot = new Vector2(0.5f, 0.5f);
        vpRect.offsetMin = Vector2.zero;
        vpRect.offsetMax = Vector2.zero;

        // 4. Ubah masking: dari bulat menjadi rounded rectangle halus
        if (roundedRectSprite == null) roundedRectSprite = CreateRoundedRectSprite(64, 64, 24);
        Image vpImg = GetComponent<Image>();
        if (vpImg != null)
        {
            vpImg.sprite = roundedRectSprite;
            vpImg.type = Image.Type.Sliced;
            vpImg.color = new Color(0.96f, 0.96f, 0.96f, 1f); // Warna dasar modal
        }

        Mask mask = GetComponent<Mask>();
        if (mask != null)
        {
            mask.showMaskGraphic = true; // Background terlihat sebagai kartu modal
        }

        // 5. Sembunyikan cincin radar bulat dan edge indicators
        Transform borderTrans = originalParent != null ? originalParent.Find("MinimapRadarBorder") : null;
        if (borderTrans != null) borderTrans.gameObject.SetActive(false);

        if (edgeIndicatorsContainer != null) edgeIndicatorsContainer.SetActive(false);

        // 6. Tampilkan controls (header, close, recenter, zoom)
        if (expandedControlsObj != null)
        {
            expandedControlsObj.SetActive(true);
            expandedControlsObj.transform.SetAsLastSibling();
        }

        // 7. Sembunyikan floating button navigasi jika ada
        if (NavigationPickerUI.Instance != null)
        {
            NavigationPickerUI.Instance.SetFloatingButtonVisible(false);
        }

        Debug.Log("[OSMMinimap] Peta diperbesar ke mode Fullscreen / Expanded.");
    }

    public void MinimizeMap()
    {
        if (currentViewMode == MinimapViewMode.Mini) return;

        currentViewMode = MinimapViewMode.Mini;
        panOffset = Vector2.zero;

        // 1. Sembunyikan backdrop & controls
        if (expandedBackdropObj != null) expandedBackdropObj.SetActive(false);
        if (expandedControlsObj != null) expandedControlsObj.SetActive(false);

        // 2. Kembalikan parent dan layout RectTransform awal
        RestoreLayoutSnapshot();

        // 3. Kembalikan mask bulat
        if (makeMinimapCircular)
        {
            if (circleMaskSprite == null) circleMaskSprite = CreateCircleSprite(256);
            Image vpImg = GetComponent<Image>();
            if (vpImg != null)
            {
                vpImg.sprite = circleMaskSprite;
                vpImg.type = Image.Type.Simple;
                vpImg.color = Color.white;
            }

            Mask mask = GetComponent<Mask>();
            if (mask != null)
            {
                mask.showMaskGraphic = false; // Kembalikan ke radar transparan
            }

            Transform borderTrans = originalParent != null ? originalParent.Find("MinimapRadarBorder") : null;
            if (borderTrans != null) borderTrans.gameObject.SetActive(true);

            if (edgeIndicatorsContainer != null) edgeIndicatorsContainer.SetActive(true);
        }

        // 4. Tampilkan kembali floating button navigasi
        if (NavigationPickerUI.Instance != null)
        {
            NavigationPickerUI.Instance.SetFloatingButtonVisible(true);
        }

        Debug.Log("[OSMMinimap] Peta dikembalikan ke mode Mini Radar.");
    }

    public void RecenterMap()
    {
        panOffset = Vector2.zero;
        RefreshMap(false);
        ShowToast("Fokus dipusatkan ke posisi Anda 🎯");
    }

    public void AdjustZoom(float delta)
    {
        float nextScale = mapScaleMultiplier + delta;
        bool zoomChanged = false;

        while (nextScale > 2.0f && zoomLevel < 19)
        {
            zoomLevel++;
            nextScale *= 0.5f;
            zoomChanged = true;
        }

        while (nextScale < 0.9f && zoomLevel > 15)
        {
            zoomLevel--;
            nextScale *= 2.0f;
            zoomChanged = true;
        }

        mapScaleMultiplier = Mathf.Clamp(nextScale, 1.0f, 3.0f);

        if (zoomChanged && GPSManager.Instance != null && (GPSManager.Instance.isGPSReady || debugTestModeFromHome))
        {
            UpdateTiles(GPSManager.Instance.currentLatitude, GPSManager.Instance.currentLongitude, false);
        }

        ShowToast($"Skala Zoom: Lv.{zoomLevel} ({mapScaleMultiplier:F1}x)");
    }

    public void ShowToast(string message)
    {
        if (toastText == null || toastText.transform.parent == null) return;
        if (toastCoroutine != null) StopCoroutine(toastCoroutine);
        toastCoroutine = StartCoroutine(ToastRoutine(message));
    }

    private IEnumerator ToastRoutine(string message)
    {
        GameObject toastObj = toastText.transform.parent.gameObject;
        toastText.text = message;
        toastObj.SetActive(true);
        yield return new WaitForSeconds(2.0f);
        toastObj.SetActive(false);
    }

    #endregion

    #region Pointer & Drag Handling

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.dragging) return;

        if (currentViewMode == MinimapViewMode.Mini)
        {
            ExpandMap();
        }
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        if (currentViewMode == MinimapViewMode.Expanded && Input.touchCount <= 1)
        {
            isDraggingMap = true;
        }
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (isDraggingMap && currentViewMode == MinimapViewMode.Expanded && Input.touchCount <= 1)
        {
            Canvas rootCanvas = GetRootCanvas();
            float scaleFactor = rootCanvas != null ? Mathf.Max(0.01f, rootCanvas.scaleFactor) : 1f;
            panOffset += eventData.delta / scaleFactor;
        }
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        isDraggingMap = false;
    }

    private Sprite CreateRoundedRectSprite(int width, int height, int radius)
    {
        Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
        Color[] colors = new Color[width * height];

        float r = radius;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                float dx = 0f;
                float dy = 0f;

                if (x < r) dx = r - x;
                else if (x > width - 1 - r) dx = x - (width - 1 - r);

                if (y < r) dy = r - y;
                else if (y > height - 1 - r) dy = y - (height - 1 - r);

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

        Vector4 border = new Vector4(radius, radius, radius, radius);
        Sprite s = Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
        ownedRuntimeSprites.Add(s);
        return s;
    }

    #endregion

    #region Circular Minimap & Game Radar Edge Indicators

    private void MakeMinimapCircular()
    {
        // 1. Matikan RectMask2D jika ada karena RectMask2D hanya berbentuk persegi
        RectMask2D rm2d = GetComponent<RectMask2D>();
        if (rm2d != null) SafeDestroyObject(rm2d);

        // 2. Buat Sprite Lingkaran Halus Anti-Aliased
        if (circleMaskSprite == null) circleMaskSprite = CreateCircleSprite(256);

        // 3. Pasang Masking Bulat pada Viewport
        Image vpImg = GetComponent<Image>();
        if (vpImg == null) vpImg = gameObject.AddComponent<Image>();
        vpImg.sprite = circleMaskSprite;
        vpImg.type = Image.Type.Simple;
        vpImg.color = Color.white;

        Mask mask = GetComponent<Mask>();
        if (mask == null) mask = gameObject.AddComponent<Mask>();
        mask.showMaskGraphic = false; // Masking transparan, gambar peta yang terlihat

        // 4. Tambahkan Ring Border Lingkaran (Modern Game Radar Ring)
        Transform parentTransform = transform.parent != null ? transform.parent : transform;

        Transform oldBorder = parentTransform.Find("MinimapRadarBorder");
        if (oldBorder != null) SafeDestroyObject(oldBorder.gameObject);

        GameObject borderObj = new GameObject("MinimapRadarBorder", typeof(RectTransform), typeof(Image));
        borderObj.transform.SetParent(parentTransform, false);
        borderObj.transform.SetSiblingIndex(transform.GetSiblingIndex() + 1);

        RectTransform borderRect = borderObj.GetComponent<RectTransform>();
        RectTransform vpRect = GetComponent<RectTransform>();
        borderRect.anchorMin = vpRect.anchorMin;
        borderRect.anchorMax = vpRect.anchorMax;
        borderRect.pivot = vpRect.pivot;
        borderRect.anchoredPosition = vpRect.anchoredPosition;
        borderRect.sizeDelta = new Vector2(vpRect.sizeDelta.x + 8f, vpRect.sizeDelta.y + 8f);

        if (circleBorderSprite == null)
        {
            circleBorderSprite = CreateCircleBorderSprite(256, 8);
            if (circleBorderSprite != null) ownedRuntimeSprites.Add(circleBorderSprite);
        }
        Image borderImg = borderObj.GetComponent<Image>();
        borderImg.sprite = circleBorderSprite;
        borderImg.color = new Color(0.12f, 0.20f, 0.32f, 0.95f); // Border metallic modern
        borderImg.raycastTarget = false;

        // 5. Container untuk Edge Indicators (Pin di pinggir lingkaran)
        Transform oldEdgeCont = parentTransform.Find("MinimapEdgeIndicators");
        if (oldEdgeCont != null) SafeDestroyObject(oldEdgeCont.gameObject);

        edgeIndicatorsContainer = new GameObject("MinimapEdgeIndicators", typeof(RectTransform));
        edgeIndicatorsContainer.transform.SetParent(parentTransform, false);
        edgeIndicatorsContainer.transform.SetSiblingIndex(borderObj.transform.GetSiblingIndex() + 1);

        RectTransform edgeRect = edgeIndicatorsContainer.GetComponent<RectTransform>();
        edgeRect.anchorMin = vpRect.anchorMin;
        edgeRect.anchorMax = vpRect.anchorMax;
        edgeRect.pivot = vpRect.pivot;
        edgeRect.anchoredPosition = vpRect.anchoredPosition;
        edgeRect.sizeDelta = vpRect.sizeDelta;

        if (edgeIndicatorView != null) edgeIndicatorView.Dispose();
        edgeIndicatorView = new RadarEdgeIndicatorView(edgeRect, GetUiFont());
    }

    private void UpdateEdgeIndicators(double userLat, double userLon, float effectiveScale)
    {
        if (edgeIndicatorsContainer == null) return;

        if (edgeIndicatorView == null)
        {
            RectTransform edgeRect = edgeIndicatorsContainer.GetComponent<RectTransform>();
            edgeIndicatorView = new RadarEdgeIndicatorView(edgeRect, GetUiFont());
        }

        RectTransform vpRect = GetComponent<RectTransform>();
        float halfW = Mathf.Max(40f, vpRect.rect.width * 0.5f);
        float halfH = Mathf.Max(40f, vpRect.rect.height * 0.5f);
        float radius = Mathf.Min(halfW, halfH) - edgeRingPadding;

        float earthCircumferenceMeters = 40075016.686f;
        float currentTileSize = Mathf.Max(64f, tilePixelSize);
        float metersPerPixel = (earthCircumferenceMeters * Mathf.Cos((float)userLat * Mathf.Deg2Rad)) / (currentTileSize * Mathf.Pow(2f, zoomLevel));
        float pixelsPerMeter = (1f / Mathf.Max(0.001f, metersPerPixel)) * effectiveScale;

        if (allMascots == null || allMascots.Length == 0)
        {
            allMascots = FindObjectsOfType<DataMascot>(true);
        }

        int activeSlotIndex = 0;
        for (int i = 0; i < allMascots.Length; i++)
        {
            DataMascot mascot = allMascots[i];
            if (mascot == null || (mascot.latitude == 0 && mascot.longitude == 0)) continue;

            bool isTarget = (targetMascot == mascot);
            if (showOnlyTargetOnEdge && !isTarget) continue;

            double dLat = mascot.latitude - userLat;
            double dLon = mascot.longitude - userLon;
            float metersNorth = (float)(dLat * GeoNavigation.MetersPerDegreeLatitude);
            float metersEast = (float)(dLon * GeoNavigation.MetersPerDegreeLatitude * Math.Cos(userLat * Math.PI / 180.0));
            float distMeters = Mathf.Sqrt(metersNorth * metersNorth + metersEast * metersEast);
            float distPixels = distMeters * pixelsPerMeter;

            if (distPixels <= radius) continue;

            float bearing = Mathf.Atan2(metersEast, metersNorth) * Mathf.Rad2Deg;
            if (bearing < 0f) bearing += 360f;
            float relBearing = followCompass && !rotateUserPinInsteadOfMap ? (bearing - currentRotZ) : bearing;
            float screenAngleRad = (90f - relBearing) * Mathf.Deg2Rad;
            Vector2 dirNorm = new Vector2(Mathf.Cos(screenAngleRad), Mathf.Sin(screenAngleRad));

            string shortName = mascot.GetDisplayTitle();
            if (shortName.Length > 14) shortName = shortName.Substring(0, 12) + "..";
            string distStr = distMeters >= 1000f ? $"{(distMeters / 1000f):F1}k" : $"{distMeters:F0}m";
            DataMascot captured = mascot;

            edgeIndicatorView.UpdateSlot(
                activeSlotIndex,
                dirNorm,
                halfW,
                halfH,
                edgeRingPadding,
                $"{shortName} • {distStr}",
                isTarget,
                () => SetNavigationTarget(captured));

            activeSlotIndex++;
        }

        edgeIndicatorView.TrimUnusedAfter(activeSlotIndex);
    }

    private Sprite CreateCircleSprite(int resolution)
    {
        Texture2D tex = new Texture2D(resolution, resolution, TextureFormat.RGBA32, false);
        Color[] colors = new Color[resolution * resolution];
        float center = (resolution - 1) / 2f;
        float radius = center - 1f;

        for (int y = 0; y < resolution; y++)
        {
            for (int x = 0; x < resolution; x++)
            {
                float dist = Vector2.Distance(new Vector2(x, y), new Vector2(center, center));
                float alpha = Mathf.Clamp01(radius - dist + 0.5f);
                colors[y * resolution + x] = new Color(1f, 1f, 1f, alpha);
            }
        }
        tex.SetPixels(colors);
        tex.Apply();
        Sprite s = Sprite.Create(tex, new Rect(0, 0, resolution, resolution), new Vector2(0.5f, 0.5f));
        ownedRuntimeSprites.Add(s);
        return s;
    }

    private Sprite CreateCircleBorderSprite(int resolution, int strokeWidth)
    {
        Texture2D tex = new Texture2D(resolution, resolution, TextureFormat.RGBA32, false);
        Color[] colors = new Color[resolution * resolution];
        float center = (resolution - 1) / 2f;
        float outerRadius = center - 1f;
        float innerRadius = outerRadius - strokeWidth;

        for (int y = 0; y < resolution; y++)
        {
            for (int x = 0; x < resolution; x++)
            {
                float dist = Vector2.Distance(new Vector2(x, y), new Vector2(center, center));
                float outerAlpha = Mathf.Clamp01(outerRadius - dist + 0.5f);
                float innerAlpha = Mathf.Clamp01(dist - innerRadius + 0.5f);
                float alpha = Mathf.Min(outerAlpha, innerAlpha);
                colors[y * resolution + x] = new Color(1f, 1f, 1f, alpha);
            }
        }
        tex.SetPixels(colors);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, resolution, resolution), new Vector2(0.5f, 0.5f));
    }

    #endregion

    #region OSRM Walking Route Navigation

    private void CancelRouteRequest()
    {
        routeRequestVersion++;
        if (routeCoroutine != null)
        {
            hasRouteRequestPosition = false;
            StopCoroutine(routeCoroutine);
            routeCoroutine = null;
        }
        if (activeRouteRequest != null)
        {
            activeRouteRequest.Abort();
            activeRouteRequest.Dispose();
            activeRouteRequest = null;
        }
    }

    public void RequestRouteUpdate()
    {
        if (GPSManager.Instance == null || !GPSManager.Instance.isGPSReady || navigationCancelled) return;
        if (targetMascot == null)
        {
            targetMascot = GetNearestMascot();
            if (ARManager.Instance != null) targetMascot = ARManager.Instance.ResolveCanonicalMascot(targetMascot);
            if (targetMascot != null) OnNavigationTargetChanged?.Invoke(targetMascot);
        }
        if (targetMascot == null) return;

        GeoCoordinate user = new GeoCoordinate(GPSManager.Instance.currentLatitude, GPSManager.Instance.currentLongitude);
        GeoCoordinate target = new GeoCoordinate(targetMascot.latitude, targetMascot.longitude);
        if (!GeoNavigation.IsValid(user) || !GeoNavigation.IsValid(target)) return;
        CancelRouteRequest();
        lastRouteUserPos = user;
        hasRouteRequestPosition = true;
        routeTimer = 0f;
        if (currentRouteLatLons.Count < 2) RouteStatus = "Mencari rute jalan...";
        int version = routeRequestVersion;
        routeCoroutine = StartCoroutine(FetchOSRMRouteRoutine(user, target, version));
    }

    private IEnumerator FetchOSRMRouteRoutine(GeoCoordinate user, GeoCoordinate target, int version)
    {
        string url = string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "https://routing.openstreetmap.de/routed-foot/route/v1/foot/{0:F7},{1:F7};{2:F7},{3:F7}"
            + "?overview=full&geometries=polyline6&alternatives=true&radiuses={4:F0};{4:F0}",
            user.Longitude, user.Latitude, target.Longitude, target.Latitude, maximumRouteSnapMeters);

        bool success = false;
        UnityWebRequest request = UnityWebRequest.Get(url);
        activeRouteRequest = request;
        try
        {
            request.timeout = 8;
            request.SetRequestHeader("User-Agent", OsmTileCacheService.DefaultUserAgent);
            yield return request.SendWebRequest();
            if (version != routeRequestVersion) yield break;

            if (request.result == UnityWebRequest.Result.Success && request.downloadHandler != null)
            {
                success = ParseAndApplyOSRMRoute(request.downloadHandler.text, user, target);
            }
            else
            {
                Debug.LogWarning("[OSMMinimap] Rute OSRM tidak tersedia, memakai jalur kampus luring: " + request.error);
            }
        }
        finally
        {
            if (activeRouteRequest == request)
            {
                activeRouteRequest = null;
            }
            if (request != null)
            {
                request.Dispose();
            }
        }

        if (version != routeRequestVersion) yield break;

        if (!success)
        {
            if (walkingRouter == null)
            {
                walkingRouter = new CampusWalkingRouter();
            }

            string targetId = targetMascot != null ? targetMascot.mascotId : null;
            if (walkingRouter.TryComputeWalkingRoute(
                    user,
                    target,
                    targetId,
                    out List<GeoCoordinate> offlineWaypoints,
                    out double offlineDist,
                    out double offlineEta) &&
                offlineWaypoints != null && offlineWaypoints.Count >= 2)
            {
                currentRouteLatLons = offlineWaypoints;
                currentRouteDistanceMeters = offlineDist;
                currentRouteDurationSeconds = offlineEta;
                IsDirectGuidance = false;
                nextRouteRetryAt = Time.unscaledTime + 45f;
                RouteStatus = CampusWalkingRouter.FormatDistanceAndEta(offlineDist, offlineEta, true);
                if (routeRenderer != null) routeRenderer.routeColor = new Color(0.14f, 0.72f, 0.80f, 0.96f);
                UpdateRouteMeshPositions(true);
            }
            else
            {
                bool wasDirectGuidance = IsDirectGuidance;
                double directDist = GeoNavigation.Distance(user, target);
                currentRouteLatLons = new List<GeoCoordinate> { user, target };
                currentRouteDistanceMeters = directDist;
                currentRouteDurationSeconds = directDist / 1.35d;
                IsDirectGuidance = true;
                nextRouteRetryAt = Time.unscaledTime + 30f;
                RouteStatus = "Arah tujuan saja - bukan jalur jalan kaki";
                if (routeRenderer != null) routeRenderer.routeColor = new Color(1f, 0.55f, 0.12f, 0.95f);
                if (!wasDirectGuidance)
                    ShowToast("Rute jalan belum tersedia. Garis oranye hanya menunjukkan arah tujuan.");
                UpdateRouteMeshPositions(true);
            }
        }

        routeCoroutine = null;
    }

    private bool ParseAndApplyOSRMRoute(string json, GeoCoordinate user, GeoCoordinate target)
    {
        try
        {
            OSRMResponse response = JsonUtility.FromJson<OSRMResponse>(json);
            if (response == null || response.code != "Ok" || response.routes == null
                || response.waypoints == null || response.waypoints.Length != 2) return false;
            double directDistance = GeoNavigation.Distance(user, target);
            OSRMRoute best = null;
            double bestLength = double.MaxValue;
            foreach (OSRMRoute route in response.routes)
            {
                if (route == null || string.IsNullOrEmpty(route.geometry)) continue;
                OSRMWaypoint first = response.waypoints[0];
                OSRMWaypoint last = response.waypoints[1];
                if (first == null || last == null || first.location == null || first.location.Length != 2
                    || last.location == null || last.location.Length != 2) continue;
                double startSnap = Math.Max(first.distance, GeoNavigation.Distance(user,
                    new GeoCoordinate(first.location[1], first.location[0])));
                double endSnap = Math.Max(last.distance, GeoNavigation.Distance(target,
                    new GeoCoordinate(last.location[1], last.location[0])));
                if (!GeoNavigation.IsReasonableRoute(directDistance, route.distance, startSnap, endSnap,
                    maximumRouteSnapMeters, maximumRouteDetourRatio, routeDetourAllowanceMeters)) continue;
                double total = route.distance + startSnap + endSnap;
                if (total < bestLength) { best = route; bestLength = total; }
            }
            if (best == null)
            {
                Debug.LogWarning("[OSMMinimap] Rute ditolak: titik jalan terlalu jauh atau jalan memutar berlebihan.");
                return false;
            }
            List<GeoCoordinate> decoded = DecodePolylineCoordinates(best.geometry, 6);
            if (decoded.Count < 2) return false;
            foreach (GeoCoordinate point in decoded)
                if (!GeoNavigation.IsValid(point)) return false;

            currentRouteLatLons = decoded;
            currentRouteDistanceMeters = best.distance;
            currentRouteDurationSeconds = best.duration > 0f ? best.duration : best.distance / 1.35d;
            IsDirectGuidance = false;
            RouteStatus = CampusWalkingRouter.FormatDistanceAndEta(currentRouteDistanceMeters, currentRouteDurationSeconds, false);
            if (routeRenderer != null) routeRenderer.routeColor = new Color(0.12f, 0.55f, 1f, 0.98f);
            Debug.Log($"[OSMMinimap] Rute jalan {best.distance:F0}m, estimasi {currentRouteDurationSeconds:F0}d, jarak lurus {directDistance:F0}m.");
            UpdateRouteMeshPositions(true);
            return true;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[OSMMinimap] Respons rute tidak valid: " + e.Message);
            return false;
        }
    }

    private int lastRouteCenterX = int.MinValue;
    private int lastRouteCenterY = int.MinValue;
    private int lastRouteZoomRendered = -1;
    private int lastRoutePointCount = -1;

    private void UpdateRouteMeshPositions(bool forceRebuild = false)
    {
        if (routeRenderer == null || currentRouteLatLons == null || currentRouteLatLons.Count < 2 || currentCenterTileX < 0)
        {
            if (routeRenderer != null) routeRenderer.ClearRoute();
            lastRoutePointCount = 0;
            return;
        }

        bool needsRebuild = forceRebuild
            || IsDirectGuidance
            || lastRouteCenterX != currentCenterTileX
            || lastRouteCenterY != currentCenterTileY
            || lastRouteZoomRendered != zoomLevel
            || lastRoutePointCount != currentRouteLatLons.Count;

        if (!needsRebuild)
        {
            return;
        }

        lastRouteCenterX = currentCenterTileX;
        lastRouteCenterY = currentCenterTileY;
        lastRouteZoomRendered = zoomLevel;
        lastRoutePointCount = currentRouteLatLons.Count;

        List<Vector2> screenPoints = new List<Vector2>(currentRouteLatLons.Count);
        for (int i = 0; i < currentRouteLatLons.Count; i++)
        {
            GeoCoordinate point = currentRouteLatLons[i];
            if (IsDirectGuidance && i == 0 && GPSManager.Instance != null)
                point = new GeoCoordinate(GPSManager.Instance.currentLatitude, GPSManager.Instance.currentLongitude);
            screenPoints.Add(ToLocalMapPosition(point.Latitude, point.Longitude));
        }

        routeRenderer.SetPoints(screenPoints);
    }

    private DataMascot GetNearestMascot()
    {
        if (allMascots == null || allMascots.Length == 0) return null;
        DataMascot nearest = null;
        float minDist = float.MaxValue;

        foreach (var m in allMascots)
        {
            if (m == null || m.latitude == 0) continue;
            float dist = GPSManager.Instance.CalculateDistanceToTarget(m.latitude, m.longitude);
            if (dist < minDist)
            {
                minDist = dist;
                nearest = m;
            }
        }
        return nearest;
    }

    #endregion

    #region Web Mercator & Polyline Math

    /// <summary>
    /// Konversi Koordinat Global GPS (Lat/Lon) ke Koordinat Tile Web Mercator (EPSG:3857)
    /// </summary>
    public static MapTileCoordinate WorldToTilePos(double lat, double lon, int zoom)
    {
        return GeoNavigation.ToTile(lat, lon, zoom);
    }

    private Vector2 ToLocalMapPosition(double lat, double lon)
    {
        MapTileCoordinate tile = WorldToTilePos(lat, lon, zoomLevel);
        return new Vector2((float)((tile.x - currentCenterTileX - 0.5) * tilePixelSize),
            (float)(-(tile.y - currentCenterTileY - 0.5) * tilePixelSize));
    }

    /// <summary>
    /// Decode Google Encoded Polyline algorithm (menghasilkan daftar titik Lat, Lon)
    /// </summary>
    public static List<Vector2> DecodePolyline(string encodedPoints)
    {
        // Compatibility for callers using the standard precision-5 format.
        List<Vector2> result = new List<Vector2>();
        foreach (GeoCoordinate point in DecodePolylineCoordinates(encodedPoints, 5))
            result.Add(new Vector2((float)point.Latitude, (float)point.Longitude));
        return result;
    }

    public static List<GeoCoordinate> DecodePolylineCoordinates(string encoded, int precision)
    {
        return GeoNavigation.DecodePolylineCoordinates(encoded, precision);
    }

    #endregion

    private void OnDestroy()
    {
        CancelRouteRequest();

        if (tileCacheService != null)
        {
            tileCacheService.Dispose();
            tileCacheService = null;
        }

        if (edgeIndicatorView != null)
        {
            edgeIndicatorView.Dispose();
            edgeIndicatorView = null;
        }

        // Bersihkan memori texture cache saat scene berganti
        foreach (var tex in tileCache.Values)
        {
            if (tex != null) Destroy(tex);
        }
        tileCache.Clear();

        for (int i = 0; i < ownedRuntimeSprites.Count; i++)
        {
            Sprite s = ownedRuntimeSprites[i];
            if (s == null) continue;
            Texture2D tex = s.texture;
            Destroy(s);
            if (tex != null) Destroy(tex);
        }
        ownedRuntimeSprites.Clear();

        if (roundedRectSprite != null)
        {
            Texture2D rTex = roundedRectSprite.texture;
            Destroy(roundedRectSprite);
            if (rTex != null) Destroy(rTex);
            roundedRectSprite = null;
        }

        if (Instance == this)
        {
            Instance = null;
        }
    }
}

#region OSRM Data Models

[Serializable]
public class OSRMResponse
{
    public string code;
    public OSRMRoute[] routes;
    public OSRMWaypoint[] waypoints;
}

[Serializable]
public class OSRMWaypoint
{
    public double distance;
    public double[] location;
}

[Serializable]
public class OSRMRoute
{
    public string geometry;
    public float distance;
    public float duration;
}

#endregion

