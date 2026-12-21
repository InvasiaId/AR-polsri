using UnityEngine;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Memilih tujuan berdasarkan GPS dan mengelola maskot aktif.
/// AR perangkat dan simulasi kampus memakai konfirmasi penempatan lantai lokal.
/// Mode mock lama tanpa sumber lantai tetap menyediakan pratinjau offset GPS.
/// </summary>
public class ARManager : MonoBehaviour
{
    public static ARManager Instance { get; private set; }

    [Header("Pengaturan Radius Jarak & Grounding")]
    [Tooltip("Radius maksimal jarak (Meter) di mana objek pada koordinatnya mulai ditampilkan.")]
    public float spawnDistanceThreshold = 50f;

    [Tooltip("Berapa meter objek diturunkan dari ketinggian HP agar pas menyentuh tanah aspal/lantai")]
    public float heightBelowCamera = 1.4f;

    [Min(0.1f), Tooltip("Jarak maksimum dari kamera ke lantai saat penempatan awal maskot AR.")]
    public float maximumArPlacementDistance = 4f;

    [Tooltip("Gunakan deteksi bidang lantai (Raycast) jika tersedia")]
    public bool snapToDetectedGround = true;

    [Tooltip("Centang ini jika yang menghadap kamera justru punggung maskotnya")]
    public bool flipModel180 = false;

    [Header("Testing di Dalam PC (Unity Editor)")]
    public bool testModeEditor = false;
    public string overrideMascotId = "";

    [Header("Batas Kampus POLSRI & Peringatan")]
    [Tooltip("UI GameObject Notifikasi 'Anda Berada Di Luar Area Kampus'.")]
    public GameObject outsideCampusWarningUI;

    [Header("Mode Tampilan Seluruh Karakter")]
    [Tooltip("Jika dicentang, seluruh 14 karakter langsung dimunculkan pada koordinat masing-masing (hanya mode non-tracked).")]
    public bool spawnAllMascotsImmediately = false;

