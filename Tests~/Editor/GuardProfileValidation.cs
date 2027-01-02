// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AvatarTools.Obfuscation.Editor;
using UnityEditor;
using UnityEngine;

namespace AvatarTools.Obfuscation.Validation
{
    public static partial class GuardValidation
    {
        public static string RunProfiles(string output)
        {
            results = new Results();
            foreach (string profile in new[] { "Saved", "Quick", "Daily", "Mmd", "Focus", "Delivery" })
                foreach (bool consent in new[] { false, true })
                    Run(profile + " preview and application, watermark=" + consent, () => ProfileChanges(profile, consent));
            foreach (string scope in new[] { "off", "outside", "empty", "material" })
                Run("Texture selection " + scope, () => ProfileSelection(scope));
            foreach (var profile in new[] { "RoundTrip", "Legacy", "Quick", "Daily", "Mmd", "Delivery" })
                Run("Structure switches " + profile, () => StructureOptions(profile));
            Run("Invalid saved mode leaves all values untouched", InvalidProfile);
            Run("Profile edits undo and redo as one change", ProfileUndo);
            foreach (InspectorLanguage language in Enum.GetValues(typeof(InspectorLanguage)))
                Run("Localized profiles " + language, () => ProfileText(language));
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var json = JsonUtility.ToJson(results, true);
            File.WriteAllText(output, json);
            return json;
        }

        private const BindingFlags PlanMember = BindingFlags.Instance | BindingFlags.NonPublic;

        private static object PreviewProfile(SerializedObject target, string profile, ObfuscationPreset saved = null)
        {
            var method = typeof(ObfuscationPreset).GetMethod("Preview", BindingFlags.Static | BindingFlags.NonPublic);
            var type = method.GetParameters()[1].ParameterType;
            return method.Invoke(null, new[] { target, Enum.Parse(type, profile), saved });
        }

        private static T PlanValue<T>(object plan, string name) =>
            (T)plan.GetType().GetField(name, PlanMember).GetValue(plan);

        private static void ApplyProfile(SerializedObject target, object plan)
        {
            plan.GetType().GetMethod("Apply", PlanMember).Invoke(plan, new object[] { target });
            target.ApplyModifiedProperties();
        }

        private static void StructureOptions(string profile)
        {
            var component = Root().GetComponent<AvatarBuildObfuscator>();
            var names = new[] { "bakeConstantDrives", "mergeRigidAccessories", "mergeSkinnedAccessories",
                "compactBonePalette", "reorderAnimator", "deepAccessoryShapes" };
            var saved = Track(ScriptableObject.CreateInstance<ObfuscationPreset>());
            using (var target = new SerializedObject(component))
            {
                Check(names.All(k => !target.FindProperty(k).boolValue) &&
                    !component.allowMmdObfuscation && !component.renameMmdObjectNames, "Unsafe defaults");
                foreach (string key in names) target.FindProperty(key).boolValue = true;
                target.ApplyModifiedPropertiesWithoutUndo();
                saved.Capture(component);
                if (profile == "RoundTrip")
                {
                    foreach (string key in names) target.FindProperty(key).boolValue = false;
                    target.ApplyModifiedPropertiesWithoutUndo();
                }
                if (profile == "Legacy") saved.options.RemoveAll(o => names.Contains(o.property));
                string use = profile == "Legacy" || profile == "RoundTrip" ? "Saved" : profile;
                ApplyProfile(target, PreviewProfile(target, use, saved));
                foreach (string key in names)
                {
                    bool expected = profile == "RoundTrip" || profile == "Delivery" ||
                        (profile == "Mmd" && key != "deepAccessoryShapes");
                    Check(target.FindProperty(key).boolValue == expected, "Unexpected option " + key);
                }
                Check(!component.allowMmdObfuscation && !component.renameMmdObjectNames, "MMD opt-in changed");
            }
        }

