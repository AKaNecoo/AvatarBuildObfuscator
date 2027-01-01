// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        private static bool TryBlockFormat(TextureFormat format, out TextureBlockFormat block)
        {
            switch (format)
            {
                case TextureFormat.DXT1: block = TextureBlockFormat.Dxt1; return true;
                case TextureFormat.DXT5: block = TextureBlockFormat.Dxt5; return true;
                case TextureFormat.BC4: block = TextureBlockFormat.Bc4; return true;
                case TextureFormat.BC5: block = TextureBlockFormat.Bc5; return true;
                default: block = default; return false;
            }
        }

        private static long RgbaWorkingBytes(Texture2D source)
        {
            long bytes = 0;
            for (int mip = 0; mip < source.mipmapCount; mip++)
                bytes += (long)Math.Max(1, source.width >> mip) * Math.Max(1, source.height >> mip) * 4;
            return bytes;
        }

        private Texture2D RotateCompressedTexture(Texture2D source, TextureBlockFormat format, int shiftAxes)
        {
            bool streaming = source.streamingMipmaps;
            if (streaming && (!owned.Contains(source) || source.loadedMipmapLevel != 0))
                throw new InvalidOperationException("Streaming texture is not an owned, fully resident build copy");
            int previousRequest = source.requestedMipmapLevel;
            Texture2D readable = null, copy = null;
            try
            {
                if (streaming) source.requestedMipmapLevel = 0;
                var input = source;
                bool linear = !GraphicsFormatUtility.IsSRGBFormat(source.graphicsFormat);
                if (!source.isReadable)
                {
                    readable = new Texture2D(source.width, source.height, source.format, source.mipmapCount, linear);
                    Graphics.CopyTexture(source, readable);
                    input = readable;
                }
                copy = new Texture2D(source.width, source.height, source.format, source.mipmapCount, linear);
                for (int mip = 0; mip < source.mipmapCount; mip++)
                {
                    if (streaming && source.loadedMipmapLevel != 0) throw new InvalidOperationException("Streaming mip residency changed");
                    var data = input.GetPixelData<byte>(mip).ToArray();
                    copy.SetPixelData(TextureBlockRotation.RotateMip(data, Math.Max(1, source.width >> mip), Math.Max(1, source.height >> mip), format, shiftAxes), mip);
                }
                copy.Apply(false, !source.isReadable);
                // A GPU copy from an unreadable texture need not populate CPU bytes.
                // Commit the block permutation only if the GPU sees the exact rotated image.
                if (!source.isReadable) VerifyRotatedMips(source, copy, shiftAxes);
                ConfigureRotatedTexture(source, copy);
                return copy;
            }
            catch { if (copy != null) Object.DestroyImmediate(copy); throw; }
            finally
            {
                if (readable != null) Object.DestroyImmediate(readable);
                if (streaming)
                {
                    if (previousRequest < 0) source.ClearRequestedMipmapLevel();
                    else source.requestedMipmapLevel = previousRequest;
                }
            }
        }

        private static void VerifyRotatedMips(Texture2D source, Texture2D copy, int shiftAxes)
        {
            var reader = CreateMipReader();
            try
            {
                var scratch = VerificationBuffer(source);
                for (int mip = 0; mip < source.mipmapCount; mip++)
                {
                    var output = ReadRgbaMip(copy, mip, reader);
                    if (source.streamingMipmaps && source.loadedMipmapLevel != 0)
                        throw new InvalidOperationException("Streaming mip residency changed");
                    int mask = TextureBlockRotation.ShiftMask(Math.Max(1, source.width >> mip),
                        Math.Max(1, source.height >> mip), shiftAxes);
                    if (!WithRgbaMip(source, mip, reader, input => MatchesRotation(input, output, mask, scratch)))
                        throw new InvalidOperationException("Compressed texture GPU samples differ after rotation");
                }
            }
            finally { Object.DestroyImmediate(reader); }
        }

        // Keep a single bounded window for the second side of a GPU comparison.
        // The readback itself is still a full, explicit-LOD RGBA32 mip.
        private static byte[] VerificationBuffer(Texture2D source) =>
            new byte[(int)Math.Min(64 * 1024, 4L * source.width * source.height)];

        private static bool MatchesRotation(NativeArray<byte> input, byte[] output, int mask, byte[] scratch)
        {
            if (input.Length != output.Length) throw new InvalidOperationException("Compressed mip size changed");
            var rotated = MemoryMarshal.Cast<byte, uint>(output.AsSpan());
            for (int offset = 0; offset < input.Length; offset += scratch.Length)
            {
                int count = Math.Min(scratch.Length, input.Length - offset);
                NativeArray<byte>.Copy(input, offset, scratch, 0, count);
                var pixels = MemoryMarshal.Cast<byte, uint>(scratch.AsSpan(0, count));
                int last = rotated.Length - 1 - offset / 4;
                for (int i = 0; i < pixels.Length; i++)
                    if (pixels[i] != rotated[(last - i) ^ mask]) return false;
            }
            return true;
        }

        private sealed class Bc7QualityException : InvalidOperationException
        {
            internal Bc7QualityException() : base("BC7 recompression exceeds the per-channel 1/255 quality limit") { }
        }

        private static void RecompressBc7(Texture2D source, Texture2D copy, List<byte[]> expected, Material reader)
        {
            EditorUtility.CompressTexture(copy, source.format, TextureCompressionQuality.Best);
            // Verification samples the GPU copy. Finalize readability on this upload.
            copy.Apply(false, !source.isReadable);
            if (copy.format != source.format || copy.mipmapCount != source.mipmapCount || expected.Count != copy.mipmapCount)
                throw new InvalidOperationException("Compression changed the format or mip chain");
            var scratch = VerificationBuffer(source);
            for (int mip = 0; mip < expected.Count; mip++)
            {
                var reference = expected[mip];
                if (!WithRgbaMip(copy, mip, reader, data => MatchesBc7(data, reference, scratch)))
                    throw new Bc7QualityException();
            }
        }

        private static bool MatchesBc7(NativeArray<byte> actual, byte[] expected, byte[] scratch)
        {
            if (actual.Length != expected.Length) throw new InvalidOperationException("Compressed mip size changed");
            for (int offset = 0; offset < actual.Length; offset += scratch.Length)
            {
                int count = Math.Min(scratch.Length, actual.Length - offset);
                NativeArray<byte>.Copy(actual, offset, scratch, 0, count);
                if (scratch.AsSpan(0, count).SequenceEqual(expected.AsSpan(offset, count))) continue;
                for (int i = 0; i < count; i++)
                    if (Math.Abs(scratch[i] - expected[offset + i]) > 1) return false;
            }
            return true;
        }

        private static byte[] ReadRgbaMip(Texture2D source, int mip, Material reader) =>
            WithRgbaMip(source, mip, reader, data => data.ToArray());

        private static T WithRgbaMip<T>(Texture2D source, int mip, Material reader, Func<NativeArray<byte>, T> consume)
        {
            int width = Math.Max(1, source.width >> mip), height = Math.Max(1, source.height >> mip);
            bool srgb = GraphicsFormatUtility.IsSRGBFormat(source.graphicsFormat);
            var previous = RenderTexture.active; bool previousSrgb = GL.sRGBWrite;
            RenderTexture rt = null; Texture2D staging = null;
            try
            {
                rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32,
                    srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
                reader.SetFloat("_Mip", mip); GL.sRGBWrite = srgb;
                Graphics.Blit(source, rt, reader); RenderTexture.active = rt;
                staging = new Texture2D(width, height, TextureFormat.RGBA32, false, !srgb);
                staging.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                var data = staging.GetRawTextureData<byte>();
                if (data.Length != (long)width * height * 4) throw new InvalidOperationException("Unexpected RGBA mip size");
                return consume(data);
            }
            finally
            {
                RenderTexture.active = previous; GL.sRGBWrite = previousSrgb;
                if (staging != null) Object.DestroyImmediate(staging);
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
            }
        }

        private static byte[] PackRgba(byte[] rgba, TextureFormat format)
        {
            if (format == TextureFormat.RGBA32) return rgba;
            // ReadRgbaMip handed us a private array. Four-byte formats can be packed in place.
            switch (format)
            {
                case TextureFormat.ARGB32:
                    for (int i = 0; i < rgba.Length; i += 4)
                    {
                        byte alpha = rgba[i + 3];
                        rgba[i + 3] = rgba[i + 2]; rgba[i + 2] = rgba[i + 1]; rgba[i + 1] = rgba[i]; rgba[i] = alpha;
                    }
                    return rgba;
                case TextureFormat.BGRA32:
                    for (int i = 0; i < rgba.Length; i += 4)
                    {
                        byte red = rgba[i]; rgba[i] = rgba[i + 2]; rgba[i + 2] = red;
                    }
                    return rgba;
                case TextureFormat.RGB24:
                    var packed = new byte[rgba.Length / 4 * 3];
                    for (int i = 0, to = 0; i < rgba.Length; i += 4, to += 3)
                    {
                        packed[to] = rgba[i]; packed[to + 1] = rgba[i + 1]; packed[to + 2] = rgba[i + 2];
                    }
                    return packed;
                default: throw new InvalidOperationException("Unsupported readback packing");
            }
        }

        private void ConfigureRotatedTexture(Texture2D source, Texture2D copy)
        {
            if (copy.width != source.width || copy.height != source.height || copy.format != source.format || copy.graphicsFormat != source.graphicsFormat ||
                copy.mipmapCount != source.mipmapCount || TexturePayloadBytes(copy) > TexturePayloadBytes(source))
                throw new InvalidOperationException("Rotation would change the format, mip chain or increase texture storage");
            copy.name = settings.RenameAssets ? NewName() : source.name;
            copy.filterMode = source.filterMode; copy.anisoLevel = source.anisoLevel; copy.mipMapBias = source.mipMapBias;
            copy.wrapModeU = source.wrapModeU; copy.wrapModeV = source.wrapModeV; copy.wrapModeW = source.wrapModeW;
            using (var input = new SerializedObject(source))
            using (var output = new SerializedObject(copy))
            {
                var streaming = output.FindProperty("m_StreamingMipmaps");
                var priority = output.FindProperty("m_StreamingMipmapsPriority");
                var sourcePriority = input.FindProperty("m_StreamingMipmapsPriority");
                if (streaming == null || priority == null || sourcePriority == null)
                    throw new InvalidOperationException("Texture streaming metadata is unavailable");
                // VRChat requires this on generated mipmapped textures, including a
                // source that did not opt in. Only this new build object is edited.
                streaming.boolValue = copy.mipmapCount > 1;
                priority.intValue = sourcePriority.intValue;
                output.ApplyModifiedPropertiesWithoutUndo();
            }
        }
    }
}
