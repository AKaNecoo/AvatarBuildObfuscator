// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDKBase.Editor.BuildPipeline;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    [Serializable] public sealed class AuditEntry
    {
        public string category, type, name, path, reason, sourceGlobalId;
    }

    internal static class RetentionReason
    {
        public const string HumanDisabled = "Humanoid path with bone renaming off";
        public const string SkinDisabled = "Skinning path with bone renaming off";
        public const string RigAmbiguity = "Ambiguous rig name or ancestor";
        public const string ObjectDuplicate = "Duplicate hierarchy path or related subtree";
        public const string ReservedPath = "Reserved name or path separator";
        public const string StringPath = "Name or path used by a serialized string or event";
        public const string GenericRig = "Generic or invalid Avatar hierarchy";
        public const string RigFallback = "Humanoid preflight retained the full hierarchy";
        public const string HumanFallback = "Original Avatar human bone path";
        public const string SkinFallback = "Original Avatar skinning path";
        public const string DescriptionFallback = "Original Avatar skeleton description path";
        public const string MmdPath = "MMD object path";
        public const string MmdTable = "Conservative MMD shape table";
        public const string MmdName = "MMD-compatible shape name";
        public const string CharacterRange = "MMD precaution based on character range";
        public const string AccessorySafety = "Accessory with facial, protected or unresolved references";
        public const string ManualShape = "Explicitly preserved shape";
        public const string ExcludedRenderer = "Renderer excluded from shape processing";
        public const string ManualObject = "Explicit preserved subtree or ancestor";
        public const string Unknown = "Conservative unknown-driver preservation";
        public const string MeshSwap = "Animated mesh swap";
        public const string IndexedWeights = "Animation addresses shape weights by index";
        public const string DuplicatePath = "Ambiguous renderer path";
        public const string Proxy = "SDK proxy animation binding";
        public const string Crunch = "Crunch texture without a verified independent copy";
        public const string MobileTexture = "No verified texture copy for the mobile target";
        public const string ChangedAfterRename = "Name changed after ABO assignment";
        public const string Disabled = "Shape renaming disabled";
        public const string Layout = "Unsupported shape layout or processing fallback";
    }

    public sealed partial class GuardProcessor
    {
        public const string NoticeTag = "ABO.AuthorizationNotice", FingerprintTag = "ABO.BuildFingerprint";
        private readonly HashSet<int> sourceAssets = new HashSet<int>();
        private readonly HashSet<Transform> auditInputObjects = new HashSet<Transform>();
        private readonly Dictionary<Object, string> assignedAssetNames = new Dictionary<Object, string>();
        private readonly HashSet<GameObject> metadataObjects = new HashSet<GameObject>();
        private string historyFileName;
        private bool deliveryWritten;
        private Transform metadataContainer;
        private Transform MetadataContainer()
        {
            if (metadataContainer == null || metadataContainer.parent != root.transform)
                metadataContainer = AddMetadataObject(NewName(), root.transform).transform;
            return metadataContainer;
        }
        // Record the first protection rule at planning time. Names, object paths
        // and even parent links may already have changed by SDK completion.
        private readonly Dictionary<Transform, string> hierarchyRetention = new Dictionary<Transform, string>();
        private readonly Dictionary<SkinnedMeshRenderer, string> preservedShapeTables =
            new Dictionary<SkinnedMeshRenderer, string>();

        private string ShapeRetentionReason(SkinnedMeshRenderer renderer, string name)
        {
            if (!settings.RenameShapes) return RetentionReason.Disabled;
            if (preservedShapeTables.TryGetValue(renderer, out var reason)) return reason;
            if (settings.PreserveShapes.Contains(name)) return RetentionReason.ManualShape;
            if (fixedShapeNames.TryGetValue(renderer, out var fixedNames) && fixedNames.Contains(name))
                return RetentionReason.Proxy;
            if ((mmdRenderers.Contains(renderer) || settings.ModeFor(renderer) == ProtectionMode.Conservative) &&
                CompatibilityShape(name)) return MatchesCharacterRangeOnly(name) ? RetentionReason.CharacterRange : RetentionReason.MmdName;
            return RetentionReason.Layout;
        }

        private void CaptureAuditSources() => CaptureAuditSources(CaptureResourceStage("input"));

        private Object[] CaptureAuditSnapshot(string stage)
        {
            if (!settings.AuditBuild) return null;
            Object[] assets = null;
            TimeStage(stage, () =>
            {
                assets = CaptureResourceStage(stage == "source-audit" ? "input" : "sdk-input");
                CaptureAuditSources(assets);
            });
            return assets;
        }

        private void CaptureAuditSources(IEnumerable<Object> assets)
        {
            foreach (var asset in assets)
                if (!(asset is Component) && !owned.Contains(asset) && !sourceAssets.Contains(asset.GetInstanceID()) &&
                    EditorUtility.IsPersistent(asset) && !GeneratedPath(AssetDatabase.GetAssetPath(asset)))
                    sourceAssets.Add(asset.GetInstanceID());
        }

        private static bool GeneratedPath(string path) => path.StartsWith("Packages/nadena.dev.ndmf/__Generated/", StringComparison.Ordinal) ||
            path.StartsWith("Packages/com.vrcfury.temp/", StringComparison.Ordinal);

        private string BuildNotice() => OwnershipNotice.Create(settings.RightsHolder, settings.RightsContact,
            names.PublicLabel, settings.UsageRestrictions, settings.EmbedFingerprint ? report.BuildFingerprint : "");

        private void EmbedBuildMetadata(bool includeHierarchy = true)
        {
            if (!settings.EmbedNotice && !settings.EmbedFingerprint) return;
            string fingerprint = settings.EmbedFingerprint ? report.BuildFingerprint : "";
            string notice = settings.EmbedNotice ? BuildNotice() : "";
            // Every material in this set is independently owned. Tags are data, not shader instructions.
            foreach (var material in owned.OfType<Material>())
            {
                if (settings.EmbedNotice && material.GetTag(NoticeTag, false, "") != notice) material.SetOverrideTag(NoticeTag, notice);
                if (settings.EmbedFingerprint && material.GetTag(FingerprintTag, false, "") != fingerprint) material.SetOverrideTag(FingerprintTag, fingerprint);
            }
            if (!includeHierarchy) return;
            // Keep the readable notices out of the avatar's immediate child list.
            // This ordinary, independently named subtree contains no functional bindings.
            var container = MetadataContainer();
            if (settings.EmbedNotice)
            {
                AddMetadataObject("AUTHORIZATION_NOTICE: " + OwnershipNotice.English, container);
                AddMetadataObject(OwnershipNotice.Chinese, container);
                AddMetadataObject(OwnershipNotice.Japanese, container);
                if (!string.IsNullOrWhiteSpace(settings.RightsHolder))
                    AddMetadataObject("DECLARED_RIGHTS_HOLDER: " + SafeMetadataName(settings.RightsHolder), container);
            }
            if (settings.EmbedFingerprint) AddMetadataObject("BUILD_FINGERPRINT_" + fingerprint, container);
        }

        // Runs only at SDK completion. Keep the account in that pass, never in
        // GuardSettings, the pending processor registry or the JSON report.
        private bool EmbedDelivery(bool publish, Func<string> readDisplayName, out string expectedAccount)
        {
            expectedAccount = null;
            if (!settings.EmbedDelivery || !publish) return false;
            string creator = DeliveryInspection.Clean(settings.DeliveryCreator);
            if (creator.Length == 0)
            {
                Debug.LogWarning("[Avatar Build Obfuscator] Delivery watermark skipped. Enter a creator name.");
                return false;
            }
            string account;
            try { account = DeliveryInspection.Clean(readDisplayName()); }
            catch (Exception) { account = ""; }
            if (account.Length == 0)
            {
                Debug.LogWarning("[Avatar Build Obfuscator] Delivery watermark skipped. SDK display name unavailable.");
                return false;
            }

            var container = MetadataContainer();
            AddMetadataObject(DeliveryInspection.CreatorPrefix + DeliveryInspection.Encode(creator), container);
            AddMetadataObject(DeliveryInspection.AccountPrefix + DeliveryInspection.Encode(account), container);
            foreach (var material in owned.OfType<Material>())
            {
                if (material == null || material.shader == null) continue;
                material.SetOverrideTag(DeliveryInspection.CreatorTag, creator);
                material.SetOverrideTag(DeliveryInspection.AccountTag, account);
                if (EditorUtility.IsPersistent(material)) EditorUtility.SetDirty(material);
            }
            expectedAccount = account;
            return true;
        }

        private static string SafeMetadataName(string value) => OwnershipNotice.Clean(value, 128).Replace('/', '_').Replace('\\', '_');
        private GameObject AddMetadataObject(string value, Transform parent)
        {
            var child = new GameObject(value);
            child.transform.SetParent(parent, false);
            metadataObjects.Add(child);
            return child;
        }

        public void AuditOutput(string stage) => WriteAuditReport(stage, null);

        private void WriteAuditReport(string stage, string expectedAccount)
        {
            if (root == null) return;
            TimeStage(stage == "sdk-preprocess" ? "sdk-output-audit" : "output-audit", () => CollectOutputAudit(stage, expectedAccount));
            try
            {
                string folder = BuildMetadataInspection.ReportsFolder;
                Directory.CreateDirectory(folder);
                string json = JsonUtility.ToJson(report, true);
                // Deterministic names also produce a repeatable public fingerprint.
                // The two stages of this build share a file, separate builds do not.
                if (historyFileName == null)
                    historyFileName = report.BuildFingerprint + (report.Randomized ? "" : "-" + Guid.NewGuid().ToString("N")) + ".json";
                File.WriteAllText(Path.Combine(folder, "latest.json"), json);
                File.WriteAllText(Path.Combine(folder, historyFileName), json);
                foreach (var old in BuildMetadataInspection.ReportHistory().OrderByDescending(f => f.LastWriteTimeUtc).Skip(12))
                    if (BuildMetadataInspection.TryReadReport(old, out var history))
                        BuildMetadataInspection.TryRemoveHistory(old, history);
            }
            catch (Exception e) { Debug.LogWarning("[Avatar Build Obfuscator] Local audit could not be written: " + e.Message); }
        }

        private void ReadBackMetadata(IEnumerable<Material> materials, string expectedAccount)
        {
            var metadata = BuildMetadataInspection.InspectCore(root, materials, false, owned,
                settings.EmbedFingerprint ? report.BuildFingerprint : null,
                settings.EmbedNotice ? BuildNotice() : null, deliveryWritten);
            var check = metadata.readback;
            if (deliveryWritten)
            {
                string creator = DeliveryInspection.Clean(settings.DeliveryCreator);
                if (metadata.delivery.Creators.Any(value => value != creator) ||
                    (expectedAccount != null && metadata.delivery.Accounts.Any(value => value != expectedAccount)))
                    check.DeliveryConflict = true;
                if (metadataContainer == null || metadataContainer.parent != root.transform)
                    check.IncompleteDelivery = true;
            }
            if (metadata.fingerprints.Any(id => id != report.BuildFingerprint)) check.FingerprintConflict = true;
            report.MetadataCheck = check;
            report.NoticeMaterials = metadata.noticeMaterials;
            report.FingerprintMaterials = metadata.fingerprintMaterials;
            report.MetadataMismatches = check.Issues;
        }

        private void CollectOutputAudit(string stage, string expectedAccount)
        {
            var outputAssets = CaptureResourceStage(stage == "sdk-preprocess" ? "sdk" : "ndmf");
            if (report.BakedLayers > 0) CheckLayerReferences(outputAssets);
            // Counts are for this output snapshot. A later SDK pass may add, remove
            // or rename items, so operation counters are not a coverage numerator.
            report.NameCoverageVersion = 1;
            report.OutputObjects = report.SourceResourceReferences = 0;
            report.NamedObjects = report.NamedResources = report.NamedShapeSlots = 0;
            report.MappedObjects = report.MappedResources = report.MappedShapeSlots = 0;
            report.OutputMaterials = outputAssets.Count(a => a is Material);
            report.OutputTextures = outputAssets.Count(a => a is Texture);
            report.OutputMeshes = outputAssets.Count(a => a is Mesh);
            ReadBackMetadata(outputAssets.OfType<Material>(), expectedAccount);
            report.AuditStage = stage;
            report.AuditEntries.Clear();
            var identities = new List<(AuditEntry entry, Object source)>();
            void Audit(string category, Object asset, string path, string reason)
            {
                var entry = new AuditEntry { category = category, type = asset.GetType().Name, name = DeliveryInspection.ForReport(asset.name),
                    path = DeliveryInspection.ForReport(path), reason = reason, sourceGlobalId = "" };
                report.AuditEntries.Add(entry);
                try
                {
                    var source = nadena.dev.ndmf.ObjectRegistry.GetReference(asset).Object;
                    if (source != null) identities.Add((entry, source));
                    else entry.sourceGlobalId = SourceId(source);
                }
                catch (Exception) { }
            }
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (metadataObjects.Contains(t.gameObject) || DeliveryInspection.IsLabel(t.name)) continue;
                report.OutputObjects++;
                var name = t.name;
                if (string.IsNullOrEmpty(name)) continue;
                report.NamedObjects++;
                if (objectNames.TryGetValue(t, out var expected) && name == expected)
                {
                    report.MappedObjects++;
                    continue;
                }
                Audit("retained-object-name", t, AnimationUtility.CalculateTransformPath(t, root.transform),
                    expected != null ? RetentionReason.ChangedAfterRename :
                    !auditInputObjects.Contains(t) ? "Object added after initial scan" :
                    t == root.transform ? "Avatar root identity" : !settings.RenameHierarchy ? "Object renaming disabled" :
                    hierarchyRetention.TryGetValue(t, out var reason) ? reason :
                    "SDK, humanoid or fixed-path contract; see build notes");
            }
            // Counts and entries describe the same unchanged output graph.
            foreach (var asset in outputAssets)
            {
                if (asset is Component) continue;
                var name = asset.name;
                bool named = !string.IsNullOrEmpty(name);
                if (named) report.NamedResources++;
                bool retainedMobile = texturePolicy.Mobile && asset is Texture &&
                    sharedAssets.TryGetValue(asset, out var mapped) && mapped == asset;
                if (sourceAssets.Contains(asset.GetInstanceID()))
                {
                    report.SourceResourceReferences++;
                    string path = AssetDatabase.GetAssetPath(asset);
                    Audit("source-resource-reference", asset, path, IsProxyAsset(asset, path) ? "SDK/built-in identity contract" :
                        !settings.RenameAssets ? "Resource naming disabled; source data retained" : asset is Shader ? "Fixed shader identity or unsupported shader source" :
                        retainedMobile ? RetentionReason.MobileTexture :
                        asset is Texture2D texture && IsCrunch(texture) ? RetentionReason.Crunch :
                        "Unsupported, explicitly preserved or unavailable independent copy; see build notes");
                }
                else if (named)
                {
                    if (assignedAssetNames.TryGetValue(asset, out var expected) && name == expected)
                    {
                        report.MappedResources++;
                        continue;
                    }
                    string path = AssetDatabase.GetAssetPath(asset);
                    Audit("retained-resource-name", asset, path,
                        expected != null ? RetentionReason.ChangedAfterRename :
                        IsProxyAsset(asset, path) ? "SDK/built-in identity contract" :
                        !settings.RenameAssets ? "Resource naming disabled" :
                        retainedMobile ? RetentionReason.MobileTexture :
                        asset is Texture2D retained && IsCrunch(retained) ? RetentionReason.Crunch :
                        "Renaming disabled or resource contract retained");
                }
            }
            foreach (var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = r.sharedMesh;
                if (mesh == null) continue;
                string path = null;
                var assigned = shapeRenames.TryGetValue(r, out var map) && map.Count > 0
                    ? new HashSet<string>(map.Values, StringComparer.Ordinal) : null;
                for (int i = 0; i < mesh.blendShapeCount; i++)
                {
                    string name = mesh.GetBlendShapeName(i);
                    if (string.IsNullOrEmpty(name)) continue;
                    report.NamedShapeSlots++;
                    if (assigned != null && assigned.Contains(name))
                    {
                        report.MappedShapeSlots++;
                        continue;
                    }
                    if (path == null) path = AnimationUtility.CalculateTransformPath(r.transform, root.transform);
                    report.AuditEntries.Add(new AuditEntry { category = "retained-shape-name", type = "BlendShape", name = name,
                        path = DeliveryInspection.ForReport(path), reason = ShapeRetentionReason(r, name) });
                }
            }
            foreach (var marker in root.GetComponentsInChildren<AvatarBuildObfuscator>(true))
                Audit("editor-marker", marker, "", "Editor-only marker has not yet been removed by the caller");
            if (identities.Count == 0) return;
            var sources = identities.Select(item => item.source).ToArray();
            var ids = new GlobalObjectId[sources.Length];
            try
            {
                GlobalObjectId.GetGlobalObjectIdsSlow(sources, ids);
                for (int i = 0; i < ids.Length; i++) identities[i].entry.sourceGlobalId = ids[i].ToString();
            }
            catch (Exception)
            {
                for (int i = 0; i < sources.Length; i++) identities[i].entry.sourceGlobalId = SourceId(sources[i]);
            }
        }

        private static string SourceId(Object asset)
        {
            try { return GlobalObjectId.GetGlobalObjectIdSlow(asset).ToString(); }
            catch (Exception) { return ""; }
        }

        private static bool IsProxyAsset(Object asset, string path) => asset is AnimationClip clip && IsProxy(clip) ||
            path == "Resources/unity_builtin_extra" || path == "Library/unity default resources" ||
            path != null && path.StartsWith("Packages/com.vrchat.", StringComparison.Ordinal);
    }

    // A later SDK callback completes resources added after this plugin's NDMF pass.
    // Manual NDMF builds still receive the explicitly labelled ndmf-pass report.
    public sealed class BuildAuditCompletion : IVRCSDKPreprocessAvatarCallback
    {
        private static readonly Dictionary<int, GuardProcessor> pending = new Dictionary<int, GuardProcessor>();
        public int callbackOrder => int.MaxValue;
        internal static void Forget(GameObject root) { if (root != null) pending.Remove(root.GetInstanceID()); }
        internal static void Register(GameObject root, GuardProcessor processor)
        {
            if (pending.Count >= 16) pending.Clear();
            pending[root.GetInstanceID()] = processor;
        }
        public bool OnPreprocessAvatar(GameObject avatarGameObject)
        {
            if (avatarGameObject != null && pending.TryGetValue(avatarGameObject.GetInstanceID(), out var processor))
            {
                pending.Remove(avatarGameObject.GetInstanceID());
                try { processor.FinishSdkBuild(); }
                catch (Exception e)
                {
                    Debug.LogException(new InvalidOperationException("[Avatar Build Obfuscator] SDK resource completion failed", e));
                    return false;
                }
            }
            return true;
        }
    }
}