        private static void ProfileChanges(string profile, bool consent)
        {
            var m = Root().GetComponent<AvatarBuildObfuscator>();
            var renderer = Renderer(m.gameObject, "Target", Mesh("Badge"));
            m.textureProtectionRenderers = new Renderer[] { renderer };
            m.limitTextureProtection = true;
            m.textureBudgetMiB = 19;
            m.limitTextureGrowth = consent;
            m.textureGrowthMiB = 7;
            m.userName = "LocalProfile"; m.deliveryCreator = "Creator"; m.rightsHolder = "Holder";
            m.rightsContact = "contact"; m.usageRestrictions = "usage";
            m.embedDeliveryWatermark = m.useRightsHolderForDelivery = consent;
            m.mode = ProtectionMode.Aggressive;
            m.inspectorLanguage = InspectorLanguage.Japanese;
            m.allowMmdObfuscation = m.renameMmdObjectNames = true;
            m.experimentalUvTransform = m.mergeSynchronizedBlendShapes = profile != "Focus";
            m.subtreeModes = new[] { new SubtreeModeOverride { root = renderer.transform } };
            m.excludedRenderers = new[] { renderer };
            m.preserveParameters = new[] { "Costume" };
            m.preserveGameObjects = new[] { renderer.transform };
            m.accessoryShapeSelections = new[] { new AccessoryShapeSelection { renderer = renderer, names = new[] { "Badge" } } };
            var saved = Track(ScriptableObject.CreateInstance<ObfuscationPreset>());
            saved.options.Add(null);
            saved.options.Add(new ObfuscationPreset.Option { property = "renameAssets", enabled = true });
            saved.options.Add(new ObfuscationPreset.Option { property = "renameAssets", enabled = false });
            foreach (string field in new[] { "userName", "textureBudgetMiB", "textureGrowthMiB", "limitTextureGrowth",
                "embedDeliveryWatermark", "limitTextureProtection", "subtreeModes", "unknown" })
                saved.options.Add(new ObfuscationPreset.Option { property = field, enabled = !consent });

            using (var target = new SerializedObject(m))
            {
                var before = EditorJsonUtility.ToJson(m);
                object plan = PreviewProfile(target, profile, saved);
                Check(PlanValue<string>(plan, "Error") == null && !target.hasModifiedProperties && before == EditorJsonUtility.ToJson(m), "Preview changed settings");
                var on = PlanValue<List<string>>(plan, "Enable");
                var off = PlanValue<List<string>>(plan, "Disable");
                Check(on.Concat(off).Distinct().Count() == on.Count + off.Count &&
                    on.All(n => !target.FindProperty(n).boolValue) && off.All(n => target.FindProperty(n).boolValue), "Wrong preview");
                ApplyProfile(target, plan);
                Check(on.All(n => target.FindProperty(n).boolValue) && off.All(n => !target.FindProperty(n).boolValue), "Wrong application");
                object again = PreviewProfile(target, profile, saved);
                Check((int)again.GetType().GetProperty("Count", PlanMember).GetValue(again) == 0, "Second apply changes settings");
                Check(m.embedDeliveryWatermark == consent && m.useRightsHolderForDelivery == consent && m.deliveryCreator == "Creator" &&
                    m.userName == "LocalProfile" && m.rightsHolder == "Holder" && m.usageRestrictions == "usage" && m.rightsContact == "contact" &&
                    !m.embedBuildFingerprint && !m.embedOwnershipNotice && m.textureBudgetMiB == 19 && m.limitTextureProtection &&
                    m.limitTextureGrowth == consent && m.textureGrowthMiB == 7 &&
                    m.textureProtectionRenderers.Single() == renderer && m.preserveGameObjects.Single() == renderer.transform &&
                    m.inspectorLanguage == InspectorLanguage.Japanese && m.subtreeModes.Single().root == renderer.transform &&
                    m.accessoryShapeSelections.Single().names.Single() == "Badge" && m.preserveParameters.Single() == "Costume" &&
                    m.excludedRenderers.Single() == renderer, "Local choices changed");
                Check(m.mode == (profile == "Saved" ? ProtectionMode.Conservative : ProtectionMode.Aggressive), "Wrong mode");
                if (profile == "Saved") Check(!m.renameAssets && off.Count == 1 && on.Count == 0, "Last option or allowlist");
                else if (profile == "Focus") Check(m.bakeStaticLayers && m.experimentalUvTransform && m.experimentalIslandLayout &&
                    on.Count == 3 && off.Count == 0, "Focus touched other settings");
                else
                {
                    Check(!m.allowMmdObfuscation && !m.renameMmdObjectNames, "MMD options enabled");
                    if (profile == "Mmd") Check(on.Count == 0 && off.Count == 2, "MMD changed other options");
                    if (profile == "Quick") Check(!m.renameAssets && !m.auditBuild && !m.renameBones && !m.renameDynamicBlendShapes &&
                        !m.experimentalUvTransform && !m.mergeSynchronizedBlendShapes && m.renameParameters, "Quick");
                    if (profile == "Daily") Check(m.auditBuild && m.reorderMeshVertices && !m.experimentalUvTransform && !m.mergeSynchronizedBlendShapes, "Daily");
                    if (profile == "Delivery") Check(m.randomizeEachBuild && m.auditBuild && m.reorderMeshVertices &&
                        m.experimentalUvTransform && m.mergeSynchronizedBlendShapes, "Delivery");
                }
            }
        }

