using UnityEngine;

[ExecuteInEditMode]
public class DataMascot : MonoBehaviour
{
    [Tooltip("Samakan dengan ID Jurusan dari Android, misalnya TEKNIK_SIPIL_LAB")]
    public string mascotId = "TEKNIK_SIPIL";

    [Header("UI Panel Info Profil")]
    [Tooltip("Teks Judul yang muncul di layar ketika diklik")]
    public string namaJurusan = "Teknik Sipil";

    [Tooltip("Teks paragraf isi profil dari karakter ini")]
    [TextArea(3, 6)]
    public string deskripsiJurusan = "Tuliskan deskripsi singkat, sambutan, atau informasi apapun mengenai jurusan ini yang akan dibaca oleh Mahasiswa baru yang menemukannya.";

    [Header("Audio (Khusus Maskot Ini)")]
    [Tooltip("Suara yang diputar saat maskot ini muncul")]
    public AudioClip spawnSound;

    [Header("Penempatan")]
    public int floorNumber = 1;
    public string buildingId = "";
    [Min(0.1f)] public float targetHeightMeters = 1.6f;

    [SerializeField, Min(0f)]
    [Tooltip("Tinggi geometri pada pose acuan, dengan skala akar model 1.")]
    private float referenceModelHeightMeters;

    [SerializeField]
    [Tooltip("Posisi vertikal telapak paling rendah relatif terhadap pivot model, dengan skala akar 1.")]
    private float referenceModelFloorY;

    [Header("Auto-Calculated GPS (Read Only)")]
    public double latitude;
    public double longitude;

    private CampusMapManager mapManager;

    public string GetDisplayTitle()
    {
        string rawName = !string.IsNullOrWhiteSpace(namaJurusan)
            ? namaJurusan.Trim()
            : (!string.IsNullOrWhiteSpace(mascotId) ? mascotId.Trim().Replace('_', ' ') : "Gedung POLSRI");

        if (rawName.Equals("Administrasi", System.StringComparison.OrdinalIgnoreCase))
        {
            rawName = "Administrasi Bisnis";
        }
        else if (rawName.Equals("Akutansi", System.StringComparison.OrdinalIgnoreCase))
        {
            rawName = "Akuntansi";
        }

        string normalizedBuilding = !string.IsNullOrWhiteSpace(buildingId) ? buildingId.Trim() : DeriveBuildingTag();
        if (string.IsNullOrEmpty(normalizedBuilding))
        {
            return rawName;
        }

        // Avoid double-tagging such as "Teknik Elektro (lab) (Lab)" when namaJurusan already includes the tag.
        string parenToken = $"({normalizedBuilding})";
        if (rawName.IndexOf(parenToken, System.StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return rawName;
        }

        return $"{rawName} ({normalizedBuilding})";
    }

    public string DeriveBuildingTag()
    {
        string idLower = (mascotId ?? "").Trim().ToLowerInvariant();
        string goLower = gameObject != null ? gameObject.name.ToLowerInvariant() : "";
        string combined = idLower + " " + goLower;

        if (combined.Contains("lab")) return "Lab";
        if (combined.Contains("bengkel")) return "Bengkel";
        if (combined.Contains("cewek") || combined.Contains("wanita")) return "Gedung B";
        if (combined.Contains("cowok") || combined.Contains("pria")) return "Gedung A";
        return "";
    }

    internal float ApplyPlacementSize(Vector3 originalScale, bool fitUncalibratedModel)
    {
        transform.localScale = originalScale;
        float worldUpScale = transform.TransformVector(Vector3.up).magnitude;
        float referenceWorldHeight = referenceModelHeightMeters * worldUpScale;
        if (referenceModelHeightMeters > 0f && referenceWorldHeight > 0.001f &&
            targetHeightMeters > 0f && GeoNavigation.IsFinite(targetHeightMeters) &&
            GeoNavigation.IsFinite(referenceWorldHeight) && GeoNavigation.IsFinite(referenceModelFloorY))
        {
            float factor = targetHeightMeters / referenceWorldHeight;
            transform.localScale *= factor;
            return -referenceModelFloorY * worldUpScale * factor;
        }

        bool wasActive = gameObject.activeSelf;
        if (!wasActive) gameObject.SetActive(true);
        try
        {
            var renderers = GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return 0f;

            Bounds bounds = GetCombinedBounds(renderers);
            if (fitUncalibratedModel && bounds.size.y > 0.001f &&
                targetHeightMeters > 0f && GeoNavigation.IsFinite(targetHeightMeters))
            {
                transform.localScale *= targetHeightMeters / bounds.size.y;
                bounds = GetCombinedBounds(renderers);
            }
            return transform.position.y - bounds.min.y;
        }
        finally
        {
            if (!wasActive) gameObject.SetActive(false);
        }
    }

    private static Bounds GetCombinedBounds(Renderer[] renderers)
    {
        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);
        return bounds;
    }

    private void Start()
    {
        if (Application.isPlaying && ((latitude == 0 && longitude == 0) ||
            !GeoNavigation.IsValid(new GeoCoordinate(latitude, longitude))))
        {
            if (mapManager == null) mapManager = FindObjectOfType<CampusMapManager>();
            if (mapManager != null) mapManager.CalculateMascotGPS(this);
        }
    }

#if UNITY_EDITOR
    private void Update()
    {
        if (!Application.isPlaying && transform.hasChanged)
        {
            if (mapManager == null)
            {
                mapManager = FindObjectOfType<CampusMapManager>();
            }

            if (mapManager != null)
            {
                mapManager.CalculateMascotGPS(this);
            }
            transform.hasChanged = false;
        }
    }
#endif
}
