// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        private HashSet<Material> laidOutMaterials;

        private void LayoutIslands(RendererIndex index, UvInputs inputs)
        {
            if (unknownDriver || hasAnimatedMeshReferences || inputs.UnresolvedMaterialCurve ||
                GraphicsSettings.currentRenderPipeline != null || SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11 ||
                EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
            { report.Note("UV 岛：需要 Windows D3D11 内置管线，无未知驱动、动态网格或未解析的材质动画"); return; }

            var streams = new HashSet<Mesh>(index.All.OfType<MeshRenderer>().Select(r => r.additionalVertexStreams));
            Dictionary<Texture, int> references = null;
            var layoutUsers = new Dictionary<Object, int>();
            foreach (var material in inputs.Materials)
            {
                var users = inputs.Users[material];
                if (!owned.Contains(material) || !TextureTarget(material, users) || inputs.SwapMaterials.Contains(material) ||
                    users.Any(r => index.Materials(r).Length != 1 || settings.ExcludeUv.Contains(r) ||
                        r is SkinnedMeshRenderer skin && settings.Exclusions.Contains(skin) ||
                        r is MeshRenderer mr && mr.additionalVertexStreams != null ||
                        r.GetComponent<Cloth>() != null || r.HasPropertyBlock() || AmbiguousShapePath(r.transform) ||
                        inputs.Animated.ContainsKey(r.transform) || inputs.Swaps.Contains(r.transform))) continue;

                var meshes = users.Select(RenderMesh).Distinct().ToArray();
                if (meshes.Any(m => !IslandMeshLayout.Supports(m) || !owned.Contains(m) || streams.Contains(m) ||
                    index.ByMesh[m].Any(r => !users.Contains(r))) || meshes.Sum(m => (long)m.vertexCount) > 500000) continue;
                var staged = new Dictionary<Texture2D, Texture2D>();
                Dictionary<string, Texture2D> slots;
                IslandMeshLayout[] layouts;
                Vector2[][] uv;
                IslandMove move;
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
                    layouts = meshes.Select(m => new IslandMeshLayout(m)).ToArray();
                    move = ChooseIslandMove(layouts, textures);
                    if (move == null) continue;
                    uv = layouts.Select(l => l.Translate(move.Axes, move.Band)).ToArray();
                    bool changed = false;
                    foreach (var texture in textures) staged.Add(texture, MoveIslandTexture(texture, move, ref changed));
                    if (!changed) { foreach (var t in staged.Values) Object.DestroyImmediate(t); continue; }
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
                foreach (var pair in staged)
                {
                    Own(pair.Value);
                    if (settings.AuditBuild || settings.BakeLayers) TrackTextureCopy(pair.Key, pair.Value, true);
                    if (TryBlockFormat(pair.Key.format, out _)) report.LosslessCompressedUvTextures++;
                    report.UvTextureBytes += TexturePayloadBytes(pair.Value);
                }
                if (laidOutMaterials == null) laidOutMaterials = new HashSet<Material>();
                laidOutMaterials.Add(material);
                report.TransformedUvTextures += staged.Count;
                report.TransformedUvMaterials++;
                report.TransformedUvMeshes += meshes.Length;
                if (move.Band < 0) report.WrappedIslandMaterials++;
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
            internal int Axes, Band = -1;
            internal float Gap;
            internal bool UseWholeMip(int w, int h) => Band < 0 || Gap * (Axes == 1 ? h : w) < 16;
        }

        private IslandMove ChooseIslandMove(IslandMeshLayout[] layouts, Texture2D[] textures)
        {
            var islands = layouts.SelectMany(l => l.Islands).ToArray();
            if (islands.Length < 2) return null;
            var rng = new System.Random(names.NextSeed());
            int first = rng.Next(2) + 1, possible = 0;
            foreach (int axis in new[] { first, 3 - first })
            {
                bool horizontal = axis == 1;
                bool Low(Rect r) => (horizontal ? r.center.x : r.center.y) < .5f;
                if (!islands.Any(Low) || islands.All(Low)) continue;
                possible |= axis;
                if (textures.Any(t => t.anisoLevel > 1 || t.mipMapBias < 0)) continue;
                float gap = .25f;
                int[] occupied = new int[2];
                foreach (var r in islands)
                {
                    float min = horizontal ? r.yMin : r.xMin, max = horizontal ? r.yMax : r.xMax;
                    int side = min >= .5f ? 1 : 0;
                    gap = Mathf.Min(gap, Mathf.Min(min - side * .5f, (side + 1) * .5f - max));
                    occupied[side] |= Low(r) ? 1 : 2;
                }
                if (gap <= 0 || occupied[0] == 0 || occupied[1] == 0 || (occupied[0] != 3 && occupied[1] != 3)) continue;
                int band = occupied[0] == 3 && occupied[1] == 3 ? rng.Next(2) : occupied[0] == 3 ? 0 : 1;
                var local = new IslandMove { Axes = axis, Band = band, Gap = gap };
                if (textures.All(t => !local.UseWholeMip(t.width, t.height) && TailMatches(t, local))) return local;
            }
            return possible == 0 ? null : new IslandMove { Axes = possible == 3 ? rng.Next(1, 4) : possible };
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
                if (!data.AsSpan().SequenceEqual(IslandMipLayout.Move(data, w, h, BytesPerPixel(source.format), block, move.Axes, -1))) return false;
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
                        move.Axes, move.UseWholeMip(w, h) ? -1 : move.Band);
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
