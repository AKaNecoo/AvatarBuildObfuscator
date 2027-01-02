// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2027 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        private static IEnumerable<Texture2D> LayerSources(LayerPlan plan)
        {
            yield return plan.Basis;
            yield return plan.First.Texture;
            if (plan.Last != null) yield return plan.Last.Texture;
        }

        // Input sharing determines the transaction boundary. Two unrelated
        // materials remain independent even when they use the same shader.
        private static IEnumerable<List<LayerPlan>> LayerBatches(List<LayerPlan> plans)
        {
            var byTexture = new Dictionary<Texture2D, List<LayerPlan>>();
            foreach (var plan in plans)
                foreach (var input in LayerSources(plan))
                {
                    if (!byTexture.TryGetValue(input, out var users))
                        byTexture.Add(input, users = new List<LayerPlan>());
                    users.Add(plan);
                }

            var seen = new HashSet<LayerPlan>();
            foreach (var seed in plans)
            {
                if (!seen.Add(seed)) continue;
                var batch = new List<LayerPlan> { seed };
                for (int i = 0; i < batch.Count; i++)
                    foreach (var input in LayerSources(batch[i]))
                    {
                        if (!byTexture.TryGetValue(input, out var users)) continue;
                        byTexture.Remove(input);
                        foreach (var plan in users)
                            if (seen.Add(plan)) batch.Add(plan);
                    }
                yield return batch;
            }
        }

        // Don't borrow credit from a material excluded by scope, a menu,
        // an inactive swap, a leftover alias or an animated texture key.
        private void BakeLayerBatch(List<LayerPlan> batch, Dictionary<Texture, int> references)
        {
            var required = new Dictionary<Texture2D, int>();
            foreach (var plan in batch)
                foreach (var texture in LayerSources(plan))
                {
                    required.TryGetValue(texture, out int count);
                    required[texture] = count + 1;
                }
            if (batch.Any(plan => plan.Material.isVariant) ||
                required.Any(pair => !references.TryGetValue(pair.Key, out var count) || count != pair.Value))
            {
                report.Note("静态图层：原图有其他引用或材质继承，保留关联组");
                return;
            }

            // Reuse only the same inputs in the same order at the same opacity.
            // Even one different opacity requires a separate composite.
            var outputs = batch.GroupBy(plan => (plan.Material.shader, plan.Basis, plan.Target,
                plan.First.Slot, plan.First.Texture, plan.First.Opacity, plan.Last?.Texture, plan.Last?.Opacity))
                .Select(group => group.ToArray()).ToArray();
            var label = batch[0].Label;
            var generated = new List<Texture2D>(outputs.Length);
            var replacements = new Dictionary<LayerPlan, Texture2D>();
            TextureGrowthPlan growth = null;
            long bytes;
            try
            {
                bytes = outputs.Sum(group => TexturePayloadBytes(group[0].Target));
                if (!FitsTextureBudget(bytes, label, TextureStageLimit - report.LayerTextureBytes)) return;
                if (textureGrowth != null)
                {
                    if (!textureGrowth.TryPlan(label, batch.SelectMany(plan => plan.Writes),
                        outputs.Select(group => group[0].Target), out growth)) return;
                }
                else if (batch.Count > 1 && bytes > required.Keys.Sum(TexturePayloadBytes))
                {
                    report.Note("静态图层：共享底图会生成更大的独立副本，保留关联组");
                    return;
                }

                foreach (var group in outputs)
                {
                    var texture = BakeLayerPlan(group[0]);
                    if (texture == null) throw new InvalidOperationException("Missing layer output");
                    generated.Add(texture);
                    foreach (var plan in group) replacements.Add(plan, texture);
                }
            }
            catch (Exception ex)
            {
                foreach (var image in generated) Object.DestroyImmediate(image);
                if (ex is OperationCanceledException) throw;
                report.Note("静态图层：" + label + " 读取或逐 Mip 画质检查失败，保留关联组 (" + ex.GetType().Name + ")");
                return;
            }

            bool committed = false;
            try
            {
                committed = batch.Count == 1
                    ? CommitLayers(batch[0], replacements[batch[0]])
                    : CommitLayerBatch(batch, replacements);
            }
            finally
            {
                if (!committed)
                    foreach (var image in generated) Object.DestroyImmediate(image);
            }
            if (!committed)
            {
                report.Note("静态图层：写入校验失败，已恢复本组所有材质");
                return;
            }
            growth?.Commit(replacements.Values);
            foreach (var image in generated)
            {
                Own(image);
                if (settings.RenameAssets) report.RenamedAssets++;
            }
            report.LayerTextureBytes += bytes;
            foreach (var plan in batch) RecordBakedLayers(plan, replacements[plan]);
        }

        private static bool CommitLayerBatch(List<LayerPlan> batch, Dictionary<LayerPlan, Texture2D> outputs)
        {
            bool committed = false;
            try
            {
                foreach (var plan in batch) WriteLayers(plan, outputs[plan]);
                committed = batch.All(plan => outputs[plan] != null && LayersMatch(plan, outputs[plan]));
                return committed;
            }
            catch (Exception error) when (!(error is OperationCanceledException)) { return false; }
            finally
            {
                if (!committed)
                {
                    foreach (var plan in batch) WriteLayers(plan, null);
                    if (!batch.All(plan => LayersMatch(plan, null)))
                        throw new InvalidOperationException("Shared layer rollback failed");
                }
            }
        }
    }
}
