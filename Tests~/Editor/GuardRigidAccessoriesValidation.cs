// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Rendering;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        private static void RunRigidAccessories()
        {
            foreach (string scenario in new[] { "merge", "shared", "parent-toggle", "reorder", "default",
                "nested-toggle", "mesh-curve", "event", "probe", "constraint", "lod", "skin-bone", "unknown",
                "manual", "vertex-order", "texture", "scope", "inactive", "component", "stream", "block",
                "different-material", "shader", "queue", "tag", "sorting", "shadow", "bounds", "transform",
                "layout", "index-limit", "duplicate-path" })
                Run("Rigid accessory grouping: " + scenario, () => RigidAccessoryFixture(scenario));
        }

        private static Mesh RigidAccessoryInput(bool second, int count)
        {
            var mesh = Track(new Mesh { name = second ? "Other source" : "First source" });
            var vertices = new Vector3[count];
            vertices[1] = second ? Vector3.right + Vector3.up : Vector3.zero;
            vertices[2] = second ? Vector3.up : Vector3.right;
            vertices[3] = second ? Vector3.right : Vector3.up;
            mesh.SetVertexBufferParams(count,
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4, 1));
            mesh.SetVertexBufferData(vertices, 0, 0, count, 0);
            mesh.SetVertexBufferData(Enumerable.Range(0, count).Select(i => (uint)(i + (second ? 10 : 20))).ToArray(),
                0, 0, count, 1);
            mesh.SetIndices(new[] { 0, 1, 2 }, MeshTopology.Triangles, 0, true, 1);
            return mesh;
        }

        private static void RigidAccessoryFixture(string scenario)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            if (scenario == "default") Check(!marker.mergeRigidAccessories, "Rigid merge enabled by default");
            else marker.mergeRigidAccessories = true;
            marker.renameGameObjects = marker.reorderBonePalette = false;
            marker.renameAssets = marker.reorderMeshVertices = scenario == "reorder";
            var parent = new GameObject("Holder"); parent.transform.SetParent(root.transform, false);
            var material = Track(new Material(Shader.Find(scenario == "shader" ? "Unlit/Transparent" : "Unlit/Color")));
            MeshRenderer Part(GameObject holder, string name, Mesh mesh)
            {
                var go = new GameObject(name);
                go.transform.SetParent(holder.transform, false);
                go.transform.localPosition = new Vector3(1, 2, 3);
                go.transform.localRotation = Quaternion.Euler(24, 10, 41);
                go.transform.localScale = new Vector3(2, .5f, 1);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = material;
                return r;
            }
            int count = scenario == "index-limit" ? 32768 : 4;
            var one = RigidAccessoryInput(false, count);
            var two = scenario == "layout" ? Mesh() : RigidAccessoryInput(true, count);
            var a = Part(parent, "Left", one); var b = Part(parent, "Right", two);
            var second = b.gameObject;
            MeshRenderer other = null;
            switch (scenario)
            {
                case "shared": other = Part(root, "Outside", one); break;
                case "parent-toggle":
                case "nested-toggle":
                case "mesh-curve":
                case "event":
                    var clip = Track(new AnimationClip());
                    if (scenario == "mesh-curve")
                        AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("Holder/Left",
                            typeof(MeshFilter), "m_Mesh"), new[] { new ObjectReferenceKeyframe { value = Mesh() } });
                    else if (scenario == "event")
                        AnimationUtility.SetAnimationEvents(clip, new[] { new AnimationEvent { functionName = "Switch", stringParameter = "Holder/Left" } });
                    else AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(
                        scenario == "nested-toggle" ? "Right" : "Holder", typeof(GameObject), "m_IsActive"),
                        AnimationCurve.Linear(0, 0, 1, 1));
                    Controller(scenario == "nested-toggle" ? parent : root, clip);
                    break;
                case "probe": root.AddComponent<MeshRenderer>().probeAnchor = a.transform; break;
                case "constraint": root.AddComponent<PositionConstraint>().AddSource(
                    new ConstraintSource { sourceTransform = b.transform, weight = 1 }); break;
                case "lod": parent.AddComponent<LODGroup>().SetLODs(new[] { new LOD(.3f, new[] { a, b }) }); break;
                case "skin-bone": Renderer(root, "Skin", Mesh()).bones = new[] { a.transform }; break;
                case "unknown": root.AddComponent<UnknownShapeDriver>(); break;
                case "manual": marker.preserveGameObjects = new[] { parent.transform }; break;
                case "vertex-order": marker.preserveVertexOrderRenderers = new[] { a }; break;
                case "texture": marker.limitTextureProtection = true; marker.textureProtectionRenderers = new[] { b }; break;
                case "scope": marker.subtreeModes = new[] { new SubtreeModeOverride { root = b.transform, mode = ProtectionMode.Aggressive } }; break;
                case "inactive": second.SetActive(false); break;
                case "component": second.AddComponent<BoxCollider>(); break;
                case "stream": b.additionalVertexStreams = RigidAccessoryInput(false, count); break;
                case "block":
                    var block = new MaterialPropertyBlock(); block.SetFloat("_IDMaskFrom", 8);
                    a.SetPropertyBlock(block); break;
                case "different-material": b.sharedMaterial = Track(new Material(material)); break;
                case "queue": material.renderQueue = 3000; break;
                case "tag": material.SetOverrideTag("RenderType", "Transparent"); break;
                case "sorting": b.sortingOrder = 1; break;
                case "shadow": b.shadowCastingMode = ShadowCastingMode.Off; break;
                case "bounds": two.bounds = new Bounds(Vector3.zero, Vector3.one); break;
                case "transform": b.transform.localPosition += Vector3.right * .000001f; break;
                case "duplicate-path": second.name = a.name; break;
            }
            var original = new[] { one, two };
            var positions = original.SelectMany(m => m.vertices).ToArray();
            var colors = original.SelectMany(m => m.colors32).ToArray();
            var triangles = one.GetIndices(0).Concat(two.GetIndices(0).Select(i => i + count)).ToArray();
            var report = Process(root);
            Check(original.SelectMany(m => m.vertices).SequenceEqual(positions) &&
                original.SelectMany(m => m.colors32).SequenceEqual(colors) &&
                one.GetIndices(0).Concat(two.GetIndices(0).Select(i => i + count)).SequenceEqual(triangles),
                "Source geometry changed");
            Check(second != null && parent.transform.childCount == 2 && second.transform.parent == parent.transform,
                "Grouping changed the GameObject hierarchy");
            if (scenario != "merge" && scenario != "parent-toggle" && scenario != "shared" && scenario != "reorder")
            {
                Check(report.MergedRigidAccessories == 0 && a != null && b != null &&
                    a.GetComponent<MeshFilter>().sharedMesh == one && b.GetComponent<MeshFilter>().sharedMesh == two,
                    "Unsafe or disabled grouping modified a renderer");
                return;
            }
            Check(report.MergedRigidAccessories == 1 && a != null && b == null && second.GetComponent<MeshFilter>() == null,
                "Expected exactly one eliminated renderer. " + string.Join(" / ", report.Notes));
            var result = a.GetComponent<MeshFilter>().sharedMesh;
            Check(result != one && result != two && result.vertexCount == positions.Length &&
                result.GetVertexAttributes().SequenceEqual(one.GetVertexAttributes()) && result.bounds.Equals(one.bounds) &&
                result.GetSubMesh(0).bounds.Equals(one.GetSubMesh(0).bounds), "Output layout or bounds changed");
            var indices = result.GetIndices(0);
            Check(indices.Select(i => result.vertices[i]).SequenceEqual(triangles.Select(i => positions[i])) &&
                indices.Select(i => result.colors32[i]).SequenceEqual(triangles.Select(i => colors[i])),
                "Packed channels, triangle order or base vertices were lost");
            if (scenario == "shared") Check(other.GetComponent<MeshFilter>().sharedMesh == one, "Outside mesh use was remapped");
            if (scenario == "reorder") Check(report.ReorderedMeshes == 1, "Joined mesh bypassed vertex permutation");
        }
    }
}
