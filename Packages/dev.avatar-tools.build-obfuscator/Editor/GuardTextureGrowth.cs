// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        // A single snapshot of the rewritten build graph, scoped to the synchronous
        // texture passes. Count serialized slots, including menus and animation keys,
        // once per owner. Distinct textures with identical pixels are still distinct.
        private TextureGrowthTracker textureGrowth;

        private sealed class TextureGrowthTracker
        {
            internal readonly Dictionary<Texture, int> References = new Dictionary<Texture, int>();
            internal readonly Dictionary<Object, int> LayoutUsers;
            private readonly GuardReport report;

            internal TextureGrowthTracker(GameObject root, bool layout, GuardReport report)
            {
                this.report = report;
                if (layout) LayoutUsers = new Dictionary<Object, int>();
                BuildMetadataInspection.CollectDependencies(root, References, LayoutUsers);
            }

            // All three producers validate the result against its template in
            // ConfigureRotatedTexture, including dimensions, graphics format and
            // mip count. Predict before staging any pixels. Reuses have no template
            // charge, but replacing the last original slot still frees its payload.
            internal bool TryPlan(string label, IEnumerable<(Material material, string property)> writes,
                IEnumerable<Texture2D> newOutputs, out TextureGrowthPlan plan, Action deferExcess = null)
            {
                plan = new TextureGrowthPlan(References, report);
                try
                {
                    foreach (var slot in writes)
                    {
                        // An inherited texture need not have a corresponding local slot.
                        if (slot.material.isVariant) return Unknown(label);
                        var source = slot.material.GetTexture(slot.property);
                        if (ReferenceEquals(source, null)) continue;
                        if (!(source is Texture2D input) || input == null ||
                            !plan.RemoveSlot(input, out bool detached)) return Unknown(label);
                        if (detached)
                        {
                            long bytes = Payload(input);
                            if (bytes <= 0) return Unknown(label);
                            plan.NetBytes = checked(plan.NetBytes - bytes);
                        }
                    }
                    foreach (var output in newOutputs)
                    {
                        long bytes = Payload(output);
                        if (bytes <= 0) return Unknown(label);
                        plan.NetBytes = checked(plan.NetBytes + bytes);
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { return Unknown(label); }
                if (plan.NetBytes <= report.TextureGrowthLimitBytes) return true;
                // A later profile might release the other references to this input.
                // Defer only a known excess, never a failed reference or payload check.
                if (deferExcess != null) { deferExcess(); return false; }
                report.TextureGrowthSkips++;
                report.Note("贴图净增量：" + label + " 处理后预计净增 " + plan.NetBytes + " 字节，超出上限，保留本组");
                return false;
            }

            private static long Payload(Texture2D image)
            {
                var row = new TextureUsage();
                MeasureTexture(image, row);
                return row.bytes;
            }

            private bool Unknown(string label)
            {
                report.TextureGrowthUnknownSkips++;
                report.Note("贴图净增量：" + label + " 无法确认贴图引用或完整 Mip 大小，保留本组");
                return false;
            }
        }

        // No changes to shared counts until the entire material/mesh group has
        // passed write verification. Dropping a failed plan costs no budget.
        private sealed class TextureGrowthPlan
        {
            private readonly Dictionary<Texture, int> references;
            private readonly Dictionary<Texture, int> remaining = new Dictionary<Texture, int>();
            private readonly GuardReport report;
            internal long NetBytes;

            internal TextureGrowthPlan(Dictionary<Texture, int> references, GuardReport report)
            {
                this.references = references;
                this.report = report;
                NetBytes = report.TextureGrowthBytes;
            }

            internal bool RemoveSlot(Texture image, out bool detached)
            {
                detached = false;
                if (!remaining.TryGetValue(image, out int count)) references.TryGetValue(image, out count);
                if (count <= 0) return false;
                remaining[image] = count - 1;
                detached = count == 1;
                return true;
            }

            internal void Commit(IEnumerable<Texture> addedSlots)
            {
                foreach (var pair in remaining) references[pair.Key] = pair.Value;
                foreach (var image in addedSlots)
                {
                    references.TryGetValue(image, out int count);
                    references[image] = count + 1;
                }
                report.TextureGrowthBytes = NetBytes;
            }
        }
    }
}
