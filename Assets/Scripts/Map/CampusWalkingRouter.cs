using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

[Serializable]
public class CampusWalkGraphData
{
    public int version = 1;
    public string campusName;
    public float walkingSpeedMetersPerSecond = 1.35f;
    public List<CampusWalkNodeData> nodes = new List<CampusWalkNodeData>();
    public List<CampusWalkEdgeData> edges = new List<CampusWalkEdgeData>();
}

[Serializable]
public class CampusWalkNodeData
{
    public string id;
    public string label;
    public double lat;
    public double lon;
    public bool isJunction;
}

[Serializable]
public class CampusWalkEdgeData
{
    public string from;
    public string to;
    public bool bidirectional = true;
    public float weightMultiplier = 1f;
}

/// <summary>
/// Router jalur pejalan kaki luring berbasis graf jalur kampus POLSRI.
/// Otomatis menggunakan algoritma Dijkstra dan cadangan graf bawaan apabila berkas JSON belum dimuat.
/// </summary>
public class CampusWalkingRouter
{
    private const double DefaultWalkingSpeedMps = 1.35;

    private struct GraphEdge
    {
        public int targetIndex;
        public double costMeters;
    }

    private CampusWalkGraphData graphData;
    private readonly Dictionary<string, int> idToIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    private readonly List<List<GraphEdge>> adjacency = new List<List<GraphEdge>>();

    public CampusWalkingRouter()
    {
        ApplyGraphData(BuildBuiltInFallbackGraph());
    }

    public int NodeCount => graphData != null && graphData.nodes != null ? graphData.nodes.Count : 0;

    public IEnumerator LoadFromStreamingAssetsAsync()
    {
        string path = Path.Combine(Application.streamingAssetsPath, "campus_walkgraph.json");
        if (string.IsNullOrEmpty(path))
        {
            yield break;
        }

        string jsonText = null;
        if (path.Contains("://") || path.Contains(":///"))
        {
            using (UnityWebRequest uwr = UnityWebRequest.Get(path))
            {
                uwr.timeout = 4;
                yield return uwr.SendWebRequest();
                if (uwr.result == UnityWebRequest.Result.Success && uwr.downloadHandler != null)
                {
                    jsonText = uwr.downloadHandler.text;
                }
            }
        }
        else if (File.Exists(path))
        {
            try
            {
                jsonText = File.ReadAllText(path);
            }
            catch
            {
                jsonText = null;
            }
        }

        if (!string.IsNullOrEmpty(jsonText))
        {
            try
            {
                CampusWalkGraphData parsed = JsonUtility.FromJson<CampusWalkGraphData>(jsonText);
                if (parsed != null && parsed.nodes != null && parsed.nodes.Count > 0 && parsed.edges != null && parsed.edges.Count > 0)
                {
                    ApplyGraphData(parsed);
                }
            }
            catch
            {
            }
        }
    }

