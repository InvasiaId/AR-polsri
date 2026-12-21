using UnityEngine;
using System.Collections;
using System;

public class GPSManager : MonoBehaviour
{
    public static GPSManager Instance { get; private set; }

    [Header("Testing Options")]
    public bool useMockLocation = false;
    public double mockLatitude = -2.983;
    public double mockLongitude = 104.733;
    [Tooltip("Arah hadap kompas simulasi (0-360). Gunakan tombol Q dan E saat Play untuk memutar")]
    public float mockHeading = 0f;

    [NonSerialized] public bool mockKeyboardControls = true;
    [NonSerialized] public bool mockSignalAvailable = true;
    [NonSerialized] public float mockAccuracyMeters = 3f;

    [Header("Status")]
    public bool isGPSReady = false;
    [NonSerialized] public double currentLatitude;
    [NonSerialized] public double currentLongitude;

    public float trueHeading { get; private set; }

    [Header("Kualitas & Stabilitas Lokasi")]
    [Min(1)] public float maximumAccuracyMeters = 25f;
    [Min(1)] public float maximumFixAgeSeconds = 10f;
    [Min(0)] public float stationaryRadiusMeters = 2.5f;
    [Min(1)] public float maximumWalkingSpeed = 6f;
    [Min(0.1f)] public float locationSmoothingSeconds = 1.2f;
    [Min(1)] public float maximumHeadingAccuracy = 30f;
    public bool hasCompassHeading { get; private set; }
    public bool NeedsCompassCalibration => !useMockLocation && !hasCompassHeading;
    public double rawLatitude { get; private set; }
    public double rawLongitude { get; private set; }
    public float horizontalAccuracy { get; private set; }
    public double fixTimestamp { get; private set; }

    private readonly GpsPositionFilter positionFilter = new GpsPositionFilter();
    private double lastCompassTimestamp;
    private float lastCompassReceivedAt;
    private float filteredHeading;

    // Monotonic clock-skew tracking: tolerates devices whose wall clock differs from GNSS UTC.
    private double lastObservedRawTimestamp;
    private double lastObservedMonoTime;
    private bool hasCalibratedClockOffset;
    private double clockSkewSeconds;
    private float nextRecoveryAttemptAt;

    private Coroutine initCoroutine;

