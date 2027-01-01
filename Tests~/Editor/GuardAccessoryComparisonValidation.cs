// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System.IO;
using System.Linq;
using System.Reflection;
using AvatarTools.Obfuscation.Editor;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        public static string RunAccessoryComparison(string output)
        {
            results = new Results();
            foreach (string test in new[] { "plain", "reorder", "vertex", "triangles", "material", "visibility", "missing", "replacement" })
                Run("Rigid accessory comparison " + test, () => AccessoryComparison(false, test));
            if (typeof(AvatarBuildObfuscator).GetField("mergeSkinnedAccessories") != null)
                foreach (string test in new[] { "plain", "reorder", "vertex", "weights", "bindpose" })
                    Run("Skinned accessory comparison " + test, () => AccessoryComparison(true, test));
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var json = JsonUtility.ToJson(results, true);
            File.WriteAllText(output, json);
            return json;
        }

        private static void AccessoryComparison(bool skinned, string test)
        {
            var avatar = skinned ? HumanoidFixture() : Root();
            avatar.AddComponent<VRCAvatarDescriptor>();
            var marker = avatar.GetComponent<AvatarBuildObfuscator>();
            marker.shuffleGameObjectOrder = marker.reorderMeshVertices = marker.reorderBonePalette = test != "plain";
            using (var serialized = new SerializedObject(marker))
            {
                serialized.FindProperty(skinned ? "mergeSkinnedAccessories" : "mergeRigidAccessories").boolValue = true;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            var material = Track(new Material(Shader.Find("Unlit/Color")));
            for (int i = 0; i < 2; i++)
            {
                var mesh = Mesh();
                if (i == 1)
                {
                    mesh.vertices = new[] { Vector3.up + Vector3.right, Vector3.up, Vector3.right };
                    mesh.triangles = new[] { 0, 1, 2 };
                }
                string name = "Charm" + i;
                if (!skinned)
                {
                    var part = new GameObject(name);
                    part.transform.SetParent(avatar.transform, false);
                    part.AddComponent<MeshFilter>().sharedMesh = mesh;
                    part.AddComponent<MeshRenderer>().sharedMaterial = material;
                    continue;
                }
                var animator = avatar.GetComponent<Animator>();
                var palette = new[] { HumanBodyBones.Spine, HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperLeg,
                    HumanBodyBones.Chest, HumanBodyBones.LeftLowerArm, HumanBodyBones.Neck }.Select(animator.GetBoneTransform).ToArray();
                if (i == 1) palette = new[] { 0, 3, 2, 1, 4, 5 }.Select(j => palette[j]).ToArray();
                mesh.bindposes = palette.Select(b => b.worldToLocalMatrix).ToArray();
                var weights = Enumerable.Range(0, 15).Select(j => new BoneWeight1
                {
                    boneIndex = j % 5, weight = (j % 5 == 4 ? 4095 : 32768 >> (j % 5)) / 65535f
                }).ToArray();
                SetAccessoryWeights(mesh, weights);
                var skin = Renderer(avatar, name, mesh);
                skin.rootBone = animator.GetBoneTransform(HumanBodyBones.Hips);
                skin.bones = palette;
                skin.localBounds = new Bounds(Vector3.zero, Vector3.one * 4);
                skin.sharedMaterial = material;
            }
            using (var session = new BuildComparison())
            {
                var result = session.Run(avatar);
                Check(result.status == "sample-checks-passed" && result.rendererPairs == 2 && result.materialPairs == 2 &&
                    result.geometrySamples == (skinned ? 8 : 2) && result.posedMeshSamples == (skinned ? 6 : 0) &&
                    result.sourceFilesUnchanged && result.sourceMemoryUnchanged, JsonUtility.ToJson(result));
                var output = session.Obfuscated.GetComponentsInChildren<Renderer>(true).Single();
                Check(session.PreviewTargets().Count() == 1 && session.Baseline.GetComponentsInChildren<Renderer>(true).Length == 2 &&
                    avatar.GetComponentsInChildren<Renderer>(true).Length == 2, "Incorrect preview grouping or changed originals");
                if (test == "plain" || test == "reorder") return;
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                if (test == "missing" || test == "replacement")
                {
                    if (test == "missing") Object.DestroyImmediate(output);
                    else session.Obfuscated.GetComponentsInChildren<Transform>(true)
                        .Single(t => t != session.Obfuscated.transform && t != output.transform).gameObject.AddComponent<MeshRenderer>();
                    Check(!(bool)typeof(BuildComparison).GetMethod("CaptureComplete", flags).Invoke(session,
                        new object[] { session.Obfuscated }), "Partial capture incorrectly accepted");
                    return;
                }
                var skin = output as SkinnedMeshRenderer;
                var filter = output.GetComponent<MeshFilter>();
                var changed = Track(Object.Instantiate(skin != null ? skin.sharedMesh : filter.sharedMesh));
                if (skin != null) skin.sharedMesh = changed; else filter.sharedMesh = changed;
                var indices = changed.GetIndices(0);
                int vertex = indices[3]; // First corner of the removed renderer, even after permutation.
                if (test == "vertex")
                {
                    var positions = changed.vertices;
                    positions[vertex] += Vector3.forward * .25f;
                    changed.vertices = positions;
                }
                if (test == "triangles")
                {
                    indices[3] = indices[4]; indices[4] = vertex;
                    changed.SetIndices(indices, MeshTopology.Triangles, 0, false);
                }
                if (test == "material") output.sharedMaterial = Track(new Material(output.sharedMaterial) { color = Color.magenta });
                if (test == "visibility") output.enabled = false;
                if (test == "weights")
                {
                    var weights = changed.GetAllBoneWeights().ToArray();
                    int spare = Enumerable.Range(0, 6).Except(weights.Skip(vertex * 5).Take(5).Select(w => w.boneIndex)).Single();
                    weights[vertex * 5 + 4].boneIndex = spare;
                    SetAccessoryWeights(changed, weights);
                }
                if (test == "bindpose")
                {
                    var poses = changed.bindposes;
                    poses[0].m03 += .01f;
                    changed.bindposes = poses;
                }
                typeof(BuildComparison).GetMethod("CompareGeometry", flags).Invoke(session, null);
                string category = test == "weights" || test == "bindpose" ? "skin" : test == "material" ? "material" : "geometry";
                var issue = result.issues.FirstOrDefault(x => x.category == category && x.path == "Charm1" &&
                    (test != "vertex" || x.markerMetric == "position" && x.obfuscatedVertex == vertex));
                Check(issue != null && session.Locate(issue, false).name == "Charm1" && session.Locate(issue, true) == output,
                    "Incorrect merged issue or renderer location: " + JsonUtility.ToJson(result));
            }
        }

        private static void SetAccessoryWeights(Mesh mesh, BoneWeight1[] weights)
        {
            using (var counts = new NativeArray<byte>(Enumerable.Repeat((byte)5, mesh.vertexCount).ToArray(), Allocator.Temp))
            using (var values = new NativeArray<BoneWeight1>(weights, Allocator.Temp))
                mesh.SetBoneWeights(counts, values);
        }
    }
}