        private static void ProfileSelection(string scope)
        {
            var m = Root().GetComponent<AvatarBuildObfuscator>();
            m.limitTextureProtection = scope != "off";
            if (scope == "off" || scope == "material")
                m.textureProtectionMaterials = new[] { Track(new Material(Shader.Find("Unlit/Texture"))) };
            if (scope == "outside") m.textureProtectionRenderers = new Renderer[] { null, Renderer(Root(), "Other", Mesh()) };
            using (var target = new SerializedObject(m))
            {
                var plan = PreviewProfile(target, "Focus");
                Check((PlanValue<string>(plan, "Error") == null) == (scope == "material"), "Unexpected scope validation");
                Check(!target.hasModifiedProperties, "Changed target");
            }
        }

        private static void InvalidProfile()
        {
            var m = Root().GetComponent<AvatarBuildObfuscator>();
            var saved = Track(ScriptableObject.CreateInstance<ObfuscationPreset>());
            saved.mode = (ProtectionMode)10;
            string before = EditorJsonUtility.ToJson(m);
            try { saved.Apply(m); throw new Exception("Expected rejection"); }
            catch (InvalidOperationException) { Check(before == EditorJsonUtility.ToJson(m), "Partially applied"); }
        }

        private static void ProfileUndo()
        {
            var m = Root().GetComponent<AvatarBuildObfuscator>();
            Undo.IncrementCurrentGroup();
            try
            {
                string before = EditorJsonUtility.ToJson(m);
                using (var target = new SerializedObject(m)) ApplyProfile(target, PreviewProfile(target, "Quick"));
                string after = EditorJsonUtility.ToJson(m);
                Check(before != after, "No change");
                Undo.FlushUndoRecordObjects();
                Undo.PerformUndo();
                Check(before == EditorJsonUtility.ToJson(m), "Undo");
                Undo.PerformRedo();
                Check(after == EditorJsonUtility.ToJson(m), "Redo");
            }
            finally { Undo.ClearUndo(m); Undo.IncrementCurrentGroup(); }
        }

        private static void ProfileText(InspectorLanguage language)
        {
            var type = typeof(ObfuscationPreset).Assembly.GetType("AvatarTools.Obfuscation.Editor.InspectorLocalization");
            var text = type.GetMethod("Text", BindingFlags.NonPublic | BindingFlags.Static);
            var saved = Track(ScriptableObject.CreateInstance<ObfuscationPreset>());
            saved.Capture(Root().GetComponent<AvatarBuildObfuscator>());
            Check(saved.options.All(o => o.property != "limitTextureGrowth" && o.property != "textureGrowthMiB"),
                "Captured a local texture growth budget");
            var keys = new[] { "profiles", "profile", "profileOn", "profileOff", "profileLimited", "presetNeedsScope",
                "profileMmdRisk", "profileWatermarkOff", "limitTextureGrowth", "textureGrowthMiB", "textureGrowthHelp" }
                .Concat(new[] { "mobileTextureHelp", "texturePlatformHelp" })
                .Concat(new[] { "Saved", "Quick", "Daily", "Mmd", "Focus", "Delivery" }.SelectMany(x => new[] { "profile" + x, "profile" + x + ".tip" }))
                .Concat(saved.options.Select(x => x.property));
            foreach (var key in keys)
            {
                var value = (string)text.Invoke(null, new object[] { key, language });
                Check(!string.IsNullOrWhiteSpace(value) && value != key, key);
            }
        }
    }
}
