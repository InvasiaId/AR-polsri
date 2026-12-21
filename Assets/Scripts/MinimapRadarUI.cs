using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Sistem Minimap UI Dynamic Panning (Zoomed-In Follow User).
/// Map Container bergerak di bawah Viewport Mask, sedangkan User Pin terkunci di tengah (0,0).
/// </summary>
public class MinimapRadarUI : MonoBehaviour
{
    [Header("Referensi Sistem")]
    [Tooltip("Tarik Campus Map Manager ke sini untuk membaca 4 titik kordinat pinggir kampus")]
    public CampusMapManager campusMap;

    [Header("Referensi UI")]
    [Tooltip("Gambar minimap berupa screenshot map besar (UI Image/RawImage)")]
    public RectTransform mapContainer; // Gambar map besar yang akan digeser (Pan)
    
    [Tooltip("Titik/Icon posisi pengguna yang TERKUNCI DI TENGAH MINIMAP")]
    public RectTransform userPin;      

    [Header("Notifikasi Luar Kampus")]
    [Tooltip("Apakah map akan otomatis menghilang jika tidak berada di area kampus? (Nonaktifkan jika map sering hilang)")]
    public bool hideMapWhenOutside = false;
    [Tooltip("UI GameObject Minimap / Viewport yang akan di-hide saat di luar kampus (Jika kosong, otomatis memakai script ini)")]
    public GameObject minimapViewportObject;
    [Tooltip("UI GameObject Notifikasi 'Anda Berada Di Luar Area Kampus' di Canvas (Opsional)")]
    public GameObject outsideCampusWarningUI;

    [Header("Debug & Status Bounds")]
    public bool isUserInsideCampus = false;

    [Header("Titik Gedung (Otomatis)")]
    [Tooltip("Prefab UI (Image Gambar Titik Merah kecil) untuk Gedung")]
    public GameObject buildingPinPrefab; 

    [Header("Pengaturan Ukuran Titik UI (Pixel)")]
    [Tooltip("Ukuran titik biru user di tengah minimap")]
    public Vector2 userPinSize = new Vector2(12f, 12f);
    [Tooltip("Ukuran titik gedung di minimap")]
    public Vector2 buildingPinSize = new Vector2(10f, 10f);

    private List<RectTransform> spawnedBuildingPins = new List<RectTransform>(); // Menyimpan titik gedung untuk rotasi

    private void Start()
    {
        if (minimapViewportObject == this.gameObject)
        {
            // BUG FIX: Mencegah script memutar tombol "Mati" pada dirinya sendiri!
            minimapViewportObject = null;
        }

        // 1. Kunci setelan userPin agar berada tepat di tengah Viewport radar (0,0)
        if (userPin != null)
        {
            // BUG FIX: Titik Biru ikut tersembunyi/hilang saat Map digeser karena ia dijadikan 'Child' dari MapContainer Anda.
            // Kita keluarkan otomatis secara kodingan agar ia sejajar dengan MapContainer (berada di luar struktur parent Map)
            if (mapContainer != null && userPin.parent == mapContainer)
            {
                userPin.SetParent(mapContainer.parent, true); // Pindahkan jadi sejajar
            }

            userPin.anchorMin = new Vector2(0.5f, 0.5f);
            userPin.anchorMax = new Vector2(0.5f, 0.5f);
            userPin.pivot = new Vector2(0.5f, 0.5f);
            userPin.anchoredPosition = Vector2.zero; // Kunci di Tengah!
            userPin.sizeDelta = userPinSize;
            
            // BUG FIX: Pastikan skala tidak mengkerut menjadi 0.1 atau 0.01 secara tidak sengaja
            userPin.localScale = Vector3.one; 
            
            userPin.SetAsLastSibling(); // Pastikan merender paling atas (tidak tertimpa peta)
        }

        // 2. Kunci pivot mapContainer di tengah
        if (mapContainer != null)
        {
            mapContainer.anchorMin = new Vector2(0.5f, 0.5f);
            mapContainer.anchorMax = new Vector2(0.5f, 0.5f);
            mapContainer.pivot = new Vector2(0.5f, 0.5f);
        }

        // 3. Otomatis menaruh titik-titik gedung di atas gambar mapContainer
        DataMascot[] allMascots = FindObjectsOfType<DataMascot>(true);
        foreach (var mascot in allMascots)
        {
            if (buildingPinPrefab != null && mapContainer != null && campusMap != null)
            {
                // Duplikat titik merah sebagai ANAK (child) dari mapContainer
                GameObject pinObj = Instantiate(buildingPinPrefab, mapContainer);
                RectTransform pinRect = pinObj.GetComponent<RectTransform>();
                if (pinRect != null)
                {
                    pinRect.anchorMin = new Vector2(0.5f, 0.5f);
                    pinRect.anchorMax = new Vector2(0.5f, 0.5f);
                    pinRect.pivot = new Vector2(0.5f, 0.5f);
                    pinRect.sizeDelta = buildingPinSize;
                    
                    // BUG FIX: Pastikan duplikat tidak mewarisi skala cacat dari parent
                    pinRect.localScale = Vector3.one;

                    // Posisikan titik gedung relatif terhadap gambar mapContainer
                    Vector2 localPosOnMap = CalculateLocalMapPosition(mascot.latitude, mascot.longitude);
                    pinRect.anchoredPosition = localPosOnMap;

                    spawnedBuildingPins.Add(pinRect); // Simpan ke dalam array
                }
            }
        }
    }

