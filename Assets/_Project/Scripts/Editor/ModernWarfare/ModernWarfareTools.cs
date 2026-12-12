using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Build.Reporting;
using UnityEngine;

[InitializeOnLoad]
public static class ModernWarfareTools
{
    public const string Folder = "Temp/ModernWarfare";
    static double next;
    static ModernWarfareTools() { EditorApplication.update += Poll; }
    // Batch Editor has no physical input devices. The installed Unity quickstart
    // also registers a sample input system, so provide a test-only idle keyboard.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void PrepareBatchInput()
    {
#if ENABLE_INPUT_SYSTEM
        if (Application.isBatchMode && UnityEngine.InputSystem.Keyboard.current == null)
            UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
#endif
    }
    [MenuItem("Tools/Modern Warfare/Run paid research and vehicle loop")]
    public static void VerifyLocalWork() { ModernWarfareSetup.Prepare(); ModernWorkSmoke.Begin(); }
    public static void VerifyAIRegression() { ModernWarfareChecks.Run(); ModernWorkSmoke.Begin(); }
    public static void CheckPostMerge()
    {
        ModernWarfareChecks.Run();
        ModernConstructionChecks.Run();
        NetworkingProtocolChecks.Run();
        System.IO.File.WriteAllText(Folder + "/network-checks.txt", "PASS: NetworkingProtocolChecks aggregate (identity/authority, seed, rejoin, world lifetime, incremental placement, shared placement, timing, catalog, neutral memory and terrain staging). Isolated fixtures; not a two-client acceptance.");
    }
    static void Poll()
    {
        if (EditorApplication.timeSinceStartup < next || EditorApplication.isCompiling) return;
        next = EditorApplication.timeSinceStartup + .5;
        string file = Folder + "/request.txt";
        if (!File.Exists(file)) return;
        string request = File.ReadAllText(file).Trim(); File.Delete(file);
        try
        {
            switch (request)
            {
                case "setup": ModernWarfareSetup.Prepare(); break;
                case "open": EditorSceneManager.OpenScene(ModernWarfareSetup.ScenePath); break;
                case "play": EditorApplication.EnterPlaymode(); break;
                case "stop": SessionState.SetBool("ModernWarfare.Smoke", false); SessionState.SetBool("ModernWarfare.WorkSmoke", false); SessionState.SetBool("ModernWarfare.AISmoke", false); EditorApplication.ExitPlaymode(); break;
                case "checks": ModernWarfareChecks.Run(); break;
                case "post-merge-checks": CheckPostMerge(); break;
                case "smoke": ModernWarfareSmoke.Begin(); break;
                case "build": Build(); break;
                case "build-low-memory": BuildLowMemory(); break;
                case "work-smoke": ModernWorkSmoke.Begin(); break;
                case "ai-smoke": ModernAISmoke.Begin(); break;
                case "network-checks": MultiplayerNetworkingChecks.Run(); break;
                case "model-prepare": ModernModelImport.Prepare(); break;
                case "model-apply": ModernModelImport.ApplyInstalledVisuals(); break;
                case "model-preview": ModernModelImport.RenderContactSheet(); break;
                case "model-smoke": ModernModelSmoke.Begin(); break;
                case "refresh": AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport); break;
                case "animation-build": ModernAnimationSetup.Build(); break;
                case "animation-checks": ModernAnimationChecks.Run(); break;
                case "animation-preview": ModernAnimationChecks.Preview(); break;
                case "animation-smoke": ModernModelSmoke.Begin(true); break;
                case "ui-art": ModernUIArtSetup.Generate(); break;
                case "ui-smoke": ModernModelSmoke.Begin(false, true); break;
                case "demo-tune": ModernDemoTuning.Apply(); break;
                case "camera-smoke": ModernModelSmoke.Begin(false, false, true); break;
            }
            File.WriteAllText(Folder + "/last-command.txt", request + " OK " + DateTime.UtcNow.ToString("O"));
            if (File.Exists(Folder + "/error.txt")) File.Delete(Folder + "/error.txt");
        }
        catch (Exception e) { File.WriteAllText(Folder + "/error.txt", e.ToString()); Debug.LogException(e); }
    }
    [MenuItem("Tools/Modern Warfare/4. Build Windows prototype")]
    public static void Build()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode before building.");
        Directory.CreateDirectory("Builds/ModernWarfare");
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
            scenes = new[] { ModernWarfareSetup.ScenePath }, locationPathName = "Builds/ModernWarfare/ModernWarfare.exe",
            target = BuildTarget.StandaloneWindows64, options = BuildOptions.Development
        });
        File.WriteAllText(Folder + "/build.txt", report.summary.result + "\nErrors: " + report.summary.totalErrors
            + "\nWarnings: " + report.summary.totalWarnings + "\nBytes: " + report.summary.totalSize);
        if (report.summary.result != BuildResult.Succeeded) throw new InvalidOperationException("Modern Warfare build failed.");
    }
    [MenuItem("Tools/Modern Warfare/Build Windows demo with lower compiler memory")]
    public static void BuildLowMemory()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode before building.");
        // Use Burst's installed editor settings serializer, then restore the exact
        // project configuration. One portable CPU target and fast compilation keep
        // the first demo export's compiler intermediates within this machine's disk budget.
        Type settingsType = null;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            settingsType = assembly.GetType("Unity.Burst.Editor.BurstPlatformAotSettings");
            if (settingsType != null) break;
        }
        if (settingsType == null) throw new InvalidOperationException("Installed Burst editor settings are unavailable.");
        var statics = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        var instance = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        object[] target = { (BuildTarget?)BuildTarget.StandaloneWindows64 };
        target[0] = settingsType.GetMethod("ResolveTarget", statics).Invoke(null, target);
        string path = (string)settingsType.GetMethod("GetPath", statics).Invoke(null, target);
        string previous = File.Exists(path) ? File.ReadAllText(path) : null;
        try
        {
            var settings = settingsType.GetMethod("GetOrCreateSettings", statics).Invoke(null, target);
            var cpus = settingsType.GetField("CpuTargetsX64", instance);
            cpus.SetValue(settings, Enum.Parse(cpus.FieldType, "SSE2"));
            var optimization = settingsType.GetField("OptimizeFor", instance);
            optimization.SetValue(settings, Enum.Parse(optimization.FieldType, "FastCompilation"));
            settingsType.GetMethod("Save", instance).Invoke(settings, target);
            Build();
        }
        finally
        {
            if (previous == null) { if (File.Exists(path)) File.Delete(path); }
            else File.WriteAllText(path, previous);
        }
    }
}
