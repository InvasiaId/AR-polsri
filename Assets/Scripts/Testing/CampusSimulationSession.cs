#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.XR.ARFoundation;

// Editor-only sensor source. Model selection and placement still run through the app.
public sealed class CampusSimulationSession : MonoBehaviour, IMascotSimulationSurface
{
    public const string SessionKey = "AR.POLSRI.CampusSimulation";
    public static CampusSimulationSession Instance { get; private set; }
    public DataMascot[] Mascots { get; private set; }
    public int SelectedIndex { get; private set; }
    public bool IsTracking { get; set; } = true;
    public bool FloorDetected { get; set; } = true;
    public bool IsReviewRunning { get; private set; }
    public string LastReportPath { get; private set; }
    public Camera SimulationCamera { get; private set; }
    public MascotGroundPlacement Placement { get; private set; }
    public GPSManager Gps { get; private set; }
    public ARManager Manager { get; private set; }
    private Collider floorCollider;
    private Transform floorOrigin;
    private double anchorLatitude, anchorLongitude;
    private float yaw, pitch = 25f;
    private Material groundMaterial;
    private Texture2D gridTexture;
    private Coroutine review;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void StartRequestedSession()
    {
        if (SessionState.GetBool(SessionKey, false) && FindObjectOfType<ARManager>() != null)
            new GameObject("[Simulasi Kampus - Editor]").AddComponent<CampusSimulationSession>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        Manager = FindObjectOfType<ARManager>();
        Gps = FindObjectOfType<GPSManager>();
        SimulationCamera = Camera.main;
        if (Manager == null || Gps == null || SimulationCamera == null)
            throw new InvalidOperationException("Buka scene AR.unity untuk menjalankan simulasi.");
        Mascots = FindObjectsOfType<DataMascot>(true).OrderBy(m => m.gameObject.name, StringComparer.Ordinal).ToArray();
        Placement = Manager != null ? Manager.GetComponent<MascotGroundPlacement>() : null;
        if (Placement != null) Placement.SimulationSurface = this;
        Gps.useMockLocation = true;
        Gps.mockKeyboardControls = false;
        Manager.testModeEditor = false;
        Manager.spawnAllMascotsImmediately = false;
        var arSession = FindObjectOfType<ARSession>();
        if (arSession != null) arSession.enabled = false;
        foreach (var behaviour in SimulationCamera.GetComponents<Behaviour>())
            if (behaviour is ARCameraManager || behaviour is ARCameraBackground || behaviour is AROcclusionManager ||
                behaviour.GetType().Name == "TrackedPoseDriver") behaviour.enabled = false;
        // The authored campus mesh is an editing reference, not a reconstruction of this AR floor.
        foreach (var renderer in FindObjectsOfType<Renderer>())
            if (renderer.GetComponentInParent<DataMascot>() == null) renderer.enabled = false;
        foreach (var collider in FindObjectsOfType<Collider>())
            if (collider.GetComponentInParent<DataMascot>() == null) collider.enabled = false;
        SimulationCamera.enabled = true;
        SimulationCamera.clearFlags = CameraClearFlags.SolidColor;
        SimulationCamera.backgroundColor = new Color(0.57f, 0.72f, 0.83f);
        SimulationCamera.fieldOfView = 60;
        SimulationCamera.nearClipPlane = 0.03f;
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.7f, 0.7f, 0.7f);
        CreateFloor();
    }

    private IEnumerator Start()
    {
        // ARManager.Start hides authored models. Select after that initialization completes.
        yield return null;
        if (Mascots.Length > 0) SelectMascot(0);
    }

    private void CreateFloor()
    {
        floorOrigin = new GameObject("Acuan lantai simulasi").transform;
        floorOrigin.SetParent(transform, false);
        var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ground.name = "Lantai simulasi - kotak 1 meter";
        ground.transform.SetParent(floorOrigin, false);
        ground.transform.position = new Vector3(0, -0.02f, 0);
        ground.transform.localScale = new Vector3(80, 0.04f, 80);
        floorCollider = ground.GetComponent<Collider>();
        gridTexture = new Texture2D(64, 64, TextureFormat.RGB24, false);
        gridTexture.wrapMode = TextureWrapMode.Repeat;
        gridTexture.filterMode = FilterMode.Bilinear;
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
                gridTexture.SetPixel(x, y, x < 2 || y < 2 ? new Color(0.48f, 0.57f, 0.59f) : new Color(0.82f, 0.86f, 0.84f));
        gridTexture.Apply();
        groundMaterial = new Material(Shader.Find("Standard"));
        groundMaterial.mainTexture = gridTexture;
        groundMaterial.mainTextureScale = new Vector2(80, 80);
        groundMaterial.SetFloat("_Glossiness", 0);
        ground.GetComponent<Renderer>().sharedMaterial = groundMaterial;
    }

    public void SelectMascot(int index)
    {
        if (Mascots == null || Mascots.Length == 0) return;
        SelectedIndex = (index % Mascots.Length + Mascots.Length) % Mascots.Length;
        SetLocationScenario(10);
    }

    // Positive numbers are meters south of the selected destination. A large offset tests the geofence.
    public void SetLocationScenario(float metersFromTarget)
    {
        Manager.ClearNavigationTarget();
        ResetCamera();
        var target = Mascots[SelectedIndex];
        anchorLatitude = target.latitude - metersFromTarget / 111319.9;
        anchorLongitude = target.longitude;
        Gps.mockSignalAvailable = true;
        Gps.mockAccuracyMeters = 3;
        UpdateLocation();
        Manager.SetNavigationTarget(target);
    }

    public void ResetCamera()
    {
        yaw = 0; pitch = 25;
        SimulationCamera.transform.SetPositionAndRotation(new Vector3(0, 1.6f, 0), Quaternion.Euler(pitch, yaw, 0));
    }

    public void SetCameraPose(Vector3 position, Quaternion rotation)
    {
        SimulationCamera.transform.SetPositionAndRotation(position, rotation);
        yaw = rotation.eulerAngles.y;
        pitch = Mathf.DeltaAngle(0, rotation.eulerAngles.x);
        UpdateLocation();
    }

    private void Update()
    {
        if (!IsReviewRunning && Input.GetMouseButton(1))
        {
            yaw += Input.GetAxis("Mouse X") * 2;
            pitch = Mathf.Clamp(pitch - Input.GetAxis("Mouse Y") * 2, -80, 80);
            var rotation = Quaternion.Euler(pitch, yaw, 0);
            Vector3 movement = Vector3.zero;
            if (Input.GetKey(KeyCode.W)) movement.z++;
            if (Input.GetKey(KeyCode.S)) movement.z--;
            if (Input.GetKey(KeyCode.D)) movement.x++;
            if (Input.GetKey(KeyCode.A)) movement.x--;
            movement = Quaternion.Euler(0, yaw, 0) * movement.normalized;
            if (Input.GetKey(KeyCode.E)) movement.y++;
            if (Input.GetKey(KeyCode.Q)) movement.y--;
            Vector3 position = SimulationCamera.transform.position + movement * (Input.GetKey(KeyCode.LeftShift) ? 5 : 1.5f) * Time.unscaledDeltaTime;
            position.y = Mathf.Max(0.2f, position.y);
            SimulationCamera.transform.SetPositionAndRotation(position, rotation);
        }
        UpdateLocation();
    }

    private void UpdateLocation()
    {
        var position = SimulationCamera.transform.position;
        Gps.mockLatitude = anchorLatitude + position.z / 111319.9;
        Gps.mockLongitude = anchorLongitude + position.x / (111319.9 * Math.Cos(anchorLatitude * Math.PI / 180));
        Gps.mockHeading = SimulationCamera.transform.eulerAngles.y;
        Gps.ApplyMockLocation();
    }

    public bool TryGetFloor(Ray ray, out Transform floor, out Vector3 position, out float distance)
    {
        floor = null; position = Vector3.zero; distance = 0;
        if (floorCollider == null || !IsTracking || !FloorDetected || !floorCollider.Raycast(ray, out RaycastHit hit, 1000)) return false;
        floor = floorOrigin; position = hit.point; distance = hit.distance;
        return true;
    }

    public int RenderersInCamera(DataMascot mascot)
    {
        if (mascot == null || !mascot.gameObject.activeInHierarchy) return 0;
        var planes = GeometryUtility.CalculateFrustumPlanes(SimulationCamera);
        return mascot.GetComponentsInChildren<Renderer>().Count(r => r.enabled &&
            (SimulationCamera.cullingMask & (1 << r.gameObject.layer)) != 0 && GeometryUtility.TestPlanesAABB(planes, r.bounds));
    }

    public void CaptureCamera(string path)
    {
        var original = SimulationCamera.targetTexture;
        var active = RenderTexture.active;
        var rt = RenderTexture.GetTemporary(1280, 720, 24);
        var texture = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        try
        {
            SimulationCamera.targetTexture = rt;
            SimulationCamera.Render();
            RenderTexture.active = rt;
            texture.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
        }
        finally
        {
            SimulationCamera.targetTexture = original;
            RenderTexture.active = active;
            RenderTexture.ReleaseTemporary(rt);
            Destroy(texture);
        }
    }

    private bool stopRequested;

    public void StartReview()
    {
        if (!IsReviewRunning)
        {
            stopRequested = false;
            IsReviewRunning = true;
            review = StartCoroutine(ReviewAll());
        }
    }

    public void StopReview()
    {
        stopRequested = true;
    }

    private IEnumerator ReviewAll()
    {
        LastReportPath = Path.GetFullPath(Path.Combine(Application.dataPath, "../SimulationResults/" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")));
        var lines = new List<string> { "maskot,berhasil_ditempatkan,aktif,renderer_dalam_kamera,animasi_berjalan,koordinat_tetap,gambar" };
        try
        {
            Directory.CreateDirectory(LastReportPath);
            IsTracking = true; FloorDetected = true;
            if (Placement != null) Placement.ResetSimulationPlacementContext();
            for (int i = 0; i < Mascots.Length; i++)
            {
                if (stopRequested) break;
                SelectMascot(i);
                yield return new WaitForSeconds(0.25f);
                if (stopRequested) break;
                var m = Mascots[i];
                double latitude = m.latitude, longitude = m.longitude;
                bool placed = Placement != null && Placement.TryPlaceAtScreenCenter();
                yield return null;
                var animator = m.GetComponentInChildren<Animator>(true);
                bool hasAnim = animator != null && animator.isActiveAndEnabled &&
                               animator.runtimeAnimatorController != null && animator.layerCount > 0;
                float animationTime = hasAnim ? animator.GetCurrentAnimatorStateInfo(0).normalizedTime : 0;
                yield return new WaitForSeconds(1.2f);
                bool animated = hasAnim && animator.GetCurrentAnimatorStateInfo(0).normalizedTime != animationTime;
                string image = (i + 1).ToString("00") + ".png";
                CaptureCamera(Path.Combine(LastReportPath, image));
                lines.Add("\"" + m.name.Replace("\"", "\"\"") + "\"," + placed + "," + m.gameObject.activeInHierarchy + "," +
                    RenderersInCamera(m) + "," + animated + "," + (m.latitude == latitude && m.longitude == longitude) + "," + image);
            }
        }
        finally
        {
            IsReviewRunning = false;
            stopRequested = false;
            review = null;
            if (Directory.Exists(LastReportPath))
            {
                File.WriteAllLines(Path.Combine(LastReportPath, "hasil.csv"), lines);
                File.WriteAllText(Path.Combine(LastReportPath, "BACA.md"),
                    "# Hasil simulasi Editor\n\nCSV memeriksa penempatan, status objek, bidang pandang, animasi, dan koordinat. " +
                    "Tinjau PNG untuk penampilan model. Gambar berasal dari kamera 3D dan tidak mencakup Canvas Screen Space Overlay. " +
                    "Ini tidak membuktikan perilaku sensor ARCore pada perangkat nyata.\n");
            }
        }
    }

    private void OnDestroy()
    {
        if (Placement != null) Placement.SimulationSurface = null;
        if (groundMaterial != null) Destroy(groundMaterial);
        if (gridTexture != null) Destroy(gridTexture);
        if (Instance == this) Instance = null;
    }
}
#endif
