using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

// TEMPORARY: renders "Prototype 1" from a few angles and logs what's in it. Nothing is saved. Delete after use.
public static class SceneLook
{
    const string ScenePath = "Assets/Prototype 1.unity";
    const string Dir = "Temp/Captures/look";

    [MenuItem("Tools/More of You/Look At Prototype 1 (temp)")]
    public static void Look()
    {
        Directory.CreateDirectory(Dir);
        // Preview scene: loaded on its own, never replaces or touches the scenes you have open
        Scene scene = EditorSceneManager.OpenPreviewScene(ScenePath);
        try
        {
            var report = new List<string>();
            var roots = scene.GetRootGameObjects();
            T[] All<T>() where T : Component => roots.SelectMany(r => r.GetComponentsInChildren<T>(true)).ToArray();

            var renderers = All<Renderer>().Where(r => r.enabled && r.gameObject.activeInHierarchy && !(r is SkinnedMeshRenderer)).ToArray();
            Bounds b = renderers[0].bounds;
            foreach (var r in renderers)
                b.Encapsulate(r.bounds);
            report.Add($"bounds center={b.center} size={b.size}");

            foreach (var root in roots)
            {
                int children = root.GetComponentsInChildren<Transform>(true).Length - 1;
                var comps = string.Join(",", root.GetComponents<Component>().Where(c => c != null && !(c is Transform)).Select(c => c.GetType().Name));
                int missing = root.GetComponentsInChildren<Component>(true).Count(c => c == null);
                report.Add($"root '{root.name}' pos={root.transform.position} active={root.activeSelf} children={children} [{comps}]" + (missing > 0 ? $" MISSING SCRIPTS={missing}" : ""));
            }

            var fps = All<FPSController>().FirstOrDefault();
            if (fps != null)
                report.Add($"player at {fps.transform.position} facing {fps.transform.forward}");

            var go = new GameObject("Look Camera");
            SceneManager.MoveGameObjectToScene(go, scene);
            var cam = go.AddComponent<Camera>();
            go.AddComponent<HDAdditionalCameraData>();
            cam.scene = scene;
            cam.fieldOfView = 55f;
            cam.farClipPlane = 1000f;
            float r0 = b.extents.magnitude;

            // Straight down, then two high corners
            Shot(cam, b.center + Vector3.up * r0 * 2.2f, b.center, Vector3.forward, "top");
            Shot(cam, b.center + new Vector3(-1f, 1.1f, -1f).normalized * r0 * 2f, b.center, Vector3.up, "corner_sw");
            Shot(cam, b.center + new Vector3(1f, 1.1f, 1f).normalized * r0 * 2f, b.center, Vector3.up, "corner_ne");

            var playerCam = All<Camera>().FirstOrDefault(c => c != cam && c.CompareTag("MainCamera"));
            if (playerCam != null)
            {
                playerCam.scene = scene;
                Capture(playerCam, "player_view");
            }

            File.WriteAllLines($"{Dir}/report.txt", report);
            Debug.Log("SceneLook done: " + Dir);
        }
        catch (System.Exception e)
        {
            Debug.LogException(e);
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    static void Shot(Camera cam, Vector3 pos, Vector3 look, Vector3 up, string name)
    {
        cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, up));
        Capture(cam, name);
    }

    static void Capture(Camera cam, string name)
    {
        var rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32);
        var previousTarget = cam.targetTexture;
        cam.targetTexture = rt;
        for (int i = 0; i < 8; i++)
            cam.Render();

        var previousActive = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        File.WriteAllBytes($"{Dir}/{name}.png", tex.EncodeToPNG());

        RenderTexture.active = previousActive;
        cam.targetTexture = previousTarget;
        Object.DestroyImmediate(tex);
        rt.Release();
        Object.DestroyImmediate(rt);
    }
}
