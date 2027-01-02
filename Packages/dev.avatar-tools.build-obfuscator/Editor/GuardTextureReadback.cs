// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        // Rotation used to duplicate every readable streaming input before checking
        // the material or the budget. Stage only accepted inputs that need isolation.
        private bool CanStageStream(Texture2D source) =>
            owned.Contains(source) || (!settings.RenameAssets && settings.TransformUv &&
                source.isReadable && !IsCrunch(source));

        private Texture2D WithStreamingInput(Texture2D source, Func<Texture2D, Texture2D> process)
        {
            if (!source.streamingMipmaps || owned.Contains(source)) return process(source);
            if (!CanStageStream(source) || source.loadedMipmapLevel != 0)
                throw new InvalidOperationException("Streaming source cannot be staged");
            var temp = Object.Instantiate(source);
            try
            {
                temp.name = source.name;
                if (temp.loadedMipmapLevel != 0 || temp.mipmapCount != source.mipmapCount ||
                    temp.graphicsFormat != source.graphicsFormat || !temp.streamingMipmaps)
                    throw new InvalidOperationException("Incompatible streaming copy");
                // No saver or replacement registration. This copy never leaves the operation.
                owned.Add(temp);
                return process(temp);
            }
            finally
            {
                owned.Remove(temp);
                Object.DestroyImmediate(temp);
            }
        }

        private bool ProfileTextureSupported(Texture2D texture)
        {
            if (!texturePolicy.AllowExperiments || texture == null || texture.width < 1 || texture.height < 1 ||
                texture.mipmapCount > 1 && QualitySettings.globalTextureMipmapLimit != 0 ||
                texture.wrapModeU == TextureWrapMode.MirrorOnce || texture.wrapModeV == TextureWrapMode.MirrorOnce) return false;
            if (texture.isReadable && BytesPerPixel(texture.format) != 0) return true;
            // Streaming hints may only be applied to our own imported build copies. A
            // partially resident texture is retained; never read missing high-resolution mips.
            if (texture.streamingMipmaps && (!CanStageStream(texture) || texture.loadedMipmapLevel != 0)) return false;
            if (TryBlockFormat(texture.format, out var block))
            {
                for (int mip = 0; mip < texture.mipmapCount; mip++)
                    if (!TextureBlockRotation.SupportsSize(Math.Max(1, texture.width >> mip), Math.Max(1, texture.height >> mip))) return false;
                return texture.isReadable || (SystemInfo.copyTextureSupport != CopyTextureSupport.None &&
                    RgbaWorkingBytes(texture) <= 256L * 1024 * 1024);
            }
            switch (texture.format)
            {
                case TextureFormat.RGBA32: case TextureFormat.ARGB32: case TextureFormat.BGRA32:
                case TextureFormat.RGB24:
                    return true;
                case TextureFormat.BC7:
                    return RgbaWorkingBytes(texture) <= 256L * 1024 * 1024;
                default: return false;
            }
        }

        private static long TexturePayloadBytes(Texture2D source)
        {
            long bytes = 0;
            long width = GraphicsFormatUtility.GetBlockWidth(source.format), height = GraphicsFormatUtility.GetBlockHeight(source.format);
            long size = GraphicsFormatUtility.GetBlockSize(source.format);
            for (int mip = 0; mip < source.mipmapCount; mip++)
                bytes += ((Math.Max(1, source.width >> mip) + width - 1) / width) *
                    ((Math.Max(1, source.height >> mip) + height - 1) / height) * size;
            return bytes;
        }

        private static Material CreateMipReader()
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(
                "168f32a1dd4646c1b00682f424fe4b18"));
            if (shader == null || !shader.isSupported) throw new InvalidOperationException("GPU mip readback shader unavailable");
            return new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }

        private Texture2D RotateProfileTexture(Texture2D source) => RotateProfileInput(source, null);

        private Texture2D RotateProfileInput(Texture2D source, Shader sampler, RepeatRotation layout = default)
        {
            if (!texturePolicy.AllowExperiments) throw new InvalidOperationException("Texture rotation is unavailable on this target");
            if (source.isReadable && BytesPerPixel(source.format) != 0) return RotateTexture(source, layout);
            if (source.streamingMipmaps && !owned.Contains(source))
                return WithStreamingInput(source, staged => RotateProfileInput(staged, sampler, layout));
            if (TryBlockFormat(source.format, out var block)) return RotateCompressedTexture(source, block, layout);
            if (layout.ShiftAxes != 0) throw new InvalidOperationException("Shift requires a lossless rotation path");
            bool streaming = source.streamingMipmaps;
            if (streaming && (!owned.Contains(source) || source.loadedMipmapLevel != 0))
                throw new InvalidOperationException("Streaming texture is not an owned, fully resident build copy");
            int previousRequest = source.requestedMipmapLevel;
            bool srgb = GraphicsFormatUtility.IsSRGBFormat(source.graphicsFormat);
            bool reencode = source.format == TextureFormat.BC7;
            int mipCount = source.mipmapCount;
            Texture2D copy = null;
            var expected = reencode ? new List<byte[]>(mipCount) : null;
            Material reader = null;
            var previous = RenderTexture.active;
            bool previousSrgb = GL.sRGBWrite;
            try
            {
                reader = CreateMipReader();
                if (streaming) source.requestedMipmapLevel = 0;
                if (!reencode) copy = new Texture2D(source.width, source.height, source.format, mipCount, !srgb);
                for (int mip = 0; mip < mipCount; mip++)
                {
                    if (streaming && source.loadedMipmapLevel != 0) throw new InvalidOperationException("Streaming mip residency changed");
                    // One native bulk copy. Reverse whole texels in place without changing channel order.
                    var rgba = ReadRgbaMip(source, mip, reader);
                    MemoryMarshal.Cast<byte, uint>(rgba.AsSpan()).Reverse();
                    if (reencode) expected.Add(rgba);
                    else copy.SetPixelData(PackRgba(rgba, copy.format), mip);
                }
                if (reencode)
                {
                    string key = Cache.QualityKey(source, reader.shader, sampler, expected);
                    if (Cache.Read(key, 0) != null)
                    {
                        report.Bc7RejectionHits++;
                        throw new Bc7QualityException();
                    }
                    // Only a cache miss needs the full native RGBA chain and its upload.
                    copy = new Texture2D(source.width, source.height, TextureFormat.RGBA32, mipCount, !srgb);
                    for (int mip = 0; mip < mipCount; mip++) copy.SetPixelData(expected[mip], mip);
                    copy.Apply(false, false);
                    try { RecompressBc7(source, copy, expected, reader); }
                    catch (Bc7QualityException)
                    {
                        if (!streaming || source.loadedMipmapLevel == 0) Cache.Write(key, Array.Empty<int>());
                        throw;
                    }
                }
                else copy.Apply(false, !source.isReadable);
                ConfigureRotatedTexture(source, copy);
                return copy;
            }
            catch { if (copy != null) Object.DestroyImmediate(copy); throw; }
            finally
            {
                RenderTexture.active = previous; GL.sRGBWrite = previousSrgb;
                if (reader != null) Object.DestroyImmediate(reader);
                if (streaming)
                {
                    if (previousRequest < 0) source.ClearRequestedMipmapLevel();
                    else source.requestedMipmapLevel = previousRequest;
                }
            }
        }
    }
}
