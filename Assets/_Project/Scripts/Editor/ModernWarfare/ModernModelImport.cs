using System;
using System.IO;
using System.Linq;
using System.Text;
using ModernWarfare;
using UnityEditor;
using UnityEngine;

// Model-only installation: gameplay roots and definition GUIDs remain in place.
public static class ModernModelImport
{
    public const string Art = "Assets/_Project/Art/ModernWarfare";
    public static readonly string[] Ids = { "Person", "Rifle", "AntiTank", "MedicBackpack", "ResearchBackpack", "Shovel", "LightVehicle", "Tank", "Headquarters", "Depot", "Barracks", "Laboratory", "Workshop", "Medical", "Tent", "Turret", "CrystalMine" };
    static readonly float[] Sizes = { 1.8f, .85f, 1.1f, .45f, .5f, .65f, 4.5f, 7, 16, 7, 12, 10, 15, 10, 8, 3, 4 };
    static string Model(string id) => Art + "/Models/" + id + "/Model.fbx";
    static string Visual(string id) => Art + "/Visuals/" + id + ".prefab";
    static bool Building(string id) => Array.IndexOf(Ids, id) >= 8 && id != "CrystalMine";

    [MenuItem("Tools/Modern Warfare/Models/1. Import and audit Meshy models")]
    public static void Prepare()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode before installing visuals.");
        Directory.CreateDirectory(Art + "/Materials"); Directory.CreateDirectory(Art + "/Visuals");
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        var report = new StringBuilder("# Meshy model inventory\n\nImported from the user's Downloads. Triangle counts are imported mesh metadata.\n\n| Asset | Triangles | Meshes | Skinned bones | Animation clips | Source bounds |\n|---|---:|---:|---:|---:|---|\n");
        for (int i = 0; i < Ids.Length; i++)
        {
            string id = Ids[i], path = Model(id);
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (!importer) throw new InvalidOperationException("Missing FBX: " + path);
            importer.importCameras = false; importer.importLights = false; importer.addCollider = false;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.SaveAndReimport();
            string texturePath = Art + "/Models/" + id + "/BaseColor.png";
            var textureImporter = (TextureImporter)AssetImporter.GetAtPath(texturePath);
            textureImporter.sRGBTexture = true; textureImporter.mipmapEnabled = true;
            textureImporter.alphaSource = TextureImporterAlphaSource.None; textureImporter.maxTextureSize = 2048;
            textureImporter.textureCompression = TextureImporterCompression.Compressed; textureImporter.SaveAndReimport();
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var meshes = model.GetComponentsInChildren<MeshFilter>(true).Select(f => f.sharedMesh)
                .Concat(model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(r => r.sharedMesh)).Where(m => m).Distinct().ToArray();
            long triangles = meshes.Sum(m => Enumerable.Range(0, m.subMeshCount).Sum(s => (long)m.GetIndexCount(s) / 3));
            int bones = model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Sum(r => r.bones.Length);
            var clips = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview__")).ToArray();
            var sourceBounds = BoundsOf(model);
            report.AppendLine($"| {id} | {triangles} | {meshes.Length} | {bones} | {clips.Length} | {sourceBounds.size} |");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(Art + "/Materials/" + id + ".mat");
            if (!mat)
            {
                mat = Building(id) ? new Material(AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Art/Materials/BarracksReveal.mat"))
                    : new Material(Shader.Find("Universal Render Pipeline/Lit"));
                mat.name = id; AssetDatabase.CreateAsset(mat, Art + "/Materials/" + id + ".mat");
            }
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath));
            mat.SetTextureScale("_BaseMap", Vector2.one); mat.SetTextureOffset("_BaseMap", Vector2.zero);
            mat.SetColor("_BaseColor", Color.white); mat.SetFloat("_Smoothness", .2f); mat.SetFloat("_Metallic", 0);
            if (mat.HasProperty("_RevealHeight")) mat.SetFloat("_RevealHeight", 10000);
            mat.enableInstancing = true; EditorUtility.SetDirty(mat);
            // Auditing source FBX files must preserve generated animation visuals.
            var installed = AssetDatabase.LoadAssetAtPath<GameObject>(Visual(id));
            if (installed && installed.GetComponent<ModernMotionBoundsAuthoring>()) continue;
            var wrapper = new GameObject("Visual_" + id);
            try
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(model); instance.transform.SetParent(wrapper.transform, false);
                if (id == "LightVehicle" || id == "Tank" || id == "Rifle" || id == "AntiTank")
                    instance.transform.localRotation = Quaternion.Euler(0, -90, 0) * instance.transform.localRotation;
                foreach (var r in instance.GetComponentsInChildren<Renderer>(true)) r.sharedMaterials = Enumerable.Repeat(mat, r.sharedMaterials.Length).ToArray();
                foreach (var animator in instance.GetComponentsInChildren<Animator>(true)) { animator.applyRootMotion = false; animator.enabled = clips.Length > 0; }
                var bounds = BoundsOf(wrapper);
                float extent = id == "Person" || id.EndsWith("Backpack") ? bounds.size.y
                    : i < 6 ? Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z)) : Mathf.Max(bounds.size.x, bounds.size.z);
                if (extent <= .0001f) throw new InvalidOperationException("Empty model bounds: " + id);
                instance.transform.localScale *= Sizes[i] / extent;
                bounds = BoundsOf(wrapper);
                instance.transform.localPosition -= new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
                PrefabUtility.SaveAsPrefabAsset(wrapper, Visual(id));
            }
            finally { UnityEngine.Object.DestroyImmediate(wrapper); }
        }
        AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
        Directory.CreateDirectory("Docs/Validation"); File.WriteAllText("Docs/Validation/ModernWarfare-model-inventory.md", report.ToString());
        File.WriteAllText("Temp/ModernWarfare/models-prepared.txt", "PASS: 17 model/texture visual prefabs prepared; inspect inventory for rig/animation availability.");
    }

    public static Bounds BoundsOf(GameObject root)
    {
        bool found = false; Bounds result = default;
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
        { if (!found) { result = renderer.bounds; found = true; } else result.Encapsulate(renderer.bounds); }
        if (!found) throw new InvalidOperationException("No renderers: " + root.name);
        return result;
    }

    public static void ValidateInstalled()
    {
        int count = 0;
        foreach (string id in Ids.Where(id => Array.IndexOf(Ids, id) == 0 || Array.IndexOf(Ids, id) >= 6))
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Data/ModernWarfare/Prefabs/" + id + ".prefab");
            var visual = root ? root.transform.Find("Installed Visual") : null;
            if (!visual || visual.GetComponentsInChildren<Renderer>(true).Length == 0 || !root.GetComponent<Collider>())
                throw new InvalidOperationException("Incomplete visual installation: " + id);
            var bounds = ModelSnapSource.CaptureVisualBounds(root, new Bounds(Vector3.zero, Vector3.one));
            if (bounds.size.y <= 0 || bounds.min.y < -.01f) throw new InvalidOperationException("Visual is below ground: " + id);
            if (id == "Person" && (!root.GetComponent<UnitAuthoring>() || !root.GetComponent<MovementAgentAuthoring>())) throw new InvalidOperationException("Person gameplay root lost.");
            if ((id == "LightVehicle" || id == "Tank") && !root.GetComponent<ModernVehicleAuthoring>()) throw new InvalidOperationException("Vehicle gameplay root lost.");
            if (Building(id) && !root.GetComponent<BuildingAuthoring>()) throw new InvalidOperationException("Building gameplay root lost.");
            var selectable = root.GetComponent<SelectableObject>();
            if (selectable && !selectable.visualGameObject)
            {
                string baseline = "Docs/Validation/ModelIntegrationBackup/" + id + ".prefab.txt";
                if (!File.Exists(baseline) || !File.ReadAllText(baseline).Contains("visualGameObject: {fileID: 0}"))
                    throw new InvalidOperationException("Selection binding lost: " + id);
            }
            foreach (var r in visual.GetComponentsInChildren<Renderer>(true))
                if (r.sharedMaterials.Any(m => !m || !m.shader || !m.GetTexture("_BaseMap"))) throw new InvalidOperationException("Untextured visual: " + id);
            count++;
        }
        File.WriteAllText("Docs/Validation/ModernWarfare-model-validation.txt", $"PASS: {count} installed gameplay prefab visuals, textures, ground alignment, root authoring and selection references.");
    }

    [MenuItem("Tools/Modern Warfare/Models/2. Apply installed model visuals")]
    public static void ApplyInstalledVisuals()
    {
        if (!File.Exists(Visual("Person"))) return;
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode before replacing visuals.");
        var report = new StringBuilder("# Installed Meshy visuals\n\nGameplay root GUIDs, ownership/profession/production data, navigation footprint and selection bindings are preserved. Root collider heights are fitted to the new visual.\n\n");
        foreach (string id in Ids.Where(id => Array.IndexOf(Ids, id) == 0 || Array.IndexOf(Ids, id) >= 6))
        {
            string path = "Assets/_Project/Data/ModernWarfare/Prefabs/" + id + ".prefab";
            if (!File.Exists(path)) throw new InvalidOperationException("Missing gameplay prefab: " + path);
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var previous = root.transform.Find("Installed Visual"); if (previous) UnityEngine.Object.DestroyImmediate(previous.gameObject);
                var selection = root.GetComponent<SelectableObject>(); var selected = root.GetComponent<SelectedAuthoring>();
                foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (renderer.GetComponentInParent<HealthBarAuthoring>() || renderer is SpriteRenderer
                        || selection && selection.visualGameObject && renderer.transform.IsChildOf(selection.visualGameObject.transform)
                        || selected && selected.visualGameObject && renderer.transform.IsChildOf(selected.visualGameObject.transform)) continue;
                    // Remove only the renderer component. Leaving a disabled legacy
                    // renderer would let fog presentation accidentally reveal it again.
                    UnityEngine.Object.DestroyImmediate(renderer);
                }
                foreach (var animator in root.GetComponentsInChildren<Animator>(true)) animator.enabled = false;
                var visual = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Visual(id)), root.scene);
                visual.name = "Installed Visual"; visual.transform.SetParent(root.transform, false);
                if (visual.GetComponentInChildren<ModernMotionPartAuthoring>(true))
                {
                    var motion = root.GetComponent<ModernMotionRootAuthoring>() ?? root.AddComponent<ModernMotionRootAuthoring>();
                    motion.Kind = id == "Person" ? MotionRootKind.Person : id == "LightVehicle" ? MotionRootKind.LightVehicle : id == "Tank" ? MotionRootKind.Tank : MotionRootKind.Defense;
                }
                var collider = root.GetComponent<Collider>();
                float side = collider is BoxCollider box ? Mathf.Max(box.size.x, box.size.z)
                    : collider is CapsuleCollider capsule ? capsule.radius * 2 : collider is SphereCollider sphere ? sphere.radius * 2 : 1;
                var bounds = ModelSnapSource.CaptureVisualBounds(visual, new Bounds(Vector3.zero, Vector3.one));
                visual.transform.localScale *= side / Mathf.Max(bounds.size.x, bounds.size.z);
                // The prefab contents root may have a non-unit scale; measure in its local space.
                var localBounds = ModelSnapSource.CaptureVisualBounds(root, new Bounds(Vector3.zero, Vector3.one));
                float height = localBounds.max.y;
                if (collider is BoxCollider b) { var size = b.size; size.y = height; b.size = size; b.center = new Vector3(0, height * .5f, 0); }
                if (collider is CapsuleCollider c) { c.height = Mathf.Max(height, c.radius * 2); c.center = new Vector3(0, c.height * .5f, 0); }
                var person = root.GetComponent<ModernEntityAuthoring>();
                if (person) { person.Model = visual.transform; person.SelectionCollider = collider; if (person.HealthBar) person.HealthBar.localPosition = new Vector3(0, height + .5f, 0); }
                var vehicle = root.GetComponent<ModernVehicleAuthoring>();
                if (vehicle)
                {
                    vehicle.Model = visual.transform; vehicle.SelectionCollider = collider;
                    if (vehicle.HealthBar) vehicle.HealthBar.localPosition = new Vector3(0, height + .5f, 0);
                    if (vehicle.Entry) vehicle.Entry.localPosition = Vector3.right * side * .75f;
                    if (vehicle.Exit) vehicle.Exit.localPosition = Vector3.left * side * .75f;
                }
                var muzzle = person ? person.Muzzle : vehicle ? vehicle.Muzzle : null;
                if (muzzle) muzzle.localPosition = new Vector3(0, height * .65f, side * .45f);
                var animatedBounds = visual.GetComponent<ModernMotionBoundsAuthoring>();
                if (muzzle && animatedBounds && animatedBounds.HasMuzzle)
                    muzzle.position = visual.transform.TransformPoint(animatedBounds.Muzzle);
                PrefabUtility.SaveAsPrefabAsset(root, path);
                report.AppendLine($"- {id}: visual installed; local bounds {localBounds.size}; root collider and functional anchor references retained.");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
        AssetDatabase.SaveAssets(); File.WriteAllText("Docs/Validation/ModernWarfare-model-installation.md", report.ToString());
        File.WriteAllText("Temp/ModernWarfare/models-installed.txt", "PASS: 12 gameplay prefabs use installed Meshy visuals; five equipment/accessory visual prefabs are available separately.");
    }

    [MenuItem("Tools/Modern Warfare/Models/3. Render model contact sheet")]
    public static void RenderContactSheet()
    {
        const int tile = 256, columns = 4;
        var atlas = new Texture2D(columns * tile, ((Ids.Length + columns - 1) / columns) * tile, TextureFormat.RGB24, false);
        for (int i = 0; i < Ids.Length; i++)
        {
            var preview = new PreviewRenderUtility();
            try
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Visual(Ids[i])));
                preview.AddSingleGO(instance); var bounds = BoundsOf(instance);
                float distance = bounds.size.magnitude * 2;
                preview.camera.transform.position = bounds.center + new Vector3(1, .7f, 1).normalized * distance;
                preview.camera.transform.LookAt(bounds.center); preview.camera.nearClipPlane = .01f; preview.camera.farClipPlane = distance * 5 + 20;
                preview.camera.fieldOfView = 35; preview.camera.backgroundColor = new Color(.17f, .19f, .22f); preview.camera.clearFlags = CameraClearFlags.SolidColor;
                preview.lights[0].intensity = 1.4f; preview.lights[0].transform.rotation = Quaternion.Euler(40, 30, 0);
                preview.lights[1].intensity = .6f;
                preview.BeginPreview(new Rect(0, 0, tile, tile), GUIStyle.none); preview.Render(true);
                var texture = preview.EndPreview(); var old = RenderTexture.active;
                var render = RenderTexture.GetTemporary(tile, tile); Graphics.Blit(texture, render); RenderTexture.active = render;
                atlas.ReadPixels(new Rect(0, 0, tile, tile), i % columns * tile, (atlas.height / tile - 1 - i / columns) * tile);
                RenderTexture.active = old; RenderTexture.ReleaseTemporary(render);
            }
            finally { preview.Cleanup(); }
        }
        atlas.Apply(); File.WriteAllBytes("Docs/Validation/ModernWarfare-models.png", atlas.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(atlas);
    }
}