    public bool TryComputeWalkingRoute(
        GeoCoordinate start,
        GeoCoordinate destination,
        string targetIdOrLabel,
        out List<GeoCoordinate> waypoints,
        out double distanceMeters,
        out double durationSeconds)
    {
        waypoints = new List<GeoCoordinate>();
        distanceMeters = 0d;
        durationSeconds = 0d;

        if (!GeoNavigation.IsValid(start) || !GeoNavigation.IsValid(destination))
        {
            return false;
        }

        if (NodeCount < 2)
        {
            waypoints.Add(start);
            waypoints.Add(destination);
            distanceMeters = GeoNavigation.Distance(start, destination);
            durationSeconds = distanceMeters / GetWalkingSpeed();
            return true;
        }

        int startNodeIdx = FindNearestNodeIndex(start);
        int endNodeIdx = FindBestDestinationNodeIndex(destination, targetIdOrLabel);

        if (startNodeIdx < 0 || endNodeIdx < 0)
        {
            waypoints.Add(start);
            waypoints.Add(destination);
            distanceMeters = GeoNavigation.Distance(start, destination);
            durationSeconds = distanceMeters / GetWalkingSpeed();
            return true;
        }

        List<int> pathIndices = RunDijkstra(startNodeIdx, endNodeIdx);
        waypoints.Add(start);

        if (pathIndices.Count > 0)
        {
            for (int i = 0; i < pathIndices.Count; i++)
            {
                CampusWalkNodeData node = graphData.nodes[pathIndices[i]];
                GeoCoordinate nodeCoord = new GeoCoordinate(node.lat, node.lon);
                if (GeoNavigation.Distance(waypoints[waypoints.Count - 1], nodeCoord) > 2.5d)
                {
                    waypoints.Add(nodeCoord);
                }
            }
        }

        if (GeoNavigation.Distance(waypoints[waypoints.Count - 1], destination) > 2.0d)
        {
            waypoints.Add(destination);
        }

        if (waypoints.Count < 2)
        {
            waypoints.Clear();
            waypoints.Add(start);
            waypoints.Add(destination);
        }

        for (int i = 0; i < waypoints.Count - 1; i++)
        {
            distanceMeters += GeoNavigation.Distance(waypoints[i], waypoints[i + 1]);
        }

        durationSeconds = distanceMeters / GetWalkingSpeed();
        return true;
    }

    public static string FormatDistanceAndEta(double distanceMeters, double durationSeconds, bool isOfflineFallback)
    {
        if (!GeoNavigation.IsFinite(distanceMeters) || distanceMeters < 0d)
        {
            return string.Empty;
        }

        string distLabel = distanceMeters >= 1000d
            ? $"{distanceMeters / 1000d:F2} km"
            : $"{distanceMeters:F0} m";

        int minutes = durationSeconds > 0d ? Mathf.Max(1, Mathf.RoundToInt((float)(durationSeconds / 60d))) : 1;
        string etaLabel = durationSeconds < 45d ? "< 1 mnt" : $"~{minutes} mnt";
        string suffix = isOfflineFallback ? " (jalur kampus)" : " jalan kaki";

        return $"{distLabel} • {etaLabel}{suffix}";
    }

    private double GetWalkingSpeed()
    {
        return graphData != null && graphData.walkingSpeedMetersPerSecond > 0.4f
            ? graphData.walkingSpeedMetersPerSecond
            : DefaultWalkingSpeedMps;
    }

    private void ApplyGraphData(CampusWalkGraphData data)
    {
        graphData = data;
        idToIndex.Clear();
        adjacency.Clear();

        if (graphData == null || graphData.nodes == null)
        {
            return;
        }

        for (int i = 0; i < graphData.nodes.Count; i++)
        {
            CampusWalkNodeData node = graphData.nodes[i];
            adjacency.Add(new List<GraphEdge>());
            if (node != null && !string.IsNullOrEmpty(node.id) && !idToIndex.ContainsKey(node.id))
            {
                idToIndex[node.id] = i;
            }
        }

        if (graphData.edges == null)
        {
            return;
        }

        for (int i = 0; i < graphData.edges.Count; i++)
        {
            CampusWalkEdgeData edge = graphData.edges[i];
            if (edge == null || string.IsNullOrEmpty(edge.from) || string.IsNullOrEmpty(edge.to))
            {
                continue;
            }

            if (!idToIndex.TryGetValue(edge.from, out int u) || !idToIndex.TryGetValue(edge.to, out int v) || u == v)
            {
                continue;
            }

            CampusWalkNodeData nU = graphData.nodes[u];
            CampusWalkNodeData nV = graphData.nodes[v];
            double dist = GeoNavigation.Distance(new GeoCoordinate(nU.lat, nU.lon), new GeoCoordinate(nV.lat, nV.lon));
            double mult = edge.weightMultiplier > 0.1f ? edge.weightMultiplier : 1.0;
            double cost = Math.Max(1.0, dist * mult);

            adjacency[u].Add(new GraphEdge { targetIndex = v, costMeters = cost });
            if (edge.bidirectional)
            {
                adjacency[v].Add(new GraphEdge { targetIndex = u, costMeters = cost });
            }
        }
    }

