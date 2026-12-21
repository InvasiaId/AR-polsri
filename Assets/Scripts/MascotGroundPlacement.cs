using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

#if UNITY_EDITOR
public interface IMascotSimulationSurface
{
    bool IsTracking { get; }
    bool TryGetFloor(Ray ray, out Transform floor, out Vector3 position, out float distance);
}
#endif

// Local preview placement: GPS selects a nearby destination, never claims indoor precision.
public class MascotGroundPlacement : MonoBehaviour
{
    [Header("Konfigurasi Penempatan Lantai AR")]
    [SerializeField] private float maxGpsAccuracyMeters = 10f;
    [SerializeField] private float maxPlacementGpsDistanceMeters = 20f;
    [SerializeField] private float trackingLossGraceSeconds = 2.5f;

    private ARRaycastManager rays;
    private ARPlaneManager planes;
    private ARAnchorManager anchors;
    private ARAnchor currentAnchor;
    private DataMascot pending;
    private DataMascot placed;
    private Vector3 placedFloorPoint;
    private readonly List<ARRaycastHit> hits = new List<ARRaycastHit>();
    private int floor = 1;
    private bool indoor;
    private string status = "Pilih tujuan untuk menampilkan maskot.";
    private string placementFeedback;

    private PlacementReticleController reticle;
    private PlacementOverlayUI overlayUI;
    private AudioSource spawnAudioSource;
    private float trackingLostAt = -1f;
    private Camera cachedCamera;

#if UNITY_EDITOR
    public IMascotSimulationSurface SimulationSurface { private get; set; }

    public void ResetSimulationPlacementContext()
    {
        if (!HasSimulatedSurface) return;
        CancelPlacement();
        floor = 1;
        indoor = false;
    }
#endif

    public bool HasSimulatedSurface
    {
        get
        {
#if UNITY_EDITOR
            return SimulationSurface != null;
#else
            return false;
#endif
        }
    }

    public bool TrackingReady
    {
        get
        {
#if UNITY_EDITOR
            if (SimulationSurface != null) return SimulationSurface.IsTracking;
#endif
            return ARSession.state == ARSessionState.SessionTracking;
        }
    }

    public DataMascot PlacedMascot => placed;
    public DataMascot PendingMascot => pending;
    public bool IsMascotPlaced => placed != null && placed.gameObject.activeInHierarchy;
    public Vector3 PlacedFloorWorldPoint => placed != null ? placed.transform.TransformPoint(placedFloorPoint) : Vector3.zero;
    public string PlacementStatus
    {
        get { bool ready = CanPlace(); return ready && placementFeedback != null ? placementFeedback : status; }
    }

    public void CancelPlacement()
    {
        if (placed != null)
        {
            Transform parentBeforeCancel = placed.transform.parent;
            placed.gameObject.SetActive(false);
            if (parentBeforeCancel != null && currentAnchor != null && parentBeforeCancel == currentAnchor.transform)
            {
                placed.transform.SetParent(null, true);
            }

            if (ARManager.Instance != null)
            {
                ARManager.Instance.ClearPlacedMascot(placed);
            }
        }

        ReleaseCurrentAnchor();
        placed = null;
        pending = null;
        placementFeedback = null;
        trackingLostAt = -1f;

        if (reticle != null)
        {
            reticle.Hide();
        }

        if (InfoPanelUI.Instance != null)
        {
            InfoPanelUI.Instance.HideInfo();
        }
    }

    private void Start()
    {
        var origin = FindObjectOfType<Unity.XR.CoreUtils.XROrigin>();
        if (origin == null)
        {
            status = "Origin AR tidak tersedia.";
        }
        else
        {
            planes = origin.GetComponent<ARPlaneManager>();
            if (planes == null) planes = origin.gameObject.AddComponent<ARPlaneManager>();
            planes.requestedDetectionMode = PlaneDetectionMode.Horizontal;

            rays = origin.GetComponent<ARRaycastManager>();
            if (rays == null) rays = origin.gameObject.AddComponent<ARRaycastManager>();

            anchors = origin.GetComponent<ARAnchorManager>();
            if (anchors == null) anchors = origin.gameObject.AddComponent<ARAnchorManager>();
        }

        EnsureAudioSource();
        EnsureVisualControllers();
    }

    public void Request(DataMascot mascot)
    {
        if (mascot == null || (mascot == placed && mascot.gameObject.activeSelf)) return;
        if (placed != null) CancelPlacement();
        if (pending != mascot) placementFeedback = null;
        pending = mascot;
    }

