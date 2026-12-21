using UnityEngine;

/// <summary>
/// Menampilkan indikator reticle cincin di permukaan lantai AR saat pengguna mengarahkan kamera
/// untuk memilih titik penempatan maskot.
/// </summary>
public class PlacementReticleController : MonoBehaviour
{
    private const int TextureSize = 64;

    [SerializeField] private float reticleDiameterMeters = 0.55f;
    [SerializeField] private float heightOffset = 0.012f;
    [SerializeField] private Color readyColor = new Color(0.06f, 0.85f, 0.55f, 0.92f);
    [SerializeField] private Color warningColor = new Color(0.98f, 0.72f, 0.12f, 0.9f);

    private GameObject reticleObject;
    private MeshRenderer reticleRenderer;
    private Material reticleMaterial;
    private Texture2D reticleTexture;
    private Mesh reticleMesh;
    private Vector3 smoothedPos;
    private Quaternion smoothedRot = Quaternion.identity;
    private bool hasPose;

    private void Awake()
    {
        EnsureReticleVisual();
        Hide();
    }

    public void ShowAt(Vector3 worldPos, Quaternion worldRot, bool isReady)
    {
        EnsureReticleVisual();
        if (reticleObject == null)
        {
            return;
        }

        Vector3 targetPos = worldPos + Vector3.up * heightOffset;
        if (!hasPose || !reticleObject.activeSelf)
        {
            smoothedPos = targetPos;
            smoothedRot = worldRot;
            hasPose = true;
        }
        else
        {
            float t = 1f - Mathf.Exp(-14f * Time.deltaTime);
            smoothedPos = Vector3.Lerp(smoothedPos, targetPos, t);
            smoothedRot = Quaternion.Slerp(smoothedRot, worldRot, t);
        }

        reticleObject.transform.position = smoothedPos;
        reticleObject.transform.rotation = smoothedRot;

        float pulse = 1f + 0.05f * Mathf.Sin(Time.time * 4.2f);
        float size = reticleDiameterMeters * pulse;
        reticleObject.transform.localScale = new Vector3(size, 1f, size);

        if (reticleMaterial != null)
        {
            reticleMaterial.color = isReady ? readyColor : warningColor;
        }

        if (!reticleObject.activeSelf)
        {
            reticleObject.SetActive(true);
        }
    }

    public void Hide()
    {
        hasPose = false;
        if (reticleObject != null && reticleObject.activeSelf)
        {
            reticleObject.SetActive(false);
        }
    }

    private void EnsureReticleVisual()
    {
        if (reticleObject != null)
        {
            return;
        }

        reticleTexture = CreateReticleTexture();
        reticleMesh = CreateHorizontalQuadMesh();

        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null)
        {
            shader = Shader.Find("Unlit/Transparent");
        }
        if (shader == null)
        {
            shader = Shader.Find("Standard");
        }

        reticleMaterial = new Material(shader)
        {
            name = "PlacementReticleMat",
            mainTexture = reticleTexture,
            color = readyColor
        };

        reticleObject = new GameObject("ARPlacementReticle");
        reticleObject.layer = 2; // Ignore Raycast

        MeshFilter filter = reticleObject.AddComponent<MeshFilter>();
        filter.sharedMesh = reticleMesh;

        reticleRenderer = reticleObject.AddComponent<MeshRenderer>();
        reticleRenderer.sharedMaterial = reticleMaterial;
        reticleRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        reticleRenderer.receiveShadows = false;
    }

    private static Texture2D CreateReticleTexture()
    {
        Texture2D tex = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false)
        {
            name = "PlacementReticleTex",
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
                float r = Mathf.Sqrt(dx * dx + dy * dy);

                // Cincin luar + titik pusat
                float outerRing = Mathf.Clamp01(1f - Mathf.Abs(r - 0.82f) / 0.11f);
                float innerDot = Mathf.Clamp01(1f - Mathf.Max(0f, r - 0.12f) / 0.08f) * 0.85f;
                float alpha = Mathf.Clamp01(Mathf.Max(outerRing, innerDot));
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
            name = "PlacementReticleQuad"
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
        if (reticleObject != null)
        {
            Destroy(reticleObject);
            reticleObject = null;
        }

        if (reticleMaterial != null)
        {
            Destroy(reticleMaterial);
            reticleMaterial = null;
        }

        if (reticleTexture != null)
        {
            Destroy(reticleTexture);
            reticleTexture = null;
        }

        if (reticleMesh != null)
        {
            Destroy(reticleMesh);
            reticleMesh = null;
        }
    }
}
