// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    [Serializable]
    public sealed class TextureUsage
    {
        // IDs are local to this report. Equal names and equal pixel data are not
        // evidence of a shared allocation. Only explicit ABO copies inherit a source.
        public int sourceId, textureId, slots, width, height, mipCount;
        public string sourceName, format, graphicsFormat;
        public bool copy, uv, streaming;
        public long bytes = -1;
    }

    [Serializable]
    public sealed class ResourceSnapshot
    {
        public string stage;
        public int assets, meshes, materials, audioClips, textureSlots, unknownTextures;
        public long knownTextureBytes, uvBytes;
        public List<TextureUsage> textures = new List<TextureUsage>();
    }

    public sealed partial class GuardProcessor
    {
        private sealed class TextureIdentity
        {
            public int source, id;
            public string name;
            public bool uv;
        }

        private readonly Dictionary<Texture, TextureIdentity> textureIdentities =
            new Dictionary<Texture, TextureIdentity>();

        private TextureIdentity GetTextureIdentity(Texture texture)
        {
            if (textureIdentities.TryGetValue(texture, out var record)) return record;
            int id = textureIdentities.Count + 1;
            record = new TextureIdentity { id = id, source = id, name = texture.name };
            textureIdentities.Add(texture, record);
            return record;
        }

        private void TrackTextureCopy(Texture source, Texture copy, bool rotated)
        {
            if (copy == null || source == null || copy == source) return;
            var parent = GetTextureIdentity(source);
            var child = GetTextureIdentity(copy);
            child.source = parent.source;
            child.name = parent.name;
            child.uv = rotated || parent.uv;
        }

        private Object[] CaptureResourceStage(string stage)
        {
            var references = new Dictionary<Texture, int>();
            var objects = BuildMetadataInspection.CollectDependencies(root, references);
            var snapshot = new ResourceSnapshot { stage = stage };
            foreach (var asset in objects)
            {
                if (asset == null || asset is Component) continue;
                snapshot.assets++;
                if (asset is Material) snapshot.materials++;
                if (asset is Mesh) snapshot.meshes++;
                if (asset is AudioClip) snapshot.audioClips++;
                if (!(asset is Texture texture)) continue;
                var identity = GetTextureIdentity(texture);
                references.TryGetValue(texture, out int slots);
                var row = new TextureUsage
                {
                    sourceId = identity.source, textureId = identity.id, sourceName = identity.name,
                    slots = slots, copy = identity.id != identity.source, uv = identity.uv,
                    format = texture.GetType().Name
                };
                if (texture is Texture2D image) MeasureTexture(image, row);
                snapshot.textures.Add(row);
                snapshot.textureSlots += slots;
                if (row.bytes < 0) snapshot.unknownTextures++;
                else
                {
                    snapshot.knownTextureBytes += row.bytes;
                    if (row.uv) snapshot.uvBytes += row.bytes;
                }
            }
            report.ResourceSnapshotVersion = 1;
            int index = report.ResourceSnapshots.FindIndex(s => s.stage == stage);
            if (index < 0) report.ResourceSnapshots.Add(snapshot);
            else report.ResourceSnapshots[index] = snapshot;
            return objects;
        }

        // GPU-format mip payload only. This never reads pixels, changes streaming
        // residency or uses the compressed source file size as a memory estimate.
        private static void MeasureTexture(Texture2D image, TextureUsage row)
        {
            try
            {
                row.width = image.width;
                row.height = image.height;
                row.mipCount = image.mipmapCount;
                row.format = image.format.ToString();
                row.streaming = image.streamingMipmaps;
                var format = image.graphicsFormat;
                row.graphicsFormat = format.ToString();
                if (format == GraphicsFormat.None || row.width <= 0 || row.height <= 0 ||
                    row.mipCount <= 0 || row.mipCount > 31) return;
                long bytes = 0;
                for (int mip = 0; mip < row.mipCount; mip++)
                {
                    long size = GraphicsFormatUtility.ComputeMipmapSize(
                        Math.Max(1, row.width >> mip), Math.Max(1, row.height >> mip), format);
                    if (size <= 0) return;
                    bytes += size;
                }
                row.bytes = bytes;
            }
            catch (Exception e) when (e is UnityException || e is ArgumentException || e is NotSupportedException)
            {
                // A diagnostic cannot block a build for an unsupported texture.
                row.bytes = -1;
            }
        }
    }
}
