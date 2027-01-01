// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Linq;
using AvatarTools.Obfuscation.Editor;

internal static class TextureBlockChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var dimensions = new[] { new[] { 1, 1 }, new[] { 2, 1 }, new[] { 1, 2 }, new[] { 2, 2 },
            new[] { 3, 3 }, new[] { 4, 4 }, new[] { 8, 4 }, new[] { 4, 8 }, new[] { 16, 8 }, new[] { 12, 8 } };
        foreach (TextureBlockFormat format in Enum.GetValues(typeof(TextureBlockFormat)))
            foreach (var size in dimensions)
            {
                int width = size[0], height = size[1];
                int stride = format == TextureBlockFormat.Dxt1 || format == TextureBlockFormat.Bc4 ? 8 : 16;
                var random = new Random(121 + (int)format * 31 + width * 3 + height);
                var source = new byte[(width + 3) / 4 * ((height + 3) / 4) * stride];
                random.NextBytes(source);
                var original = (byte[])source.Clone();
                var rotated = TextureBlockRotation.RotateMip(source, width, height, format);
                string label = format + " " + width + "x" + height;
                check(source.SequenceEqual(original), "Input bytes unchanged: " + label);
                check(rotated.Length == source.Length, "Compressed size unchanged: " + label);
                check(TextureBlockRotation.RotateMip(rotated, width, height, format).SequenceEqual(source), "Two rotations restore every byte: " + label);
                // This decoder independently identifies the endpoint palette and the
                // decoded selector at each visible texel, including partial tail mips.
                bool pixels = true;
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                        pixels &= Texel(source, width, x, y, format) == Texel(rotated, width, width - 1 - x, height - 1 - y, format);
                check(pixels, "Decoded endpoint/selector identity: " + label);
            }
        // Decode each texel independently of the packed address calculation.
        foreach (TextureBlockFormat format in Enum.GetValues(typeof(TextureBlockFormat)))
        foreach (int w in new[] { 1, 2, 4, 8, 16, 32 })
        foreach (int h in new[] { 1, 2, 4, 8, 16, 32 })
        foreach (int axes in new[] { 1, 2, 3 })
        {
            int stride = format == TextureBlockFormat.Dxt1 || format == TextureBlockFormat.Bc4 ? 8 : 16;
            var source = new byte[(w + 3) / 4 * ((h + 3) / 4) * stride];
            new Random(911 + w * 47 + h * 13 + axes).NextBytes(source);
            var input = (byte[])source.Clone();
            var result = TextureBlockRotation.RotateMip(source, w, h, format, axes);
            string label = format + " " + w + "x" + h + " axes=" + axes;
            check(input.SequenceEqual(source), "Shift preserves input: " + label);
            bool same = true;
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int u = (w - 1 - x + ((axes & 1) != 0 ? w / 2 : 0)) % w;
                int v = (h - 1 - y + ((axes & 2) != 0 ? h / 2 : 0)) % h;
                same &= Texel(input, w, x, y, format) == Texel(result, w, u, v, format);
            }
            check(same, "Shifted color and alpha: " + label);
            check(TextureBlockRotation.RotateMip(result, w, h, format, axes).SequenceEqual(input), "Shift preserves padding: " + label);
        }
        foreach (int axes in new[] { -1, 1, 4 })
        {
            bool rejected = false;
            try { TextureBlockRotation.RotateMip(new byte[axes == 1 ? 24 : 16], axes == 1 ? 12 : 8, 4, TextureBlockFormat.Dxt1, axes); }
            catch (ArgumentException) { rejected = true; }
            check(rejected, "Reject invalid shift axes or dimensions");
        }
        foreach (var size in new[] { new[] { 0, 4 }, new[] { -1, 4 }, new[] { 6, 4 }, new[] { 8, 5 } })
        {
            bool rejected = false;
            try { TextureBlockRotation.RotateMip(new byte[128], size[0], size[1], TextureBlockFormat.Dxt1); }
            catch (ArgumentException) { rejected = true; }
            check(rejected, "Reject block crossing with incompatible palettes");
        }
        bool badLength = false;
        try { TextureBlockRotation.RotateMip(new byte[7], 4, 4, TextureBlockFormat.Dxt1); }
        catch (ArgumentException) { badLength = true; }
        check(badLength, "Reject truncated compressed block");
        bool badFormat = false;
        try { TextureBlockRotation.RotateMip(new byte[8], 4, 4, (TextureBlockFormat)255); }
        catch (ArgumentOutOfRangeException) { badFormat = true; }
        check(badFormat, "Reject unknown compressed block format");
    }

    internal static void Islands(Action<bool, string> check)
    {
        var rng = new Random(907);
        foreach (TextureBlockFormat format in Enum.GetValues(typeof(TextureBlockFormat)))
        foreach (int width in new[] { 1, 2, 4, 8, 16 })
        foreach (int height in new[] { 1, 2, 4, 8, 16 })
        foreach (int axes in new[] { 1, 2, 3 })
        foreach (var (band, first, end) in new[] { (default(IslandBand), 0, 4), (IslandBand.LowHalf, 0, 2),
            (IslandBand.HighHalf, 2, 4), (IslandBand.Middle, 1, 3), (IslandBand.LowEdge, 0, 1), (IslandBand.HighEdge, 3, 4) })
        {
            int extent = axes == 1 ? height : width;
            if (end - first < 4 && (axes == 3 || extent < (first % 2 == 0 && end % 2 == 0 ? 8 : 16))) continue;
            int stride = format == TextureBlockFormat.Dxt1 || format == TextureBlockFormat.Bc4 ? 8 : 16;
            var input = new byte[(width + 3) / 4 * ((height + 3) / 4) * stride];
            rng.NextBytes(input);
            var original = (byte[])input.Clone();
            var moved = IslandMipLayout.Move(input, width, height, 0, format, axes, band);
            bool same = true;
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int q = (axes == 1 ? y : x) * 4 / extent;
                bool shift = q >= first && q < end;
                int u = shift && axes != 2 ? (x + width / 2) % width : x;
                int v = shift && axes != 1 ? (y + height / 2) % height : y;
                same &= Texel(original, width, x, y, format) == Texel(moved, width, u, v, format);
            }
            string label = format + " " + width + "x" + height + " axes " + axes + " quarters [" + first + "," + end + ")";
            check(same && original.SequenceEqual(input), "Original texels: " + label);
            check(original.SequenceEqual(IslandMipLayout.Move(moved, width, height, 0, format, axes, band)),
                "All bytes including palette and padding: " + label);
        }
        foreach (var band in new[] { IslandBand.Middle, IslandBand.LowEdge, IslandBand.HighEdge })
        foreach (int axes in new[] { 1, 2, 3 })
        {
            bool rejected = false;
            int w = axes == 2 ? 8 : 16, h = axes == 1 ? 8 : 16;
            try { IslandMipLayout.Move(new byte[w * h], w, h, 0, TextureBlockFormat.Dxt5, axes, band); }
            catch (ArgumentException) { rejected = true; }
            check(rejected, "Reject local moves through a BC block or along both axes");
        }
    }

    private static string Texel(byte[] data, int width, int x, int y, TextureBlockFormat format)
    {
        int stride = format == TextureBlockFormat.Dxt1 || format == TextureBlockFormat.Bc4 ? 8 : 16;
        int start = ((y / 4) * ((width + 3) / 4) + x / 4) * stride;
        int pixel = y % 4 * 4 + x % 4;
        switch (format)
        {
            case TextureBlockFormat.Dxt1: return Color(data, start, pixel);
            case TextureBlockFormat.Dxt5: return Alpha(data, start, pixel) + "/" + Color(data, start + 8, pixel);
            case TextureBlockFormat.Bc4: return Alpha(data, start, pixel);
            case TextureBlockFormat.Bc5: return Alpha(data, start, pixel) + "/" + Alpha(data, start + 8, pixel);
            default: throw new Exception("Unexpected test format");
        }
    }

    private static string Color(byte[] data, int start, int pixel)
        => BitConverter.ToString(data, start, 4) + ":" + ((data[start + 4 + pixel / 4] >> (pixel % 4 * 2)) & 3);

    private static string Alpha(byte[] data, int start, int pixel)
    {
        int bit = pixel * 3, value = 0;
        for (int i = 0; i < 3; i++)
            value |= ((data[start + 2 + (bit + i) / 8] >> ((bit + i) % 8)) & 1) << i;
        return data[start] + "," + data[start + 1] + ":" + value;
    }
}
