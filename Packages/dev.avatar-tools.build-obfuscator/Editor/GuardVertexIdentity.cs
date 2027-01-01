// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        // Before renaming, retain destinations as Transform references. The mesh or
        // material in an object curve need not be on the renderer in its rest pose.
        private readonly HashSet<Transform> vertexIdTargets = new HashSet<Transform>();
        private readonly List<(Transform target, Mesh mesh)> vertexMeshKeys = new List<(Transform, Mesh)>();

        private static readonly string[] IdMaskControls = Enumerable.Range(1, 8)
            .SelectMany(i => new[] { "_IDMask" + i, "_IDMaskPrior" + i })
            .Concat(new[] { "_IDMaskCompile", "_IDMaskIsBitmap" }).ToArray();

        private static bool ReadsVertexId(Material m)
        {
            if (m == null || m.shader == null) return false;
            if (m.HasProperty("_FurRandomize") && m.GetFloat("_FurRandomize") != 0) return true;
            if (!m.HasProperty("_IDMaskFrom")) return false;
            // lilToon defaults to 8 (VertexID) even on materials with masking off.
            float source = m.GetFloat("_IDMaskFrom");
            return !(source >= 0 && source <= 7) && Active(m, IdMaskControls);
        }

        private static bool OverridesVertexId(Renderer renderer, int slots)
        {
            if (!renderer.HasPropertyBlock()) return false;
            var block = new MaterialPropertyBlock();
            for (int slot = -1; slot < slots; slot++)
            {
                if (slot < 0) renderer.GetPropertyBlock(block);
                else renderer.GetPropertyBlock(block, slot);
                if (block.isEmpty) continue;
                if (block.HasProperty("_IDMaskFrom") || block.HasProperty("_FurRandomize") ||
                    IdMaskControls.Any(p => block.HasProperty(p))) return true;
            }
            return false;
        }

        private void TrackVertexIdCurve(Transform owner, EditorCurveBinding binding)
        {
            if (!settings.ReorderVertices) return;
            string name = binding.propertyName;
            if (name.StartsWith("material._IDMask", StringComparison.Ordinal) ||
                name == "material._FurRandomize") TrackVertexTarget(owner, binding.path, null);
        }

        private void TrackVertexTarget(Transform owner, string path, Mesh replacement)
        {
            var target = path.Length == 0 ? owner : owner.Find(path);
            if (target == null) return;
            void Record(Transform t)
            {
                if (replacement == null) vertexIdTargets.Add(t);
                else vertexMeshKeys.Add((t, replacement));
            }
            if (!AmbiguousShapePath(target)) Record(target);
            else
                foreach (var t in owner.GetComponentsInChildren<Transform>(true))
                    if (AnimationUtility.CalculateTransformPath(t, owner) == path) Record(t);
        }

        private HashSet<Mesh> VertexIdMeshes(RendererIndex index)
        {
            var keep = new HashSet<Mesh>();
            var materials = new Dictionary<Material, bool>();
            foreach (var r in index.All)
            {
                var slots = index.Materials(r);
                foreach (var m in slots)
                {
                    if (m == null) continue;
                    if (!materials.TryGetValue(m, out var usesId)) materials[m] = usesId = ReadsVertexId(m);
                    if (usesId) { vertexIdTargets.Add(r.transform); break; }
                }
                if (OverridesVertexId(r, slots.Length)) vertexIdTargets.Add(r.transform);
            }
            foreach (var r in index.All)
                if (vertexIdTargets.Contains(r.transform)) keep.Add(RenderMesh(r));
            foreach (var key in vertexMeshKeys)
            {
                if (!vertexIdTargets.Contains(key.target)) continue;
                keep.Add(key.mesh);
                if (sharedAssets.TryGetValue(key.mesh, out var mapped) && mapped is Mesh copy) keep.Add(copy);
            }
            return keep;
        }
    }
}
