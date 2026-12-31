// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        // Connected sampling groups must agree on a single output for each texture.
        // Resolve all constraints before committing the first group, including users
        // of the later mesh-UV route which require the ordinary 180-degree rotation.
        private sealed class RotationShifts
        {
            private sealed class Group
            {
                internal readonly List<Texture2D> Textures = new List<Texture2D>();
                internal bool CanShift = true;
                internal int Axes;
            }

            private readonly Dictionary<Texture2D, Group> owners = new Dictionary<Texture2D, Group>();

            internal RotationShifts(GuardProcessor processor, UvInputs inputs)
            {
                foreach (var material in inputs.Materials)
                {
                    if (material.shader == null) continue;
                    if (processor.BuiltinUnlit(material)) Reserve(material.mainTexture as Texture2D);
                    int index = material.shader.FindPropertyIndex("_BaseTexture");
                    if (index >= 0 && material.shader.GetPropertyType(index) == ShaderPropertyType.Texture)
                        Reserve(material.GetTexture("_BaseTexture") as Texture2D);
                }
            }

            private Group Get(Texture2D texture)
            {
                if (owners.TryGetValue(texture, out var group)) return group;
                group = new Group();
                group.Textures.Add(texture);
                owners.Add(texture, group);
                return group;
            }

            private void Reserve(Texture2D texture)
            {
                if (texture != null) Get(texture).CanShift = false;
            }

            internal void Include(List<UvSlot> slots, bool allow)
            {
                Group group = null;
                foreach (var slot in slots)
                {
                    if (slot.Texture == null) continue;
                    var next = Get(slot.Texture);
                    if (group == null) group = next;
                    if (next == group) continue;
                    if (group.Textures.Count < next.Textures.Count) (group, next) = (next, group);
                    group.CanShift &= next.CanShift;
                    foreach (var texture in next.Textures) owners[texture] = group;
                    group.Textures.AddRange(next.Textures);
                }
                if (group != null) group.CanShift &= allow && slots.All(Compatible);
            }

            private static bool Compatible(UvSlot slot)
            {
                var t = slot.Texture;
                if (t == null) return true;
                if (!Mathf.IsPowerOfTwo(t.width) || !Mathf.IsPowerOfTwo(t.height) || t.width < 2 || t.height < 2 ||
                    t.wrapModeU != TextureWrapMode.Repeat || t.wrapModeV != TextureWrapMode.Repeat ||
                    t.filterMode == FilterMode.Point || t.streamingMipmaps && t.loadedMipmapLevel != 0 ||
                    t.mipmapCount > 1 && (t.activeMipmapLimit != 0 || !string.IsNullOrEmpty(t.mipmapLimitGroup) ||
                        t.requestedMipmapLevel > 0) ||
                    !(TryBlockFormat(t.format, out _) || t.isReadable &&
                        (t.format == TextureFormat.RGB24 || t.format == TextureFormat.RGBA32))) return false;
                // These are the post-rotation values. The nested sampler inherits
                // the primary translation only for unit scale.
                if (slot.Compensation == UvCompensation.Primary)
                    return slot.Scale.Equals(-Vector2.one) && slot.Offset.Equals(Vector2.one);
                return slot.Compensation == UvCompensation.None ||
                    slot.Scale.Equals(Vector2.one) && slot.Offset.Equals(Vector2.zero);
            }

            internal int Choose(Texture2D texture, UsernameNameGenerator names)
            {
                if (!owners.TryGetValue(texture, out var group) || !group.CanShift) return 0;
                if (group.Axes == 0) group.Axes = new System.Random(names.NextSeed()).Next(1, 4);
                return group.Axes;
            }
        }

        private static readonly string[] ShiftControls =
            { "_UDIMDiscardCompile", "_UDIMDiscardMode", "_UseEncryption", "_ShiftBackfaceUV" };

        private static bool ChangesShiftContract(string binding)
        {
            foreach (string control in ShiftControls)
                if (binding == "material." + control) return true;
            return false;
        }

        private bool CanShiftProfiles(UvInputs inputs) => settings.LayoutUv &&
            !unknownDriver && !hasAnimatedMeshReferences && !inputs.UnresolvedMaterialCurve &&
            SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D11 &&
            EditorUserBuildSettings.activeBuildTarget == BuildTarget.StandaloneWindows64;
    }
}
