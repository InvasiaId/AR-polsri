using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Mengelola cache tile peta OSM di memori (LRU berbatas dengan penghancuran Texture2D)
/// serta cache PNG persisten di disk, lengkap dengan antrean unduh maksimal 2 koneksi serentak,
/// deduplikasi request, validasi header gambar, dan dukungan HTTPS ketat.
/// </summary>
public class OsmTileCacheService
{
    public const string DefaultUserAgent = "ARProfilePOLSRI/1.0 (+https://www.polsri.ac.id)";

    private struct QueuedTileRequest
    {
        public string key;
        public string url;
        public Action<Texture2D> onLoaded;
    }

    private readonly int maxRamTiles;
    private readonly int maxConcurrentDownloads;
    private readonly string diskRootDirectory;

    private readonly Dictionary<string, Texture2D> ramCache = new Dictionary<string, Texture2D>();
    private readonly Dictionary<string, LinkedListNode<string>> lruLookup = new Dictionary<string, LinkedListNode<string>>();
    private readonly LinkedList<string> lruOrder = new LinkedList<string>();

    private readonly HashSet<string> inFlightKeys = new HashSet<string>();
    private readonly Dictionary<string, List<Action<Texture2D>>> pendingCallbacks = new Dictionary<string, List<Action<Texture2D>>>();
    private readonly Queue<QueuedTileRequest> downloadQueue = new Queue<QueuedTileRequest>();

    private int activeDownloads;
    private float backoffUntilRealtime;
    private bool isDisposed;

    public OsmTileCacheService(int maxRamTiles = 48, int maxConcurrentDownloads = 2, string customDiskRoot = null)
    {
        this.maxRamTiles = Mathf.Max(8, maxRamTiles);
        this.maxConcurrentDownloads = Mathf.Clamp(maxConcurrentDownloads, 1, 4);
        this.diskRootDirectory = string.IsNullOrEmpty(customDiskRoot)
            ? Path.Combine(Application.persistentDataPath, "osm_tile_cache")
            : customDiskRoot;
    }

    public int RamTileCount => ramCache.Count;

    public bool IsKeyInFlight(string key) => !string.IsNullOrEmpty(key) && inFlightKeys.Contains(key);

    public bool TryAcquireDownloadSlot(string key)
    {
        if (isDisposed || string.IsNullOrEmpty(key)) return false;
        if (inFlightKeys.Contains(key) || activeDownloads >= maxConcurrentDownloads) return false;
        if (Time.realtimeSinceStartup < backoffUntilRealtime) return false;

        inFlightKeys.Add(key);
        activeDownloads++;
        return true;
    }

    public void ReleaseDownloadSlot(string key)
    {
        if (!string.IsNullOrEmpty(key) && inFlightKeys.Remove(key))
        {
            activeDownloads = Mathf.Max(0, activeDownloads - 1);
        }
    }

    public UnityWebRequest CreateTileWebRequest(string url)
    {
        UnityWebRequest uwr = UnityWebRequest.Get(url);
        uwr.timeout = 8;
        uwr.SetRequestHeader("User-Agent", DefaultUserAgent);
        return uwr;
    }

    public Texture2D CompleteDownloadFromRequest(string key, UnityWebRequest uwr)
    {
        if (isDisposed || uwr == null) return null;

        if (uwr.result == UnityWebRequest.Result.Success && uwr.downloadHandler != null)
        {
            byte[] rawData = uwr.downloadHandler.data;
            if (IsValidImageBytes(rawData))
            {
                Texture2D loadedTexture = CreateTileTexture(key, rawData);
                if (loadedTexture != null)
                {
                    StoreInRamCache(key, loadedTexture);
                    SaveToDisk(key, rawData);
                    return loadedTexture;
                }
            }
        }
        else if (uwr.responseCode == 429 || uwr.responseCode >= 500)
        {
            backoffUntilRealtime = Time.realtimeSinceStartup + 4f;
        }

        return null;
    }