    private void Update()
    {
        if (placed != null && placed.floorNumber != floor)
        {
            var retry = placed;
            CancelPlacement();
            pending = retry;
        }

        if (placed != null && !TrackingReady)
        {
            if (HasSimulatedSurface)
            {
                var retry = placed;
                CancelPlacement();
                pending = retry;
            }
            else
            {
                if (trackingLostAt < 0f)
                {
                    trackingLostAt = Time.realtimeSinceStartup;
                }
                else if (Time.realtimeSinceStartup - trackingLostAt >= trackingLossGraceSeconds)
                {
                    var retry = placed;
                    CancelPlacement();
                    pending = retry;
                }
            }
        }
        else
        {
            trackingLostAt = -1f;
        }

        UpdateReticleAndOverlay();
    }

    private void OnDisable()
    {
        if (reticle != null)
        {
            reticle.Hide();
        }

        if (overlayUI != null)
        {
            overlayUI.UpdateView(false, string.Empty, false, false, floor, indoor, Color.clear);
        }
    }

    private void OnDestroy()
    {
        DetachOverlayEvents();
        ReleaseCurrentAnchor();
    }

    private bool CanPlace()
    {
        Camera cam = GetActiveCamera();
        if (pending == null)
        {
            if (placed != null && placed.gameObject.activeInHierarchy && cam != null)
            {
                Vector3 floorPoint = placed.transform.TransformPoint(placedFloorPoint);
                float distance = Vector3.Distance(cam.transform.position, floorPoint);
                status = $"Jarak kamera ke maskot {distance:F1} m.";
            }
            else if (ARManager.Instance != null && ARManager.Instance.CurrentTarget != null)
            {
                DataMascot target = ARManager.Instance.CurrentTarget;
                GPSManager gpsTarget = GPSManager.Instance;
                if (gpsTarget != null && gpsTarget.isGPSReady)
                {
                    double distToTarget = GeoNavigation.Distance(
                        new GeoCoordinate(gpsTarget.currentLatitude, gpsTarget.currentLongitude),
                        new GeoCoordinate(target.latitude, target.longitude));
                    status = $"Menuju {target.GetDisplayTitle()} ({distToTarget:0} m).";
                }
                else
                {
                    status = $"Menuju {target.GetDisplayTitle()}. Menunggu sinyal GPS...";
                }
            }
            else
            {
                status = "Pilih tujuan pada minimap.";
            }
            return false;
        }

        if (pending.floorNumber != floor)
        {
            status = "Tujuan berada di lantai " + pending.floorNumber;
            return false;
        }

        if (!TrackingReady)
        {
            status = "Menunggu tracking kamera AR.";
            return false;
        }

        var gps = GPSManager.Instance;
        if (gps != null && gps.isGPSReady && CampusMapManager.Instance != null &&
            !CampusMapManager.Instance.IsInsideCampus(gps.currentLatitude, gps.currentLongitude))
        {
            status = "Lokasi berada di luar area kampus.";
            return false;
        }

        if (!indoor)
        {
            if (gps == null || !gps.isGPSReady || !GeoNavigation.IsFinite(gps.horizontalAccuracy) || gps.horizontalAccuracy > maxGpsAccuracyMeters)
            {
                status = $"Menunggu GPS terbaru dengan akurasi maksimal {maxGpsAccuracyMeters:0} m.";
                return false;
            }

            double distance = GeoNavigation.Distance(
                new GeoCoordinate(gps.currentLatitude, gps.currentLongitude),
                new GeoCoordinate(pending.latitude, pending.longitude));
            if (distance > maxPlacementGpsDistanceMeters)
            {
                status = $"Dekati tujuan hingga dalam jarak {maxPlacementGpsDistanceMeters:0} m (saat ini {distance:0} m).";
                return false;
            }
        }

        status = "Arahkan tengah kamera ke lantai, lalu konfirmasi. Pratinjau lokal, bukan titik GPS presisi.";
        return HasSimulatedSurface || rays != null;
    }

    public bool TryPlaceAtScreenCenter()
    {
        Camera cam = GetActiveCamera();
        if (!CanPlace() || cam == null) return false;

#if UNITY_EDITOR
        if (SimulationSurface != null)
        {
            if (!SimulationSurface.TryGetFloor(cam.ViewportPointToRay(new Vector3(0.5f, 0.5f)),
                out Transform floorTransform, out Vector3 position, out float distance))
            {
                placementFeedback = "Lantai belum terdeteksi. Arahkan kamera lebih menunduk.";
                return false;
            }
            PlaceOnPlane(floorTransform, position, distance);
            return pending == null && placed != null;
        }
#endif

        if (rays == null || !rays.Raycast(new Vector2(Screen.width / 2f, Screen.height / 2f), hits, TrackableType.PlaneWithinPolygon))
        {
            placementFeedback = "Lantai belum terdeteksi. Arahkan kamera lebih menunduk.";
            return false;
        }

        if (!TryPickHorizontalPlaneHit(out ARPlane bestPlane, out Pose bestPose, out float bestDistance))
        {
            placementFeedback = "Bidik permukaan lantai datar yang sedang terlacak.";
            return false;
        }

        PlaceOnPlane(bestPlane.transform, bestPose.position, bestDistance);
        return pending == null && placed != null;
    }

