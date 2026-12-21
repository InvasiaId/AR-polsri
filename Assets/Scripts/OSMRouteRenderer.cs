using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Komponen UI Canvas khusus untuk menggambar garis rute polyline (seperti jalur navigasi Google Maps/Gojek).
/// Otomatis mendukung Masking di dalam Viewport Minimap tanpa perlu library eksternal.
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
public class OSMRouteRenderer : MaskableGraphic
{
    [Header("Pengaturan Garis Rute")]
    [Tooltip("Ketebalan garis rute dalam pixel UI")]
    public float lineWidth = 8f;

    [Tooltip("Warna garis rute (Warna biru navigasi cerah)")]
    public Color routeColor = new Color(0.12f, 0.55f, 1f, 0.98f);

    private const int MaxMeshVertices = 60000;
    private readonly List<Vector2> points = new List<Vector2>();

    protected override void Awake()
    {
        base.Awake();
        color = routeColor;
        raycastTarget = false; // Tidak menghalangi klik touch
    }

    private static bool IsFinite(Vector2 v)
    {
        return !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
               !float.IsNaN(v.y) && !float.IsInfinity(v.y);
    }

    /// <summary>
    /// Memperbarui daftar titik koordinat pixel rute dan me-render ulang garis.
    /// </summary>
    public void SetPoints(List<Vector2> newPoints)
    {
        points.Clear();
        if (newPoints != null && newPoints.Count >= 2)
        {
            Vector2? lastValid = null;
            for (int i = 0; i < newPoints.Count; i++)
            {
                Vector2 candidate = newPoints[i];
                if (!IsFinite(candidate)) continue;

                if (points.Count == 0 || Vector2.Distance(candidate, points[points.Count - 1]) > 0.5f)
                {
                    points.Add(candidate);
                }
                lastValid = candidate;
            }

            if (lastValid.HasValue && points.Count > 0 &&
                Vector2.Distance(points[points.Count - 1], lastValid.Value) > 0.01f)
            {
                points.Add(lastValid.Value);
            }
        }
        color = routeColor;
        SetVerticesDirty();
    }

    /// <summary>
    /// Menghapus garis rute dari layar.
    /// </summary>
    public void ClearRoute()
    {
        points.Clear();
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();

        if (points == null || points.Count < 2)
            return;

        color = routeColor;
        float parentScale = transform.parent != null ? Mathf.Max(0.25f, Mathf.Abs(transform.parent.localScale.x)) : 1f;
        float halfWidth = Mathf.Max(0.5f, (lineWidth * 0.5f) / parentScale);
        int vertIndex = 0;

        AddRoundCap(vh, points[0], halfWidth, ref vertIndex);

        for (int i = 0; i < points.Count - 1; i++)
        {
            if (vertIndex + 20 > MaxMeshVertices) break;

            Vector2 p1 = points[i];
            Vector2 p2 = points[i + 1];
            if (!IsFinite(p1) || !IsFinite(p2)) continue;

            Vector2 delta = p2 - p1;
            if (delta.sqrMagnitude < 0.0001f) continue;

            Vector2 dir = delta.normalized;
            Vector2 normal = new Vector2(-dir.y, dir.x) * halfWidth;

            vh.AddVert(CreateVertex(p1 - normal, new Vector2(0f, 0f)));
            vh.AddVert(CreateVertex(p1 + normal, new Vector2(0f, 1f)));
            vh.AddVert(CreateVertex(p2 + normal, new Vector2(1f, 1f)));
            vh.AddVert(CreateVertex(p2 - normal, new Vector2(1f, 0f)));

            vh.AddTriangle(vertIndex, vertIndex + 1, vertIndex + 2);
            vh.AddTriangle(vertIndex + 2, vertIndex + 3, vertIndex);
            vertIndex += 4;

            AddRoundCap(vh, p2, halfWidth, ref vertIndex);
        }
    }

    private UIVertex CreateVertex(Vector2 pos, Vector2 uv)
    {
        UIVertex v = UIVertex.simpleVert;
        v.color = color;
        v.position = pos;
        v.uv0 = uv;
        return v;
    }

    private void AddRoundCap(VertexHelper vh, Vector2 center, float radius, ref int vertIndex)
    {
        const int steps = 8;
        if (vertIndex + steps + 2 > MaxMeshVertices) return;

        int centerIdx = vertIndex;
        vh.AddVert(CreateVertex(center, new Vector2(0.5f, 0.5f)));
        vertIndex++;

        for (int s = 0; s < steps; s++)
        {
            float angle = (float)s / steps * Mathf.PI * 2f;
            Vector2 offset = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
            vh.AddVert(CreateVertex(center + offset, new Vector2(0.5f, 0.5f)));
            vertIndex++;
        }

        for (int s = 0; s < steps; s++)
        {
            int next = (s + 1) % steps;
            vh.AddTriangle(centerIdx, centerIdx + 1 + s, centerIdx + 1 + next);
        }
    }
}