    public bool TryGetCachedTile(string key, out Texture2D texture)
    {
        texture = null;
        if (isDisposed || string.IsNullOrEmpty(key))
        {
            return false;
        }

        if (ramCache.TryGetValue(key, out Texture2D cached) && cached != null)
        {
            TouchLruKey(key);
            texture = cached;
            return true;
        }

        return false;
    }

    public bool TryLoadFromDisk(string key, out Texture2D texture)
    {
        texture = null;
        if (isDisposed || string.IsNullOrEmpty(key))
        {
            return false;
        }

        if (ramCache.TryGetValue(key, out Texture2D existing) && existing != null)
        {
            TouchLruKey(key);
            texture = existing;
            return true;
        }

        string path = GetDiskPath(key);
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (!IsValidImageBytes(bytes))
            {
                SafeDeleteFile(path);
                return false;
            }

            Texture2D tex = CreateTileTexture(key, bytes);
            if (tex == null)
            {
                SafeDeleteFile(path);
                return false;
            }

            StoreInRamCache(key, tex);
            texture = tex;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void RequestTile(MonoBehaviour coroutineHost, string key, string url, Action<Texture2D> onLoaded)
    {
        if (isDisposed || coroutineHost == null || string.IsNullOrEmpty(key))
        {
            onLoaded?.Invoke(null);
            return;
        }

        if (TryGetCachedTile(key, out Texture2D memTex))
        {
            onLoaded?.Invoke(memTex);
            return;
        }

        if (TryLoadFromDisk(key, out Texture2D diskTex))
        {
            onLoaded?.Invoke(diskTex);
            return;
        }

        if (!IsSafeHttpsUrl(url))
        {
            onLoaded?.Invoke(null);
            return;
        }

        if (pendingCallbacks.TryGetValue(key, out List<Action<Texture2D>> listeners))
        {
            if (onLoaded != null)
            {
                listeners.Add(onLoaded);
            }
            return;
        }

        List<Action<Texture2D>> newListeners = new List<Action<Texture2D>>(2);
        if (onLoaded != null)
        {
            newListeners.Add(onLoaded);
        }
        pendingCallbacks[key] = newListeners;

        if (inFlightKeys.Contains(key))
        {
            return;
        }

        inFlightKeys.Add(key);
        downloadQueue.Enqueue(new QueuedTileRequest
        {
            key = key,
            url = url,
            onLoaded = null
        });

        PumpDownloadQueue(coroutineHost);
    }

    public void ClearQueue()
    {
        downloadQueue.Clear();
    }

    public void Dispose()
    {
        isDisposed = true;
        downloadQueue.Clear();
        inFlightKeys.Clear();
        pendingCallbacks.Clear();

        foreach (KeyValuePair<string, Texture2D> pair in ramCache)
        {
            if (pair.Value != null)
            {
                UnityEngine.Object.Destroy(pair.Value);
            }
        }

        ramCache.Clear();
        lruLookup.Clear();
        lruOrder.Clear();
    }

    public static bool IsSafeHttpsUrl(string url)
    {
        return !string.IsNullOrEmpty(url) &&
               url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsValidImageBytes(byte[] bytes)
    {
        if (bytes == null || bytes.Length < 12)
        {
            return false;
        }

        // Magic bytes PNG: 89 50 4E 47 0D 0A 1A 0A
        bool isPng = bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
        // Magic bytes JPEG: FF D8 FF
        bool isJpeg = bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
        // Magic bytes WebP: RIFF....WEBP
        bool isWebP = bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F' &&
                      bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P';

        return isPng || isJpeg || isWebP;
    }

    private void PumpDownloadQueue(MonoBehaviour host)
    {
        if (isDisposed || host == null || !host.isActiveAndEnabled)
        {
            return;
        }

        while (activeDownloads < maxConcurrentDownloads && downloadQueue.Count > 0)
        {
            QueuedTileRequest req = downloadQueue.Dequeue();
            activeDownloads++;
            host.StartCoroutine(DownloadTileCoroutine(host, req));
        }
    }

    private IEnumerator DownloadTileCoroutine(MonoBehaviour host, QueuedTileRequest request)
    {
        Texture2D loadedTexture = null;

        try
        {
            if (Time.realtimeSinceStartup < backoffUntilRealtime)
            {
                yield return new WaitForSecondsRealtime(Mathf.Min(3f, backoffUntilRealtime - Time.realtimeSinceStartup));
            }

            if (isDisposed)
            {
                yield break;
            }

            using (UnityWebRequest uwr = UnityWebRequest.Get(request.url))
            {
                uwr.timeout = 8;
                uwr.SetRequestHeader("User-Agent", DefaultUserAgent);

                yield return uwr.SendWebRequest();

                if (uwr.result == UnityWebRequest.Result.Success && uwr.downloadHandler != null)
                {
                    byte[] rawData = uwr.downloadHandler.data;
                    if (IsValidImageBytes(rawData))
                    {
                        loadedTexture = CreateTileTexture(request.key, rawData);
                        if (loadedTexture != null)
                        {
                            StoreInRamCache(request.key, loadedTexture);
                            SaveToDisk(request.key, rawData);
                        }
                    }
                }
                else if (uwr.responseCode == 429 || uwr.responseCode >= 500)
                {
                    backoffUntilRealtime = Time.realtimeSinceStartup + 4f;
                }
            }
        }
        finally
        {
            activeDownloads = Mathf.Max(0, activeDownloads - 1);
            inFlightKeys.Remove(request.key);

            if (pendingCallbacks.TryGetValue(request.key, out List<Action<Texture2D>> callbacks))
            {
                pendingCallbacks.Remove(request.key);
                if (!isDisposed)
                {
                    for (int i = 0; i < callbacks.Count; i++)
                    {
                        callbacks[i]?.Invoke(loadedTexture);
                    }
                }
            }

            if (!isDisposed && host != null && host.isActiveAndEnabled)
            {
                PumpDownloadQueue(host);
            }
        }
    }

    private void StoreInRamCache(string key, Texture2D tex)
    {
        if (tex == null || string.IsNullOrEmpty(key))
        {
            return;
        }

        if (ramCache.TryGetValue(key, out Texture2D oldTex) && oldTex != null && oldTex != tex)
        {
            UnityEngine.Object.Destroy(oldTex);
        }

        ramCache[key] = tex;
        TouchLruKey(key);

        while (ramCache.Count > maxRamTiles && lruOrder.Last != null)
        {
            string oldestKey = lruOrder.Last.Value;
            lruOrder.RemoveLast();
            lruLookup.Remove(oldestKey);

            if (ramCache.TryGetValue(oldestKey, out Texture2D evicted))
            {
                ramCache.Remove(oldestKey);
                if (evicted != null)
                {
                    UnityEngine.Object.Destroy(evicted);
                }
            }
        }
    }

    private void TouchLruKey(string key)
    {
        if (lruLookup.TryGetValue(key, out LinkedListNode<string> node))
        {
            lruOrder.Remove(node);
            lruOrder.AddFirst(node);
            return;
        }

        LinkedListNode<string> newNode = new LinkedListNode<string>(key);
        lruOrder.AddFirst(newNode);
        lruLookup[key] = newNode;
    }

    private void SaveToDisk(string key, byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0 || string.IsNullOrEmpty(diskRootDirectory))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(diskRootDirectory);
            string path = GetDiskPath(key);
            File.WriteAllBytes(path, bytes);
        }
        catch
        {
        }
    }

    private string GetDiskPath(string key)
    {
        string safeName = key.Replace('/', '_').Replace('\\', '_').Replace(':', '_');
        return Path.Combine(diskRootDirectory, safeName + ".tile");
    }

    private static void SafeDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }

    private static Texture2D CreateTileTexture(string key, byte[] rawBytes)
    {
        Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false)
        {
            name = "OSM_" + key,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };

        if (!tex.LoadImage(rawBytes, true))
        {
            UnityEngine.Object.Destroy(tex);
            return null;
        }

        return tex;
    }
}
