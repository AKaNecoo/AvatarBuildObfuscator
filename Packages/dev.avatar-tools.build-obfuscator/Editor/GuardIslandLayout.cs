// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        private HashSet<Material> laidOutMaterials;

        private void LayoutIslands(RendererIndex index, UvInputs inputs)
        {
            if (unknownDriver || hasAnimatedMeshReferences || inputs.UnresolvedMaterialCurve)
            { report.Note("UV 岛：遇到未知驱动、动态网格或未解析的材质动画，保留原图"); return; }

            var streams = new HashSet<Mesh>(index.All.OfType<MeshRenderer>().Select(r => r.additionalVertexStreams));
            Dictionary<Texture, int> references = textureGrowth?.References;
            var layoutUsers = textureGrowth?.LayoutUsers ?? new Dictionary<Object, int>();
            foreach (var material in inputs.Materials)
            {
                var users = inputs.Users[material];
                if (!owned.Contains(material) || !TextureTarget(material, users) || inputs.SwapMaterials.Contains(material) ||
                    users.Any(r => index.Materials(r).Length != 1 || settings.ExcludeUv.Contains(r) ||
                        r is SkinnedMeshRenderer skin && settings.Exclusions.Contains(skin) ||
                        r is MeshRenderer mr && mr.additionalVertexStreams != null ||
                        r.GetComponent<Cloth>() != null || r.HasPropertyBlock() || AmbiguousShapePath(r.transform) ||
                        BlocksStaticProcessing(inputs, r, material) || inputs.Swaps.Contains(r.transform))) continue;

                var meshes = users.Select(RenderMesh).Distinct().ToArray();
                // Keep first-use order in meshes. Membership probes need no ordering.
                ICollection<Renderer> members = users;
                if (users.Count > 8) members = new HashSet<Renderer>(users);
                if (meshes.Any(m => !IslandMeshLayout.Supports(m) || !owned.Contains(m) || streams.Contains(m) ||
                    index.ByMesh[m].Any(r => !members.Contains(r))) || meshes.Sum(m => (long)m.vertexCount) > 500000) continue;
                var staged = new Dictionary<Texture2D, Texture2D>();
                Dictionary<string, Texture2D> slots;
                IslandMeshLayout[] layouts;
                Vector2[][] uv;
                IslandMove move;
                TextureGrowthPlan growth = null;
                try
                {
                    slots = IslandSlots(material);
                    if (slots == null) continue;
                    var textures = slots.Values.Distinct().ToArray();
                    if (textures.Any(t => !IslandTexture(t)) || !FitsTextureBudget(textures.Sum(TexturePayloadBytes),
                        "UV 岛", TextureStageLimit - report.UvTextureBytes)) continue;
                    if (references == null)
                    {
                        references = new Dictionary<Texture, int>();
                        BuildMetadataInspection.CollectDependencies(root, references, layoutUsers);
                    }
                    // Account for consumers outside RendererIndex, including additional
                    // mesh references on particles, colliders and other components.
                    if (!layoutUsers.TryGetValue(material, out int uses) || uses != users.Count ||
                        meshes.Any(m => !layoutUsers.TryGetValue(m, out int n) || n != index.ByMesh[m].Count())) continue;
                    if (textures.Any(t => !references.TryGetValue(t, out int count) || count != slots.Values.Count(s => s == t)))
                    { report.Note("UV 岛：贴图有其他引用，保留以免增加副本"); continue; }
                    if (textureGrowth != null && !textureGrowth.TryPlan("UV 岛", slots.Keys.Select(p => (material, p)),
                        textures, out growth)) continue;
                    layouts = meshes.Select(m => new IslandMeshLayout(m)).ToArray();
                    move = ChooseIslandMove(layouts, textures);
                    if (move == null) continue;
                    bool changed = false;
                    foreach (var texture in textures) staged.Add(texture, MoveIslandTexture(texture, move, ref changed));
                    if (!changed) { foreach (var t in staged.Values) Object.DestroyImmediate(t); continue; }
                    uv = layouts.Select(l => l.Translate(move.Axes, move.Band)).ToArray();
                }
                catch (Exception e)
                {
                    foreach (var t in staged.Values) Object.DestroyImmediate(t);
                    if (e is OperationCanceledException) throw;
                    report.Note("UV 岛：布局或 Mip 检查失败，保留原组 (" + e.GetType().Name + ")");
                    continue;
                }

                try
                {
                    for (int i = 0; i < meshes.Length; i++) layouts[i].Write(uv[i]);
                    foreach (var slot in slots) material.SetTexture(slot.Key, staged[slot.Value]);
                    if (slots.Any(s => material.GetTexture(s.Key) != staged[s.Value]) ||
                        layouts.Where((l, i) => !l.Mesh.uv.SequenceEqual(uv[i])).Any())
                        throw new InvalidOperationException("UV layout commit failed");
                }
                catch
                {
                    foreach (var layout in layouts) layout.Write(layout.Original);
                    foreach (var slot in slots) material.SetTexture(slot.Key, slot.Value);
                    foreach (var t in staged.Values) Object.DestroyImmediate(t);
                    if (slots.Any(s => material.GetTexture(s.Key) != s.Value) || layouts.Any(l => !l.Mesh.uv.SequenceEqual(l.Original)))
                        throw new InvalidOperationException("UV layout rollback failed");
                    report.Note("UV 岛：写入失败，已恢复网格和材质");
                    continue;
                }
                growth?.Commit(slots.Values.Select(t => staged[t]));
                foreach (var pair in staged)
                {
                    Own(pair.Value);
                    if (TrackTextureCopies) TrackTextureCopy(pair.Key, pair.Value, true);
                    if (TryBlockFormat(pair.Key.format, out _)) report.LosslessCompressedUvTextures++;
                    report.UvTextureBytes += TexturePayloadBytes(pair.Value);
                }
                if (laidOutMaterials == null) laidOutMaterials = new HashSet<Material>();
                laidOutMaterials.Add(material);
                report.TransformedUvTextures += staged.Count;
                report.TransformedUvMaterials++;
                report.TransformedUvMeshes += meshes.Length;
                if (!move.Band.Local) report.WrappedIslandMaterials++;
                else report.LocalIslandMaterials++;
            }
            if (laidOutMaterials == null) report.Note("UV 岛：未找到可换位的独立岛组或符合条件的材质");
        }

        // Read complete CPU mip data only. Never change streaming requests or import
        // settings, including when the source is an asset outside our ownership.
        private static bool IslandTexture(Texture2D t) => t != null && t.isReadable && (t.mipmapCount == 1 || QualitySettings.globalTextureMipmapLimit == 0 &&
                t.activeMipmapLimit == 0 && string.IsNullOrEmpty(t.mipmapLimitGroup) && t.requestedMipmapLevel <= 0) &&
            t.width >= 8 && t.height >= 8 && Mathf.IsPowerOfTwo(t.width) && Mathf.IsPowerOfTwo(t.height) &&
            (!t.streamingMipmaps || t.loadedMipmapLevel == 0) &&
            t.wrapModeU == TextureWrapMode.Repeat && t.wrapModeV == TextureWrapMode.Repeat &&
            (TryBlockFormat(t.format, out _) || t.format == TextureFormat.RGBA32 || t.format == TextureFormat.RGB24);

        private Dictionary<string, Texture2D> IslandSlots(Material m)
        {
            if (m.shader == null || !m.HasProperty("_MainTex") || !(m.GetTexture("_MainTex") is Texture2D main)) return null;
            bool unlit = BuiltinUnlit(m);
            if (!unlit)
            {
                var extra = new List<List<UvSlot>>();
                if (ProfilePlan(m, extra, out string family, out _) == null || family != "lilToon" || extra.Count != 0 ||
                    !StandardLilPass(m.shader, out _) ||
                    Active(m, "_UseMain2ndTex", "_UseMain3rdTex", "_UseEmission", "_UseEmission2nd", "_UseBump2ndMap",
                        "_UseMatCapCustomNormal", "_UseMatCap2ndCustomNormal", "_UseBacklight", "_ShiftBackfaceUV",
                        "_UDIMDiscardCompile", "_UDIMDiscardMode", "_UseDissolve", "_UseEncryption") ||
                    m.HasProperty("_IDMaskFrom") && m.GetFloat("_IDMaskFrom") == 0 ||
                    !m.GetVector("_MainTex_ScrollRotate").Equals(Vector4.zero)) return null;
            }
            var slots = new Dictionary<string, Texture2D>();
            foreach (string p in m.GetTexturePropertyNames())
            {
                var t = m.GetTexture(p);
                if (t == null) continue;
                // MatCap images use view-space UVs and reflection cubes use a direction.
                if (!unlit && (p == "_MatCapTex" || p == "_MatCap2ndTex" || p == "_ReflectionCubeTex")) continue;
                if (p != "_MainTex" && (unlit || !IslandMap(p))) return null;
                if (!(t is Texture2D tex) || !m.GetTextureScale(p).Equals(Vector2.one) ||
                    !m.GetTextureOffset(p).Equals(Vector2.zero) ||
                    (p == "_BaseMap" || p == "_BaseColorMap") && tex != main) return null;
                slots.Add(p, tex);
            }
            return slots.ContainsKey("_MainTex") ? slots : null;
        }

        private static bool IslandMap(string p)
        {
            switch (p)
            {
                case "_BaseMap": case "_BaseColorMap": case "_BumpMap": case "_AlphaMask":
                case "_MainColorAdjustMask": case "_ShadowStrengthMask": case "_ShadowBorderMask":
                case "_ShadowBlurMask": case "_ReflectionColorTex": case "_MetallicGlossMap":
                case "_RimColorTex": case "_SmoothnessTex": case "_MatCapBlendMask": case "_MatCap2ndBlendMask":
                    return true;
                default: return false;
            }
        }

        private sealed class IslandMove
        {
            internal int Axes;
            internal IslandBand Band;
            internal float Gap;
            internal bool UseWholeMip(int w, int h) =>
                !Band.Local || Gap * (Band.Paired ? Math.Min(w, h) : Axes == 1 ? h : w) < 16;
        }

        // Prefer the original split on either axis. Only if neither works, try
        // moving the central half or an edge quarter around a blocked midline.
        private static readonly IslandBand[][] IslandBands =
        {
            new[] { IslandBand.LowHalf, IslandBand.HighHalf },
            new[] { IslandBand.Middle, IslandBand.LowEdge, IslandBand.HighEdge }
        };

        private IslandMove ChooseIslandMove(IslandMeshLayout[] layouts, Texture2D[] textures)
        {
            int count = layouts.Sum(l => l.Islands.Length);
            if (count < 2) return null;
            var rng = new System.Random(names.NextSeed());
            int first = rng.Next(2) + 1;
            var axes = new[] { first, 3 - first };
            int possible = IslandAxes(layouts);
            if (possible == 0) return null;
            if (count >= 3 && textures.All(t => t.anisoLevel <= 1 && t.mipMapBias >= 0))
            {
                var rejectedGap = new float[3];
                foreach (var candidates in IslandBands)
                foreach (int axis in axes)
                {
                    if ((possible & axis) == 0) continue;
                    var move = TryRegions(axis, candidates);
                    if (move != null) return move;
                }

                // Obstructions in the same rows AND columns can block every
                // full band. Try a pair of smaller patches before wrapping.
                // A quarter window can never clear more than 1/8 on either side.
                if (textures.All(t => Math.Min(t.width, t.height) >= 128))
                foreach (int axis in axes)
                {
                    if ((possible & axis) == 0 || rejectedGap[axis] >= .125f) continue;
                    var move = TryRegions(axis, IslandPairs(layouts, axis));
                    if (move != null) return move;
                }

                IslandMove TryRegions(int axis, IEnumerable<IslandBand> candidates)
                {
                    // A wider clearance requires fewer identical tail mips.
                    // Smaller gaps on the same axis cannot rescue a failed tail.
                    IslandMove best = null;
                    int ties = 0;
                    foreach (var band in candidates)
                    {
                        float gap = IslandGap(layouts, axis, band);
                        if (gap <= rejectedGap[axis] || best != null && gap < best.Gap) continue;
                        if (best == null || gap > best.Gap) ties = 0;
                        if (++ties == 1 || rng.Next(ties) == 1)
                            best = new IslandMove { Axes = axis, Band = band, Gap = gap };
                    }
                    if (best == null) return null;
                    if (textures.All(t => !best.UseWholeMip(t.width, t.height) && TailMatches(t, best))) return best;
                    rejectedGap[axis] = best.Gap;
                    return null;
                }
            }
            return new IslandMove { Axes = possible == 3 ? rng.Next(1, 4) : possible };
        }

        private static IEnumerable<IslandBand> IslandPairs(IslandMeshLayout[] layouts, int axis)
        {
            // Fold the two halves onto one eight-cell grid. Only pairs with
            // centers in both windows need the full bounds and seam check.
            var cells = new int[4, 8];
            foreach (var layout in layouts)
            foreach (var island in layout.Islands)
            {
                var center = island.center;
                int u = (int)((axis == 1 ? center.x : center.y) * 8);
                int v = (int)((axis == 1 ? center.y : center.x) * 8);
                if (u < 8 && v < 8) cells[u % 4, v] |= u < 4 ? 1 : 2;
            }
            for (int u = 0; u <= 2; u++)
            for (int v = 0; v <= 6; v++)
            {
                int occupied = cells[u, v] | cells[u + 1, v] | cells[u, v + 1] | cells[u + 1, v + 1];
                if (occupied == 3) yield return IslandBand.Pair(u, v);
            }
        }

        private static int IslandAxes(IslandMeshLayout[] layouts)
        {
            int low = 0, high = 0;
            foreach (var layout in layouts)
            foreach (var island in layout.Islands)
            {
                var center = island.center;
                int mask = (center.x < .5f ? 1 : 0) | (center.y < .5f ? 2 : 0);
                low |= mask;
                high |= 3 ^ mask;
                if ((low & high) == 3) return 3;
            }
            return low & high;
        }

        private static float IslandGap(IslandMeshLayout[] layouts, int axis, IslandBand band)
        {
            float gap = .25f;
            bool stationary = false;
            int occupied = 0;
            foreach (var layout in layouts)
            foreach (var r in layout.Islands)
            {
                float min = axis == 1 ? r.yMin : r.xMin, max = axis == 1 ? r.yMax : r.xMax;
                var center = r.center;
                bool moving = band.Contains(axis, center.x, center.y);
                float clearance = band.Paired ? band.PairClearance(axis == 1 ? r.xMin : r.yMin,
                    axis == 1 ? r.xMax : r.yMax, min, max, moving) : band.Clearance(min, max);
                gap = Mathf.Min(gap, clearance);
                if (gap <= 0) return 0;
                if (!moving) stationary = true;
                else occupied |= (axis == 1 ? center.x : center.y) < .5f ? 1 : 2;
            }
            return stationary && occupied == 3 ? gap : 0;
        }

        // At a seam the parent mip can be sampled by both bands. A local move
        // is safe there only when BOTH translations give bit-identical data.
        private static bool TailMatches(Texture2D source, IslandMove move)
        {
            TryBlockFormat(source.format, out var block);
            for (int i = source.mipmapCount - 1; i >= 0; i--)
            {
                int w = Math.Max(1, source.width >> i), h = Math.Max(1, source.height >> i);
                if (!move.UseWholeMip(w, h)) break;
                var data = source.GetPixelData<byte>(i).ToArray();
                if (!data.AsSpan().SequenceEqual(IslandMipLayout.Move(data, w, h, BytesPerPixel(source.format), block, move.Axes))) return false;
            }
            return true;
        }

        private Texture2D MoveIslandTexture(Texture2D source, IslandMove move, ref bool changed)
        {
            var copy = new Texture2D(source.width, source.height, source.format, source.mipmapCount,
                !GraphicsFormatUtility.IsSRGBFormat(source.graphicsFormat));
            try
            {
                TryBlockFormat(source.format, out var block);
                for (int mip = 0; mip < source.mipmapCount; mip++)
                {
                    if (source.streamingMipmaps && source.loadedMipmapLevel != 0)
                        throw new InvalidOperationException("Not all levels resident");
                    int w = Math.Max(1, source.width >> mip), h = Math.Max(1, source.height >> mip);
                    var input = source.GetPixelData<byte>(mip).ToArray();
                    var output = IslandMipLayout.Move(input, w, h, BytesPerPixel(source.format), block,
                        move.Axes, move.UseWholeMip(w, h) ? default : move.Band);
                    if (!changed) changed = !input.AsSpan().SequenceEqual(output);
                    copy.SetPixelData(output, mip);
                }
                if (!IslandTexture(source)) throw new InvalidOperationException("Source mip residency changed");
                copy.Apply(false, false);
                ConfigureRotatedTexture(source, copy);
                return copy;
            }
            catch { Object.DestroyImmediate(copy); throw; }
        }
    }
}
