using UnityEngine;
using UnityEngine.XR.ARFoundation;

/// <summary>
/// Mengelola pencahayaan lingkungan AR (Light Estimation), fokus otomatis kamera AR,
/// blob shadow dasar maskot, serta pelepasan aset tidak terpakai saat memori perangkat rendah.
/// </summary>
public class AREnvironmentController : MonoBehaviour
{
    [Header("Konfigurasi Light Estimation")]
    [SerializeField] private float minAmbientBrightness = 0.4f;
    [SerializeField] private float maxAmbientBrightness = 1.6f;
    [SerializeField] private float minDirectionalIntensity = 0.55f;
    [SerializeField] private float maxDirectionalIntensity = 1.75f;
    [SerializeField] private float smoothingSpeed = 6f;

    private ARCameraManager arCameraManager;
    private Light mainDirectionalLight;
    private MascotGroundPlacement cachedPlacement;
    private DataMascot lastTrackedMascot;

    private float targetAmbientBrightness = 0.9f;
    private Color targetAmbientColor = Color.white;
    private float targetMainLightIntensity = 1.0f;
    private Color targetMainLightColor = Color.white;
    private Quaternion targetMainLightRotation;
    private bool hasMainLightDirection;
    private bool isSubscribed;

    private void Awake()
    {
        cachedPlacement = GetComponent<MascotGroundPlacement>();
        ResolveSceneReferences();
    }

    private void OnEnable()
    {
        SubscribeCameraEvents();
        Application.lowMemory += HandleLowMemory;
    }

    private void Start()
    {
        ResolveSceneReferences();
        ConfigureCameraManager();
        SubscribeCameraEvents();
    }

    private void OnDisable()
    {
        UnsubscribeCameraEvents();
        Application.lowMemory -= HandleLowMemory;
    }

    private void OnDestroy()
    {
        UnsubscribeCameraEvents();
        Application.lowMemory -= HandleLowMemory;
    }

    private void ResolveSceneReferences()
    {
        if (arCameraManager == null)
        {
            arCameraManager = FindObjectOfType<ARCameraManager>(true);
        }

        if (mainDirectionalLight == null)
        {
            Light[] lights = FindObjectsOfType<Light>(true);
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i] != null && lights[i].type == LightType.Directional)
                {
                    mainDirectionalLight = lights[i];
                    targetMainLightIntensity = mainDirectionalLight.intensity;
                    targetMainLightColor = mainDirectionalLight.color;
                    targetMainLightRotation = mainDirectionalLight.transform.rotation;
                    break;
                }
            }
        }
    }

    private void ConfigureCameraManager()
    {
        if (arCameraManager == null)
        {
            return;
        }

        arCameraManager.autoFocusRequested = true;
        arCameraManager.requestedLightEstimation =
            LightEstimation.AmbientIntensity |
            LightEstimation.AmbientColor |
            LightEstimation.MainLightDirection |
            LightEstimation.MainLightIntensity;
    }

    private void SubscribeCameraEvents()
    {
        if (isSubscribed || arCameraManager == null)
        {
            return;
        }

        arCameraManager.frameReceived += HandleCameraFrameReceived;
        isSubscribed = true;
    }

    private void UnsubscribeCameraEvents()
    {
        if (!isSubscribed || arCameraManager == null)
        {
            isSubscribed = false;
            return;
        }

        arCameraManager.frameReceived -= HandleCameraFrameReceived;
        isSubscribed = false;
    }

    private void HandleCameraFrameReceived(ARCameraFrameEventArgs args)
    {
        ARLightEstimationData lightData = args.lightEstimation;

        if (lightData.averageBrightness.HasValue)
        {
            targetAmbientBrightness = Mathf.Clamp(
                lightData.averageBrightness.Value,
                minAmbientBrightness,
                maxAmbientBrightness);
        }

        if (lightData.colorCorrection.HasValue)
        {
            Color c = lightData.colorCorrection.Value;
            targetAmbientColor = new Color(
                Mathf.Clamp(c.r, 0.55f, 1.35f),
                Mathf.Clamp(c.g, 0.55f, 1.35f),
                Mathf.Clamp(c.b, 0.55f, 1.35f),
                1f);
        }

        if (lightData.averageMainLightBrightness.HasValue)
        {
            targetMainLightIntensity = Mathf.Clamp(
                lightData.averageMainLightBrightness.Value * 1.15f,
                minDirectionalIntensity,
                maxDirectionalIntensity);
        }

        if (lightData.mainLightColor.HasValue)
        {
            Color lc = lightData.mainLightColor.Value;
            targetMainLightColor = new Color(
                Mathf.Clamp(lc.r, 0.6f, 1.25f),
                Mathf.Clamp(lc.g, 0.6f, 1.25f),
                Mathf.Clamp(lc.b, 0.6f, 1.25f),
                1f);
        }

        if (lightData.mainLightDirection.HasValue && lightData.mainLightDirection.Value.sqrMagnitude > 0.001f)
        {
            targetMainLightRotation = Quaternion.LookRotation(lightData.mainLightDirection.Value.normalized);
            hasMainLightDirection = true;
        }
    }

    private void LateUpdate()
    {
        ApplyLightSmoothing();
        UpdateActiveMascotBlobShadow();
    }

    private void ApplyLightSmoothing()
    {
        float t = 1f - Mathf.Exp(-smoothingSpeed * Time.deltaTime);

        RenderSettings.ambientIntensity = Mathf.Lerp(RenderSettings.ambientIntensity, targetAmbientBrightness, t);
        RenderSettings.ambientLight = Color.Lerp(
            RenderSettings.ambientLight,
            targetAmbientColor * targetAmbientBrightness * 0.65f,
            t);

        if (mainDirectionalLight != null)
        {
            mainDirectionalLight.intensity = Mathf.Lerp(mainDirectionalLight.intensity, targetMainLightIntensity, t);
            mainDirectionalLight.color = Color.Lerp(mainDirectionalLight.color, targetMainLightColor, t);
            if (hasMainLightDirection)
            {
                mainDirectionalLight.transform.rotation = Quaternion.Slerp(
                    mainDirectionalLight.transform.rotation,
                    targetMainLightRotation,
                    t);
            }
        }
    }

    private void UpdateActiveMascotBlobShadow()
    {
        if (ARManager.Instance == null)
        {
            return;
        }

        DataMascot activeMascot = ARManager.Instance.ActiveMascot;
        if (activeMascot == null || !activeMascot.gameObject.activeInHierarchy)
        {
            lastTrackedMascot = null;
            return;
        }

        if (cachedPlacement == null)
        {
            cachedPlacement = GetComponent<MascotGroundPlacement>();
        }

        float groundY = activeMascot.transform.position.y;
        if (cachedPlacement != null && cachedPlacement.IsMascotPlaced)
        {
            groundY = cachedPlacement.PlacedFloorWorldPoint.y;
        }

        if (activeMascot != lastTrackedMascot)
        {
            MascotBlobShadow.AttachOrUpdate(activeMascot, groundY);
            lastTrackedMascot = activeMascot;
        }
        else
        {
            MascotBlobShadow shadow = activeMascot.GetComponent<MascotBlobShadow>();
            if (shadow != null)
            {
                shadow.UpdateGroundHeight(groundY);
            }
        }
    }

    private void HandleLowMemory()
    {
        Debug.LogWarning("[AREnvironmentController] Peringatan memori rendah diterima. Membersihkan aset tidak terpakai.");
        Resources.UnloadUnusedAssets();
    }
}
