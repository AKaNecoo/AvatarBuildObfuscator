// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;

namespace AvatarTools.Obfuscation.Editor
{
    // A single interval describes both UV selection and the exact block/texel
    // rows or columns to move. The default value moves the entire atlas.
    internal readonly struct IslandBand
    {
        internal static readonly IslandBand LowHalf = new IslandBand(0, 2);
        internal static readonly IslandBand HighHalf = new IslandBand(2, 4);
        internal static readonly IslandBand Middle = new IslandBand(1, 3);
        internal static readonly IslandBand LowEdge = new IslandBand(0, 1);
        internal static readonly IslandBand HighEdge = new IslandBand(3, 4);
        private readonly float min, max;
        internal readonly int Divisions;
        internal bool Local => Divisions != 0;

        private IslandBand(int firstQuarter, int endQuarter)
        {
            min = firstQuarter * .25f;
            max = endQuarter * .25f;
            Divisions = (firstQuarter % 2 == 0 && endQuarter % 2 == 0) ? 2 : 4;
        }

        internal bool Contains(float p) => !Local || p >= min && p < max;

        // UVs lie in [0,1]. Where the band reaches an edge, Repeat makes the
        // opposite edge the same seam. A crossing returns nonpositive clearance.
        internal float Clearance(float low, float high)
        {
            float edge = Math.Min(low, 1 - high);
            float a = min == 0 ? edge : Math.Max(min - high, low - min);
            float b = max == 1 ? edge : Math.Max(max - high, low - max);
            return Math.Min(a, b);
        }
    }

    // A half-period shift is its own inverse. For powers of two the translation is
    // integral at every level until an axis collapses to a single constant texel.
    internal static class IslandMipLayout
    {
        internal static byte[] Move(byte[] input, int width, int height, int pixelSize, TextureBlockFormat format,
            int axes, IslandBand band = default)
        {
            bool compressed = pixelSize == 0;
            if (compressed && (uint)format > (uint)TextureBlockFormat.Bc5 || !compressed && pixelSize != 3 && pixelSize != 4)
                throw new ArgumentException("Unknown atlas format");
            int stride = compressed ? (format == TextureBlockFormat.Dxt1 || format == TextureBlockFormat.Bc4 ? 8 : 16) : pixelSize;
            int columns = compressed ? (width + 3) / 4 : width;
            int rows = compressed ? (height + 3) / 4 : height;
            if (width < 1 || height < 1 || (width & (width - 1)) != 0 || (height & (height - 1)) != 0 ||
                (long)columns * rows * stride != input.Length || axes < 1 || axes > 3 ||
                band.Local && (axes == 3 || (axes == 1 ? rows : columns) % band.Divisions != 0))
                throw new ArgumentException("Invalid atlas mip or split");
            var output = new byte[input.Length];
            int dx = (axes & 1) != 0 ? columns / 2 : 0;
            int dy = (axes & 2) != 0 ? rows / 2 : 0;
            int parts = band.Local && axes == 2 ? band.Divisions : dx > 0 ? 2 : 1;
            int count = columns / parts * stride;
            for (int y = 0; y < rows; y++)
            for (int part = 0; part < parts; part++)
            {
                int x = part * (columns / parts);
                bool move = band.Contains(axes == 1 ? (float)y / rows : (float)part / parts);
                int to = (y * columns + x) * stride;
                int from = move ? ((y ^ dy) * columns + (x ^ dx)) * stride : to;
                Buffer.BlockCopy(input, from, output, to, count);
                if (!compressed || !move) continue;

                // A 4-, 2- or 1-texel axis fits inside one BC block. Move just
                // the active selectors, preserving palette endpoints and padding.
                int sx = columns == 1 && (axes & 1) != 0 ? width / 2 : 0;
                int sy = rows == 1 && (axes & 2) != 0 ? height / 2 : 0;
                if (sx == 0 && sy == 0) continue;
                for (int offset = to; offset < to + count; offset += stride)
                {
                    if (format != TextureBlockFormat.Dxt1) Shift(offset + 2, 3);
                    if (format == TextureBlockFormat.Dxt1) Shift(offset + 4, 2);
                    if (format == TextureBlockFormat.Dxt5) Shift(offset + 12, 2);
                    if (format == TextureBlockFormat.Bc5) Shift(offset + 10, 3);
                }
                void Shift(int offset, int bits)
                {
                    ulong selectors = 0;
                    for (int i = 0; i < bits * 2; i++) selectors |= (ulong)output[offset + i] << (i * 8);
                    ulong shifted = selectors, mask = (1UL << bits) - 1;
                    for (int v = 0; v < Math.Min(4, height); v++)
                    for (int u = 0; u < Math.Min(4, width); u++)
                    {
                        int dest = (4 * v + u) * bits;
                        int src = (4 * (v ^ sy) + (u ^ sx)) * bits;
                        shifted = (shifted & ~(mask << dest)) | (((selectors >> src) & mask) << dest);
                    }
                    for (int i = 0; i < bits * 2; i++) output[offset + i] = (byte)(shifted >> (8 * i));
                }
            }
            return output;
        }
    }
}