    private void Awake()
    {
        if (Instance == null)
            Instance = this;
        else if (Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        currentLatitude = 0;
        currentLongitude = 0;
    }

    private void Start()
    {
        StartGPS();
    }

    private void OnDisable()
    {
        StopHardwareSensors();
    }

    private void OnDestroy()
    {
        StopHardwareSensors();
        if (Instance == this) Instance = null;
    }

    private void OnApplicationPause(bool paused)
    {
        if (useMockLocation) return;
        if (paused)
        {
            StopHardwareSensors();
        }
        else
        {
            StartGPS();
        }
    }

    private void StopHardwareSensors()
    {
        if (initCoroutine != null)
        {
            StopCoroutine(initCoroutine);
            initCoroutine = null;
        }
        if (!useMockLocation)
        {
            if (Input.location.status == LocationServiceStatus.Running ||
                Input.location.status == LocationServiceStatus.Initializing)
            {
                Input.location.Stop();
            }
            Input.compass.enabled = false;
        }
        isGPSReady = false;
        hasCompassHeading = false;
    }

    public void StartGPS()
    {
        isGPSReady = false;
        positionFilter.Reset();
        lastObservedRawTimestamp = 0;
        lastObservedMonoTime = 0;
        hasCalibratedClockOffset = false;
        clockSkewSeconds = 0;

#if UNITY_EDITOR
        if (!useMockLocation && !Input.location.isEnabledByUser)
        {
            useMockLocation = true;
            Debug.Log("[GPSManager] Unity Editor terdeteksi. Mengaktifkan Mock Location otomatis untuk simulasi POLSRI.");
        }
#endif

        if (useMockLocation)
        {
            ApplyMockLocation();
            Debug.Log("[GPSManager] Using Mock Location for testing. Not checking actual GPS.");
            return;
        }

        if (initCoroutine != null)
        {
            StopCoroutine(initCoroutine);
            initCoroutine = null;
        }
        initCoroutine = StartCoroutine(InitializeGPSRoutine());
    }

    private IEnumerator InitializeGPSRoutine()
    {
        isGPSReady = false;

        bool permissionResolved = false;
        AndroidPermissionCoordinator.GetOrCreate().EnsureStartupPermissions((_, __) => permissionResolved = true);
        float permWait = 30f;
        while (!permissionResolved && permWait > 0f)
        {
            permWait -= Time.unscaledDeltaTime;
            yield return null;
        }

        if (!Input.location.isEnabledByUser || !HasLocationPermission())
        {
#if UNITY_EDITOR
            Debug.LogWarning("[GPSManager] Unity Editor pada PC tidak memiliki sensor GPS fisik. Beralih ke Mock Location.");
            useMockLocation = true;
            ApplyMockLocation();
            initCoroutine = null;
            yield break;
#else
            Debug.LogWarning("[GPSManager] GPS belum aktif atau izin lokasi ditolak.");
            isGPSReady = false;
            initCoroutine = null;
            yield break;
#endif
        }

        if (Input.location.status != LocationServiceStatus.Running &&
            Input.location.status != LocationServiceStatus.Initializing)
        {
            Input.location.Start(5f, 0f);
        }
        Input.compass.enabled = true;

        int maxWait = 20;
        while (Input.location.status == LocationServiceStatus.Initializing && maxWait > 0)
        {
            yield return new WaitForSecondsRealtime(1f);
            maxWait--;
        }

        if (maxWait < 1 || Input.location.status == LocationServiceStatus.Failed)
        {
            Debug.LogError("[GPSManager] GPS Initialization timed out or failed.");
            isGPSReady = false;
            initCoroutine = null;
            nextRecoveryAttemptAt = Time.unscaledTime + 5f;
            yield break;
        }

        Debug.Log("[GPSManager] Layanan GPS aktif; menunggu koordinat yang akurat dan terbaru.");
        initCoroutine = null;
    }

    private void Update()
    {
        if (useMockLocation)
        {
            float moveSpeed = 0.00005f;
            if (mockKeyboardControls && (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)))
                mockLatitude += moveSpeed * Time.deltaTime;
            if (mockKeyboardControls && (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)))
                mockLatitude -= moveSpeed * Time.deltaTime;
            if (mockKeyboardControls && (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)))
                mockLongitude += moveSpeed * Time.deltaTime;
            if (mockKeyboardControls && (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)))
                mockLongitude -= moveSpeed * Time.deltaTime;

            if (mockKeyboardControls && Input.GetKey(KeyCode.Q))
                mockHeading = (mockHeading - 60f * Time.deltaTime + 360f) % 360f;
            if (mockKeyboardControls && Input.GetKey(KeyCode.E))
                mockHeading = (mockHeading + 60f * Time.deltaTime) % 360f;

            ApplyMockLocation();
            return;
        }

        if (!Input.location.isEnabledByUser || !HasLocationPermission())
        {
            isGPSReady = false;
            hasCompassHeading = false;
            return;
        }

        if (Input.location.status != LocationServiceStatus.Running)
        {
            isGPSReady = false;
            hasCompassHeading = false;
            if (initCoroutine == null &&
                (Input.location.status == LocationServiceStatus.Failed || Input.location.status == LocationServiceStatus.Stopped) &&
                Time.unscaledTime >= nextRecoveryAttemptAt)
            {
                nextRecoveryAttemptAt = Time.unscaledTime + 5f;
                StartGPS();
            }
            return;
        }

        LocationInfo fix = Input.location.lastData;
        rawLatitude = fix.latitude;
        rawLongitude = fix.longitude;
        horizontalAccuracy = fix.horizontalAccuracy;
        fixTimestamp = fix.timestamp;

        double utcNow = (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
        double monoNow = Time.realtimeSinceStartupAsDouble;

        if (fixTimestamp > 0)
        {
            if (lastObservedRawTimestamp > 0 && fixTimestamp > lastObservedRawTimestamp)
            {
                // Live hardware progression proves the sample is fresh even if phone wall clock differs from GNSS UTC.
                double instantSkew = utcNow - fixTimestamp;
                if (Math.Abs(instantSkew) > 2.0)
                {
                    clockSkewSeconds = instantSkew;
                    hasCalibratedClockOffset = true;
                }
            }
            if (fixTimestamp != lastObservedRawTimestamp)
            {
                lastObservedRawTimestamp = fixTimestamp;
                lastObservedMonoTime = monoNow;
            }
        }

        double adjustedNow = hasCalibratedClockOffset ? (utcNow - clockSkewSeconds) : utcNow;
        positionFilter.MaxAccuracy = maximumAccuracyMeters;
        positionFilter.MaxAge = maximumFixAgeSeconds;
        positionFilter.StationaryRadius = stationaryRadiusMeters;
        positionFilter.MaxSpeed = maximumWalkingSpeed;
        positionFilter.SmoothingSeconds = locationSmoothingSeconds;

        if (positionFilter.TryAccept(new GeoCoordinate(rawLatitude, rawLongitude), horizontalAccuracy, fixTimestamp, adjustedNow))
        {
            currentLatitude = positionFilter.Position.Latitude;
            currentLongitude = positionFilter.Position.Longitude;
        }

        isGPSReady = positionFilter.IsFresh(adjustedNow);
        UpdateCompass();
    }

    internal void ApplyMockLocation()
    {
        if (!useMockLocation) return;
        currentLatitude = rawLatitude = mockLatitude;
        currentLongitude = rawLongitude = mockLongitude;
        trueHeading = Mathf.Repeat(mockHeading, 360f);
        horizontalAccuracy = mockAccuracyMeters;
        hasCompassHeading = GeoNavigation.IsFinite(mockHeading);
        isGPSReady = mockSignalAvailable && GeoNavigation.IsValid(new GeoCoordinate(mockLatitude, mockLongitude))
            && GeoNavigation.IsFinite(mockAccuracyMeters) && mockAccuracyMeters > 0
            && mockAccuracyMeters <= maximumAccuracyMeters;
        if (isGPSReady)
        {
            fixTimestamp = (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
        }
    }

    private void UpdateCompass()
    {
        ProcessCompassSample(Input.compass.trueHeading, Input.compass.headingAccuracy,
            Input.compass.timestamp, Time.realtimeSinceStartup, Time.unscaledDeltaTime);
    }

    internal void ProcessCompassSample(float heading, float accuracy, double timestamp, float receivedAt, float deltaTime)
    {
        if (receivedAt - lastCompassReceivedAt > 5f) hasCompassHeading = false;
        if (timestamp > lastCompassTimestamp && accuracy >= 0 && accuracy <= maximumHeadingAccuracy
            && GeoNavigation.IsFinite(heading))
        {
            float normalized = Mathf.Repeat(heading, 360f);
            lastCompassTimestamp = timestamp;
            lastCompassReceivedAt = receivedAt;
            if (!hasCompassHeading)
            {
                trueHeading = filteredHeading = normalized;
            }
            else if (Mathf.Abs(Mathf.DeltaAngle(filteredHeading, normalized)) > 2f)
            {
                float alpha = 1f - Mathf.Exp(-Mathf.Max(0.001f, deltaTime) / 0.18f);
                filteredHeading = Mathf.Repeat(Mathf.LerpAngle(filteredHeading, normalized, alpha), 360f);
            }
            hasCompassHeading = true;
        }
        if (hasCompassHeading)
        {
            trueHeading = Mathf.Repeat(Mathf.MoveTowardsAngle(trueHeading, filteredHeading, 120f * Mathf.Max(0f, deltaTime)), 360f);
        }
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (hasFocus && !useMockLocation && initCoroutine == null)
        {
            if (!isGPSReady && HasLocationPermission() && Input.location.isEnabledByUser &&
                Input.location.status != LocationServiceStatus.Running &&
                Input.location.status != LocationServiceStatus.Initializing)
            {
                StartGPS();
            }
        }
    }

    public bool HasLocationPermission()
    {
        return AndroidPermissionCoordinator.GetOrCreate().HasAnyLocationPermission();
    }

    public float CalculateDistanceToTarget(double targetLat, double targetLon)
    {
        return (float)GeoNavigation.Distance(new GeoCoordinate(currentLatitude, currentLongitude),
            new GeoCoordinate(targetLat, targetLon));
    }
}
