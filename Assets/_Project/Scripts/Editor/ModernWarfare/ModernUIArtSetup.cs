using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModernWarfare;
using UnityEditor;
using UnityEngine;

public static class ModernUIArtSetup
{
    public const string Folder = ModernModelImport.Art + "/UI";
    static readonly string[] Roles = { "Recruit", "Combat", "Medic", "Research", "AntiTankPerson" };
    [MenuItem("Tools/Modern Warfare/UI/Generate and apply model icons")]
    public static void Generate()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode first.");
        Directory.CreateDirectory(Folder + "/Resources"); AssetDatabase.Refresh();
        var entries = new List<ModernUIIcons.Entry>();
        foreach (string id in Roles.Concat(ModernModelImport.Ids.Where(id => id != "Person")))
        {
            Render(id);
            string path = Folder + "/" + id + ".png"; AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite; importer.spriteImportMode = SpriteImportMode.Single;
            importer.mipmapEnabled = false; importer.alphaIsTransparency = false; importer.maxTextureSize = 512;
            importer.textureCompression = TextureImporterCompression.Uncompressed; importer.SaveAndReimport();
            entries.Add(new ModernUIIcons.Entry { Id = id, Sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path) });
        }
        string catalogPath = Folder + "/Resources/ModernUIIcons.asset";
        var catalog = AssetDatabase.LoadAssetAtPath<ModernUIIcons>(catalogPath);
        if (!catalog) { catalog = ScriptableObject.CreateInstance<ModernUIIcons>(); AssetDatabase.CreateAsset(catalog, catalogPath); }
        catalog.Entries = entries.ToArray(); catalog.Registry = AssetDatabase.LoadAssetAtPath<GameDataRegistry>(ModernWarfareSetup.Folder + "/Registry.asset"); EditorUtility.SetDirty(catalog); AssetDatabase.SaveAssets();
        Apply(); ContactSheet(entries);
    }
    public static void Apply()
    {
        var catalog = AssetDatabase.LoadAssetAtPath<ModernUIIcons>(Folder + "/Resources/ModernUIIcons.asset");
        if (!catalog) return;
        Sprite Icon(string id) => catalog.Entries.First(e => e.Id == id).Sprite;
        foreach (var pair in new[] { ("Recruit", "Recruit"), ("LightVehicle", "LightVehicle"), ("Tank", "Tank"), ("Headquarters", "Headquarters"), ("Depot", "Depot"), ("Barracks", "Barracks"), ("Laboratory", "Laboratory"), ("Workshop", "Workshop"), ("Medical", "Medical"), ("Tent", "Tent"), ("Turret", "Turret") })
        {
            var basis = AssetDatabase.LoadAssetAtPath<BasedSO>(ModernWarfareSetup.Folder + "/" + pair.Item1 + "Base.asset");
            basis.Icon = Icon(pair.Item2); EditorUtility.SetDirty(basis);
        }
        var job = AssetDatabase.LoadAssetAtPath<Train>(ModernWarfareSetup.Folder + "/RecruitJob.asset");
        job.Icon = Icon("Recruit"); EditorUtility.SetDirty(job);
        foreach (var faction in new[] { "Mechanized", "Expeditionary" })
        {
            var civ = AssetDatabase.LoadAssetAtPath<CivDef>(ModernWarfareSetup.Folder + "/" + faction + ".asset");
            civ.Icon = Icon(faction == "Mechanized" ? "Tank" : "Tent"); EditorUtility.SetDirty(civ);
        }
        AssetDatabase.SaveAssets();
        var report = "PASS: " + catalog.Entries.Length + " model-rendered UI sprites; 11 Modern Warfare definition portraits, recruit job and both faction icons assigned. Recruit icon does not reference the legacy Worker zombie.\n";
        if (catalog.Entries.Any(e => !e.Sprite)) throw new InvalidOperationException("Missing UI sprite.");
        if (AssetDatabase.GetAssetPath(job.Icon) != Folder + "/Recruit.png") throw new InvalidOperationException("Recruit job portrait is not the new soldier.");
        File.WriteAllText("Docs/Validation/ModernWarfare-ui-art.txt", report);
    }
    static void Render(string id)
    {
        bool person = Roles.Contains(id); string model = person ? "Person" : id;
        var preview = new PreviewRenderUtility();
        try
        {
            var root = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(ModernModelImport.Art + "/Visuals/" + model + ".prefab"));
            preview.AddSingleGO(root);
            var p = new Person { Profession = id == "AntiTankPerson" ? Profession.Combat : person ? (Profession)Enum.Parse(typeof(Profession), id) : Profession.Recruit, AntiTank = id == "AntiTankPerson" };
            foreach (var part in root.GetComponentsInChildren<ModernMotionPartAuthoring>())
            {
                var lib = part.Library; var pose = person && p.Profession == Profession.Combat ? MotionPose.Attack : MotionPose.Idle;
                int frame = lib.Frame(pose, .02f);
                if (!ModernMotionSystem.VisiblePart(lib.Kind, p, person) || lib.Kind == MotionPartKind.Flash || lib.Kind == MotionPartKind.Tool) frame = 0;
                part.GetComponent<MeshFilter>().sharedMesh = lib.Frames[frame];
            }
            var bounds = ModernModelImport.BoundsOf(root);
            var focus = person ? new Vector3(0, 1.38f, 0) : bounds.center;
            float distance = person ? 1.9f : bounds.size.magnitude * 1.6f;
            preview.camera.transform.position = focus + new Vector3(.75f, person ? .12f : .65f, 1).normalized * distance;
            preview.camera.transform.LookAt(focus); preview.camera.fieldOfView = 35; preview.camera.nearClipPlane = .01f; preview.camera.farClipPlane = distance * 5 + 20;
            preview.camera.backgroundColor = new Color(.065f, .10f, .14f); preview.camera.clearFlags = CameraClearFlags.SolidColor;
            preview.lights[0].intensity = 2.3f; preview.lights[0].transform.rotation = Quaternion.Euler(30, 155, 0);
            preview.lights[1].intensity = 1.3f; preview.lights[1].transform.rotation = Quaternion.Euler(30, -30, 0);
            preview.BeginPreview(new Rect(0, 0, 512, 512), GUIStyle.none); preview.Render(true); var rendered = preview.EndPreview();
            var previous = RenderTexture.active; var target = RenderTexture.GetTemporary(512, 512); var image = new Texture2D(512, 512, TextureFormat.RGB24, false);
            try
            {
                Graphics.Blit(rendered, target); RenderTexture.active = target; image.ReadPixels(new Rect(0, 0, 512, 512), 0, 0);
                var accent = person ? new Color(.35f, .72f, .72f) : new Color(.55f, .62f, .42f);
                for (int x = 0; x < 512; x++) for (int y = 0; y < 4; y++) { image.SetPixel(x, y, accent); image.SetPixel(x, 511 - y, accent); }
                if (person) Badge(image, id);
                image.Apply(); File.WriteAllBytes(Folder + "/" + id + ".png", image.EncodeToPNG());
            }
            finally { RenderTexture.active = previous; RenderTexture.ReleaseTemporary(target); UnityEngine.Object.DestroyImmediate(image); }
        }
        finally { preview.Cleanup(); }
    }
    static void Badge(Texture2D image, string id)
    {
        var color = id == "Medic" ? new Color(.15f, .60f, .42f) : id == "Research" ? new Color(.20f, .46f, .75f) : id == "Recruit" ? new Color(.45f, .52f, .32f) : new Color(.65f, .43f, .20f);
        for (int x = 406; x < 500; x++) for (int y = 12; y < 106; y++) image.SetPixel(x, y, color);
        void Line(int ax, int ay, int bx, int by)
        {
            int steps = Math.Max(Math.Abs(bx - ax), Math.Abs(by - ay));
            for (int i = 0; i <= steps; i++)
            {
                int x = Mathf.RoundToInt(Mathf.Lerp(ax, bx, i / (float)Math.Max(1, steps))), y = Mathf.RoundToInt(Mathf.Lerp(ay, by, i / (float)Math.Max(1, steps)));
                for (int dx = -3; dx <= 3; dx++) for (int dy = -3; dy <= 3; dy++) image.SetPixel(x + dx, y + dy, Color.white);
            }
        }
        if (id == "Medic") { Line(453, 30, 453, 88); Line(425, 59, 481, 59); }
        else if (id == "Research")
        {
            Line(440, 88, 466, 88); Line(445, 86, 445, 66); Line(461, 86, 461, 66);
            Line(445, 66, 428, 32); Line(461, 66, 478, 32); Line(428, 32, 478, 32); Line(435, 46, 471, 46);
        }
        else if (id == "AntiTankPerson")
        {
            for (int i = 0; i < 60; i++) { float a = i * Mathf.PI * 2 / 60, b = (i + 1) * Mathf.PI * 2 / 60; Line(453 + Mathf.RoundToInt(Mathf.Cos(a) * 23), 59 + Mathf.RoundToInt(Mathf.Sin(a) * 23), 453 + Mathf.RoundToInt(Mathf.Cos(b) * 23), 59 + Mathf.RoundToInt(Mathf.Sin(b) * 23)); }
            Line(418, 59, 438, 59); Line(468, 59, 488, 59); Line(453, 24, 453, 44); Line(453, 74, 453, 94);
        }
        else { Line(427, 65, 453, 81); Line(453, 81, 479, 65); if (id == "Combat") { Line(427, 44, 453, 60); Line(453, 60, 479, 44); } }
    }
    static void ContactSheet(List<ModernUIIcons.Entry> entries)
    {
        const int tile = 160, cols = 5; int rows = (entries.Count + cols - 1) / cols;
        var atlas = new Texture2D(tile * cols, tile * rows, TextureFormat.RGB24, false);
        for (int i = 0; i < entries.Count; i++)
        {
            var source = new Texture2D(2, 2); source.LoadImage(File.ReadAllBytes(Folder + "/" + entries[i].Id + ".png"));
            for (int y = 0; y < tile; y++) for (int x = 0; x < tile; x++) atlas.SetPixel(i % cols * tile + x, (rows - 1 - i / cols) * tile + y, source.GetPixelBilinear((x + .5f) / tile, (y + .5f) / tile));
            UnityEngine.Object.DestroyImmediate(source);
        }
        atlas.Apply(); File.WriteAllBytes("Docs/Validation/ModernWarfare-ui-icons.png", atlas.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(atlas);
    }
}
