using System;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Utilitas Editor untuk memasangkan tekstur ke material model secara otomatis
/// dengan pencocokan nama tepat, cakupan folder opsional, dan dukungan Undo.
/// </summary>
public class AutoAssignTexturesWindow : EditorWindow
{
    private GameObject targetModel;
    private DefaultAsset textureSearchFolder;

    [MenuItem("Tools/AR POLSRI/Auto Assign Textures")]
    public static void ShowWindow()
    {
        GetWindow<AutoAssignTexturesWindow>("Auto Assign Textures");
    }

    private void OnGUI()
    {
        GUILayout.Label("Automatic Texture Assignment", EditorStyles.boldLabel);

        targetModel = (GameObject)EditorGUILayout.ObjectField(
            "Model",
            targetModel,
            typeof(GameObject),
            true);

        textureSearchFolder = (DefaultAsset)EditorGUILayout.ObjectField(
            "Folder Tekstur (Opsional)",
            textureSearchFolder,
            typeof(DefaultAsset),
            false);

        GUILayout.Space(10);

        if (GUILayout.Button("Assign Textures"))
        {
            if (targetModel == null)
            {
                Debug.LogWarning("Pilih model terlebih dahulu.");
                return;
            }

            AssignTextures(targetModel);
        }
    }

    private void AssignTextures(GameObject model)
    {
        Renderer[] renderers = model.GetComponentsInChildren<Renderer>(true);
        string[] searchInFolders = ResolveSearchFolders();
        int assigned = 0;

        foreach (Renderer renderer in renderers)
        {
            if (renderer == null) continue;
            Material[] materials = renderer.sharedMaterials;

            for (int i = 0; i < materials.Length; i++)
            {
                Material material = materials[i];
                if (material == null) continue;

                string cleanMatName = StripInstanceSuffix(material.name);
                Texture2D texture = FindTextureExact(cleanMatName, searchInFolders);

                if (texture != null)
                {
                    Undo.RecordObject(material, "Auto Assign Texture");
                    if (material.HasProperty("_MainTex"))
                    {
                        material.SetTexture("_MainTex", texture);
                    }
                    if (material.HasProperty("_BaseMap"))
                    {
                        material.SetTexture("_BaseMap", texture);
                    }

                    EditorUtility.SetDirty(material);
                    assigned++;
                    Debug.Log($"Assigned: {texture.name} -> {material.name}");
                }
                else
                {
                    Debug.LogWarning($"Texture tidak ditemukan untuk material: {material.name}");
                }
            }
        }

        AssetDatabase.SaveAssets();
        Debug.Log($"Selesai. {assigned} texture berhasil di-assign.");
    }

    private string[] ResolveSearchFolders()
    {
        if (textureSearchFolder == null)
        {
            return null;
        }

        string path = AssetDatabase.GetAssetPath(textureSearchFolder);
        if (!string.IsNullOrEmpty(path) && AssetDatabase.IsValidFolder(path))
        {
            return new[] { path };
        }

        return null;
    }

    private static string StripInstanceSuffix(string materialName)
    {
        if (string.IsNullOrEmpty(materialName)) return string.Empty;
        const string suffix = " (Instance)";
        return materialName.EndsWith(suffix, StringComparison.Ordinal)
            ? materialName.Substring(0, materialName.Length - suffix.Length)
            : materialName;
    }

    private static Texture2D FindTextureExact(string materialName, string[] searchFolders)
    {
        if (string.IsNullOrWhiteSpace(materialName)) return null;

        string filter = $"{materialName} t:Texture2D";
        string[] guids = searchFolders != null
            ? AssetDatabase.FindAssets(filter, searchFolders)
            : AssetDatabase.FindAssets(filter);

        Texture2D fallbackMatch = null;

        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            string fileNameNoExt = Path.GetFileNameWithoutExtension(path);
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (tex == null) continue;

            if (string.Equals(fileNameNoExt, materialName, StringComparison.OrdinalIgnoreCase))
            {
                return tex;
            }

            if (fallbackMatch == null)
            {
                fallbackMatch = tex;
            }
        }

        return fallbackMatch;
    }
}
