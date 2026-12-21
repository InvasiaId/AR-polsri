using UnityEngine;
using UnityEngine.UI;
using System.Collections;
using UnityEngine.Networking;
using UnityEngine.XR.ARFoundation;

public class TopBarUIManager : MonoBehaviour
{
    [Header("Tombol & Navigasi")]
    public Button buttonBackToAndroid;

    [Header("Indikator GPS")]
    public GameObject gpsOnIcon;
    public GameObject gpsOffIcon;
    [Tooltip("Opsional: Assign UI Text di sini agar tulisan status GPS tidak ikut hilang saat status OFF")]
    public Text gpsStatusText;

    [Header("Indikator Kamera")]
    public GameObject cameraOnIcon;
    public GameObject cameraOffIcon;
    [Tooltip("Opsional: Assign UI Text di sini agar tulisan status Kamera tidak ikut hilang saat status OFF")]
    public Text cameraStatusText;

    [Header("Indikator Internet")]
    public GameObject InternetOnIcon;
    public GameObject InternetOffIcon;
    [Tooltip("Opsional: Assign UI Text di sini agar tulisan status Internet tidak ikut hilang saat status OFF")]
    public Text internetStatusText;

    [Header("Pengaturan Warna & Teks Status")]
    [Tooltip("Pertahankan warna teks tetap putih (tidak ikut berubah hijau) saat RUN")]
    public Color textNormalColor = Color.white;
    public Color textOffColor = new Color(1f, 0.55f, 0.55f, 1f);
    [Tooltip("Pertahankan tulisan teks asli (GPS, CAMERA, INTERNET) tanpa embel-embel 'ON' / 'OFF'")]
    public bool keepLabelOnly = true;

    [Header("Interval Pembaruan Status (Detik)")]
    [Tooltip("Seberapa sering UI memeriksa perubahan permission dan hardware")]
    public float statusCheckInterval = 0.25f;
    [Min(5f)] public float internetPingIntervalSeconds = 20f;

    private float timer = 0f;
    private bool isInternetVerified = false;
    private bool isCheckingInternet = false;
    private NetworkReachability lastReachability = NetworkReachability.NotReachable;
    private Coroutine periodicPingCoroutine;
    private Coroutine verifyInternetCoroutine;

    private bool? lastGpsVisual;
    private bool? lastCamVisual;
    private bool? lastNetVisual;

    private void Awake()
    {
        EnsureStatusTexts();
    }

    private void EnsureStatusTexts()
    {
        if (gpsStatusText == null) gpsStatusText = GameObject.Find("GPSInfo")?.GetComponent<Text>();
        if (cameraStatusText == null) cameraStatusText = GameObject.Find("CamInfo")?.GetComponent<Text>();
        if (internetStatusText == null) internetStatusText = GameObject.Find("InternetInfo")?.GetComponent<Text>();

        SetupStatusText(gpsStatusText, "GPS");
        SetupStatusText(cameraStatusText, "CAMERA");
        SetupStatusText(internetStatusText, "INTERNET");
    }

    private void SetupStatusText(Text txt, string defaultLabel)
    {
        if (txt == null) return;
        txt.horizontalOverflow = HorizontalWrapMode.Overflow;
        txt.verticalOverflow = VerticalWrapMode.Overflow;
        txt.color = textNormalColor;
        if (string.IsNullOrEmpty(txt.text)) txt.text = defaultLabel;
    }

    private void Start()
    {
        if (buttonBackToAndroid != null)
        {
            buttonBackToAndroid.onClick.AddListener(OnBackButtonClicked);
        }

        AndroidPermissionCoordinator.GetOrCreate().EnsureStartupPermissions((_, __) => UpdateAllStatuses());

        lastReachability = Application.internetReachability;
        isInternetVerified = (lastReachability != NetworkReachability.NotReachable);

        if (periodicPingCoroutine == null)
        {
            periodicPingCoroutine = StartCoroutine(CheckInternetPeriodicRoutine());
        }

        UpdateAllStatuses();
    }

