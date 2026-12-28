// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;

namespace AvatarTools.Obfuscation.Editor
{
    // A half-period shift is its own inverse. For powers of two the translation is
    // integral at every level until an axis collapses to a single constant texel.
    internal static class IslandMipLayout
    {
        internal static byte[] Move(byte[] input, int width, int height, int pixelSize, TextureBlockFormat format,
            int axes, int band)
        {
            bool compressed = pixelSize == 0;
            if (compressed && (uint)format > (uint)TextureBlockFormat.Bc5 || !compressed && pixelSize != 3 && pixelSize != 4)
                throw new ArgumentException("Unknown atlas format");
            int stride = compressed ? (format == TextureBlockFormat.Dxt1 || format == TextureBlockFormat.Bc4 ? 8 : 16) : pixelSize;
            int columns = compressed ? (width + 3) / 4 : width;
            int rows = compressed ? (height + 3) / 4 : height;
            if (width < 1 || height < 1 || (width & (width - 1)) != 0 || (height & (height - 1)) != 0 ||
                (long)columns * rows * stride != input.Length || axes < 1 || axes > 3 || band < -1 ||
                band >= 0 && (axes == 3 || band > 1 || (axes == 1 ? rows : columns) < 2))
                throw new ArgumentException("Invalid atlas mip or split");
            var output = new byte[input.Length];
            int dx = (axes & 1) != 0 ? columns / 2 : 0;
            int dy = (axes & 2) != 0 ? rows / 2 : 0;
            // A band moves either the top/bottom pair or the left/right pair.
            int parts = dx > 0 || band >= 0 && axes == 2 ? 2 : 1;
            int count = columns / parts * stride;
            for (int y = 0; y < rows; y++)
            for (int part = 0; part < parts; part++)
            {
                int x = part * (columns / parts);
                bool move = band < 0 || (axes == 1 ? y * 2 / rows : part) == band;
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
