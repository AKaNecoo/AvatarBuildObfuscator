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

        private static bool LayerStackGrid(Texture2D basis, Texture2D first, Texture2D last, out Texture2D target)
        {
            if (!LayerGrid(basis, first, out target)) return false;
            if (last == null) return true;
            if (!LayerGrid(basis, last, out var other)) return false;
            if (other.width > target.width) target = other;
            // Inputs half and twice the base size are each valid alone, but
            // together would require a 4:1 conversion that we cannot verify.
            return LayerGrid(target, first, out _) && LayerGrid(target, last, out _);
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

        private static float BlendChannel(float basis, float layer, float weight) =>
            basis * (1f - weight) + layer * weight;

        private static float LastDelta(byte[] basis, byte[] layer, byte[] last, float opacity, float[] channels,
            int pixel, int channel)
        {
            int c = pixel + channel;
            float blend = BlendChannel(channels[basis[c]], channels[layer[c]], layer[pixel + 3] * (opacity / 255f));
            return channels[last[c]] - blend;
        }

        // Compositing before filtering introduces the covariance of alpha and
        // (layer - base). For bilinear samples it is bounded by the product of
        // their ranges over the four taps divided by four, including wrap seams.
        // The final blend attenuates the first error by at most one. Add the
        // two bounds against ONE tolerance, using the unrounded first result
        // for the second delta. Point samples have no covariance.
        private sealed class TapRanges
        {
            private readonly float[] min = { 1, 1, 1, 255, 1, 1, 1, 255 };
            private readonly float[] max = { -1, -1, -1, 0, -1, -1, -1, 0 };

            private void Extend(int index, float value)
            {
                min[index] = Math.Min(min[index], value);
                max[index] = Math.Max(max[index], value);
            }

            // Trilinear and anisotropic taps can span multiple levels or texels.
            // Bound their covariance over the entire chain, including earlier mips.
            internal bool Include(byte[] basis, byte[] layer, float opacity, byte[] last, float lastOpacity, float[] channels)
            {
                for (int i = 0; i < layer.Length; i += 4)
                {
                    Extend(3, layer[i + 3]);
                    if (last != null) Extend(7, last[i + 3]);
                    for (int j = 0; j < 3; j++)
                    {
                        Extend(j, channels[layer[i + j]] - channels[basis[i + j]]);
                        if (last != null) Extend(j + 4, LastDelta(basis, layer, last, opacity, channels, i, j));
                    }
                    // Ranges can only grow. Reject strong edges early without
                    // losing bounds needed by later mips of an accepted layer.
                    if ((i & 1023) == 1020 && !WithinTolerance(opacity, lastOpacity)) return false;
                }
                return WithinTolerance(opacity, lastOpacity);
            }

            private bool WithinTolerance(float opacity, float lastOpacity)
            {
                for (int j = 0; j < 3; j++)
                    if ((max[3] - min[3]) * opacity * (max[j] - min[j]) +
                        (max[7] - min[7]) * lastOpacity * (max[j + 4] - min[j + 4]) > 2f) return false;
                return true;
            }
        }

        private static bool FilterSafe(byte[] basis, byte[] layer, float opacity, byte[] last, float lastOpacity, float[] channels,
            int width, int height, Texture2D texture, TapRanges bounds)
        {
            if (texture.filterMode == FilterMode.Point) return true;
            if (texture.filterMode != FilterMode.Bilinear || texture.anisoLevel > 0)
                return bounds.Include(basis, layer, opacity, last, lastOpacity, channels);
            int firstAlpha = layer[3];
            bool uniform = true;
            for (int i = 3; i < layer.Length; i += 4)
                if (layer[i] != firstAlpha || last != null && last[i] != last[3]) { uniform = false; break; }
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
                    float lastRange = last == null ? 0 : Range(last[a + 3], last[b + 3], last[c + 3], last[d + 3]);
                    if (alphaRange == 0 && lastRange == 0) continue;
                    for (int j = 0; j < 3; j++)
                    {
                        float span = Range(channels[layer[a+j]] - channels[basis[a+j]],
                            channels[layer[b+j]] - channels[basis[b+j]], channels[layer[c+j]] - channels[basis[c+j]],
                            channels[layer[d+j]] - channels[basis[d+j]]);
                        float error = alphaRange * opacity * span;
                        if (lastRange > 0)
                        {
                            float Delta(int p) => LastDelta(basis, layer, last, opacity, channels, p, j);
                            error += lastRange * lastOpacity * Range(Delta(a), Delta(b), Delta(c), Delta(d));
                        }
                        if (error > 2f) return false;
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
                    float value = BlendChannel(channels[rgba[c]], channels[pixels[c]], weight);
                    if (linearize) value = Mathf.LinearToGammaSpace(value);
                    rgba[c] = (byte)Math.Min(255, Math.Max(0, (int)(value * 255f + .5f)));
                    if (table != null) table[pair] = ((alpha + 1) << 8) | rgba[c];
                }
            }
        }

        // Composite both ordinary layers in shader order. No quantized or
        // recompressed intermediate is allowed to feed the third layer.
        private static void BlendLayerPair(byte[] rgba, byte[] first, float opacity, byte[] last, float lastOpacity,
            float[] channels, bool linearize)
        {
            for (int i = 0; i < rgba.Length; i += 4)
            {
                float lower = first[i + 3] * (opacity / 255f);
                float upper = last[i + 3] * (lastOpacity / 255f);
                for (int c = i; c < i + 3; c++)
                {
                    float value = BlendChannel(channels[rgba[c]], channels[first[c]], lower);
                    value = BlendChannel(value, channels[last[c]], upper);
                    if (linearize) value = Mathf.LinearToGammaSpace(value);
                    rgba[c] = (byte)Math.Min(255, Math.Max(0, (int)(value * 255f + .5f)));
                }
            }
        }

        private Texture2D CompositeLayers(Texture2D basis, Texture2D layer, float opacity, Texture2D last, float lastOpacity)
        {
            bool linearize = QualitySettings.activeColorSpace == ColorSpace.Linear &&
                GraphicsFormatUtility.IsSRGBFormat(basis.graphicsFormat);
            var channels = ChannelTable(linearize);
            var bounds = new TapRanges();
            if (!LayerStackGrid(basis, layer, last, out var target)) throw new InvalidOperationException("Layer grid changed");
            var expected = new byte[target.mipmapCount][];
            int[] table = null;
            var coarseTop = new byte[3][];
            Material reader = null;
            Texture2D output = null;
            try
            {
                reader = CreateMipReader();
                output = new Texture2D(target.width, target.height, TextureFormat.RGBA32, target.mipmapCount, !basis.isDataSRGB);
                for (int mip = 0; mip < expected.Length; mip++)
                {
                    if (basis.streamingMipmaps && (basis.loadedMipmapLevel != 0 || layer.loadedMipmapLevel != 0 ||
                        last != null && last.loadedMipmapLevel != 0))
                        throw new InvalidOperationException("Streaming residency changed");
                    byte[] Read(Texture2D input, int index)
                    {
                        if (input.width == target.width) return ReadRgbaMip(input, mip, reader);
                        if (mip == 1) return coarseTop[index];
                        if (mip > 1) return ReadRgbaMip(input, mip - 1, reader);
                        coarseTop[index] = ReadRgbaMip(input, 0, reader);
                        return ExpandLayerTop(coarseTop[index], input, channels, linearize);
                    }
                    byte[] rgba = Read(basis, 0);
                    byte[] pixels = Read(layer, 1);
                    byte[] upper = last == null ? null : Read(last, 2);
                    if (!FilterSafe(rgba, pixels, opacity, upper, lastOpacity, channels, Math.Max(1, target.width >> mip),
                        Math.Max(1, target.height >> mip), basis, bounds))
                        throw new InvalidOperationException("Filtered layer edges exceed the tolerance");
                    if (upper == null)
                    {
                        if (mip == 0 && linearize && rgba.Length >= 4 * 65536) table = new int[65536];
                        BlendLayerPixels(rgba, pixels, opacity, channels, linearize, table);
                    }
                    else BlendLayerPair(rgba, pixels, opacity, upper, lastOpacity, channels, linearize);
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
