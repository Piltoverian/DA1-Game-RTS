using System;
using System.Reflection;
using Unity.Entities;
using UnityEngine;

public static class ModernCameraChecks
{
    public static string Run(EntityManager em)
    {
        var view = Camera.main; var rig = view ? view.GetComponentInParent<CameraScript>() : null;
        if (!rig) throw new InvalidOperationException("No playable camera rig.");
        using var q = em.CreateEntityQuery(typeof(GridComponent)); var grid = q.GetSingleton<GridComponent>();
        var setup = view.GetComponent<IsometricTerrainCamera>(); float originalSize = setup.size;
        var position = rig.transform.position;
        var navigate = typeof(CameraScript).GetMethod("Navigate", BindingFlags.Instance | BindingFlags.NonPublic);
        int checks = 0;
        Vector3 Focus()
        {
            var ray = view.ViewportPointToRay(new Vector3(.5f, .5f, 0));
            if (!new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float distance)) throw new InvalidOperationException("Camera cannot see the map plane.");
            return ray.GetPoint(distance);
        }
        void At(Vector3 point) => rig.transform.position += point - Focus();
        void Step(Vector2 input, bool fast = false, bool press = false, bool held = false, Vector2 pointer = default)
            => navigate.Invoke(rig, new object[] { view, input, fast, press, held, pointer, .02f });
        void Check(bool valid, string reason) { checks++; if (!valid) throw new InvalidOperationException(reason); }
        var center = (Vector3)grid.origin + new Vector3(grid.width * grid.cellsize * .5f, 0, grid.height * grid.cellsize * .5f); center.y = 0;
        try
        {
            foreach (float zoom in new[] { 8f, 23f, 60f })
            {
                setup.size = zoom; setup.Apply();
                foreach (float x in new[] { 1f, grid.width * grid.cellsize - 1 })
                foreach (float z in new[] { 1f, grid.height * grid.cellsize - 1 })
                {
                    var target = new Vector3(grid.origin.x + x, 0, grid.origin.z + z); At(target); Step(Vector2.zero);
                    Check(Vector3.Distance(Focus(), target) < .02f, "Zoom " + zoom + " blocked access to a map corner.");
                }
            }
            setup.size = 23; setup.Apply(); At(center); Step(Vector2.right); float normal = Vector3.Distance(center, Focus());
            Check(normal > .1f, "Keyboard pan did not move."); At(center); Step(Vector2.right, fast: true);
            Check(Vector3.Distance(center, Focus()) > normal * 1.5f, "Shift failed to accelerate pan.");
            At(center); var start = new Vector2(Screen.width * .5f, Screen.height * .5f);
            Step(Vector2.zero, press: true, held: true, pointer: start);
            Check(Vector3.Distance(center, Focus()) < .02f, "Middle-button press jumped the camera.");
            Step(Vector2.zero, held: true, pointer: start + Vector2.right * 100);
            Check(Vector3.Distance(center, Focus()) > .1f && rig.IsDragging, "Middle-button drag did not pan.");
            var before = Focus(); Step(Vector2.zero, held: true, pointer: new Vector2(Screen.width - 20, Screen.height * .5f));
            Check(rig.IsDragging && Vector3.Distance(before, Focus()) > .1f, "Crossing the HUD lost the captured middle-button drag.");
            Step(Vector2.zero, pointer: start); before = Focus(); Step(Vector2.zero, pointer: start + Vector2.up * 100);
            Check(!rig.IsDragging && Vector3.Distance(before, Focus()) < .02f, "Released middle button still dragged.");
            At(center + Vector3.right * 10000); Step(Vector2.zero);
            Check(Focus().x <= grid.origin.x + grid.width * grid.cellsize + 2 * grid.cellsize + .02f, "Camera escaped map focus limits.");
            return "PASS: " + checks + " camera navigation assertions in the real local scene: all four corners at zoom8/23/60; keyboard/Shift; middle-button press, drag, HUD crossing and release; outer focus limit. Explicit input samples exercise the runtime Navigate path; physical OS input/focus is not simulated.";
        }
        finally { Step(Vector2.zero); rig.transform.position = position; setup.size = originalSize; setup.Apply(); }
    }
}
