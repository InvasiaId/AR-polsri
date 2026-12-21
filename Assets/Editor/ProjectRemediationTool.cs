using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.ARFoundation;
using Unity.XR.CoreUtils;

/// <summary>
/// Utilitas remediasi dalam Unity Editor untuk memindahkan aset seni keluar dari Assets/Editor/,
/// mengonversi material URP ke Standard Built-in RP, mengoptimalkan tekstur & mesh Android,
/// memperbaiki scene AR.unity, serta menyelaraskan PlayerSettings & ARCoreSettings secara aman.
/// </summary>
public static class ProjectRemediationTool
{
    private const string ArScenePath = "Assets/Scenes/AR.unity";
    private const string ArCoreSettingsPath = "Assets/XR/Settings/ARCoreSettings.asset";
    private const string KimiaDescription =
        "Jurusan Teknik Kimia POLSRI mempelajari teknologi proses kimia industri, rekayasa bioproses, operasi pemisahan, pengendalian mutu bahan kimia, dan keselamatan kerja proses pabrik.";

    [MenuItem("Tools/AR POLSRI/Terapkan Perbaikan Scene, Shader & Aset")]
    public static void RunInteractive()
    {
        bool proceed = EditorUtility.DisplayDialog(
            "Remediasi Proyek AR POLSRI",
            "Alat ini akan:\n" +
            "1. Memindahkan aset .fbx/.controller/.mat/.png dari Assets/Editor/ ke folder aset runtime.\n" +
            "2. Mengonversi material Simulation/URP/Lit ke Standard shader.\n" +
            "3. Mengatur kompresi tekstur ASTC Android & kompresi mesh FBX.\n" +
            "4. Mengatur Layer Mascot, ARCoreSettings Depth = Optional, Portrait Lock, TargetSDK 35, MinSDK 24, OpenGLES3.\n" +
            "5. Memperbaiki AR.unity (ARAnchorManager, deskripsi Kimia, collider KimiaLab, duplikat ObjectInteractable, Notifikasi, OSMMinimapManager, SafeArea/UI).",
            "Terapkan Sekarang",
            "Batal");

        if (!proceed) return;

        int exitCode = ExecuteAll();
        if (exitCode == 0)
        {
            EditorUtility.DisplayDialog(
                "Remediasi Selesai",
                "Semua perbaikan aset, shader, pengaturan Android, dan scene AR.unity telah diterapkan dan disimpan.",
                "OK");
        }
    }

    public static void RunBatch()
    {
        int exitCode = ExecuteAll();
        EditorApplication.Exit(exitCode);
    }

    private static int ExecuteAll()
    {
        try
        {
            EnsureMascotLayer();
            ConfigureArCoreAndPlayerSettings();
            int movedCount = MoveArtAssetsOutOfEditorFolder();
            int convertedMats = ConvertUrpMaterialsToStandard();
            int optimizedTextures = OptimizeMascotAndUiTexturesForAndroid();
            int optimizedMeshes = OptimizeMascotMeshes();
            FixArScene();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log(
                $"[ProjectRemediationTool] Selesai! Aset dipindah: {movedCount}, Material dikonversi: {convertedMats}, " +
                $"Tekstur dioptimalkan: {optimizedTextures}, Mesh dioptimalkan: {optimizedMeshes}.");
            return 0;
        }
        catch (Exception ex)
        {
            Debug.LogError("[ProjectRemediationTool] Gagal menerapkan remediasi: " + ex);
            return 1;
        }
    }

    private static void EnsureMascotLayer()
    {
        UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
        if (assets == null || assets.Length == 0) return;

        SerializedObject tagManager = new SerializedObject(assets[0]);
        SerializedProperty layers = tagManager.FindProperty("layers");
        if (layers == null || !layers.isArray) return;

        for (int i = 8; i < layers.arraySize; i++)
        {
            SerializedProperty sp = layers.GetArrayElementAtIndex(i);
            if (sp != null && sp.stringValue == "Mascot")
            {
                return;
            }
        }

        if (layers.arraySize > 8)
        {
            SerializedProperty slot8 = layers.GetArrayElementAtIndex(8);
            if (slot8 != null && string.IsNullOrEmpty(slot8.stringValue))
            {
                slot8.stringValue = "Mascot";
                tagManager.ApplyModifiedPropertiesWithoutUndo();
            }
        }
    }