    private void PlaceOnPlane(Transform plane, Vector3 position, float distance)
    {
        var manager = ARManager.Instance;
        var cam = GetActiveCamera();
        var mascot = pending;
        if (manager == null || cam == null || mascot == null) return;

        float limit = manager.maximumArPlacementDistance;
        if (!GeoNavigation.IsFinite(distance) || !(distance > 0f && distance <= limit))
        {
            placementFeedback = $"Bidik lantai dalam {limit:0.#} m dari kamera atau maju mendekati titiknya.";
            return;
        }
        if (mascot.GetComponentInChildren<Renderer>(true) == null)
        {
            placementFeedback = "Model maskot tidak tersedia.";
            return;
        }

        if (placed != null && placed != mascot)
        {
            placed.gameObject.SetActive(false);
        }

        ReleaseCurrentAnchor();

        Transform targetParent = plane;
        ARPlane arPlane = (!HasSimulatedSurface && plane != null) ? plane.GetComponent<ARPlane>() : null;
        if (arPlane != null && anchors != null && anchors.enabled && anchors.subsystem != null)
        {
            ARAnchor attached = anchors.AttachAnchor(arPlane, new Pose(position, Quaternion.identity));
            if (attached != null)
            {
                currentAnchor = attached;
                targetParent = attached.transform;
            }
        }

        mascot.transform.SetParent(targetParent, true);
        mascot.transform.position = position;
        Vector3 direction = cam.transform.position - position;
        direction.y = 0;
        if (direction.sqrMagnitude > 0.001f) mascot.transform.rotation = Quaternion.LookRotation(direction);
        if (manager.flipModel180) mascot.transform.Rotate(0, 180, 0);
        foreach (var animator in mascot.GetComponentsInChildren<Animator>(true)) animator.applyRootMotion = false;

        float footOffset = manager.PrepareMascotSize(mascot, fitUncalibratedModel: true);
        mascot.transform.position += Vector3.up * footOffset;
        placedFloorPoint = mascot.transform.InverseTransformPoint(position);
        mascot.gameObject.SetActive(true);
        manager.RegisterPlacedMascot(mascot);
        PlaySpawnSound(mascot);

        placed = mascot;
        pending = null;
        placementFeedback = null;
        trackingLostAt = -1f;

        if (reticle != null)
        {
            reticle.Hide();
        }
    }

    private bool TryPickHorizontalPlaneHit(out ARPlane bestPlane, out Pose bestPose, out float bestDistance)
    {
        bestPlane = null;
        bestPose = default;
        bestDistance = float.MaxValue;

        if (planes == null) return false;

        for (int i = 0; i < hits.Count; i++)
        {
            ARRaycastHit hit = hits[i];
            ARPlane candidatePlane = planes.GetPlane(hit.trackableId);
            if (candidatePlane == null) continue;
            if (candidatePlane.alignment != PlaneAlignment.HorizontalUp) continue;
            if (candidatePlane.trackingState != TrackingState.Tracking) continue;
            if (hit.distance < bestDistance)
            {
                bestDistance = hit.distance;
                bestPlane = candidatePlane;
                bestPose = hit.pose;
            }
        }

        return bestPlane != null;
    }

    private void UpdateReticleAndOverlay()
    {
        bool ready = CanPlace();
        UpdateReticle(ready);

        if (overlayUI == null) return;

        bool isPlacedNow = IsMascotPlaced;
        bool hasTarget = ARManager.Instance != null && ARManager.Instance.CurrentTarget != null;
        bool showOverlay = pending != null || isPlacedNow || indoor || hasTarget;

        string message = ready && placementFeedback != null ? placementFeedback : status;
        Color accent = isPlacedNow || ready
            ? new Color(0.06f, 0.78f, 0.52f, 0.7f)
            : new Color(0.95f, 0.65f, 0.15f, 0.65f);

        overlayUI.UpdateView(showOverlay, message, ready, isPlacedNow, floor, indoor, accent);
    }

