using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace OutOfScale
{
    // Tools > Out of Scale > Lighting > Copy Lights From Final
    // Makes every light in the open "OutOfScale Final 1" identical to the same light (same file id) in "OutOfScale Final":
    // position, aim, Light settings and URP light settings. Nothing is created or deleted, so links to lamps survive.
    // Then compares every light and lamp. Final is never saved. Final 1 is saved only if it had no unsaved edits.
    // Output: Temp/ClaudeCommands/LampSync.report
    public static class LampSyncFromFinal
    {
        const string SourcePath = "Assets/Out of Scale/OutOfScale Final.unity";
        const string TargetPath = "Assets/Out of Scale/OutOfScale Final 1.unity";

        [MenuItem("Tools/Out of Scale/Lighting/Copy Lights From Final")]
        static void Sync()
        {
            var sb = new StringBuilder();
            Scene src = default;
            try
            {
                Scene dst = SceneManager.GetActiveScene();
                if (EditorApplication.isPlayingOrWillChangePlaymode) sb.AppendLine("SKIPPED: in Play mode");
                else if (Lightmapping.isRunning) sb.AppendLine("SKIPPED: a bake is running");
                else if (dst.path != TargetPath || SceneManager.sceneCount != 1) sb.AppendLine($"SKIPPED: active scene {dst.path}, {SceneManager.sceneCount} open");
                else
                {
                    bool wasDirty = dst.isDirty;
                    const string temp = "Assets/__lampsync_temp.unity";
                    EditorSceneManager.SaveScene(dst, temp, true);
                    Directory.CreateDirectory("Backups");
                    string backup = $"Backups/{dst.name} before lamp sync {System.DateTime.Now:yyyyMMdd-HHmmss}.unity";
                    File.Copy(temp, backup, true);
                    AssetDatabase.DeleteAsset(temp);
                    sb.AppendLine("backup " + backup);

                    src = EditorSceneManager.OpenScene(SourcePath, OpenSceneMode.Additive);
                    SceneManager.SetActiveScene(dst);
                    var from = Map(All<Light>(src));
                    var to = Map(All<Light>(dst));
                    sb.AppendLine($"lights: Final {from.Count}, Final 1 {to.Count}; only in Final {from.Keys.Except(to.Keys).Count()}, only in Final 1 {to.Keys.Except(from.Keys).Count()}");

                    int lights = 0, urp = 0, moved = 0;
                    foreach (var kv in from)
                    {
                        if (!to.TryGetValue(kv.Key, out Light b)) continue;
                        Light a = kv.Value;
                        Transform ta = a.transform, tb = b.transform;
                        if (ta.localPosition != tb.localPosition || ta.localRotation != tb.localRotation || ta.localScale != tb.localScale)
                        {
                            tb.localPosition = ta.localPosition; tb.localRotation = ta.localRotation; tb.localScale = ta.localScale;
                            EditorUtility.SetDirty(tb); moved++;
                        }
                        if (Diff(a, b).Count > 0) { EditorUtility.CopySerialized(a, b); EditorUtility.SetDirty(b); lights++; }
                        var ua = a.GetComponent<UniversalAdditionalLightData>();
                        var ub = b.GetComponent<UniversalAdditionalLightData>();
                        if (ua != null && ub == null) ub = b.gameObject.AddComponent<UniversalAdditionalLightData>();
                        if (ua != null && Diff(ua, ub).Count > 0) { EditorUtility.CopySerialized(ua, ub); EditorUtility.SetDirty(ub); urp++; }
                        if (a.gameObject.activeSelf != b.gameObject.activeSelf) b.gameObject.SetActive(a.gameObject.activeSelf);
                    }
                    sb.AppendLine($"changed: light settings {lights}, URP light settings {urp}, position/aim {moved}");
                    if (lights + urp + moved > 0) EditorSceneManager.MarkSceneDirty(dst);

                    // check: lights
                    int bad = 0;
                    foreach (var kv in from)
                    {
                        if (!to.TryGetValue(kv.Key, out Light b)) { bad++; continue; }
                        Light a = kv.Value;
                        var d = Diff(a, b);
                        var ua = a.GetComponent<UniversalAdditionalLightData>(); var ub = b.GetComponent<UniversalAdditionalLightData>();
                        if ((ua == null) != (ub == null)) d.Add("URP data missing"); else if (ua != null) d.AddRange(Diff(ua, ub));
                        if (Vector3.Distance(a.transform.position, b.transform.position) > 0.0005f) d.Add("world position");
                        if (Quaternion.Angle(a.transform.rotation, b.transform.rotation) > 0.05f) d.Add("world rotation");
                        if (a.gameObject.activeInHierarchy != b.gameObject.activeInHierarchy) d.Add("active");
                        if (d.Count > 0 && ++bad <= 20) sb.AppendLine($"  DIFFERS light {Path(b.transform)}: {string.Join(", ", d.Take(6))}");
                    }
                    sb.AppendLine($"CHECK lights: {from.Count - bad} of {from.Count} identical");

                    // check: every object under "== LIGHTING ==" (lamps included)
                    var la = Map(Under(src)); var lb = Map(Under(dst));
                    var onlyA = la.Keys.Except(lb.Keys).ToList(); var onlyB = lb.Keys.Except(la.Keys).ToList();
                    sb.AppendLine($"lighting group: Final {la.Count} objects, Final 1 {lb.Count}");
                    foreach (var k in onlyA.Take(20)) sb.AppendLine("  only in Final: " + Path(la[k]));
                    foreach (var k in onlyB.Take(20)) sb.AppendLine("  only in Final 1: " + Path(lb[k]));
                    int badLamp = 0, common = 0;
                    foreach (var k in la.Keys.Where(lb.ContainsKey))
                    {
                        common++;
                        Transform a = la[k], b = lb[k];
                        var d = new List<string>();
                        if (Vector3.Distance(a.position, b.position) > 0.0005f || Quaternion.Angle(a.rotation, b.rotation) > 0.05f || Vector3.Distance(a.lossyScale, b.lossyScale) > 0.0005f) d.Add("transform");
                        if (a.gameObject.activeSelf != b.gameObject.activeSelf) d.Add("active");
                        var ra = a.GetComponent<Renderer>(); var rb = b.GetComponent<Renderer>();
                        if ((ra == null) != (rb == null)) d.Add("renderer");
                        else if (ra != null && (ra.enabled != rb.enabled || !ra.sharedMaterials.SequenceEqual(rb.sharedMaterials))) d.Add("renderer/materials");
                        if (d.Count > 0 && ++badLamp <= 20) sb.AppendLine($"  DIFFERS {Path(b)}: {string.Join(", ", d)}");
                    }
                    sb.AppendLine($"CHECK lamps and lighting objects: {common - badLamp} of {common} shared objects identical");

                    EditorSceneManager.CloseScene(src, true);
                    if (wasDirty) sb.AppendLine("NOT saved: Final 1 had unsaved edits");
                    else sb.AppendLine("saved: " + EditorSceneManager.SaveScene(dst));
                }
            }
            catch (System.Exception e)
            {
                sb.AppendLine("FAILED: " + e);
                if (src.IsValid() && src.isLoaded) EditorSceneManager.CloseScene(src, true);
            }
            File.WriteAllText("Temp/ClaudeCommands/LampSync.report", sb.ToString());
        }

        static T[] All<T>(Scene s) where T : Component => s.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<T>(true)).ToArray();

        static Transform[] Under(Scene s) =>
            s.GetRootGameObjects().Where(g => g.name == "== LIGHTING ==").SelectMany(g => g.GetComponentsInChildren<Transform>(true)).ToArray();

        // key = the object's id inside its scene file, the same in both scenes because one was copied from the other
        static Dictionary<string, T> Map<T>(T[] objs) where T : Object
        {
            var ids = new GlobalObjectId[objs.Length];
            GlobalObjectId.GetGlobalObjectIdsSlow(objs.Cast<Object>().ToArray(), ids);
            var map = new Dictionary<string, T>();
            for (int i = 0; i < objs.Length; i++) map[ids[i].targetObjectId + "/" + ids[i].targetPrefabId] = objs[i];
            return map;
        }

        // serialized values that differ, ignoring links to scene objects (those belong to each scene)
        static List<string> Diff(Object a, Object b)
        {
            var res = new List<string>();
            var sa = new SerializedObject(a); var so = new SerializedObject(b);
            var p = sa.GetIterator();
            bool enter = true;
            while (p.Next(enter))
            {
                enter = p.propertyType != SerializedPropertyType.ObjectReference; // don't compare raw ids inside links
                if (p.hasChildren && p.propertyType == SerializedPropertyType.Generic) continue;
                var q = so.FindProperty(p.propertyPath);
                if (q == null) { res.Add(p.propertyPath); continue; }
                if (p.propertyType == SerializedPropertyType.ObjectReference)
                {
                    var v = p.objectReferenceValue;
                    if (v != null && !EditorUtility.IsPersistent(v)) continue;
                    if (v == null && q.objectReferenceValue != null && !EditorUtility.IsPersistent(q.objectReferenceValue)) continue;
                }
                if (!SerializedProperty.DataEquals(p, q)) res.Add(p.propertyPath);
            }
            return res;
        }

        static string Path(Transform t)
        {
            string s = t.name;
            for (t = t.parent; t != null; t = t.parent) s = t.name + "/" + s;
            return s;
        }
    }
}
