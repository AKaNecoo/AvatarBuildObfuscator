// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AvatarTools.Obfuscation.Editor;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        public static string RunDiagnostics(string output)
        {
            results = new Results();
            Run("Bone palettes preserve several posed meshes and source data", () => BonePalette("ordinary"));
            Run("Two-bone palettes keep the padding slot and skip the remap", () => BonePalettePadding(2));
            Run("Sparse influences retain their original padding bone", () => BonePalettePadding(5));
            Run("Bone palettes work independently of resource renaming", () => BonePalette("no-renaming"));
            Run("Shared mesh palettes update every renderer", () => BonePalette("sharing"));
            Run("One manual exclusion preserves the shared palette", () => BonePalette("manual"));
            Run("Incomplete bone arrays preserve their original palette", () => BonePalette("incomplete"));
            Run("Conservative custom-shader palettes remain intact", () => BonePalette("custom"));
            Run("Aggressive custom-shader palettes can be remapped", () => BonePalette("aggressive"));
            Run("Manual vertex-order preservation works on shared meshes", VertexPreservation);
            Run("Manual UV exclusion retains coordinates and pixels", () => UvUnsupported("manual"));
            foreach (string shader in new[] { "Unlit/Transparent", "Unlit/Transparent Cutout" })
            {
                var name = shader;
                Run("UV rotation retains GPU output: " + name, () => UvRotation(TextureWrapMode.Clamp, name));
            }
            Run("Metadata scanner matches materials and hierarchy", MetadataScanner);
            Run("Metadata scanner rejects path-like fingerprints", InvalidFingerprint);
            Run("Metadata readback distinguishes duplicate, inconsistent and removed fields", MetadataConflicts);
            Run("Local history lookup validates full IDs and deletes only the selected fixture", LocalHistorySelection);
            Run("Preset apply cannot overwrite identity or object references", PresetIsolation);
            Run("Only the exact constant optimizer duration sentinel is classified", DurationPlaceholder);
            Run("Comparison samples all group members and unrelated renderers together", CompareMergedShapes);
            Run("NDMF comparison remaps selected accessory bindings on the build copy only", () => CompareAccessoryNames(false));
            Run("NDMF comparison bakes only the confirmed accessory and respects mesh swaps", () => CompareAccessoryNames(true));
            Run("A root-level name cannot hide a broken nested Animator binding", NestedBindingMismatch);
            Run("Retained names report MMD and explicit exclusions separately", AuditRetentionReasons);
            Run("Shape evidence is local to each Animator root and survives SDK completion", TraceScopedClips);
            Run("Shape evidence uses original SDK references and slots", TraceSdkInputs);
            Run("Shape evidence records baking, pruning and merging without changing coverage", TraceShapeReductions);
            Run("Ambiguous paths, swaps, proxies and unknown drivers remain separate", TraceAmbiguousInputs);
            Run("MMD hints are independent of protected paths and selected exceptions", TraceMmdRules);
            Run("An inactive audit does not capture input shapes or influence output", TraceAuditIsolation);
            Run("An empty same-name sibling makes a shape path uncertain", TraceSiblingAmbiguity);
            Run("Inactive shape processing and MMD opt-out do not imply a protected table", TraceDisabledShapeActions);
            Run("Coverage tracks actual assignments even for obfuscated-looking input names", NameCoverage);
            Run("Coverage recounts late changes and skips removed shapes and metadata", LateCoverage);
            Run("Deterministic fingerprints keep separate build histories", RepeatedAudit);
            foreach (ProtectionMode mode in Enum.GetValues(typeof(ProtectionMode)))
            {
                Run("Humanoid pose groups and source restoration: " + mode, () => CompareRig(mode, true));
                Run("Humanoid bindings without pose sampling: " + mode, () => CompareRig(mode, false));
            }
            Run("Missing geometry is not a successful comparison", CompareNoGeometry);
            Run("Custom mask paths remain errors even on a namesake mask", CompareCustomMask);
            Run("Pose sampling detects a skinning mismatch and restores the previews", CompareBadSkin);
            Run("Lost Humanoid Avatar is a difference", CompareLostRig);
            Run("Empty submeshes cannot inherit a previous sample", CompareEmptySubmesh);
            Run("Bone targets resolve only in their own preview session", CompareBoneLocation);
            Run("Peak marker follows the moved corner in both images", () => ComparePeak("position"));
            Run("Normal-only differences retain a matching vertex pair", () => ComparePeak("normal"));
            Run("Hidden shape replay restores original weights", () => ComparePeak("shape"));
            Run("Hierarchy audit records the rule that protected each path", HierarchyAudit);
            Run("Humanoid fallback identifies skinning and skeleton paths", HumanoidFallbackAudit);
            Run("Diagnosis 01 - symptom options exclude identity and disabled operations", DiagnosisPlans);
            Run("Diagnosis 02 - no enabled options skips both comparisons", DiagnosisDisabled);
            Run("Diagnosis 03 - live source and invalid selection are rejected for overrides", DiagnosisSourceGuard);
            Run("Diagnosis 04 - two NDMF comparisons isolate MMD settings and reports", DiagnosisMmd);
            Run("Diagnosis 05 - NDMF skin trial changes actual palette work on copies only", DiagnosisSkin);
            Run("Diagnosis 06 - unresolved NDMF baseline bindings stay separate", DiagnosisBindings);
            Run("Diagnosis 07 - missing evidence and coverage changes prevent attribution", DiagnosisEvidence);
            Run("Diagnosis 08 - diagnosis controls and results in three languages", DiagnosisPanel);
            Run("Diagnosis 09 - cancellation before, between and after builds releases copies", DiagnosisCancel);
            Run("Diagnosis 10 - cancellation cannot hide a source change", DiagnosisCancelSource);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            File.WriteAllText(output, JsonUtility.ToJson(results, true)); return JsonUtility.ToJson(results, true);
        }

        private static GameObject ComparisonRig(out SkinnedMeshRenderer skin)
        {
            var root = HumanoidFixture();
            var animator = root.GetComponent<Animator>();
            root.AddComponent<VRCAvatarDescriptor>();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.shuffleGameObjectOrder = marker.reorderMeshVertices = marker.reorderBonePalette = true;
            var bones = new[] { HumanBodyBones.Spine, HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperLeg }
                .Select(animator.GetBoneTransform).ToArray();
            var mesh = Mesh();
            skin = Renderer(root, "Suit", mesh);
            skin.rootBone = animator.GetBoneTransform(HumanBodyBones.Hips);
            skin.bones = bones;
            var owner = skin.transform;
            mesh.bindposes = bones.Select(b => b.worldToLocalMatrix * owner.localToWorldMatrix).ToArray();
            mesh.boneWeights = Enumerable.Range(0, 3).Select(i => new BoneWeight { boneIndex0 = i, weight0 = 1 }).ToArray();
            skin.sharedMesh = mesh;
            return root;
        }

        private static void CompareRig(ProtectionMode mode, bool sample)
        {
            var root = ComparisonRig(out var skin);
            var original = skin.sharedMesh;
            var pose = root.GetComponentsInChildren<Transform>(true).Select(t => t.localToWorldMatrix).ToArray();
            using (var comparison = new BuildComparison())
            {
                var r = comparison.Run(root, mode, sample);
                Check(r.status == "sample-checks-passed" && r.rigStatus == "passed" && r.humanBonesChecked == 17,
                    JsonUtility.ToJson(r));
                var states = new[] { r.armStatus, r.legStatus, r.torsoStatus };
                Check(states.All(s => s == (sample ? "passed" : "not-sampled")) && r.posedMeshSamples == (sample ? 3 : 0),
                    "Wrong pose coverage: " + JsonUtility.ToJson(r));
                foreach (var copy in new[] { comparison.Baseline, comparison.Obfuscated })
                {
                    var rig = copy.GetComponent<Animator>();
                    foreach (HumanBodyBones slot in Enum.GetValues(typeof(HumanBodyBones)))
                    {
                        if (slot == HumanBodyBones.LastBone) continue;
                        var bone = rig.GetBoneTransform(slot);
                        if (bone == null) continue;
                        var source = root.GetComponent<Animator>().GetBoneTransform(slot);
                        Check(source != null && Vector3.Distance(source.localPosition, bone.localPosition) < .00001f &&
                            Quaternion.Angle(source.localRotation, bone.localRotation) < .1f, "Preview pose not restored: " + slot);
                    }
                }
                Check(r.sourceMemoryUnchanged && r.sourceFilesUnchanged, "Source checks failed");
            }
            Check(ComparisonSourceUnchanged(root, skin, original, pose), "Source pose or mesh changed");
        }

        private static bool ComparisonSourceUnchanged(GameObject root, SkinnedMeshRenderer skin, Mesh original, Matrix4x4[] pose) =>
            original != null && skin.sharedMesh == original && pose.SequenceEqual(
                root.GetComponentsInChildren<Transform>(true).Select(t => t.localToWorldMatrix));

        private static void CompareCustomMask()
        {
            var root = Root();
            root.AddComponent<VRCAvatarDescriptor>();
            Renderer(root, "Body", Mesh("Test"));
            var controller = Controller(root, Clip("Body", "Test"));
            var mask = Track(new AvatarMask { name = "vrc_MusclesOnly", transformCount = 2 });
            mask.SetTransformPath(0, "MissingActive");
            mask.SetTransformActive(0, true);
            mask.SetTransformPath(1, "MissingExcluded");
            mask.SetTransformActive(1, false);
            var layers = controller.layers;
            layers[0].avatarMask = mask;
            controller.layers = layers;
            using (var comparison = new BuildComparison())
            {
                var r = comparison.Run(root);
                Check(r.status == "differences-found" && r.problems.Any(p => p.Contains("MissingActive")) &&
                    r.problems.Any(p => p.Contains("MissingExcluded")) && r.issues.All(x => x.category == "binding"),
                    "Custom mask errors were hidden or misclassified");
            }
        }

        private static void CompareBadSkin()
        {
            var root = ComparisonRig(out var source);
            using (var comparison = new BuildComparison())
            {
                var r = comparison.Run(root, null, false);
                Check(r.status == "sample-checks-passed", "Invalid comparison baseline");
                var skin = comparison.Obfuscated.GetComponentInChildren<SkinnedMeshRenderer>(true);
                var corrupt = Track(Object.Instantiate(skin.sharedMesh));
                var poses = corrupt.bindposes;
                poses[0] = Matrix4x4.Translate(Vector3.right * .25f) * poses[0];
                corrupt.bindposes = poses;
                skin.sharedMesh = corrupt;
                var transforms = comparison.Obfuscated.GetComponentsInChildren<Transform>(true);
                var before = transforms.Select(t => t.localToWorldMatrix).ToArray();
                typeof(BuildComparison).GetMethod("ComparePoses", System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic).Invoke(comparison, null);
                Check(r.armStatus == "differences-found" && r.legStatus == "differences-found" &&
                    r.torsoStatus == "differences-found" && r.maximumPositionError > .01f,
                    "Skinning error went undetected");
                Check(r.issues.Count == r.problems.Count && r.issues.Select(x => x.pose).SequenceEqual(new[] { "torso", "arms", "legs" }),
                    "Pose context was lost");
                foreach (var issue in r.issues)
                {
                    Check(issue.category == "geometry" && issue.path == "Suit" && issue.markerMetric == "position" &&
                        issue.submesh == 0 && issue.baselineVertex >= 0 && issue.obfuscatedVertex >= 0 &&
                        comparison.Locate(issue, true) == skin && comparison.Locate(issue, false) != source &&
                        Mathf.Abs(Vector3.Distance(issue.baselinePoint, issue.obfuscatedPoint) - issue.positionError) < .00001f,
                        "Peak or renderer paired incorrectly");
                }
                comparison.RenderPair("initial", r.issues[0], out var left, out var right);
                bool HasPeak(Texture2D image) => image.GetPixels32().Count(p => p.r == 255 && p.g == 75 && p.b == 32) > 100;
                Check(HasPeak(left) && HasPeak(right), "Missing peak on either side");
                comparison.RenderPair("arms", null, out var nextLeft, out var nextRight);
                Check(left == nextLeft && right == nextRight && !HasPeak(left) && !HasPeak(right),
                    "Old marker remained or preview images leaked");
                Check(before.SequenceEqual(transforms.Select(t => t.localToWorldMatrix)), "Replay changed preview transforms");
                var roundTrip = JsonUtility.FromJson<BuildComparisonResult>(JsonUtility.ToJson(r));
                Check(roundTrip.issues.Count == 3 && roundTrip.issues[0].rendererKey == r.issues[0].rendererKey &&
                    comparison.Locate(roundTrip.issues[0], true) == null, "A detached diagnostic resolved a live renderer");
                Check(before.SequenceEqual(transforms.Select(t => t.localToWorldMatrix)) && source.sharedMesh != corrupt,
                    "Posed or corrupted data escaped the probe");
            }
        }

        private static void CompareBoneLocation()
        {
            var root = ComparisonRig(out _);
            var issue = new ComparisonIssue { category = "rig", boneSlot = (int)HumanBodyBones.Spine };
            using (var comparison = new BuildComparison())
            {
                var result = comparison.Run(root, null, false);
                Check(comparison.LocateTransform(issue, true) == null, "Foreign issue resolved");
                result.issues.Add(issue);
                foreach (bool processed in new[] { false, true })
                {
                    var copy = processed ? comparison.Obfuscated : comparison.Baseline;
                    var target = comparison.LocateTransform(issue, processed);
                    Check(target != null && target == copy.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Spine) &&
                        !target.IsChildOf(root.transform), "Bone targets must stay on the matching preview copy");
                }
                issue.boneSlot = (int)HumanBodyBones.LastBone;
                Check(comparison.LocateTransform(issue, false) == null, "Invalid slot resolved");
            }
        }

        private static void ComparePeak(string kind)
        {
            var root = Root();
            root.AddComponent<VRCAvatarDescriptor>();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.freezeUnusedBlendShapes = marker.pruneEmptyBlendShapes = marker.renameDynamicBlendShapes = false;
            var source = Renderer(root, "Cloth", Mesh("Fold"));
            source.SetBlendShapeWeight(0, 0);
            source.gameObject.SetActive(false);
            using (var comparison = new BuildComparison())
            {
                var result = comparison.Run(root);
                Check(result.status == "sample-checks-passed", "Invalid peak fixture: " + JsonUtility.ToJson(result));
                var left = comparison.Baseline.GetComponentInChildren<SkinnedMeshRenderer>(true);
                var right = comparison.Obfuscated.GetComponentInChildren<SkinnedMeshRenderer>(true);
                var mesh = right.sharedMesh = Track(Object.Instantiate(right.sharedMesh));
                if (kind == "position")
                {
                    var vertices = mesh.vertices; vertices[1] += .5f * Vector3.right; mesh.vertices = vertices;
                }
                else if (kind == "normal")
                {
                    var normals = mesh.normals; normals[2] = Vector3.right; mesh.normals = normals;
                }
                else
                {
                    mesh.ClearBlendShapes();
                    mesh.AddBlendShapeFrame("Fold", 100, new[] { Vector3.zero, Vector3.up, Vector3.zero }, null, null);
                }
                typeof(BuildComparison).GetMethod("CompareGeometry", System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic).Invoke(comparison, null);
                var issue = result.issues.First(x => x.category == (kind == "shape" ? "shape" : "geometry"));
                Check(issue.markerMetric == (kind == "normal" ? "normal" : "position") &&
                    comparison.Locate(issue, false) == left && comparison.Locate(issue, true) == right, "Wrong peak selection");
                comparison.RenderPair("initial", issue, out var a, out var b);
                if (kind == "position")
                {
                    // The shared orthographic view faces -Z. The triangle spans x=0..1.5.
                    int MarkerX(Texture2D image)
                    {
                        var pixels = image.GetPixels32();
                        var ids = Enumerable.Range(0, pixels.Length).Where(i => pixels[i].r == 255 &&
                            pixels[i].g == 75 && pixels[i].b == 32).ToArray();
                        Check(ids.Length > 100, "Peak marker missing");
                        return Mathf.RoundToInt((float)ids.Average(i => i % image.width));
                    }
                    Check(Mathf.Abs(issue.positionError - .5f) < .00001f &&
                        Mathf.Abs(MarkerX(a) - 182) <= 2 && Mathf.Abs(MarkerX(b) - 35) <= 2,
                        "Peak projected onto the wrong corner");
                }
                if (kind == "normal") Check(issue.positionError == 0 && issue.normalError > 1, "Normal-only peak missed");
                if (kind == "shape") Check(issue.shape == "Fold" && issue.weight == 37 &&
                    left.GetBlendShapeWeight(0) == 0 && right.GetBlendShapeWeight(0) == 0, "Shape replay leaked weights");
                Check(!left.gameObject.activeSelf && !right.gameObject.activeSelf && !source.gameObject.activeSelf,
                    "Inspection activated hidden clothing");
            }
        }

        private static void CompareEmptySubmesh()
        {
            var root = Root();
            root.AddComponent<VRCAvatarDescriptor>();
            var islands = Mesh();
            islands.subMeshCount = 2;
            islands.SetTriangles(new[] { 2, 1, 0 }, 1);
            Renderer(root, "TwoParts", islands);
            var empty = Mesh();
            empty.triangles = Array.Empty<int>();
            Renderer(root, "NoTriangles", empty);
            using (var comparison = new BuildComparison())
            {
                var result = comparison.Run(root);
                Check(result.status == "sample-checks-passed" && result.geometrySamples == 1 &&
                    result.posedMeshSamples == 0 && result.rigStatus == "not-applicable", JsonUtility.ToJson(result));
            }
        }

        private static void CompareLostRig()
        {
            var root = ComparisonRig(out _);
            using (var comparison = new BuildComparison())
            {
                var r = comparison.Run(root, null, false);
                Check(r.status == "sample-checks-passed", "Invalid comparison baseline");
                comparison.Obfuscated.GetComponent<Animator>().avatar = null;
                var valid = (bool)typeof(BuildComparison).GetMethod("CheckRig", System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic).Invoke(comparison, null);
                Check(!valid && r.rigStatus == "differences-found" && r.issues.Any(x => x.category == "rig"), "Missing Avatar not reported");
            }
        }

        private static void CompareNoGeometry()
        {
            var root = Root();
            root.AddComponent<VRCAvatarDescriptor>();
            using (var comparison = new BuildComparison())
            {
                var result = comparison.Run(root);
                Check(result.status == "not-sampled" && result.geometrySamples == 0 && result.rigStatus == "not-applicable",
                    "Missing geometry was reported as a pass or mismatch: " + JsonUtility.ToJson(result));
            }
        }

        private static void HierarchyAudit()
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = true;
            marker.renameBones = false;
            var parent = new GameObject("Parent").transform;
            parent.SetParent(root.transform, false);
            var manual = new GameObject("Manual").transform;
            manual.SetParent(parent, false);
            marker.preserveGameObjects = new[] { manual };
            var skin = new GameObject("Skin").transform;
            skin.SetParent(root.transform, false);
            var renderer = Renderer(root, "Visible", Mesh());
            renderer.bones = new[] { skin };
            renderer.rootBone = skin;
            foreach (string name in new[] { "Twin", "Twin", "_AvatarShadowClone", "EventTarget", "Pinned" })
                new GameObject(name).transform.SetParent(root.transform, false);
            var clip = Clip("Pinned", "Shape", "proxy_audit");
            var controller = Controller(root, clip);
            var events = Track(new AnimationClip());
            AnimationUtility.SetAnimationEvents(events, new[] { new AnimationEvent { functionName = "Use", stringParameter = "EventTarget" } });
            controller.layers[0].stateMachine.AddState("Event").motion = events;
            var processor = new GuardProcessor(root, new GuardSettings(marker), value => Track(value));
            var report = processor.Run();
            void CheckReasons()
            {
                var entries = report.AuditEntries.Where(e => e.category == "retained-object-name").ToArray();
                string Reason(string key) => entries.Single(e => e.name == key).reason;
                Check(Reason("Manual") == "Explicit preserved subtree or ancestor" && Reason("Parent") == Reason("Manual"),
                    "Manual ancestor reason lost");
                Check(Reason("Skin") == "Skinning path with bone renaming off" &&
                    Reason("_AvatarShadowClone") == "Reserved name or path separator" &&
                    Reason("EventTarget").Contains("serialized string") && Reason("Pinned") == "SDK proxy animation binding" &&
                    entries.Count(e => e.name == "Twin" && e.reason.StartsWith("Duplicate hierarchy path")) == 2,
                    "Missing protection reasons: " + string.Join(", ", entries.Select(e => e.name + "=" + e.reason)));
            }
            CheckReasons();
            manual.SetParent(root.transform, false);
            Check(new BuildAuditCompletion().OnPreprocessAvatar(root), "SDK completion failed");
            CheckReasons();
        }

        private static void HumanoidFallbackAudit()
        {
            var root = HumanoidFixture();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = true;
            var spine = root.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Spine);
            var helper = new GameObject(spine.name).transform;
            helper.SetParent(spine, false);
            marker.preserveGameObjects = new[] { helper };
            var skin = new GameObject("ExtraSkin").transform;
            skin.SetParent(root.transform, false);
            Renderer(root, "Skinned", Mesh()).bones = new[] { skin };
            var report = Process(root, ProtectionMode.Aggressive);
            var retained = report.AuditEntries.Where(e => e.category == "retained-object-name").ToArray();
            Check(report.RebuiltAvatars == 0 &&
                retained.Any(e => e.name == "RigHead" && e.reason == "Original Avatar human bone path") &&
                retained.Any(e => e.name == "ExtraSkin" && e.reason == "Original Avatar skinning path") &&
                retained.Count(e => e.name == spine.name && e.reason == "Explicit preserved subtree or ancestor") == 2,
                "Original Avatar fallback lost human, skinning or manual protection reasons");
        }

        private static void BonePalettePadding(int count)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.renameAssets = marker.renameGameObjects = false;
            var mesh = Mesh();
            var renderer = Renderer(root, "Skin", mesh);
            var bones = Enumerable.Range(0, count).Select(i =>
            {
                var bone = new GameObject("Joint" + i).transform;
                bone.SetParent(root.transform, false);
                bone.localPosition = Vector3.up * i;
                return bone;
            }).ToArray();
            renderer.bones = bones;
            renderer.rootBone = bones[1];
            var poses = bones.Select(b => b.worldToLocalMatrix).ToArray();
            mesh.bindposes = poses;
            mesh.boneWeights = new[] {
                new BoneWeight { boneIndex0 = 0, weight0 = 1 },
                new BoneWeight { boneIndex0 = count - 1, weight0 = 1 },
                new BoneWeight { boneIndex0 = 0, weight0 = .75f, boneIndex1 = 1, weight1 = .25f }
            };
            var report = Process(root, ProtectionMode.Aggressive);
            var mapped = renderer.bones;
            Check(mapped[0] == bones[0] && renderer.rootBone == bones[1], "Moved the padding slot or changed the root bone");
            Check(renderer.sharedMesh.bindposes.SequenceEqual(mapped.Select(b => poses[Array.IndexOf(bones, b)])), "Misaligned bind poses");
            var weights = renderer.sharedMesh.boneWeights;
            Check(mapped[weights[1].boneIndex0] == bones[count - 1] && mapped[weights[2].boneIndex1] == bones[1], "Wrong weighted bones");
            Check(weights.All(w => w.weight3 == 0 && mapped[w.boneIndex3] == bones[0]), "Changed an implicit zero-weight influence");
            Check(report.ReorderedBonePalettes == (count == 2 ? 0 : 1) &&
                report.RemappedBoneEntries == mapped.Where((b, i) => b != bones[i]).Count(), "Incorrect reorder counts");
            if (count == 2) Check(renderer.sharedMesh == mesh, "Unnecessary copy for a fixed two-bone palette");
            else Check(!mapped.SequenceEqual(bones), "Eligible bones were not shuffled");

            // Vertex 1 uses the hidden bone. Vertex 0 references only the padding bone.
            var clip = Track(new AnimationClip());
            var path = AnimationUtility.CalculateTransformPath(bones[count - 1], root.transform);
            var bindings = new[] { "x", "y", "z" }.Select(axis =>
                EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalScale." + axis)).ToArray();
            var curves = bindings.Select(_ =>
            {
                var curve = new AnimationCurve();
                curve.AddKey(new Keyframe(0, float.NaN));
                return curve;
            }).ToArray();
            AnimationUtility.SetEditorCurves(clip, bindings, curves);
            clip.SampleAnimation(root, 0);
            // Evaluate all four lanes. BakeMesh would also compute bounds over intentionally
            // non-finite vertices, which triggers unrelated native AABB errors.
            float Scale(BoneWeight w) =>
                w.weight0 * mapped[w.boneIndex0].localScale.x + w.weight1 * mapped[w.boneIndex1].localScale.x +
                w.weight2 * mapped[w.boneIndex2].localScale.x + w.weight3 * mapped[w.boneIndex3].localScale.x;
            Check(float.IsNaN(Scale(weights[1])) && Scale(weights[0]) == 1f, "Unexpected hide mask on sparse weights");
        }

        private static void BonePalette(string scenario)
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>(); marker.renameGameObjects = false;
            marker.renameAssets = scenario != "no-renaming";
            var mesh = Mesh(); var renderer = Renderer(root, "Body", mesh);
            var bones = Enumerable.Range(0, 3).Select(i =>
            {
                var go = new GameObject("Bone" + i); go.transform.SetParent(root.transform, false); go.transform.localPosition = Vector3.up * (i * .2f); return go.transform;
            }).ToArray();
            renderer.bones = bones; renderer.rootBone = bones[0];
            mesh.bindposes = bones.Select(b => b.worldToLocalMatrix * renderer.transform.localToWorldMatrix).ToArray();
            mesh.boneWeights = new[] {
                new BoneWeight { boneIndex0=0, boneIndex1=1, weight0=.7f, weight1=.3f },
                new BoneWeight { boneIndex0=1, boneIndex1=2, weight0=.6f, weight1=.4f },
                new BoneWeight { boneIndex0=2, weight0=1f }
            };
            if (scenario == "custom" || scenario == "aggressive") renderer.sharedMaterial = Track(new Material(Shader.Find("Hidden/Internal-Colored")));
            SkinnedMeshRenderer second = null;
            if (scenario == "sharing" || scenario == "manual")
            {
                second = Renderer(root, "Second", mesh); second.bones = bones.ToArray(); second.rootBone = bones[0];
                if (scenario == "manual") marker.preserveBonePaletteRenderers = new[] { second };
            }
            if (scenario == "incomplete") renderer.bones = new[] { bones[0] };
            var originalWeights = mesh.boneWeights; var originalBinds = mesh.bindposes;
            Vector3[][] expected = null;
            if (scenario != "incomplete") expected = new[] { 0f, 11f, -23f }.Select(angle =>
            { bones[1].localRotation = Quaternion.Euler(0, 0, angle); return Baked(renderer).vertices; }).ToArray();
            bones[1].localRotation = Quaternion.identity;
            var report = Process(root, scenario == "aggressive" ? ProtectionMode.Aggressive : ProtectionMode.Conservative);
            bool retained = scenario == "manual" || scenario == "incomplete" || scenario == "custom";
            Check(report.ReorderedBonePalettes == (retained ? 0 : 1), report.Summary);
            Check(mesh.boneWeights.SequenceEqual(originalWeights) && mesh.bindposes.SequenceEqual(originalBinds), "Source skin data changed");
            if (retained) Check(renderer.bones.SequenceEqual(scenario == "incomplete" ? new[] { bones[0] } : bones), "Retained renderer changed");
            else
            {
                Check(!renderer.bones.SequenceEqual(bones) && renderer.sharedMesh != mesh, "No independent palette remap");
                Check(renderer.bones[0] == bones[0], "Changed the implicit padding bone");
                int i = 0;
                foreach (var angle in new[] { 0f, 11f, -23f })
                { bones[1].localRotation = Quaternion.Euler(0, 0, angle); Check(Difference(expected[i++], Baked(renderer).vertices) < 1e-6f, "Posed geometry changed"); }
                if (second != null) Check(second.bones.SequenceEqual(renderer.bones) && second.sharedMesh == renderer.sharedMesh, "Shared renderer palette not updated");
            }
        }

        private static void VertexPreservation()
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>(); marker.reorderMeshVertices = true;
            var source = Mesh(); var a = Renderer(root, "Body", source); var b = Renderer(root, "Other", source);
            marker.preserveVertexOrderRenderers = new Renderer[] { b };
            var report = Process(root); Check(report.ReorderedMeshes == 0 && a.sharedMesh.vertices.SequenceEqual(source.vertices), "Shared preserved vertex order changed");
        }

        private static void MetadataScanner()
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>(); marker.embedOwnershipNotice = marker.embedBuildFingerprint = true;
            var r = Renderer(root, "Body", Mesh()); r.sharedMaterial = Track(new Material(Shader.Find("Unlit/Color")));
            var report = Process(root); var result = BuildMetadataInspection.Inspect(root);
            Check(result.materials == 1 && result.noticeMaterials == 1 && result.fingerprintMaterials == 1, "Material coverage incorrect");
            Check(result.hierarchyNotices == 3 && result.hierarchyFingerprints == 1 && result.fingerprints.Single() == report.BuildFingerprint, "Hierarchy metadata incorrect");
        }

        private static void InvalidFingerprint()
        {
            var root = Root(); var r = Renderer(root, "Body", Mesh()); r.sharedMaterial = Track(new Material(Shader.Find("Unlit/Color")));
            r.sharedMaterial.SetOverrideTag(GuardProcessor.FingerprintTag, "../../outside");
            var result = BuildMetadataInspection.Inspect(root); Check(result.fingerprints.Count == 0 && result.matchingReports.Count == 0, "Untrusted metadata became a path");
        }

        private static void MetadataConflicts()
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = marker.embedBuildFingerprint = marker.embedOwnershipNotice = true;
            marker.randomizeEachBuild = true;
            var renderer = Renderer(root, "Body", Mesh());
            renderer.sharedMaterial = Track(new Material(Shader.Find("Unlit/Color")));
            var processor = new GuardProcessor(root, new GuardSettings(marker), value => Track(value));
            var report = processor.Run();
            Check(report.MetadataCheck.Issues == 0, "Intact notice or fingerprint rejected");
            var tag = root.GetComponentsInChildren<Transform>(true)
                .Single(t => t.name == "BUILD_FINGERPRINT_" + report.BuildFingerprint);
            var duplicate = new GameObject(tag.name);
            duplicate.transform.SetParent(tag.parent);
            var result = BuildMetadataInspection.Inspect(root);
            Check(result.readback.DuplicateHierarchy && result.fingerprints.Count == 1 &&
                result.matchingReports.Count == 0, "Identical hierarchy IDs looked unambiguous");
            Object.DestroyImmediate(duplicate);
            var material = renderer.sharedMaterial;
            material.SetOverrideTag(GuardProcessor.FingerprintTag, Guid.NewGuid().ToString("N"));
            result = BuildMetadataInspection.Inspect(root);
            Check(result.readback.FingerprintConflict && result.readback.NoticeConflict &&
                result.matchingReports.Count == 0, "Conflicting IDs were automatically matched");
            material.SetOverrideTag(GuardProcessor.FingerprintTag, report.BuildFingerprint);
            material.SetOverrideTag(GuardProcessor.NoticeTag, "not a notice");
            result = BuildMetadataInspection.Inspect(root);
            Check(result.readback.InvalidNotices == 1 && !result.CanLookup, "Malformed material notice accepted");
            material.SetOverrideTag(GuardProcessor.NoticeTag, "");
            material.SetOverrideTag(GuardProcessor.FingerprintTag, "");
            Object.DestroyImmediate(tag.parent.gameObject);
            processor.AuditOutput("sdk-preprocess");
            Check(report.MetadataCheck.MissingFingerprints == 2 && report.MetadataCheck.MissingNotices == 2 &&
                report.MetadataMismatches > 0, "Lost material and hierarchy metadata went undetected");
        }

        private static void LocalHistorySelection()
        {
            // Only create synthetic files with exclusive names. Never delete an earlier
            // test's history or the live snapshot, including on a failed assertion.
            string folder = BuildMetadataInspection.ReportsFolder;
            Directory.CreateDirectory(folder);
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
            var lookup = typeof(BuildMetadataInspection).GetMethod("FindReports", flags);
            var remove = typeof(BuildMetadataInspection).GetMethod("TryRemoveHistory", flags);
            FileInfo[] Find(string query) => (FileInfo[])lookup.Invoke(null, new object[] { query });
            string id = "a" + Guid.NewGuid().ToString("N").Substring(1);
            var report = new GuardReport { BuildFingerprint = id, CreatedUtc = DateTime.UtcNow.ToString("o"),
                PackageVersion = "unmanaged", AuditStage = "sdk-preprocess", Mode = "Conservative" };
            bool Remove(FileInfo file) => (bool)remove.Invoke(null, new object[] { file, report });
            var fixtures = new List<string>();
            string Write(string text)
            {
                string path = Path.Combine(folder, id + "-" + Guid.NewGuid().ToString("N") + ".json");
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                using (var writer = new StreamWriter(stream))
                {
                    fixtures.Add(path);
                    writer.Write(text);
                }
                return path;
            }
            try
            {
                string json = JsonUtility.ToJson(report, true);
                string first = Write(json), second = Write(json);
                string mismatch = Write(json.Replace(id, Guid.NewGuid().ToString("N")));
                string malformed = Write("{}");
                var files = Find(id);
                Check(files.Length == 2 && files.Any(f => f.FullName == first) && files.Any(f => f.FullName == second),
                    "Lookup missed a repeat or trusted a mismatched report");
                foreach (string bad in new[] { "", id.Substring(1), id.ToUpperInvariant(), id + "\n", "../" + id, id + ".json" })
                    Check(Find(bad).Length == 0, "Noncanonical lookup input accepted");
                Check(!Remove(new FileInfo(mismatch)) && !Remove(new FileInfo(malformed)) &&
                    !Remove(new FileInfo(Path.Combine(folder, "latest.json"))) &&
                    !Remove(new FileInfo(Path.Combine(Path.GetDirectoryName(folder), Path.GetFileName(first)))),
                    "Unexpected or redirected record accepted for deletion");
                var stale = files.Single(f => f.FullName == first);
                File.AppendAllText(first, " ");
                Check(!Remove(stale) && File.Exists(first), "A changed selection was deleted");
                Check(Remove(files.Single(f => f.FullName == second)) && !File.Exists(second) &&
                    Find(id).Single().FullName == first && File.Exists(mismatch) && File.Exists(malformed),
                    "Deleting one history entry affected a different file");
            }
            finally
            {
                foreach (string path in fixtures) if (File.Exists(path)) File.Delete(path);
            }
        }

        private static void PresetIsolation()
        {
            var a = Root().GetComponent<AvatarBuildObfuscator>(); a.userName = "Private identity"; a.rightsContact = "private@example.org";
            a.reorderBonePalette = false; a.experimentalUvTransform = true; a.renameMmdObjectNames = true;
            var preset = Track(ScriptableObject.CreateInstance<ObfuscationPreset>()); preset.Capture(a);
            Check(!EditorJsonUtility.ToJson(preset).Contains("private@example.org") && !EditorJsonUtility.ToJson(preset).Contains("Private identity"), "Preset leaked identity");
            preset.options.Add(new ObfuscationPreset.Option { property = "userName", enabled = true });
            var b = Root().GetComponent<AvatarBuildObfuscator>(); b.userName = "Other identity"; b.rightsContact = "other@example.org";
            preset.Apply(b);
            Check(b.userName == "Other identity" && b.rightsContact == "other@example.org" && !b.reorderBonePalette && b.experimentalUvTransform && b.renameMmdObjectNames, "Preset overwrote identity or failed to apply operations");
        }

        private static void CheckCoverage(GuardReport report)
        {
            var entries = report.AuditEntries;
            Check(report.NameCoverageVersion == 1 &&
                report.NamedObjects == report.MappedObjects + entries.Count(e => e.category == "retained-object-name") &&
                report.NamedShapeSlots == report.MappedShapeSlots + entries.Count(e => e.category == "retained-shape-name") &&
                report.NamedResources == report.MappedResources + entries.Count(e => !string.IsNullOrEmpty(e.name) &&
                    (e.category == "retained-resource-name" || e.category == "source-resource-reference")) &&
                report.SourceResourceReferences == entries.Count(e => e.category == "source-resource-reference"),
                "Coverage counts disagree with output rows");
        }

        private static void NameCoverage()
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = true;
            marker.renameGameObjects = marker.renameDynamicBlendShapes = marker.renameAssets = false;
            marker.freezeUnusedBlendShapes = false;
            var apparent = new UsernameNameGenerator("Prior").Next();
            var shared = Mesh(apparent);
            shared.name = apparent;
            var a = Renderer(root, apparent, shared);
            Renderer(root, "Second", shared);
            var assigned = Track(new Material(Shader.Find("Unlit/Texture")) { name = apparent });
            a.sharedMaterial = assigned;
            var report = Process(root);
            CheckCoverage(report);
            Check(report.MappedObjects == 0 && report.MappedResources == 0 && report.MappedShapeSlots == 0 &&
                report.NamedObjects == 3 && report.NamedShapeSlots == 2, "Preexisting names were counted as renames");
            Check(report.AuditEntries.Count(e => e.type == "Mesh" && e.name == apparent) == 1 &&
                report.AuditEntries.Any(e => e.type == "Shader") &&
                report.AuditEntries.Count(e => e.category == "retained-shape-name" && e.name == apparent) == 2,
                "Shared mesh, built-in Shader or per-renderer shape counting failed");
        }

        private static void LateCoverage()
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = marker.embedOwnershipNotice = marker.embedBuildFingerprint = true;
            var r = Renderer(root, "Clothes", Mesh("Unused", "Driven"));
            r.sharedMaterial = Track(new Material(Shader.Find("Unlit/Texture")) { name = "Cloth" });
            Controller(root, Clip("Clothes", "Driven"));
            var processor = new GuardProcessor(root, new GuardSettings(marker), a => Track(a));
            var report = processor.Run();
            CheckCoverage(report);
            int mappedObjects = report.MappedObjects;
            Check(report.NamedObjects == 2 && mappedObjects == report.RenamedGameObjects &&
                UsernameNameGenerator.IsGeneratedName(r.name) && report.NamedShapeSlots == 1 &&
                report.MappedShapeSlots == 1 && report.MappedResources >= 3, "Unexpected initial output coverage");
            var mapped = report.MappedResources;
            r.name = "Changed";
            r.sharedMaterial.name = new UsernameNameGenerator("Other").Next();
            var late = new GameObject("Late");
            late.transform.SetParent(root.transform, false);
            processor.AuditOutput("after-late-change");
            CheckCoverage(report);
            Check(report.MappedObjects == mappedObjects - 1 && report.NamedObjects == 3 && report.MappedResources == mapped - 1 &&
                report.AuditEntries.Count(e => e.reason == "Name changed after ABO assignment") == 2 &&
                report.AuditEntries.Any(e => e.name == "Late" && e.reason == "Object added after initial scan"),
                "Late changes were hidden by previous operation counts");
            processor.AuditOutput("repeated");
            CheckCoverage(report);
            Check(report.NamedObjects == 3 && report.MappedResources == mapped - 1, "Counts accumulated across passes");
        }

        private static void RepeatedAudit()
        {
            string user = Guid.NewGuid().ToString("N");
            for (int i = 0; i < 2; i++)
            {
                var root = Root();
                var marker = root.GetComponent<AvatarBuildObfuscator>();
                marker.userName = user;
                marker.auditBuild = marker.embedBuildFingerprint = true;
                Process(root);
                Check(new BuildAuditCompletion().OnPreprocessAvatar(root), "SDK completion failed");
                var records = BuildMetadataInspection.Inspect(root).matchingReports;
                Check(records.Count == i + 1 && records.All(path =>
                    JsonUtility.FromJson<GuardReport>(File.ReadAllText(path)).AuditStage == "sdk-preprocess"),
                    "History lost a deterministic build or duplicated one of its stages");
            }
        }

        private static void CompareAccessoryNames(bool deep)
        {
            var root = Root();
            root.AddComponent<VRCAvatarDescriptor>();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.mode = ProtectionMode.Aggressive;
            marker.deepAccessoryShapes = deep;
            var source = Mesh("閉じる", "開く");
            var target = Renderer(root, "Prop", source);
            target.SetBlendShapeWeight(1, 42);
            var swapped = Renderer(root, "Swap", source);
            var clip = Clip("Prop", "閉じる");
            AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Swap", typeof(SkinnedMeshRenderer), "m_Mesh"),
                new[] { new ObjectReferenceKeyframe { time = 0, value = source } });
            Controller(root, clip);
            var selected = deep ? new[] { "閉じる", "開く" } : new[] { "閉じる" };
            marker.accessoryShapeSelections = new[] { Accessory(target, selected), Accessory(swapped, selected) };
            using (var comparison = new BuildComparison())
            {
                var result = comparison.Run(root, null, false);
                Check(result.status == "sample-checks-passed" && result.sourceMemoryUnchanged && result.sourceFilesUnchanged,
                    JsonUtility.ToJson(result));
                var output = comparison.Obfuscated;
                var mesh = output.transform.Find("Prop").GetComponent<SkinnedMeshRenderer>().sharedMesh;
                var swapMesh = output.transform.Find("Swap").GetComponent<SkinnedMeshRenderer>().sharedMesh;
                Check(mesh.blendShapeCount == (deep ? 1 : 2) && mesh.GetBlendShapeName(0) != "閉じる" &&
                    (deep ? Vector3.Distance(mesh.vertices[0], source.vertices[0]) > .01f : mesh.GetBlendShapeName(1) == "開く") &&
                    swapMesh.blendShapeCount == 2 && swapMesh.GetBlendShapeName(0) == "閉じる" && swapMesh.GetBlendShapeName(1) == "開く",
                    "Accessory reference was lost or mesh swap protection changed");
                var copied = output.GetComponent<Animator>().runtimeAnimatorController.animationClips.Single();
                Check(AnimationUtility.GetCurveBindings(copied).Single().propertyName == "blendShape." + mesh.GetBlendShapeName(0),
                    "Copied animation does not match the selected shape");
            }
            Check(target.sharedMesh == source && source.blendShapeCount == 2 && source.GetBlendShapeName(0) == "閉じる" &&
                source.vertices[0] == Vector3.zero && target.GetBlendShapeWeight(1) == 42 &&
                marker.accessoryShapeSelections[0].renderer == target, "NDMF comparison modified the source");
        }

        private static void TraceScopedClips()
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = true;
            var clip = Clip("Prop", "Open", "Shared");
            var source = Mesh("Open");
            for (int i = 0; i < 2; i++)
            {
                var owner = new GameObject("Owner" + i);
                owner.transform.SetParent(root.transform, false);
                var skin = Renderer(owner, "Prop", source);
                Controller(owner, clip);
                if (i == 1) marker.excludedRenderers = new[] { skin };
            }
            var report = Process(root, ProtectionMode.Aggressive);
            Check(report.ShapeTraceVersion == 1 && report.ShapeTraces.Count == 2 && report.ShapeClips.Count == 2,
                "Lost a reused clip or an input renderer");
            var before = JsonUtility.ToJson(report.ShapeTraces[0]);
            Check(new BuildAuditCompletion().OnPreprocessAvatar(root), "SDK pass failed");
            var loaded = JsonUtility.FromJson<GuardReport>(File.ReadAllText(
                Path.Combine(BuildMetadataInspection.ReportsFolder, "latest.json")));
            Check(loaded.AuditStage == "sdk-preprocess" && loaded.ShapeTraces.Count == 2 && loaded.ShapeClips.Count == 2 &&
                JsonUtility.ToJson(loaded.ShapeTraces[0]) == before, "SDK duplicated or replaced input evidence");
            for (int i = 0; i < 2; i++)
            {
                var record = loaded.ShapeTraces.Single(t => t.path == "Owner" + i + "/Prop");
                var site = loaded.ShapeClips[record.clipSites.Single()];
                Check(record.name == "Open" && site.clip == "Shared" && site.relativeRoot == "Owner" + i &&
                    !site.proxy && !record.ambiguous && record.excluded == (i == 1) &&
                    record.action == (i == 1 ? "retained" : "renamed"), "Nested binding attributed to the wrong root");
            }
            Check(source.GetBlendShapeName(0) == "Open" && clip.name == "Shared", "Input asset changed");
        }

        private static void TraceSdkInputs()
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = marker.shuffleBlendShapeOrder = true;
            var skin = Renderer(root, "Head", Mesh("Jaw", "Lip", "Lid", "LipAndEye"));
            var descriptor = root.AddComponent<VRCAvatarDescriptor>();
            descriptor.VisemeSkinnedMesh = skin;
            descriptor.VisemeBlendShapes = new[] { "Lip", "LipAndEye" };
            descriptor.MouthOpenBlendShapeName = "Jaw";
            var eye = descriptor.customEyeLookSettings;
            eye.eyelidsSkinnedMesh = skin; eye.eyelidsBlendshapes = new[] { 2, 3, -1 };
            descriptor.customEyeLookSettings = eye;
            Controller(root, Clip("Head", "LipAndEye"));
            var report = Process(root, ProtectionMode.Aggressive);
            var rows = report.ShapeTraces;
            Check(rows.Count == 4 && rows.All(t => t.action == "renamed" && t.path == "Head") &&
                rows[0].mouthOpen && !rows[0].viseme && rows[1].viseme && !rows[1].eyelid && rows[2].eyelid &&
                !rows[2].viseme && rows[3].eyelid && rows[3].viseme && rows[3].clipSites.Count == 1 &&
                rows[3].slot == 3 && rows[3].name == "LipAndEye", "SDK fields or original slot identity lost");
        }

        private static void TraceShapeReductions()
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = marker.pruneEmptyBlendShapes = marker.mergeSynchronizedBlendShapes = true;
            var mesh = Mesh("Left", "Right", "Static", "Unused");
            mesh.AddBlendShapeFrame("Zero", 100, new Vector3[3], new Vector3[3], new Vector3[3]);
            Renderer(root, "Prop", mesh).SetBlendShapeWeight(2, 15);
            var clip = Clip("Prop", "Left");
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Prop", typeof(SkinnedMeshRenderer),
                "blendShape.Right"), AnimationCurve.Linear(0, 0, 1, 50));
            Controller(root, clip);
            var report = Process(root, ProtectionMode.Aggressive);
            Check(report.ShapeTraces.Select(t => t.action).SequenceEqual(new[] { "renamed", "merged", "baked", "removed", "empty" }) &&
                report.ShapeTraces[1].clipSites.Single() == report.ShapeTraces[0].clipSites.Single() &&
                report.ShapeClips.Count == 1 && report.NamedShapeSlots == 1 && report.MappedShapeSlots == 1 &&
                !report.AuditEntries.Any(e => e.category == "retained-shape-name"), "Input actions distorted output totals");
        }

        private static void TraceAmbiguousInputs()
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = true;
            root.AddComponent<UnknownShapeDriver>();
            var mesh = Mesh("Open");
            Renderer(root, "Prop", mesh); Renderer(root, "Prop", mesh);
            var clip = Clip("Prop", "Open", "proxy_Sample");
            AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Prop", typeof(SkinnedMeshRenderer), "m_Mesh"),
                new[] { new ObjectReferenceKeyframe { time = 0, value = mesh } });
            Controller(root, clip);
            var report = Process(root);
            Check(report.UnknownShapeDrivers && report.ShapeTraces.Count == 2 &&
                report.ShapeTraces.Select(t => t.rendererIndex).Distinct().Count() == 2 &&
                report.ShapeTraces.All(t => t.ambiguous && t.meshSwap && t.action == "retained" &&
                    report.ShapeClips[t.clipSites.Single()].proxy), "Ambiguity, proxy or unknown driver not reported");
        }

        private static void TraceMmdRules()
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = true;
            var skin = Renderer(root, "Prop", Mesh("飾り", "blink", "Local"));
            marker.preserveBlendShapes = new[] { "Local" };
            marker.accessoryShapeSelections = new[] { Accessory(skin, "飾り") };
            var report = Process(root, ProtectionMode.Aggressive);
            var rows = report.ShapeTraces;
            Check(rows.All(t => t.protectedTable && t.protectedPath && t.clipSites.Count == 0) &&
                rows[0].nameRule == "MMD precaution based on character range" && rows[0].selectedAccessory && rows[0].action == "renamed" &&
                rows[1].nameRule == "MMD-compatible shape name" && rows[1].action == "retained" &&
                rows[2].manual && rows[2].reason == "Explicitly preserved shape" && string.IsNullOrEmpty(rows[2].nameRule),
                "Protection, user selection and name hints were conflated");
        }

        private static void TraceSiblingAmbiguity()
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = true;
            var prop = Renderer(root, "Prop", Mesh("調整"));
            new GameObject("Prop").transform.SetParent(root.transform, false);
            Controller(root, Clip("Prop", "調整"));
            marker.accessoryShapeSelections = new[] { Accessory(prop, "調整") };
            var report = Process(root, ProtectionMode.Aggressive);
            var trace = report.ShapeTraces.Single();
            Check(trace.ambiguous && trace.clipSites.Count == 1 && trace.action == "retained" &&
                report.RenamedAccessoryShapes == 0, "Non-renderer sibling lost ambiguity or released a name");
        }

        private static void TraceDisabledShapeActions()
        {
            var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = marker.allowMmdObfuscation = true;
            marker.freezeUnusedBlendShapes = marker.renameDynamicBlendShapes = false;
            Renderer(root, "Prop", Mesh("開く"));
            Controller(root, Clip("Prop", "開く"));
            var report = Process(root, ProtectionMode.Aggressive);
            var trace = report.ShapeTraces.Single();
            Check(!trace.protectedPath && !trace.protectedTable && trace.action == "retained" &&
                trace.reason == "Shape renaming disabled" && !string.IsNullOrEmpty(trace.nameRule) &&
                report.ShapeClips[trace.clipSites.Single()].relativeRoot == "",
                "MMD hint was treated as the active rule or analysis depended on pruning");
        }

        private static void TraceAuditIsolation()
        {
            string expected = null;
            foreach (var enabled in new[] { false, true })
            {
                var root = Root(); var marker = root.GetComponent<AvatarBuildObfuscator>();
                marker.auditBuild = enabled;
                var skin = Renderer(root, "Prop", Mesh("Motion"));
                Controller(root, Clip("Prop", "Motion"));
                var report = Process(root, ProtectionMode.Aggressive);
                var name = skin.sharedMesh.GetBlendShapeName(0);
                if (!enabled) expected = name;
                Check(name == expected && report.ShapeTraceVersion == (enabled ? 1 : 0) &&
                    report.ShapeTraces.Count == (enabled ? 1 : 0) && report.ShapeClips.Count == (enabled ? 1 : 0),
                    "Audit altered generated names or collected data while disabled");
            }
        }

        private static void AuditRetentionReasons()
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.auditBuild = true;
            Renderer(root, "Face", Mesh("blink", "Local", "調整"));
            var shirt = Renderer(root, "Shirt", Mesh("Sleeve"));
            marker.excludedRenderers = new[] { shirt };
            var report = Process(root, ProtectionMode.Aggressive);
            Check(new BuildAuditCompletion().OnPreprocessAvatar(root), "SDK completion failed");
            Check(report.AuditEntries.Any(e => e.name == "Face" && e.reason == "MMD object path"), "MMD path not identified");
            Check(report.AuditEntries.Any(e => e.name == "blink" && e.reason == "MMD-compatible shape name"), "MMD shape not identified");
            Check(report.AuditEntries.Any(e => e.name == "調整" && e.reason == "MMD precaution based on character range"),
                "Character-range precaution was treated as a confirmed MMD name");
            Check(report.AuditEntries.Any(e => e.name == "Sleeve" && e.reason == "Renderer excluded from shape processing"),
                "Manual exclusion not identified");
        }

        private static void NestedBindingMismatch()
        {
            var root = Root();
            Renderer(root, "Body", Mesh("Drive"));
            var child = new GameObject("Child");
            child.transform.SetParent(root.transform, false);
            Controller(child, Clip("Body", "Drive"));
            root.AddComponent<VRCAvatarDescriptor>();
            using (var comparison = new BuildComparison())
            {
                var result = comparison.Run(root);
                Check(result.status == "differences-found" && result.missingBindings >= 1 &&
                    result.problems.Any(p => p.Contains("Unresolved animation binding: Child /")),
                    "Nested clip accidentally resolved against the avatar root: " + result.error + string.Join(", ", result.problems));
            }
        }

        private static void CompareMergedShapes()
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.freezeUnusedBlendShapes = false;
            marker.mergeSynchronizedBlendShapes = true;
            var face = Renderer(root, "Face", Mesh("Left", "Right", "Center"));
            var other = Renderer(root, "Other", Mesh("Third", "Fourth"));
            var sourceMesh = face.sharedMesh;
            face.SetBlendShapeWeight(0, 11);
            face.SetBlendShapeWeight(1, 11);
            face.SetBlendShapeWeight(2, 11);
            var clip = Clip("Face", "Left");
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Face", typeof(SkinnedMeshRenderer),
                "blendShape.Right"), AnimationCurve.Linear(0, 0, 1, 50));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Face", typeof(SkinnedMeshRenderer),
                "blendShape.Center"), AnimationCurve.Linear(0, 0, 1, 50));
            Controller(root, clip);
            root.AddComponent<VRCAvatarDescriptor>();
            using (var comparison = new BuildComparison())
            {
                var result = comparison.Run(root);
                Check(result.status == "sample-checks-passed", result.error + " " + string.Join(", ", result.problems));
                Check(result.inMemoryOnly, "Unsaved source graph entered the asset saver");
                Check(result.mergedShapeSamples == 1 && result.shapeSamples == 3,
                    "Missing synchronized or independent shape sample: " + result.mergedShapeSamples + "/" + result.shapeSamples);
            }
            Check(sourceMesh != null && face.sharedMesh == sourceMesh && !EditorUtility.IsPersistent(sourceMesh),
                "Diagnostic cleanup adopted or removed a source mesh");
            Check(face.GetBlendShapeWeight(0) == 11 && face.GetBlendShapeWeight(1) == 11 &&
                face.GetBlendShapeWeight(2) == 11 && other.GetBlendShapeWeight(0) == 0, "Source weights changed");
        }

        private static void DurationPlaceholder()
        {
            var clip = Track(new AnimationClip());
            var binding = EditorCurveBinding.FloatCurve("$AvatarOptimizerClipLengthDummy$", typeof(GameObject), "m_IsActive");
            AnimationUtility.SetEditorCurve(clip, binding, AnimationCurve.Constant(1, 1, 1));
            Check(BuildComparison.IsDurationPlaceholder(clip, binding), "Known sentinel not recognized");
            AnimationUtility.SetEditorCurve(clip, binding, AnimationCurve.Linear(0, 0, 1, 1));
            Check(!BuildComparison.IsDurationPlaceholder(clip, binding), "Nonconstant broken binding suppressed");
            var other = EditorCurveBinding.FloatCurve("ActuallyMissing", typeof(GameObject), "m_IsActive");
            AnimationUtility.SetEditorCurve(clip, other, AnimationCurve.Constant(1, 1, 1));
            Check(!BuildComparison.IsDurationPlaceholder(clip, other), "Unknown broken path suppressed");
        }
    }
}
