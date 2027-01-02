// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        private const long TextureStageLimit = 128L * 1024 * 1024;

        // Count generated mip payloads, including intermediates. A reused output is free.
        // Neither serialized bundle size nor GPU residency can be inferred from this limit.
        private bool FitsTextureBudget(long additional, string label, long stageRemaining = long.MaxValue)
        {
            long remaining = settings.TextureBudgetBytes - report.LayerTextureBytes - report.UvTextureBytes;
            if (additional <= Math.Min(remaining, stageRemaining)) return true;
            report.TextureBudgetSkips++;
            report.Note("实验贴图：" + label + " 超出" + (additional > stageRemaining ? "阶段" : "总") +
                "预算，跳过本组（需要 " + additional + " 字节）");
            return false;
        }

        // Every consumer of a cached rotation uses the same preplanned shift.
        // Island moves and composites are different operations. The shader-specific
        // coordinate compensation stays with the slot, never with the cached pixels.
        private sealed class RotationCache
        {
            public RotationShifts Shifts;
            public readonly Dictionary<Texture2D, Texture2D> Outputs = new Dictionary<Texture2D, Texture2D>();
            public readonly Dictionary<Texture2D, uint> Rejected = new Dictionary<Texture2D, uint>();
        }

        private bool TryRotateGroup(string label, List<UvSlot> plan, RotationCache cache, Mesh mesh = null,
            Action deferGrowth = null, int groupCount = 1)
        {
            var textures = plan.Where(s => s.Texture != null).Select(s => s.Texture).Distinct().ToArray();
            if (textures.Length == 0) return false;
            if (textures.Any(t => !ProfileTextureSupported(t)) || plan.Any(s => !Finite(new Vector3(s.Scale.x, s.Scale.y, 0)) ||
                !Finite(new Vector3(s.Offset.x, s.Offset.y, 0))))
            { report.Note("实验 UV：" + label + "包含未支持格式、非自有或未完整加载的流送贴图、MirrorOnce或非有限坐标，保留"); return false; }
            long additional = textures.Where(t => !cache.Outputs.ContainsKey(t)).Sum(TexturePayloadBytes);
            if (!FitsTextureBudget(additional, label)) return false;
            TextureGrowthPlan growth = null;
            if (textureGrowth != null && !textureGrowth.TryPlan(label,
                plan.Where(s => s.Texture != null).Select(s => (s.Material, s.Property)),
                textures.Where(t => !cache.Outputs.ContainsKey(t)), out growth, deferGrowth)) return false;
            const string qualityReason = "BC7逐Mip画质阈值1/255未通过";
            foreach (var texture in textures)
                if (!cache.Outputs.ContainsKey(texture) && cache.Rejected.TryGetValue(texture, out var version) && version == texture.updateCount)
                { report.Note("实验 UV：" + label + "共享贴图已检查，保留该采样组：" + qualityReason); return false; }

            var layout = mesh == null && cache.Shifts != null ? cache.Shifts.Choose(textures[0], names) : default;
            int shift = layout.ShiftAxes;
            if (shift != 0)
            {
                // First form 1 - uv - shift. Complementing just the retained
                // axis yields uv + shift there, with offsets still in [0,1].
                var delta = new Vector2((shift & 1) != 0 ? .5f : 0f, (shift & 2) != 0 ? .5f : 0f);
                foreach (var slot in plan)
                {
                    if (slot.Compensation != UvCompensation.Primary) continue;
                    slot.Offset -= delta;
                    for (int axis = 0; axis < 2; axis++)
                    {
                        if ((layout.KeepAxes & (1 << axis)) == 0) continue;
                        slot.Scale[axis] = -slot.Scale[axis];
                        slot.Offset[axis] = 1f - slot.Offset[axis];
                    }
                }
            }
            Vector2[] original = null, replacement = null;
            var pending = new Dictionary<Texture2D, Texture2D>();
            try
            {
                if (mesh != null)
                {
                    original = mesh.uv;
                    if (original.Length != mesh.vertexCount || original.Any(v => !Finite(new Vector3(v.x, v.y, 0)))) return false;
                    replacement = original.Select(v => Vector2.one - v).ToArray();
                    if (replacement.Any(v => !Finite(new Vector3(v.x, v.y, 0)))) return false;
                }
                foreach (var texture in textures)
                {
                    if (cache.Outputs.ContainsKey(texture)) continue;
                    uint before = texture.updateCount;
                    try
                    {
                        // Use the actual sampling shader for each BC7 quality cache key.
                        var sampler = mesh != null ? null : groupCount == 1 ? plan[0].Material.shader :
                            plan.First(s => s.Texture == texture).Material.shader;
                        pending[texture] = RotateProfileInput(texture, sampler, layout);
                    }
                    catch (Bc7QualityException)
                    {
                        // Only remember a measured quality rejection, never transient readback failures.
                        if (texture.updateCount == before && ProfileTextureSupported(texture)) cache.Rejected[texture] = before;
                        throw;
                    }
                }
                foreach (var slot in plan)
                {
                    // A compatibility alias may point at a different texture before normalization.
                    slot.Original = slot.Material.GetTexture(slot.Property);
                    slot.OriginalScale = slot.Material.GetTextureScale(slot.Property);
                    slot.OriginalOffset = slot.Material.GetTextureOffset(slot.Property);
                    if (slot.Texture != null)
                        slot.Replacement = pending.TryGetValue(slot.Texture, out var next) ? next : cache.Outputs[slot.Texture];
                }
            }
            catch (Exception error)
            {
                foreach (var copy in pending.Values) Object.DestroyImmediate(copy);
                if (error is OperationCanceledException) throw;
                string reason = error is Bc7QualityException ? qualityReason : error.GetType().Name;
                report.Note("实验 UV：" + label + "逐Mip旋转、格式或画质检查失败，保留该采样组：" + reason); return false;
            }

            if (!CommitRotation(plan, mesh, original, replacement))
            {
                foreach (var copy in pending.Values) Object.DestroyImmediate(copy);
                report.UvRollbacks++;
                report.Note("实验 UV：" + label + " 写入校验失败，已恢复本组的材质和 UV");
                return false;
            }
            // Do not publish, register or charge any output until every slot and UV is valid.
            growth?.Commit(plan.Where(s => s.Texture != null).Select(s => s.Replacement));
            foreach (var pair in pending)
            {
                Own(pair.Value);
                cache.Outputs.Add(pair.Key, pair.Value);
                if (TrackTextureCopies) TrackTextureCopy(pair.Key, pair.Value, true);
                report.TransformedUvTextures++;
                if (TryBlockFormat(pair.Key.format, out _)) report.LosslessCompressedUvTextures++;
                else if (!pair.Key.isReadable || BytesPerPixel(pair.Key.format) == 0) report.DecodedUvTextures++;
                if (pair.Key.format == TextureFormat.BC7) report.RecompressedUvTextures++;
            }
            if (shift != 0)
            {
                report.ShiftedRotationGroups += groupCount;
                report.ShiftedRotationTextures += pending.Count;
            }
            report.ReusedUvTextures += textures.Length - pending.Count;
            report.UvTextureBytes += additional;
            return true;
        }

        private static bool CommitRotation(List<UvSlot> slots, Mesh mesh, Vector2[] original, Vector2[] replacement)
        {
            try
            {
                ApplySlots(slots, false);
                if (mesh != null) IslandMeshLayout.WriteUv0(mesh, replacement);
                if (SlotsMatch(slots, false) && (mesh == null || mesh.uv.SequenceEqual(replacement))) return true;
            }
            catch (Exception error) when (!(error is OperationCanceledException)) { /* Restore below. */ }

            ApplySlots(slots, true);
            if (mesh != null && !mesh.uv.SequenceEqual(original)) IslandMeshLayout.WriteUv0(mesh, original);
            if (!SlotsMatch(slots, true) || mesh != null && !mesh.uv.SequenceEqual(original))
                throw new InvalidOperationException("UV rotation rollback failed");
            return false;
        }

        private static void ApplySlots(List<UvSlot> slots, bool restore)
        {
            foreach (var s in slots)
            {
                if (s.Texture != null) s.Material.SetTexture(s.Property, restore ? s.Original : s.Replacement);
                if (s.Compensation == UvCompensation.None) continue;
                s.Material.SetTextureScale(s.Property, restore ? s.OriginalScale : s.Scale);
                s.Material.SetTextureOffset(s.Property, restore ? s.OriginalOffset : s.Offset);
            }
        }

        private static bool SlotsMatch(List<UvSlot> slots, bool restore)
        {
            foreach (var s in slots)
            {
                if (s.Material.GetTexture(s.Property) != (restore || s.Texture == null ? s.Original : s.Replacement) ||
                    !s.Material.GetTextureScale(s.Property).Equals(restore || s.Compensation == UvCompensation.None ? s.OriginalScale : s.Scale) ||
                    !s.Material.GetTextureOffset(s.Property).Equals(restore || s.Compensation == UvCompensation.None ? s.OriginalOffset : s.Offset))
                    return false;
            }
            return true;
        }
    }
}