    private void OnDisable()
    {
        if (periodicPingCoroutine != null)
        {
            StopCoroutine(periodicPingCoroutine);
            periodicPingCoroutine = null;
        }
        if (verifyInternetCoroutine != null)
        {
            StopCoroutine(verifyInternetCoroutine);
            verifyInternetCoroutine = null;
            isCheckingInternet = false;
        }
    }

    private void OnDestroy()
    {
        if (buttonBackToAndroid != null)
        {
            buttonBackToAndroid.onClick.RemoveListener(OnBackButtonClicked);
        }
    }

    private void Update()
    {
        timer += Time.unscaledDeltaTime;
        if (timer >= statusCheckInterval)
        {
            timer = 0f;
            UpdateAllStatuses();
        }
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (hasFocus)
        {
            EnsureStatusTexts();
            lastGpsVisual = null;
            lastCamVisual = null;
            lastNetVisual = null;
            UpdateAllStatuses();

            if (Application.internetReachability != NetworkReachability.NotReachable)
            {
                TriggerInternetVerification();
            }
        }
    }

    public void UpdateAllStatuses()
    {
        CheckAndSetGPSStatus();
        CheckAndSetCameraStatus();
        CheckAndSetInternetStatus();
    }

    public static bool EvaluateCameraActive(ARSessionState arState, bool hasCamPermission)
    {
        if (!hasCamPermission) return false;
        return arState == ARSessionState.SessionInitializing || arState == ARSessionState.SessionTracking;
    }

    public static bool EvaluateGenerate204Result(UnityWebRequest.Result result, long responseCode)
    {
        // Reject HTTP 200 on generate_204: captive portals intercept requests with 200 login redirects.
        return result == UnityWebRequest.Result.Success && responseCode == 204;
    }

    #region GPS Status

    private void CheckAndSetGPSStatus()
    {
        bool isGPSOn;
        if (GPSManager.Instance != null && GPSManager.Instance.useMockLocation)
        {
            isGPSOn = GPSManager.Instance.isGPSReady;
        }
        else
        {
            bool hasPermission = AndroidPermissionCoordinator.GetOrCreate().HasAnyLocationPermission();
            bool isHardwareEnabled = Input.location.isEnabledByUser;
            bool isServiceReady = GPSManager.Instance != null
                ? GPSManager.Instance.isGPSReady
                : Input.location.status == LocationServiceStatus.Running;

            isGPSOn = hasPermission && isHardwareEnabled && isServiceReady;
        }

        SetGPSStatus(isGPSOn);
    }

    private void SetGPSStatus(bool isReady)
    {
        if (lastGpsVisual == isReady) return;
        lastGpsVisual = isReady;

        ApplyStatusVisuals(gpsOnIcon, gpsOffIcon, gpsStatusText, "GPS", "GPS ON", "GPS OFF", isReady);
    }

    #endregion

    #region Camera Status

