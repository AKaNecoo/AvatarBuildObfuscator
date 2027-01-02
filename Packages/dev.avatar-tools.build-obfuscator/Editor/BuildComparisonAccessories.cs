// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEngine;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class BuildComparison
    {
        private sealed class AccessoryGroup
        {
            public string[] keys;
            public int[] inverse;
            public int Destination(int vertex) => inverse == null ? vertex : inverse[vertex];
        }

        private readonly Dictionary<Renderer, string> rendererKeys = new Dictionary<Renderer, string>();
        private readonly Dictionary<Transform, string> boneKeys = new Dictionary<Transform, string>();
        private readonly Dictionary<string, AccessoryGroup> accessoryGroups = new Dictionary<string, AccessoryGroup>();
        private readonly Dictionary<Mesh, AccessoryGroup> accessoryOutputs = new Dictionary<Mesh, AccessoryGroup>();

        private string OutputKey(string key) => accessoryGroups.TryGetValue(key, out var group) ? group.keys[0] : key;

        // The two preview copies have distinct Transform identities. Capture their
        // common paths before renaming or sibling/palette permutation.
        private void CaptureBoneKeys(SkinnedMeshRenderer skin, Transform root)
        {
            foreach (var bone in skin.bones.Append(skin.rootBone))
                if (bone != null && !boneKeys.ContainsKey(bone) && bone.IsChildOf(root))
                    boneKeys.Add(bone, TransformKey(bone, root));
        }

        // Called only after the survivor has accepted the output and before
        // destroying components. Never infer a merge from missing renderers.
        internal static void RecordAccessoryMerge(IEnumerable<Renderer> parts)
        {
            if (active == null) return;
            var inputs = parts.ToArray();
            if (active.sites.Count != 1 || inputs.Length < 2 || inputs.Distinct().Count() != inputs.Length ||
                !(inputs[0] is MeshRenderer || inputs[0] is SkinnedMeshRenderer) ||
                inputs.Any(r => r == null || r.GetType() != inputs[0].GetType() ||
                    !active.rendererKeys.TryGetValue(r, out var key) || active.accessoryGroups.ContainsKey(key)))
                throw new InvalidOperationException("Invalid accessory merge capture.");
            var group = new AccessoryGroup { keys = inputs.Select(r => active.rendererKeys[r]).ToArray() };
            active.accessoryOutputs.Add(RenderMesh(inputs[0]), group);
            foreach (string key in group.keys) active.accessoryGroups.Add(key, group);
        }

        internal static void RecordVertexOrder(Mesh mesh, int[] order)
        {
            if (active == null || !active.accessoryOutputs.TryGetValue(mesh, out var group)) return;
            var inverse = Enumerable.Repeat(-1, mesh.vertexCount).ToArray();
            if (order.Length != inverse.Length || group.inverse != null)
                throw new InvalidOperationException("Unexpected accessory vertex count or permutation.");
            for (int i = 0; i < order.Length; i++)
            {
                if ((uint)order[i] >= inverse.Length || inverse[order[i]] >= 0)
                    throw new InvalidOperationException("Invalid accessory vertex permutation.");
                inverse[order[i]] = i;
            }
            group.inverse = inverse;
        }

        private bool CaptureComplete(GameObject copy)
        {
            if (capture == null) return false;
            foreach (var pair in capture)
            {
                var site = pair.Value;
                bool removed = OutputKey(pair.Key) != pair.Key;
                if ((site.renderer == null) != removed || site.owner == null || !site.owner.IsChildOf(copy.transform) ||
                    removed && (site.owner.GetComponent<Renderer>() != null || site.owner.GetComponent<MeshFilter>() != null))
                    return false;
            }
            return accessoryGroups.Count == 0 || copy.GetComponentsInChildren<Renderer>(true).All(rendererKeys.ContainsKey);
        }

        private static bool AccessoryMesh(Mesh m) => m != null && m.isReadable && m.vertexCount > 0 &&
            m.blendShapeCount == 0 && m.subMeshCount == 1 && m.GetTopology(0) == MeshTopology.Triangles &&
            m.GetIndexCount(0) > 0 && m.GetIndexCount(0) % 3 == 0;

        private void CompareAccessoryMaterials(string key, Material[] originals, Material[] materials)
        {
            int differences = Result.materialDifferences;
            CompareMaterials(key, originals, materials);
            if (Result.materialDifferences != differences) return;
            bool missing = materials.Length != 1 || materials[0] == null;
            if (!missing && (!originals[0].HasProperty("_Color") ||
                materials[0].HasProperty("_Color") && originals[0].GetColor("_Color").Equals(materials[0].GetColor("_Color")))) return;
            var issue = Problem("material", "Accessory material differs: " + key, key);
            issue.materialSlot = 0;
            issue.materialChange = missing ? "material-missing" : "color";
            if (!missing) issue.materialProperty = "_Color";
            Result.materialDifferences++;
        }

        // Bake the output once per pose. Walk each original's contiguous span
        // using the recorded permutation, including vertices not used by faces.
        private bool CompareAccessory(string key, string pose)
        {
            if (!accessoryGroups.TryGetValue(key, out var group)) return false;
            if (key != group.keys[0]) return true;
            var output = sites[1][key].renderer;
            var mesh = RenderMesh(output);
            if (!AccessoryMesh(mesh) || group.inverse != null && group.inverse.Length != mesh.vertexCount)
            { Problem("geometry", "Invalid merged mesh: " + key, key, pose); return true; }
            var right = rightBuffer ?? (rightBuffer = new BakeBuffer());
            var left = leftBuffer ?? (leftBuffer = new BakeBuffer());
            right.Bake(output, Obfuscated.transform);
            if (right.vertices.Count != mesh.vertexCount)
            { Problem("geometry", "Incomplete merged bake: " + key, key, pose); return true; }
            var materials = output.sharedMaterials;
            var skin = output as SkinnedMeshRenderer;
            var weights = pose == null && skin != null ? new AccessoryWeights(skin, boneKeys) : null;
            if (pose == null) mesh.GetIndices(right.indices, 0);
            int vertex = 0, corner = 0;
            foreach (string member in group.keys)
            {
                var original = sites[0][member].renderer;
                var part = RenderMesh(original);
                if (!AccessoryMesh(part) || original.GetType() != output.GetType() || part.vertexCount > mesh.vertexCount - vertex)
                { Problem("geometry", "Invalid merge input: " + member, member, pose); return true; }
                if (pose == null)
                {
                    Result.rendererPairs++;
                    CompareAccessoryMaterials(member, original.sharedMaterials, materials);
                    if (original.enabled != output.enabled || original.forceRenderingOff != output.forceRenderingOff ||
                        original.gameObject.activeSelf != output.gameObject.activeSelf ||
                        !original.localBounds.Equals(output.localBounds))
                        Problem("geometry", "Accessory visibility or bounds differ: " + member, member);
                    part.GetIndices(left.indices, 0);
                    foreach (int index in left.indices)
                    {
                        if ((uint)index >= part.vertexCount || corner >= right.indices.Count ||
                            group.Destination(vertex + index) != right.indices[corner++])
                        { Problem("geometry", "Accessory triangles differ: " + member, member); return true; }
                    }
                    if (weights != null && !weights.Match((SkinnedMeshRenderer)original, vertex, group, boneKeys))
                        Problem("skin", "Accessory bone, bind pose or weight differs: " + member, member);
                }
                CompareMesh(original, output, member, pose, group: group, offset: vertex);
                vertex += part.vertexCount;
            }
            if (vertex != mesh.vertexCount || pose == null && corner != right.indices.Count)
                Problem("geometry", "Merged geometry size differs: " + key, key, pose);
            return true;
        }

        // Sparse skinning is independent of the four-weight legacy API and of
        // the current pose. Cache the output offsets once for all input meshes.
        private sealed class AccessoryWeights
        {
            private readonly string root;
            private readonly string[] bones;
            private readonly Matrix4x4[] poses;
            private readonly int[] offsets;
            private readonly NativeArray<BoneWeight1> weights;

            public AccessoryWeights(SkinnedMeshRenderer skin, Dictionary<Transform, string> keys)
            {
                var mesh = skin.sharedMesh;
                root = keys[skin.rootBone];
                bones = Array.ConvertAll(skin.bones, b => keys[b]);
                poses = mesh.bindposes;
                var counts = mesh.GetBonesPerVertex();
                weights = mesh.GetAllBoneWeights(); // Borrowed view, read only until this sample ends.
                offsets = new int[counts.Length + 1];
                for (int i = 0; i < counts.Length; i++) offsets[i + 1] = offsets[i] + counts[i];
                if (counts.Length != mesh.vertexCount || offsets[counts.Length] != weights.Length ||
                    bones.Length == 0 || bones.Length != poses.Length || bones.Distinct().Count() != bones.Length)
                    throw new InvalidOperationException("Incomplete merged skinning table.");
            }

            public bool Match(SkinnedMeshRenderer input, int start, AccessoryGroup group, Dictionary<Transform, string> keys)
            {
                var source = input.sharedMesh;
                var palette = Array.ConvertAll(input.bones, b => keys[b]);
                var binds = source.bindposes;
                var slots = new Dictionary<string, int>();
                for (int i = 0; i < palette.Length; i++) slots.Add(palette[i], i);
                if (root != keys[input.rootBone] || palette.Length == 0 || palette[0] != bones[0] ||
                    palette.Length != binds.Length) return false;
                var remap = new int[bones.Length];
                for (int i = 0; i < bones.Length; i++)
                    if (!slots.TryGetValue(bones[i], out remap[i]) || !binds[remap[i]].Equals(poses[i])) return false;
                var counts = source.GetBonesPerVertex();
                var values = source.GetAllBoneWeights();
                if (counts.Length != source.vertexCount) return false;
                int next = 0;
                for (int i = 0; i < counts.Length; i++)
                {
                    int y = group.Destination(start + i);
                    if (counts[i] == 0 || offsets[y + 1] - offsets[y] != counts[i]) return false;
                    for (int j = offsets[y]; j < offsets[y + 1]; j++)
                    {
                        if (next >= values.Length || (uint)weights[j].boneIndex >= remap.Length) return false;
                        var value = values[next++];
                        if (value.boneIndex != remap[weights[j].boneIndex] || value.weight != weights[j].weight) return false;
                    }
                }
                return next == values.Length;
            }
        }
    }
}
