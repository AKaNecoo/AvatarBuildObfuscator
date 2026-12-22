// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using UnityEngine;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class BuildComparison
    {
        // Both compiled and file-backed shaders may be renamed deliberately.
        // Only an explicit copy made in this session inherits the input name.
        private readonly Dictionary<Shader, string> shaderOrigins = new Dictionary<Shader, string>();

        internal static void RecordShaderCopy(Shader source, Shader copy)
        {
            if (active != null && copy != null && copy != source)
                active.shaderOrigins[copy] = active.ShaderName(source);
        }

        private string ShaderName(Shader shader) =>
            shaderOrigins.TryGetValue(shader, out string name) ? name : shader.name;

        // Check corresponding slots even if the arrays differ in length. An empty
        // slot and a removed slot are distinct. Names and instance IDs of cloned
        // materials or textures are not reliable across two independent builds.
        private void CompareMaterials(string key, Material[] baseline, Material[] output)
        {
            for (int slot = 0; slot < Math.Max(baseline.Length, output.Length); slot++)
            {
                var a = slot < baseline.Length ? baseline[slot] : null;
                var b = slot < output.Length ? output[slot] : null;
                void Difference(string change, string property, string before, string after)
                {
                    string message = key + " / material [" + slot + "] / " + change +
                        (string.IsNullOrEmpty(property) ? "" : " / " + property) +
                        " / " + before + " → " + after;
                    var issue = Problem("material", message, key);
                    issue.materialSlot = slot;
                    issue.materialChange = change;
                    issue.materialProperty = property;
                    issue.before = before;
                    issue.after = after;
                    Result.materialDifferences++;
                }
                if (slot >= baseline.Length || slot >= output.Length)
                {
                    Difference(slot >= output.Length ? "slot-removed" : "slot-added", null,
                        baseline.Length.ToString(), output.Length.ToString());
                    continue;
                }
                if (a == null || b == null)
                {
                    if (a != b) Difference(a == null ? "material-added" : "material-missing", null,
                        a == null ? "—" : a.name, b == null ? "—" : b.name);
                    continue;
                }
                Result.materialPairs++;
                var left = a.shader;
                var right = b.shader;
                if (left == null || right == null)
                {
                    if (left != right) Difference("shader", null, left == null ? "—" : left.name,
                        right == null ? "—" : right.name);
                    continue;
                }
                string leftName = ShaderName(left), rightName = ShaderName(right);
                if (leftName != rightName) Difference("shader", null, leftName, rightName);
                if (a.renderQueue != b.renderQueue)
                    Difference("queue", null, a.renderQueue.ToString(), b.renderQueue.ToString());

                // Use declared slots and native getters. Stale serialized texture
                // entries may exist even when the shader no longer uses them.
                var leftKeys = new HashSet<string>(a.GetTexturePropertyNames());
                var rightKeys = new HashSet<string>(b.GetTexturePropertyNames());
                var properties = new SortedSet<string>(leftKeys, StringComparer.Ordinal);
                properties.UnionWith(rightKeys);
                foreach (var property in properties)
                {
                    var x = leftKeys.Contains(property) ? a.GetTexture(property) : null;
                    var y = rightKeys.Contains(property) ? b.GetTexture(property) : null;
                    if (x == null && y == null) continue;
                    Result.textureSlotsChecked++;
                    if (x == null || y == null)
                        Difference(y == null ? "texture-missing" : "texture-added", property,
                            x == null ? "—" : x.name, y == null ? "—" : y.name);
                    else if (x.dimension != y.dimension)
                        Difference("texture-type", property, x.dimension.ToString(), y.dimension.ToString());
                }
            }
        }
    }
}
