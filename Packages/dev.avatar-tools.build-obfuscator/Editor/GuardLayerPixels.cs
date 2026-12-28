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
        private bool BakeInputsSupported(Texture2D basis, Texture2D layer)
        {
            if (basis == layer || !ProfileTextureSupported(basis) || !ProfileTextureSupported(layer) ||
                basis.width != layer.width || basis.height != layer.height || basis.mipmapCount != layer.mipmapCount ||
                basis.filterMode != layer.filterMode || basis.anisoLevel != layer.anisoLevel ||
                basis.mipMapBias != layer.mipMapBias || basis.wrapModeU != layer.wrapModeU || basis.wrapModeV != layer.wrapModeV ||
                basis.isDataSRGB != layer.isDataSRGB || basis.streamingMipmaps != layer.streamingMipmaps ||
                basis.streamingMipmapsPriority != layer.streamingMipmapsPriority ||
                basis.streamingMipmaps && (!CanStageStream(basis) || !CanStageStream(layer) ||
                    basis.loadedMipmapLevel != 0 || layer.loadedMipmapLevel != 0) ||
                RgbaWorkingBytes(basis) > 32L * 1024 * 1024) return false;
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
                }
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

        private Texture2D CompositeLayer(Texture2D basis, Texture2D layer, float opacity)
        {
            bool linearize = QualitySettings.activeColorSpace == ColorSpace.Linear &&
                GraphicsFormatUtility.IsSRGBFormat(basis.graphicsFormat);
            var channels = ChannelTable(linearize);
            var bounds = new TapRanges();
            var expected = new byte[basis.mipmapCount][];
            Material reader = null;
            Texture2D output = null;
            try
            {
                reader = CreateMipReader();
                output = new Texture2D(basis.width, basis.height, TextureFormat.RGBA32, basis.mipmapCount, !basis.isDataSRGB);
                for (int mip = 0; mip < expected.Length; mip++)
                {
                    if (basis.streamingMipmaps && (basis.loadedMipmapLevel != 0 || layer.loadedMipmapLevel != 0))
                        throw new InvalidOperationException("Streaming residency changed");
                    byte[] rgba = ReadRgbaMip(basis, mip, reader);
                    byte[] pixels = ReadRgbaMip(layer, mip, reader);
                    if (!FilterSafe(rgba, pixels, opacity, channels, Math.Max(1, basis.width >> mip),
                        Math.Max(1, basis.height >> mip), basis, bounds))
                        throw new InvalidOperationException("Filtered layer edges exceed the tolerance");
                    for (int i = 0; i < rgba.Length; i += 4)
                    {
                        float weight = pixels[i + 3] * (opacity / 255f);
                        for (int c = i; c < i + 3; c++)
                        {
                            float value = channels[rgba[c]] * (1f - weight) + channels[pixels[c]] * weight;
                            if (linearize) value = Mathf.LinearToGammaSpace(value);
                            rgba[c] = (byte)Math.Min(255, Math.Max(0, (int)(value * 255f + .5f)));
                        }
                    }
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
                ConfigureRotatedTexture(basis, output);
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
