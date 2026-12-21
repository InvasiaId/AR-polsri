using System;
using UnityEngine;
using UnityEngine.Scripting;

public class AndroidBridge : MonoBehaviour
{
    public static AndroidBridge Instance { get; private set; }

    private void Awake()
    {
        if (Instance == null)
            Instance = this;
        else if (Instance != this)
            Destroy(gameObject);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        // Tombol Back pada Android OS atau tombol Escape pada keyboard PC (satu-satunya pemilik di proyek).
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            HandleBackAction();
        }
    }

    public void HandleBackAction()
    {
        if (OSMMinimapManager.Instance != null && OSMMinimapManager.Instance.IsExpanded)
        {
            OSMMinimapManager.Instance.MinimizeMap();
            return;
        }
        if (NavigationPickerUI.Instance != null && NavigationPickerUI.Instance.IsModalOpen)
        {
            NavigationPickerUI.Instance.CloseDestinationModal();
            return;
        }
        if (InfoPanelUI.Instance != null && InfoPanelUI.Instance.IsVisible)
        {
            InfoPanelUI.Instance.HideInfo();
            return;
        }

        TopBarUIManager topBar = FindObjectOfType<TopBarUIManager>();
        if (topBar != null) topBar.OnBackButtonClicked();
        else RequestCloseAR();
    }

    // Dipanggil dari Host Kotlin Android dengan mengirim ID (contoh: "TEKNIK_SIPIL" atau "TEKNIK_SIPIL_LAB")
    [Preserve]
    public void SetTargetMascotFromAndroid(string mascotId)
    {
        string normalized = mascotId != null ? mascotId.Trim() : "";
        Debug.Log($"Received mascot ID from Android: {normalized}");
        ARManager arManager = ARManager.Instance != null ? ARManager.Instance : FindObjectOfType<ARManager>();
        if (arManager != null)
        {
            arManager.SetTargetMascot(normalized);
        }
        else
        {
            Debug.LogWarning("ARManager not found in the scene.");
        }
    }

    // Mengirim ke Host Android pada UI thread Kotlin
    public void NotifyMascotTouched(string mascotId)
    {
        string normalized = mascotId != null ? mascotId.Trim() : "";
        Debug.Log($"Notifying Android. Mascot Touched: {normalized}");
        InvokeHostBridgeMethod("onMaskotClicked", normalized);
    }

    // Fitur tutup AR: mengembalikan true jika Host Kotlin menerima sinyal penutupan
    public bool RequestCloseAR()
    {
        Debug.Log("Requesting Android to close AR Activity/Fragment...");
        return InvokeHostBridgeMethod("onUnityRequestedClose", null);
    }

    private static bool InvokeHostBridgeMethod(string methodName, string stringArg)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (AndroidJavaClass unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (AndroidJavaObject activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            {
                if (activity == null) return false;
                // Verifikasi kelas host ada sebelum menjadwalkan ke UI thread
                using (AndroidJavaClass unityBridge = new AndroidJavaClass("com.timd.arpolsri.unity.UnityBridge"))
                using (AndroidJavaObject bridgeCheck = unityBridge.GetStatic<AndroidJavaObject>("INSTANCE"))
                {
                    if (bridgeCheck == null) return false;
                }

                activity.Call("runOnUiThread", new AndroidJavaRunnable(() =>
                {
                    try
                    {
                        using (AndroidJavaClass bridgeCls = new AndroidJavaClass("com.timd.arpolsri.unity.UnityBridge"))
                        using (AndroidJavaObject bridgeInstance = bridgeCls.GetStatic<AndroidJavaObject>("INSTANCE"))
                        {
                            if (bridgeInstance == null) return;
                            if (stringArg != null) bridgeInstance.Call(methodName, stringArg);
                            else bridgeInstance.Call(methodName);
                        }
                    }
                    catch (Exception inner)
                    {
                        Debug.LogError($"Failed on Android UI thread ({methodName}): {inner.Message}");
                    }
                }));
                return true;
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning($"Android UnityBridge unavailable ({methodName}): {e.Message}");
            return false;
        }
#else
        return false;
#endif
    }
}