    private int FindNearestNodeIndex(GeoCoordinate point)
    {
        int bestIdx = -1;
        double bestDist = double.MaxValue;

        for (int i = 0; i < graphData.nodes.Count; i++)
        {
            CampusWalkNodeData node = graphData.nodes[i];
            double d = GeoNavigation.Distance(point, new GeoCoordinate(node.lat, node.lon));
            if (d < bestDist)
            {
                bestDist = d;
                bestIdx = i;
            }
        }

        return bestIdx;
    }

    private int FindBestDestinationNodeIndex(GeoCoordinate destination, string targetIdOrLabel)
    {
        if (!string.IsNullOrWhiteSpace(targetIdOrLabel))
        {
            string trimmed = targetIdOrLabel.Trim();
            if (idToIndex.TryGetValue(trimmed, out int exactIdx))
            {
                return exactIdx;
            }
        }

        return FindNearestNodeIndex(destination);
    }

    private List<int> RunDijkstra(int startIdx, int endIdx)
    {
        int n = graphData.nodes.Count;
        double[] dist = new double[n];
        int[] prev = new int[n];
        bool[] visited = new bool[n];

        for (int i = 0; i < n; i++)
        {
            dist[i] = double.PositiveInfinity;
            prev[i] = -1;
        }

        dist[startIdx] = 0d;

        for (int iter = 0; iter < n; iter++)
        {
            int u = -1;
            double bestD = double.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                if (!visited[i] && dist[i] < bestD)
                {
                    bestD = dist[i];
                    u = i;
                }
            }

            if (u < 0 || u == endIdx || double.IsPositiveInfinity(bestD))
            {
                break;
            }

            visited[u] = true;
            List<GraphEdge> neighbors = adjacency[u];
            for (int e = 0; e < neighbors.Count; e++)
            {
                GraphEdge edge = neighbors[e];
                if (visited[edge.targetIndex])
                {
                    continue;
                }

                double alt = dist[u] + edge.costMeters;
                if (alt < dist[edge.targetIndex])
                {
                    dist[edge.targetIndex] = alt;
                    prev[edge.targetIndex] = u;
                }
            }
        }

        List<int> result = new List<int>();
        if (prev[endIdx] < 0 && startIdx != endIdx)
        {
            return result;
        }

        int curr = endIdx;
        while (curr >= 0)
        {
            result.Add(curr);
            if (curr == startIdx)
            {
                break;
            }
            curr = prev[curr];
        }

