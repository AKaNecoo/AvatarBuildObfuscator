// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    [Serializable]
    public sealed class ComparisonIssue
    {
        public string category, message, rendererKey, path, pose, shape;
        public float weight, positionError, normalError;
        // Points are in the respective avatar root spaces, never scene coordinates.
        public string markerMetric;
        public Vector3 baselinePoint, obfuscatedPoint;
        public int baselineVertex = -1, obfuscatedVertex = -1, submesh = -1;
    }

    [Serializable]
    public sealed class BuildComparisonResult
    {
        public string createdUtc, status, error, mode;
        public int sourceFilesChecked, rendererPairs, geometrySamples, missingBindings, knownDurationPlaceholders, materialPairs;
        public int shapeSamples, mergedShapeSamples, humanBonesChecked, posedMeshSamples, sdkMaskPlaceholders;
        public bool poseSamplingEnabled;
        public string rigStatus = "not-sampled", torsoStatus = "not-sampled", armStatus = "not-sampled", legStatus = "not-sampled";
        public float maximumPositionError, maximumNormalError;
        public bool sourceMemoryUnchanged, sourceFilesUnchanged, inMemoryOnly;
        public List<ComparisonIssue> issues = new List<ComparisonIssue>();
        public List<string> problems = new List<string>();
        public string limits = "Samples initial geometry, matching BlendShapes and optional root Humanoid poses. Does not test Animator transitions, physics, network, external devices or VRChat client behavior.";
    }

    public sealed partial class BuildComparison : IDisposable
    {
        private sealed class Site
        {
            public Renderer renderer;
            public string path;
            public int rootBone;
            public int[] palette;
            public Dictionary<string, string> shapes = new Dictionary<string, string>();
            public Dictionary<string, string[]> mergedPartners = new Dictionary<string, string[]>();
        }
        private static BuildComparison active;
        private Dictionary<string, Site> capture;
        private readonly List<GameObject> copies = new List<GameObject>();
        private readonly List<Object> transient = new List<Object>();
        private readonly List<Dictionary<string, Site>> sites = new List<Dictionary<string, Site>>();
        private Scene scene;
        private string generatedPath;
        public GameObject Baseline => copies.Count > 0 ? copies[0] : null;
        public GameObject Obfuscated => copies.Count > 1 ? copies[1] : null;
        public BuildComparisonResult Result { get; private set; }

        private ComparisonIssue Problem(string category, string message, string key = null,
            string pose = null, string shape = null, float weight = 0)
        {
            var issue = new ComparisonIssue
            {
                category = category, message = message, rendererKey = key, pose = pose, shape = shape, weight = weight
            };
            if (key != null && sites.Count > 0 && sites[0].TryGetValue(key, out var site)) issue.path = site.path;
            Result.issues.Add(issue);
            Result.problems.Add(message); // Preserve the original diagnostics API.
            return issue;
        }

        public Renderer Locate(ComparisonIssue issue, bool obfuscated)
        {
            int index = obfuscated ? 1 : 0;
            if (issue == null || issue.rendererKey == null || sites.Count != 2 || !Result.issues.Contains(issue)) return null;
            return sites[index].TryGetValue(issue.rendererKey, out var site) ? site.renderer : null;
        }

        private static int BoneId(Transform t) => t == null ? 0 : t.GetInstanceID();

        // Bone palettes may be permuted, but they must reference the same
        // Transforms with the same multiplicities after obfuscation.
        private static int[] Palette(SkinnedMeshRenderer skin)
        {
            var ids = Array.ConvertAll(skin.bones, BoneId);
            Array.Sort(ids);
            return ids;
        }

        internal static void Capture(GameObject root)
        {
            if (active == null) return;
            active.capture = new Dictionary<string, Site>();
            active.rigs.Add(new Rig(root));
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                string key = TransformKey(renderer.transform, root.transform) + "|" + renderer.GetType().FullName +
                    "|" + Array.IndexOf(renderer.GetComponents<Renderer>(), renderer);
                var site = new Site
                {
                    renderer = renderer,
                    path = renderer.transform == root.transform ? root.name :
                        AnimationUtility.CalculateTransformPath(renderer.transform, root.transform)
                };
                if (renderer is SkinnedMeshRenderer skin)
                {
                    site.rootBone = BoneId(skin.rootBone);
                    site.palette = Palette(skin);
                }
                var mesh = RenderMesh(renderer);
                if (mesh != null) for (int i = 0; i < mesh.blendShapeCount; i++) site.shapes[mesh.GetBlendShapeName(i)] = mesh.GetBlendShapeName(i);
                active.capture.Add(key, site);
            }
        }

        internal static void TrackInMemoryCopy(Object asset)
        {
            if (active?.Result.inMemoryOnly == true && !EditorUtility.IsPersistent(asset))
                active.transient.Add(asset);
        }

        internal static void RecordShapeChanges(SkinnedMeshRenderer renderer, Dictionary<string, string> renamed,
            string[] originals, Dictionary<int, List<int>> merges)
        {
            if (active?.capture == null) return;
            var site = active.capture.Values.FirstOrDefault(s => s.renderer == renderer);
            if (site == null) return;
            foreach (var pair in renamed) site.shapes[pair.Key] = pair.Value;
            foreach (var pair in merges)
            {
                var partners = pair.Value.Select(index => originals[index]).ToArray();
                site.mergedPartners[originals[pair.Key]] = partners;
                foreach (var partner in partners) site.shapes.Remove(partner);
            }
        }

        public BuildComparisonResult Run(GameObject source, ProtectionMode? mode = null)
            => Run(source, mode, true);

        public BuildComparisonResult Run(GameObject source, ProtectionMode? mode, bool samplePoses)
        {
            if (active != null || copies.Count != 0) throw new InvalidOperationException("A comparison is already running or completed.");
            if (source == null || !source.scene.IsValid() || PrefabUtility.IsPartOfPrefabAsset(source) || source.GetComponent<VRCAvatarDescriptor>() == null ||
                source.GetComponent<AvatarBuildObfuscator>() == null || !source.GetComponent<AvatarBuildObfuscator>().enabled)
                throw new InvalidOperationException("Select a scene avatar root with an enabled Avatar Build Obfuscator.");
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Wait for the Editor to become idle in Edit mode.");
            Result = new BuildComparisonResult { createdUtc = DateTime.UtcNow.ToString("o"), status = "running", mode = (mode ?? source.GetComponent<AvatarBuildObfuscator>().mode).ToString() };
            Result.poseSamplingEnabled = samplePoses;
            var sourceMemory = Memory(source);
            bool dirty = source.scene.isDirty;
            var dependencies = BuildMetadataInspection.Dependencies(source);
            // Instantiate shares unsaved assets with the source. NDMF's ordinary
            // saver can adopt them into the diagnostics folder we later delete.
            Result.inMemoryOnly = dependencies.Any(asset => !(asset is Component) && !EditorUtility.IsPersistent(asset));
            var sourceFiles = SourceFiles(source, dependencies);
            Result.sourceFilesChecked = sourceFiles.Count;
            scene = EditorSceneManager.NewPreviewScene();
            generatedPath = "Packages/nadena.dev.ndmf/__Generated/AvatarBuildObfuscatorDiagnostics_" + Guid.NewGuid().ToString("N");
            active = this;
            Application.LogCallback listener = (message, stack, type) =>
            {
                if ((type == LogType.Error || type == LogType.Assert || type == LogType.Exception) && Result.problems.Count < 200)
                    Problem("other", "Unity error observed during comparison: " + message);
            };
            Application.logMessageReceived += listener;
            try
            {
                using (PackageUpdates.DuringBuild())
                {
                    for (int i = 0; i < 2; i++)
                    {
                        EditorUtility.DisplayProgressBar("Avatar Build Obfuscator", i == 0 ? "Building baseline copy…" : "Building obfuscated copy…", i * .4f);
                        var copy = Object.Instantiate(source); copies.Add(copy);
                        SceneManager.MoveGameObjectToScene(copy, scene);
                        copy.name = source.name; copy.SetActive(true);
                        foreach (var t in copy.GetComponentsInChildren<Transform>(true))
                            if (PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject)) PrefabUtility.UnpackPrefabInstance(t.gameObject, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                        if (i == 0) foreach (var marker in copy.GetComponentsInChildren<AvatarBuildObfuscator>(true)) Object.DestroyImmediate(marker);
                        else if (mode.HasValue) copy.GetComponent<AvatarBuildObfuscator>().mode = mode.Value;
                        capture = null;
                        var outputFolder = Result.inMemoryOnly ? null : generatedPath + "/" + i;
                        using (new OverrideTemporaryDirectoryScope(outputFolder)) AvatarProcessor.ProcessAvatar(copy);
                        if (capture == null || capture.Values.Any(s => s.renderer == null)) throw new InvalidOperationException("Renderer capture is incomplete after preprocessing.");
                        sites.Add(capture);
                        CheckBindings(copy);
                        copy.SetActive(false);
                    }
                    CompareGeometry();
                }
                bool incomplete = Result.geometrySamples == 0 || Result.rigStatus == Skipped ||
                    (samplePoses && Result.rigStatus == Passed && (Result.torsoStatus == Skipped ||
                        Result.armStatus == Skipped || Result.legStatus == Skipped));
                Result.status = Result.problems.Count != 0 ? Different : incomplete ? Skipped : "sample-checks-passed";
            }
            catch (Exception e)
            {
                Result.status = "failed"; Result.error = e.ToString();
            }
            finally
            {
                Application.logMessageReceived -= listener;
                ReleaseBuffers();
                active = null;
                EditorUtility.ClearProgressBar();
                try
                {
                    Result.sourceMemoryUnchanged = source != null && dirty == source.scene.isDirty && sourceMemory == Memory(source);
                    Result.sourceFilesUnchanged = sourceFiles.All(p => File.Exists(p.Key) && Digest(p.Key) == p.Value);
                }
                catch (Exception e) { Problem("source", "Source verification incomplete: " + e.Message); }
                if (!Result.sourceMemoryUnchanged || !Result.sourceFilesUnchanged)
                { Problem("source", "Source memory or saved dependency files changed during the check. No automatic restore was attempted."); Result.status = "source-change-detected"; }
                var folder = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Library/AvatarBuildObfuscator/Diagnostics");
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "latest.json"), JsonUtility.ToJson(Result, true));
            }
            return Result;
        }

        private static string Memory(GameObject source) => string.Join("\n", source.GetComponentsInChildren<Component>(true).Where(c => c != null)
            .Select(c => c.GetInstanceID() + ":" + EditorJsonUtility.ToJson(c))) + "\n" + string.Join(";", source.GetComponentsInChildren<Transform>(true).Select(t => t.GetInstanceID() + ":" + t.GetSiblingIndex() + ":" + t.gameObject.activeSelf));

        private static Mesh RenderMesh(Renderer renderer) => renderer is SkinnedMeshRenderer skin ? skin.sharedMesh :
            renderer is MeshRenderer && renderer.GetComponent<MeshFilter>() != null ? renderer.GetComponent<MeshFilter>().sharedMesh : null;

        private static Dictionary<string, string> SourceFiles(GameObject source, IEnumerable<Object> dependencies)
        {
            var paths = dependencies.Select(AssetDatabase.GetAssetPath).Append(source.scene.path)
                .Where(p => !string.IsNullOrEmpty(p) && (p.StartsWith("Assets/", StringComparison.Ordinal) || p.StartsWith("Packages/", StringComparison.Ordinal)))
                .SelectMany(p => new[] { p, p + ".meta" }).Where(File.Exists).Distinct().ToArray();
            return paths.ToDictionary(Path.GetFullPath, Digest, StringComparer.OrdinalIgnoreCase);
        }

        private static string Digest(string path)
        {
            using (var sha = SHA256.Create()) using (var stream = File.OpenRead(path)) return Convert.ToBase64String(sha.ComputeHash(stream));
        }

        private static bool MatchesSdkMuscleMask(AvatarMask mask, AvatarMask template)
        {
            if (template == null || mask.name != template.name || mask.transformCount != template.transformCount)
                return false;
            for (int i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
                if (mask.GetHumanoidBodyPartActive((AvatarMaskBodyPart)i) != template.GetHumanoidBodyPartActive((AvatarMaskBodyPart)i))
                    return false;
            for (int i = 0; i < mask.transformCount; i++)
                if (mask.GetTransformActive(i) != template.GetTransformActive(i)) return false;
            return true;
        }

        private void CheckBindings(GameObject copy)
        {
            var dependencies = BuildMetadataInspection.Dependencies(copy);
            var clipRoots = new Dictionary<AnimationClip, HashSet<GameObject>>();
            void AddController(RuntimeAnimatorController controller, GameObject owner)
            {
                if (controller == null) return;
                foreach (var clip in controller.animationClips)
                {
                    if (clip == null) continue;
                    if (!clipRoots.TryGetValue(clip, out var owners))
                        clipRoots[clip] = owners = new HashSet<GameObject>();
                    owners.Add(owner);
                }
            }
            var animators = copy.GetComponentsInChildren<Animator>(true);
            foreach (var animator in animators) AddController(animator.runtimeAnimatorController, animator.gameObject);
            var descriptor = copy.GetComponent<VRCAvatarDescriptor>();
            if (descriptor != null)
            {
                var layers = descriptor.baseAnimationLayers ?? Array.Empty<VRCAvatarDescriptor.CustomAnimLayer>();
                var special = descriptor.specialAnimationLayers ?? Array.Empty<VRCAvatarDescriptor.CustomAnimLayer>();
                foreach (var layer in layers.Concat(special)) AddController(layer.animatorController, copy);
            }
            // NDMF saves its own copies. Their GUIDs differ from the SDK asset,
            // so compare the mask contract and each unresolved entry to the template.
            var templatePath = AssetDatabase.GUIDToAssetPath("2bd8e9669f928cb47854a2dd69b5c54f");
            var template = string.IsNullOrEmpty(templatePath) ? null : AssetDatabase.LoadAssetAtPath<AvatarMask>(templatePath);
            foreach (var mask in dependencies.OfType<AvatarMask>())
            {
                bool musclesOnly = MatchesSdkMuscleMask(mask, template);
                for (int i = 0; i < mask.transformCount; i++)
                {
                    string path = mask.GetTransformPath(i);
                    if (!string.IsNullOrEmpty(path) && copy.transform.Find(path) == null &&
                        !animators.Any(a => a.transform.Find(path) != null))
                    {
                        if (musclesOnly && !mask.GetTransformActive(i) && path == template.GetTransformPath(i))
                        { Result.sdkMaskPlaceholders++; continue; }
                        Result.missingBindings++;
                        Problem("binding", "Unresolved AvatarMask path: " + mask.name + " / " + path);
                    }
                }
            }
            foreach (var clip in dependencies.OfType<AnimationClip>().Distinct())
            {
                string path = AssetDatabase.GetAssetPath(clip);
                if (clip.name.StartsWith("proxy_", StringComparison.OrdinalIgnoreCase) || path.StartsWith("Packages/com.vrchat.", StringComparison.Ordinal) ||
                    path.IndexOf("/VRCSDK/", StringComparison.OrdinalIgnoreCase) >= 0 || path == "Resources/unity_builtin_extra" || path == "Library/unity default resources") continue;
                // Child Animator bindings are relative to that Animator, not always the avatar root.
                if (!clipRoots.TryGetValue(clip, out var roots)) roots = new HashSet<GameObject> { copy };
                foreach (var binding in AnimationUtility.GetCurveBindings(clip).Concat(AnimationUtility.GetObjectReferenceCurveBindings(clip)))
                {
                    if (IsDurationPlaceholder(clip, binding)) { Result.knownDurationPlaceholders++; continue; }
                    foreach (var owner in roots)
                    {
                        var target = AnimationUtility.GetAnimatedObject(owner, binding);
                        if (target != null && (!GuardProcessor.IsShapeBinding(binding) ||
                            target is SkinnedMeshRenderer skin && skin.sharedMesh != null &&
                            skin.sharedMesh.GetBlendShapeIndex(binding.propertyName.Substring(11)) >= 0)) continue;
                        Result.missingBindings++;
                        var key = target is Renderer renderer
                            ? sites[sites.Count - 1].FirstOrDefault(p => p.Value.renderer == renderer).Key : null;
                        Problem("binding", "Unresolved animation binding: " + owner.name + " / " + clip.name +
                            " / " + binding.path + " / " + binding.propertyName, key);
                    }
                }
            }
        }

        public static bool IsDurationPlaceholder(AnimationClip clip, EditorCurveBinding binding)
        {
            if (binding.path != "$AvatarOptimizerClipLengthDummy$" || binding.type != typeof(GameObject) || binding.propertyName != "m_IsActive" || binding.isPPtrCurve) return false;
            var curve = AnimationUtility.GetEditorCurve(clip, binding);
            return curve != null && curve.length > 0 && curve.keys.All(k => k.value == 1f && Mathf.Abs(k.time - clip.length) <= .000001f);
        }

        private void CompareGeometry()
        {
            bool canPose = CheckRig();
            if (!new HashSet<string>(sites[0].Keys).SetEquals(sites[1].Keys))
            { Problem("geometry", "Upstream renderer identities differ between the two builds; automatic geometry pairing is unavailable."); return; }
            foreach (var key in sites[0].Keys)
            {
                var a = sites[0][key]; var b = sites[1][key];
                var materialsA = a.renderer.sharedMaterials; var materialsB = b.renderer.sharedMaterials;
                if (materialsA.Length != materialsB.Length) Problem("material", "Material slot count changed: " + key, key);
                else for (int i = 0; i < materialsA.Length; i++)
                {
                    var left = materialsA[i]; var right = materialsB[i];
                    if ((left == null) != (right == null)) { Problem("material", "Material reference missing: " + key + " / " + i, key); continue; }
                    if (left == null) continue;
                    Result.materialPairs++;
                    if (left.shader != null && right.shader == null) Problem("material", "Shader reference missing: " + key + " / " + i, key);
                    var names = new HashSet<string>(right.GetTexturePropertyNames());
                    foreach (var property in left.GetTexturePropertyNames())
                        if (left.GetTexture(property) != null && (!names.Contains(property) || right.GetTexture(property) == null))
                            Problem("material", "Texture reference missing: " + key + " / " + property, key);
                }
                if (!(a.renderer is SkinnedMeshRenderer sa) || !(b.renderer is SkinnedMeshRenderer sb)) continue;
                if (a.rootBone != BoneId(sa.rootBone) || b.rootBone != BoneId(sb.rootBone) ||
                    !a.palette.SequenceEqual(Palette(sa)) || !b.palette.SequenceEqual(Palette(sb)))
                    Problem("skin", "Skinning references changed: " + key, key);
                if ((sa.sharedMesh == null) != (sb.sharedMesh == null)) Problem("geometry", "Mesh reference missing: " + key, key);
                if (sa.sharedMesh == null || sb.sharedMesh == null) continue;
                Result.rendererPairs++;
                CompareMesh(sa, sb, key);
                int sampled = 0;
                // Prioritize one merged group, then sample independent shapes on this renderer.
                foreach (var shape in b.mergedPartners.Keys.Take(1).Concat(b.shapes.Keys.Where(s => !b.mergedPartners.ContainsKey(s))))
                {
                    if (!a.shapes.TryGetValue(shape, out var original)) continue;
                    int ia = sa.sharedMesh.GetBlendShapeIndex(original);
                    int ib = sb.sharedMesh.GetBlendShapeIndex(b.shapes[shape]);
                    if (ia < 0 || ib < 0) continue;
                    bool merged = b.mergedPartners.TryGetValue(shape, out var partners);
                    var indices = merged ? partners.Select(sa.sharedMesh.GetBlendShapeIndex).ToArray() : Array.Empty<int>();
                    if (indices.Any(index => index < 0))
                    {
                        Problem("shape", "Missing merge inputs: " + key + " / " + shape, key);
                        continue;
                    }
                    float wa = sa.GetBlendShapeWeight(ia), wb = sb.GetBlendShapeWeight(ib);
                    var previous = indices.Select(sa.GetBlendShapeWeight).ToArray();
                    try
                    {
                        float weight = Mathf.Approximately(wa, 37) ? 73 : 37;
                        sa.SetBlendShapeWeight(ia, weight);
                        foreach (int index in indices) sa.SetBlendShapeWeight(index, weight);
                        sb.SetBlendShapeWeight(ib, weight);
                        CompareMesh(sa, sb, key, shape: shape, weight: weight);
                        Result.shapeSamples++;
                        if (merged) Result.mergedShapeSamples++;
                    }
                    finally
                    {
                        sa.SetBlendShapeWeight(ia, wa);
                        for (int i = 0; i < indices.Length; i++) sa.SetBlendShapeWeight(indices[i], previous[i]);
                        sb.SetBlendShapeWeight(ib, wb);
                    }
                    if (++sampled == 4) break;
                }
            }
            if (Result.geometrySamples > 0 && canPose && Result.poseSamplingEnabled)
            {
                EditorUtility.DisplayProgressBar("Avatar Build Obfuscator", "Comparing Humanoid poses…", .9f);
                ComparePoses();
            }
        }

        // Three additional poses can involve millions of triangle corners.
        // Use two buffers for the session and transform each vertex only once.
        private sealed class BakeBuffer
        {
            public readonly Mesh mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            public readonly List<Vector3> vertices = new List<Vector3>();
            public readonly List<Vector3> normals = new List<Vector3>();
            public readonly List<int> indices = new List<int>();

            public void Bake(SkinnedMeshRenderer renderer, Transform root)
            {
                mesh.Clear(false);
                renderer.BakeMesh(mesh);
                mesh.GetVertices(vertices);
                mesh.GetNormals(normals);
                var toRoot = root.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                var normalMatrix = toRoot.inverse.transpose;
                for (int i = 0; i < vertices.Count; i++) vertices[i] = toRoot.MultiplyPoint3x4(vertices[i]);
                for (int i = 0; i < normals.Count; i++) normals[i] = normalMatrix.MultiplyVector(normals[i]).normalized;
            }
        }

        private BakeBuffer leftBuffer, rightBuffer;

        private void ReleaseBuffers()
        {
            if (leftBuffer != null) Object.DestroyImmediate(leftBuffer.mesh);
            if (rightBuffer != null) Object.DestroyImmediate(rightBuffer.mesh);
            leftBuffer = rightBuffer = null;
        }

        private void CompareMesh(SkinnedMeshRenderer a, SkinnedMeshRenderer b, string key,
            string pose = null, string shape = null, float weight = 0)
        {
            string label = key + (shape != null ? " / " + shape : pose != null ? " / " + pose : "");
            string category = shape != null ? "shape" : "geometry";
            var left = leftBuffer ?? (leftBuffer = new BakeBuffer());
            var right = rightBuffer ?? (rightBuffer = new BakeBuffer());
            left.Bake(a, Baseline.transform);
            right.Bake(b, Obfuscated.transform);
            if (left.mesh.subMeshCount != right.mesh.subMeshCount)
            { Problem(category, "Submesh count changed: " + label, key, pose, shape, weight); return; }
            float error = 0, normalError = 0;
            (int x, int y, int sub) positionPeak = (-1, -1, -1), normalPeak = (-1, -1, -1);
            bool sampled = false, invalid = left.normals.Count != right.normals.Count;
            bool normals = left.normals.Count == left.vertices.Count && right.normals.Count == right.vertices.Count;
            for (int sub = 0; sub < left.mesh.subMeshCount; sub++)
            {
                var topology = left.mesh.GetTopology(sub);
                if (topology != right.mesh.GetTopology(sub))
                { Problem(category, "Submesh topology changed: " + label, key, pose, shape, weight); return; }
                if (topology != MeshTopology.Triangles) continue;
                left.mesh.GetTriangles(left.indices, sub);
                right.mesh.GetTriangles(right.indices, sub);
                if (left.indices.Count != right.indices.Count)
                { Problem(category, "Triangle count changed: " + label, key, pose, shape, weight); return; }
                for (int i = 0; i < left.indices.Count; i++)
                {
                    sampled = true;
                    int x = left.indices[i], y = right.indices[i];
                    float distance = (left.vertices[x] - right.vertices[y]).sqrMagnitude;
                    if (!Finite(distance)) invalid = true;
                    else if (distance > error) { error = distance; positionPeak = (x, y, sub); }
                    if (!normals) continue;
                    float n = (left.normals[x] - right.normals[y]).sqrMagnitude;
                    if (!Finite(n)) invalid = true;
                    else if (n > normalError) { normalError = n; normalPeak = (x, y, sub); }
                }
            }
            if (!sampled) return;
            error = Mathf.Sqrt(error);
            normalError = Mathf.Sqrt(normalError);
            Result.geometrySamples++;
            Result.maximumPositionError = Mathf.Max(Result.maximumPositionError, error);
            Result.maximumNormalError = Mathf.Max(Result.maximumNormalError, normalError);
            if (!invalid && error <= .0002f && normalError <= .002f) return;
            var issue = Problem(category, "Geometry differs: " + label + " / position " + error + " / normal " + normalError,
                key, pose, shape, weight);
            issue.positionError = error;
            issue.normalError = normalError;
            if (invalid) return;
            // Palette and vertex shuffling can change indices. Pair corners from
            // the same triangle, without assuming equal vertex IDs on both sides.
            var peak = error > .0002f ? positionPeak : normalPeak;
            if (peak.x < 0) return;
            issue.markerMetric = error > .0002f ? "position" : "normal";
            issue.submesh = peak.sub;
            issue.baselineVertex = peak.x;
            issue.obfuscatedVertex = peak.y;
            issue.baselinePoint = left.vertices[peak.x];
            issue.obfuscatedPoint = right.vertices[peak.y];
        }

        public Texture2D Render(bool obfuscated)
        {
            var target = obfuscated ? Obfuscated : Baseline;
            if (target == null) return null;
            foreach (var copy in copies) copy.SetActive(copy == target);
            var bounds = new Bounds(target.transform.position, Vector3.zero);
            foreach (var renderer in target.GetComponentsInChildren<Renderer>()) bounds.Encapsulate(renderer.bounds);
            var go = new GameObject("ABO diagnostic camera"); SceneManager.MoveGameObjectToScene(go, scene);
            var camera = go.AddComponent<Camera>(); camera.enabled = false; camera.scene = scene;
            camera.overrideSceneCullingMask = EditorSceneManager.GetSceneCullingMask(scene);
            var lightObject = new GameObject("ABO diagnostic light"); lightObject.transform.SetParent(go.transform, false);
            var light = lightObject.AddComponent<Light>(); light.type = LightType.Directional; light.intensity = 1;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.17f, .17f, .17f, 1);
            camera.transform.position = bounds.center + Vector3.forward * Mathf.Max(1, bounds.extents.magnitude * 2.8f); camera.transform.LookAt(bounds.center);
            var animator = target.GetComponent<Animator>();
            if (animator != null && animator.isHuman)
            {
                var head = animator.GetBoneTransform(HumanBodyBones.Head);
                var foot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                if (head != null && foot != null)
                {
                    var center = (head.position + foot.position) * .5f;
                    float height = Vector3.Distance(head.position, foot.position);
                    var left = animator.GetBoneTransform(HumanBodyBones.LeftHand); var right = animator.GetBoneTransform(HumanBodyBones.RightHand);
                    camera.orthographic = true;
                    camera.orthographicSize = Mathf.Max(.5f, height * .75f, left != null && right != null ? Vector3.Distance(left.position, right.position) * .6f : 0);
                    camera.transform.position = center + Vector3.forward * Mathf.Max(2, height * 3); camera.transform.LookAt(center);
                }
            }
            camera.nearClipPlane = .01f; camera.farClipPlane = 100;
            var render = RenderTexture.GetTemporary(512, 512, 24); var previous = RenderTexture.active;
            try
            {
                camera.targetTexture = render; camera.Render(); RenderTexture.active = render;
                var texture = new Texture2D(512, 512, TextureFormat.RGBA32, false); texture.ReadPixels(new Rect(0, 0, 512, 512), 0, 0); texture.Apply(); transient.Add(texture); return texture;
            }
            finally { camera.targetTexture = null; RenderTexture.active = previous; RenderTexture.ReleaseTemporary(render); Object.DestroyImmediate(go); target.SetActive(false); }
        }

        public void Dispose()
        {
            if (active == this) active = null;
            ReleaseBuffers();
            foreach (var copy in copies) BuildAuditCompletion.Forget(copy);
            if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
            foreach (var item in transient)
                if (item != null && !EditorUtility.IsPersistent(item)) Object.DestroyImmediate(item);
            transient.Clear();
            copies.Clear(); sites.Clear(); rigs.Clear(); capture = null;
            if (!string.IsNullOrEmpty(generatedPath) && generatedPath.StartsWith("Packages/nadena.dev.ndmf/__Generated/AvatarBuildObfuscatorDiagnostics_", StringComparison.Ordinal))
                AssetDatabase.DeleteAsset(generatedPath);
            generatedPath = null;
        }
    }
}
