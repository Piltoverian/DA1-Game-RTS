using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModernWarfare;
using UnityEditor;
using UnityEngine;

// Shared mesh-pose animation for the supplied unrigged prototype assets.
// Source FBX files are unchanged; generated poses are presentation assets only.
public static class ModernAnimationSetup
{
    public const string Folder = ModernModelImport.Art + "/Animation";
    static Mesh hidden;
    static readonly int[] Counts = { 8, 24, 8, 12, 12, 12, 12, 20 };
    static readonly float[] Seconds = { 2.5f, 1, .22f, 1.2f, .9f, 1.8f, 2.4f, .85f };
    static Material Mat(string id) => AssetDatabase.LoadAssetAtPath<Material>(ModernModelImport.Art + "/Materials/" + id + ".mat");
    [MenuItem("Tools/Modern Warfare/Animation/1. Generate prototype animation")]
    public static void Build()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode before generating animation.");
        Directory.CreateDirectory(Folder); AssetDatabase.Refresh();
        hidden = AssetDatabase.LoadAssetAtPath<Mesh>(Folder + "/Hidden.asset");
        if (!hidden)
        {
            hidden = new Mesh { name = "Hidden animation part", vertices = new[] { Vector3.zero, Vector3.right * .00001f, Vector3.up * .00001f }, triangles = new[] { 0, 1, 2 } };
            hidden.RecalculateNormals(); hidden.RecalculateBounds(); AssetDatabase.CreateAsset(hidden, Folder + "/Hidden.asset");
        }
        BuildPerson(); BuildVehicle("LightVehicle", false); BuildVehicle("Tank", true); BuildDefense();
        AssetDatabase.SaveAssets(); AssetDatabase.Refresh(); ModernModelImport.ApplyInstalledVisuals();
        File.WriteAllText("Docs/Validation/ModernWarfare-animation-generation.txt", "Generated procedural prototype poses for infantry, profession equipment, light-vehicle wheels/turret, tank tread overlays/turret and defense base/turret. No external rig/clip assets were supplied. Source meshes and gameplay footprints are retained.");
    }
    static Mesh Source(string id, float size, bool height = false)
    {
        string path = ModernModelImport.Art + "/Models/" + id + "/Model.fbx";
        var importer = (ModelImporter)AssetImporter.GetAtPath(path); bool readable = importer.isReadable;
        GameObject root = null;
        try
        {
            if (!readable) { importer.isReadable = true; importer.SaveAndReimport(); }
            root = new GameObject("Source");
            var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path)); model.transform.SetParent(root.transform, false);
            if (id == "LightVehicle" || id == "Tank" || id == "Rifle" || id == "AntiTank") model.transform.localRotation = Quaternion.Euler(0, -90, 0) * model.transform.localRotation;
            if (id == "Turret") model.transform.localRotation = Quaternion.Euler(0, 180, 0) * model.transform.localRotation;
            var b = ModernModelImport.BoundsOf(root);
            float extent = height ? b.size.y : Mathf.Max(b.size.x, Mathf.Max(id == "Rifle" || id == "AntiTank" ? b.size.y : 0, b.size.z));
            model.transform.localScale *= size / extent; b = ModernModelImport.BoundsOf(root);
            model.transform.localPosition -= new Vector3(b.center.x, b.min.y, b.center.z);
            var combine = root.GetComponentsInChildren<MeshFilter>().Select(f => new CombineInstance { mesh = f.sharedMesh, transform = root.transform.worldToLocalMatrix * f.transform.localToWorldMatrix }).ToArray();
            var mesh = new Mesh { name = id + " normalized source" }; mesh.CombineMeshes(combine, true, true);
            if (mesh.normals.Length != mesh.vertexCount) mesh.RecalculateNormals(); mesh.RecalculateBounds(); return mesh;
        }
        finally
        {
            if (root) UnityEngine.Object.DestroyImmediate(root);
            if (!readable) { importer = (ModelImporter)AssetImporter.GetAtPath(path); importer.isReadable = false; importer.SaveAndReimport(); }
        }
    }
    static ModernMotionLibrary Library(string name, MotionPartKind kind, Material material, Func<MotionPose, float, Mesh> generate, Vector3 pivot = default)
    {
        string path = Folder + "/" + name + ".asset";
        var lib = AssetDatabase.LoadAssetAtPath<ModernMotionLibrary>(path);
        if (!lib) { lib = ScriptableObject.CreateInstance<ModernMotionLibrary>(); AssetDatabase.CreateAsset(lib, path); }
        // Retain old subassets until the new references have been saved. Generated
        // assets can be regenerated without changing the library GUID.
        var old = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>().ToArray();
        lib.Kind = kind; lib.Material = material; lib.Pivot = pivot; lib.Clips = new MotionClip[8];
        var frames = new List<Mesh> { hidden };
        for (int pose = 0; pose < 8; pose++)
        {
            bool cycle = kind == MotionPartKind.Wheels || kind == MotionPartKind.Treads;
            bool person = name.StartsWith("Person_", StringComparison.Ordinal);
            if (pose > 0 && (cycle || kind == MotionPartKind.DefenseBase || !person && pose >= 3 && pose <= 6 && kind != MotionPartKind.Flash))
            { lib.Clips[pose] = lib.Clips[0]; continue; }
            int count = Counts[pose];
            if (!person && kind != MotionPartKind.Flash) count = pose == 1 ? 16 : pose == 2 ? 8 : pose == 7 ? 12 : 1;
            if (kind == MotionPartKind.Flash) count = pose == 2 ? 4 : pose == 7 ? 12 : 1;
            if (cycle) count = 16;
            lib.Clips[pose] = new MotionClip { Start = frames.Count, Count = count, Seconds = cycle ? 1 : Seconds[pose], Loop = pose != 2 && pose != 7 };
            for (int i = 0; i < count; i++)
            {
                float t = pose == 2 || pose == 7 ? (float)i / Mathf.Max(1, count - 1) : (float)i / count;
                var mesh = generate(cycle ? MotionPose.Move : (MotionPose)pose, t);
                if (!mesh) { frames.Add(hidden); continue; }
                mesh.name = name + "_" + (MotionPose)pose + "_" + i; AssetDatabase.AddObjectToAsset(mesh, lib); frames.Add(mesh);
            }
        }
        lib.Frames = frames.ToArray(); EditorUtility.SetDirty(lib); AssetDatabase.SaveAssetIfDirty(lib);
        foreach (var mesh in old) UnityEngine.Object.DestroyImmediate(mesh, true);
        AssetDatabase.SaveAssets();
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport); return AssetDatabase.LoadAssetAtPath<ModernMotionLibrary>(path);
    }
    static GameObject Visual(string id, Bounds bounds)
    {
        var root = new GameObject("Visual_" + id); var declaration = root.AddComponent<ModernMotionBoundsAuthoring>();
        declaration.RestBounds = bounds; declaration.HasMuzzle = true;
        declaration.Muzzle = Muzzle(id, bounds); return root;
    }
    static Vector3 Muzzle(string id, Bounds b) => id == "Person" ? new Vector3(b.size.y * .08f, b.size.y * .72f, b.size.y * .13f + .575f)
        : new Vector3(0, b.size.y * .65f, Mathf.Max(b.size.x, b.size.z) * .45f);
    static Vector3 Tip(Mesh mesh)
    {
        var vertices = mesh.vertices; float z = mesh.bounds.max.z;
        var end = vertices.Where(v => v.z > z - .025f).ToArray();
        return end.Aggregate(Vector3.zero, (sum, v) => sum + v) / end.Length;
    }
    static void Part(GameObject root, string name, ModernMotionLibrary library)
    {
        var part = new GameObject(name); part.transform.SetParent(root.transform, false);
        part.AddComponent<MeshFilter>().sharedMesh = library.Frames[library.Clips[0].Start];
        part.AddComponent<MeshRenderer>().sharedMaterial = library.Material;
        part.AddComponent<ModernMotionPartAuthoring>().Library = library;
    }
    static void Save(GameObject root, string id)
    { PrefabUtility.SaveAsPrefabAsset(root, ModernModelImport.Art + "/Visuals/" + id + ".prefab"); UnityEngine.Object.DestroyImmediate(root); }
    static float Smooth(float a, float b, float value) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(a, b, value));
    static Matrix4x4 Around(Vector3 pivot, Quaternion rotation) => Matrix4x4.TRS(pivot, rotation, Vector3.one) * Matrix4x4.Translate(-pivot);
    static Matrix4x4 Fall(MotionPose pose, float t, float h)
    {
        if (pose != MotionPose.Death) return Matrix4x4.identity;
        float s = Mathf.SmoothStep(0, 1, t);
        return Matrix4x4.Translate(new Vector3(0, h * (.08f * Mathf.Sin(s * Mathf.PI) + .09f * s), 0)) * Around(Vector3.zero, Quaternion.Euler(-88 * s, 12 * s, 10 * s));
    }
    static void Skeleton(MotionPose pose, float t, float h, int sign, out Matrix4x4 torso, out Matrix4x4 arm, out Matrix4x4 forearm, out Matrix4x4 leg, out Matrix4x4 shin, out float bounce)
    {
        float wave = Mathf.Sin(t * Mathf.PI * 2), opposite = wave * sign;
        bool action = pose == MotionPose.Gather || pose == MotionPose.Build;
        float lean = action ? 18 : pose == MotionPose.Heal ? 12 : pose == MotionPose.Research ? 7 : 0;
        torso = Around(new Vector3(0, h * .49f, 0), Quaternion.Euler(lean, pose == MotionPose.Move ? wave * 3 : 0, 0));
        torso = Matrix4x4.Translate(new Vector3(0, h * .003f * wave, pose == MotionPose.Attack ? -h * .012f * Mathf.Sin(t * Mathf.PI) : 0)) * torso;
        float armX = pose == MotionPose.Move ? -opposite * 23 : pose == MotionPose.Attack ? -65 : action ? -40 - wave * 28 : pose == MotionPose.Heal ? -65 + wave * 8 : pose == MotionPose.Research ? -45 + wave * 5 : 0;
        float elbowX = pose == MotionPose.Attack ? -65 : action ? -25 + wave * 18 : pose == MotionPose.Heal || pose == MotionPose.Research ? -55 : -8;
        var shoulder = new Vector3(sign * h * .165f, h * .78f, 0);
        var elbow = new Vector3(sign * h * .285f, h * .60f, 0);
        var upperRotation = Quaternion.Euler(armX, 0, -sign * (pose == MotionPose.Attack ? 40 : 24));
        arm = torso * Around(shoulder, upperRotation);
        forearm = torso * Matrix4x4.TRS(shoulder, upperRotation, Vector3.one) * Matrix4x4.Translate(elbow - shoulder)
            * Matrix4x4.Rotate(Quaternion.Euler(elbowX, 0, 0)) * Matrix4x4.Translate(-elbow);
        var hip = new Vector3(sign * h * .075f, h * .49f, 0); var knee = new Vector3(sign * h * .075f, h * .26f, .01f * h);
        var hipRotation = Quaternion.Euler(pose == MotionPose.Move ? opposite * 29 : action ? -8 : 0, 0, 0);
        leg = Around(hip, hipRotation);
        shin = Matrix4x4.TRS(hip, hipRotation, Vector3.one) * Matrix4x4.Translate(knee - hip)
            * Matrix4x4.Rotate(Quaternion.Euler(pose == MotionPose.Move ? Mathf.Max(0, -opposite) * 48 : action ? 16 : 0, 0, 0)) * Matrix4x4.Translate(-knee);
        bounce = pose == MotionPose.Move ? h * .012f * (1 - Mathf.Cos(t * Mathf.PI * 4)) : 0;
    }
    static Mesh PersonPose(Mesh source, MotionPose pose, float t)
    {
        float h = source.bounds.size.y; var vertices = source.vertices; var normals = source.normals;
        for (int i = 0; i < vertices.Length; i++)
        {
            var original = vertices[i]; var normal = normals[i]; int sign = original.x >= 0 ? 1 : -1;
            Skeleton(pose, t, h, sign, out var torso, out var arm, out var forearm, out var leg, out var shin, out float bounce);
            float torsoWeight = Smooth(h * .43f, h * .58f, original.y);
            var point = Vector3.Lerp(original, torso.MultiplyPoint3x4(original), torsoWeight);
            var n = Vector3.Lerp(normal, torso.MultiplyVector(normal), torsoWeight);
            float armWeight = Smooth(h * .12f, h * .18f, Mathf.Abs(original.x)) * Smooth(h * .4f, h * .53f, original.y) * (1 - Smooth(h * .82f, h * .90f, original.y));
            float lowerArm = 1 - Smooth(h * .53f, h * .66f, original.y);
            point = Vector3.Lerp(point, Vector3.Lerp(arm.MultiplyPoint3x4(original), forearm.MultiplyPoint3x4(original), lowerArm), armWeight);
            n = Vector3.Lerp(n, Vector3.Lerp(arm.MultiplyVector(normal), forearm.MultiplyVector(normal), lowerArm), armWeight);
            float legWeight = (1 - Smooth(h * .44f, h * .53f, original.y)) * Smooth(h * .015f, h * .055f, Mathf.Abs(original.x));
            float lowerLeg = 1 - Smooth(h * .24f, h * .31f, original.y);
            point = Vector3.Lerp(point, Vector3.Lerp(leg.MultiplyPoint3x4(original), shin.MultiplyPoint3x4(original), lowerLeg), legWeight);
            n = Vector3.Lerp(n, Vector3.Lerp(leg.MultiplyVector(normal), shin.MultiplyVector(normal), lowerLeg), legWeight);
            point.y = Mathf.Max(0, point.y + bounce);
            var fall = Fall(pose, t, h); vertices[i] = fall.MultiplyPoint3x4(point); normals[i] = fall.MultiplyVector(n).normalized;
        }
        return MeshOf(source, vertices, normals);
    }
    static Mesh MeshOf(Mesh source, Vector3[] vertices, Vector3[] normals)
    {
        var mesh = new Mesh { indexFormat = source.indexFormat, vertices = vertices, normals = normals, uv = source.uv, triangles = source.triangles };
        mesh.RecalculateBounds(); return mesh;
    }
    static Mesh Transform(Mesh source, Matrix4x4 matrix)
        => MeshOf(source, source.vertices.Select(matrix.MultiplyPoint3x4).ToArray(), source.normals.Select(n => matrix.MultiplyVector(n).normalized).ToArray());
    static void BuildPerson()
    {
        var body = Source("Person", 1.8f, true); float h = body.bounds.size.y;
        var root = Visual("Person", body.bounds);
        Part(root, "Animated body", Library("Person_Body", MotionPartKind.Body, Mat("Person"), (p, t) => PersonPose(body, p, t)));
        foreach (string id in new[] { "Rifle", "AntiTank", "MedicBackpack", "ResearchBackpack", "Shovel" })
        {
            float size = id == "Rifle" ? .85f : id == "AntiTank" ? 1.1f : id == "Shovel" ? .65f : id == "MedicBackpack" ? .45f : .5f;
            var accessory = Source(id, size, id.EndsWith("Backpack") || id == "Shovel");
            var kind = id == "Rifle" ? MotionPartKind.Rifle : id == "AntiTank" ? MotionPartKind.Launcher : id == "Shovel" ? MotionPartKind.Tool : id == "MedicBackpack" ? MotionPartKind.MedicPack : MotionPartKind.ResearchPack;
            var library = Library("Person_" + id, kind, Mat(id), (pose, t) =>
            {
                bool pack = id.EndsWith("Backpack"); bool tool = id == "Shovel";
                if (tool && pose != MotionPose.Gather && pose != MotionPose.Build) return null;
                if (!pack && !tool && pose != MotionPose.Idle && pose != MotionPose.Move && pose != MotionPose.Attack && pose != MotionPose.Death) return null;
                Skeleton(pose, t, h, 1, out var torso, out _, out var forearm, out _, out _, out float bounce);
                Matrix4x4 placement;
                if (pack) placement = torso * Matrix4x4.TRS(new Vector3(0, h * .56f, -h * .13f), Quaternion.identity, Vector3.one);
                else
                {
                    var hand = forearm.MultiplyPoint3x4(new Vector3(h * .31f, h * .45f, 0));
                    // Rifles stay in a stable two-hand aiming position while moving.
                    if (!tool && pose == MotionPose.Attack)
                    {
                        hand = torso.MultiplyPoint3x4(new Vector3(h * .08f, h * .64f - (id == "AntiTank" ? .15f : 0), h * .13f + .15f - (size - .85f) * .5f));
                        placement = Matrix4x4.TRS(hand, Quaternion.identity, Vector3.one);
                    }
                    else if (!tool)
                        placement = Matrix4x4.Translate(Vector3.up * bounce) * forearm * Matrix4x4.TRS(new Vector3(h * .31f, h * .45f, 0), Quaternion.Euler(40, 0, 0), Vector3.one) * Matrix4x4.Translate(new Vector3(0, -.1f, .2f));
                    else placement = Matrix4x4.TRS(hand + Vector3.up * bounce, Quaternion.Euler(-25 + Mathf.Sin(t * Mathf.PI * 2) * 35, 0, 10), Vector3.one) * Matrix4x4.Translate(new Vector3(0, -.55f, 0));
                }
                return Transform(accessory, Fall(pose, t, h) * placement);
            });
            if (id == "Rifle") root.GetComponent<ModernMotionBoundsAuthoring>().Muzzle = Tip(library.Frames[library.Clips[(int)MotionPose.Attack].Start + 2]);
            Part(root, id, library); UnityEngine.Object.DestroyImmediate(accessory);
        }
        Part(root, "Muzzle flash", Flash("Person", body.bounds, root.GetComponent<ModernMotionBoundsAuthoring>().Muzzle)); Save(root, "Person"); UnityEngine.Object.DestroyImmediate(body);
    }
    static Mesh Subset(Mesh source, Func<Vector3, bool> include)
    {
        var v = source.vertices; var n = source.normals; var uv = source.uv; var sourceIndices = source.triangles;
        var vertices = new List<Vector3>(); var normals = new List<Vector3>(); var tex = new List<Vector2>(); var triangles = new List<int>(); var remap = new Dictionary<int, int>();
        for (int i = 0; i < sourceIndices.Length; i += 3)
        {
            if (!include((v[sourceIndices[i]] + v[sourceIndices[i + 1]] + v[sourceIndices[i + 2]]) / 3)) continue;
            for (int j = 0; j < 3; j++)
            {
                int original = sourceIndices[i + j];
                if (!remap.TryGetValue(original, out int mapped))
                { mapped = vertices.Count; remap.Add(original, mapped); vertices.Add(v[original]); normals.Add(n[original]); tex.Add(uv.Length > original ? uv[original] : Vector2.zero); }
                triangles.Add(mapped);
            }
        }
        var mesh = new Mesh(); mesh.SetVertices(vertices); mesh.SetNormals(normals); mesh.SetUVs(0, tex); mesh.SetTriangles(triangles, 0); mesh.RecalculateBounds(); return mesh;
    }
    static Matrix4x4 VehiclePose(MotionPose pose, float t, float h, bool turret)
    {
        float bounce = pose == MotionPose.Move ? Mathf.Sin(t * Mathf.PI * 4) * h * .012f : 0;
        float recoil = turret && pose == MotionPose.Attack ? -h * .08f * Mathf.Sin(t * Mathf.PI) : 0;
        float death = pose == MotionPose.Death ? Mathf.Sin(t * Mathf.PI) * 7 : 0;
        return Matrix4x4.TRS(new Vector3(0, bounce, recoil), Quaternion.Euler(death, 0, pose == MotionPose.Move ? Mathf.Sin(t * Mathf.PI * 2) * .8f : 0), Vector3.one);
    }
    static void BuildVehicle(string id, bool tank)
    {
        var source = Source(id, tank ? 7 : 4.5f); var bounds = source.bounds; float h = bounds.size.y, w = bounds.size.x, l = bounds.size.z;
        if (!tank)
        {
            var diagnostic = new Texture2D(1000, 600, TextureFormat.RGB24, false);
            diagnostic.SetPixels(Enumerable.Repeat(new Color(.08f, .08f, .08f), 600000).ToArray());
            foreach (var v in source.vertices.Where(v => v.x > w * .3f))
            {
                int x = 30 + Mathf.RoundToInt((v.z - bounds.min.z) / l * 940);
                int y = 30 + Mathf.RoundToInt(v.y / h * 540);
                for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) diagnostic.SetPixel(x + dx, y + dy, Color.white);
            }
            diagnostic.Apply(); File.WriteAllBytes("Temp/ModernWarfare/wheel-geometry.png", diagnostic.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(diagnostic);
            File.WriteAllText("Temp/ModernWarfare/wheel-bounds.txt", bounds.ToString("F4"));
        }
        bool Turret(Vector3 p) => p.y > h * (tank ? .52f : .72f) && (!tank || p.z > -l * .30f);
        int Wheel(Vector3 p)
        {
            if (tank || Mathf.Abs(p.x) < w * .30f || p.y > h * .38f) return -1;
            for (int row = 0; row < 2; row++)
            { float z = row == 0 ? l * .335f : -l * .31f; if (new Vector2(p.z - z, p.y - h * .17f).sqrMagnitude < Mathf.Pow(h * .24f, 2)) return row * 2 + (p.x > 0 ? 1 : 0); }
            return -1;
        }
        var body = Subset(source, p => !Turret(p) && Wheel(p) < 0); var upper = Subset(source, Turret);
        var root = Visual(id, bounds);
        Part(root, "Chassis", Library(id + "_Body", MotionPartKind.Body, Mat(id), (p, t) => Transform(body, VehiclePose(p, t, h, false))));
        var pivot = new Vector3(0, h * (tank ? .57f : .73f), tank ? -l * .12f : -l * .08f);
        Part(root, "Aiming turret", Library(id + "_Turret", MotionPartKind.Turret, Mat(id), (p, t) => Transform(upper, VehiclePose(p, t, h, true)), pivot));
        if (!tank)
            for (int wheel = 0; wheel < 4; wheel++)
            {
                int index = wheel; var mesh = Subset(source, p => Wheel(p) == index);
                var centre = mesh.bounds.center;
                Part(root, "Wheel " + wheel, Library(id + "_Wheel" + wheel, MotionPartKind.Wheels, Mat(id), (p, t) =>
                    Transform(mesh, VehiclePose(p, t, h, false) * Around(centre, Quaternion.Euler(t * 360, 0, 0)))));
                UnityEngine.Object.DestroyImmediate(mesh);
            }
        else Part(root, "Moving tread cleats", Library("Tank_Treads", MotionPartKind.Treads, Rubber(), (p, t) => Treads(bounds, t)));
        root.GetComponent<ModernMotionBoundsAuthoring>().Muzzle = Tip(upper);
        Part(root, "Muzzle flash", Flash(id, bounds, Tip(upper), pivot)); Save(root, id);
        UnityEngine.Object.DestroyImmediate(body); UnityEngine.Object.DestroyImmediate(upper); UnityEngine.Object.DestroyImmediate(source);
    }
    static void BuildDefense()
    {
        var source = Source("Turret", 3); var b = source.bounds; float split = b.size.y * .46f;
        var body = Subset(source, p => p.y <= split); var upper = Subset(source, p => p.y > split);
        var root = Visual("Turret", b);
        Part(root, "Fixed defense base", Library("Defense_Base", MotionPartKind.DefenseBase, Mat("Turret"), (p, t) => Transform(body, Matrix4x4.identity)));
        Part(root, "Aiming gun", Library("Defense_Gun", MotionPartKind.Turret, Mat("Turret"), (p, t) => Transform(upper, VehiclePose(p, t, b.size.y, true)), new Vector3(0, split, 0)));
        root.GetComponent<ModernMotionBoundsAuthoring>().Muzzle = Tip(upper);
        Part(root, "Muzzle flash", Flash("Turret", b, Tip(upper), new Vector3(0, split, 0))); Save(root, "Turret");
        UnityEngine.Object.DestroyImmediate(source); UnityEngine.Object.DestroyImmediate(body); UnityEngine.Object.DestroyImmediate(upper);
    }
    static Material Rubber()
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/Rubber.mat");
        if (mat) { mat.SetTexture("_BaseMap", White()); EditorUtility.SetDirty(mat); return mat; }
        mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Moving tread rubber", color = new Color(.12f, .13f, .12f), enableInstancing = true };
        mat.SetFloat("_Smoothness", .1f); mat.SetTexture("_BaseMap", White()); AssetDatabase.CreateAsset(mat, Folder + "/Rubber.mat"); return mat;
    }
    static Texture2D White()
    {
        string path = Folder + "/White.png";
        if (!File.Exists(path))
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGB24, false);
            texture.SetPixels(Enumerable.Repeat(Color.white, 4).ToArray()); texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }
    static ModernMotionLibrary Flash(string id, Bounds bounds, Vector3 origin, Vector3 pivot = default)
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/Flash.mat");
        if (!mat)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = "Shot flash", color = new Color(1, .7f, .12f), enableInstancing = true };
            AssetDatabase.CreateAsset(mat, Folder + "/Flash.mat");
        }
        mat.SetTexture("_BaseMap", White()); EditorUtility.SetDirty(mat);
        float side = Mathf.Max(bounds.size.x, bounds.size.z), height = bounds.size.y;
        return Library(id + "_Flash", MotionPartKind.Flash, mat, (pose, t) =>
        {
            if (pose != MotionPose.Attack && pose != MotionPose.Death) return null;
            if (id == "Person" && pose == MotionPose.Death) return null;
            float strength = pose == MotionPose.Death ? Mathf.Sin(t * Mathf.PI) * 3 : 1 - t;
            if (strength < .02f) return null;
            var mesh = new Mesh(); float radius = side * .045f * strength, length = side * (pose == MotionPose.Death ? .045f : .10f) * strength;
            var position = pose == MotionPose.Death ? new Vector3(0, height * .6f, 0) : origin;
            mesh.vertices = new[] { position, position + new Vector3(-radius, 0, length * .4f), position + new Vector3(0, radius, length * .4f), position + new Vector3(radius, 0, length * .4f), position + new Vector3(0, -radius, length * .4f), position + Vector3.forward * length };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2, 0, 4, 3, 0, 1, 4, 5, 1, 2, 5, 2, 3, 5, 3, 4, 5, 4, 1 };
            mesh.uv = new Vector2[6]; mesh.RecalculateNormals(); mesh.RecalculateBounds(); return mesh;
        }, pivot);
    }
    static Mesh Treads(Bounds bounds, float phase)
    {
        var vertices = new List<Vector3>(); var triangles = new List<int>();
        for (int side = -1; side <= 1; side += 2)
        for (int i = 0; i < 28; i++)
        {
            float a = (i / 28f + phase) * Mathf.PI * 2;
            var center = new Vector3(side * bounds.size.x * .46f, bounds.size.y * (.22f + .17f * Mathf.Sin(a)), bounds.size.z * (-.12f + .33f * Mathf.Cos(a)));
            var tangent = new Vector3(0, bounds.size.y * .17f * Mathf.Cos(a), -bounds.size.z * .33f * Mathf.Sin(a)).normalized;
            var half = tangent * bounds.size.z * .012f; var width = Vector3.right * bounds.size.x * .035f;
            int n = vertices.Count; vertices.Add(center - half - width); vertices.Add(center + half - width); vertices.Add(center + half + width); vertices.Add(center - half + width);
            triangles.AddRange(new[] { n, n + 1, n + 2, n, n + 2, n + 3, n + 2, n + 1, n, n + 3, n + 2, n });
        }
        var mesh = new Mesh(); mesh.SetVertices(vertices); mesh.SetTriangles(triangles, 0); mesh.uv = new Vector2[vertices.Count]; mesh.RecalculateNormals(); mesh.RecalculateBounds(); return mesh;
    }
}
