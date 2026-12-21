using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public sealed class CampusSimulationWindow : EditorWindow
{
    private const string ArScenePath = "Assets/Scenes/AR.unity";
    private Vector2 scroll;
    private DataMascot[] cachedMascots;
    private string[] cachedNames;

    static CampusSimulationWindow()
    {
        // Reset even if the user closed this window before stopping Play Mode.
        EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.EnteredEditMode)
                SessionState.SetBool(CampusSimulationSession.SessionKey, false);
        };
    }

    [MenuItem("Tools/AR POLSRI/Simulasi Kampus")]
    public static void Open()
    {
        var window = GetWindow<CampusSimulationWindow>("Simulasi Kampus");
        window.minSize = new Vector2(340, 540);
        window.Show();
    }

    private void OnInspectorUpdate()
    {
        if (Application.isPlaying && CampusSimulationSession.Instance != null)
        {
            Repaint();
        }
    }

    private void OnGUI()
    {
        using (var view = new EditorGUILayout.ScrollViewScope(scroll))
        {
            scroll = view.scrollPosition;
            DrawControls();
        }
    }

    private void EnsureNameCache(DataMascot[] mascots)
    {
        if (mascots == null)
        {
            cachedMascots = null;
            cachedNames = System.Array.Empty<string>();
            return;
        }

        if (ReferenceEquals(cachedMascots, mascots) && cachedNames != null && cachedNames.Length == mascots.Length)
        {
            return;
        }

        cachedMascots = mascots;
        cachedNames = new string[mascots.Length];
        for (int i = 0; i < mascots.Length; i++)
        {
            DataMascot m = mascots[i];
            cachedNames[i] = (i + 1) + ". " + (m != null ? m.gameObject.name : "(Null)");
        }
    }

    private void DrawControls()
    {
        GUILayout.Label("SIMULASI KAMPUS POLSRI", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("Lokasi kampus virtual + lantai uji bermeter. Model dan penempatan memakai kode aplikasi. Sensor ARCore tidak berjalan dalam mode ini.", MessageType.Info);
        var session = CampusSimulationSession.Instance;
        if (!EditorApplication.isPlaying)
        {
            if (GUILayout.Button("Buka AR dan mulai simulasi", GUILayout.Height(36)))
            {
                if (!File.Exists(ArScenePath))
                {
                    EditorUtility.DisplayDialog("Scene Tidak Ditemukan", $"File scene '{ArScenePath}' tidak ditemukan.", "OK");
                    return;
                }
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EditorSceneManager.OpenScene(ArScenePath);
                SessionState.SetBool(CampusSimulationSession.SessionKey, true);
                EditorApplication.isPlaying = true;
            }
            GUILayout.Label("Gunakan tampilan Game untuk melihat maskot.", EditorStyles.wordWrappedLabel);
            return;
        }
        if (session == null)
        {
            EditorGUILayout.HelpBox("Sesi belum aktif. Hentikan Play, lalu mulai dari tombol di jendela ini.", MessageType.Warning);
            if (GUILayout.Button("Hentikan Play")) EditorApplication.isPlaying = false;
            return;
        }
        if (session.Mascots == null || session.Mascots.Length == 0)
        {
            EditorGUILayout.HelpBox("Tidak ada model DataMascot dalam scene ini.", MessageType.Error);
            return;
        }

        EnsureNameCache(session.Mascots);

        using (new EditorGUI.DisabledScope(session.IsReviewRunning))
        {
            int index = EditorGUILayout.Popup("Maskot", session.SelectedIndex, cachedNames);
            if (index != session.SelectedIndex) session.SelectMascot(index);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Sebelumnya")) session.SelectMascot(session.SelectedIndex - 1);
            if (GUILayout.Button("Berikutnya")) session.SelectMascot(session.SelectedIndex + 1);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space();

            if (session.Gps != null)
            {
                GUILayout.Label("Posisi GPS virtual", EditorStyles.boldLabel);
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Dekat (10 m)")) session.SetLocationScenario(10);
                if (GUILayout.Button("Jauh (30 m)")) session.SetLocationScenario(30);
                if (GUILayout.Button("Luar kampus")) session.SetLocationScenario(2000);
                EditorGUILayout.EndHorizontal();
                session.Gps.mockSignalAvailable = EditorGUILayout.Toggle("GPS tersedia", session.Gps.mockSignalAvailable);
                session.Gps.mockAccuracyMeters = EditorGUILayout.Slider("Akurasi GPS (m)", session.Gps.mockAccuracyMeters, 1, 30);
            }

            session.IsTracking = EditorGUILayout.Toggle("Tracking tersedia", session.IsTracking);
            session.FloorDetected = EditorGUILayout.Toggle("Lantai terdeteksi", session.FloorDetected);
            if (GUILayout.Button("Kembalikan arah kamera")) session.ResetCamera();
            EditorGUILayout.Space();

            if (session.Placement != null)
            {
                EditorGUILayout.HelpBox(session.Placement.PlacementStatus, MessageType.None);
                if (GUILayout.Button("Tempatkan maskot di tengah kamera", GUILayout.Height(32))) session.Placement.TryPlaceAtScreenCenter();
            }

            if (session.Manager != null && GUILayout.Button("Batalkan tujuan / penempatan"))
            {
                session.Manager.ClearNavigationTarget();
            }
        }

        int safeIndex = Mathf.Clamp(session.SelectedIndex, 0, session.Mascots.Length - 1);
        var selected = session.Mascots[safeIndex];
        if (selected != null)
        {
            EditorGUILayout.LabelField("Objek aktif", selected.gameObject.activeInHierarchy ? "Ya" : "Belum");
            EditorGUILayout.LabelField("Renderer dalam kamera", session.RenderersInCamera(selected).ToString());
            EditorGUILayout.LabelField("Tinggi acuan", selected.targetHeightMeters.ToString("F2") + " m");
            if (session.Gps != null)
            {
                EditorGUILayout.LabelField("Jarak GPS ke tujuan", session.Gps.CalculateDistanceToTarget(selected.latitude, selected.longitude).ToString("F1") + " m");
            }
            if (selected.gameObject.activeInHierarchy && session.SimulationCamera != null)
            {
                EditorGUILayout.LabelField("Kamera ke pivot model", Vector3.Distance(session.SimulationCamera.transform.position, selected.transform.position).ToString("F1") + " m");
            }
        }

        EditorGUILayout.Space();
        if (session.IsReviewRunning)
        {
            EditorGUILayout.HelpBox("Memeriksa maskot " + (safeIndex + 1) + "/" + session.Mascots.Length, MessageType.Info);
            if (GUILayout.Button("Hentikan pemeriksaan")) session.StopReview();
        }
        else if (GUILayout.Button("Periksa " + session.Mascots.Length + " maskot dan simpan gambar"))
        {
            session.StartReview();
        }

        if (!string.IsNullOrEmpty(session.LastReportPath) && Directory.Exists(session.LastReportPath) && GUILayout.Button("Buka folder hasil"))
        {
            EditorUtility.RevealInFinder(session.LastReportPath);
        }

        EditorGUILayout.HelpBox("Di Game: tahan klik kanan + WASD untuk berjalan, mouse untuk menoleh, Q/E untuk turun/naik, Shift untuk bergerak cepat. Klik kiri maskot untuk membuka profil. Kotak lantai berukuran 1 m.", MessageType.Info);
    }
}