    private void CheckAndSetCameraStatus()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        bool hasCamPermission = AndroidPermissionCoordinator.GetOrCreate().HasCameraPermission();
        bool isCameraOn = EvaluateCameraActive(ARSession.state, hasCamPermission);
#else
        bool isCameraOn = true;
#endif
        SetCameraStatus(isCameraOn);
    }

    private void SetCameraStatus(bool isOn)
    {
        if (lastCamVisual == isOn) return;
        lastCamVisual = isOn;

        ApplyStatusVisuals(cameraOnIcon, cameraOffIcon, cameraStatusText, "CAMERA", "CAM ON", "CAM OFF", isOn);
    }

    #endregion

    #region Internet Status

    private void CheckAndSetInternetStatus()
    {
        NetworkReachability currentReachability = Application.internetReachability;

        if (currentReachability == NetworkReachability.NotReachable)
        {
            isInternetVerified = false;
            SetInternetStatus(false);
            lastReachability = currentReachability;
            return;
        }

        if (lastReachability == NetworkReachability.NotReachable && currentReachability != NetworkReachability.NotReachable)
        {
            TriggerInternetVerification();
        }
        lastReachability = currentReachability;

        SetInternetStatus(isInternetVerified);
    }

    private void SetInternetStatus(bool isOn)
    {
        if (lastNetVisual == isOn) return;
        lastNetVisual = isOn;

        ApplyStatusVisuals(InternetOnIcon, InternetOffIcon, internetStatusText, "INTERNET", "NET ON", "NET OFF", isOn);
    }

    private void ApplyStatusVisuals(GameObject onIcon, GameObject offIcon, Text statusText,
        string labelOnly, string onLabel, string offLabel, bool isOn)
    {
        if (offIcon != null)
        {
            if (onIcon != null) onIcon.SetActive(isOn);
            offIcon.SetActive(!isOn);
        }
        else if (onIcon != null)
        {
            // Keep single indicator icon visible and tint it when no dedicated offIcon exists.
            onIcon.SetActive(true);
            Image img = onIcon.GetComponent<Image>();
            if (img != null) img.color = isOn ? new Color(0.25f, 0.9f, 0.4f, 1f) : new Color(0.95f, 0.35f, 0.35f, 1f);
        }

        if (statusText != null)
        {
            if (keepLabelOnly)
            {
                statusText.text = labelOnly;
                statusText.color = isOn ? textNormalColor : textOffColor;
            }
            else
            {
                statusText.text = isOn ? onLabel : offLabel;
                statusText.color = isOn ? new Color(0.25f, 1f, 0.4f) : new Color(1f, 0.4f, 0.4f);
            }
        }
    }

    private void TriggerInternetVerification()
    {
        if (isCheckingInternet || !gameObject.activeInHierarchy) return;
        verifyInternetCoroutine = StartCoroutine(VerifyInternetAccess());
    }

    private IEnumerator CheckInternetPeriodicRoutine()
    {
        while (true)
        {
            if (Application.internetReachability != NetworkReachability.NotReachable)
            {
                if (!isCheckingInternet)
                {
                    yield return StartCoroutine(VerifyInternetAccess());
                }
            }
            else
            {
                isInternetVerified = false;
                SetInternetStatus(false);
            }

            yield return new WaitForSecondsRealtime(Mathf.Max(5f, internetPingIntervalSeconds));
        }
    }

    private IEnumerator VerifyInternetAccess()
    {
        isCheckingInternet = true;
        try
        {
            using (UnityWebRequest request = new UnityWebRequest("https://connectivitycheck.gstatic.com/generate_204"))
            {
                request.method = UnityWebRequest.kHttpVerbHEAD;
                request.timeout = 3;
                yield return request.SendWebRequest();

                isInternetVerified = EvaluateGenerate204Result(request.result, request.responseCode);
            }

            SetInternetStatus(isInternetVerified && (Application.internetReachability != NetworkReachability.NotReachable));
        }
        finally
        {
            isCheckingInternet = false;
            verifyInternetCoroutine = null;
        }
    }

    #endregion

    public void OnBackButtonClicked()
    {
        Debug.Log("[TopBarUIManager] Kembali ke aplikasi Android Host...");

#if UNITY_ANDROID && !UNITY_EDITOR
        bool handledByHost = AndroidBridge.Instance != null && AndroidBridge.Instance.RequestCloseAR();
        if (handledByHost)
        {
            return;
        }

        try
        {
            using (AndroidJavaClass unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (AndroidJavaObject currentActivity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            {
                if (currentActivity != null)
                {
                    currentActivity.Call("runOnUiThread", new AndroidJavaRunnable(() =>
                    {
                        currentActivity.Call("finish");
                    }));
                }
            }
        }
        catch (System.Exception e)
        {
            Debug.LogError("Gagal menutup Activity Android: " + e.Message);
            Application.Quit();
        }
#else
        Debug.Log("[TopBarUIManager] Back To Android ditekan (Unity Editor Mode).");
#endif
    }
}
