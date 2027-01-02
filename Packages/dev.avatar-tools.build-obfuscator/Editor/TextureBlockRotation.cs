// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace AvatarTools.Obfuscation.Editor
{
    internal enum TextureBlockFormat { Dxt1, Dxt5, Bc4, Bc5 }

    // The default layout is the ordinary half-turn. For compatible Repeat
    // samplers, retain selected axes and shift by half a period.
    // Bit 0 denotes U, bit 1 denotes V.
    internal readonly struct RepeatRotation
    {
        internal readonly int ShiftAxes, KeepAxes;

        internal RepeatRotation(int shiftAxes, int keepAxes = 0)
        {
            if (shiftAxes < 0 || shiftAxes > 3 || keepAxes < 0 || keepAxes > 3 || shiftAxes == 0 && keepAxes != 0)
                throw new ArgumentException("Invalid repeat rotation");
            ShiftAxes = shiftAxes;
            KeepAxes = keepAxes;
        }

        internal void ValidateSize(int width, int height)
        {
            if (ShiftAxes != 0 && (width < 1 || height < 1 ||
                (width & (width - 1)) != 0 || (height & (height - 1)) != 0))
                throw new ArgumentException("A repeat layout needs power-of-two dimensions");
        }

        // Start with a reversed linear index. XOR the high bit to translate
        // by half, and all axis bits to cancel that axis's reversal. Both
        // operations vanish when an axis collapses to one texel.
        internal int AddressMask(int width, int height)
            => AxisMask(width, 1, true) | (AxisMask(height, 2, true) * width);

        // Only a single-block axis needs the translation inside its selectors.
        // The selector stride is always four, even for partial tail mips.
        internal int SelectorMask(int width, int height)
            => AxisMask(Math.Min(4, width), 1, width <= 4) | (AxisMask(Math.Min(4, height), 2, height <= 4) * 4);

        private int AxisMask(int size, int axis, bool translate)
            => (translate && (ShiftAxes & axis) != 0 ? size / 2 : 0) ^ ((KeepAxes & axis) != 0 ? size - 1 : 0);
    }

    /// <summary>Rotates BC1/3/4/5 selectors without decoding or changing endpoints.</summary>
    internal static class TextureBlockRotation
    {
        // A 2048x2048 mip is large enough to amortize thread-pool scheduling.
        private const int ParallelBlockThreshold = 2048 * 2048 / 16;

        internal static bool SupportsSize(int width, int height)
            => width > 0 && height > 0 && (width <= 4 || width % 4 == 0) && (height <= 4 || height % 4 == 0);

        internal static byte[] RotateMip(byte[] source, int width, int height, TextureBlockFormat format, RepeatRotation layout = default)
        {
            if (!SupportsSize(width, height)) throw new ArgumentException("Partial blocks cannot exchange endpoint palettes");
            layout.ValidateSize(width, height);
            int stride;
            switch (format)
            {
                case TextureBlockFormat.Dxt1: case TextureBlockFormat.Bc4: stride = 8; break;
                case TextureBlockFormat.Dxt5: case TextureBlockFormat.Bc5: stride = 16; break;
                default: throw new ArgumentOutOfRangeException(nameof(format));
            }
            int columns = checked((width + 3) / 4), rows = checked((height + 3) / 4);
            int blockMask = layout.AddressMask(columns, rows);
            int selectorMask = layout.SelectorMask(width, height);
            int length = checked(checked(columns * rows) * stride);
            if (source == null || source.Length != length) throw new ArgumentException("Unexpected compressed mip layout");
            var output = new byte[length];
            int validWidth = Math.Min(4, width), validHeight = Math.Min(4, height);

            // A complete block reverses all four selector address bits before
            // applying the mask. Execute only the swaps remaining after XOR.
            int blocks = columns * rows;
            if (BitConverter.IsLittleEndian && width >= 4 && height >= 4)
            {
                int swaps = 15 ^ selectorMask;
                if (blocks >= ParallelBlockThreshold && Environment.ProcessorCount >= 4)
                    RotateParallel(source, output, format, blocks, blockMask, swaps);
                else
                    RotateBlocks(source, output, format, blocks, blockMask, swaps, 0, blocks);
                return output;
            }

            for (int block = 0; block < blocks; block++)
            {
                int destination = ((blocks - 1 - block) ^ blockMask) * stride;
                Buffer.BlockCopy(source, block * stride, output, destination, stride);
                switch (format)
                {
                    case TextureBlockFormat.Dxt1:
                        RotateSelectors(output, destination + 4, 4, 2, validWidth, validHeight, selectorMask); break;
                    case TextureBlockFormat.Dxt5:
                        RotateSelectors(output, destination + 2, 6, 3, validWidth, validHeight, selectorMask);
                        RotateSelectors(output, destination + 12, 4, 2, validWidth, validHeight, selectorMask); break;
                    case TextureBlockFormat.Bc4:
                        RotateSelectors(output, destination + 2, 6, 3, validWidth, validHeight, selectorMask); break;
                    case TextureBlockFormat.Bc5:
                        RotateSelectors(output, destination + 2, 6, 3, validWidth, validHeight, selectorMask);
                        RotateSelectors(output, destination + 10, 6, 3, validWidth, validHeight, selectorMask); break;
                }
            }
            return output;
        }

        // Split the input into disjoint ranges. Reversal followed by XOR is a
        // permutation, so every destination block has exactly one writer.
        private static void RotateParallel(byte[] source, byte[] output, TextureBlockFormat format, int blocks, int blockMask, int swaps)
        {
            int workers = Math.Min(4, Environment.ProcessorCount / 2);
            var options = new ParallelOptions { MaxDegreeOfParallelism = workers, TaskScheduler = TaskScheduler.Default };
            Parallel.For(0, workers, options, i =>
                RotateBlocks(source, output, format, blocks, blockMask, swaps, blocks * i / workers, blocks * (i + 1) / workers));
        }

        // An eight-byte word holds either one BC1 color block or one BC4 channel.
        // BC3 combines a channel with color, and BC5 stores two channels.
        private static void RotateBlocks(byte[] source, byte[] output, TextureBlockFormat format,
            int blocks, int blockMask, int swaps, int first, int end)
        {
            ReadOnlySpan<ulong> input = MemoryMarshal.Cast<byte, ulong>(source.AsSpan());
            var result = MemoryMarshal.Cast<byte, ulong>(output.AsSpan());
            int last = blocks - 1;
            switch (format)
            {
                case TextureBlockFormat.Dxt1:
                    for (int i = first; i < end; i++)
                        result[(last - i) ^ blockMask] = RotateColor(input[i], swaps);
                    break;
                case TextureBlockFormat.Dxt5:
                    for (int i = first; i < end; i++)
                    {
                        int target = ((last - i) ^ blockMask) * 2;
                        result[target] = RotateChannel(input[2 * i], swaps);
                        result[target + 1] = RotateColor(input[2 * i + 1], swaps);
                    }
                    break;
                case TextureBlockFormat.Bc4:
                    for (int i = first; i < end; i++)
                        result[(last - i) ^ blockMask] = RotateChannel(input[i], swaps);
                    break;
                case TextureBlockFormat.Bc5:
                    for (int i = first; i < end; i++)
                    {
                        int target = ((last - i) ^ blockMask) * 2;
                        result[target] = RotateChannel(input[2 * i], swaps);
                        result[target + 1] = RotateChannel(input[2 * i + 1], swaps);
                    }
                    break;
            }
        }

        // Reverse 16 selectors in four stages: swap neighboring selectors, pairs,
        // rows, then row pairs. The endpoint palette stays in the low bytes.
        private static ulong RotateColor(ulong block, int swaps)
        {
            uint v = (uint)(block >> 32);
            if ((swaps & 1) != 0) v = ((v & 0x33333333u) << 2) | ((v >> 2) & 0x33333333u);
            if ((swaps & 2) != 0) v = ((v & 0x0F0F0F0Fu) << 4) | ((v >> 4) & 0x0F0F0F0Fu);
            if ((swaps & 4) != 0) v = ((v & 0x00FF00FFu) << 8) | ((v >> 8) & 0x00FF00FFu);
            if ((swaps & 8) != 0) v = (v << 16) | (v >> 16);
            return (block & 0xFFFFFFFFUL) | ((ulong)v << 32);
        }

        private static ulong RotateChannel(ulong block, int swaps)
        {
            ulong v = block >> 16;
            if ((swaps & 1) != 0) v = ((v & 0x1C71C71C71C7UL) << 3) | ((v >> 3) & 0x1C71C71C71C7UL);
            if ((swaps & 2) != 0) v = ((v & 0x03F03F03F03FUL) << 6) | ((v >> 6) & 0x03F03F03F03FUL);
            if ((swaps & 4) != 0) v = ((v & 0x000FFF000FFFUL) << 12) | ((v >> 12) & 0x000FFF000FFFUL);
            if ((swaps & 8) != 0) v = (v << 24) | (v >> 24);
            return (block & 0xFFFFUL) | (v << 16);
        }

        private static void RotateSelectors(byte[] data, int offset, int count, int bits, int width, int height, int selectorMask)
        {
            ulong original = 0;
            for (int i = 0; i < count; i++) original |= (ulong)data[offset + i] << (8 * i);
            // Keep padding selectors untouched in the final 1/2/3-pixel mip blocks.
            ulong rotated = original, mask = (1UL << bits) - 1;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int destination = (y * 4 + x) * bits;
                    int source = (((height - 1 - y) * 4 + width - 1 - x) ^ selectorMask) * bits;
                    rotated = (rotated & ~(mask << destination)) | (((original >> source) & mask) << destination);
                }
            for (int i = 0; i < count; i++) data[offset + i] = (byte)(rotated >> (8 * i));
        }
    }
}
