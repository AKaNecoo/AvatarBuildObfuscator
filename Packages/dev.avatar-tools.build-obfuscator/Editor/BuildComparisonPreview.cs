// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditor.SceneManagement;
using UnityEditor;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class BuildComparison
    {
        private const int PreviewSize = 512;
        private readonly Texture2D[] previews = new Texture2D[2];
        private readonly Dictionary<string, float[]> poseInputs = new Dictionary<string, float[]>();

        public bool CanPreview(string pose) => copies.Count == 2 &&
            (string.IsNullOrEmpty(pose) || pose == "initial" || poseInputs.ContainsKey(pose));

        public Texture2D Render(bool obfuscated)
        {
            if (copies.Count != 2) return null;
            RenderPair("initial", null, out var left, out var right);
            return obfuscated ? right : left;
        }

        // The session owns both images and updates them in place when the user
        // changes pose. No build or persistent asset edits occur during replay.
        public void RenderPair(string pose, ComparisonIssue issue, out Texture2D left, out Texture2D right)
        {
            if (issue != null && (Result == null || !Result.issues.Contains(issue)))
                throw new ArgumentException("The issue belongs to another comparison.", nameof(issue));
            if (issue != null) pose = issue.pose;
            RenderSample(pose, issue, Locate(issue, false), Locate(issue, true), out left, out right);
        }

        public IEnumerable<KeyValuePair<string, string>> PreviewTargets()
        {
            if (sites.Count != 2) yield break;
            foreach (var pair in sites[0].OrderBy(p => p.Value.path, StringComparer.Ordinal))
                if (sites[1].TryGetValue(pair.Key, out var other) && RenderMesh(pair.Value.renderer) != null &&
                    RenderMesh(other.renderer) != null)
                    yield return new KeyValuePair<string, string>(pair.Key, pair.Value.path);
        }

        internal Transform PreviewTransform(string key, bool obfuscated) =>
            key != null && sites.Count == 2 && sites[obfuscated ? 1 : 0].TryGetValue(obfuscated ? OutputKey(key) : key, out var item) &&
            item.renderer != null ? item.renderer.transform : null;

        public void RenderTarget(string pose, string key, out Texture2D left, out Texture2D right)
        {
            if (sites.Count != 2 || key == null || !sites[0].TryGetValue(key, out var a) ||
                !sites[1].TryGetValue(OutputKey(key), out var b) || RenderMesh(a.renderer) == null || RenderMesh(b.renderer) == null)
                throw new ArgumentException("Renderer pair unavailable.", nameof(key));
            RenderSample(pose, null, a.renderer, b.renderer, out left, out right);
        }

        private void RenderSample(string pose, ComparisonIssue issue, Renderer a, Renderer b,
            out Texture2D left, out Texture2D right)
        {
            if (!CanPreview(pose)) throw new InvalidOperationException("This sample is unavailable.");
            bool focus = a != null && b != null && (a is MeshRenderer || a is SkinnedMeshRenderer);
            var saved = copies.SelectMany(c => c.GetComponentsInChildren<Transform>(true))
                .Select(t => new LocalTransform(t)).ToArray();
            var enabled = copies.Select(c => c.activeSelf).ToArray();
            try
            {
                foreach (var copy in copies) copy.SetActive(!focus);
                if (!string.IsNullOrEmpty(pose) && pose != "initial")
                {
                    for (int i = 0; i < 2; i++)
                        using (var handler = new HumanPoseHandler(rigs[i].animator.avatar, copies[i].transform))
                            ApplyMuscles(handler, poseInputs[pose]);
                }
                if (focus && !string.IsNullOrEmpty(issue?.shape))
                {
                    var sa = (SkinnedMeshRenderer)a;
                    var sb = (SkinnedMeshRenderer)b;
                    var original = sites[0][issue.rendererKey];
                    var output = sites[1][issue.rendererKey];
                    int ia = sa.sharedMesh.GetBlendShapeIndex(original.shapes[issue.shape]);
                    int ib = sb.sharedMesh.GetBlendShapeIndex(output.shapes[issue.shape]);
                    var indices = output.mergedPartners.TryGetValue(issue.shape, out var partners)
                        ? partners.Select(sa.sharedMesh.GetBlendShapeIndex).ToArray() : Array.Empty<int>();
                    if (ia < 0 || ib < 0 || indices.Any(i => i < 0))
                        throw new InvalidOperationException("The sampled BlendShape is unavailable.");
                    WithWeights(sa, sb, ia, ib, indices, indices.Length == 0 ? null : output.partnerScales[issue.shape],
                        issue.weight, () => DrawPair(a, b, issue));
                }
                else if (focus) DrawPair(a, b, issue);
                else DrawPair(null, null, null);
                left = previews[0];
                right = previews[1];
            }
            finally
            {
                for (int i = 0; i < copies.Count; i++) copies[i].SetActive(enabled[i]);
                foreach (var entry in saved) entry.Restore();
            }
        }

        // Build a mesh-only view so an inactive clothing item can be inspected
        // without enabling its hierarchy, constraints or scripts.
        private static Renderer Isolate(Renderer source, Transform stage, List<Mesh> baked, bool geometryOnly)
        {
            var chain = new Stack<Transform>();
            for (var t = source.transform; t != null; t = t.parent) chain.Push(t);
            var parent = stage;
            foreach (var t in chain)
            {
                var node = new GameObject("Preview node").transform;
                node.SetParent(parent, false);
                node.localPosition = t.localPosition;
                node.localRotation = t.localRotation;
                node.localScale = t.localScale;
                parent = node;
            }
            Mesh mesh = RenderMesh(source);
            if (mesh != null && source is SkinnedMeshRenderer skin)
            {
                mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                baked.Add(mesh);
                skin.BakeMesh(mesh);
                mesh.RecalculateBounds();
            }
            parent.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var view = parent.gameObject.AddComponent<MeshRenderer>();
            var materials = source.sharedMaterials;
            if (geometryOnly)
                view.sharedMaterial = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Material.mat");
            else if (materials.Length == 0) view.enabled = false;
            else view.sharedMaterials = materials;
            if (source.HasPropertyBlock())
            {
                var block = new MaterialPropertyBlock();
                source.GetPropertyBlock(block);
                if (!block.isEmpty) view.SetPropertyBlock(block);
                for (int slot = 0; slot < materials.Length; slot++)
                {
                    source.GetPropertyBlock(block, slot);
                    if (!block.isEmpty) view.SetPropertyBlock(block, slot);
                }
            }
            return view;
        }

        private void DrawPair(Renderer first, Renderer second, ComparisonIssue issue)
        {
            var stage = new GameObject("ABO diagnostic preview") { hideFlags = HideFlags.HideAndDontSave };
            var baked = new List<Mesh>();
            var hidden = new List<Renderer>();
            var previous = RenderTexture.active;
            RenderTexture target = null;
            Camera camera = null;
            try
            {
                SceneManager.MoveGameObjectToScene(stage, scene);
                var groups = new Renderer[2][];
                if (first == null)
                {
                    for (int i = 0; i < 2; i++) groups[i] = copies[i].GetComponentsInChildren<Renderer>();
                }
                else
                {
                    // Keep shape-only fixtures visible, but never fill in a missing material on just one side.
                    bool geometryOnly = first.sharedMaterials.Length == 0 && second.sharedMaterials.Length == 0;
                    groups[0] = rendererKeys.TryGetValue(second, out var key) && accessoryGroups.TryGetValue(key, out var group)
                        ? group.keys.Select(k => Isolate(sites[0][k].renderer, stage.transform, baked, geometryOnly)).ToArray()
                        : new[] { Isolate(first, stage.transform, baked, geometryOnly) };
                    groups[1] = new[] { Isolate(second, stage.transform, baked, geometryOnly) };
                }

                Bounds? frame = null;
                foreach (var renderer in groups.SelectMany(x => x))
                {
                    if (!(renderer is MeshRenderer || renderer is SkinnedMeshRenderer) ||
                        !renderer.enabled || renderer.forceRenderingOff) continue;
                    var bounds = renderer.bounds;
                    if (!Finite(bounds.extents.sqrMagnitude) || !Finite(bounds.center.sqrMagnitude)) continue;
                    if (frame.HasValue) bounds.Encapsulate(frame.Value);
                    frame = bounds;
                }
                var box = frame ?? new Bounds(Baseline.transform.position, Vector3.one);
                bool marker = !string.IsNullOrEmpty(issue?.markerMetric);
                var points = new Vector3[2];
                if (marker)
                {
                    points[0] = Baseline.transform.TransformPoint(issue.baselinePoint);
                    points[1] = Obfuscated.transform.TransformPoint(issue.obfuscatedPoint);
                    box.Encapsulate(points[0]);
                    box.Encapsulate(points[1]);
                }

                var go = new GameObject("Camera");
                go.transform.SetParent(stage.transform, false);
                camera = go.AddComponent<Camera>();
                camera.enabled = false;
                camera.scene = scene;
                camera.overrideSceneCullingMask = EditorSceneManager.GetSceneCullingMask(scene);
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.17f, .17f, .17f, 1);
                camera.orthographic = true;
                camera.orthographicSize = Mathf.Max(.02f, Mathf.Max(box.extents.x, box.extents.y) * 1.16f);
                float depth = Mathf.Max(1, box.extents.z + 1);
                camera.transform.position = box.center + Vector3.forward * depth;
                camera.transform.rotation = Quaternion.Euler(0, 180, 0);
                camera.nearClipPlane = .01f; camera.farClipPlane = depth * 2 + 1;
                var light = go.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1;
                target = RenderTexture.GetTemporary(PreviewSize, PreviewSize, 24);
                camera.targetTexture = target;
                for (int i = 0; i < 2; i++)
                {
                    foreach (var renderer in groups[1 - i])
                    {
                        if (renderer.forceRenderingOff) continue;
                        renderer.forceRenderingOff = true;
                        hidden.Add(renderer);
                    }
                    camera.Render();
                    RenderTexture.active = target;
                    if (previews[i] == null)
                    {
                        previews[i] = new Texture2D(PreviewSize, PreviewSize, TextureFormat.RGBA32, false)
                            { hideFlags = HideFlags.HideAndDontSave };
                        transient.Add(previews[i]);
                    }
                    previews[i].ReadPixels(new Rect(0, 0, PreviewSize, PreviewSize), 0, 0);
                    // Read both frames before drawing diagnostic overlays.
                    foreach (var renderer in hidden) renderer.forceRenderingOff = false;
                    hidden.Clear();
                }
                MeasurePreview();
                for (int i = 0; i < 2; i++)
                {
                    if (marker) MarkPeak(previews[i], camera.WorldToViewportPoint(points[i]));
                    previews[i].Apply(false);
                }
            }
            finally
            {
                foreach (var renderer in hidden) if (renderer != null) renderer.forceRenderingOff = false;
                if (camera != null) camera.targetTexture = null;
                RenderTexture.active = previous;
                if (target != null) RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(stage);
                foreach (var mesh in baked) Object.DestroyImmediate(mesh);
            }
        }

        private static void MarkPeak(Texture2D image, Vector3 viewport)
        {
            if (!Finite(viewport.sqrMagnitude) || viewport.z <= 0) return;
            int cx = Mathf.RoundToInt(viewport.x * (PreviewSize - 1));
            int cy = Mathf.RoundToInt(viewport.y * (PreviewSize - 1));
            for (int y = -15; y <= 15; y++)
                for (int x = -15; x <= 15; x++)
                {
                    int d = x * x + y * y;
                    if (d > 225 || (d < 81 && d > 9)) continue;
                    if (cx + x < 0 || cy + y < 0 || cx + x >= PreviewSize || cy + y >= PreviewSize) continue;
                    image.SetPixel(cx + x, cy + y, d >= 196 || (d < 100 && d > 9)
                        ? Color.black : d >= 169 || (d >= 100 && d < 121) ? Color.white : new Color32(255, 75, 32, 255));
                }
        }
    }
}
