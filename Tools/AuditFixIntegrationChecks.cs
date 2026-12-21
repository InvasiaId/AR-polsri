using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

// Executed in an isolated Unity project against the compiled production assembly.
public static class AuditFixIntegrationChecks
{
    private static int checks;
    private static readonly List<GameObject> objects = new List<GameObject>();
    private const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static void Check(bool passed, string name)
    {
        if (!passed) throw new Exception("FAIL: " + name);
        checks++;
        Debug.Log("AUDIT PASS: " + name);
    }

    private static object Call(object target, string method, params object[] args) =>
        target.GetType().GetMethod(method, InstanceFlags).Invoke(target, args);

    private static GameObject Make(string name, params Type[] components)
    {
        var obj = new GameObject(name, components);
        objects.Add(obj);
        return obj;
    }

    public static void Run()
    {
        int exitCode = 1;
        try
        {
            var gps = Make("GPS", typeof(GPSManager)).GetComponent<GPSManager>();
            if (GPSManager.Instance != gps) Call(gps, "Awake");
            Call(gps, "ProcessCompassSample", 180f, -1f, 1d, 10f, 1f / 60);
            Check(!gps.hasCompassHeading, "Invalid compass sample cannot promote readiness");
            Call(gps, "ProcessCompassSample", 180f, 5f, 2d, 10f, 1f / 60);
            Check(gps.hasCompassHeading && gps.trueHeading == 180f, "First south heading is seeded before AR can consume it");
            Call(gps, "ProcessCompassSample", 0f, 5f, 3d, 16f, 1f / 60);
            Check(gps.trueHeading == 0f, "Reacquired north heading is seeded immediately");
            Call(gps, "ProcessCompassSample", 90f, 5f, 4d, 16.1f, 0.1f);
            Check(gps.trueHeading > 0f && gps.trueHeading < 90f, "Following valid samples retain smoothing");
            Call(gps, "ProcessCompassSample", 90f, 5f, 4d, 22f, 0.1f);
            Check(!gps.hasCompassHeading, "Cached compass sample cannot revive expired readiness");

            var a = Make("Building A", typeof(DataMascot)).GetComponent<DataMascot>();
            a.mascotId = "A"; a.latitude = -2.9822; a.longitude = 104.7343;
            var alias = Make("Alias A", typeof(DataMascot)).GetComponent<DataMascot>();
            alias.mascotId = "ALIAS_A"; alias.latitude = a.latitude; alias.longitude = a.longitude;
            var b = Make("Building B", typeof(DataMascot)).GetComponent<DataMascot>();
            b.mascotId = "B"; b.latitude = -2.983; b.longitude = 104.733;
            a.gameObject.SetActive(false); alias.gameObject.SetActive(false); b.gameObject.SetActive(false);
            var ar = Make("AR", typeof(ARManager)).GetComponent<ARManager>();
            if (ARManager.Instance != ar) Call(ar, "Awake");
            var map = Make("Minimap", typeof(RectTransform), typeof(Image), typeof(OSMMinimapManager)).GetComponent<OSMMinimapManager>();
            map.makeMinimapCircular = false;
            if (OSMMinimapManager.Instance != map) Call(map, "Awake");
            var bridge = Make("Bridge", typeof(AndroidBridge)).GetComponent<AndroidBridge>();
            if (AndroidBridge.Instance != bridge) Call(bridge, "Awake");
            gps.isGPSReady = false; // Targets must synchronize even before the first usable GPS fix.
            int targetEvents = 0;
            map.OnNavigationTargetChanged += _ => targetEvents++;
            bridge.SetTargetMascotFromAndroid("ALIAS_A");
            DataMascot canonicalA = ar.ResolveCanonicalMascot(alias);
            Check(ar.CurrentTarget == canonicalA && map.CurrentTarget == canonicalA,
                "Host alias selects the same canonical target before AR.Start subscription");
            Call(ar, "Start");
            Check(ar.CurrentTarget == canonicalA && map.CurrentTarget == canonicalA,
                "AR.Start preserves an earlier host selection");
            map.SetNavigationTarget(b);
            Check(map.CurrentTarget == b && ar.CurrentTarget == b, "Map selection propagates to AR");
            bridge.SetTargetMascotFromAndroid("A");
            Check(map.CurrentTarget == canonicalA && ar.CurrentTarget == canonicalA,
                "Host selection replaces an existing different map target");
            int previousEvents = targetEvents;
            map.SetNavigationTarget(alias);
            Check(targetEvents == previousEvents && map.CurrentTarget == canonicalA,
                "Reselecting a canonical alias does not restart routing or recurse");
            bridge.SetTargetMascotFromAndroid("DOES_NOT_EXIST");
            Check(map.CurrentTarget == canonicalA && ar.CurrentTarget == canonicalA,
                "Unknown host ID does not replace the current target");
            bridge.SetTargetMascotFromAndroid("");
            Check(map.CurrentTarget == null && ar.CurrentTarget == null,
                "Empty host selection cancels both map and AR targets");
            Check((bool)typeof(OSMMinimapManager).GetField("navigationCancelled", InstanceFlags).GetValue(map),
                "Host cancellation also prevents automatic nearest-target selection");
            gps.isGPSReady = true;
            map.RequestRouteUpdate();
            Check(map.CurrentTarget == null && ar.CurrentTarget == null,
                "A route refresh after host cancellation cannot select a nearest target");

            var camera = Make("Main Camera", typeof(Camera)); camera.tag = "MainCamera";
            gps.useMockLocation = false; gps.isGPSReady = true;
            Call(ar, "SpawnMascotAtCoordinate", canonicalA);
            Check(!canonicalA.gameObject.activeSelf && ar.ActiveMascot == null,
                "Direct spawn entry point rejects an unavailable compass");
            Call(gps, "ProcessCompassSample", 90f, 5f, 5d, 23f, 1f / 60);
            gps.isGPSReady = false;
            Call(ar, "SpawnMascotAtCoordinate", canonicalA);
            Check(!canonicalA.gameObject.activeSelf && ar.ActiveMascot == null,
                "Direct spawn entry point rejects an unavailable GPS fix");
            gps.currentLatitude = canonicalA.latitude;
            gps.currentLongitude = canonicalA.longitude - 0.0001;
            gps.isGPSReady = true;
            ar.snapToDetectedGround = false;
            Call(ar, "SpawnMascotAtCoordinate", canonicalA);
            var placement = ar.GetComponent<MascotGroundPlacement>();
            Check(placement != null && !canonicalA.gameObject.activeSelf,
                "Native AR leaves the maskot hidden until the user confirms a floor hit");

            CheckMascotPlacement(ar, gps, placement, canonicalA);
            ar.StopAllCoroutines();

            var canvas = Make("Canvas", typeof(Canvas)).GetComponent<Canvas>();
            var picker = Make("Picker", typeof(NavigationPickerUI)).GetComponent<NavigationPickerUI>();
            if (NavigationPickerUI.Instance != picker) Call(picker, "Awake");
            picker.targetCanvas = canvas;
            picker.OpenDestinationModal();
            Check(picker.IsModalOpen, "Real destination modal can open for Back test");
            map.transform.SetParent(canvas.transform, false);
            map.ExpandMap();
            Check(map.IsExpanded, "Real expanded map can open for Back test");
            Make("TopBar", typeof(TopBarUIManager));
            int exits = 0;
            Application.LogCallback log = (message, stack, kind) =>
            {
                if (message == "[TopBarUIManager] Kembali ke aplikasi Android Host...") exits++;
            };
            Application.logMessageReceived += log;
            try
            {
                bridge.HandleBackAction();
                Check(!map.IsExpanded && picker.IsModalOpen && exits == 0, "First Back only minimizes the map");
                bridge.HandleBackAction();
                Check(!picker.IsModalOpen && exits == 0, "Second Back only closes the destination modal");
                bridge.HandleBackAction();
                Check(exits == 1, "Back without overlays reaches the exit path exactly once");
            }
            finally { Application.logMessageReceived -= log; }

            var image = Make("Tile", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            var tile = GeoNavigation.ToTile(a.latitude, a.longitude, map.zoomLevel);
            var download = (IEnumerator)Call(map, "LoadTileRoutine", (int)tile.x, (int)tile.y, image, 0);
            try
            {
                Check(download.MoveNext(), "Production tile loader creates a real web request");
                var operation = download.Current as UnityWebRequestAsyncOperation;
                Check(operation != null && operation.webRequest.certificateHandler == null,
                    "Production tile request retains platform TLS validation");
                operation.webRequest.Abort();
            }
            finally { (download as IDisposable)?.Dispose(); }
            File.WriteAllText(Path.Combine(Application.dataPath, "../audit-fix-results.txt"),
                "All " + checks + " Unity integration checks passed.");
            Debug.Log("AUDIT RESULT: All " + checks + " Unity integration checks passed.");
            exitCode = 0;
        }
        catch (Exception e) { Debug.LogException(e); }
        finally
        {
            for (int i = objects.Count - 1; i >= 0; i--)
                if (objects[i] != null) UnityEngine.Object.DestroyImmediate(objects[i]);
            EditorApplication.Exit(exitCode);
        }
    }

    private static void CheckMascotPlacement(ARManager ar, GPSManager gps, MascotGroundPlacement placement, DataMascot mascot)
    {
        var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
        objects.Add(body);
        body.transform.SetParent(mascot.transform, false);
        body.transform.localPosition = new Vector3(0f, 0.375f, 0f);
        body.transform.localScale = new Vector3(0.5f, 1.25f, 0.5f);
        body.GetComponent<Renderer>().bounds = new Bounds(Vector3.zero, new Vector3(1f, 4f, 1f));

        var model = new SerializedObject(mascot);
        var height = model.FindProperty("referenceModelHeightMeters");
        var floor = model.FindProperty("referenceModelFloorY");
        if (height != null && floor != null)
        {
            height.floatValue = 1.25f;
            floor.floatValue = -0.25f;
            model.ApplyModifiedPropertiesWithoutUndo();
        }

        gps.useMockLocation = true;
        Call(ar, "SpawnMascotAtCoordinate", mascot);
        Check(mascot.gameObject.activeSelf && ar.ActiveMascot == mascot,
            "The simulation path can still show a mascot immediately");
        Check(Mathf.Abs(BodyHeight(body.transform) - 1.6f) < 0.001f,
            "Simulation scales the visible model to 1.60 m using its reference height");
        Check(Mathf.Abs(FootY(body.transform) + ar.heightBelowCamera) < 0.001f,
            "Simulation places the calibrated sole at its ground height");

        mascot.gameObject.SetActive(false);
        var plane = Make("Tracked floor").transform;
        plane.localScale = Vector3.one * 2f;
        placement.Request(mascot);
        Call(placement, "PlaceOnPlane", plane, Vector3.forward * 4.01f, 4.01f);
        Check(!mascot.gameObject.activeSelf && mascot.transform.parent != plane,
            "A floor hit beyond 4 m is rejected before the model moves");
        Call(placement, "PlaceOnPlane", plane, Vector3.forward * 4f, 4f);
        Check(mascot.gameObject.activeSelf && mascot.transform.parent == plane,
            "A floor hit at 4 m places the model on the tracked floor");
        Check(Mathf.Abs(BodyHeight(body.transform) - 1.6f) < 0.001f,
            "A scaled AR parent does not change the calibrated world height");
        Check(Mathf.Abs(FootY(body.transform)) < 0.001f,
            "The model rests on the floor despite an oversized renderer bounds");

        mascot.gameObject.SetActive(false);
        var otherPlane = Make("Replacement floor").transform;
        otherPlane.localScale = Vector3.one * 0.5f;
        placement.Request(mascot);
        Call(placement, "PlaceOnPlane", otherPlane, new Vector3(0f, 0.5f, 2f), 2.062f);
        Check(mascot.gameObject.activeSelf && Mathf.Abs(BodyHeight(body.transform) - 1.6f) < 0.001f,
            "Repeated placement under another plane does not accumulate scale changes");
        Check(Mathf.Abs(FootY(body.transform) - 0.5f) < 0.001f,
            "Repeated placement lands on the new floor height");
    }

    private static float BodyHeight(Transform body) =>
        body.TransformPoint(Vector3.up * 0.5f).y - FootY(body);

    private static float FootY(Transform body) =>
        body.TransformPoint(Vector3.down * 0.5f).y;
}
