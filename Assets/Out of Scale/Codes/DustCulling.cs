using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Switches off the floating dust (Lamp Dust / Moon Dust particles) that is too far away to see, so a level with a
    // hundred dust systems only draws and simulates the few around the player. Makes itself when a scene with dust loads.
    public class DustCulling : MonoBehaviour
    {
        // a mote is hidden once it's this many times its own size away (0.04 m motes: 18 m, 0.065 m motes: 29 m)
        const float SizesAway = 450f;
        const float Margin = 1.15f;        // hide a bit further out than it shows, so it never flickers at the edge
        const float ChecksPerSecond = 5f;

        class Dust { public ParticleSystem ps; public ParticleSystemRenderer rend; public Bounds bounds; public float range; public bool shown = true; }

        readonly List<Dust> all = new List<Dust>();
        Camera cam;
        float nextCheck;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Hook()
        {
            SceneManager.sceneLoaded -= OnLoaded;
            SceneManager.sceneLoaded += OnLoaded;
        }

        static void OnLoaded(Scene scene, LoadSceneMode mode)
        {
            DustCulling culler = null;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var rend in root.GetComponentsInChildren<ParticleSystemRenderer>())
                {
                    if (!IsDust(rend)) continue;
                    if (culler == null)
                    {
                        var go = new GameObject("Dust Culling");
                        SceneManager.MoveGameObjectToScene(go, scene);
                        culler = go.AddComponent<DustCulling>();
                    }
                    culler.Add(rend);
                }
        }

        static bool IsDust(ParticleSystemRenderer rend)
        {
            var mat = rend.sharedMaterial;
            if (mat == null || mat.shader == null || !rend.enabled) return false;
            return mat.shader.name == "Out of Scale/Lamp Dust" || mat.shader.name == "Out of Scale/Moon Dust";
        }

        void Add(ParticleSystemRenderer rend)
        {
            var ps = rend.GetComponent<ParticleSystem>();
            var main = ps.main;
            main.cullingMode = ParticleSystemCullingMode.Pause;   // out of view: stop simulating, and don't catch up later
            // the box the dust is made in (it barely drifts), from its transform rather than the live particles
            var shape = ps.shape;
            Vector3 half = Vector3.Scale(shape.scale, ps.transform.lossyScale) * 0.5f;
            var m = Matrix4x4.TRS(ps.transform.position, ps.transform.rotation, Vector3.one);
            var b = new Bounds(m.MultiplyPoint3x4(half), Vector3.zero);
            for (int i = 0; i < 7; i++)
                b.Encapsulate(m.MultiplyPoint3x4(new Vector3((i & 1) == 0 ? -half.x : half.x, (i & 2) == 0 ? -half.y : half.y, (i & 4) == 0 ? -half.z : half.z)));
            all.Add(new Dust { ps = ps, rend = rend, bounds = b, range = main.startSize.constantMax * SizesAway });
        }

        void LateUpdate()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 1f / ChecksPerSecond;
            if (cam == null) cam = Camera.main;
            if (cam == null) return;

            Vector3 eye = cam.transform.position;
            foreach (var d in all)
            {
                if (d.ps == null || d.rend == null) continue;
                float range = d.shown ? d.range * Margin : d.range;
                bool show = d.bounds.SqrDistance(eye) < range * range;
                if (show == d.shown) continue;
                d.shown = show;
                d.rend.enabled = show;
                if (show) d.ps.Play(); else d.ps.Pause();
            }
        }
    }
}
