using UnityEngine;

/// <summary>
/// Membuat bayangan kontak radial prosedural di bawah kaki maskot agar maskot terasa
/// menapak nyata pada lantai AR meski bayangan directional dimatikan demi performa.
/// </summary>
public class MascotBlobShadow : MonoBehaviour
{
    private const int TextureSize = 32;

    [SerializeField] private float verticalOffset = 0.014f;
    [SerializeField] private float baseOpacity = 0.42f;
    [SerializeField] private float minRadiusMeters = 0.4f;
    [SerializeField] private float maxRadiusMeters = 1.3f;

    private GameObject shadowObject;
    private MeshRenderer shadowRenderer;
    private Mesh shadowMesh;
    private Material shadowMaterial;
    private Texture2D shadowTexture;
    private float targetDiameter = 1.0f;
    private float currentGroundY;
    private bool hasGroundY;

    public static MascotBlobShadow AttachOrUpdate(DataMascot mascot, float? groundY = null)
    {
        if (mascot == null)
        {
            return null;
        }

        MascotBlobShadow shadow = mascot.GetComponent<MascotBlobShadow>();
        if (shadow == null)
        {
            shadow = mascot.gameObject.AddComponent<MascotBlobShadow>();
        }

        shadow.RecalculateFootprint();
        if (groundY.HasValue)
        {
            shadow.UpdateGroundHeight(groundY.Value);
        }

        return shadow;
    }

    private void Awake()
    {
        EnsureVisual();
        RecalculateFootprint();
    }

    private void OnEnable()
    {
        if (shadowObject != null)
        {
            shadowObject.SetActive(true);
        }
    }

    private void OnDisable()
    {
        if (shadowObject != null)
        {
            shadowObject.SetActive(false);
        }
    }

    private void LateUpdate()
    {
        if (shadowObject == null || !shadowObject.activeSelf)
        {
            return;
        }

        Vector3 mascotPos = transform.position;
        float floorY = hasGroundY ? currentGroundY : mascotPos.y;
        shadowObject.transform.position = new Vector3(mascotPos.x, floorY + verticalOffset, mascotPos.z);
        shadowObject.transform.rotation = Quaternion.identity;

        Vector3 parentScale = transform.lossyScale;
        float invX = Mathf.Abs(parentScale.x) > 0.0001f ? 1f / parentScale.x : 1f;
        float invZ = Mathf.Abs(parentScale.z) > 0.0001f ? 1f / parentScale.z : 1f;
        shadowObject.transform.localScale = new Vector3(targetDiameter * invX, 1f, targetDiameter * invZ);

        if (shadowMaterial != null)
        {
            float heightDelta = Mathf.Abs(mascotPos.y - floorY);
            float alphaFactor = Mathf.Clamp01(1f - (heightDelta * 0.45f));
            shadowMaterial.color = new Color(0f, 0f, 0f, baseOpacity * alphaFactor);
        }
    }

    public void UpdateGroundHeight(float groundY)
    {
        currentGroundY = groundY;
        hasGroundY = true;
    }

    public void RecalculateFootprint()
    {
        float radius = 0.55f;
        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
        Bounds combined = default;
        bool hasBounds = false;

        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null || (shadowRenderer != null && r == shadowRenderer))
            {
                continue;
            }

            if (!hasBounds)
            {
                combined = r.bounds;
                hasBounds = true;
            }
            else
            {
                combined.Encapsulate(r.bounds);
            }
        }

        if (hasBounds)
        {
            float xzExtent = Mathf.Max(combined.extents.x, combined.extents.z);
            radius = Mathf.Clamp(xzExtent * 1.15f, minRadiusMeters, maxRadiusMeters);
        }

        targetDiameter = radius * 2f;
    }

    private void EnsureVisual()
    {
        if (shadowObject != null)
        {
            return;
        }

        shadowTexture = CreateRadialShadowTexture();
        shadowMesh = CreateHorizontalQuadMesh();

        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null)
        {
            shader = Shader.Find("Unlit/Transparent");
        }
        if (shader == null)
        {
            shader = Shader.Find("Standard");
        }

        shadowMaterial = new Material(shader)
        {
            name = "MascotBlobShadowMat",
            mainTexture = shadowTexture,
            color = new Color(0f, 0f, 0f, baseOpacity)
        };

        shadowObject = new GameObject("BlobShadow");
        shadowObject.transform.SetParent(transform, false);
        shadowObject.layer = 2; // Ignore Raycast

        MeshFilter filter = shadowObject.AddComponent<MeshFilter>();
        filter.sharedMesh = shadowMesh;

        shadowRenderer = shadowObject.AddComponent<MeshRenderer>();
        shadowRenderer.sharedMaterial = shadowMaterial;
        shadowRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        shadowRenderer.receiveShadows = false;
    }

    private static Texture2D CreateRadialShadowTexture()
    {
        Texture2D tex = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false)
        {
            name = "MascotBlobShadowTex",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };

        Color[] pixels = new Color[TextureSize * TextureSize];
        float center = (TextureSize - 1) * 0.5f;

        for (int y = 0; y < TextureSize; y++)
        {
            for (int x = 0; x < TextureSize; x++)
            {
                float dx = (x - center) / center;
                float dy = (y - center) / center;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float falloff = Mathf.Clamp01(1f - dist);
                float alpha = falloff * falloff;
                pixels[y * TextureSize + x] = new Color(1f, 1f, 1f, alpha);
            }
        }

        tex.SetPixels(pixels);
        tex.Apply(false, true);
        return tex;
    }

    private static Mesh CreateHorizontalQuadMesh()
    {
        Mesh mesh = new Mesh
        {
            name = "MascotBlobShadowQuad"
        };

        mesh.vertices = new[]
        {
            new Vector3(-0.5f, 0f, -0.5f),
            new Vector3(0.5f, 0f, -0.5f),
            new Vector3(0.5f, 0f, 0.5f),
            new Vector3(-0.5f, 0f, 0.5f)
        };
        mesh.uv = new[]
        {
            new Vector2(0f, 0f),
            new Vector2(1f, 0f),
            new Vector2(1f, 1f),
            new Vector2(0f, 1f)
        };
        mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private void OnDestroy()
    {
        if (shadowObject != null)
        {
            Destroy(shadowObject);
            shadowObject = null;
        }

        if (shadowMaterial != null)
        {
            Destroy(shadowMaterial);
            shadowMaterial = null;
        }

        if (shadowTexture != null)
        {
            Destroy(shadowTexture);
            shadowTexture = null;
        }

        if (shadowMesh != null)
        {
            Destroy(shadowMesh);
            shadowMesh = null;
        }
    }
}
