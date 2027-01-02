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
        // The simulated SDK pass is confined to this test assembly. It never invokes
        // upload, reads login state or changes the SDK's active build mode.
        private static GuardProcessor SimulateSdkFinish(GameObject root, bool publish, Func<string> account)
        {
            var pending = (Dictionary<int, GuardProcessor>)typeof(BuildAuditCompletion)
                .GetField("pending", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            int key = root.GetInstanceID();
            var processor = pending[key];
            pending.Remove(key);
            typeof(GuardProcessor).GetMethod("FinishSdkPass", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(processor, new object[] { publish, account });
            return processor;
        }

        public static string RunDelivery(string output)
        {
            results = new Results();
            foreach (string mode in new[] { "disabled", "local", "unknown", "empty-creator", "empty-account", "unavailable",
                "independent", "notice", "fingerprint", "both", "holder", "no-assets", "late", "audit" })
                Run("Delivery scope and source isolation: " + mode, () => DeliveryScope(mode));
            Run("An account switch changes only the next build", DeliverySwitch);
            Run("A preset cannot opt into publication or overwrite creator information", DeliveryPreset);
            Run("Separate partial hierarchy entries must not become a complete mark", DeliveryPartial);
            Run("Conflicting material and hierarchy values remain visible", DeliveryConflict);
            Run("Duplicate and noncanonical delivery labels cannot form a clean pair", DeliveryMalformed);
            Run("Final delivery readback detects lost labels without persisting identities", DeliveryReadback);
            Run("Delivery values cannot become rich text or stale panel results", DeliveryPanel);
            Run("A direct SDK request cannot authorize a local build", DeliveryLocalRequest);
            Run("Preflight uses exact public prefixes and detects detached or stale avatar IDs", PreflightNames);
            Run("Preflight notices reflect pending edits without disclosing hidden fields", PreflightNotice);
            Run("Preflight distinguishes effective MMD options", PreflightMmd);
            Run("Preflight checks creator selection before requesting a nickname", PreflightCreator);
            Run("Synthetic SDK states explain missing and sanitized names", PreflightSdk);
            Run("Nickname review stays local and survives sign-out without storing names", PreflightReview);
            foreach (InspectorLanguage language in Enum.GetValues(typeof(InspectorLanguage)))
                Run("Delivery preflight translations " + language, () => PreflightText(language));
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var json = JsonUtility.ToJson(results, true);
            File.WriteAllText(output, json);
            return json;
        }

        private static void DeliveryScope(string mode)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            Check(!marker.embedDeliveryWatermark, "Delivery must be opt-in");
            marker.embedDeliveryWatermark = mode != "disabled";
            marker.embedOwnershipNotice = mode == "notice" || mode == "both";
            marker.embedBuildFingerprint = mode == "fingerprint" || mode == "both";
            marker.deliveryCreator = mode == "empty-creator" ? " \t " : "A%2F/制作者\\🌸";
            marker.useRightsHolderForDelivery = mode == "holder";
            marker.rightsHolder = "Holder";
            marker.auditBuild = mode == "audit";
            marker.renameAssets = mode != "no-assets";
            var renderer = Renderer(root, "Body", Mesh());
            var source = Track(new Material(Shader.Find("Unlit/Color")));
            renderer.sharedMaterial = source;
            string original = EditorJsonUtility.ToJson(source);
            var report = Process(root);
            string component = EditorJsonUtility.ToJson(marker);
            Check(!BuildMetadataInspection.Inspect(root).delivery.Found, "NDMF-only pass embedded account");
            Material late = null;
            if (mode == "late")
            {
                late = Track(new Material(source));
                renderer.sharedMaterial = late;
            }
            int reads = 0;
            const string nickname = "Synthetic_User_名";
            if (mode == "unknown")
                Check(new BuildAuditCompletion().OnPreprocessAvatar(root), "SDK completion failed");
            else SimulateSdkFinish(root, mode != "local", () => {
                reads++;
                if (mode == "unavailable") throw new InvalidOperationException("Synthetic exception");
                return mode == "empty-account" ? " " : nickname;
            });
            bool expectedRead = mode != "local" && mode != "disabled" && mode != "empty-creator" && mode != "unknown";
            Check(reads == (expectedRead ? 1 : 0), "Unexpected account access");
            bool expect = expectedRead && mode != "empty-account" && mode != "unavailable";
            var metadata = BuildMetadataInspection.Inspect(root, null, false);
            var result = metadata.delivery;
            Check(result.Found == expect && !result.Incomplete && !result.Conflict, "Incorrect write decision");
            Check(metadata.hierarchyNotices == (marker.embedOwnershipNotice ? 3 : 0) &&
                metadata.hierarchyFingerprints == (marker.embedBuildFingerprint ? 1 : 0), "Unrelated metadata changed");
            if (expect)
            {
                Check(report.MetadataCheck?.DeliveryWritten == true && report.MetadataCheck.DeliveryHierarchyPairs == 1 &&
                    report.MetadataCheck.ExpectedDeliveryMaterials == result.Materials &&
                    report.MetadataCheck.DeliveryMaterialPairs == result.Materials && report.MetadataMismatches == 0,
                    "Post-save delivery verification failed");
                Check(result.Containers == 1 && result.Accounts.Single() == nickname &&
                    result.Creators.Single() == (mode == "holder" ? marker.rightsHolder : marker.deliveryCreator), "Delivery pair changed");
                Check(result.Materials == (marker.renameAssets ? 1 : 0), "Unexpected material tags");
                var userNode = root.GetComponentsInChildren<Transform>(true)
                    .Single(t => t.name.StartsWith(DeliveryInspection.AccountPrefix, StringComparison.Ordinal));
                Check(userNode.parent.parent == root.transform, "Account node is not nested");
                if (marker.embedOwnershipNotice || marker.embedBuildFingerprint)
                    Check(userNode.parent.childCount == 2 + metadata.hierarchyNotices + metadata.hierarchyFingerprints +
                        (marker.embedOwnershipNotice ? 1 : 0), "Did not reuse metadata container");
            }
            Check(original == EditorJsonUtility.ToJson(source) && (late == null || late.GetTag(DeliveryInspection.AccountTag, false, "") == ""),
                "Source material modified");
            if (!marker.renameAssets) Check(renderer.sharedMaterial == source, "Watermark forced a material copy");
            Check(component == EditorJsonUtility.ToJson(marker), "Delivery changed source settings");
            Check(!JsonUtility.ToJson(metadata).Contains(nickname) && !JsonUtility.ToJson(report).Contains(nickname),
                "Transient account serialized");
            if (marker.auditBuild)
                Check(!File.ReadAllText(Path.Combine(BuildMetadataInspection.ReportsFolder, "latest.json")).Contains(nickname),
                    "Account leaked to disk report");
        }

        private static void DeliverySwitch()
        {
            string current = "First";
            var roots = new[] { Root(), Root() };
            foreach (var root in roots)
            {
                var marker = root.GetComponent<AvatarBuildObfuscator>();
                marker.embedDeliveryWatermark = true;
                marker.deliveryCreator = "Creator";
                Process(root);
                if (root == roots[1]) current = "Second";
                SimulateSdkFinish(root, true, () => current);
            }
            Check(BuildMetadataInspection.Inspect(roots[0]).delivery.Accounts.Single() == "First" &&
                BuildMetadataInspection.Inspect(roots[1]).delivery.Accounts.Single() == "Second", "Stale account");
        }

        private static void DeliveryPreset()
        {
            var from = Root().GetComponent<AvatarBuildObfuscator>();
            from.embedDeliveryWatermark = from.useRightsHolderForDelivery = true;
            from.deliveryCreator = "PrivateCreator";
            var preset = Track(ScriptableObject.CreateInstance<ObfuscationPreset>());
            preset.Capture(from);
            Check(!EditorJsonUtility.ToJson(preset).Contains("PrivateCreator") &&
                !preset.options.Any(o => o.property == "embedDeliveryWatermark"), "Preset included delivery state");
            preset.options.Add(new ObfuscationPreset.Option { property = "embedDeliveryWatermark", enabled = true });
            var target = Root().GetComponent<AvatarBuildObfuscator>();
            target.deliveryCreator = "Keep";
            preset.Apply(target);
            Check(!target.embedDeliveryWatermark && !target.useRightsHolderForDelivery && target.deliveryCreator == "Keep", "Preset changed delivery");
        }

        private static void DeliveryPartial()
        {
            var root = Root();
            foreach (string name in new[] { DeliveryInspection.AccountPrefix + "One", DeliveryInspection.CreatorPrefix + "Two" })
            {
                var container = new GameObject("Container");
                container.transform.SetParent(root.transform);
                new GameObject(name).transform.SetParent(container.transform);
            }
            var result = BuildMetadataInspection.Inspect(root).delivery;
            Check(result.Containers == 2 && result.Incomplete && !result.Conflict, "Partial records combined");
        }

        private static void DeliveryConflict()
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.embedDeliveryWatermark = true;
            marker.deliveryCreator = "Creator";
            var renderer = Renderer(root, "Body", Mesh());
            renderer.sharedMaterial = Track(new Material(Shader.Find("Unlit/Color")));
            Process(root);
            SimulateSdkFinish(root, true, () => "Original");
            renderer.sharedMaterial.SetOverrideTag(DeliveryInspection.AccountTag, "Other");
            var data = BuildMetadataInspection.Inspect(root).delivery;
            Check(data.Conflict && data.CrossChannelConflict && data.Accounts.Count() == 2 && !data.Incomplete,
                "Conflict not detected");
            renderer.sharedMaterial.SetOverrideTag(DeliveryInspection.CreatorTag, "");
            Check(BuildMetadataInspection.Inspect(root).delivery.Incomplete, "Partial tag not detected");
        }

        private static void DeliveryMalformed()
        {
            var root = Root();
            var parent = new GameObject("Labels").transform;
            parent.SetParent(root.transform);
            new GameObject(DeliveryInspection.CreatorPrefix + "Creator").transform.SetParent(parent);
            var account = new GameObject("Label").transform;
            account.SetParent(parent);
            foreach (string raw in new[] { "ABO_UPLOAD_ACCOUNT:", DeliveryInspection.AccountPrefix + "%2f",
                DeliveryInspection.AccountPrefix + "unescaped/path", DeliveryInspection.AccountPrefix + "a\u202Eb",
                DeliveryInspection.AccountPrefix + new string('x', 129) })
            {
                account.name = raw;
                var mark = BuildMetadataInspection.Inspect(root, null, false).delivery;
                Check(mark.Found && mark.Incomplete && mark.Malformed > 0 && mark.HierarchyPairs == 0 &&
                    !mark.Accounts.Any(), "Malformed hierarchy value accepted");
            }
            account.name = DeliveryInspection.AccountPrefix + "A%2FB";
            new GameObject(account.name).transform.SetParent(parent);
            var duplicate = BuildMetadataInspection.Inspect(root, null, false).delivery;
            Check(duplicate.Duplicate && duplicate.Incomplete && !duplicate.Conflict &&
                duplicate.HierarchyPairs == 0 && duplicate.Accounts.Single() == "A/B",
                "An exact duplicate label was deduplicated into a valid pair");
        }

        private static void DeliveryReadback()
        {
            const string creator = "SyntheticCreator_private", account = "SyntheticAccount_private";
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.embedDeliveryWatermark = marker.auditBuild = marker.renameAssets = true;
            marker.deliveryCreator = creator;
            var renderer = Renderer(root, "Body", Mesh());
            renderer.sharedMaterial = Track(new Material(Shader.Find("Unlit/Color")));
            var report = Process(root);
            Check(!report.MetadataCheck.DeliveryWritten, "NDMF reported an upload");
            var processor = SimulateSdkFinish(root, true, () => account);
            string latest = Path.Combine(BuildMetadataInspection.ReportsFolder, "latest.json");
            var check = JsonUtility.FromJson<GuardReport>(File.ReadAllText(latest)).MetadataCheck;
            Check(check.Version == 1 && check.DeliveryWritten && check.DeliveryHierarchyPairs == 1 &&
                check.DeliveryMaterialPairs == 1 && check.Issues == 0, "Final stage did not verify both channels");
            var labels = root.GetComponentsInChildren<Transform>(true).Where(t =>
                t.name.StartsWith(DeliveryInspection.AccountPrefix, StringComparison.Ordinal) ||
                t.name.StartsWith(DeliveryInspection.CreatorPrefix, StringComparison.Ordinal)).ToArray();
            var injected = new GameObject(DeliveryInspection.AccountPrefix + "InjectedAccount_private");
            injected.transform.SetParent(labels[0].parent);
            new GameObject("Nested").transform.SetParent(injected.transform);
            var copy = renderer.sharedMaterial;
            copy.SetOverrideTag(DeliveryInspection.AccountTag, "ForeignAccount_private");
            processor.AuditOutput("sdk-preprocess");
            Check(report.MetadataCheck.CrossChannelConflict && report.MetadataCheck.DuplicateDelivery &&
                report.MetadataMismatches > 0 && !File.ReadAllText(latest).Contains("_private") &&
                !JsonUtility.ToJson(report).Contains("_private"), "Delivery conflict was hidden or private names leaked");
            UnityEngine.Object.DestroyImmediate(injected);
            foreach (var t in labels) UnityEngine.Object.DestroyImmediate(t.gameObject);
            copy.SetOverrideTag(DeliveryInspection.CreatorTag, "");
            copy.SetOverrideTag(DeliveryInspection.AccountTag, "");
            processor.AuditOutput("sdk-preprocess");
            check = report.MetadataCheck;
            Check(check.DeliveryWritten && check.IncompleteDelivery && check.DeliveryHierarchyPairs == 0 &&
                check.DeliveryMaterialPairs == 0 && check.MissingDeliveryMaterials == 1 &&
                report.MetadataMismatches > 0 && !check.DuplicateDelivery && !check.DeliveryConflict,
                "All labels vanished but readback stayed clean or reused stale flags");
        }

        private static void DeliveryPanel()
        {
            var audited = Root();
            var marker = audited.GetComponent<AvatarBuildObfuscator>();
            marker.randomizeEachBuild = marker.auditBuild = marker.embedBuildFingerprint = true;
            string id = Process(audited).BuildFingerprint;
            var root = Root();
            var material = Track(new Material(Shader.Find("Unlit/Color")));
            material.SetOverrideTag(DeliveryInspection.CreatorTag, "<b>Name</b>");
            material.SetOverrideTag(DeliveryInspection.AccountTag, "SyntheticAccount");
            Renderer(root, "Body", Mesh()).sharedMaterial = material;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var window = Track(ScriptableObject.CreateInstance<BuildReportWindow>());
            window.Show();
            var type = window.GetType();
            foreach (InspectorLanguage language in Enum.GetValues(typeof(InspectorLanguage)))
            {
                type.GetField("language", flags).SetValue(window, language);
                window.CreateGUI();
                var selector = UnityEngine.UIElements.UQueryExtensions.Q<UnityEditor.UIElements.ObjectField>(
                    window.rootVisualElement, "delivery-target");
                selector.value = root;
                type.GetMethod("InspectMetadata", flags).Invoke(window, null);
                var status = (UnityEngine.UIElements.Label)type.GetField("metadataStatus", flags).GetValue(window);
                Check(!status.enableRichText && status.text.Contains("SyntheticAccount") && status.text.Contains("<b>Name</b>"),
                    "Panel did not render plain text: " + status.text);
                selector.value = null;
                Check(!status.text.Contains("SyntheticAccount"), "Stale account in panel");
                var input = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.TextField>(
                    window.rootVisualElement, "fingerprint-input");
                var remove = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(
                    window.rootVisualElement, "remove-history");
                selector.value = audited;
                type.GetMethod("InspectMetadata", flags).Invoke(window, null);
                Check(input.value == id && remove.enabledSelf && UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(
                    window.rootVisualElement, "metadata-readback") != null, "Model lookup did not open its report");
                selector.value = null;
                Check(string.IsNullOrEmpty(input.value), "Stale model fingerprint in panel");
                input.value = id.Substring(1);
                type.GetMethod("LookupFingerprint", flags).Invoke(window, null);
                Check(!remove.enabledSelf && type.GetField("report", flags).GetValue(window) == null,
                    "Partial ID retained a removable report");
                input.value = id;
                type.GetMethod("LookupFingerprint", flags).Invoke(window, null);
                Check(remove.enabledSelf && ((GuardReport)type.GetField("report", flags).GetValue(window)).BuildFingerprint == id,
                    "Explicit local lookup did not open the exact ID");
            }
            window.Close();
        }

        private const BindingFlags PreflightMember = BindingFlags.Instance | BindingFlags.NonPublic;
        private static Type PreflightType => typeof(DeliveryBuildRequest).Assembly
            .GetType("AvatarTools.Obfuscation.Editor.DeliveryPreflight", true);
        private static object Preflight(SerializedObject settings) => Activator.CreateInstance(
            PreflightType, PreflightMember, null, new object[] { settings }, null);
        private static T PreflightValue<T>(object result, string name) =>
            (T)PreflightType.GetField(name, PreflightMember).GetValue(result);
        private static bool PreflightWarns(object result, string key) =>
            PreflightValue<List<string>>(result, "Warnings").Contains(key);

        private static void PreflightNames()
        {
            var root = Root();
            var pipeline = root.AddComponent<VRC.Core.PipelineManager>();
            const string id = "avtr_12345678-1234-1234-1234-123456789abc";
            pipeline.blueprintId = id;
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            string before = EditorJsonUtility.ToJson(marker);
            using (var settings = new SerializedObject(marker))
            {
                var input = settings.FindProperty("userName");
                input.stringValue = id;
                var preview = Preflight(settings);
                Check(PreflightWarns(preview, "preflightAvatarId") &&
                    PreflightValue<string>(preview, "Prefix") == new UsernameNameGenerator(id).PublicLabel, "Wrong public ID preview");
                pipeline.blueprintId = id.Substring(0, id.Length - 1) + "f";
                Check(PreflightWarns(Preflight(settings), "preflightStaleId"), "Compared only the visible ID prefix");
                pipeline.blueprintId = "";
                Check(PreflightWarns(Preflight(settings), "preflightDetached"), "Missing ID not detected");
                foreach (var value in new[] { "///", "cafe\u0301/a", new string('人', 33) })
                {
                    input.stringValue = value;
                    preview = Preflight(settings);
                    Check(PreflightWarns(preview, "preflightAdjusted") &&
                        PreflightValue<string>(preview, "Prefix") == new UsernameNameGenerator(value).PublicLabel, "Preview differs from generated name");
                }
                input.stringValue = " ";
                Check(PreflightValue<string>(Preflight(settings), "Prefix") == "", "Invented an empty username");
            }
            Check(before == EditorJsonUtility.ToJson(marker) && pipeline.blueprintId == "", "Preflight applied pending edits or rebound an ID");
        }

        private static void PreflightNotice()
        {
            var marker = Root().GetComponent<AvatarBuildObfuscator>();
            marker.userName = "Alias";
            marker.rightsHolder = "SyntheticHolder";
            marker.rightsContact = "SyntheticContact";
            marker.usageRestrictions = "SyntheticTerms";
            string before = EditorJsonUtility.ToJson(marker);
            using (var settings = new SerializedObject(marker))
            {
                var preview = Preflight(settings);
                Check(!PreflightValue<bool>(preview, "Holder") && !PreflightValue<bool>(preview, "Contact") &&
                    !PreflightValue<bool>(preview, "Terms") && PreflightValue<List<string>>(preview, "Warnings").Count == 0,
                    "Disabled notice produced a disclosure warning");
                settings.FindProperty("embedOwnershipNotice").boolValue = true;
                settings.FindProperty("embedBuildFingerprint").boolValue = true;
                foreach (var field in new[] { "rightsContact", "usageRestrictions" })
                {
                    preview = Preflight(settings);
                    Check(PreflightWarns(preview, "preflightDisclosure") && PreflightValue<bool>(preview, "Holder") &&
                        PreflightValue<bool>(preview, "Terms") && PreflightValue<bool>(preview, "Contact") == (field == "rightsContact"),
                        "Incorrect notice fields");
                    string summary = (string)PreflightType.GetMethod("Summary", PreflightMember)
                        .Invoke(preview, new object[] { InspectorLanguage.English });
                    Check(!summary.Contains("Synthetic") && summary.Contains("Alias") && summary.Contains("repeatable"),
                        "Summary leaked values or lost prefix or fingerprint state");
                    settings.FindProperty(field).stringValue = " \t ";
                }
                Check(!PreflightWarns(Preflight(settings), "preflightDisclosure"), "Whitespace triggered disclosure");
                settings.FindProperty("rightsContact").stringValue = "OnlyContact";
                Check(PreflightWarns(Preflight(settings), "preflightDisclosure"), "Missing contact-only warning");
            }
            Check(before == EditorJsonUtility.ToJson(marker), "Notice preview changed component settings");
        }

        private static void PreflightMmd()
        {
            using (var settings = new SerializedObject(Root().GetComponent<AvatarBuildObfuscator>()))
            {
                settings.FindProperty("renameMmdObjectNames").boolValue = true;
                settings.FindProperty("renameGameObjects").boolValue = false;
                Check(PreflightValue<string>(Preflight(settings), "MmdRisk") == null, "Inactive path risk");
                settings.FindProperty("renameGameObjects").boolValue = true;
                Check(PreflightValue<string>(Preflight(settings), "MmdRisk") == "renameMmdObjectNames", "Path risk hidden");
                settings.FindProperty("allowMmdObfuscation").boolValue = true;
                Check(PreflightValue<string>(Preflight(settings), "MmdRisk") == "allowMmdObfuscation", "Full MMD risk hidden");
            }
        }

        private static void PreflightCreator()
        {
            bool CanRead(object result, bool open = true, bool play = false) =>
                (bool)PreflightType.GetMethod("CanPreview", PreflightMember).Invoke(result, new object[] { open, play });
            using (var settings = new SerializedObject(Root().GetComponent<AvatarBuildObfuscator>()))
            {
                Check(!CanRead(Preflight(settings)), "Watermark off requested account");
                settings.FindProperty("embedDeliveryWatermark").boolValue = true;
                settings.FindProperty("deliveryCreator").stringValue = "\u202E\t";
                var empty = Preflight(settings);
                Check(!CanRead(empty) && PreflightWarns(empty, "preflightNoCreator"), "Empty creator requested account");
                settings.FindProperty("deliveryCreator").stringValue = new string('C', 127) + "🌸";
                var adjusted = Preflight(settings);
                Check(CanRead(adjusted) && !CanRead(adjusted, false) && !CanRead(adjusted, true, true) &&
                    PreflightWarns(adjusted, "preflightCreatorAdjusted") && PreflightValue<string>(adjusted, "Creator").Length == 127,
                    "Creator cleaning or SDK preview isolation failed");
                settings.FindProperty("useRightsHolderForDelivery").boolValue = true;
                var missing = Preflight(settings);
                Check(!CanRead(missing) && PreflightWarns(missing, "preflightNoHolder"), "Stale independent creator selected");
                settings.FindProperty("rightsHolder").stringValue = "Holder";
                Check(PreflightValue<string>(Preflight(settings), "Creator") == "Holder", "Holder ignored when notice was off");
            }
        }

        private sealed class SyntheticSdkUser
        {
            public static bool IsLoggedIn { get; set; }
            public static SyntheticSdkUser CurrentUser { get; set; }
            public string displayName { get; set; }
        }

        private static void PreflightSdk()
        {
            var read = typeof(DeliveryBuildRequest).GetMethod("ReadPublicName", BindingFlags.NonPublic | BindingFlags.Static);
            void Verify(string expected, string reason, Func<Type> api = null)
            {
                Func<Type> fake = () => typeof(SyntheticSdkUser);
                var args = new object[] { api ?? fake, null };
                Check((string)read.Invoke(null, args) == expected && (string)args[1] == reason, "Synthetic SDK status mismatch");
            }
            try
            {
                Verify("", "deliveryUnavailable", () => null);
                Verify("", "deliveryUnavailable", () => throw new InvalidOperationException("Synthetic SDK failure"));
                Verify("", "deliverySignedOut");
                SyntheticSdkUser.IsLoggedIn = true;
                Verify("", "deliveryUnavailable");
                SyntheticSdkUser.CurrentUser = new SyntheticSdkUser { displayName = "\u202E " };
                Verify("", "deliveryEmptyName");
                SyntheticSdkUser.CurrentUser.displayName = " A\u202E";
                Verify("A", "deliveryAdjustedName");
                SyntheticSdkUser.CurrentUser.displayName = "Synthetic";
                Verify("Synthetic", null);
            }
            finally { SyntheticSdkUser.CurrentUser = null; SyntheticSdkUser.IsLoggedIn = false; }
        }

        private static void PreflightReview()
        {
            var type = PreflightType.GetNestedType("NameReview", BindingFlags.NonPublic);
            var state = Activator.CreateInstance(type, true);
            bool Observe(string name, bool repaint = true)
            {
                type.GetMethod("Observe", PreflightMember).Invoke(state, new object[] { name, repaint });
                return (bool)type.GetProperty("Changed", PreflightMember).GetValue(state);
            }
            void Acknowledge(string name) => type.GetMethod("Acknowledge", PreflightMember).Invoke(state, new object[] { name });
            Check(!Observe("First") && !Observe("") && Observe("Second") && Observe("Second"), "Missed nickname change");
            Check(Observe("Third", false), "Missed account switch before click");
            Acknowledge("Third");
            Check(Observe("Third"), "Accepted an unseen nickname");
            Acknowledge("Third");
            Check(!Observe("Third") && Observe("First"), "Review was not limited to the displayed nickname");
            type.GetMethod("Reset", PreflightMember).Invoke(state, null);
            Check(!Observe("Second") && type.GetFields(PreflightMember | BindingFlags.Public)
                .All(field => field.FieldType != typeof(string)), "Inspector retained a name across resets");
        }

        private static void PreflightText(InspectorLanguage language)
        {
            var type = typeof(DeliveryBuildRequest).Assembly.GetType("AvatarTools.Obfuscation.Editor.InspectorLocalization");
            var text = type.GetMethod("Text", BindingFlags.NonPublic | BindingFlags.Static);
            foreach (var key in new[] { "deliveryTitle", "preflightPrefix", "preflightOn", "preflightOff", "preflightRepeatable",
                "preflightRisk", "preflightInvalidName", "preflightAdjusted", "preflightAvatarId", "preflightDetached", "preflightStaleId",
                "preflightDisclosure", "preflightNoCreator", "preflightNoHolder", "preflightCreatorAdjusted", "preflightPaused",
                "preflightNameChanged", "preflightAcknowledge", "deliveryUnavailable", "deliverySignedOut", "deliveryEmptyName", "deliveryAdjustedName" })
            {
                string value = (string)text.Invoke(null, new object[] { key, language });
                Check(!string.IsNullOrWhiteSpace(value) && value != key, key);
            }
        }

        private static void DeliveryLocalRequest()
        {
            var callback = new DeliveryBuildRequest();
            Check(callback.OnBuildRequested(VRC.SDKBase.Editor.BuildPipeline.VRCSDKRequestedBuildType.Avatar),
                "SDK build was blocked");
            Check(!(bool)typeof(DeliveryBuildRequest).GetMethod("Take", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, null), "Unverified local build authorized");
        }
    }
}
