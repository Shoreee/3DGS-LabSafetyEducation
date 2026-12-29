using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Gaussians.ThreeD;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;

public static class BuildLabRoom
{
    const BuildTargetGroup Group = BuildTargetGroup.Standalone;
    const BuildTarget Target = BuildTarget.StandaloneWindows64;
    const string ScenePath = "Assets/Scenes/Workshop.unity";
    [Serializable] class Outline { public List<WorkshopLevel.Ring> walkArea; }

    [MenuItem("工坊/打开工坊一楼")]
    public static void OpenWorkshop()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Prepare();
        EditorSceneManager.OpenScene(ScenePath);
        var level=UnityEngine.Object.FindObjectOfType<WorkshopLevel>();
        ActiveEditorTracker.sharedTracker.isLocked=false;
        Selection.activeGameObject=level.gameObject;
        EditorGUIUtility.PingObject(level.gameObject);
        Debug.Log("已打开隐患标定 · "+level.displayName);
        var view = SceneView.lastActiveSceneView;
        if (view) view.LookAt(new Vector3(-1.15f,1.4f,.22f),Quaternion.Euler(15,96,0),4);
    }

    public static void Prepare()
    {
        ConfigureOpenXR();
        if (!File.Exists(ScenePath)) MakeScene();
        if (!EditorBuildSettings.scenes.Any(s=>s.path==ScenePath && s.enabled))
            EditorBuildSettings.scenes = new[]{new EditorBuildSettingsScene(ScenePath,true)}
                .Concat(EditorBuildSettings.scenes.Where(s=>s.path!=ScenePath)).ToArray();
    }

    [MenuItem("工坊/构建 Windows 串流版本")]

    public static void Build()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Prepare();
        string OutputFolder = Path.Combine("Build", "Workshop-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(OutputFolder);
        var report = BuildPipeline.BuildPlayer(EditorBuildSettings.scenes.Where(s=>s.enabled).Select(s=>s.path).ToArray(), Path.Combine(OutputFolder, "LabWalk.exe"), Target, BuildOptions.None);
        bool shaderError=report.steps.SelectMany(step=>step.messages)
            .Any(m=>m.content!=null && m.content.IndexOf("Shader error in",StringComparison.OrdinalIgnoreCase)>=0);
        if (shaderError) throw new InvalidOperationException("Windows shader compilation failed");
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            throw new InvalidOperationException($"Windows player build failed: {report.summary.result}");
    }

    static void ConfigureOpenXR()
    {
        PlayerSettings.companyName = "JewelleryLab";
        PlayerSettings.productName = "Lab Walk PCVR";
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, "cn.jewellerylab.labwalk.pcvr");
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
        PlayerSettings.SetUseDefaultGraphicsAPIs(Target, false);
        PlayerSettings.SetGraphicsAPIs(Target, new[] { GraphicsDeviceType.Direct3D12 });
        PlayerSettings.colorSpace = ColorSpace.Linear;
        PlayerSettings.runInBackground = true;
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        QualitySettings.vSyncCount = 0;
        QualitySettings.antiAliasing = 0;

        string key = XRGeneralSettings.k_SettingsKey;
        if (!EditorBuildSettings.TryGetConfigObject<XRGeneralSettingsPerBuildTarget>(key, out var perTarget))
        {
            perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
            AssetDatabase.CreateAsset(perTarget, "Assets/XRSettings.asset");
            EditorBuildSettings.AddConfigObject(key, perTarget, true);
        }
        if (!perTarget.HasSettingsForBuildTarget(Group)) perTarget.CreateDefaultSettingsForBuildTarget(Group);
        if (!perTarget.HasManagerSettingsForBuildTarget(Group)) perTarget.CreateDefaultManagerSettingsForBuildTarget(Group);
        var xr = perTarget.SettingsForBuildTarget(Group);
        xr.InitManagerOnStart = true;
        if (!XRPackageMetadataStore.AssignLoader(xr.Manager, "UnityEngine.XR.OpenXR.OpenXRLoader", Group))
            throw new InvalidOperationException("Could not configure OpenXR loader");
        FeatureHelpers.RefreshFeatures(Group);
        var settings = OpenXRSettings.GetSettingsForBuildTargetGroup(Group);
        if (!settings) throw new InvalidOperationException("Could not find OpenXR settings");
        settings.renderMode = OpenXRSettings.RenderMode.MultiPass;
        var touch = FeatureHelpers.GetFeatureWithIdForBuildTarget(Group, OculusTouchControllerProfile.featureId);
        if (!touch) throw new InvalidOperationException("Could not find OpenXR Touch controller profile");
        touch.enabled = true;
        var mr = FeatureHelpers.GetFeatureWithIdForBuildTarget(Group, WorkshopPassthrough.Id);
        if (!mr) throw new InvalidOperationException("Missing workshop OpenXR feature");
        mr.enabled=true;
        EditorUtility.SetDirty(mr);
        foreach (var asset in new UnityEngine.Object[] { perTarget, xr, xr.Manager, settings, touch })
            EditorUtility.SetDirty(asset);
        AssetDatabase.SaveAssets();
    }

    static void MakeScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        var origin = new GameObject("OpenXR origin");
        var head = new GameObject("Head");
        head.transform.SetParent(origin.transform, false);
        head.tag = "MainCamera";
        var camera = head.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(.035f, .035f, .035f, 1f);
        camera.nearClipPlane = .05f;
        camera.farClipPlane = 150;
        camera.allowHDR = camera.allowMSAA = false;
        head.AddComponent<AudioListener>();
        head.AddComponent<GaussianSplat3DBuiltinSettings>().m_OpaqueSourceColorResolve = true;

        var room = new GameObject("Laboratory");
        room.transform.SetPositionAndRotation(Vector3.up * -LabRoom.FloorModelZ, Quaternion.Euler(90, 0, 0));
        room.transform.localScale = new Vector3(1, 1, -1);
        var group = room.AddComponent<GaussiansGroup>();
        group.SuspendRendering = true;
        group.m_ProjectionMode = GaussianSplat3DRenderer.ProjectionMode.Standard;
        group.m_RenderPath = GaussianSplat3DRenderer.RenderPath.CompositeTexture;
        group.m_CompactionThreshold = 0;
        group.m_SortPrecision = GaussianSplat3DRenderer.SortPrecision.Bits32;
        var assets = OriginalModelAssets.Load();
        var parts = new GaussianSplat3DRenderer[assets.Length];
        for (int i = 0; i < assets.Length; ++i)
        {
            var bank = new GameObject($"Gaussian bank {i}");
            bank.transform.SetParent(room.transform, false);
            var renderer = bank.AddComponent<GaussianSplat3DRenderer>();
            renderer.enabled = true;
            renderer.m_Asset = assets[i];
            renderer.m_SHOrder = 3;
            renderer.m_MinimumSplatDistance = 0;
            renderer.m_MinimumSplatRadiusPixels = 0;
            renderer.m_CacheStaticCovariance = true;
            renderer.m_SpatialClusterBounds = AssetDatabase.LoadAssetAtPath<TextAsset>($"{OriginalModelAssets.Folder}/Lab-{i:D2}-clusters.bytes");
            group.AddMember(renderer);
            parts[i] = renderer;
        }
        var player = origin.AddComponent<LabRoom>();
        player.level = room.AddComponent<WorkshopLevel>();
        var outline=JsonUtility.FromJson<Outline>(File.ReadAllText("Assets/Editor/WorkshopFootprint.json"));
        player.level.walkArea=outline.walkArea;
        player.meshScanShader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Shaders/WorkshopMeshScan.shader");
        player.origin = origin.transform;
        player.head = head.transform;
        player.room = room.transform;
        player.parts = parts;
        player.model = group;
        player.guide = CreateGuide(head.transform, camera);
        EditorSceneManager.SaveScene(scene, ScenePath);

        AssetDatabase.SaveAssets();
    }

    static Text CreateGuide(Transform head, Camera camera)
    {
        var guide = new GameObject("Guide", typeof(Canvas));
        guide.transform.SetParent(head, false);
        guide.transform.localPosition = new Vector3(0, 0, 1.4f);
        guide.transform.localScale = Vector3.one * .001f;
        var canvas = guide.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = camera;
        guide.GetComponent<RectTransform>().sizeDelta = new Vector2(800, 400);
        var textObject = new GameObject("Instructions", typeof(Text));
        textObject.transform.SetParent(guide.transform, false);
        var text = textObject.GetComponent<Text>();
        text.rectTransform.sizeDelta = new Vector2(800, 400);
        text.font = AssetDatabase.LoadAssetAtPath<Font>("Assets/Fonts/NotoSansCJKSC.otf");
        text.fontSize = 42;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = Color.white;
        return text;
    }
}