    private static void ConfigureArCoreAndPlayerSettings()
    {
        // 1. ARCoreSettings Depth = Optional (1), Requirement = Required (0)
        UnityEngine.Object arCoreObj = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(ArCoreSettingsPath);
        if (arCoreObj != null)
        {
            SerializedObject so = new SerializedObject(arCoreObj);
            SerializedProperty depthProp = so.FindProperty("m_Depth");
            if (depthProp != null)
            {
                depthProp.intValue = 1; // Optional
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(arCoreObj);
        }

        // 2. PlayerSettings Portrait Lock, SDK 24..35, ProGuard/Minify, Internal Install, OpenGLES3
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
        PlayerSettings.allowedAutorotateToPortrait = true;
        PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
        PlayerSettings.allowedAutorotateToLandscapeLeft = false;
        PlayerSettings.allowedAutorotateToLandscapeRight = false;

        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel24;
        PlayerSettings.Android.targetSdkVersion = (AndroidSdkVersions)35;
        PlayerSettings.Android.preferredInstallLocation = AndroidPreferredInstallLocation.ForceInternal;
        PlayerSettings.Android.minifyRelease = true;
        PlayerSettings.stripEngineCode = true;

        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3 });

        UnityEngine.Object[] psAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
        if (psAssets != null && psAssets.Length > 0)
        {
            SerializedObject psSo = new SerializedObject(psAssets[0]);
            SerializedProperty useCustomProguard = psSo.FindProperty("useCustomProguardFile");
            if (useCustomProguard != null) useCustomProguard.boolValue = true;
            SerializedProperty minifyRelease = psSo.FindProperty("AndroidMinifyRelease");
            if (minifyRelease != null) minifyRelease.intValue = 1;
            psSo.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    private static int MoveArtAssetsOutOfEditorFolder()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Editor")) return 0;

        EnsureFolder("Assets/Models");
        EnsureFolder("Assets/Models/Mascots");
        EnsureFolder("Assets/Animations");
        EnsureFolder("Assets/Animations/Mascots");
        EnsureFolder("Assets/Materials");
        EnsureFolder("Assets/Materials/Mascots");
        EnsureFolder("Assets/Textures");
        EnsureFolder("Assets/Textures/Mascots");

        string[] guids = AssetDatabase.FindAssets("", new[] { "Assets/Editor" });
        var moves = new List<(string src, string dst)>();

        foreach (string guid in guids)
        {
            string srcPath = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(srcPath) || AssetDatabase.IsValidFolder(srcPath)) continue;

            string ext = Path.GetExtension(srcPath).ToLowerInvariant();
            if (ext == ".cs" || ext == ".asmdef" || ext == ".rsp") continue;

            string targetRoot = null;
            if (ext == ".fbx" || ext == ".obj" || ext == ".blend")
            {
                targetRoot = "Assets/Models/Mascots";
            }
            else if (ext == ".controller" || ext == ".anim" || ext == ".mask")
            {
                targetRoot = "Assets/Animations/Mascots";
            }
            else if (ext == ".mat")
            {
                targetRoot = "Assets/Materials/Mascots";
            }
            else if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".tga" || ext == ".psd")
            {
                targetRoot = "Assets/Textures/Mascots";
            }

            if (targetRoot == null) continue;

            string relUnderEditor = srcPath.Substring("Assets/Editor/".Length);
            if (relUnderEditor.StartsWith("textures/", StringComparison.OrdinalIgnoreCase))
            {
                relUnderEditor = relUnderEditor.Substring("textures/".Length);
            }

            string subDir = Path.GetDirectoryName(relUnderEditor)?.Replace('\\', '/');
            string destFolder = string.IsNullOrEmpty(subDir) ? targetRoot : $"{targetRoot}/{subDir}";
            EnsureFolderPath(destFolder);

