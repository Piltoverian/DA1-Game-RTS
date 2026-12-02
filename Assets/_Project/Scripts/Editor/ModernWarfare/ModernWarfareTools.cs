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
                case "smoke": ModernWarfareSmoke.Begin(); break;
                case "build": Build(); break;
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
}
