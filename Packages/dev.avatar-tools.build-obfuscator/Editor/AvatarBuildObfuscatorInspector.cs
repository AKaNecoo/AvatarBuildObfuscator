// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace AvatarTools.Obfuscation.Editor
{
    [CustomEditor(typeof(AvatarBuildObfuscator))]
    internal sealed class AvatarBuildObfuscatorInspector : UnityEditor.Editor
    {
        private readonly Dictionary<string, SerializedProperty> properties = new Dictionary<string, SerializedProperty>();
        private InspectorLanguage language;
        private bool showExperiments;
        private bool showCache;
        private string cacheStatus;
        [System.NonSerialized] private bool showDelivery;
        [System.NonSerialized] private readonly DeliveryPreflight.NameReview nameReview = new DeliveryPreflight.NameReview();
        private double nextPreviewUpdate;
        private bool showSubtreeModes;
        private ObfuscationPreset preset;
        private bool showProfiles;
        private ObfuscationPreset.Profile profile;
        private static readonly string[] ProfileKeys = { "Saved", "Quick", "Daily", "Mmd", "Focus", "Delivery" };
        private Texture2D wordmark;
        private GUIStyle titleStyle;
        private readonly PackageUpdatePanel updates = new PackageUpdatePanel();

        private void OnEnable()
        {
            properties.Clear();
            wordmark = null;
            titleStyle = null;
            PackageUpdates.Changed += Repaint;
            EditorApplication.update += RefreshDeliveryPreview;
        }
        private void OnDisable()
        {
            nameReview.Reset();
            PackageUpdates.Changed -= Repaint;
            EditorApplication.update -= RefreshDeliveryPreview;
        }

        private void RefreshDeliveryPreview()
        {
            if (!showDelivery || EditorApplication.timeSinceStartup < nextPreviewUpdate ||
                PreviewPaused || EditorGUIUtility.editingTextField || GUIUtility.hotControl != 0 ||
                !(target is AvatarBuildObfuscator marker) || !marker.embedDeliveryWatermark) return;
            nextPreviewUpdate = EditorApplication.timeSinceStartup + 1;
            Repaint();
        }
        private static bool PreviewPaused => EditorApplication.isPlayingOrWillChangePlaymode ||
            Application.isPlaying || Application.isBatchMode || BuildPipeline.isBuildingPlayer;

        private SerializedProperty Property(string name)
        {
            if (!properties.TryGetValue(name, out var value)) properties[name] = value = serializedObject.FindProperty(name);
            return value;
        }
        private void Field(string name, bool children = false)
        { EditorGUILayout.PropertyField(Property(name), InspectorLocalization.Content(name, language), children); }
        private void Help(string key, MessageType type = MessageType.None)
        { EditorGUILayout.HelpBox(InspectorLocalization.Text(key, language), type); }

        public override void OnInspectorGUI() => DrawGUI(() =>
        {
            DrawComponentHeader();
            updates.Draw(language);
            GUI.SetNextControlName("AvatarBuildObfuscator.Username");
            Field("userName");
            DrawOptions();
        });

        private void DrawGUI(System.Action draw)
        {
            serializedObject.Update();
            float previousWidth = EditorGUIUtility.labelWidth;
            try
            {
                EditorGUIUtility.labelWidth = LabelWidth(EditorGUIUtility.currentViewWidth);
                language = (InspectorLanguage)Property("inspectorLanguage").enumValueIndex;
                draw();
                serializedObject.ApplyModifiedProperties();
            }
            finally { EditorGUIUtility.labelWidth = previousWidth; }
        }

        private static float LabelWidth(float width)
        { return Mathf.Min(Mathf.Clamp(width * .52f, 190f, 320f), Mathf.Max(0f, width - 110f)); }

        private void DrawComponentHeader()
        {
            if (wordmark == null)
                wordmark = AssetDatabase.LoadAssetAtPath<Texture2D>(
                    AssetDatabase.GUIDToAssetPath("b3c15ccde3df48af9d6279af188268e1"));
            if (wordmark != null)
            {
                var slot = GUILayoutUtility.GetRect(0f, 64f, GUILayout.ExpandWidth(true));
                float width = Mathf.Min(180f, slot.width);
                var textureRect = new Rect(0f, .22f, 1f, .56f);
                float height = width * wordmark.height * textureRect.height / wordmark.width;
                var rect = new Rect(slot.x + (slot.width - width) * .5f, slot.y + 4f, width, height);
                GUI.DrawTextureWithTexCoords(rect, wordmark, textureRect, true);
            }
            if (titleStyle == null)
                titleStyle = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter };
            EditorGUILayout.LabelField("Avatar Build Obfuscator", titleStyle);
            var selector = Property("inspectorLanguage");
            language = (InspectorLanguage)selector.enumValueIndex;
            selector.enumValueIndex = EditorGUILayout.Popup(
                new GUIContent("语言 / Language / 言語", InspectorLocalization.Text("language.tip", language)),
                selector.enumValueIndex, InspectorLocalization.LanguageNames);
            language = (InspectorLanguage)selector.enumValueIndex;
            Help("intro", MessageType.Info);
            var mode = Property("mode");
            mode.enumValueIndex = EditorGUILayout.Popup(InspectorLocalization.Text("mode", language), mode.enumValueIndex,
                new[] { InspectorLocalization.Text("conservative", language), InspectorLocalization.Text("aggressive", language) });
        }

        private void DrawCache()
        {
            string Text(string key) => InspectorLocalization.Text(key, language);
            showCache = EditorGUILayout.Foldout(showCache, Text("analysisCacheTitle"), true);
            if (!showCache) return;
            string folder = AnalysisCache.Folder;
            bool enabled = AnalysisCache.Enabled(folder);
            bool requested = EditorGUILayout.ToggleLeft(Text("analysisCacheEnabled"), enabled);
            if (requested != enabled)
                cacheStatus = AnalysisCache.SetEnabled(folder, requested) ? null : "analysisCacheError";
            Help("analysisCacheHelp");
            if (GUILayout.Button(Text("analysisCacheClear")))
                cacheStatus = AnalysisCache.Clear(folder) ? "analysisCacheCleared" : "analysisCacheError";
            if (cacheStatus != null)
                Help(cacheStatus, cacheStatus == "analysisCacheError" ? MessageType.Warning : MessageType.Info);
        }

        private void DrawDelivery()
        {
            string Text(string key) => InspectorLocalization.Text(key, language);
            showDelivery = EditorGUILayout.Foldout(showDelivery, Text("deliveryTitle"), true);
            if (showDelivery) Field("embedDeliveryWatermark");
            if (showDelivery && Property("embedDeliveryWatermark").boolValue)
            {
                Field("useRightsHolderForDelivery");
                bool reuse = Property("useRightsHolderForDelivery").boolValue;
                if (!reuse) Field("deliveryCreator");
                else if (!Property("embedOwnershipNotice").boolValue) Field("rightsHolder");
            }

            var check = new DeliveryPreflight(serializedObject);
            if (!check.Delivery) nameReview.Reset();
            if (showDelivery) EditorGUILayout.HelpBox(check.Summary(language), MessageType.None);
            string account = "";
            if (check.CanPreview(showDelivery, PreviewPaused))
            {
                account = DeliveryBuildRequest.ReadDisplayName(out string issue);
                if (issue != null) check.Warnings.Add(issue);
            }
            else if (showDelivery && check.Delivery && PreviewPaused) check.Warnings.Add("preflightPaused");

            if (showDelivery && check.Delivery)
            {
                // Keep long names readable and render user-supplied markup literally.
                var plain = new GUIStyle(EditorStyles.wordWrappedLabel) { richText = false };
                EditorGUILayout.LabelField(Text("deliveryPreview"), EditorStyles.boldLabel);
                GUILayout.Label(new GUIContent(Text("deliveryCreator") + " · " +
                    (check.Creator.Length > 0 ? check.Creator : "—") + "\n" +
                    Text("deliveryAccount") + " · " + (account.Length > 0 ? account : "—")), plain);
                nameReview.Observe(account, Event.current.type == EventType.Repaint);
            }
            if (nameReview.Changed) check.Warnings.Add("preflightNameChanged");
            if (check.Warnings.Count > 0)
                EditorGUILayout.HelpBox(string.Join("\n", check.Warnings.ConvertAll(Text)), MessageType.Warning);
            if (!showDelivery) return;
            if (nameReview.Changed && account.Length > 0 && GUILayout.Button(Text("preflightAcknowledge")))
                nameReview.Acknowledge(account);
            if (check.Delivery) Help("deliveryHelp", MessageType.Info);
            if (GUILayout.Button(Text("deliveryInspect"))) BuildReportWindow.OpenInspection(language);
        }

        private void DrawProfiles()
        {
            string Text(string key) => InspectorLocalization.Text(key, language);
            showProfiles = EditorGUILayout.Foldout(showProfiles, Text("profiles"), true);
            if (!showProfiles) return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                var labels = System.Array.ConvertAll(ProfileKeys, key => Text("profile" + key));
                profile = (ObfuscationPreset.Profile)EditorGUILayout.Popup(Text("profile"), (int)profile, labels);
                if (profile == ObfuscationPreset.Profile.Saved)
                {
                    preset = (ObfuscationPreset)EditorGUILayout.ObjectField(Text("preset"), preset, typeof(ObfuscationPreset), false);
                    if (GUILayout.Button(Text("savePreset")))
                    {
                        serializedObject.ApplyModifiedProperties();
                        ObfuscationPreset.Save((AvatarBuildObfuscator)target);
                    }
                    if (!preset) return;
                }

                Help("profile" + ProfileKeys[(int)profile] + ".tip", MessageType.Info);
                var plan = ObfuscationPreset.Preview(serializedObject, profile, preset);
                if (plan.Error != null) { Help(plan.Error, MessageType.Warning); return; }
                if (plan.Count == 0) Help("profileNoChanges");
                else
                {
                    var lines = new List<string>();
                    if (plan.Mode.HasValue)
                        lines.Add(Text("mode") + " → " + Text(plan.Mode == ProtectionMode.Aggressive ? "aggressive" : "conservative"));
                    string separator = language == InspectorLanguage.English ? ", " : "、";
                    if (plan.Enable.Count > 0)
                        lines.Add(Text("profileOn") + "  " + string.Join(separator, plan.Enable.ConvertAll(Text)));
                    if (plan.Disable.Count > 0)
                        lines.Add(Text("profileOff") + "  " + string.Join(separator, plan.Disable.ConvertAll(Text)));
                    EditorGUILayout.HelpBox(string.Join("\n", lines), MessageType.None);
                    if (plan.Enable.Contains("allowMmdObfuscation") || plan.Enable.Contains("renameMmdObjectNames"))
                        Help("profileMmdRisk", MessageType.Warning);
                    if (plan.Enable.Contains("embedOwnershipNotice")) Help("ownershipHelp", MessageType.Warning);
                    if (GUILayout.Button(Text("applyPreset") + " (" + plan.Count + ")"))
                    {
                        plan.Apply(serializedObject);
                        serializedObject.ApplyModifiedProperties();
                        if (profile == ObfuscationPreset.Profile.Delivery) showDelivery = true;
                        GUIUtility.ExitGUI();
                    }
                }
                if (profile == ObfuscationPreset.Profile.Delivery)
                {
                    if (!Property("embedDeliveryWatermark").boolValue) Help("profileWatermarkOff", MessageType.Warning);
                    if (GUILayout.Button(Text("profileReviewDelivery"))) showDelivery = true;
                }
            }
        }

        private void DrawOptions()
        {
            var mode = Property("mode");
            DrawSubtreeModes();
            DrawProfiles();
            if (!Property("renameAssets").boolValue && !Property("renameDynamicBlendShapes").boolValue &&
                !Property("auditBuild").boolValue)
                Help("profileLimited", MessageType.Warning);
            Help("naming");
            if (string.IsNullOrWhiteSpace(Property("userName").stringValue)) Help("usernameRequired", MessageType.Warning);
            Field("randomizeEachBuild");
            Field("auditBuild");
            if (GUILayout.Button(InspectorLocalization.Text("viewAudit", language)))
                BuildReportWindow.Open(language);
            if (GUILayout.Button(InspectorLocalization.Text("compareBuild", language)))
                BuildComparisonWindow.Open(((AvatarBuildObfuscator)target).gameObject, language);
            Field("renameAssets");
            Field("renameGameObjects");
            Field("shuffleGameObjectOrder");
            using (new EditorGUI.DisabledScope(!Property("renameGameObjects").boolValue)) Field("renameBones");
            Field("renameParameters");
            Field("renameAnimatorInternals");
            EditorGUILayout.Space(4f);
            Field("freezeUnusedBlendShapes");
            Field("pruneEmptyBlendShapes");
            Field("renameDynamicBlendShapes");
            Field("shuffleBlendShapeOrder");
            EditorGUILayout.Space(4f);
            Field("allowMmdObfuscation");
            using (new EditorGUI.DisabledScope(!Property("renameGameObjects").boolValue || Property("allowMmdObfuscation").boolValue))
                Field("renameMmdObjectNames");
            if (Property("allowMmdObfuscation").boolValue ||
                (Property("renameGameObjects").boolValue && Property("renameMmdObjectNames").boolValue))
                Help("profileMmdRisk", MessageType.Warning);
            EditorGUILayout.Space(4f);
            Field("reorderMeshVertices");
            Field("reorderBonePalette");
            EditorGUILayout.Space(4f);
            Field("embedBuildFingerprint");
            Field("embedOwnershipNotice");
            if (Property("embedOwnershipNotice").boolValue)
            {
                Field("rightsHolder");
                Field("rightsContact");
                Field("usageRestrictions");
                Help("ownershipHelp");
            }
            DrawDelivery();
            DrawCache();
            showExperiments = EditorGUILayout.Foldout(showExperiments, InspectorLocalization.Text("experiments", language), true);
            var policy = TextureBuildPolicy.Capture(EditorUserBuildSettings.activeBuildTarget);
            bool textureExperiments = Property("experimentalUvTransform").boolValue || Property("experimentalIslandLayout").boolValue ||
                Property("bakeStaticLayers").boolValue;
            if (!policy.AllowExperiments && (policy.Mobile || textureExperiments || showExperiments))
                EditorGUILayout.HelpBox(policy.ExperimentHelp(language), textureExperiments ? MessageType.Warning : MessageType.Info);
            if (showExperiments)
            {
                Field("experimentalUvTransform");
                Field("experimentalIslandLayout");
                if (Property("experimentalIslandLayout").boolValue) Help("islandHelp", MessageType.Info);
                Field("bakeStaticLayers");
                if (Property("bakeStaticLayers").boolValue) Help("staticLayerHelp", MessageType.Info);
                if (Property("experimentalUvTransform").boolValue || Property("experimentalIslandLayout").boolValue ||
                    Property("bakeStaticLayers").boolValue)
                {
                    Field("textureBudgetMiB");
                    Help("textureBudgetHelp", MessageType.Info);
                    Field("limitTextureGrowth");
                    if (Property("limitTextureGrowth").boolValue)
                    {
                        Field("textureGrowthMiB");
                        Help("textureGrowthHelp", MessageType.Info);
                    }
                }
                Field("limitTextureProtection");
                if (Property("limitTextureProtection").boolValue)
                {
                    Field("textureProtectionRenderers", true);
                    Field("textureProtectionMaterials", true);
                    Help("textureScopeHelp", MessageType.Info);
                }
                Field("mergeSynchronizedBlendShapes");
                if (Property("mergeSynchronizedBlendShapes").boolValue)
                {
                    EditorGUI.indentLevel++;
                    try { Field("mergeProportionalBlendShapes"); }
                    finally { EditorGUI.indentLevel--; }
                    if (Property("mergeProportionalBlendShapes").boolValue) Help("proportionalHelp", MessageType.Warning);
                }
                Field("bakeConstantDrives");
                Field("mergeRigidAccessories");
                Field("mergeSkinnedAccessories");
                Field("compactBonePalette");
                Field("reorderAnimator");
                DrawAccessoryShapes();
                Help("experimentsHelp", MessageType.Warning);
            }
            Field("preserveGameObjects", true);
            Field("preserveParameters", true);
            Field("preserveBlendShapes", true);
            Field("excludedRenderers", true);
            Field("preserveVertexOrderRenderers", true);
            Field("preserveBonePaletteRenderers", true);
            Field("excludeUvRenderers", true);
            if (mode.enumValueIndex == (int)ProtectionMode.Aggressive) Help("aggressiveHelp", MessageType.Warning);
            else Help("conservativeHelp");
            Help("limits");
            Help("imports");
            Help("verification");
        }

        private void DrawAccessoryShapes()
        {
            var entries = Property("accessoryShapeSelections");
            entries.isExpanded = EditorGUILayout.Foldout(entries.isExpanded,
                InspectorLocalization.Text("accessoryShapes", language) + " (" + entries.arraySize + ")", true);
            if (!entries.isExpanded) return;
            Help("accessoryShapes.tip", MessageType.Warning);
            using (new EditorGUI.DisabledScope(Property("allowMmdObfuscation").boolValue ||
                !Property("renameDynamicBlendShapes").boolValue))
                Field("deepAccessoryShapes");
            if (Property("deepAccessoryShapes").boolValue) Help("deepAccessoryShapes.tip", MessageType.Warning);
            if (Property("allowMmdObfuscation").boolValue || !Property("renameDynamicBlendShapes").boolValue)
                Help("accessoryInactive", MessageType.Info);
            var avatar = ((AvatarBuildObfuscator)target).transform;
            for (int i = 0; i < entries.arraySize; i++)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    var entry = entries.GetArrayElementAtIndex(i);
                    var reference = entry.FindPropertyRelative("renderer");
                    var names = entry.FindPropertyRelative("names");
                    EditorGUI.BeginChangeCheck();
                    EditorGUILayout.PropertyField(reference, new GUIContent("Skinned Mesh Renderer"));
                    if (EditorGUI.EndChangeCheck()) names.ClearArray();
                    var renderer = reference.objectReferenceValue as SkinnedMeshRenderer;
                    if (GuardSettings.AccessoryTarget(avatar, renderer))
                        DrawShapeNames(renderer.sharedMesh, names);
                    else if (renderer) Help("accessoryProtected", MessageType.Info);
                    if (GUILayout.Button(InspectorLocalization.Text("removeAccessory", language)))
                    { entries.DeleteArrayElementAtIndex(i); break; }
                }
            }
            if (GUILayout.Button(InspectorLocalization.Text("addAccessory", language)))
            {
                int index = entries.arraySize;
                entries.InsertArrayElementAtIndex(index);
                var added = entries.GetArrayElementAtIndex(index);
                added.FindPropertyRelative("renderer").objectReferenceValue = null;
                added.FindPropertyRelative("names").ClearArray();
            }
        }

        private void DrawShapeNames(Mesh mesh, SerializedProperty names)
        {
            var selected = new HashSet<string>(System.StringComparer.Ordinal);
            for (int i = 0; i < names.arraySize; i++) selected.Add(names.GetArrayElementAtIndex(i).stringValue);
            var options = new List<string>();
            for (int i = 0; i < mesh.blendShapeCount; i++)
            {
                var name = mesh.GetBlendShapeName(i);
                if (GuardProcessor.MatchesCharacterRangeOnly(name)) options.Add(name);
            }
            if (options.Count == 0) Help("accessoryNoMatches");
            // A mesh may have changed. Keep missing selections visible and removable
            // without applying them to whatever now occupies the old index.
            foreach (var name in selected)
                if (mesh.GetBlendShapeIndex(name) < 0) options.Add(name);
            foreach (var name in options)
            {
                bool enabled = selected.Contains(name);
                var label = mesh.GetBlendShapeIndex(name) < 0 ? name + " " + InspectorLocalization.Text("accessoryMissing", language) : name;
                if (EditorGUILayout.ToggleLeft(label, enabled) == enabled) continue;
                if (enabled)
                {
                    for (int i = names.arraySize - 1; i >= 0; i--)
                        if (names.GetArrayElementAtIndex(i).stringValue == name) names.DeleteArrayElementAtIndex(i);
                }
                else
                {
                    int index = names.arraySize;
                    names.arraySize = index + 1;
                    names.GetArrayElementAtIndex(index).stringValue = name;
                }
            }
        }

        private void DrawSubtreeModes()
        {
            var entries = Property("subtreeModes");
            showSubtreeModes = EditorGUILayout.Foldout(showSubtreeModes,
                InspectorLocalization.Text("subtreeModes", language) + " (" + entries.arraySize + ")", true);
            if (!showSubtreeModes) return;
            Help("subtreeModes.tip");
            for (int i = 0; i < entries.arraySize; i++)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    var entry = entries.GetArrayElementAtIndex(i);
                    EditorGUILayout.PropertyField(entry.FindPropertyRelative("root"), InspectorLocalization.Content("subtreeRoot", language));
                    var selected = entry.FindPropertyRelative("mode");
                    selected.enumValueIndex = EditorGUILayout.Popup(InspectorLocalization.Text("mode", language), selected.enumValueIndex,
                        new[] { InspectorLocalization.Text("conservative", language), InspectorLocalization.Text("aggressive", language) });
                    if (GUILayout.Button(InspectorLocalization.Text("removeSubtreeMode", language)))
                    { entries.DeleteArrayElementAtIndex(i); break; }
                }
            }
            if (GUILayout.Button(InspectorLocalization.Text("addSubtreeMode", language)))
            {
                int index = entries.arraySize;
                entries.InsertArrayElementAtIndex(index);
                var added = entries.GetArrayElementAtIndex(index);
                added.FindPropertyRelative("root").objectReferenceValue = null;
                added.FindPropertyRelative("mode").enumValueIndex = Property("mode").enumValueIndex;
            }
        }
    }
}