            string fileName = Path.GetFileName(srcPath);
            string dstPath = $"{destFolder}/{fileName}";
            if (!string.Equals(srcPath, dstPath, StringComparison.OrdinalIgnoreCase))
            {
                moves.Add((srcPath, dstPath));
            }
        }

        int movedCount = 0;
        AssetDatabase.StartAssetEditing();
        try
        {
            foreach (var move in moves)
            {
                if (AssetDatabase.LoadMainAssetAtPath(move.dst) != null) continue;
                string err = AssetDatabase.MoveAsset(move.src, move.dst);
                if (string.IsNullOrEmpty(err))
                {
                    movedCount++;
                }
                else
                {
                    Debug.LogWarning($"[ProjectRemediationTool] Gagal memindahkan '{move.src}' -> '{move.dst}': {err}");
                }
            }
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
        }

        DeleteEmptySubfolders("Assets/Editor/textures");
        return movedCount;
    }

    [MenuItem("Tools/AR POLSRI/Pulihkan Material & Shader Karakter")]
    public static void RestoreMascotMaterialsMenu()
    {
        int restored = ConvertUrpMaterialsToStandard(restoreDoubleSidedMascotMaterials: true);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        SceneView.RepaintAll();
        EditorUtility.DisplayDialog(
            "Material Karakter Dipulihkan",
            $"Berhasil memulihkan {restored} material karakter ke shader Built-in double-sided (Cull Off tetap aktif).",
            "OK");
    }

    private static int ConvertUrpMaterialsToStandard(bool restoreDoubleSidedMascotMaterials = true)
    {
        Shader doubleSidedStandard = Shader.Find("Simulation/Legacy/Standard");
        Shader standardShader = doubleSidedStandard != null ? doubleSidedStandard : Shader.Find("Standard");
        if (standardShader == null)
        {
            Debug.LogWarning("[ProjectRemediationTool] Shader Built-in Standard tidak ditemukan.");
            return 0;
        }

        string[] matGuids = AssetDatabase.FindAssets("t:Material", new[] { "Assets" });
        int converted = 0;

        foreach (string guid in matGuids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null || mat.shader == null) continue;

            SerializedObject matSo = new SerializedObject(mat);
            float? savedMode = ReadSavedFloat(matSo, "_Mode");
            float? savedCull = ReadSavedFloat(matSo, "_Cull");

            // Pertahankan material mata/dekal transparan (Fade _Mode == 2) pada shader Standard bawaan
            if (savedMode.HasValue && Mathf.Approximately(savedMode.Value, 2f))
            {
                continue;
            }

            string shaderName = mat.shader.name ?? string.Empty;
            bool isConvertedStandardMissingCull =
                restoreDoubleSidedMascotMaterials &&
                shaderName == "Standard" &&
                (path.IndexOf("Mascots", StringComparison.OrdinalIgnoreCase) >= 0 || (savedCull.HasValue && savedCull.Value < 0.5f));

            // Pertahankan shader asli karakter (Simulation/URP/Lit) karena fallback Simulation/Legacy/Standard
            // sudah mendukung Cull Off (_Cull: 0) tanpa mengubah tampilan karakter; konversi hanya jika error/missing.
            bool needsConvert =
                isConvertedStandardMissingCull ||
                shaderName == "Hidden/InternalErrorShader";

            if (!needsConvert) continue;

            Texture baseMap = ReadSavedTexture(matSo, "_BaseMap", out Vector2 baseScale, out Vector2 baseOffset);
            if (baseMap == null)
            {
                baseMap = ReadSavedTexture(matSo, "_MainTex", out baseScale, out baseOffset);
            }
            if (baseMap == null && mat.HasProperty("_BaseMap"))
            {
                baseMap = mat.GetTexture("_BaseMap");
                baseScale = mat.GetTextureScale("_BaseMap");
                baseOffset = mat.GetTextureOffset("_BaseMap");
            }

            Color? savedBaseColor = ReadSavedColor(matSo, "_BaseColor") ?? ReadSavedColor(matSo, "_Color");
            Color baseColor = savedBaseColor ?? (mat.HasProperty("_BaseColor") ? mat.GetColor("_BaseColor") : Color.white);

            Texture bumpMap = ReadSavedTexture(matSo, "_BumpMap", out _, out _);
            if (bumpMap == null && mat.HasProperty("_BumpMap")) bumpMap = mat.GetTexture("_BumpMap");

            float? savedSmooth = ReadSavedFloat(matSo, "_Smoothness") ?? ReadSavedFloat(matSo, "_Glossiness");
            float smoothness = savedSmooth ?? (mat.HasProperty("_Smoothness") ? mat.GetFloat("_Smoothness") : 0.1f);

            float? savedMetallic = ReadSavedFloat(matSo, "_Metallic");
            float metallic = savedMetallic ?? (mat.HasProperty("_Metallic") ? mat.GetFloat("_Metallic") : 0f);

            float? savedSurface = ReadSavedFloat(matSo, "_Surface");
            bool isTransparent = savedSurface.HasValue
                ? savedSurface.Value > 0.5f
                : (mat.HasProperty("_Surface") && mat.GetFloat("_Surface") > 0.5f);

            float cullMode = savedCull ?? 0f;

            mat.shader = standardShader;

            if (baseMap != null)
            {
                mat.SetTexture("_MainTex", baseMap);
                mat.SetTextureScale("_MainTex", baseScale);
                mat.SetTextureOffset("_MainTex", baseOffset);
            }

            if (mat.HasProperty("_Color"))
            {
                mat.SetColor("_Color", baseColor);
            }
            if (mat.HasProperty("_BaseColor"))
            {
                mat.SetColor("_BaseColor", baseColor);
            }

            if (bumpMap != null && mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", bumpMap);
                mat.EnableKeyword("_NORMALMAP");
            }

            if (mat.HasProperty("_Glossiness"))
            {
                mat.SetFloat("_Glossiness", Mathf.Clamp01(smoothness));
            }
            if (mat.HasProperty("_Smoothness"))
            {
                mat.SetFloat("_Smoothness", Mathf.Clamp01(smoothness));
            }
            if (mat.HasProperty("_Metallic"))
            {
                mat.SetFloat("_Metallic", Mathf.Clamp01(metallic));
            }
            if (mat.HasProperty("_Cull"))
            {
                mat.SetFloat("_Cull", cullMode);
            }

            if (isTransparent)
            {
                mat.SetFloat("_Mode", 3f);
                mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.DisableKeyword("_ALPHATEST_ON");
                mat.DisableKeyword("_ALPHABLEND_ON");
                mat.EnableKeyword("_ALPHAPREMULTIPLY_ON");
                mat.renderQueue = 3000;
            }
            else
            {
                mat.SetFloat("_Mode", 0f);
                mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
                mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.Zero);
                mat.SetInt("_ZWrite", 1);
                mat.DisableKeyword("_ALPHATEST_ON");
                mat.DisableKeyword("_ALPHABLEND_ON");
                mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                mat.renderQueue = -1;
            }

            EditorUtility.SetDirty(mat);
            converted++;
        }

        return converted;
    }

    private static Texture ReadSavedTexture(SerializedObject matSo, string propName, out Vector2 scale, out Vector2 offset)
    {
        scale = Vector2.one;
        offset = Vector2.zero;
        SerializedProperty arr = matSo.FindProperty("m_SavedProperties.m_TexEnvs");
        if (arr == null || !arr.isArray) return null;

        for (int i = 0; i < arr.arraySize; i++)
        {
            SerializedProperty entry = arr.GetArrayElementAtIndex(i);
            SerializedProperty keyProp = entry.FindPropertyRelative("first");
            if (keyProp == null || keyProp.stringValue != propName) continue;

            SerializedProperty texProp = entry.FindPropertyRelative("second.m_Texture");
            SerializedProperty scaleProp = entry.FindPropertyRelative("second.m_Scale");
            SerializedProperty offProp = entry.FindPropertyRelative("second.m_Offset");
            if (scaleProp != null) scale = scaleProp.vector2Value;
            if (offProp != null) offset = offProp.vector2Value;
            return texProp != null ? texProp.objectReferenceValue as Texture : null;
        }
        return null;
    }

    private static Color? ReadSavedColor(SerializedObject matSo, string propName)
    {
        SerializedProperty arr = matSo.FindProperty("m_SavedProperties.m_Colors");
        if (arr == null || !arr.isArray) return null;

        for (int i = 0; i < arr.arraySize; i++)
        {
            SerializedProperty entry = arr.GetArrayElementAtIndex(i);
            SerializedProperty keyProp = entry.FindPropertyRelative("first");
            if (keyProp == null || keyProp.stringValue != propName) continue;
            SerializedProperty valProp = entry.FindPropertyRelative("second");
            if (valProp != null) return valProp.colorValue;
        }
        return null;
    }

    private static float? ReadSavedFloat(SerializedObject matSo, string propName)
    {
        SerializedProperty arr = matSo.FindProperty("m_SavedProperties.m_Floats");
        if (arr == null || !arr.isArray) return null;

        for (int i = 0; i < arr.arraySize; i++)
        {
            SerializedProperty entry = arr.GetArrayElementAtIndex(i);
            SerializedProperty keyProp = entry.FindPropertyRelative("first");
            if (keyProp == null || keyProp.stringValue != propName) continue;
            SerializedProperty valProp = entry.FindPropertyRelative("second");
            if (valProp != null) return valProp.floatValue;
        }
        return null;
    }

    private static int OptimizeMascotAndUiTexturesForAndroid()
    {
        var folders = new List<string>();
        if (AssetDatabase.IsValidFolder("Assets/Textures/Mascots")) folders.Add("Assets/Textures/Mascots");
        if (AssetDatabase.IsValidFolder("Assets/UI")) folders.Add("Assets/UI");
        if (folders.Count == 0) return 0;

        string[] texGuids = AssetDatabase.FindAssets("t:Texture2D", folders.ToArray());
        int updated = 0;

        foreach (string guid in texGuids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) continue;

            TextureImporterPlatformSettings androidSettings = importer.GetPlatformTextureSettings("Android");
            bool dirty = false;

            if (!androidSettings.overridden)
            {
                androidSettings.overridden = true;
                dirty = true;
            }
            if (androidSettings.maxTextureSize > 1024)
            {
                androidSettings.maxTextureSize = 1024;
                dirty = true;
            }
            if (androidSettings.format != TextureImporterFormat.ASTC_6x6)
            {
                androidSettings.format = TextureImporterFormat.ASTC_6x6;
                dirty = true;
            }
            if (androidSettings.textureCompression != TextureImporterCompression.Compressed)
            {
                androidSettings.textureCompression = TextureImporterCompression.Compressed;
                dirty = true;
            }

            if (dirty)
            {
                importer.SetPlatformTextureSettings(androidSettings);
                importer.SaveAndReimport();
                updated++;
            }
        }

        return updated;
    }

    private static int OptimizeMascotMeshes()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Models/Mascots")) return 0;

        string[] modelGuids = AssetDatabase.FindAssets("t:Model", new[] { "Assets/Models/Mascots" });
        int updated = 0;

        foreach (string guid in modelGuids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null) continue;

            bool dirty = false;
            if (importer.meshCompression != ModelImporterMeshCompression.Medium)
            {
                importer.meshCompression = ModelImporterMeshCompression.Medium;
                dirty = true;
            }
            if (importer.isReadable)
            {
                importer.isReadable = false;
                dirty = true;
            }

            if (dirty)
            {
                importer.SaveAndReimport();
                updated++;
            }
        }

        return updated;
    }

    private static void FixArScene()
    {
        if (!File.Exists(ArScenePath))
        {
            Debug.LogWarning($"[ProjectRemediationTool] Scene '{ArScenePath}' tidak ditemukan.");
            return;
        }

        Scene scene = EditorSceneManager.OpenScene(ArScenePath, OpenSceneMode.Single);

        // 1. ARAnchorManager pada XROrigin
        XROrigin xrOrigin = UnityEngine.Object.FindObjectOfType<XROrigin>(true);
        if (xrOrigin != null && xrOrigin.GetComponent<ARAnchorManager>() == null)
        {
            xrOrigin.gameObject.AddComponent<ARAnchorManager>();
        }

        // 2. OSMMinimapManager cleanup + style
        OSMMinimapManager minimap = UnityEngine.Object.FindObjectOfType<OSMMinimapManager>(true);
        if (minimap != null)
        {
            minimap.cartoApiKey = string.Empty;
            minimap.mapStyle = OSMMinimapManager.MapStyle.OpenStreetMap_HOT;
            minimap.rotateUserPinInsteadOfMap = true;
            EditorUtility.SetDirty(minimap);
        }

        // 3. Hapus komponen MinimapRadarUI lama dari scene
        MinimapRadarUI[] oldRadars = UnityEngine.Object.FindObjectsOfType<MinimapRadarUI>(true);
        foreach (MinimapRadarUI oldRadar in oldRadars)
        {
            if (oldRadar != null)
            {
                UnityEngine.Object.DestroyImmediate(oldRadar);
            }
        }

        // 4. Hapus Map Poltek statis dan Button (Legacy) jika nonaktif/tidak dipakai
        GameObject mapPoltek = GameObject.Find("Map Poltek");
        if (mapPoltek != null && !mapPoltek.activeSelf)
        {
            UnityEngine.Object.DestroyImmediate(mapPoltek);
        }

        GameObject legacyBtn = FindObjectIncludingInactive("Button (Legacy)");
        if (legacyBtn != null && !legacyBtn.activeSelf)
        {
            Button btn = legacyBtn.GetComponent<Button>();
            if (btn == null || btn.onClick.GetPersistentEventCount() == 0)
            {
                UnityEngine.Object.DestroyImmediate(legacyBtn);
            }
        }

        // 5. Wire Notifikasi ke semua ARManager
        GameObject notifikasi = FindObjectIncludingInactive("Notifikasi");
        if (notifikasi != null)
        {
            notifikasi.layer = 5;
            ARManager[] managers = UnityEngine.Object.FindObjectsOfType<ARManager>(true);
            foreach (ARManager mgr in managers)
            {
                if (mgr != null)
                {
                    mgr.outsideCampusWarningUI = notifikasi;
                    EditorUtility.SetDirty(mgr);
                }
            }
        }

        // 6. Layer & Anchors untuk SafeArea, Body, FootBar
        FixUiLayerAndAnchors();

        // 7. Normalize 14 DataMascot + hapus duplikat ObjectInteractable child + perbaiki KimiaLab collider & deskripsi
        NormalizeSceneMascots();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    private static void FixUiLayerAndAnchors()
    {
        GameObject safeAreaObj = FindObjectIncludingInactive("SafeArea");
        if (safeAreaObj != null)
        {
            SetLayerRecursively(safeAreaObj, 5);
            RectTransform rt = safeAreaObj.GetComponent<RectTransform>();
            if (rt != null)
            {
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;
            }
        }

        GameObject bodyObj = FindObjectIncludingInactive("Body");
        if (bodyObj != null) SetLayerRecursively(bodyObj, 5);

        GameObject footBarObj = FindObjectIncludingInactive("FootBar");
        if (footBarObj != null) SetLayerRecursively(footBarObj, 5);
    }

    private static void NormalizeSceneMascots()
    {
        int mascotLayer = LayerMask.NameToLayer("Mascot");

        DataMascot[] mascots = UnityEngine.Object.FindObjectsOfType<DataMascot>(true);
        foreach (DataMascot m in mascots)
        {
            if (m == null) continue;

            if (m.mascotId != null) m.mascotId = m.mascotId.Trim();
            if (m.namaJurusan != null)
            {
                m.namaJurusan = m.namaJurusan.Trim();
                if (m.namaJurusan.Equals("Administrasi", StringComparison.OrdinalIgnoreCase))
                    m.namaJurusan = "Administrasi Bisnis";
                else if (m.namaJurusan.Equals("Akutansi", StringComparison.OrdinalIgnoreCase))
                    m.namaJurusan = "Akuntansi";
                else if (m.mascotId != null && m.mascotId.IndexOf("Mesin", StringComparison.OrdinalIgnoreCase) >= 0 &&
                         m.namaJurusan.IndexOf("Sipil", StringComparison.OrdinalIgnoreCase) >= 0)
                    m.namaJurusan = "Teknik Mesin";
            }

            if ((m.mascotId != null && m.mascotId.IndexOf("Kimia", StringComparison.OrdinalIgnoreCase) >= 0) ||
                (m.namaJurusan != null && m.namaJurusan.IndexOf("Kimia", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                if (string.IsNullOrEmpty(m.deskripsiJurusan) ||
                    m.deskripsiJurusan.IndexOf("kelistrikan", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    m.deskripsiJurusan = KimiaDescription;
                }
            }

            // Perbaiki collider KimiaLab yang kekecilan (~0.68m -> 1.9m human hitbox)
            if (m.gameObject.name.IndexOf("KimiaLab", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                BoxCollider col = m.GetComponent<BoxCollider>();
                if (col != null && col.size.y < 1.2f)
                {
                    col.center = new Vector3(0f, 0.92f, 0f);
                    col.size = new Vector3(1.5f, 1.85f, 1.4f);
                }
            }

            if (mascotLayer >= 0)
            {
                SetLayerRecursively(m.gameObject, mascotLayer);
            }

            ObjectInteractable rootInteract = m.GetComponent<ObjectInteractable>();
            if (rootInteract != null)
            {
                rootInteract.mascotId = m.mascotId;
                EditorUtility.SetDirty(rootInteract);
            }

            EditorUtility.SetDirty(m);
        }

        // Hapus komponen ObjectInteractable duplikat pada anak prefab (misalnya GO 2089634 di ElektroLab)
        ObjectInteractable[] allInteractables = UnityEngine.Object.FindObjectsOfType<ObjectInteractable>(true);
        foreach (ObjectInteractable oi in allInteractables)
        {
            if (oi == null) continue;
            if (oi.GetComponent<DataMascot>() == null && oi.GetComponentInParent<DataMascot>() != null)
            {
                UnityEngine.Object.DestroyImmediate(oi);
            }
        }
    }

    private static GameObject FindObjectIncludingInactive(string targetName)
    {
        Transform[] transforms = UnityEngine.Object.FindObjectsOfType<Transform>(true);
        for (int i = 0; i < transforms.Length; i++)
        {
            if (transforms[i] != null && transforms[i].gameObject.name == targetName)
            {
                return transforms[i].gameObject;
            }
        }
        return null;
    }

    private static void SetLayerRecursively(GameObject root, int layer)
    {
        if (root == null || layer < 0) return;
        root.layer = layer;
        Transform t = root.transform;
        for (int i = 0; i < t.childCount; i++)
        {
            SetLayerRecursively(t.GetChild(i).gameObject, layer);
        }
    }

    private static void EnsureFolderPath(string folderPath)
    {
        string[] parts = folderPath.Split('/');
        string current = parts[0];
        for (int i = 1; i < parts.Length; i++)
        {
            string next = current + "/" + parts[i];
            EnsureFolder(next);
            current = next;
        }
    }

    private static void EnsureFolder(string folderPath)
    {
        if (AssetDatabase.IsValidFolder(folderPath)) return;
        string parent = Path.GetDirectoryName(folderPath)?.Replace('\\', '/');
        string folderName = Path.GetFileName(folderPath);
        if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(folderName))
        {
            AssetDatabase.CreateFolder(parent, folderName);
        }
    }

    private static void DeleteEmptySubfolders(string rootAssetFolder)
    {
        if (!AssetDatabase.IsValidFolder(rootAssetFolder)) return;

        string[] subFolders = AssetDatabase.GetSubFolders(rootAssetFolder);
        for (int i = 0; i < subFolders.Length; i++)
        {
            DeleteEmptySubfolders(subFolders[i]);
        }

        string diskPath = Path.GetFullPath(rootAssetFolder);
        if (Directory.Exists(diskPath) &&
            Directory.GetFiles(diskPath).Length == 0 &&
            Directory.GetDirectories(diskPath).Length == 0)
        {
            AssetDatabase.DeleteAsset(rootAssetFolder);
        }
    }
}
