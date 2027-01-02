// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System.Collections.Generic;
using System.Linq;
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
                internal bool CanShift = true, Independent = true, SubLayersOnly = true;
                internal RepeatRotation Layout;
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
                    group.Independent &= next.Independent;
                    group.SubLayersOnly &= next.SubLayersOnly;
                    foreach (var texture in next.Textures) owners[texture] = group;
                    group.Textures.AddRange(next.Textures);
                }
                if (group == null) return;
                group.CanShift &= allow && slots.All(Compatible);
                // The main lilToon pass can sample with abs(ddx), abs(ddy).
                // Reflecting just one axis can change the filtered footprint
                // even when every mip byte matches. Only independent sublayers
                // use implicit gradients. Keep that restriction across aliases.
                group.SubLayersOnly &= slots[0].Property == "_Main2ndTex" || slots[0].Property == "_Main3rdTex";
                if (group.CanShift && group.Independent)
                    group.Independent = slots.All(s => s.Texture == null ||
                        s.Compensation == UvCompensation.Primary && s.Texture.width >= 4 && s.Texture.height >= 4);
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

            internal RepeatRotation Choose(Texture2D texture, UsernameNameGenerator names)
            {
                if (!owners.TryGetValue(texture, out var group) || !group.CanShift) return default;
                if (group.Layout.ShiftAxes == 0)
                {
                    var random = new System.Random(names.NextSeed());
                    int shift = random.Next(1, 4);
                    int keep = !group.Independent ? 0 : group.SubLayersOnly ? random.Next(3) : random.Next(2) * 3;
                    group.Layout = new RepeatRotation(shift, keep);
                }
                return group.Layout;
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
            !unknownDriver && !hasAnimatedMeshReferences && !inputs.UnresolvedMaterialCurve;
    }
}
