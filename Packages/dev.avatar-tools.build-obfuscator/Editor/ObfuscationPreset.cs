// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed class ObfuscationPreset : ScriptableObject
    {
        [Serializable] public sealed class Option { public string property; public bool enabled; }
        public ProtectionMode mode;
        public List<Option> options = new List<Option>();
        private static readonly HashSet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "randomizeEachBuild", "auditBuild", "pruneEmptyBlendShapes", "embedOwnershipNotice", "embedBuildFingerprint",
            "experimentalUvTransform", "experimentalIslandLayout", "bakeStaticLayers", "mergeSynchronizedBlendShapes",
            "bakeConstantDrives",
            "mergeRigidAccessories",
            "mergeSkinnedAccessories",
            "compactBonePalette",
            "reorderAnimator",
            "deepAccessoryShapes",
            "mergeProportionalBlendShapes", "renameAssets", "freezeUnusedBlendShapes",
            "renameDynamicBlendShapes", "allowMmdObfuscation", "shuffleBlendShapeOrder", "renameGameObjects", "renameMmdObjectNames", "shuffleGameObjectOrder",
            "renameParameters", "renameAnimatorInternals", "renameBones", "reorderMeshVertices", "reorderBonePalette"
        };

        internal enum Profile { Saved, Quick, Daily, Mmd, Focus, Delivery }

        // Construct the preview and the edit from the same whitelist. Never store a profile
        // or a preview on the avatar. Subtree modes, selections and consent stay local.
        internal sealed class Plan
        {
            internal readonly List<string> Enable = new List<string>();
            internal readonly List<string> Disable = new List<string>();
            internal ProtectionMode? Mode;
            internal string Error;
            internal int Count => Enable.Count + Disable.Count + (Mode.HasValue ? 1 : 0);

            internal void Apply(SerializedObject target)
            {
                if (Error != null) throw new InvalidOperationException(Error);
                if (Mode.HasValue) target.FindProperty("mode").intValue = (int)Mode.Value;
                foreach (var name in Enable) target.FindProperty(name).boolValue = true;
                foreach (var name in Disable) target.FindProperty(name).boolValue = false;
            }
        }

        private static bool HasTextureTarget(SerializedObject target)
        {
            if (!target.FindProperty("limitTextureProtection").boolValue) return false;
            var root = ((AvatarBuildObfuscator)target.targetObject).transform;
            var renderers = target.FindProperty("textureProtectionRenderers");
            for (int i = 0; i < renderers.arraySize; i++)
                if (renderers.GetArrayElementAtIndex(i).objectReferenceValue is Renderer r && r && r.transform.IsChildOf(root))
                    return true;
            var materials = target.FindProperty("textureProtectionMaterials");
            for (int i = 0; i < materials.arraySize; i++)
                if (materials.GetArrayElementAtIndex(i).objectReferenceValue != null) return true;
            return false;
        }

        internal static Plan Preview(SerializedObject target, Profile profile, ObfuscationPreset saved)
        {
            var plan = new Plan();
            var values = new Dictionary<string, bool>(StringComparer.Ordinal);
            if (profile == Profile.Saved)
            {
                if (saved == null) return new Plan { Error = "presetMissing" };
                if (saved.options == null || (saved.mode != ProtectionMode.Conservative && saved.mode != ProtectionMode.Aggressive))
                    return new Plan { Error = "presetInvalid" };
                if (target.FindProperty("mode").intValue != (int)saved.mode) plan.Mode = saved.mode;
                // Older presets never opt into new experiments. Last known entry wins.
                values["bakeConstantDrives"] = false;
                values["mergeRigidAccessories"] = false;
                values["mergeSkinnedAccessories"] = false;
                values["compactBonePalette"] = false;
                values["reorderAnimator"] = false;
                values["deepAccessoryShapes"] = false;
                values["mergeProportionalBlendShapes"] = false;
                foreach (var option in saved.options)
                    if (option != null && Allowed.Contains(option.property)) values[option.property] = option.enabled;
            }
            else if (profile == Profile.Focus)
            {
                if (!HasTextureTarget(target)) return new Plan { Error = "presetNeedsScope" };
                values["experimentalUvTransform"] = values["experimentalIslandLayout"] = values["bakeStaticLayers"] = true;
            }
            else if (profile == Profile.Mmd)
            {
                values["deepAccessoryShapes"] = false;
                values["allowMmdObfuscation"] = values["renameMmdObjectNames"] = false;
            }
            else if (profile == Profile.Quick || profile == Profile.Daily || profile == Profile.Delivery)
            {
                bool full = profile != Profile.Quick;
                values["allowMmdObfuscation"] = values["renameMmdObjectNames"] = false;
                values["renameParameters"] = values["renameAnimatorInternals"] = values["renameGameObjects"] = true;
                values["auditBuild"] = values["renameAssets"] = values["renameBones"] = full;
                values["shuffleGameObjectOrder"] = values["reorderMeshVertices"] = values["reorderBonePalette"] = full;
                values["freezeUnusedBlendShapes"] = values["pruneEmptyBlendShapes"] = full;
                values["renameDynamicBlendShapes"] = values["shuffleBlendShapeOrder"] = full;
                if (profile == Profile.Delivery) values["randomizeEachBuild"] = true;
                else
                {
                    values["experimentalUvTransform"] = values["experimentalIslandLayout"] = values["bakeStaticLayers"] = false;
                    values["bakeConstantDrives"] = false;
                    values["mergeRigidAccessories"] = false;
                    values["mergeSkinnedAccessories"] = false;
                    values["compactBonePalette"] = false;
                    values["reorderAnimator"] = false;
                    values["deepAccessoryShapes"] = false;
                    values["mergeSynchronizedBlendShapes"] = values["mergeProportionalBlendShapes"] = false;
                }
            }
            else return new Plan { Error = "presetInvalid" };

            foreach (string name in Allowed)
                if (values.TryGetValue(name, out bool enabled) && target.FindProperty(name).boolValue != enabled)
                    (enabled ? plan.Enable : plan.Disable).Add(name);
            return plan;
        }

        public void Capture(AvatarBuildObfuscator component)
        {
            mode = component.mode;
            options = new List<Option>();
            using (var serialized = new SerializedObject(component))
                foreach (var name in Allowed)
                    options.Add(new Option { property = name, enabled = serialized.FindProperty(name).boolValue });
        }

        public void Apply(AvatarBuildObfuscator component)
        {
            if (component == null) throw new ArgumentNullException(nameof(component));
            using (var target = new SerializedObject(component))
            {
                Preview(target, Profile.Saved, this).Apply(target);
                target.ApplyModifiedProperties();
            }
        }

        internal static void Save(AvatarBuildObfuscator component)
        {
            var path = EditorUtility.SaveFilePanelInProject("Avatar Build Obfuscator", "ObfuscationPreset", "asset", "");
            if (string.IsNullOrEmpty(path)) return;
            var preset = CreateInstance<ObfuscationPreset>(); preset.Capture(component); AssetDatabase.CreateAsset(preset, path); EditorGUIUtility.PingObject(preset);
        }
    }
}