        result.Reverse();
        return result;
    }

    private static CampusWalkGraphData BuildBuiltInFallbackGraph()
    {
        CampusWalkGraphData data = new CampusWalkGraphData
        {
            version = 1,
            campusName = "Politeknik Negeri Sriwijaya (Bukit Besar)",
            walkingSpeedMetersPerSecond = 1.35f,
            nodes = new List<CampusWalkNodeData>
            {
                Node("ElektroLab", "Teknik Elektro (Lab)", -2.98348414317204, 104.73385744537629, false),
                Node("ElektroBengkel", "Teknik Elektro (Bengkel)", -2.9831509590148926, 104.73252277843434, false),
                Node("ADM", "Administrasi Bisnis (Gedung Utama)", -2.98313063381812, 104.73361173558298, false),
                Node("ADMCewek", "Administrasi Bisnis (Sisi Timur)", -2.98312436263329, 104.73379149183928, false),
                Node("KimiaBengkel", "Teknik Kimia (Bengkel)", -2.9822857506078, 104.7332335849229, false),
                Node("KimiaLab", "Teknik Kimia (Lab)", -2.98247906652839, 104.73441267628733, false),
                Node("TekkomBengkel", "Teknik Komputer (Bengkel)", -2.98217939343818, 104.73432206442453, false),
                Node("TekkomLab", "Teknik Komputer (Lab)", -2.98217604521741, 104.73427847852801, false),
                Node("AkuntansiCewek", "Akuntansi (Sisi Barat)", -2.9824211829832, 104.73403805770896, false),
                Node("AkuntansiCowok", "Akuntansi (Sisi Timur)", -2.98243066563868, 104.73423440309196, false),
                Node("SipilLab", "Teknik Sipil (Lab)", -2.98302333721112, 104.731863671203, false),
                Node("SipilBengkel", "Teknik Sipil (Bengkel)", -2.9825315563889, 104.73189125882814, false),
                Node("MesinBengkel", "Teknik Mesin (Bengkel)", -2.98217454573529, 104.7320525007986, false),
                Node("MesinLab", "Teknik Mesin (Lab)", -2.98237860331502, 104.73346094799086, false),

                Node("j_west_south", "Simpang Barat Selatan", -2.983080, 104.732150, true),
                Node("j_west_mid", "Simpang Barat Tengah", -2.982530, 104.732120, true),
                Node("j_west_north", "Simpang Barat Utara", -2.982220, 104.732120, true),
                Node("j_north_spine", "Koridor Utara Tengah", -2.982330, 104.732920, true),
                Node("j_center_north", "Koridor Mesin-Kimia", -2.982360, 104.733520, true),
                Node("j_center_plaza", "Lapangan Pusat Kampus", -2.982760, 104.733480, true),
                Node("j_south_corridor", "Koridor Selatan Utama", -2.983240, 104.733080, true),
                Node("j_south_adm", "Gerbang ADM & Elektro", -2.983220, 104.733730, true),
                Node("j_east_spine", "Koridor Akuntansi Timur", -2.982450, 104.734140, true),
                Node("j_northeast", "Simpang Timur Utara", -2.982210, 104.734220, true)
            },
            edges = new List<CampusWalkEdgeData>
            {
                Edge("SipilLab", "j_west_south"),
                Edge("ElektroBengkel", "j_west_south"),
                Edge("ElektroBengkel", "j_south_corridor"),
                Edge("j_west_south", "j_west_mid"),
                Edge("SipilBengkel", "j_west_mid"),
                Edge("j_west_mid", "j_west_north"),
                Edge("MesinBengkel", "j_west_north"),
                Edge("j_west_north", "j_north_spine"),
                Edge("j_west_mid", "j_north_spine", 1.05f),
                Edge("KimiaBengkel", "j_north_spine"),
                Edge("KimiaBengkel", "j_center_north"),
                Edge("MesinLab", "j_center_north"),
                Edge("j_north_spine", "j_center_plaza"),
                Edge("j_center_north", "j_center_plaza"),
                Edge("j_center_north", "j_east_spine"),
                Edge("j_center_plaza", "j_east_spine"),
                Edge("j_center_plaza", "j_south_corridor"),
                Edge("j_center_plaza", "j_south_adm"),
                Edge("j_south_corridor", "j_south_adm"),
                Edge("ADM", "j_south_adm"),
                Edge("ADM", "ADMCewek"),
                Edge("ADMCewek", "j_south_adm"),
                Edge("ElektroLab", "j_south_adm"),
                Edge("AkuntansiCewek", "j_east_spine"),
                Edge("AkuntansiCowok", "j_east_spine"),
                Edge("KimiaLab", "j_east_spine"),
                Edge("j_east_spine", "j_northeast"),
                Edge("j_east_spine", "j_south_adm", 1.05f),
                Edge("TekkomLab", "j_northeast"),
                Edge("TekkomBengkel", "j_northeast"),
                Edge("TekkomLab", "TekkomBengkel")
            }
        };
        return data;
    }

    private static CampusWalkNodeData Node(string id, string label, double lat, double lon, bool isJunction)
    {
        return new CampusWalkNodeData
        {
            id = id,
            label = label,
            lat = lat,
            lon = lon,
            isJunction = isJunction
        };
    }

    private static CampusWalkEdgeData Edge(string from, string to, float weight = 1f)
    {
        return new CampusWalkEdgeData
        {
            from = from,
            to = to,
            bidirectional = true,
            weightMultiplier = weight
        };
    }
}
