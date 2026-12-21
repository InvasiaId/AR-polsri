using UnityEngine;

public class ObjectInteractable : MonoBehaviour
{
    [Tooltip("ID Jurusan (jika dikosongkan, otomatis mengambil dari komponen DataMascot)")]
    public string mascotId = "";

    private DataMascot mascotData;

    private void Awake()
    {
        mascotData = GetComponent<DataMascot>();
        if (mascotData == null)
        {
            mascotData = GetComponentInParent<DataMascot>();
        }
    }

    private void Start()
    {
        // Otomatis mengambil data dari komponen DataMascot jika ada
        if (mascotData == null)
        {
            mascotData = GetComponent<DataMascot>();
            if (mascotData == null) mascotData = GetComponentInParent<DataMascot>();
        }

        if (mascotData != null && string.IsNullOrEmpty(mascotId))
        {
            mascotId = mascotData.mascotId != null ? mascotData.mascotId.Trim() : string.Empty;
        }
        else if (!string.IsNullOrEmpty(mascotId))
        {
            mascotId = mascotId.Trim();
        }
    }

    /// <summary>
    /// Titik masuk interaksi publik yang dipanggil terpusat oleh MascotTapController.
    /// </summary>
    public void Interact()
    {
        OnInteract();
    }

    private void OnInteract()
    {
        if (mascotData == null)
        {
            mascotData = GetComponent<DataMascot>();
            if (mascotData == null) mascotData = GetComponentInParent<DataMascot>();
        }

        // Gunakan mascotId dari DataMascot atau fallback ke mascotId lokal
        string activeId = mascotData != null && !string.IsNullOrWhiteSpace(mascotData.mascotId)
            ? mascotData.mascotId.Trim()
            : (mascotId != null ? mascotId.Trim() : string.Empty);
        string nama = mascotData != null ? mascotData.GetDisplayTitle() : activeId;
        string deskripsi = mascotData != null && !string.IsNullOrWhiteSpace(mascotData.deskripsiJurusan)
            ? mascotData.deskripsiJurusan
            : "Informasi profil belum diisi.";

        Debug.Log($"Mascot touched: {activeId}");
        
        // --- Menampilkan Panel UI Melayang (World Space Billboard) ---
        if (InfoPanelUI.Instance != null)
        {
            InfoPanelUI.Instance.ShowInfo(nama, deskripsi, this.transform);
        }
        else
        {
            Debug.LogError("PERINGATAN: Panel info tidak muncul karena InfoPanelUI belum tersedia di scene!");
        }

        // Lapor ID ke Kotlin/Android Studio
        if (AndroidBridge.Instance != null)
        {
            AndroidBridge.Instance.NotifyMascotTouched(activeId);
        }
    }
}