    private void UpdateReticle(bool isReady)
    {
        if (reticle == null) return;

        if (pending == null || IsMascotPlaced || !TrackingReady)
        {
            reticle.Hide();
            return;
        }

        Camera cam = GetActiveCamera();
        if (cam == null)
        {
            reticle.Hide();
            return;
        }

        float maxDist = ARManager.Instance != null ? ARManager.Instance.maximumArPlacementDistance : 4f;

#if UNITY_EDITOR
        if (SimulationSurface != null)
        {
            if (SimulationSurface.TryGetFloor(cam.ViewportPointToRay(new Vector3(0.5f, 0.5f)),
                out Transform _, out Vector3 simPos, out float simDist) &&
                simDist > 0f && simDist <= maxDist)
            {
                reticle.ShowAt(simPos, Quaternion.identity, isReady);
            }
            else
            {
                reticle.Hide();
            }
            return;
        }
#endif

        if (rays != null &&
            rays.Raycast(new Vector2(Screen.width / 2f, Screen.height / 2f), hits, TrackableType.PlaneWithinPolygon) &&
            TryPickHorizontalPlaneHit(out ARPlane _, out Pose hitPose, out float hitDist) &&
            hitDist > 0f && hitDist <= maxDist)
        {
            reticle.ShowAt(hitPose.position, hitPose.rotation, isReady);
        }
        else
        {
            reticle.Hide();
        }
    }

    private void EnsureAudioSource()
    {
        if (spawnAudioSource == null)
        {
            spawnAudioSource = GetComponent<AudioSource>();
        }
        if (spawnAudioSource == null)
        {
            spawnAudioSource = gameObject.AddComponent<AudioSource>();
            spawnAudioSource.playOnAwake = false;
            spawnAudioSource.spatialBlend = 0f;
        }
    }

    private void PlaySpawnSound(DataMascot mascot)
    {
        if (mascot == null || mascot.spawnSound == null) return;
        EnsureAudioSource();
        if (spawnAudioSource != null)
        {
            spawnAudioSource.PlayOneShot(mascot.spawnSound);
        }
    }

    private void EnsureVisualControllers()
    {
        if (reticle == null)
        {
            reticle = GetComponent<PlacementReticleController>();
            if (reticle == null) reticle = gameObject.AddComponent<PlacementReticleController>();
        }

        if (overlayUI == null)
        {
            overlayUI = GetComponent<PlacementOverlayUI>();
            if (overlayUI == null) overlayUI = gameObject.AddComponent<PlacementOverlayUI>();
            AttachOverlayEvents();
        }
    }

    private void AttachOverlayEvents()
    {
        if (overlayUI == null) return;
        overlayUI.PlaceRequested += HandlePlaceRequested;
        overlayUI.RepositionRequested += HandleRepositionRequested;
        overlayUI.CancelRequested += HandleCancelRequested;
        overlayUI.FloorDecreaseRequested += HandleFloorDecreaseRequested;
        overlayUI.FloorIncreaseRequested += HandleFloorIncreaseRequested;
        overlayUI.IndoorToggled += HandleIndoorToggled;
    }

    private void DetachOverlayEvents()
    {
        if (overlayUI == null) return;
        overlayUI.PlaceRequested -= HandlePlaceRequested;
        overlayUI.RepositionRequested -= HandleRepositionRequested;
        overlayUI.CancelRequested -= HandleCancelRequested;
        overlayUI.FloorDecreaseRequested -= HandleFloorDecreaseRequested;
        overlayUI.FloorIncreaseRequested -= HandleFloorIncreaseRequested;
        overlayUI.IndoorToggled -= HandleIndoorToggled;
    }

    private void HandlePlaceRequested()
    {
        TryPlaceAtScreenCenter();
    }

    private void HandleRepositionRequested()
    {
        DataMascot retry = placed;
        if (retry == null) return;
        CancelPlacement();
        pending = retry;
        placementFeedback = null;
    }

    private void HandleCancelRequested()
    {
        if (ARManager.Instance != null)
        {
            ARManager.Instance.ClearNavigationTarget();
        }
        else
        {
            CancelPlacement();
        }
    }

    private void HandleFloorDecreaseRequested()
    {
        floor = Mathf.Max(1, floor - 1);
    }

    private void HandleFloorIncreaseRequested()
    {
        floor = Mathf.Min(12, floor + 1);
    }

    private void HandleIndoorToggled(bool value)
    {
        indoor = value;
    }

    private void ReleaseCurrentAnchor()
    {
        if (currentAnchor != null)
        {
            Destroy(currentAnchor.gameObject);
            currentAnchor = null;
        }
    }

    private Camera GetActiveCamera()
    {
        if (cachedCamera != null && cachedCamera.isActiveAndEnabled)
        {
            return cachedCamera;
        }

        cachedCamera = Camera.main;
        return cachedCamera;
    }
}
