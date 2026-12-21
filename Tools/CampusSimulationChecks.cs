// Copy into Assets/Editor in an isolated project, then execute CampusSimulationChecks.Run.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class CampusSimulationChecks
{
    private const string RunKey = "AR.POLSRI.SimulationChecks";
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
    private static IEnumerator steps;
    private static double nextStep;
    private static readonly List<string> results = new List<string>();
    private static readonly List<string> exceptions = new List<string>();

    static CampusSimulationChecks()
    {
        EditorApplication.update += Tick;
        Application.logMessageReceived += (message, stack, type) =>
        {
            if (SessionState.GetBool(RunKey, false) && type == LogType.Exception) exceptions.Add(message);
        };
    }

    public static void Run()
    {
        SessionState.SetBool(RunKey, true);
        SessionState.SetBool(CampusSimulationSession.SessionKey, true);
        SessionState.SetString(RunKey + ".started", DateTime.UtcNow.ToString("O"));
        EditorSceneManager.OpenScene("Assets/Scenes/AR.unity");
        if (!Application.isBatchMode)
        {
            if (!EditorApplication.ExecuteMenuItem("Tools/AR POLSRI/Simulasi Kampus"))
                throw new Exception("Simulation menu is not registered.");
            var game = EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
            game.Show();
            game.Focus();
        }
        EditorApplication.isPlaying = true;
    }

    private static void Tick()
    {
        if (!SessionState.GetBool(RunKey, false)) return;
        try
        {
            if ((DateTime.UtcNow - DateTime.Parse(SessionState.GetString(RunKey + ".started", ""))).TotalMinutes > 5)
                throw new TimeoutException("Simulation did not finish in five minutes.");
            if (!EditorApplication.isPlaying || CampusSimulationSession.Instance == null || EditorApplication.timeSinceStartup < nextStep) return;
            if (steps == null) steps = Validate();
            if (steps.MoveNext())
            {
                nextStep = EditorApplication.timeSinceStartup + (steps.Current is float delay ? delay : 0);
                return;
            }
            Check(exceptions.Count == 0, "No runtime exceptions: " + string.Join("; ", exceptions));
            Finish(0);
        }
        catch (Exception e)
        {
            results.Add("FAIL: " + e);
            Debug.LogException(e);
            Finish(1);
        }
    }

    private static void Finish(int exitCode)
    {
        SessionState.SetBool(RunKey, false);
        File.WriteAllLines(Path.Combine(Application.dataPath, "../simulation-check-results.txt"), results);
        EditorApplication.Exit(exitCode);
    }

    private static void Check(bool success, string name)
    {
        if (!success) throw new Exception(name);
        results.Add("PASS: " + name);
        Debug.Log("SIMULATION " + results.Last());
    }

    private static IEnumerator Validate()
    {
        yield return 2f;
        var s = CampusSimulationSession.Instance;
        Check(s.Mascots.Length == 14, "All 14 original scene mascots are available");
        Check(s.Mascots.All(m => s.Manager.ResolveCanonicalMascot(m) == m), "Every selectable object has its own canonical location");
        typeof(MascotGroundPlacement).GetField("floor", Fields).SetValue(s.Placement, 2);
        typeof(MascotGroundPlacement).GetField("indoor", Fields).SetValue(s.Placement, true);
        s.StartReview();
        Check((int)typeof(MascotGroundPlacement).GetField("floor", Fields).GetValue(s.Placement) == 1 &&
            !(bool)typeof(MascotGroundPlacement).GetField("indoor", Fields).GetValue(s.Placement),
            "Automatic review resets manual floor and indoor overrides");
        while (s.IsReviewRunning) yield return 0.1f;
        var rows = File.ReadAllLines(Path.Combine(s.LastReportPath, "hasil.csv")).Skip(1).ToArray();
        Check(rows.Length == 14, "Visual sweep produced 14 rows");
        for (int i = 0; i < rows.Length; i++)
        {
            // Read fixed trailing columns; names may contain commas.
            var columns = rows[i].Split(',').Reverse().ToArray();
            Check(columns[5] == "True" && columns[4] == "True" && int.Parse(columns[3]) > 0,
                s.Mascots[i].name + ": placed, active, with renderers inside the camera frustum");
            Check(columns[2] == "True", s.Mascots[i].name + ": animation advances");
            Check(columns[1] == "True", s.Mascots[i].name + ": activation preserves stored GPS");
            Check(File.Exists(Path.Combine(s.LastReportPath, columns[0])), s.Mascots[i].name + ": camera render saved");
            float reference = (float)typeof(DataMascot).GetField("referenceModelHeightMeters", Fields).GetValue(s.Mascots[i]);
            Check(Mathf.Abs(reference * s.Mascots[i].transform.TransformVector(Vector3.up).y - s.Mascots[i].targetHeightMeters) < 0.001f,
                s.Mascots[i].name + ": calibrated world height matches target");
        }

        s.SelectMascot(0); s.SetLocationScenario(30); yield return 0.3f;
        Check(!s.Placement.TryPlaceAtScreenCenter() && s.Placement.PlacementStatus.Contains("20 m"), "Destination 30 m away blocks placement");
        s.SetLocationScenario(2000); yield return 1.4f;
        Check(!CampusMapManager.Instance.IsInsideCampus(s.Gps.currentLatitude, s.Gps.currentLongitude), "Virtual GPS outside campus does not bypass the geofence");
        Check(!s.Placement.TryPlaceAtScreenCenter() && s.Mascots.All(m => !m.gameObject.activeSelf), "Outside-campus scenario keeps all models hidden");
        s.SetLocationScenario(10); s.Gps.mockSignalAvailable = false; yield return 0.2f;
        Check(!s.Placement.TryPlaceAtScreenCenter(), "Unavailable GPS blocks outdoor placement");
        s.SetLocationScenario(10); s.Gps.mockAccuracyMeters = 15; yield return 0.2f;
        Check(s.Gps.isGPSReady && !s.Placement.TryPlaceAtScreenCenter(), "GPS uncertainty 15 m exceeds the placement limit");
        s.SetLocationScenario(10); s.IsTracking = false; yield return 0.2f;
        Check(!s.Placement.TryPlaceAtScreenCenter(), "Missing camera tracking blocks placement");
        s.IsTracking = true; s.FloorDetected = false; yield return 0.2f;
        Check(!s.Placement.TryPlaceAtScreenCenter(), "An undetected floor cannot place a model");
        s.FloorDetected = true;
        s.SetCameraPose(new Vector3(0, 1.6f, 0), Quaternion.Euler(5, 0, 0));
        Check(!s.Placement.TryPlaceAtScreenCenter(), "A floor hit beyond four meters is rejected through the shared entry point");
        s.ResetCamera();
        Check(s.Placement.TryPlaceAtScreenCenter(), "Placement recovers when conditions become valid");
        var first = s.Mascots[0];
        yield return 0.2f;
        Check(s.Manager.ActiveMascot == first, "Placement registers the active model with ARManager");
        s.Manager.ClearNavigationTarget(); yield return 1.4f;
        Check(!first.gameObject.activeSelf && s.Manager.ActiveMascot == null && s.Placement.PendingMascot == null,
            "Cancellation hides the model and does not automatically request it again");

        s.SelectMascot(0); yield return 0.2f;
        Check(s.Placement.TryPlaceAtScreenCenter(), "Reselection after cancellation works");
        s.SelectMascot(1); yield return 0.2f;
        Check(!first.gameObject.activeSelf && s.Placement.PendingMascot == s.Mascots[1], "Changing destination clears the previously placed model");
        Check(s.Placement.TryPlaceAtScreenCenter(), "The new destination can be placed");
        s.IsTracking = false; yield return 0.2f;
        Check(s.Manager.ActiveMascot == null && !s.Mascots[1].gameObject.activeSelf, "Tracking loss clears both placement and manager state");
        s.IsTracking = true; yield return 0.2f;
        Check(s.Placement.TryPlaceAtScreenCenter(), "Tracking recovery allows explicit placement again");
        typeof(MascotGroundPlacement).GetField("floor", Fields).SetValue(s.Placement, 2);
        yield return 0.2f;
        Check(s.Manager.ActiveMascot == null && !s.Placement.TryPlaceAtScreenCenter(), "A different floor clears state and rejects a mismatched destination");
        typeof(MascotGroundPlacement).GetField("floor", Fields).SetValue(s.Placement, 1);

        s.SelectMascot(0); yield return 0.2f;
        bool perspectivePlaced = s.Placement.TryPlaceAtScreenCenter();
        string diagnostics = "";
        if (!perspectivePlaced)
        {
            s.TryGetFloor(s.SimulationCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f)), out Transform testFloor,
                out Vector3 testPoint, out float testDistance);
            diagnostics = " Status=" + s.Placement.PlacementStatus + "; pending=" + s.Placement.PendingMascot +
                "; placed=" + s.Placement.PlacedMascot + "; GPS=" + s.Gps.isGPSReady + "/" + s.Gps.horizontalAccuracy +
                "; targetDistance=" + s.Gps.CalculateDistanceToTarget(s.Mascots[0].latitude, s.Mascots[0].longitude) +
                "; camera=" + s.SimulationCamera.transform.position + "/" + s.SimulationCamera.transform.eulerAngles +
                "; floor=" + testFloor + "; hit=" + testPoint + "/" + testDistance;
        }
        Check(perspectivePlaced, "Perspective check has a placed mascot" + diagnostics);
        yield return 0.2f;
        var scale = first.transform.lossyScale;
        Vector3 modelPoint = first.transform.position + Vector3.up * 0.8f;
        s.SetCameraPose(new Vector3(0, 1.6f, 0), Quaternion.LookRotation(modelPoint - new Vector3(0, 1.6f, 0)));
        float near = ProjectedReferenceHeight(s, first);
        s.CaptureCamera(Path.Combine(s.LastReportPath, "perspektif-dekat.png"));
        s.SetCameraPose(new Vector3(0, 1.6f, -5), Quaternion.LookRotation(modelPoint - new Vector3(0, 1.6f, -5)));
        yield return 0.2f;
        float far = ProjectedReferenceHeight(s, first);
        s.CaptureCamera(Path.Combine(s.LastReportPath, "perspektif-jauh.png"));
        Check(far < near * 0.7f && (first.transform.lossyScale - scale).sqrMagnitude < 0.000001f,
            "Walking away shrinks the projected model while its world scale stays fixed");
        Check(s.Gps.CalculateDistanceToTarget(first.latitude, first.longitude) > 14,
            "Camera translation also moves the virtual GPS position");
        s.ResetCamera(); yield return 0.2f;
        var collider = first.GetComponentsInChildren<Collider>().First(c => c.enabled);
        var ray = new Ray(s.SimulationCamera.transform.position, collider.bounds.center - s.SimulationCamera.transform.position);
        Check(Physics.Raycast(ray, out RaycastHit hit) && hit.transform.IsChildOf(first.transform), "A camera ray can hit the original mascot collider");
        first.GetComponent<ObjectInteractable>().GetType().GetMethod("OnInteract", Fields).Invoke(first.GetComponent<ObjectInteractable>(), null);
        yield return 0.2f;
        var panel = (GameObject)typeof(InfoPanelUI).GetField("floatingCanvasObj", Fields).GetValue(InfoPanelUI.Instance);
        Check(panel != null && panel.activeInHierarchy, "The original interaction handler opens the profile panel");
        s.CaptureCamera(Path.Combine(s.LastReportPath, "profil.png"));
        ScreenCapture.CaptureScreenshot(Path.Combine(s.LastReportPath, "tampilan-game.png"));
        yield return 1f;
        if (!Application.isBatchMode)
            Check(File.Exists(Path.Combine(s.LastReportPath, "tampilan-game.png")), "Interactive Game view screenshot saved");
        s.Manager.ClearNavigationTarget();
        Check(!panel.activeSelf, "Cancelling placement closes its profile panel");
        File.WriteAllText(Path.Combine(Application.dataPath, "../simulation-report-path.txt"), s.LastReportPath);
    }

    private static float ProjectedReferenceHeight(CampusSimulationSession session, DataMascot model)
    {
        Vector3 point = model.transform.position;
        return Mathf.Abs(session.SimulationCamera.WorldToViewportPoint(point + Vector3.up * model.targetHeightMeters).y -
            session.SimulationCamera.WorldToViewportPoint(point).y);
    }

    public static void CompileAndroid()
    {
        var settings = new UnityEditor.Build.Player.ScriptCompilationSettings
        {
            target = BuildTarget.Android, group = BuildTargetGroup.Android
        };
        string output = Path.GetFullPath(Path.Combine(Application.dataPath, "../AndroidScriptValidation"));
        Directory.CreateDirectory(output);
        var compilation = UnityEditor.Build.Player.PlayerBuildInterface.CompilePlayerScripts(settings, output);
        string runtime = Path.Combine(output, "Assembly-CSharp.dll");
        bool success = compilation.assemblies != null && compilation.assemblies.Count > 0 && File.Exists(runtime);
        if (success)
        {
            var assembly = Assembly.Load(File.ReadAllBytes(runtime));
            success = assembly.GetType("CampusSimulationSession") == null && assembly.GetType("IMascotSimulationSurface") == null;
        }
        File.WriteAllText(Path.Combine(output, "result.txt"), success ? "Android player scripts compiled. Editor simulation types excluded." : "FAIL");
        EditorApplication.Exit(success ? 0 : 1);
    }

    public static void Integration()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        AuditFixIntegrationChecks.Run();
    }
}