    private DataMascot targetMascot;
    private DataMascot[] allMascots;
    private readonly List<DataMascot> canonicalMascots = new List<DataMascot>();
    private readonly Dictionary<DataMascot, DataMascot> mascotToCanonical = new Dictionary<DataMascot, DataMascot>();
    private readonly Dictionary<string, DataMascot> idToCanonical = new Dictionary<string, DataMascot>(System.StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<DataMascot, Vector3> initialScales = new Dictionary<DataMascot, Vector3>();
    private readonly HashSet<DataMascot> spawnedMascots = new HashSet<DataMascot>();
    private DataMascot currentlyActiveMascot;

    private MascotGroundPlacement cachedPlacement;
    private UnityEngine.UI.Text outsideCampusText;
    private Camera cachedMainCamera;

    private float refreshInterval = 1.0f;
    private float refreshTimer = 0f;
    private float pendingSpawnTimer = 0f;
    private bool isWaitingForSpawn = false;
    private float forceRespawnDelay = 2.0f;
    private bool automaticPlacementCancelled;

    public DataMascot CurrentTarget => targetMascot;
    public DataMascot ActiveMascot => currentlyActiveMascot;

    public bool UsesTrackedPlacement
    {
        get
        {
            if (GPSManager.Instance != null && !GPSManager.Instance.useMockLocation) return true;
            if (cachedPlacement == null) cachedPlacement = GetComponent<MascotGroundPlacement>();
            return cachedPlacement != null && cachedPlacement.HasSimulatedSurface;
        }
    }

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else if (Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        if (outsideCampusWarningUI == null)
        {
            outsideCampusWarningUI = GameObject.Find("Notifikasi");
        }
        if (outsideCampusWarningUI != null)
        {
            outsideCampusText = outsideCampusWarningUI.GetComponent<UnityEngine.UI.Text>();
        }

        allMascots = FindObjectsOfType<DataMascot>(true);
        foreach (var mascot in allMascots)
        {
            if (mascot != null)
            {
                Vector3 scale = mascot.transform.localScale;
                if (scale == Vector3.zero) scale = Vector3.one;
                initialScales[mascot] = scale;
            }
        }

        InitializeCanonicalMascots();

        cachedPlacement = GetComponent<MascotGroundPlacement>();
        if (cachedPlacement == null) cachedPlacement = gameObject.AddComponent<MascotGroundPlacement>();

        if (GetComponent<MascotTapController>() == null) gameObject.AddComponent<MascotTapController>();
        if (GetComponent<AREnvironmentController>() == null) gameObject.AddComponent<AREnvironmentController>();
    }

    private void InitializeCanonicalMascots()
    {
        canonicalMascots.Clear();
        mascotToCanonical.Clear();
        idToCanonical.Clear();

        if (allMascots == null) return;

        foreach (var m in allMascots)
        {
            if (m == null) continue;
            if (m.mascotId != null) m.mascotId = m.mascotId.Trim();
            if (m.namaJurusan != null)
            {
                m.namaJurusan = m.namaJurusan.Trim();
                if (m.namaJurusan.Equals("Administrasi", System.StringComparison.OrdinalIgnoreCase))
                {
                    m.namaJurusan = "Administrasi Bisnis";
                }
                else if (m.namaJurusan.Equals("Akutansi", System.StringComparison.OrdinalIgnoreCase))
                {
                    m.namaJurusan = "Akuntansi";
                }
            }
            if (m.mascotId != null && m.mascotId.IndexOf("Mesin", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (m.namaJurusan != null && m.namaJurusan.IndexOf("Sipil", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    m.namaJurusan = "Teknik Mesin";
                }
            }
        }

        var validMascots = allMascots.Where(m => m != null && (m.latitude != 0 || m.longitude != 0));
        var grouped = validMascots.GroupBy(m => $"{m.latitude:F5}_{m.longitude:F5}");

        foreach (var g in grouped)
        {
            DataMascot canonical = g.FirstOrDefault(m => m.GetComponentInChildren<Animator>() != null && !string.IsNullOrEmpty(m.namaJurusan))
                                ?? g.First();
            canonicalMascots.Add(canonical);

            foreach (var m in g)
            {
                mascotToCanonical[m] = canonical;
                RegisterCanonicalAliases(m, canonical);
            }
        }

        foreach (var m in allMascots)
        {
            if (m != null && !canonicalMascots.Contains(m))
            {
                m.gameObject.SetActive(false);
            }
        }

        Debug.Log($"[ARManager] Berhasil inisialisasi {canonicalMascots.Count} maskot kanonikal dari total {allMascots.Length} objek di scene.");
    }

    private void RegisterCanonicalAliases(DataMascot m, DataMascot canonical)
    {
        if (!string.IsNullOrWhiteSpace(m.mascotId))
        {
            string id = m.mascotId.Trim();
            if (!idToCanonical.ContainsKey(id)) idToCanonical[id] = canonical;

            string snake = id.ToUpperInvariant().Replace(' ', '_');
            if (!idToCanonical.ContainsKey(snake)) idToCanonical[snake] = canonical;
        }

        // Backward-compatible department-level aliases for Kotlin hosts (e.g., "TEKNIK_SIPIL").
        if (!string.IsNullOrWhiteSpace(m.namaJurusan))
        {
            string deptName = m.namaJurusan.Trim();
            string deptSnake = deptName.ToUpperInvariant().Replace(' ', '_');
            if (!idToCanonical.ContainsKey(deptName)) idToCanonical[deptName] = canonical;
            if (!idToCanonical.ContainsKey(deptSnake)) idToCanonical[deptSnake] = canonical;
        }
    }

    private void Start()
    {
        cachedMainCamera = Camera.main;

        if (outsideCampusWarningUI != null)
        {
            outsideCampusWarningUI.SetActive(false);
        }

        if (cachedMainCamera != null)
        {
            cachedMainCamera.farClipPlane = Mathf.Max(cachedMainCamera.farClipPlane, 1000f);
        }

        // Preserve any mascot already activated by a pre-Start Android host command.
        foreach (var mascot in allMascots)
        {
            if (mascot != null && mascot != targetMascot && mascot != currentlyActiveMascot)
            {
                mascot.gameObject.SetActive(false);
            }
        }

        if (OSMMinimapManager.Instance != null)
        {
            OSMMinimapManager.Instance.OnNavigationTargetChanged += OnNavigationTargetChanged;
            if (OSMMinimapManager.Instance.CurrentTarget != null && targetMascot == null)
            {
                SetNavigationTarget(OSMMinimapManager.Instance.CurrentTarget);
            }
        }

        if (testModeEditor && !string.IsNullOrEmpty(overrideMascotId) && targetMascot == null)
        {
            SetTargetMascot(overrideMascotId);
        }
    }

    private void OnDestroy()
    {
        if (OSMMinimapManager.Instance != null)
        {
            OSMMinimapManager.Instance.OnNavigationTargetChanged -= OnNavigationTargetChanged;
        }
        if (Instance == this) Instance = null;
    }

    private void OnNavigationTargetChanged(DataMascot newTarget)
    {
        ApplyNavigationTarget(ResolveCanonicalMascot(newTarget));
    }

    public void SetNavigationTarget(DataMascot mascot)
    {
        if (mascot == null)
        {
            ClearNavigationTarget();
            return;
        }
        mascot = ResolveCanonicalMascot(mascot);
        if (OSMMinimapManager.Instance != null && OSMMinimapManager.Instance.CurrentTarget != mascot)
            OSMMinimapManager.Instance.SetNavigationTarget(mascot);
        ApplyNavigationTarget(mascot);
    }

    public DataMascot ResolveCanonicalMascot(DataMascot mascot)
    {
        if (mascot != null && mascotToCanonical.TryGetValue(mascot, out DataMascot canonical))
            return canonical;
        return mascot;
    }

    private void ApplyNavigationTarget(DataMascot mascot)
    {
        if (mascot == null)
        {
            ClearLocalNavigationTarget();
            return;
        }
        if (targetMascot == mascot) return;

        if (cachedPlacement != null) cachedPlacement.CancelPlacement();
        automaticPlacementCancelled = false;
        targetMascot = mascot;
        Debug.Log($"[ARManager] Rute navigasi dipilih: {targetMascot.GetDisplayTitle()}. Penempatan mengikuti jarak dan kesiapan lantai.");

        if (spawnAllMascotsImmediately && !UsesTrackedPlacement)
        {
            if (!targetMascot.gameObject.activeSelf)
            {
                SpawnMascotAtCoordinate(targetMascot);
            }
            return;
        }

        if (currentlyActiveMascot != null && currentlyActiveMascot != targetMascot)
        {
            currentlyActiveMascot.gameObject.SetActive(false);
            spawnedMascots.Remove(currentlyActiveMascot);
            currentlyActiveMascot = null;
        }

        if (GPSManager.Instance != null && GPSManager.Instance.isGPSReady)
        {
            float dist = GPSManager.Instance.CalculateDistanceToTarget(targetMascot.latitude, targetMascot.longitude);
            if (dist <= spawnDistanceThreshold)
            {
                DeactivateAllExcept(targetMascot);
                SpawnMascotAtCoordinate(targetMascot);
            }
            else if (targetMascot.gameObject.activeSelf)
            {
                targetMascot.gameObject.SetActive(false);
                spawnedMascots.Remove(targetMascot);
            }
        }
    }

    public void ClearNavigationTarget()
    {
        if (OSMMinimapManager.Instance != null) OSMMinimapManager.Instance.ClearNavigation();
        ClearLocalNavigationTarget();
    }

    private void ClearLocalNavigationTarget()
    {
        automaticPlacementCancelled = true;
        if (cachedPlacement != null) cachedPlacement.CancelPlacement();
        if (!spawnAllMascotsImmediately)
        {
            if (targetMascot != null && targetMascot.gameObject.activeSelf)
            {
                targetMascot.gameObject.SetActive(false);
                spawnedMascots.Remove(targetMascot);
            }
            currentlyActiveMascot = null;
        }
        targetMascot = null;
    }

    public void SetTargetMascot(string mascotId)
    {
        if (string.IsNullOrWhiteSpace(mascotId))
        {
            ClearNavigationTarget();
            return;
        }

        string trimmed = mascotId.Trim();
        if (idToCanonical.TryGetValue(trimmed, out DataMascot canonical))
        {
            SetNavigationTarget(canonical);
            return;
        }

        string normalizedSpace = trimmed.Replace('_', ' ');
        if (idToCanonical.TryGetValue(normalizedSpace, out DataMascot spaceMatch))
        {
            SetNavigationTarget(spaceMatch);
            return;
        }

        foreach (var mascot in canonicalMascots)
        {
            if (mascot != null && mascot.mascotId != null &&
                mascot.mascotId.Trim().Equals(trimmed, System.StringComparison.OrdinalIgnoreCase))
            {
                SetNavigationTarget(mascot);
                return;
            }
        }

        foreach (var mascot in allMascots)
        {
            if (mascot != null && mascot.mascotId != null &&
                mascot.mascotId.Trim().Equals(trimmed, System.StringComparison.OrdinalIgnoreCase))
            {
                SetNavigationTarget(mascot);
                return;
            }
        }
        Debug.LogWarning($"[ARManager] Maskot '{mascotId}' tidak ditemukan di scene!");
    }

    private void Update()
    {
        if (GPSManager.Instance == null || !GPSManager.Instance.isGPSReady) return;

        double uLat = GPSManager.Instance.currentLatitude;
        double uLon = GPSManager.Instance.currentLongitude;
        if (System.Math.Abs(uLat) < 0.001 || System.Math.Abs(uLon) < 0.001) return;

        if (cachedMainCamera == null) cachedMainCamera = Camera.main;
        if (cachedMainCamera != null && cachedMainCamera.farClipPlane < 1000f)
        {
            cachedMainCamera.farClipPlane = 1000f;
        }

        refreshTimer += Time.deltaTime;
        if (refreshTimer < refreshInterval) return;
        refreshTimer = 0f;

        bool isInside = true;
        if (CampusMapManager.Instance != null && (!testModeEditor || UsesTrackedPlacement))
        {
            isInside = CampusMapManager.Instance.IsInsideCampus(uLat, uLon);
        }

        if (outsideCampusWarningUI != null)
        {
            if (outsideCampusWarningUI.activeSelf != !isInside)
            {
                outsideCampusWarningUI.SetActive(!isInside);
            }
            if (!isInside && outsideCampusText != null)
            {
                outsideCampusText.text = "KAMU BERADA \nDILUAR JANGKAUAN !";
            }
        }

        if (NavigationPickerUI.Instance != null)
        {
            NavigationPickerUI.Instance.SetNavigationUIVisible(isInside);
        }

        if (!isInside)
        {
            if (cachedPlacement != null) cachedPlacement.CancelPlacement();
            DeactivateAllExcept(null);
            currentlyActiveMascot = null;
            return;
        }

        if (UsesTrackedPlacement)
        {
            UpdateTrackedPlacement();
            return;
        }

        // Legacy mock/non-tracked world offset preview requires compass heading for North alignment.
        if (!GPSManager.Instance.useMockLocation && !GPSManager.Instance.hasCompassHeading)
        {
            return;
        }

        if (spawnAllMascotsImmediately)
        {
            var uniqueList = GetUniqueLocationMascots();
            foreach (var mascot in uniqueList)
            {
                if (mascot != null && !mascot.gameObject.activeSelf && !spawnedMascots.Contains(mascot))
                {
                    SpawnMascotAtCoordinate(mascot);
                }
            }
            return;
        }

        if (targetMascot != null)
        {
            DeactivateAllExcept(targetMascot);

            if (System.Math.Abs(targetMascot.latitude) > 0.001 && System.Math.Abs(targetMascot.longitude) > 0.001)
            {
                float dist = GPSManager.Instance.CalculateDistanceToTarget(targetMascot.latitude, targetMascot.longitude);

                if (dist <= spawnDistanceThreshold)
                {
                    if (!targetMascot.gameObject.activeSelf)
                    {
                        if (!isWaitingForSpawn)
                        {
                            SpawnMascotAtCoordinate(targetMascot);
                            isWaitingForSpawn = true;
                            pendingSpawnTimer = 0f;
                        }
                        else
                        {
                            pendingSpawnTimer += refreshInterval;
                            if (pendingSpawnTimer >= forceRespawnDelay)
                            {
                                Debug.LogWarning($"[ARManager] Force-respawn {targetMascot.GetDisplayTitle()} karena belum aktif setelah {forceRespawnDelay}s");
                                spawnedMascots.Remove(targetMascot);
                                currentlyActiveMascot = null;
                                SpawnMascotAtCoordinate(targetMascot);
                                pendingSpawnTimer = 0f;
                            }
                        }
                    }
                    else
                    {
                        isWaitingForSpawn = false;
                        pendingSpawnTimer = 0f;
                    }
                }
                else if (dist > spawnDistanceThreshold + 15f)
                {
                    if (targetMascot.gameObject.activeSelf)
                    {
                        targetMascot.gameObject.SetActive(false);
                        spawnedMascots.Remove(targetMascot);
                        currentlyActiveMascot = null;
                    }
                    isWaitingForSpawn = false;
                    pendingSpawnTimer = 0f;
                }
            }
            return;
        }

        float nearestDist = float.MaxValue;
        DataMascot nearestMascot = null;
        foreach (var mascot in canonicalMascots)
        {
            if (mascot == null) continue;
            if (System.Math.Abs(mascot.latitude) < 0.001 || System.Math.Abs(mascot.longitude) < 0.001) continue;

            float dist = GPSManager.Instance.CalculateDistanceToTarget(mascot.latitude, mascot.longitude);
            if (dist < nearestDist)
            {
                nearestDist = dist;
                nearestMascot = mascot;
            }
        }

        if (nearestMascot != null && nearestDist <= spawnDistanceThreshold)
        {
            if (!nearestMascot.gameObject.activeSelf)
            {
                if (!isWaitingForSpawn)
                {
                    DeactivateAllExcept(nearestMascot);
                    SpawnMascotAtCoordinate(nearestMascot);
                    isWaitingForSpawn = true;
                    pendingSpawnTimer = 0f;
                }
                else
                {
                    pendingSpawnTimer += refreshInterval;
                    if (pendingSpawnTimer >= forceRespawnDelay)
                    {
                        spawnedMascots.Remove(nearestMascot);
                        currentlyActiveMascot = null;
                        SpawnMascotAtCoordinate(nearestMascot);
                        pendingSpawnTimer = 0f;
                    }
                }
            }
            else
            {
                isWaitingForSpawn = false;
                pendingSpawnTimer = 0f;
            }
        }
        else if (nearestDist > spawnDistanceThreshold + 15f)
        {
            if (currentlyActiveMascot != null && currentlyActiveMascot.gameObject.activeSelf)
            {
                currentlyActiveMascot.gameObject.SetActive(false);
                spawnedMascots.Remove(currentlyActiveMascot);
                currentlyActiveMascot = null;
            }
            isWaitingForSpawn = false;
            pendingSpawnTimer = 0f;
        }
    }

    private void SpawnMascotAtCoordinate(DataMascot mascot)
    {
        if (mascot != null && UsesTrackedPlacement)
        {
            if (cachedPlacement == null) cachedPlacement = GetComponent<MascotGroundPlacement>();
            if (cachedPlacement == null) cachedPlacement = gameObject.AddComponent<MascotGroundPlacement>();
            cachedPlacement.Request(mascot);
            return;
        }
        if (cachedMainCamera == null) cachedMainCamera = Camera.main;
        if (mascot == null || cachedMainCamera == null || GPSManager.Instance == null) return;
        if (!GPSManager.Instance.isGPSReady ||
            (!GPSManager.Instance.useMockLocation && !GPSManager.Instance.hasCompassHeading)) return;

        Transform camTransform = cachedMainCamera.transform;
        Vector3 camPos = camTransform.position;

        double uLat = GPSManager.Instance.currentLatitude;
        double uLon = GPSManager.Instance.currentLongitude;
        double tLat = mascot.latitude;
        double tLon = mascot.longitude;

        double deltaLat = (tLat - uLat) * GeoNavigation.MetersPerDegreeLatitude;
        double deltaLon = (tLon - uLon) * (GeoNavigation.MetersPerDegreeLatitude * System.Math.Cos(uLat * System.Math.PI / 180.0));

        Vector3 geoOffset = new Vector3((float)deltaLon, 0f, (float)deltaLat);

        float trueHeading = GPSManager.Instance.trueHeading;
        float cameraYaw = camTransform.eulerAngles.y;
        float northYawInUnity = cameraYaw - trueHeading;
        Vector3 worldOffset = Quaternion.Euler(0f, northYawInUnity, 0f) * geoOffset;
        Vector3 finalPosition = camPos + worldOffset;

        float groundY = camPos.y - heightBelowCamera;
        if (snapToDetectedGround)
        {
            Vector3 rayOrigin = new Vector3(finalPosition.x, camPos.y + 2.0f, finalPosition.z);
            if (Physics.Raycast(rayOrigin, Vector3.down, out RaycastHit hit, 20f))
            {
                groundY = hit.point.y;
            }
        }

        finalPosition.y = groundY;

        Vector3 lookDir = camPos - finalPosition;
        lookDir.y = 0;
        if (lookDir != Vector3.zero)
        {
            Quaternion targetRot = Quaternion.LookRotation(lookDir);
            if (flipModel180) targetRot *= Quaternion.Euler(0, 180, 0);
            mascot.transform.rotation = targetRot;
        }

        finalPosition.y += PrepareMascotSize(mascot, fitUncalibratedModel: false);
        currentlyActiveMascot = mascot;
        spawnedMascots.Add(mascot);

        ShowMascotImmediately(mascot, finalPosition, camPos);
    }

    public List<DataMascot> GetUniqueLocationMascots()
    {
        if (canonicalMascots.Count == 0)
        {
            InitializeCanonicalMascots();
        }
        return canonicalMascots;
    }

    private void DeactivateAllExcept(DataMascot activeOne)
    {
        if (allMascots == null) return;
        foreach (var m in allMascots)
        {
            if (m != null && m != activeOne && m.gameObject.activeSelf)
            {
                m.gameObject.SetActive(false);
                spawnedMascots.Remove(m);
            }
        }
    }

    private void UpdateTrackedPlacement()
    {
        if (cachedPlacement == null) cachedPlacement = GetComponent<MascotGroundPlacement>();
        if (cachedPlacement == null) return;

        var gps = GPSManager.Instance;
        var candidate = targetMascot;
        if (candidate == null && !automaticPlacementCancelled)
        {
            float bestDist = float.MaxValue;
            for (int i = 0; i < canonicalMascots.Count; i++)
            {
                var m = canonicalMascots[i];
                if (m == null) continue;
                float d = gps.CalculateDistanceToTarget(m.latitude, m.longitude);
                if (d < bestDist)
                {
                    bestDist = d;
                    candidate = m;
                }
            }
        }

        if (candidate == null)
        {
            cachedPlacement.CancelPlacement();
            return;
        }

        float distance = gps.CalculateDistanceToTarget(candidate.latitude, candidate.longitude);
        if (distance <= spawnDistanceThreshold) cachedPlacement.Request(candidate);
        else if (distance > spawnDistanceThreshold + 15f) cachedPlacement.CancelPlacement();
    }

    internal void RegisterPlacedMascot(DataMascot mascot)
    {
        DeactivateAllExcept(mascot);
        currentlyActiveMascot = mascot;
        spawnedMascots.Add(mascot);
    }

    internal void ClearPlacedMascot(DataMascot mascot)
    {
        spawnedMascots.Remove(mascot);
        if (currentlyActiveMascot == mascot) currentlyActiveMascot = null;
    }

    internal float PrepareMascotSize(DataMascot mascot, bool fitUncalibratedModel)
    {
        if (!initialScales.TryGetValue(mascot, out Vector3 originalScale))
        {
            originalScale = mascot.transform.localScale;
            if (originalScale == Vector3.zero) originalScale = Vector3.one;
            initialScales[mascot] = originalScale;
        }

        return mascot.ApplyPlacementSize(originalScale, fitUncalibratedModel);
    }

    private void ShowMascotImmediately(DataMascot mascot, Vector3 finalPosition, Vector3 cameraPosition)
    {
        mascot.transform.position = finalPosition;

        if (mascot.spawnSound != null && (targetMascot == mascot || Vector3.Distance(finalPosition, cameraPosition) < 25f))
        {
            AudioSource.PlayClipAtPoint(mascot.spawnSound, cameraPosition);
        }

        mascot.gameObject.SetActive(true);
    }
}