    [Header("Testing Dari Rumah (Debug Mode)")]
    [Tooltip("Centang ini jika sedang menguji dari rumah agar minimap paksa aktif & mendeteksi langkah kaki!")]
    public bool debugTestModeFromHome = true;
    
    private double homeStartLat = 0;
    private double homeStartLon = 0;
    private bool homeOriginCaptured = false;
    private Vector2 currentDebugOffset = Vector2.zero;
    
    // Menyimpan putaran smooth
    private float currentRotZ = 0f;

    private void Update()
    {
        if (GPSManager.Instance != null && GPSManager.Instance.isGPSReady && campusMap != null)
        {
            double userLat = GPSManager.Instance.currentLatitude;
            double userLon = GPSManager.Instance.currentLongitude;

            // --- JIKA MODE TES RUMAH AKTIF ---
            if (debugTestModeFromHome)
            {
                // Tangkap posisi awal rumah saat pertama kali GPS siap
                if (!homeOriginCaptured && userLat != 0)
                {
                    homeStartLat = userLat;
                    homeStartLon = userLon;
                    homeOriginCaptured = true;
                }

                // Hitung selisih pergeseran langkah kaki dari posisi awal rumah (Delta GPS)
                double deltaLat = userLat - homeStartLat;
                double deltaLon = userLon - homeStartLon;

                double centerCampusLat = (campusMap.topLeft.latitude + campusMap.bottomRight.latitude) / 2.0;
                double centerCampusLon = (campusMap.topLeft.longitude + campusMap.bottomRight.longitude) / 2.0;

                userLat = centerCampusLat + deltaLat;
                userLon = centerCampusLon + deltaLon;

                isUserInsideCampus = true;
            }
            else
            {
                // Mode Asli: Cek apakah pengguna secara nyata berada di dalam area kampus
                isUserInsideCampus = CheckIfInsideCampus(userLat, userLon);
            }

            // 2. Sembunyikan atau Tampilkan Minimap
            if (hideMapWhenOutside)
            {
                if (minimapViewportObject != null)
                {
                    if (minimapViewportObject.activeSelf != isUserInsideCampus)
                        minimapViewportObject.SetActive(isUserInsideCampus);
                }
                else
                {
                    if (mapContainer != null && mapContainer.gameObject.activeSelf != isUserInsideCampus)
                        mapContainer.gameObject.SetActive(isUserInsideCampus);
                        
                    if (userPin != null && userPin.gameObject.activeSelf != isUserInsideCampus)
                        userPin.gameObject.SetActive(isUserInsideCampus);
                }
            }
            else
            {
                // Jika tidak disembunyikan, periksa untuk memastikan selalu menyala
                if (minimapViewportObject != null && !minimapViewportObject.activeSelf)
                    minimapViewportObject.SetActive(true);
                
                if (mapContainer != null && !mapContainer.gameObject.activeSelf)
                    mapContainer.gameObject.SetActive(true);
                
                if (userPin != null && !userPin.gameObject.activeSelf)
                    userPin.gameObject.SetActive(true);
            }

            // 3. Kelola Notifikasi UI Teks
            if (outsideCampusWarningUI != null)
            {
                // Selalu aktifkan objek agar teks "Di Dalam Kampus" juga kelihatan
                if (!outsideCampusWarningUI.activeSelf) 
                    outsideCampusWarningUI.SetActive(true);

                // Coba ambil komponen Text biasa dari Unity
                UnityEngine.UI.Text textComponent = outsideCampusWarningUI.GetComponent<UnityEngine.UI.Text>();
                if (textComponent != null)
                {
                    if (isUserInsideCampus)
                    {
                        textComponent.text = "";
                        textComponent.color = Color.green;
                    }
                    else
                    {
                        textComponent.text = "KAMU BERADA \nDILUAR JANGKAUAN !";
                        textComponent.color = Color.red; 
                    }
                }
            }

            // 4. ROTASI DINAMIS & GESER PETA (Mode Google Maps Navigation)
            if (mapContainer != null && userLat != 0 && userLon != 0)
            {
                // Putar peta dengan mulus menyesuaikan sensor Kompas (Titik depan HP selalu Hadap Depan)
                float targetRotationZ = GPSManager.Instance.trueHeading;
                currentRotZ = Mathf.LerpAngle(currentRotZ, targetRotationZ, Time.deltaTime * 3f);
                mapContainer.localRotation = Quaternion.Euler(0, 0, currentRotZ);
                
                // Kalkulasi pusat target di peta secara mentah
                Vector2 userLocalPosOnMap = CalculateLocalMapPosition(userLat, userLon);
                currentDebugOffset = userLocalPosOnMap;

                // Karena Peta sudah BERPUTAR, kordinat X, Y geseran juga WAJIB dirotasi Matrix secara menyilang!
                Vector3 rotatedOffset = Quaternion.Euler(0, 0, currentRotZ) * new Vector3(userLocalPosOnMap.x, userLocalPosOnMap.y, 0f);
                Vector2 targetAnchoredPos = new Vector2(-rotatedOffset.x, -rotatedOffset.y);

                // Sinkronkan posisi tepat dengan rotasi agar titik user tidak melenceng/mengorbit
                mapContainer.anchoredPosition = targetAnchoredPos;

                // Pasangkan stabilitas ke titik biru pengguna
                if (userPin != null)
                {
                    if (userPin.parent == mapContainer)
                    {
                        userPin.SetParent(mapContainer.parent, false);
                    }
                    userPin.anchoredPosition = Vector2.zero;
                    userPin.SetAsLastSibling();
                }

                // Cerdas: Lawan putaran (Counter-Rotate) lambang / letak semua titik merah, 
                // supaya mereka tidak sungsang/terbalik menghadap ke bawah ketika menumpang orbit di peta
                foreach (var pin in spawnedBuildingPins)
                {
                    if (pin != null)
                    {
                        pin.localRotation = Quaternion.Euler(0, 0, -currentRotZ);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Mengecek apakah koordinat GPS berada dalam rentang 4 titik batas CampusMapManager
    /// </summary>
    public bool CheckIfInsideCampus(double lat, double lon)
    {
        if (campusMap == null) return false;

        double topLeftLat = campusMap.topLeft.latitude;
        double topLeftLon = campusMap.topLeft.longitude;
        double bottomRightLat = campusMap.bottomRight.latitude;
        double bottomRightLon = campusMap.bottomRight.longitude;

        double lonDiff = bottomRightLon - topLeftLon;
        double latDiff = topLeftLat - bottomRightLat;

        // Jika titik ujung kiri & ujung kanan belum diatur di CampusMapManager (0,0),
        // otomatis vonis seolah-olah "Di Luar Kampus" (Sesuai aslinya)
        if (System.Math.Abs(lonDiff) < 0.000001 || System.Math.Abs(latDiff) < 0.000001)
        {
            return false; 
        }

        float widthPercentage = (float)((lon - topLeftLon) / lonDiff);
        float heightPercentage = (float)((topLeftLat - lat) / latDiff);

        // Pengguna di dalam area jika rasio antara 0.0 (0%) dan 1.0 (100%)
        return (widthPercentage >= 0f && widthPercentage <= 1f && heightPercentage >= 0f && heightPercentage <= 1f);
    }

    /// <summary>
    /// Menampilkan Notifikasi Teks Tengah-Atas "USER BERADA DI LUAR AREA KAMPUS" jika di luar kampus
    /// </summary>
    private void OnGUI()
    {
        // Tampilkan HUD Debugging khusus jika Mode Tes Rumah aktif
        if (GPSManager.Instance != null && GPSManager.Instance.isGPSReady && debugTestModeFromHome)
        {
            int h = Screen.height;
            GUIStyle hudStyle = new GUIStyle();
            hudStyle.fontSize = Mathf.Max(14, h / 45);
            hudStyle.normal.textColor = Color.cyan;
            hudStyle.alignment = TextAnchor.LowerLeft;

            GUIStyle shadowHud = new GUIStyle(hudStyle);
            shadowHud.normal.textColor = Color.black;

            string hudText = $"--- [ DEBUG TES RUMAH: MOVEMENT GPS ] ---\n" +
                             $"📍 GPS Asli: {GPSManager.Instance.currentLatitude:F6}, {GPSManager.Instance.currentLongitude:F6}\n" +
                             $"🗺️ Offset Peta Minimap: X:{currentDebugOffset.x:F1}, Y:{currentDebugOffset.y:F1}\n" +
                             $"🎮 Petunjuk: Berjalanlah beberapa langkah di rumah Anda (atau tekan WASD jika di Editor PC) untuk melihat peta bergeser!";

            Rect hudRect = new Rect(30, h - 140, Screen.width - 60, 120);
            Rect shadowRect = new Rect(32, h - 138, Screen.width - 60, 120);

            GUI.Label(shadowRect, hudText, shadowHud);
            GUI.Label(hudRect, hudText, hudStyle);
        }
    }

    /// <summary>
    /// Menghitung koordinat pixel (X, Y) suatu GPS relatif terhadap pusat gambar mapContainer
    /// </summary>
    public Vector2 CalculateLocalMapPosition(double targetLat, double targetLon)
    {
        if (campusMap == null || mapContainer == null) return Vector2.zero;

        double topLeftLat = campusMap.topLeft.latitude;
        double topLeftLon = campusMap.topLeft.longitude;
        double bottomRightLat = campusMap.bottomRight.latitude;
        double bottomRightLon = campusMap.bottomRight.longitude;

        double lonDiff = bottomRightLon - topLeftLon;
        double latDiff = topLeftLat - bottomRightLat;

        // BUG FIX: Mencegah map hilang dari layar (Koordinat menjadi "NaN" / Infinity)
        // Hal ini diakibatkan karena Anda belum memasukkan koordinat asli Kampus di CampusMapManager!
        if (System.Math.Abs(lonDiff) < 0.000001 || System.Math.Abs(latDiff) < 0.000001)
        {
            Debug.LogError("CampusMapManager BELUM DIISI! Map tidak bisa digeser dan ditahan di tengah.");
            return Vector2.zero; // Kembalikan posisi x:0 y:0
        }

        // Persentase Kiri -> Kanan (Longitude)
        float widthPercentage = (float)((targetLon - topLeftLon) / lonDiff);
        // Persentase Atas -> Bawah (Latitude)
        float heightPercentage = (float)((topLeftLat - targetLat) / latDiff);

        float mapWidth = mapContainer.rect.width;
        float mapHeight = mapContainer.rect.height;

        float xPos = (widthPercentage * mapWidth) - (mapWidth / 2f);
        float yPos = -((heightPercentage * mapHeight) - (mapHeight / 2f));

        return new Vector2(xPos, yPos);
    }
}
