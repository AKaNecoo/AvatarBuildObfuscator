// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        // Run once on the original build paths, before either kind of renderer is removed.
        // The survivor also changes its mesh and must pass exactly the same reference checks.
        private HashSet<Transform> AccessoryBlocks()
        {
            if (unknownDriver || GraphicsSettings.currentRenderPipeline != null)
            {
                report.Note("配件合并：存在未知驱动、旧版动画或自定义渲染管线，保留原渲染器");
                return null;
            }
            var blocked = new HashSet<Transform>();
            var paths = new HashSet<string>(StringComparer.Ordinal);
            var meshes = new HashSet<Mesh>();
            void Pin(Object value)
            {
                if (value is GameObject go && go != null) blocked.Add(go.transform);
                else if (value is Component c && c != null) blocked.Add(c.transform);
                else if (value is Mesh mesh && mesh != null) meshes.Add(mesh);
            }
            void PinTree(Transform t)
            {
                foreach (var child in t.GetComponentsInChildren<Transform>(true)) blocked.Add(child);
            }
            foreach (var site in clips)
            {
                var bindings = ReadBindings(site.Clip);
                foreach (var binding in bindings.Floats.Concat(bindings.Objects))
                    blocked.Add(string.IsNullOrEmpty(binding.path) ? site.Root : site.Root.Find(binding.path));
                if (!site.FirstUse) continue;
                foreach (var binding in bindings.Objects)
                    foreach (var frame in AnimationUtility.GetObjectReferenceCurve(site.Clip, binding)) Pin(frame.value);
                foreach (var evt in AnimationUtility.GetAnimationEvents(site.Clip))
                {
                    Pin(evt.objectReferenceParameter);
                    if (!string.IsNullOrEmpty(evt.stringParameter)) paths.Add(evt.stringParameter);
                }
            }
            foreach (var animator in AnalysisAnimators)
            {
                if (animator.avatar == null) continue;
                if (!animator.avatar.isValid || !animator.avatar.isHuman) { PinTree(animator.transform); continue; }
                for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
                    blocked.Add(animator.GetBoneTransform((HumanBodyBones)i));
            }
            // The reference walker intentionally skips skin bone arrays and Transform's
            // own parent/child links. Other component links include LOD, constraints,
            // probe anchors, particle shape sources and SDK renderer references.
            foreach (var skin in AnalysisSkins)
                foreach (var bone in skin.bones) blocked.Add(bone);
            var owners = new Queue<Object>(AnalysisComponents.Where(c => !(c is Transform) &&
                !(c is AvatarBuildObfuscator)).Cast<Object>().Concat(behaviours));
            var visited = new HashSet<Object>();
            while (owners.Count > 0)
            {
                var owner = owners.Dequeue();
                if (!visited.Add(owner)) continue;
                using (var serialized = new SerializedObject(owner))
                {
                    if (owner is Component component && component.GetType().Name == "VRCPhysBone")
                        PinTree(serialized.FindProperty("rootTransform")?.objectReferenceValue as Transform ?? component.transform);
                    var p = serialized.GetIterator();
                    var walker = new SerializedReferenceWalker(owner);
                    while (walker.Next(p))
                    {
                        if (p.propertyType == SerializedPropertyType.String)
                        {
                            if (!string.IsNullOrEmpty(p.stringValue)) paths.Add(p.stringValue);
                            continue;
                        }
                        if (p.propertyType != SerializedPropertyType.ObjectReference || p.propertyPath == "m_GameObject" ||
                            p.propertyPath == "m_Mesh" && (owner is MeshFilter || owner is SkinnedMeshRenderer)) continue;
                        var value = p.objectReferenceValue;
                        if (value is ScriptableObject asset && asset != null) owners.Enqueue(asset);
                        else Pin(value);
                    }
                }
            }
            var leaves = new HashSet<string>(paths.Select(s => s.Substring(s.LastIndexOf('/') + 1)), StringComparer.Ordinal);
            foreach (var renderer in AnalysisComponents.OfType<Renderer>())
                if (leaves.Contains(renderer.name) || meshes.Contains(RenderMesh(renderer))) blocked.Add(renderer.transform);
            return blocked;
        }

        private bool AccessoryEligible(Renderer r, HashSet<Transform> blocked)
        {
            var t = r.transform;
            if (blocked == null || t == root.transform || blocked.Contains(t) || t.childCount != 0 ||
                t.GetType() != typeof(Transform) || !r.gameObject.activeSelf || !r.enabled || r.forceRenderingOff ||
                r.gameObject.isStatic || r.isPartOfStaticBatch || r.HasPropertyBlock() ||
                r.sortingLayerID != 0 || r.sortingOrder != 0 || r.lightmapIndex >= 0 || r.realtimeLightmapIndex >= 0 ||
                settings.PreserveVertexOrder.Contains(r) || settings.ExcludeUv.Contains(r) ||
                settings.TextureRenderers?.Contains(r) == true || AmbiguousShapePath(t) ||
                t.GetComponentInParent<LODGroup>(true) != null || t.GetComponentInParent<SortingGroup>(true) != null ||
                t.GetComponentInParent<Canvas>(true) != null) return false;
            for (var node = t; node != null; node = node.parent)
            {
                if (settings.PreserveObjects.Contains(node) || node.CompareTag("EditorOnly") ||
                    node.name.StartsWith("$", StringComparison.Ordinal) ||
                    node.name == "_AvatarMirrorReflection" || node.name == "_AvatarShadowClone") return false;
                if (node == root.transform) break;
            }
            var mesh = RenderMesh(r);
            if (mesh == null || !mesh.isReadable || mesh.blendShapeCount != 0 || mesh.vertexCount < 3 ||
                mesh.subMeshCount != 1 || mesh.GetTopology(0) != MeshTopology.Triangles ||
                mesh.GetIndexCount(0) == 0 || mesh.GetIndexCount(0) % 3 != 0 ||
                !Finite(r.localBounds.center) || !Finite(r.localBounds.extents)) return false;
            if (r is MeshRenderer rigid)
            {
                if (r.GetType() != typeof(MeshRenderer) || t.GetComponents<Component>().Length != 3 ||
                    rigid.additionalVertexStreams != null || rigid.enlightenVertexStream != null ||
                    !r.localBounds.Equals(mesh.bounds) || mesh.bindposeCount != 0 ||
                    mesh.HasVertexAttribute(VertexAttribute.BlendIndices) ||
                    mesh.HasVertexAttribute(VertexAttribute.BlendWeight)) return false;
            }
            else if (r.GetType() != typeof(SkinnedMeshRenderer) || t.GetComponents<Component>().Length != 2) return false;
            var slots = r.sharedMaterials;
            if (slots.Length != 1 || slots[0] == null) return false;
            var material = slots[0];
            var shader = material.shader;
            return shader != null && (shader.name == "Unlit/Color" || shader.name == "Unlit/Texture") &&
                BuiltinShaderPath(AssetDatabase.GetAssetPath(shader)) && !material.isVariant &&
                material.renderQueue == (int)RenderQueue.Geometry && material.GetTag("RenderType", false) == "Opaque" &&
                !ReadsVertexId(material);
        }

        private bool SameAccessoryState(Renderer a, Renderer b)
        {
            var x = a.transform; var y = b.transform;
            if (a.GetType() != b.GetType() || x.parent != y.parent || !x.localPosition.Equals(y.localPosition) ||
                !x.localRotation.Equals(y.localRotation) || !x.localScale.Equals(y.localScale) ||
                a.gameObject.layer != b.gameObject.layer || a.tag != b.tag || settings.ModeFor(a) != settings.ModeFor(b) ||
                a.sharedMaterial != b.sharedMaterial || !a.localBounds.Equals(b.localBounds) ||
                !a.bounds.Equals(b.bounds)) return false;
            // Compare the complete serialized renderer state, including version-specific
            // fields. The skin pass checks bone identities, bind poses and the index
            // remap separately, allowing equivalent palettes in different orders.
            using (var left = new SerializedObject(a))
            using (var right = new SerializedObject(b))
            {
                var p = left.GetIterator();
                for (bool more = p.Next(true); more; more = p.Next(false))
                {
                    if (a is SkinnedMeshRenderer && p.name == "m_Bones") continue;
                    if (p.name == "m_GameObject" || p.name == "m_Mesh" || p.name == "m_CorrespondingSourceObject" ||
                        p.name == "m_PrefabInstance" || p.name == "m_PrefabAsset") continue;
                    var q = right.FindProperty(p.propertyPath);
                    if (q == null || !SerializedProperty.DataEquals(p, q)) return false;
                }
            }
            return true;
        }

        private void OwnAccessoryMesh(Mesh mesh, Mesh source)
        {
            // This output belongs only to the survivor. Other users of either source
            // continue through the regular clone map, including any in other scopes.
            mesh.name = settings.RenameAssets ? NewName() : source.name;
            Own(mesh);
            if (settings.RenameAssets) report.RenamedAssets++;
        }

        private void MergeRigidAccessories(HashSet<Transform> blocked)
        {
            if (!settings.MergeRigidAccessories || blocked == null) return;
            var groups = AnalysisComponents.OfType<MeshRenderer>().Where(r => AccessoryEligible(r, blocked))
                .GroupBy(r => (r.transform.parent, r.sharedMaterial, settings.ModeFor(r), r.transform.localPosition,
                    r.transform.localRotation, r.transform.localScale, r.localBounds));
            foreach (var group in groups)
            {
                var first = group.First();
                var parts = group.Where(r => r == first || SameAccessoryState(first, r)).ToArray();
                if (parts.Length < 2) continue;
                var filters = parts.Select(r => r.GetComponent<MeshFilter>()).ToArray();
                var sources = filters.Select(f => f.sharedMesh).ToArray();
                Mesh output;
                try { output = JoinAccessoryGeometry(sources); }
                catch (OperationCanceledException) { throw; }
                catch (Exception e)
                {
                    report.Note("刚性配件合并：网格读取或复制失败，已保留原组（" + e.GetType().Name + "）");
                    continue;
                }
                if (output == null) continue;
                OwnAccessoryMesh(output, sources[0]);
                filters[0].sharedMesh = output;
                BuildComparison.RecordAccessoryMerge(parts);
                for (int i = 1; i < parts.Length; i++)
                {
                    Object.DestroyImmediate(parts[i]);
                    Object.DestroyImmediate(filters[i]);
                    report.MergedRigidAccessories++;
                }
            }
            if (report.MergedRigidAccessories == 0)
                report.Note("刚性配件合并：未找到可安全合并的同级静态叶节点，保留原渲染器");
        }

        private static Mesh JoinAccessoryGeometry(Mesh[] sources)
        {
            var first = sources[0];
            var layout = first.GetVertexAttributes();
            var bounds = first.GetSubMesh(0).bounds;
            long vertices = sources.Sum(m => (long)m.vertexCount);
            long indices = sources.Sum(m => (long)m.GetIndexCount(0));
            if (vertices > 65535 || indices > 1048576 || sources.Any(m => m.indexFormat != first.indexFormat ||
                !m.bounds.Equals(first.bounds) || !m.HasVertexAttribute(VertexAttribute.Position) ||
                !bounds.Equals(m.GetSubMesh(0).bounds) || !m.GetVertexAttributes().SequenceEqual(layout) ||
                m.GetVertexAttributeFormat(VertexAttribute.Position) != VertexAttributeFormat.Float32 ||
                m.GetVertexAttributeDimension(VertexAttribute.Position) != 3 || m.vertices.Any(v => !Finite(v)))) return null;

            var output = new Mesh();
            bool ready = false;
            try
            {
                output.indexFormat = first.indexFormat;
                output.SetVertexBufferParams((int)vertices, layout);
                var triangles = new int[(int)indices];
                int vertex = 0, index = 0;
                foreach (var source in sources)
                {
                    if (output.vertexBufferCount != source.vertexBufferCount || layout.Any(d =>
                        output.GetVertexAttributeOffset(d.attribute) != source.GetVertexAttributeOffset(d.attribute))) return null;
                    // GetIndices resolves baseVertex. All offsets are bounded before writing.
                    foreach (int value in source.GetIndices(0))
                    {
                        if ((uint)value >= source.vertexCount) return null;
                        triangles[index++] = value + vertex;
                    }
                    using (var data = Mesh.AcquireReadOnlyMeshData(source))
                        for (int stream = 0; stream < source.vertexBufferCount; stream++)
                        {
                            int stride = source.GetVertexBufferStride(stream);
                            var raw = data[0].GetVertexData<byte>(stream);
                            if (output.GetVertexBufferStride(stream) != stride || raw.Length != source.vertexCount * stride) return null;
                            output.SetVertexBufferData(raw, 0, vertex * stride, raw.Length, stream, MeshUpdateFlags.DontRecalculateBounds);
                        }
                    vertex += source.vertexCount;
                }
                if (index != indices || vertex != vertices) return null;
                output.SetIndices(triangles, MeshTopology.Triangles, 0, false);
                var sub = output.GetSubMesh(0); sub.bounds = bounds;
                output.SetSubMesh(0, sub, MeshUpdateFlags.DontRecalculateBounds);
                output.bounds = first.bounds;
                if (!output.GetVertexAttributes().SequenceEqual(layout) || !triangles.SequenceEqual(output.GetIndices(0))) return null;
                ready = true;
                return output;
            }
            finally { if (!ready) Object.DestroyImmediate(output); }
        }
    }
}
