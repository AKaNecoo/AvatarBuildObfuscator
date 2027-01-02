// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2027 Avatar Build Obfuscator contributors

using System;
using System.Linq;
using AvatarTools.Obfuscation.Editor;
using UnityEditor;
using UnityEngine;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        private static void SharedLayerCases()
        {
            foreach (string scenario in new[] { "same", "distinct", "late", "opacity", "chain", "rotated", "scope",
                "external", "excluded", "inactive", "unsupported", "two", "alias", "animated", "budget", "order" })
                Run("Shared layer batch / " + scenario, () => SharedLayerCase(scenario));
        }

        private static void SharedLayerCase(string scenario)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.bakeStaticLayers = marker.auditBuild = true;
            marker.limitTextureGrowth = scenario != "same" && scenario != "late";
            marker.renameAssets = scenario == "rotated";
            marker.experimentalUvTransform = scenario == "rotated";
            marker.textureGrowthMiB = 0;
            var basis = LayerPixels(false, "second");
            var art = LayerPixels(true, "second");
            var upper = LayerPixels(false, "second");
            if (scenario == "budget")
            {
                basis = Track(new Texture2D(512, 512, TextureFormat.RGBA32, true, false));
                art = Track(new Texture2D(512, 512, TextureFormat.RGBA32, true, false));
                basis.filterMode = art.filterMode = FilterMode.Point;
                basis.Apply(); art.Apply();
                marker.textureBudgetMiB = 1;
            }
            var first = BudgetRenderer(root, "First", basis, "lilToon");
            var second = BudgetRenderer(root, "Second",
                scenario == "distinct" || scenario == "chain" ? LayerPixels(false, "second") : basis, "lilToon");
            var third = scenario == "chain" ? BudgetRenderer(root, "Third", (Texture2D)second.sharedMaterial.mainTexture, "lilToon") : null;
            var renderers = third == null ? new[] { first, second } : new[] { first, second, third };
            var materials = renderers.Select(r => r.sharedMaterial).ToArray();
            foreach (var material in materials)
            {
                material.SetFloat("_UseMain2ndTex", 1);
                material.SetTexture("_Main2ndTex", art);
                if (scenario == "two" || scenario == "order")
                {
                    material.SetFloat("_UseMain3rdTex", 1);
                    material.SetTexture("_Main3rdTex", upper);
                }
            }
            if (scenario == "chain") third.sharedMaterial.SetTexture("_Main2ndTex", upper);
            if (scenario == "order")
            {
                second.sharedMaterial.SetTexture("_Main2ndTex", upper);
                second.sharedMaterial.SetTexture("_Main3rdTex", art);
            }
            if (scenario == "unsupported") second.sharedMaterial.SetFloat("_Main2ndTexBlendMode", 3);
            if (scenario == "opacity") second.sharedMaterial.SetColor("_Color2nd", new Color(1, 1, 1, .65f));
            if (scenario == "alias") second.sharedMaterial.SetTexture("_MatCapBlendMask", art);
            if (scenario == "inactive" || scenario == "excluded") second.gameObject.SetActive(false);
            if (scenario == "scope" || scenario == "excluded")
            {
                marker.limitTextureProtection = true;
                marker.textureProtectionRenderers = new Renderer[] { first };
            }
            if (scenario == "external") BudgetRenderer(root, "Other", art);
            if (scenario == "animated")
            {
                var clip = Track(new AnimationClip());
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Second", typeof(SkinnedMeshRenderer),
                    "material._Color2nd.a"), AnimationCurve.Linear(0, 0, 1, 1));
                Controller(root, clip);
            }
            var saved = materials.Select(m => EditorJsonUtility.ToJson(m)).ToArray();
            var original = art.GetRawTextureData<byte>().ToArray();
            var processor = new GuardProcessor(root, new GuardSettings(marker), value => Track(value));
            var report = processor.Run();
            Check(original.SequenceEqual(art.GetRawTextureData<byte>()) &&
                saved.SequenceEqual(materials.Select(m => EditorJsonUtility.ToJson(m))), "Shared source changed");
            bool kept = new[] { "scope", "external", "excluded", "unsupported", "alias", "animated", "budget" }.Contains(scenario);
            var copies = renderers.Select(r => r.sharedMaterial).ToArray();
            string note = string.Join(" / ", report.Notes);
            if (kept)
            {
                Check(report.BakedLayers == 0 && report.LayerTextureBytes == 0 && copies.All(m =>
                    m.GetTexture("_Main2ndTex") == art && m.GetFloat("_UseMain2ndTex") == 1), "Partial bake: " + note);
                if (scenario == "budget") Check(report.TextureBudgetSkips == 1, "Work cap ignored");
                return;
            }

            bool stacked = scenario == "two" || scenario == "order";
            int unique = scenario == "chain" ? 3 :
                scenario == "distinct" || scenario == "opacity" || scenario == "order" ? 2 : 1;
            int detached = stacked || scenario == "chain" ? 2 : 1;
            Check(report.BakedLayers == copies.Length * (stacked ? 2 : 1) && report.DetachedLayers == detached,
                $"Wrong slot/texture count {report.BakedLayers}/{report.DetachedLayers}: {note}");
            Check(copies.All(m => m.GetTexture("_Main2ndTex") == null && m.GetFloat("_UseMain2ndTex") == 0 &&
                (!stacked || m.GetTexture("_Main3rdTex") == null && m.GetFloat("_UseMain3rdTex") == 0)) &&
                copies.Select(m => m.mainTexture).Distinct().Count() == unique, "Composite reuse: " + note);
            long bytes = basis.GetRawTextureData<byte>().Length;
            Check(report.LayerTextureBytes == bytes * unique, "Incorrect composite cost");
            if (marker.limitTextureGrowth)
                CheckGrowth(report, bytes * (unique - detached - (third != null || scenario == "distinct" ? 2 : 1)));
            if (scenario == "late")
            {
                first.sharedMaterial.SetTexture("_MatCapBlendMask", art);
                Check(new BuildAuditCompletion().OnPreprocessAvatar(root) && report.DetachedLayers == 0,
                    "A shared layer returned at SDK completion");
            }
        }
    }
}
