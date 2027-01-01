// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Linq;
using AvatarTools.Obfuscation.Editor;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        private static void RunSkinnedAccessories()
        {
            Run("Skinned accessories retain sparse influences and deformation", () => JoinedSkins(false, false));
            Run("Skinned accessories map sparse weights by bone identity", () => JoinedSkins(true, false));
            Run("Joined skinned accessories survive vertex and bone permutations", () => JoinedSkins(true, true));
            Run("Skinned accessories keep both renderers when asset saving fails", SkinSaverFailure);
            foreach (string scenario in new[] { "default", "root", "palette", "padding", "duplicate", "pose", "quality", "bounds", "mesh bounds",
                "layout", "motion", "offscreen", "transform", "material", "shape", "cloth", "disabled", "face", "manual",
                "bones", "vertex", "scope", "driver", "lod", "visibility", "enabled", "mesh swap", "too large" })
                Run("Keep separate skinned accessories: " + scenario, () => SeparateSkins(scenario));
        }

        private static SkinnedMeshRenderer[] SkinPair(GameObject avatar, bool large = false)
        {
            var marker = avatar.GetComponent<AvatarBuildObfuscator>();
            marker.renameGameObjects = marker.renameAssets = marker.reorderBonePalette = false;
            marker.freezeUnusedBlendShapes = marker.renameDynamicBlendShapes = false;
            var rig = new GameObject("Rig").transform;
            rig.SetParent(avatar.transform, false);
            var bones = Enumerable.Range(0, 5).Select(i =>
            {
                var bone = new GameObject("Joint" + i).transform;
                bone.SetParent(rig, false);
                bone.localPosition = Vector3.right * (.1f * i);
                return bone;
            }).ToArray();
            var material = Track(new Material(Shader.Find("Unlit/Color")));
            return Enumerable.Range(0, 2).Select(part =>
            {
                var mesh = Track(new Mesh { name = "CharmMesh" + part });
                var positions = part == 0 ? new[] { Vector3.zero, Vector3.right, Vector3.up }
                    : new[] { Vector3.right + Vector3.up, Vector3.up, Vector3.right };
                if (large) Array.Resize(ref positions, 32768);
                mesh.vertices = positions;
                mesh.normals = Enumerable.Repeat(Vector3.forward, positions.Length).ToArray();
                mesh.colors32 = Enumerable.Range(0, positions.Length)
                    .Select(i => new Color32((byte)(i + part * 3), 21, 39, 255)).ToArray();
                mesh.uv = positions.Select(v => (Vector2)v).ToArray();
                mesh.triangles = new[] { 0, 1, 2 };
                mesh.bindposes = bones.Select(b => b.worldToLocalMatrix).ToArray();
                var counts = large ? Enumerable.Repeat((byte)1, positions.Length).ToArray()
                    : part == 0 ? new byte[] { 1, 3, 5 } : new byte[] { 5, 1, 3 };
                var entries = counts.SelectMany((n, v) => Enumerable.Range(0, n).Select(i => new BoneWeight1
                {
                    boneIndex = (part + v + i) % bones.Length,
                    weight = (i + 1 == n ? 65535 >> i : 32768 >> i) / 65535f
                })).ToArray();
                using (var c = new NativeArray<byte>(counts, Allocator.Temp))
                using (var w = new NativeArray<BoneWeight1>(entries, Allocator.Temp)) mesh.SetBoneWeights(c, w);
                var renderer = Renderer(avatar, "Charm" + part, mesh);
                renderer.bones = bones;
                renderer.rootBone = rig;
                renderer.localBounds = new Bounds(Vector3.zero, Vector3.one * 4);
                renderer.sharedMaterial = material;
                return renderer;
            }).ToArray();
        }

        private static void PermuteSkin(SkinnedMeshRenderer renderer, int[] slots)
        {
            var bones = renderer.bones;
            var poses = renderer.sharedMesh.bindposes;
            renderer.bones = slots.Select(i => bones[i]).ToArray();
            renderer.sharedMesh.bindposes = slots.Select(i => poses[i]).ToArray();
        }

        private static void JoinedSkins(bool permute, bool reorder)
        {
            var avatar = Root();
            var pair = SkinPair(avatar);
            var marker = avatar.GetComponent<AvatarBuildObfuscator>();
            marker.mergeSkinnedAccessories = marker.renameAssets = true;
            marker.reorderMeshVertices = marker.reorderBonePalette = reorder;
            if (permute) PermuteSkin(pair[1], new[] { 0, 3, 4, 2, 1 });
            var inputs = pair.Select(p => p.sharedMesh).ToArray();
            var counts = inputs.SelectMany(m => m.GetBonesPerVertex().ToArray()).ToArray();
            var weights = inputs.SelectMany(m => m.GetAllBoneWeights().ToArray()).ToArray();
            var positions = inputs.SelectMany(m => m.vertices).ToArray();
            var sources = pair.Select(p => p.bones).ToArray();
            var bones = sources[0];
            var poses = inputs.Select(m => m.bindposes).ToArray();
            var bounds = pair[0].localBounds;
            var leaf = pair[1].transform;
            var rest = pair.SelectMany(r => Baked(r).vertices).ToArray();
            bones[1].localRotation = Quaternion.Euler(10, 20, 30);
            bones[4].localPosition += Vector3.up * .13f;
            var moved = pair.SelectMany(r => Baked(r).vertices).ToArray();
            var report = Process(avatar);
            Check(report.MergedSkinnedAccessories == 1 && pair[0] != null && pair[1] == null && leaf != null &&
                leaf.parent == avatar.transform && leaf.GetSiblingIndex() == 2, report.Summary + " " + string.Join(" ", report.Notes));
            var survivor = pair[0];
            var result = survivor.sharedMesh;
            Check(!inputs.Contains(result) && UsernameNameGenerator.IsGeneratedName(result.name) &&
                survivor.localBounds.Equals(bounds) && result.bounds.Equals(inputs[0].bounds) &&
                result.GetVertexAttributes().SequenceEqual(inputs[0].GetVertexAttributes()), "Mesh ownership, layout or bounds changed");
            Check(report.ReorderedMeshes == (reorder ? 1 : 0) && report.ReorderedBonePalettes == (reorder ? 1 : 0),
                "Downstream passes did not use the merged mesh exactly once");
            var order = result.colors32.Select(c => (int)c.r).ToArray();
            var slots = survivor.bones.Select(t => Array.IndexOf(bones, t)).ToArray();
            Check(order.Length == 6 && result.triangles.Select(i => order[i]).SequenceEqual(Enumerable.Range(0, 6)) &&
                result.vertices.SequenceEqual(order.Select(i => positions[i])) && slots[0] == 0 &&
                result.bindposes.SequenceEqual(slots.Select(i => poses[0][i])), "Topology, vertex stream or palette correspondence lost");
            var outputCounts = result.GetBonesPerVertex().ToArray();
            var outputWeights = result.GetAllBoneWeights().ToArray();
            Check(outputCounts.SequenceEqual(order.Select(i => counts[i])) && outputWeights.Length == weights.Length,
                "Influence counts changed");
            int offset = 0;
            foreach (int vertex in order)
            {
                int start = counts.Take(vertex).Sum(n => (int)n);
                for (int i = 0; i < counts[vertex]; i++)
                {
                    var influence = outputWeights[offset++];
                    Check(bones[slots[influence.boneIndex]] == sources[vertex / 3][weights[start + i].boneIndex] &&
                        influence.weight == weights[start + i].weight, "Sparse influence changed");
                }
            }
            Check(Difference(Baked(survivor).vertices, order.Select(i => moved[i]).ToArray()) < .00001f,
                "Deformation changed in the posed rig");
            bones[1].localRotation = Quaternion.identity;
            bones[4].localPosition -= Vector3.up * .13f;
            Check(Difference(Baked(survivor).vertices, order.Select(i => rest[i]).ToArray()) < .00001f,
                "Deformation changed in the rest pose");
            Check(inputs.SelectMany(m => m.vertices).SequenceEqual(positions) &&
                inputs[0].bindposes.SequenceEqual(poses[0]) && inputs[1].bindposes.SequenceEqual(poses[1]) &&
                inputs.SelectMany(m => m.GetAllBoneWeights().ToArray()).SequenceEqual(weights), "Source geometry or weights changed");
        }

        private static void SkinSaverFailure()
        {
            var avatar = Root();
            var pair = SkinPair(avatar);
            var inputs = pair.Select(r => r.sharedMesh).ToArray();
            var marker = avatar.GetComponent<AvatarBuildObfuscator>();
            marker.mergeSkinnedAccessories = true;
            bool canceled = false;
            try
            {
                new GuardProcessor(avatar, new GuardSettings(marker), asset =>
                {
                    Track(asset);
                    throw new OperationCanceledException();
                }).Run();
            }
            catch (OperationCanceledException) { canceled = true; }
            Check(canceled && pair.All(r => r != null) && inputs.SequenceEqual(pair.Select(r => r.sharedMesh)),
                "Failed save changed a renderer or the cancellation was lost");
        }

        private static void SeparateSkins(string scenario)
        {
            var avatar = Root();
            var pair = SkinPair(avatar, scenario == "too large");
            var marker = avatar.GetComponent<AvatarBuildObfuscator>();
            if (scenario == "default") Check(!marker.mergeSkinnedAccessories, "Skinned merging enabled by default");
            else marker.mergeSkinnedAccessories = true;
            var target = pair[1];
            var mesh = target.sharedMesh;
            switch (scenario)
            {
                case "root": target.rootBone = target.bones[0]; break;
                case "palette":
                    var joints = target.bones;
                    target.bones = new[] { joints[0], joints[2], joints[1], joints[3], joints[4] };
                    break;
                case "padding": PermuteSkin(target, new[] { 1, 0, 2, 3, 4 }); break;
                case "duplicate": PermuteSkin(target, new[] { 0, 2, 2, 3, 4 }); break;
                case "pose":
                    var poses = mesh.bindposes;
                    poses[2].m03 += .000001f;
                    mesh.bindposes = poses;
                    break;
                case "quality": target.quality = SkinQuality.Bone1; break;
                case "bounds": target.localBounds = new Bounds(Vector3.zero, Vector3.one * 5); break;
                case "mesh bounds": mesh.bounds = new Bounds(Vector3.one, Vector3.one * 2); break;
                case "layout": mesh.uv2 = mesh.uv; break;
                case "motion": target.skinnedMotionVectors = !pair[0].skinnedMotionVectors; break;
                case "offscreen": foreach (var r in pair) r.updateWhenOffscreen = true; break;
                case "transform": target.transform.localScale += Vector3.up * .000001f; break;
                case "material": target.sharedMaterial = Track(new Material(pair[0].sharedMaterial)); break;
                case "shape": mesh.AddBlendShapeFrame("Clasp", 100, mesh.vertices, null, null); break;
                case "cloth": target.gameObject.AddComponent<Cloth>(); break;
                case "disabled": target.enabled = false; break;
                case "face": target.name = "FaceDecoration"; break;
                case "manual": marker.excludedRenderers = new[] { target }; break;
                case "bones": marker.preserveBonePaletteRenderers = new[] { target }; break;
                case "vertex": marker.preserveVertexOrderRenderers = new Renderer[] { target }; break;
                case "scope":
                    marker.subtreeModes = new[] { new SubtreeModeOverride { root = target.transform, mode = ProtectionMode.Conservative } };
                    break;
                case "driver": avatar.AddComponent<UnknownShapeDriver>(); break;
                case "lod":
                    var lod = new GameObject("External LOD");
                    lod.transform.SetParent(avatar.transform, false);
                    lod.AddComponent<LODGroup>().SetLODs(new[] { new LOD(.5f, new Renderer[] { target }) });
                    break;
                case "visibility": case "enabled": case "mesh swap":
                    var clip = Track(new AnimationClip());
                    if (scenario == "mesh swap")
                        AnimationUtility.SetObjectReferenceCurve(clip,
                            EditorCurveBinding.PPtrCurve(target.name, typeof(SkinnedMeshRenderer), "m_Mesh"),
                            new[] { new ObjectReferenceKeyframe { time = 0, value = mesh } });
                    else
                        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(target.name,
                            scenario == "visibility" ? typeof(GameObject) : typeof(SkinnedMeshRenderer),
                            scenario == "visibility" ? "m_IsActive" : "m_Enabled"), AnimationCurve.Constant(0, 1, 1));
                    Controller(avatar, clip);
                    break;
            }
            var inputs = pair.Select(r => r.sharedMesh).ToArray();
            var report = Process(avatar, ProtectionMode.Aggressive);
            Check(report.MergedSkinnedAccessories == 0 && pair.All(r => r != null) &&
                inputs.SequenceEqual(pair.Select(r => r.sharedMesh)), "Unsafe merge or partial replacement: " + scenario);
        }
    }
}
