using System;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

/// <summary>
/// Mengorkestrasi permintaan izin runtime Android secara berurutan/terkelompok
/// agar dialog Camera dan Fine/Coarse Location tidak saling bertabrakan saat cold start.
/// </summary>
public class AndroidPermissionCoordinator : MonoBehaviour
{
    public static AndroidPermissionCoordinator Instance { get; private set; }

    public event Action<bool, bool> OnPermissionsResolved;

    public bool IsRequestInProgress { get; private set; }
    public bool HasAttemptedStartupRequest { get; private set; }
    public bool AnyPermissionPermanentlyDenied { get; private set; }

    private Action<bool, bool> pendingCallbacks;

    public static AndroidPermissionCoordinator GetOrCreate()
    {
        if (Instance != null) return Instance;
        var existing = FindObjectOfType<AndroidPermissionCoordinator>();
        if (existing != null)
        {
            Instance = existing;
            return existing;
        }
        var go = new GameObject("[AndroidPermissionCoordinator]");
        return go.AddComponent<AndroidPermissionCoordinator>();
    }

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else if (Instance != this) Destroy(gameObject);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        pendingCallbacks = null;
    }

    public bool HasCameraPermission()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        return Permission.HasUserAuthorizedPermission(Permission.Camera);
#else
        return true;
#endif
    }

    public bool HasPreciseLocationPermission()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        return Permission.HasUserAuthorizedPermission(Permission.FineLocation);
#else
        return true;
#endif
    }

    public bool HasAnyLocationPermission()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        return Permission.HasUserAuthorizedPermission(Permission.FineLocation)
            || Permission.HasUserAuthorizedPermission(Permission.CoarseLocation);
#else
        return true;
#endif
    }

    public void EnsureStartupPermissions(Action<bool, bool> callback = null)
    {
        bool cam = HasCameraPermission();
        bool loc = HasAnyLocationPermission();
        if (cam && loc)
        {
            HasAttemptedStartupRequest = true;
            callback?.Invoke(true, true);
            return;
        }

        if (callback != null) pendingCallbacks += callback;
        if (IsRequestInProgress) return;

#if UNITY_ANDROID && !UNITY_EDITOR
        var missing = new System.Collections.Generic.List<string>(3);
        if (!cam) missing.Add(Permission.Camera);
        if (!HasPreciseLocationPermission())
        {
            missing.Add(Permission.FineLocation);
            missing.Add(Permission.CoarseLocation);
        }
        else if (!loc)
        {
            missing.Add(Permission.CoarseLocation);
        }

        if (missing.Count == 0)
        {
            CompleteRequest();
            return;
        }

        IsRequestInProgress = true;
        HasAttemptedStartupRequest = true;
        var callbacks = new PermissionCallbacks();
        int remaining = missing.Count;

        void StepCompleted(bool permanentlyDenied)
        {
            if (permanentlyDenied) AnyPermissionPermanentlyDenied = true;
            remaining--;
            if (remaining <= 0)
            {
                CompleteRequest();
            }
        }

        callbacks.PermissionGranted += _ => StepCompleted(false);
        callbacks.PermissionDenied += _ => StepCompleted(false);
        callbacks.PermissionDeniedAndDontAskAgain += _ => StepCompleted(true);

        Permission.RequestUserPermissions(missing.ToArray(), callbacks);
#else
        HasAttemptedStartupRequest = true;
        CompleteRequest();
#endif
    }

    private void CompleteRequest()
    {
        IsRequestInProgress = false;
        bool cam = HasCameraPermission();
        bool loc = HasAnyLocationPermission();
        var cb = pendingCallbacks;
        pendingCallbacks = null;
        cb?.Invoke(cam, loc);
        OnPermissionsResolved?.Invoke(cam, loc);
    }

    public void OpenAppSettings()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            {
                if (activity == null) return;
                string packageName = activity.Call<string>("getPackageName");
                using (var uriClass = new AndroidJavaClass("android.net.Uri"))
                using (var uri = uriClass.CallStatic<AndroidJavaObject>("fromParts", "package", packageName, null))
                using (var intent = new AndroidJavaObject("android.content.Intent",
                    "android.settings.APPLICATION_DETAILS_SETTINGS", uri))
                {
                    activity.Call("startActivity", intent);
                }
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[PermissionCoordinator] Gagal membuka App Settings: " + e.Message);
        }
#endif
    }
}
