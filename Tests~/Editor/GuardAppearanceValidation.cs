// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Linq;
using System.Reflection;
using AvatarTools.Obfuscation.Editor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        private const BindingFlags ComparisonPrivate = BindingFlags.Instance | BindingFlags.NonPublic;

        private static void MaterialInspection(string kind)
        {
            var root = Root();
            root.AddComponent<VRCAvatarDescriptor>();
            var source = Renderer(root, "Cloth", Mesh());
            var original = Track(new Material(CreateMaskShader(out _)));
            var mask = Track(new Texture2D(4, 4) { name = "Mask" });
            original.SetTexture("_ReflectionColorTex", mask);
            original.SetTexture("_MatCapBlendMask", mask);
            source.sharedMaterials = new[] { original, original };
            using (var comparison = new BuildComparison())
            {
                var result = comparison.Run(root, null, false);
                Check(result.status == "sample-checks-passed" && result.materialPairs == 2 &&
                    result.textureSlotsChecked == 4 && result.materialDifferences == 0, "Cloned masks flagged: " + JsonUtility.ToJson(result));
                var right = comparison.Obfuscated.GetComponentInChildren<SkinnedMeshRenderer>(true);
                var changed = Track(new Material(right.sharedMaterials[0]));
                if (kind == "masks")
                {
                    changed.SetTexture("_ReflectionColorTex", null);
                    changed.SetTexture("_MatCapBlendMask", null);
                    right.sharedMaterials = new[] { changed };
                }
                else if (kind == "added")
                {
                    changed.SetTexture("_EmptyTex", mask);
                    right.sharedMaterials = new[] { changed, null, original };
                }
                else
                {
                    changed.shader = Shader.Find("Unlit/Texture");
                    changed.renderQueue = 3100;
                    right.sharedMaterials = new[] { right.sharedMaterials[0], changed };
                }
                typeof(BuildComparison).GetMethod("CompareGeometry", ComparisonPrivate).Invoke(comparison, null);
                var roundTrip = JsonUtility.FromJson<BuildComparisonResult>(JsonUtility.ToJson(result));
                var issues = roundTrip.issues.Where(i => i.category == "material").ToArray();
                Check(issues.Length == result.materialDifferences && issues.All(i => i.path == "Cloth") &&
                    result.issues.Where(i => i.category == "material").All(i => comparison.Locate(i, true) == right),
                    "Wrong material issue target");
                if (kind == "masks")
                    Check(issues.Length == 3 && issues.Any(i => i.materialSlot == 1 && i.materialChange == "slot-removed") &&
                        issues.Where(i => i.materialSlot == 0 && i.materialChange == "texture-missing")
                            .Select(i => i.materialProperty).OrderBy(x => x).SequenceEqual(new[] { "_MatCapBlendMask", "_ReflectionColorTex" }),
                        "Dropped slots hid retained material changes");
                else if (kind == "added")
                    Check(issues.Length == 3 && issues.Any(i => i.materialChange == "slot-added" && i.materialSlot == 2) &&
                        issues.Any(i => i.materialChange == "texture-added" && i.materialProperty == "_EmptyTex") &&
                        issues.Any(i => i.materialChange == "material-missing" && i.materialSlot == 1), "Incorrect added slot details");
                else
                    Check(issues.Any(i => i.materialChange == "shader") && issues.Any(i => i.materialChange == "queue") &&
                        issues.All(i => i.materialSlot == 1), "Wrong shader or queue");
            }
            Check(source.sharedMaterials.All(m => m == original) && original.GetTexture("_ReflectionColorTex") == mask &&
                original.GetTexture("_MatCapBlendMask") == mask, "Source masks changed");
        }

        private static void PreviewThreshold()
        {
            using (var comparison = new BuildComparison())
            {
                var frames = (Texture2D[])typeof(BuildComparison).GetField("previews", ComparisonPrivate).GetValue(comparison);
                for (int i = 0; i < 2; i++)
                {
                    frames[i] = Track(new Texture2D(512, 512, TextureFormat.RGBA32, false));
                    frames[i].SetPixels32(new Color32[512 * 512]);
                }
                var measure = typeof(BuildComparison).GetMethod("MeasurePreview", ComparisonPrivate);
                measure.Invoke(comparison, null);
                Check(!comparison.HasPreviewDetail && comparison.ChangedPixels == 0, "Blank preview reported detail");
                var pixels = frames[1].GetRawTextureData<Color32>();
                pixels[0] = new Color32(0, 0, 0, 255);
                pixels[1] = new Color32(3, 0, 0, 0);
                pixels[2] = new Color32(0, 4, 0, 0);
                pixels[3] = new Color32(0, 0, 190, 0);
                measure.Invoke(comparison, null);
                var map = comparison.Heatmap;
                Check(comparison.HasPreviewDetail && comparison.PeakDelta == 190 && comparison.ChangedPixels == 2 &&
                    map.GetPixels32()[2].r == 255 && map.GetPixels32()[1].r != 255, "Threshold, alpha or heatmap changed");
                frames[0].SetPixel(12, 12, Color.red);
                comparison.SetDifferenceThreshold(0);
                Check(comparison.ChangedPixels == 3 && comparison.Heatmap == map, "Overlay entered the comparison");
                comparison.SetDifferenceThreshold(255);
                Check(comparison.ChangedPixels == 0 && comparison.PeakDelta == 190, "Peak depends on threshold");
            }
        }

        private static void PreviewAppearance()
        {
            var root = Root();
            root.AddComponent<VRCAvatarDescriptor>();
            var mesh = Mesh();
            mesh.triangles = new[] { 0, 1, 2, 2, 1, 0 };
            var cloth = Renderer(root, "Coat", mesh);
            var original = Track(new Material(Shader.Find("Unlit/Color")) { color = Color.red });
            cloth.sharedMaterial = original;
            cloth.gameObject.SetActive(false);
            Texture2D map;
            var active = RenderTexture.active;
            using (var comparison = new BuildComparison())
            {
                var result = comparison.Run(root, null, false);
                Check(result.status == "sample-checks-passed", "Invalid visual fixture: " + JsonUtility.ToJson(result));
                var key = comparison.PreviewTargets().Single(kv => kv.Value == "Coat").Key;
                comparison.RenderTarget("initial", key, out var a, out var b);
                map = comparison.Heatmap;
                Check(comparison.HasPreviewDetail && comparison.ChangedPixels == 0, "Identical renderer preview mismatch");
                var right = comparison.Obfuscated.GetComponentInChildren<SkinnedMeshRenderer>(true);
                right.sharedMaterial = Track(new Material(original) { color = Color.blue });
                comparison.RenderTarget("initial", key, out var a2, out var b2);
                Check(a == a2 && b == b2 && comparison.Heatmap == map && comparison.PeakDelta > 240 &&
                    comparison.ChangedPixels > 5000 && comparison.ChangedPixels < map.width * map.height / 2 &&
                    result.materialDifferences == 0 && result.issues.Count == 0, "Color-only difference missed or classified as a lost reference");
                right.sharedMaterial = original;
                var block = new MaterialPropertyBlock();
                block.SetColor("_Color", Color.blue);
                right.SetPropertyBlock(block, 0);
                comparison.RenderTarget("initial", key, out _, out _);
                Check(comparison.ChangedPixels > 5000 && !cloth.HasPropertyBlock(), "Lost per-slot preview override");
                right.SetPropertyBlock(null, 0);
                right.sharedMaterials = Array.Empty<Material>();
                comparison.RenderTarget("initial", key, out _, out _);
                Check(b.GetPixels32().Distinct().Count() == 1 && comparison.ChangedPixels > 5000, "Lost slot received a fallback material");
                Check(!right.gameObject.activeSelf && !cloth.gameObject.activeSelf && RenderTexture.active == active,
                    "Renderer focus leaked preview state");
            }
            Check(map == null && cloth.sharedMaterial == original && original.color == Color.red, "Leaked image or edited source");
        }
    }
}
