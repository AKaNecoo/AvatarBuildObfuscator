// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        // The smaller texture samples mip zero until the larger one reaches LOD 1.
        // All coarser samples then land on the same grid, one level apart.
        private static bool LayerGrid(Texture2D basis, Texture2D layer, out Texture2D target)
        {
            target = basis;
            if (basis == null || layer == null) return false;
            if (basis.width == layer.width && basis.height == layer.height)
                return basis.mipmapCount == layer.mipmapCount;

            target = basis.width > layer.width ? basis : layer;
            var small = target == basis ? layer : basis;
            return target.width == small.width * 2 && target.height == small.height * 2 &&
                Mathf.IsPowerOfTwo(target.width) && Mathf.IsPowerOfTwo(target.height) &&
                (target.mipmapCount == 1 && small.mipmapCount == 1 ||
                 target.mipmapCount == small.mipmapCount + 1 && small.mipmapCount > 1) &&
                target.graphicsFormat == basis.graphicsFormat && target.format == basis.format &&
                target.anisoLevel <= 1 && target.mipMapBias == 0;
        }

        // A bilinear 2x grid samples at +/- 1/4 of a coarse texel. Interpolating
        // back at an original center introduces one eighth of its second difference.
        // Between grid breaks the error is linear. Bound each axis independently,
        // including the repeat seam, before quantization. Keep cutout and blend alpha exact.
        private static byte[] ExpandLayerTop(byte[] src, Texture2D small, float[] channels, bool linearize)
        {
            int w = small.width, h = small.height;
            bool point = small.filterMode == FilterMode.Point;
            bool repeatX = small.wrapModeU == TextureWrapMode.Repeat;
            bool repeatY = small.wrapModeV == TextureWrapMode.Repeat;
            var dst = new byte[checked(src.Length * 4)];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int center = (y * w + x) * 4;
                int left = x > 0 ? -4 : repeatX ? (w - 1) * 4 : 0;
                int right = x + 1 < w ? 4 : repeatX ? -(w - 1) * 4 : 0;
                int down = y > 0 ? -4 * w : repeatY ? (h - 1) * 4 * w : 0;
                int up = y + 1 < h ? 4 * w : repeatY ? -(h - 1) * 4 * w : 0;
                int start = (y * 4 * w + 2 * x) * 4;
                for (int c = 0; c < 4; c++)
                {
                    int i = center + c, j = start + c;
                    if (point)
                    {
                        dst[j] = dst[j + 4] = dst[j + 8 * w] = dst[j + 8 * w + 4] = src[i];
                        continue;
                    }
                    // A half-step rounded up in alpha can lift black by 13 sRGB
                    // codes in a Linear project. Keep all variable filtered alpha.
                    if (c == 3 && src[i] != src[3])
                        throw new InvalidOperationException("Mixed-resolution alpha varies");
                    float Read(int offset) => c == 3 ? src[i + offset] / 255f : channels[src[i + offset]];
                    float v = Read(0);
                    if (linearize && c != 3 &&
                        (Math.Abs(src[i + left] + src[i + right] - 2 * src[i]) > 2 ||
                         Math.Abs(src[i + down] + src[i + up] - 2 * src[i]) > 2))
                        throw new InvalidOperationException("Mixed-resolution encoded edge");
                    if (Math.Abs(Read(left) + Read(right) - 2 * v) > 2.001f / 255 ||
                        Math.Abs(Read(down) + Read(up) - 2 * v) > 2.001f / 255)
                        throw new InvalidOperationException("Mixed-resolution filter error");
                    byte Sample(int dx, int dy)
                    {
                        float value = (9 * v + 3 * (Read(dx) + Read(dy)) + Read(dx + dy)) / 16;
                        if (linearize && c != 3) value = Mathf.LinearToGammaSpace(value);
                        return (byte)Math.Min(255, (int)(value * 255f + .5f));
                    }
                    dst[j] = Sample(left, down);
                    dst[j + 4] = Sample(right, down);
                    dst[j + 8 * w] = Sample(left, up);
                    dst[j + 8 * w + 4] = Sample(right, up);
                }
            }
            return dst;
        }

        private bool BakeInputsSupported(Texture2D basis, Texture2D layer)
        {
            if (basis == layer || !ProfileTextureSupported(basis) || !ProfileTextureSupported(layer) ||
                basis.filterMode != layer.filterMode || basis.anisoLevel != layer.anisoLevel ||
                basis.mipMapBias != layer.mipMapBias || basis.wrapModeU != layer.wrapModeU || basis.wrapModeV != layer.wrapModeV ||
                basis.isDataSRGB != layer.isDataSRGB || basis.streamingMipmaps != layer.streamingMipmaps ||
                basis.streamingMipmapsPriority != layer.streamingMipmapsPriority ||
                basis.streamingMipmaps && (!CanStageStream(basis) || !CanStageStream(layer) ||
                    basis.loadedMipmapLevel != 0 || layer.loadedMipmapLevel != 0) ||
                Math.Max(RgbaWorkingBytes(basis), RgbaWorkingBytes(layer)) > 32L * 1024 * 1024) return false;
            bool Supported(Texture2D t) => t.format == TextureFormat.RGBA32 || t.format == TextureFormat.BC7 ||
                t.format == TextureFormat.DXT5 || t.format == TextureFormat.DXT1;
            return Supported(basis) && Supported(layer);
        }

        private static float[] ChannelTable(bool linearize)
        {
            var table = new float[256];
            for (int i = 0; i < table.Length; i++)
                table[i] = linearize ? Mathf.GammaToLinearSpace(i / 255f) : i / 255f;
            return table;
        }

        // Compositing before filtering introduces the covariance of alpha and
        // (layer - base). For bilinear samples it is bounded by the product of
        // their ranges over the four taps divided by four, including wrap seams.
        private sealed class TapRanges
        {
            private readonly float[] min = { 1, 1, 1, 255 };
            private readonly float[] max = { -1, -1, -1, 0 };

            // Trilinear and anisotropic taps can span multiple levels or texels.
            // Bound their covariance over the entire chain, including earlier mips.
            internal bool Include(byte[] basis, byte[] layer, float opacity, float[] channels)
            {
                for (int i = 0; i < layer.Length; i += 4)
                {
                    min[3] = Math.Min(min[3], layer[i + 3]);
                    max[3] = Math.Max(max[3], layer[i + 3]);
                    for (int j = 0; j < 3; j++)
                    {
                        float delta = channels[layer[i + j]] - channels[basis[i + j]];
                        min[j] = Math.Min(min[j], delta);
                        max[j] = Math.Max(max[j], delta);
                    }
                    // Ranges can only grow. Reject strong edges early without
                    // losing bounds needed by later mips of an accepted layer.
                    if ((i & 1023) == 1020 && !WithinTolerance(opacity)) return false;
                }
                return WithinTolerance(opacity);
            }

            private bool WithinTolerance(float opacity)
            {
                for (int j = 0; j < 3; j++)
                    if ((max[3] - min[3]) * opacity * (max[j] - min[j]) > 2f) return false;
                return true;
            }
        }

        private static bool FilterSafe(byte[] basis, byte[] layer, float opacity, float[] channels,
            int width, int height, Texture2D texture, TapRanges bounds)
        {
            if (texture.filterMode == FilterMode.Point) return true;
            if (texture.filterMode != FilterMode.Bilinear || texture.anisoLevel > 0)
                return bounds.Include(basis, layer, opacity, channels);
            int firstAlpha = layer[3];
            bool uniform = true;
            for (int i = 3; i < layer.Length; i += 4)
                if (layer[i] != firstAlpha) { uniform = false; break; }
            if (uniform) return true;
            bool wrapX = texture.wrapModeU == TextureWrapMode.Repeat;
            bool wrapY = texture.wrapModeV == TextureWrapMode.Repeat;
            for (int y = 0; y < height; y++)
            {
                int nextY = y + 1 < height ? y + 1 : wrapY ? 0 : y;
                for (int x = 0; x < width; x++)
                {
                    int nextX = x + 1 < width ? x + 1 : wrapX ? 0 : x;
                    int a = (y * width + x) * 4, b = (y * width + nextX) * 4;
                    int c = (nextY * width + x) * 4, d = (nextY * width + nextX) * 4;
                    float alphaRange = Range(layer[a + 3], layer[b + 3], layer[c + 3], layer[d + 3]);
                    if (alphaRange == 0) continue;
                    for (int j = 0; j < 3; j++)
                    {
                        float span = Range(channels[layer[a+j]] - channels[basis[a+j]],
                            channels[layer[b+j]] - channels[basis[b+j]], channels[layer[c+j]] - channels[basis[c+j]],
                            channels[layer[d+j]] - channels[basis[d+j]]);
                        if (alphaRange * opacity * span > 2f) return false;
                    }
                }
            }
            return true;
        }

        private static float Range(float a, float b, float c, float d) =>
            Math.Max(Math.Max(a, b), Math.Max(c, d)) - Math.Min(Math.Min(a, b), Math.Min(c, d));

        // Each table belongs to one composite, so the opacity and color space
        // are fixed. The two channel bytes index the table. Alpha + 1 tags
        // the value, reserving zero for an uncomputed entry (including alpha 0).
        private static void BlendLayerPixels(byte[] rgba, byte[] pixels, float opacity, float[] channels,
            bool linearize, int[] table)
        {
            for (int i = 0; i < rgba.Length; i += 4)
            {
                int alpha = pixels[i + 3];
                float weight = alpha * (opacity / 255f);
                for (int c = i; c < i + 3; c++)
                {
                    int pair = 0;
                    if (table != null)
                    {
                        pair = (rgba[c] << 8) | pixels[c];
                        int cached = table[pair];
                        if ((cached >> 8) == alpha + 1)
                        {
                            rgba[c] = (byte)(cached & 255);
                            continue;
                        }
                    }
                    float value = channels[rgba[c]] * (1f - weight) + channels[pixels[c]] * weight;
                    if (linearize) value = Mathf.LinearToGammaSpace(value);
                    rgba[c] = (byte)Math.Min(255, Math.Max(0, (int)(value * 255f + .5f)));
                    if (table != null) table[pair] = ((alpha + 1) << 8) | rgba[c];
                }
            }
        }

        private Texture2D CompositeLayer(Texture2D basis, Texture2D layer, float opacity)
        {
            bool linearize = QualitySettings.activeColorSpace == ColorSpace.Linear &&
                GraphicsFormatUtility.IsSRGBFormat(basis.graphicsFormat);
            var channels = ChannelTable(linearize);
            var bounds = new TapRanges();
            if (!LayerGrid(basis, layer, out var target)) throw new InvalidOperationException("Layer grid changed");
            var expected = new byte[target.mipmapCount][];
            int[] table = null;
            byte[] coarseTop = null;
            Material reader = null;
            Texture2D output = null;
            try
            {
                reader = CreateMipReader();
                output = new Texture2D(target.width, target.height, TextureFormat.RGBA32, target.mipmapCount, !basis.isDataSRGB);
                for (int mip = 0; mip < expected.Length; mip++)
                {
                    if (basis.streamingMipmaps && (basis.loadedMipmapLevel != 0 || layer.loadedMipmapLevel != 0))
                        throw new InvalidOperationException("Streaming residency changed");
                    byte[] Read(Texture2D input)
                    {
                        if (input.width == target.width) return ReadRgbaMip(input, mip, reader);
                        if (mip == 1) return coarseTop;
                        if (mip > 1) return ReadRgbaMip(input, mip - 1, reader);
                        coarseTop = ReadRgbaMip(input, 0, reader);
                        return ExpandLayerTop(coarseTop, input, channels, linearize);
                    }
                    byte[] rgba = Read(basis);
                    byte[] pixels = Read(layer);
                    if (!FilterSafe(rgba, pixels, opacity, channels, Math.Max(1, target.width >> mip),
                        Math.Max(1, target.height >> mip), basis, bounds))
                        throw new InvalidOperationException("Filtered layer edges exceed the tolerance");
                    if (mip == 0 && linearize && rgba.Length >= 4 * 65536) table = new int[65536];
                    BlendLayerPixels(rgba, pixels, opacity, channels, linearize, table);
                    output.SetPixelData(rgba, mip);
                    expected[mip] = rgba;
                }
                output.Apply(false, false);
                if (basis.format != TextureFormat.RGBA32)
                {
                    EditorUtility.CompressTexture(output, basis.format, TextureCompressionQuality.Best);
                    output.Apply(false, false);
                }
                for (int mip = 0; mip < expected.Length; mip++)
                {
                    byte[] actual = ReadRgbaMip(output, mip, reader);
                    if (actual.Length != expected[mip].Length) throw new InvalidOperationException("Mip size changed");
                    for (int i = 0; i < actual.Length; i++)
                        if (Math.Abs(actual[i] - expected[mip][i]) > ((i & 3) == 3 ? 0 : 1))
                            throw new InvalidOperationException("Layer storage error");
                }
                output.Apply(false, !basis.isReadable);
                ConfigureRotatedTexture(target, output);
                if (!settings.RenameAssets) output.name = basis.name;
                return output;
            }
            catch
            {
                if (output != null) Object.DestroyImmediate(output);
                throw;
            }
            finally { if (reader != null) Object.DestroyImmediate(reader); }
        }
    }
}
