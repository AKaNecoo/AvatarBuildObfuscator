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
    }
}
