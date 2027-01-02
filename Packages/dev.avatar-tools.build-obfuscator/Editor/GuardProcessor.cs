// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardSettings
    {
        public ProtectionMode Mode;
        internal readonly InspectorLanguage Language;
        public string UserName;
        public bool RenameAssets, FreezeShapes, RenameShapes, RenameHierarchy, RenameParameters, RenameAnimatorInternals, RenameBones, ReorderVertices;
        public bool ShuffleShapes, ShuffleHierarchy;
        public bool PreserveMmdCompatibility, RenameMmdObjectNames;
        public bool RandomizeEachBuild, AuditBuild, PruneEmptyShapes, EmbedNotice, EmbedFingerprint, TransformUv, LayoutUv, BakeLayers, MergeShapes, MergeProportional;
        internal readonly long TextureBudgetBytes;
        internal readonly bool LimitTextureGrowth;
        internal readonly long TextureGrowthLimitBytes;
        public bool BakeConstantDrives;
        public bool MergeRigidAccessories;
        public bool MergeSkinnedAccessories;
        public bool ReorderAnimator;
        public bool DeepAccessoryShapes;
        public string RightsHolder, RightsContact, UsageRestrictions;
        internal bool EmbedDelivery;
        internal string DeliveryCreator;
        public string[] PreserveParameters;
        public HashSet<Transform> PreserveObjects;
        public HashSet<string> PreserveShapes;
        public HashSet<SkinnedMeshRenderer> Exclusions;
        public bool ReorderBonePalette, CompactBonePalette;
        internal bool ProcessBonePalettes => ReorderBonePalette || CompactBonePalette;
        public HashSet<Renderer> PreserveVertexOrder, ExcludeUv;
        public HashSet<SkinnedMeshRenderer> PreserveBonePalette;

        public GuardSettings(AvatarBuildObfuscator component)
        {
            Mode = component.mode;
            Language = component.inspectorLanguage;
            UserName = UsernameNameGenerator.NormalizeUserName(component.userName);
            RenameAssets = component.renameAssets;
            FreezeShapes = component.freezeUnusedBlendShapes;
            RenameShapes = component.renameDynamicBlendShapes;
            PreserveMmdCompatibility = !component.allowMmdObfuscation;
            RenameMmdObjectNames = component.renameMmdObjectNames;
            ShuffleShapes = component.shuffleBlendShapeOrder;
            ShuffleHierarchy = component.shuffleGameObjectOrder;
            RandomizeEachBuild = component.randomizeEachBuild;
            AuditBuild = component.auditBuild;
            PruneEmptyShapes = component.pruneEmptyBlendShapes;
            EmbedNotice = component.embedOwnershipNotice;
            EmbedFingerprint = component.embedBuildFingerprint;
            TransformUv = component.experimentalUvTransform;
            LayoutUv = component.experimentalIslandLayout;
            BakeLayers = component.bakeStaticLayers;
            TextureBudgetBytes = Mathf.Clamp(component.textureBudgetMiB, 1, 256) * 1024L * 1024;
            LimitTextureGrowth = component.limitTextureGrowth;
            TextureGrowthLimitBytes = Mathf.Clamp(component.textureGrowthMiB, 0, 256) * 1024L * 1024;
            CaptureTextureScope(component);
            MergeShapes = component.mergeSynchronizedBlendShapes;
            MergeProportional = MergeShapes && component.mergeProportionalBlendShapes;
            BakeConstantDrives = component.bakeConstantDrives;
            MergeRigidAccessories = component.mergeRigidAccessories;
            MergeSkinnedAccessories = component.mergeSkinnedAccessories;
            ReorderAnimator = component.reorderAnimator;
            DeepAccessoryShapes = component.deepAccessoryShapes;
            RightsHolder = component.rightsHolder;
            EmbedDelivery = component.embedDeliveryWatermark;
            DeliveryCreator = component.useRightsHolderForDelivery ? RightsHolder : component.deliveryCreator;
            RightsContact = component.rightsContact;
            UsageRestrictions = component.usageRestrictions;
            RenameHierarchy = component.renameGameObjects;
            RenameParameters = component.renameParameters;
            RenameAnimatorInternals = component.renameAnimatorInternals;
            RenameBones = component.renameBones;
            ReorderVertices = component.reorderMeshVertices;
            ReorderBonePalette = component.reorderBonePalette;
            CompactBonePalette = component.compactBonePalette;
            PreserveVertexOrder = new HashSet<Renderer>(component.preserveVertexOrderRenderers ?? new Renderer[0]);
            PreserveBonePalette = new HashSet<SkinnedMeshRenderer>(component.preserveBonePaletteRenderers ?? new SkinnedMeshRenderer[0]);
            ExcludeUv = new HashSet<Renderer>(component.excludeUvRenderers ?? new Renderer[0]);
            PreserveParameters = component.preserveParameters ?? new string[0];
            PreserveObjects = new HashSet<Transform>(component.preserveGameObjects ?? new Transform[0]);
            PreserveShapes = new HashSet<string>(component.preserveBlendShapes ?? new string[0], StringComparer.Ordinal);
            Exclusions = new HashSet<SkinnedMeshRenderer>(component.excludedRenderers ?? new SkinnedMeshRenderer[0]);
            CaptureSubtreeModes(component);
            CaptureAccessoryNames(component);
        }

    }

    [Serializable]
    public sealed class GuardStageTiming
    {
        public string Stage;
        public double Seconds;
    }

    [Serializable]
    public sealed class GuardReport
    {
        public int ShapesBefore, ShapesAfter, FrozenShapes, RenamedShapes, RenamedAssets, CopiedObjects;
        public int RenamedGameObjects, PreservedGameObjects, RewrittenPaths;
        public int RenamedParameters, RenamedAnimatorNames, RebuiltAvatars, ReorderedMeshes, ImportedTextureCopies;
        public int NativeAudioCopies, NativeTextureCopies, GeneratedCrunchCopies;
        public string TextureTarget;
        public bool LightweightTextures, TextureExperimentsSkipped;
        public int PlatformRetainedTextures;
        public int ShuffledShapeMeshes, ShuffledSiblingGroups, ReorderedGameObjects;
        public int PrunedEmptyShapes, RemovedEmptyShapeCurves, MergedShapePairs, TransformedUvMeshes;
        public int MergedShapeGroups, RemovedMergedShapeCurves;
        public int ExtendedFrozenShapes, MultiFrameMerges, ProportionalMerges;
        public int BakedConstantDrives, RemovedConstantDriveCurves;
        public int PreservedMmdRenderers, PreservedMmdShapeNames, RenamedMmdShapeNames;
        public int SelectedAccessoryShapes, RenamedAccessoryShapes, DeepAccessoryRenderers;
        public int MergedRigidAccessories;
        public int MergedSkinnedAccessories;
        public int TransformedUvMaterials, TransformedUvTextures, DecodedUvTextures;
        public int LosslessCompressedUvTextures, RecompressedUvTextures;
        public int SubtreeOverrides, ConservativeScopeRenderers, AggressiveScopeRenderers, ScopeFallbackRenderers;
        public long UvTextureBytes, LayerTextureBytes, TextureBudgetBytes;
        public int ReusedUvTextures, TextureBudgetSkips, UvRollbacks;
        public bool TextureGrowthLimited;
        public long TextureGrowthLimitBytes, TextureGrowthBytes;
        public int TextureGrowthSkips, TextureGrowthUnknownSkips;
        public string BuildFingerprint, AuditStage, PackageVersion, Mode;
        public string AvatarName, SourceAvatarId, CreatedUtc;
        public int ReorderedBonePalettes, RemappedBoneEntries, OutputObjects, OutputMaterials, OutputTextures, OutputMeshes;
        public int CompactedBonePalettes, RemovedBoneEntries;
        public int MovedStateSlots, MovedMachineSlots;
        public int NoticeMaterials, FingerprintMaterials, MetadataMismatches;
        public MetadataReadback MetadataCheck;
        public int NameCoverageVersion, NamedObjects, NamedResources, NamedShapeSlots;
        public int MappedObjects, MappedResources, MappedShapeSlots, SourceResourceReferences;
        public bool NoticeEnabled, FingerprintEnabled;
        public bool VertexPermutationEnabled, BonePaletteEnabled, UvEnabled, ShapeMergeEnabled;
        public bool Randomized;
        public int ShapeHintHits, Bc7RejectionHits;
        public int BakedLayers, DetachedLayers;
        public int LocalIslandMaterials, WrappedIslandMaterials, ShiftedRotationGroups, ShiftedRotationTextures;
        public int ResourceSnapshotVersion;
        public List<ResourceSnapshot> ResourceSnapshots = new List<ResourceSnapshot>();
        public int ShapeTraceVersion;
        public bool UnknownShapeDrivers;
        public List<ShapeTrace> ShapeTraces = new List<ShapeTrace>();
        public List<ShapeClipSite> ShapeClips = new List<ShapeClipSite>();
        public List<AuditEntry> AuditEntries = new List<AuditEntry>();
        public List<string> Notes = new List<string>();
        public List<GuardStageTiming> Timings = new List<GuardStageTiming>();
        public string Summary => "形变 " + ShapesBefore + " → " + ShapesAfter +
            "，烘焙/移除 " + FrozenShapes + "，形变改名 " + RenamedShapes +
            (BakedConstantDrives > 0 ? "，恒定驱动烘焙/移除 " + BakedConstantDrives + "，移除对应曲线 " + RemovedConstantDriveCurves : "") +
            "，资源改名 " + RenamedAssets + "，对象改名 " + RenamedGameObjects +
            (LightweightTextures ? "，贴图轻量处理 " + TextureTarget + "，保留原引用 " + PlatformRetainedTextures + " 个" : "") +
            "，对象保留 " + PreservedGameObjects + "，路径改写 " + RewrittenPaths +
            "，参数改名 " + RenamedParameters + "，动画内部改名 " + RenamedAnimatorNames +
            "，Avatar 重建 " + RebuiltAvatars + "，顶点重排 " + ReorderedMeshes +
            "，形变重排网格 " + ShuffledShapeMeshes + "，同级重排组 " + ShuffledSiblingGroups +
            (SelectedAccessoryShapes > 0 ? "，配件形变改名 " + RenamedAccessoryShapes + "/" + SelectedAccessoryShapes : "") +
            (DeepAccessoryRenderers > 0 ? "，深度处理配件网格 " + DeepAccessoryRenderers : "") +
            "，MMD 兼容网格 " + PreservedMmdRenderers +
            (PreservedMmdShapeNames + RenamedMmdShapeNames > 0 ? "（形变名保留 " + PreservedMmdShapeNames + " / 改名 " + RenamedMmdShapeNames + "）" : "") +
            "，顺序变化对象 " + ReorderedGameObjects + "，复制对象 " + CopiedObjects +
            (BakedLayers > 0 ? "，已合成图层槽 " + BakedLayers + "，不再引用的独立贴图 " + DetachedLayers : "") +
            (TextureGrowthLimited ? "，实验贴图净变化 " + TextureGrowthBytes + " 字节，上限 " +
                TextureGrowthLimitBytes / (1024 * 1024) + " MiB，超限/无法计量跳过 " +
                TextureGrowthSkips + "/" + TextureGrowthUnknownSkips : "") +
            (ShapeHintHits + Bc7RejectionHits > 0 ? "，缓存命中（形变 / BC7）" + ShapeHintHits + " / " + Bc7RejectionHits : "") +
            "，空形变移除 " + PrunedEmptyShapes + "，同步形变合并 " + MergedShapeGroups + " 组，减少 " + MergedShapePairs + " 个形变" + "，UV 变换网格 " + TransformedUvMeshes + "，骨骼索引表重排 " + ReorderedBonePalettes +
            (CompactedBonePalettes > 0 ? "，精简骨骼索引表 " + CompactedBonePalettes + " 个，移除未引用索引 " + RemovedBoneEntries + " 项" : "");
        public void Note(string text) { if (!Notes.Contains(text)) Notes.Add(text); }
    }

    /// <summary>
    /// Mutates only the supplied build copy and newly instantiated assets. Never edits source
    /// importers, source assets, scene files or prefab files. Animation graphs are deep-copied
    /// through serialized references, including synced-layer overrides and nested BlendTrees.
    /// </summary>
    public sealed partial class GuardProcessor
    {
        private readonly GameObject root;
        private readonly GuardSettings settings;
        private readonly TextureBuildPolicy texturePolicy;
        private bool RotateUv => texturePolicy.AllowExperiments && settings.TransformUv;
        private bool ProcessUv => texturePolicy.AllowExperiments && (settings.TransformUv || settings.LayoutUv);
        private bool ProcessTextures => texturePolicy.AllowExperiments && (settings.TransformUv || settings.LayoutUv || settings.BakeLayers);
        private bool TrackTextureCopies => settings.AuditBuild || (texturePolicy.AllowExperiments && settings.BakeLayers);
        internal string TextureWarning { get; }
        private readonly Action<Object> saveAsset;
        private readonly UsernameNameGenerator names;
        private readonly GuardReport report = new GuardReport();
        private readonly HashSet<Object> owned = new HashSet<Object>();
        private readonly Dictionary<Object, Object> sharedAssets = new Dictionary<Object, Object>();
        private readonly Dictionary<Transform, Dictionary<Object, Object>> animationAssets =
            new Dictionary<Transform, Dictionary<Object, Object>>();
        private readonly Dictionary<SkinnedMeshRenderer, Dictionary<string, string>> shapeRenames =
            new Dictionary<SkinnedMeshRenderer, Dictionary<string, string>>();
        private readonly List<ClipSite> clips = new List<ClipSite>();
        private readonly HashSet<SkinnedMeshRenderer> meshSwaps = new HashSet<SkinnedMeshRenderer>();
        private readonly HashSet<Mesh> animatedMeshInputs = new HashSet<Mesh>();
        private bool hasAnimatedMeshReferences;
        private readonly HashSet<StateMachineBehaviour> behaviours = new HashSet<StateMachineBehaviour>();
        private readonly HashSet<RuntimeAnimatorController> controllers = new HashSet<RuntimeAnimatorController>();
        private readonly Dictionary<SkinnedMeshRenderer, HashSet<string>> animated =
            new Dictionary<SkinnedMeshRenderer, HashSet<string>>();
        private readonly Dictionary<SkinnedMeshRenderer, HashSet<string>> nativeShapes =
            new Dictionary<SkinnedMeshRenderer, HashSet<string>>();
        private readonly HashSet<SkinnedMeshRenderer> mmdRenderers = new HashSet<SkinnedMeshRenderer>();
        private bool unknownDriver;
        private readonly Dictionary<Transform, string> objectNames = new Dictionary<Transform, string>();
        private readonly Dictionary<Transform, BindingPaths> hierarchyPaths =
            new Dictionary<Transform, BindingPaths>();
        private readonly HashSet<string> usedNames = new HashSet<string>(StringComparer.Ordinal);

        // Source analysis is local to Run. Never share mapped paths, output curves or copies
        // between Animator roots. SDK completion reads the current clip after Run returns.
        private sealed class SourceBindings
        {
            internal readonly EditorCurveBinding[] Floats;
            internal readonly EditorCurveBinding[] Objects;
            internal AnimationClip AdditivePose;
            internal bool Proxy;
            internal bool BlockConstantDrives, AllowConstantDrives;
            internal bool? NonShapeTiming;
            internal int PendingSites;
            internal ObjectReferenceKeyframe[][] UsageKeys;

            internal SourceBindings(AnimationClip clip)
            {
                Floats = AnimationUtility.GetCurveBindings(clip);
                Objects = AnimationUtility.GetObjectReferenceCurveBindings(clip);
            }
        }

        private Dictionary<AnimationClip, SourceBindings> bindingsByClip;

        private SourceBindings ReadBindings(AnimationClip clip)
        {
            // Late SDK resources can have changed since the NDMF pass.
            if (bindingsByClip == null) return new SourceBindings(clip);
            if (!bindingsByClip.TryGetValue(clip, out var bindings))
                bindingsByClip.Add(clip, bindings = new SourceBindings(clip));
            return bindings;
        }

        private sealed class ClipSite
        {
            public AnimationClip Clip;
            public Transform Root;
            public bool FirstUse;
        }

        // Per-processor diagnostics for the analysis pass only, never persisted in reports.
        internal int ControllerClipReads, ClipSettingsReads, ObjectCurveReads;

        public GuardProcessor(GameObject buildCopy, GuardSettings configuration, Action<Object> saver = null)
            : this(buildCopy, configuration, saver, true, EditorUserBuildSettings.activeBuildTarget)
        { }

        private GuardProcessor(GameObject buildCopy, GuardSettings configuration, Action<Object> saver,
            bool captureSourceAudit, BuildTarget target)
        {
            root = buildCopy != null ? buildCopy : throw new ArgumentNullException(nameof(buildCopy));
            settings = configuration ?? throw new ArgumentNullException(nameof(configuration));
            texturePolicy = TextureBuildPolicy.Capture(target);
            settings.ResolveBuildScopes(root, report);
            names = new UsernameNameGenerator(settings.UserName, settings.RandomizeEachBuild ? UsernameNameGenerator.NewBuildSalt() : null);
            report.BuildFingerprint = names.BuildFingerprint();
            report.Randomized = settings.RandomizeEachBuild;
            report.Mode = settings.HasSubtreeOverrides ? "Mixed (" + settings.Mode + ")" : settings.Mode.ToString();
            report.AvatarName = DeliveryInspection.ForReport(root.name);
            report.CreatedUtc = DateTime.UtcNow.ToString("o");
            report.NoticeEnabled = settings.EmbedNotice;
            report.FingerprintEnabled = settings.EmbedFingerprint;
            report.VertexPermutationEnabled = settings.ReorderVertices;
            report.BonePaletteEnabled = settings.ProcessBonePalettes;
            report.TextureTarget = target.ToString();
            report.LightweightTextures = !texturePolicy.AllowExperiments;
            report.TextureExperimentsSkipped = report.LightweightTextures &&
                (settings.TransformUv || settings.LayoutUv || settings.BakeLayers);
            report.UvEnabled = ProcessUv;
            if (report.TextureExperimentsSkipped)
            {
                TextureWarning = texturePolicy.ExperimentHelp(settings.Language);
                report.Note(TextureWarning);
            }
            if (settings.EmptyTextureScope) report.Note("重点贴图保护：范围为空，跳过图层合成和 UV 处理");
            report.ShapeMergeEnabled = settings.MergeShapes;
            report.SelectedAccessoryShapes = settings.AccessoryNames.Values.Sum(names => names.Count);
            try { report.SourceAvatarId = GlobalObjectId.GetGlobalObjectIdSlow(nadena.dev.ndmf.ObjectRegistry.GetReference(root).Object).ToString(); }
            catch (Exception) { report.SourceAvatarId = ""; }
            report.PackageVersion = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(AvatarBuildObfuscator).Assembly)?.version ?? "unmanaged";
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                usedNames.Add(t.name);
                if (settings.AuditBuild) auditInputObjects.Add(t);
            }
            saveAsset = saver;
            if (settings.AuditBuild && captureSourceAudit) TimeStage("source-audit", CaptureAuditSources);
        }

        internal static GuardProcessor PrepareNdmfBuild(GameObject buildCopy, GuardSettings configuration,
            Action<Object> saver, string generatedFolder, BuildTarget target)
        {
            var processor = new GuardProcessor(buildCopy, configuration, saver, false, target)
            {
                DeferUnlockedShaderNames = true,
                UseNativeImportedAudio = target == BuildTarget.StandaloneWindows64
            };
            processor.AllowGeneratedCrunchCopies = processor.texturePolicy.AllowNativeCopies;
            processor.UseNativeImportedTextures = processor.texturePolicy.AllowNativeCopies && !configuration.TransformUv;
            // The source capture and import preparation read the same graph here.
            // Keep the snapshot local so later public calls always see fresh references.
            processor.PrepareImportedAssets(generatedFolder, processor.CaptureAuditSnapshot("source-audit"));
            return processor;
        }

        private void TimeStage(string stage, Action action)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try { action(); }
            finally { report.Timings.Add(new GuardStageTiming { Stage = stage, Seconds = watch.Elapsed.TotalSeconds }); }
        }

        public GuardReport Run()
        {
            if (PrefabUtility.IsPartOfPrefabAsset(root))
                throw new InvalidOperationException("Avatar Guard accepts a build copy, not a prefab asset.");
            bindingsByClip = new Dictionary<AnimationClip, SourceBindings>();
            try { return RunBuildPass(); }
            finally { bindingsByClip = null; constantDriveBindings = null; buildCache = null; ClearAnalysisIndex(); }
        }

        // Only share membership during the read-only analysis. Import preparation,
        // asset callbacks, reordered siblings and SDK completion can change the graph.
        private Component[] analysisComponents;
        private Animator[] analysisAnimators;
        private SkinnedMeshRenderer[] analysisSkins;
        private Component[] AnalysisComponents => analysisComponents ?? (analysisComponents = root.GetComponentsInChildren<Component>(true));
        private Animator[] AnalysisAnimators => analysisAnimators ?? (analysisAnimators = root.GetComponentsInChildren<Animator>(true));
        private SkinnedMeshRenderer[] AnalysisSkins => analysisSkins ?? (analysisSkins = root.GetComponentsInChildren<SkinnedMeshRenderer>(true));

        private void ClearAnalysisIndex()
        {
            analysisComponents = null;
            analysisAnimators = null;
            analysisSkins = null;
        }

        private GuardReport RunBuildPass()
        {
            renderersByPath.Clear();
            TimeStage("analysis", () => {
                if (settings.AuditBuild) BeginShapeAudit();
                CollectUsage(); CollectMmdRenderers(); PlanParameterNames();
                if (settings.ProcessBonePalettes) CaptureAmbiguousPalettes();
                if (settings.ShuffleHierarchy) PlanSiblingOrder();
            });
            if (settings.MergeRigidAccessories || settings.MergeSkinnedAccessories)
                TimeStage("accessory-merges", () => {
                    var blocked = AccessoryBlocks();
                    if (settings.MergeRigidAccessories) MergeRigidAccessories(blocked);
                    if (settings.MergeSkinnedAccessories) MergeSkinnedAccessories(blocked);
                    renderersByPath.Clear();
                    ClearAnalysisIndex();
                });
            var skins = AnalysisSkins;
            ClearAnalysisIndex();
            bool processShapes = settings.FreezeShapes || settings.RenameShapes || settings.ShuffleShapes ||
                settings.PruneEmptyShapes || settings.MergeShapes || settings.BakeConstantDrives;
            TimeStage("blendshapes", () => {
                if (processShapes) ProcessShapes(skins);
                else foreach (var r in skins)
                    if (r.sharedMesh != null) report.ShapesBefore += r.sharedMesh.blendShapeCount;
            });
            if (settings.AuditBuild) FinishShapeAudit();
            shapeCurves.Clear();
            if (!processShapes) report.ShapesAfter = report.ShapesBefore;
            if (settings.RenameHierarchy) TimeStage("hierarchy-plan", PlanHierarchy);
            else report.PreservedGameObjects = root.GetComponentsInChildren<Transform>(true).Length;
            TimeStage("asset-references", RewriteComponentAssets);
            renderersByPath.Clear();
            // Binding analysis and all graph copies use the original paths. Rename only
            // after the copied clips/masks have been rewritten successfully.
            foreach (var pair in objectNames) pair.Key.name = pair.Value;
            ApplyRebuiltAvatars();
            if (settings.ShuffleHierarchy) ApplySiblingOrder();
            if (settings.ReorderVertices || settings.ProcessBonePalettes || ProcessTextures)
            {
                var index = new RendererIndex(root);
                if (settings.ReorderVertices) TimeStage("vertex-order", () => ReorderMeshes(index));
                if (settings.ProcessBonePalettes) TimeStage("bone-palettes", () => ReorderBonePalettes(index));
                if (ProcessTextures) TimeStage("uv-textures", () => TransformUvTextures(index));
            }
            TimeStage("metadata", () => EmbedBuildMetadata());
            if (settings.AuditBuild) AuditOutput("ndmf-pass");
            else if (report.BakedLayers > 0) CheckLayerReferences(BuildMetadataInspection.Dependencies(root));
            BuildAuditCompletion.Register(root, this);
            return report;
        }

        private void PlanHierarchy()
        {
            var all = root.GetComponentsInChildren<Transform>(true);
            var blocked = new HashSet<Transform>();
            void Block(Transform t, string reason)
            {
                if (blocked.Add(t) && settings.AuditBuild) hierarchyRetention.Add(t, reason);
            }
            void ProtectPath(Transform t, string reason)
            {
                while (t != null && t != root.transform && t.IsChildOf(root.transform))
                { Block(t, reason); t = t.parent; }
            }
            void ProtectTree(Transform t, string reason)
            {
                if (t == null || !(t == root.transform || t.IsChildOf(root.transform))) return;
                foreach (var child in t.GetComponentsInChildren<Transform>(true)) Block(child, reason);
                ProtectPath(t, reason);
            }
            if (unknownDriver && !settings.HasSubtreeOverrides && settings.Mode == ProtectionMode.Conservative)
            {
                if (settings.AuditBuild) foreach (var t in all) Block(t, RetentionReason.Unknown);
                report.PreservedGameObjects = all.Length;
                report.Note("未知运行驱动或 Legacy Animation：保留对象层级名称"); return;
            }
            foreach (var t in settings.PreserveObjects) ProtectTree(t, RetentionReason.ManualObject);
            // MMD worlds can bind external clips to the original face path (often Body).
            // Internal clip rewriting cannot update those world-owned paths.
            if (!settings.RenameMmdObjectNames)
                foreach (var renderer in mmdRenderers)
                    ProtectPath(renderer.transform, RetentionReason.MmdPath);
            else if (mmdRenderers.Count != 0)
                report.Note("允许混淆 MMD 对象名称与路径，外部固定对象路径可能失效");
            if (unknownDriver && settings.HasSubtreeOverrides)
                foreach (var t in all.Where(t => settings.ModeFor(t) == ProtectionMode.Conservative))
                { Block(t, RetentionReason.Unknown); ProtectPath(t, RetentionReason.Unknown); }
            if (!settings.RenameBones)
                foreach (var renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    ProtectPath(renderer.rootBone, RetentionReason.SkinDisabled);
                    foreach (var bone in renderer.bones) ProtectPath(bone, RetentionReason.SkinDisabled);
                }
            var originalPaths = new BindingPaths(root.transform, all, t => ProtectTree(t, RetentionReason.ObjectDuplicate));
            foreach (var t in all)
                if (t.name.Contains("/") || t.name.StartsWith("$", StringComparison.Ordinal) ||
                    t.name == "_AvatarMirrorReflection" || t.name == "_AvatarShadowClone") ProtectTree(t, RetentionReason.ReservedPath);

            var animators = root.GetComponentsInChildren<Animator>(true);
            var rigs = animators.Where(a => a.avatar != null).ToArray();
            var resolvedBones = new Dictionary<string, Transform>(StringComparer.Ordinal);
            foreach (var animator in rigs)
            {
                if (!animator.avatar.isHuman || !animator.avatar.isValid)
                { ProtectTree(animator.transform, RetentionReason.GenericRig); report.Note("Generic/无效 Avatar 的内部骨架路径无法可靠重建，保留对应层级"); continue; }
                var descendants = animator.transform == root.transform ? all : animator.GetComponentsInChildren<Transform>(true);
                var description = animator.avatar.humanDescription;
                var skeleton = description.skeleton.ToLookup(b => b.name, StringComparer.Ordinal);
                var slots = description.human.ToLookup(b => b.boneName, StringComparer.Ordinal);
                if (!settings.RenameBones)
                {
                    for (int i = 0; i < (int)HumanBodyBones.LastBone; i++) ProtectPath(animator.GetBoneTransform((HumanBodyBones)i), RetentionReason.HumanDisabled);
                    foreach (var t in descendants) if (skeleton.Contains(t.name)) ProtectPath(t, RetentionReason.HumanDisabled);
                }
                bool resolve = settings.RenameBones && rigs.Length == 1 && animator.transform == root.transform;
                foreach (var group in descendants.GroupBy(t => t.name, StringComparer.Ordinal))
                {
                    if (group.Count() < 2) continue;
                    if (resolve && ResolveDuplicateBone(animator, group, skeleton[group.Key], slots[group.Key], resolvedBones)) continue;
                    foreach (var t in group) ProtectPath(t, RetentionReason.RigAmbiguity);
                }
            }

            var relativeRoots = clips.Select(x => x.Root).Concat(animators.Select(x => x.transform))
                .Concat(new[] { root.transform }).Distinct().ToArray();
            // Keep path strings used outside regular animation bindings (e.g. SDK audio
            // behaviours and animation events) instead of guessing how they are resolved.
            var strings = new HashSet<string>(StringComparer.Ordinal);
            bool preserveStrings = settings.GlobalMode == ProtectionMode.Conservative;
            if (preserveStrings)
            {
                var holders = root.GetComponentsInChildren<Component>(true)
                    .Where(x => x != null && !(x is Transform) && !(x is AvatarBuildObfuscator)).Cast<Object>()
                    .Concat(behaviours.Cast<Object>()).Distinct();
                foreach (var holder in holders)
                    using (var so = new SerializedObject(holder))
                    {
                        var p = so.GetIterator();
                        var walker = new SerializedReferenceWalker(holder);
                        while (walker.Next(p))
                            if (p.propertyType == SerializedPropertyType.String &&
                                p.propertyPath != "m_Name" && p.name != "SourcePath" && !string.IsNullOrEmpty(p.stringValue))
                                strings.Add(p.stringValue);
                    }
            }
            var proxyPaths = new Dictionary<Transform, HashSet<string>>();
            foreach (var site in clips)
            {
                // Event strings are global protection hints; proxy paths are root-relative.
                if (preserveStrings && site.FirstUse)
                    foreach (var evt in AnimationUtility.GetAnimationEvents(site.Clip))
                        if (!string.IsNullOrEmpty(evt.stringParameter)) strings.Add(evt.stringParameter);
                var bindings = ReadBindings(site.Clip);
                if (bindings.Proxy)
                {
                    if (!proxyPaths.TryGetValue(site.Root, out var paths))
                        proxyPaths.Add(site.Root, paths = new HashSet<string>(StringComparer.Ordinal));
                    foreach (var b in bindings.Floats) paths.Add(b.path);
                    foreach (var b in bindings.Objects) paths.Add(b.path);
                }
            }
            foreach (var pair in proxyPaths)
                if (pair.Value.Count != 0)
                    foreach (var t in pair.Key == root.transform ? all : pair.Key.GetComponentsInChildren<Transform>(true))
                        if (pair.Value.Contains(AnimationUtility.CalculateTransformPath(t, pair.Key))) ProtectPath(t, RetentionReason.Proxy);
            if (strings.Count != 0)
                foreach (var relativeRoot in relativeRoots)
                    foreach (var t in relativeRoot == root.transform ? all : relativeRoot.GetComponentsInChildren<Transform>(true))
                        if (strings.Contains(t.name) || strings.Contains(AnimationUtility.CalculateTransformPath(t, relativeRoot))) ProtectPath(t, RetentionReason.StringPath);

            foreach (var t in all) if (!blocked.Contains(t)) objectNames[t] = NewName();
            PrepareRebuiltAvatars(all, resolvedBones, t => ProtectTree(t, RetentionReason.RigFallback), Block);
            foreach (var t in blocked) objectNames.Remove(t);
            report.RenamedGameObjects = objectNames.Count;
            report.PreservedGameObjects = all.Length - objectNames.Count;
            foreach (var relativeRoot in relativeRoots)
            {
                if (relativeRoot == root.transform)
                {
                    originalPaths.FreezeNames(all, objectNames);
                    hierarchyPaths[relativeRoot] = originalPaths;
                }
                else
                {
                    var subtree = relativeRoot.GetComponentsInChildren<Transform>(true);
                    var paths = new BindingPaths(relativeRoot, subtree, null);
                    paths.FreezeNames(subtree, objectNames);
                    hierarchyPaths[relativeRoot] = paths;
                }
            }
            report.Note("对象保留包括未支持的 Avatar、代理动画路径、手动排除、歧义层级和当前模式需保留的字符串引用");
        }

        // Only paths requested by a clip, mask or SDK behaviour need long, renamed
        // strings. Keep the original parent indices and final names, even if a late
        // callback subsequently renames, reparents or removes a transform.
        private sealed class BindingPaths
        {
            private struct Node
            {
                internal int Parent;
                internal string Name;
                internal string Mapped;
            }

            private readonly Dictionary<string, int> indices;
            private readonly Node[] nodes;

            internal BindingPaths(Transform relativeRoot, Transform[] transforms, Action<Transform> duplicate)
            {
                indices = new Dictionary<string, int>(transforms.Length, StringComparer.Ordinal);
                nodes = new Node[transforms.Length];
                var positions = new Dictionary<Transform, int>(transforms.Length);
                for (int i = 0; i < transforms.Length; i++) positions.Add(transforms[i], i);
                for (int i = 0; i < transforms.Length; i++)
                {
                    var t = transforms[i];
                    nodes[i].Parent = t == relativeRoot ? -1 : positions[t.parent];
                    string path = AnimationUtility.CalculateTransformPath(t, relativeRoot);
                    if (indices.TryGetValue(path, out int previous))
                    {
                        if (previous >= 0) duplicate?.Invoke(transforms[previous]);
                        duplicate?.Invoke(t);
                        indices[path] = -1;
                    }
                    else indices.Add(path, i);
                }
            }

            internal void FreezeNames(Transform[] transforms, Dictionary<Transform, string> names)
            {
                for (int i = 0; i < transforms.Length; i++)
                    nodes[i].Name = names.TryGetValue(transforms[i], out string name) ? name : transforms[i].name;
            }

            internal string Resolve(string path)
            {
                if (!indices.TryGetValue(path, out int index) || index < 0) return path;
                if (nodes[index].Mapped != null) return nodes[index].Mapped;
                int depth = 0;
                for (int i = index; nodes[i].Parent >= 0; i = nodes[i].Parent) depth++;
                var parts = new string[depth];
                for (int i = index; nodes[i].Parent >= 0; i = nodes[i].Parent) parts[--depth] = nodes[i].Name;
                return nodes[index].Mapped = string.Join("/", parts);
            }
        }

        private string MapPath(string path, Transform relativeRoot)
            => hierarchyPaths.TryGetValue(relativeRoot, out var paths) ? paths.Resolve(path) : path;

        private void CollectUsage()
        {
            var sites = new HashSet<(AnimationClip, Transform)>();
            var controllerSites = new HashSet<(RuntimeAnimatorController, Transform)>();
            var controllerClips = new Dictionary<RuntimeAnimatorController, AnimationClip[]>();
            var visitedNodes = new HashSet<Object>();
            Action<RuntimeAnimatorController, Transform> addController = (controller, relativeRoot) =>
            {
                if (controller == null || !controllerSites.Add((controller, relativeRoot))) return;
                if (!controllerClips.TryGetValue(controller, out var motions))
                {
                    controllerClips.Add(controller, motions = controller.animationClips);
                    ControllerClipReads++;
                }
                foreach (var clip in motions)
                    AddClip(clip, relativeRoot, sites);
                // Override controllers can share entire base graphs. Behaviour discovery is
                // global to the avatar, unlike clip sites and the later per-root graph copies.
                if (!controllers.Add(controller)) return;
                foreach (var behaviour in FindBehaviours(controller, visitedNodes))
                    if (behaviour != null)
                    {
                        behaviours.Add(behaviour);
                        if (!IsKnownNamespace(behaviour.GetType())) unknownDriver = true;
                    }
            };
            var descriptor = root.GetComponent<VRCAvatarDescriptor>();
            if (descriptor != null)
            {
                foreach (var layer in (descriptor.baseAnimationLayers ?? new VRCAvatarDescriptor.CustomAnimLayer[0])
                    .Concat(descriptor.specialAnimationLayers ?? new VRCAvatarDescriptor.CustomAnimLayer[0]))
                    addController(layer.animatorController, root.transform);
                var face = descriptor.VisemeSkinnedMesh;
                foreach (var name in descriptor.VisemeBlendShapes ?? new string[0]) Mark(nativeShapes, face, name);
                Mark(nativeShapes, face, descriptor.MouthOpenBlendShapeName);
                var eye = descriptor.customEyeLookSettings;
                if (eye.eyelidsSkinnedMesh != null && eye.eyelidsSkinnedMesh.sharedMesh != null)
                    foreach (var index in eye.eyelidsBlendshapes ?? new int[0])
                        if (index >= 0 && index < eye.eyelidsSkinnedMesh.sharedMesh.blendShapeCount)
                            Mark(nativeShapes, eye.eyelidsSkinnedMesh,
                                eye.eyelidsSkinnedMesh.sharedMesh.GetBlendShapeName(index));
            }
            foreach (var animator in AnalysisAnimators)
                addController(animator.runtimeAnimatorController, animator.transform);
            foreach (var component in AnalysisComponents)
            {
                if (component == null) { unknownDriver = true; report.Note("发现 Missing Script，形变数据保留"); continue; }
                if (component is Animation) { unknownDriver = true; report.Note("发现 Legacy Animation，形变数据保留"); }
                if (component is MonoBehaviour && !(component is AvatarBuildObfuscator) && !IsKnownNamespace(component.GetType()))
                {
                    unknownDriver = true;
                    report.Note("未知组件 " + component.GetType().FullName + "，形变数据保留");
                }
                // Exact stock mesh components only store mesh, rendering and bone data.
                // Animation events, custom components and unknown subclasses still use
                // the serialized walk. Asset rewriting always visits every component.
                if (component is Transform || component.GetType() == typeof(MeshFilter) ||
                    component.GetType() == typeof(MeshRenderer) || component.GetType() == typeof(SkinnedMeshRenderer)) continue;
                using (var serialized = new SerializedObject(component))
                {
                    var property = serialized.GetIterator();
                    var walker = new SerializedReferenceWalker(component);
                    while (walker.Next(property))
                        if (property.propertyType == SerializedPropertyType.ObjectReference)
                        {
                            var value = property.objectReferenceValue;
                            if (value is AnimationClip clip)
                            {
                                AddClip(clip, component is Animator a ? a.transform : root.transform, sites);
                                if (settings.BakeConstantDrives && clip != null) ReadBindings(clip).BlockConstantDrives = true;
                            }
                            else if (value is RuntimeAnimatorController controller)
                            {
                                addController(controller, component is Animator a2 ? a2.transform : root.transform);
                                if (settings.BakeConstantDrives && controller != null && !(component is Animator) && component != descriptor)
                                    foreach (var motion in controllerClips[controller])
                                        if (motion != null) ReadBindings(motion).BlockConstantDrives = true;
                            }
                        }
                }
            }
            if (settings.BakeConstantDrives && !unknownDriver) AnalyzeConstantDriveSources(descriptor);
            if (unknownDriver && settings.HasSubtreeOverrides)
                report.Note("未知驱动：按子树模式保留或处理形变和层级；共享资源、全局参数与控制器保守优先，激进子树可能影响外部联动");
            else if (unknownDriver) report.Note(settings.GlobalMode == ProtectionMode.Conservative
                ? "无法完整确认驱动；保守模式保留形变、层级、参数和状态名，独立资源名称仍处理"
                : "激进模式继续处理未知驱动；未确认的外部名称依赖可能失效");
            for (int siteIndex = 0; siteIndex < clips.Count; siteIndex++)
            {
                var site = clips[siteIndex];
                var bindings = ReadBindings(site.Clip);
                CollectShapeCurves(siteIndex, bindings);
                // Only shared clips need to retain keys. Drop the read-only snapshot on its
                // final use. RewriteClip always gets a fresh mutable array from the source.
                if (site.FirstUse && bindings.PendingSites > 1 && bindings.Objects.Length > 0)
                    bindings.UsageKeys = new ObjectReferenceKeyframe[bindings.Objects.Length][];
                for (int i = 0; i < bindings.Objects.Length; i++)
                {
                    var binding = bindings.Objects[i];
                    var frames = bindings.UsageKeys?[i];
                    if (frames == null)
                    {
                        frames = AnimationUtility.GetObjectReferenceCurve(site.Clip, binding);
                        ObjectCurveReads++;
                        if (bindings.UsageKeys != null) bindings.UsageKeys[i] = frames;
                    }
                    if (settings.ReorderVertices)
                    {
                        foreach (var frame in frames)
                        {
                            if (frame.value is Mesh input) TrackVertexTarget(site.Root, binding.path, input);
                            else if (frame.value is Material material && ReadsVertexId(material))
                                TrackVertexTarget(site.Root, binding.path, null);
                        }
                    }
                    if (settings.ProcessBonePalettes && (binding.propertyName == "m_Bones" ||
                        binding.propertyName.StartsWith("m_Bones.", StringComparison.Ordinal)))
                        fixedPaletteUsers.UnionWith(ResolveRenderers(site.Root, binding.path));
                    if (binding.propertyName == "m_Mesh" || frames.Any(f => f.value is Mesh))
                    {
                        hasAnimatedMeshReferences = true;
                        if (RotateUv)
                        {
                            var target = binding.path.Length == 0 ? site.Root : site.Root.Find(binding.path);
                            if (target == null || AmbiguousShapePath(target)) unknownUvMeshTarget = true;
                            else uvMeshTargets.Add(target);
                        }
                        if (RotateUv || settings.ProcessBonePalettes)
                            foreach (var frame in frames)
                                if (frame.value is Mesh replacement) animatedMeshInputs.Add(replacement);
                        foreach (var renderer in ResolveRenderers(site.Root, binding.path)) meshSwaps.Add(renderer);
                    }
                }
                if (--bindings.PendingSites == 0) bindings.UsageKeys = null;
            }
        }

        private void AddClip(AnimationClip clip, Transform relativeRoot, HashSet<(AnimationClip, Transform)> seen)
        {
            if (clip == null) return;
            if (!seen.Add((clip, relativeRoot))) return;
            var bindings = ReadBindings(clip);
            bool firstUse = bindings.PendingSites++ == 0;
            if (firstUse)
            {
                var clipSettings = AnimationUtility.GetAnimationClipSettings(clip);
                bindings.AdditivePose = clipSettings.additiveReferencePoseClip;
                if (settings.BakeConstantDrives && (clipSettings.hasAdditiveReferencePose || bindings.AdditivePose != null))
                {
                    bindings.BlockConstantDrives = true;
                    if (bindings.AdditivePose != null) ReadBindings(bindings.AdditivePose).BlockConstantDrives = true;
                }
                bindings.Proxy = IsProxy(clip);
                ClipSettingsReads++;
            }
            clips.Add(new ClipSite { Clip = clip, Root = relativeRoot, FirstUse = firstUse });
            AddClip(bindings.AdditivePose, relativeRoot, seen);
        }

        private static bool IsKnownNamespace(Type type)
        {
            var ns = type.Namespace ?? "";
            return ns.StartsWith("VRC.", StringComparison.Ordinal) ||
                ns.StartsWith("UnityEngine", StringComparison.Ordinal) ||
                ns.StartsWith("nadena.dev.ndmf", StringComparison.Ordinal);
        }

        private static IEnumerable<StateMachineBehaviour> FindBehaviours(RuntimeAnimatorController controller, HashSet<Object> visited)
        {
            var pending = new Stack<Object>(); pending.Push(controller);
            while (pending.Count > 0)
            {
                var current = pending.Pop();
                if (current == null || !visited.Add(current)) continue;
                if (current is StateMachineBehaviour behaviour) yield return behaviour;
                if (!(current is RuntimeAnimatorController || current is AnimatorStateMachine ||
                    current is AnimatorState || current is StateMachineBehaviour)) continue;
                using (var so = new SerializedObject(current))
                {
                    var p = so.GetIterator();
                    var walker = new SerializedReferenceWalker(current);
                    while (walker.Next(p))
                        if (p.propertyType == SerializedPropertyType.ObjectReference && p.objectReferenceValue is Object value && value != null)
                            pending.Push(value);
                }
            }
        }

        private static void Mark(Dictionary<SkinnedMeshRenderer, HashSet<string>> map,
            SkinnedMeshRenderer renderer, string name)
        {
            if (renderer == null || string.IsNullOrEmpty(name)) return;
            if (!map.TryGetValue(renderer, out var values)) map[renderer] = values = new HashSet<string>(StringComparer.Ordinal);
            values.Add(name);
        }

        private readonly Dictionary<Transform, ILookup<string, SkinnedMeshRenderer>> renderersByPath =
            new Dictionary<Transform, ILookup<string, SkinnedMeshRenderer>>();

        // The current hierarchy is stable up to renaming. Keep every candidate
        // for duplicate paths, including separately scoped Animator roots.
        private IEnumerable<SkinnedMeshRenderer> ResolveRenderers(Transform relativeRoot, string path)
        {
            if (!renderersByPath.TryGetValue(relativeRoot, out var lookup))
                renderersByPath.Add(relativeRoot, lookup = relativeRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .ToLookup(r => AnimationUtility.CalculateTransformPath(r.transform, relativeRoot), StringComparer.Ordinal));
            return lookup[path];
        }

        // A second Transform with no renderer is invisible to ResolveRenderers,
        // but can still make a relative animation path ambiguous.
        private bool AmbiguousShapePath(Transform node)
        {
            for (var t = node; t != root.transform; t = t.parent)
            {
                if (string.IsNullOrEmpty(t.name) || t.name.Contains("/")) return true;
                foreach (Transform sibling in t.parent)
                    if (sibling != t && sibling.name == t.name) return true;
            }
            return false;
        }

        private static bool ContainsCompatibilityCharacters(string name) =>
            name.Any(c => c >= '\u3040' && c <= '\u9fff' || c >= '\uff66' && c <= '\uff9f');

        private static bool CompatibilityShape(string name)
        {
            if (name.StartsWith("mmd", StringComparison.OrdinalIgnoreCase)) return true;
            // Protect Japanese/Chinese world-driven names, including less common MMD variants.
            if (ContainsCompatibilityCharacters(name)) return true;
            switch (name.ToLowerInvariant())
            {
                case "blink": case "blink_l": case "blink_r": case "wink": case "wink_l": case "wink_r":
                case "a": case "i": case "u": case "e": case "o": case "smile": case "angry": case "sad":
                    return true;
                default: return false;
            }
        }

        private void CollectMmdRenderers()
        {
            if (!settings.PreserveMmdCompatibility) return;
            foreach (var renderer in AnalysisSkins)
            {
                var mesh = renderer.sharedMesh;
                if (mesh != null && Enumerable.Range(0, mesh.blendShapeCount)
                    .Any(index => CompatibilityShape(mesh.GetBlendShapeName(index)))) mmdRenderers.Add(renderer);
            }
        }

        private void ProcessShapes(SkinnedMeshRenderer[] skins)
        {
            foreach (var renderer in skins)
            {
                var source = renderer.sharedMesh;
                if (source == null) continue;
                report.ShapesBefore += source.blendShapeCount;
                if (source.blendShapeCount == 0) continue;
                if (mmdRenderers.Contains(renderer) && settings.ModeFor(renderer) == ProtectionMode.Conservative)
                {
                    preservedShapeTables[renderer] = RetentionReason.MmdTable;
                    report.ShapesAfter += source.blendShapeCount;
                    report.PreservedMmdShapeNames += source.blendShapeCount;
                    report.Note(renderer.name + "：保守模式保留 MMD 网格全部形变名称、数据与索引");
                    continue;
                }
                string reason = null;
                if (settings.Exclusions.Contains(renderer)) reason = RetentionReason.ExcludedRenderer;
                else if (meshSwaps.Contains(renderer)) reason = RetentionReason.MeshSwap;
                else if (indexedShapeDrivers.Contains(renderer)) reason = RetentionReason.IndexedWeights;
                else if (unknownDriver && settings.ModeFor(renderer) == ProtectionMode.Conservative) reason = RetentionReason.Unknown;
                else if (ResolveRenderers(root.transform, AnimationUtility.CalculateTransformPath(renderer.transform, root.transform)).Count() != 1)
                    reason = RetentionReason.DuplicatePath;
                if (reason != null)
                {
                    preservedShapeTables[renderer] = reason;
                    report.ShapesAfter += source.blendShapeCount;
                    if (mmdRenderers.Contains(renderer)) report.PreservedMmdShapeNames += source.blendShapeCount;
                    report.Note(renderer.name + "：形变表保留，原因 " + reason);
                    continue;
                }
                ProcessRenderer(renderer, source);
            }
            report.DeepAccessoryRenderers = deepAccessories.Count;
            report.PreservedMmdRenderers = mmdRenderers.Count - deepAccessories.Count;
        }

        private void ProcessRenderer(SkinnedMeshRenderer renderer, Mesh source)
        {
            Mesh copy = null;
            try
            {
                int count = source.blendShapeCount;
                var names = Enumerable.Range(0, count).Select(source.GetBlendShapeName).ToArray();
                if (names.Distinct(StringComparer.Ordinal).Count() != names.Length)
                    throw new InvalidOperationException("重复形变名称");
                var weights = Enumerable.Range(0, count).Select(renderer.GetBlendShapeWeight).ToArray();
                // Keep every frame and slot for external MMD/index consumers. In
                // Aggressive, unrelated names can still change with internal curves.
                bool keepMmdTable = mmdRenderers.Contains(renderer);
                // Conservative MMD tables have already returned in ProcessShapes.
                var selected = keepMmdTable ? SelectedAccessoryNames(renderer) : null;
                var accessory = AccessoryTablePolicy(renderer, names, selected);
                if (accessory == AccessoryPolicy.Preserve)
                {
                    preservedShapeTables[renderer] = RetentionReason.AccessorySafety;
                    report.PreservedMmdShapeNames += count;
                    report.ShapesAfter += count;
                    report.Note(renderer.name + "：配件涉及面部、受保护或无法确认的引用，保留形变名称、数据和索引");
                    return;
                }
                if (accessory == AccessoryPolicy.ProcessTable) keepMmdTable = false;
                if (keepMmdTable)
                    report.Note(renderer.name + "：保留 MMD 全表数据与索引，兼容形变默认保留原名");
                bool[] empty;
                Dictionary<int, List<int>> merges;
                var mixedGrids = !keepMmdTable && settings.MergeShapes ? new Dictionary<int, float[]>() : null;
                var scales = !keepMmdTable && settings.MergeProportional ? new Dictionary<int, float>() : null;
                if (keepMmdTable) { empty = new bool[count]; merges = new Dictionary<int, List<int>>(); }
                else PlanShapeReductions(renderer, source, names, weights, out empty, out merges, scales, mixedGrids);
                var mergedAway = new HashSet<int>(merges.Values.SelectMany(group => group));
                Vector3[] dv = null, dn = null, dt = null, ov = null, on = null, ot = null;
                if (merges.Count != 0)
                {
                    dv = new Vector3[source.vertexCount]; dn = new Vector3[source.vertexCount]; dt = new Vector3[source.vertexCount];
                    ov = new Vector3[source.vertexCount]; on = new Vector3[source.vertexCount]; ot = new Vector3[source.vertexCount];
                    if (settings.PruneEmptyShapes)
                        PruneCancelledGroups(renderer, source, names, weights, empty, merges, scales, mergedAway,
                            (dv, dn, dt), (ov, on, ot));
                }
                var freeze = new bool[count];
                var spans = new FrameSpan[count];
                var constants = !keepMmdTable && settings.BakeConstantDrives
                    ? PlanConstantDrives(renderer, source, names, weights, empty, merges, mergedAway, spans) : null;
                int extended = 0;
                bool allowExtended = !keepMmdTable && settings.FreezeShapes && !unknownDriver &&
                    !AmbiguousShapePath(renderer.transform) && FloatBakeStreams(source);
                var outputNames = (string[])names.Clone();
                var renameMap = new Dictionary<string, string>(StringComparer.Ordinal);
                for (int i = 0; i < count; i++)
                {
                    var name = names[i];
                    bool preserve = settings.PreserveShapes.Contains(name) ||
                        fixedShapeNames.TryGetValue(renderer, out var fixedNames) && fixedNames.Contains(name) ||
                        keepMmdTable && CompatibilityShape(name) && (selected == null || !selected.Contains(name)) ||
                        settings.ModeFor(renderer) == ProtectionMode.Conservative && CompatibilityShape(name);
                    bool driven = animated.TryGetValue(renderer, out var used) && used.Contains(name) ||
                        nativeShapes.TryGetValue(renderer, out var native) && native.Contains(name);
                    if (constants != null && constants.Contains(name))
                    {
                        freeze[i] = true;
                        if (!StandardFrame(source, i)) extended++;
                    }
                    else if (!keepMmdTable && settings.FreezeShapes && !preserve && !driven && !empty[i] && !mergedAway.Contains(i))
                    {
                        bool standard = StandardFrame(source, i);
                        freeze[i] = (standard || (allowExtended && !PotentialFaceDrive(name))) &&
                            TryFrameSpan(source, i, weights[i], out spans[i]);
                        if (!freeze[i]) report.Note(renderer.name + "/" + name + "：特殊帧、权重或未确认的驱动，保留形变数据");
                        else if (!standard) extended++;
                    }
                    if (!freeze[i] && !empty[i] && !mergedAway.Contains(i) && !preserve && settings.RenameShapes)
                    {
                        outputNames[i] = NewName();
                        renameMap.Add(name, outputNames[i]);
                    }
                }
                var retained = Enumerable.Range(0, count).Where(i => !freeze[i] && !empty[i] && !mergedAway.Contains(i)).ToArray();
                if (!keepMmdTable && settings.ShuffleShapes && retained.Length > 1)
                    retained = ShuffledIndices(retained.Length).Select(i => retained[i]).ToArray();
                bool shuffled = !retained.SequenceEqual(Enumerable.Range(0, count).Where(i => !freeze[i] && !empty[i] && !mergedAway.Contains(i)));
                if (!freeze.Any(x => x) && !empty.Any(x => x) && merges.Count == 0 && renameMap.Count == 0 && !shuffled)
                { report.ShapesAfter += count; if (keepMmdTable) report.PreservedMmdShapeNames += count; return; }
                copy = Object.Instantiate(source);
                copy.name = settings.RenameAssets ? NewName() : source.name;
                // Zero-weight removals do not change the base mesh. In particular, avoid
                // round-tripping packed position/normal/tangent streams through float arrays.
                int[] baking = Enumerable.Range(0, count).Where(i => freeze[i] && weights[i] != 0f).ToArray();
                if (dv == null && (baking.Length > 0 || retained.Length > 0))
                {
                    dv = new Vector3[source.vertexCount];
                    dn = new Vector3[source.vertexCount];
                    dt = new Vector3[source.vertexCount];
                }
                copy.ClearBlendShapes();
                if (baking.Length > 0)
                {
                    var vertices = source.vertices;
                    var normals = source.normals;
                    var tangents = source.tangents;
                    foreach (int i in baking)
                    {
                        var span = spans[i];
                        BakeFrame(source, i, span.First, span.FirstFactor, vertices, normals, tangents, dv, dn, dt);
                        if (span.Last != span.First)
                            BakeFrame(source, i, span.Last, span.LastFactor, vertices, normals, tangents, dv, dn, dt);
                    }
                    if (vertices.Any(v => !Finite(v)) || normals.Any(v => !Finite(v)) ||
                        tangents.Any(t => !Finite(new Vector3(t.x, t.y, t.z))))
                        throw new InvalidOperationException("Non-finite baked mesh data");
                    copy.vertices = vertices;
                    if (normals.Length == vertices.Length) copy.normals = normals;
                    if (tangents.Length == vertices.Length) copy.tangents = tangents;
                }
                foreach (int i in retained)
                {
                    merges.TryGetValue(i, out var members);
                    float[] grid = null;
                    mixedGrids?.TryGetValue(i, out grid);
                    int frames = grid?.Length ?? source.GetBlendShapeFrameCount(i);
                    for (int frame = 0; frame < frames; frame++)
                    {
                        float weight = grid == null ? source.GetBlendShapeFrameWeight(i, frame) : grid[frame];
                        if (grid != null)
                        {
                            Array.Clear(dv, 0, dv.Length); Array.Clear(dn, 0, dn.Length); Array.Clear(dt, 0, dt.Length);
                            AddFrameSample(source, i, weight, dv, dn, dt, ov, on, ot);
                            foreach (int other in members)
                                AddFrameSample(source, other, weight, dv, dn, dt, ov, on, ot);
                        }
                        else source.GetBlendShapeFrameVertices(i, frame, dv, dn, dt);
                        if (grid == null && members != null)
                            foreach (int other in members)
                            {
                                source.GetBlendShapeFrameVertices(other, frame, ov, on, ot);
                                if (scales != null && scales.TryGetValue(other, out float scale))
                                {
                                    for (int v = 0; v < dv.Length; v++)
                                    { dv[v] += ov[v] * scale; dn[v] += on[v] * scale; dt[v] += ot[v] * scale; }
                                }
                                else
                                    for (int v = 0; v < dv.Length; v++) { dv[v] += ov[v]; dn[v] += on[v]; dt[v] += ot[v]; }
                            }
                        if (members != null && (dv.Any(v => !Finite(v)) || dn.Any(v => !Finite(v)) || dt.Any(v => !Finite(v))))
                            throw new InvalidOperationException("Non-finite synchronized shape sum");
                        copy.AddBlendShapeFrame(outputNames[i], weight, dv, dn, dt);
                    }
                }
                // Keep author-provided bounds; tightening them can cause animation culling.
                copy.bounds = source.bounds;
                Own(copy);
                if (settings.RenameAssets) report.RenamedAssets++;
                renderer.sharedMesh = copy;
                var newIndices = Enumerable.Repeat(-1, count).ToArray();
                for (int i = 0; i < retained.Length; i++)
                {
                    newIndices[retained[i]] = i;
                    renderer.SetBlendShapeWeight(i, weights[retained[i]]);
                }
                shapeRenames[renderer] = renameMap;
                BuildComparison.RecordShapeChanges(renderer, renameMap, names, merges, scales, empty);
                if (constants != null && constants.Count != 0) CommitConstantDrives(renderer, constants);
                if (mergedAway.Count != 0 || empty.Any(x => x))
                {
                    var removals = new Dictionary<string, ShapeRemoval>(StringComparer.Ordinal);
                    for (int i = 0; i < count; i++)
                        if (empty[i]) removals.Add(names[i], ShapeRemoval.Empty);
                    foreach (int i in mergedAway) removals.Add(names[i], ShapeRemoval.Merged);
                    removedShapeCurves[renderer] = removals;
                }
                UpdateDescriptor(renderer, renameMap, newIndices);
                report.FrozenShapes += freeze.Count(x => x);
                report.ExtendedFrozenShapes += extended;
                report.ProportionalMerges += scales?.Count ?? 0;
                report.MultiFrameMerges += merges.Where(p => mixedGrids.ContainsKey(p.Key) ||
                    source.GetBlendShapeFrameCount(p.Key) > 1).Sum(p => p.Value.Count);
                report.PrunedEmptyShapes += empty.Count(x => x);
                report.MergedShapeGroups += merges.Count;
                // Preserve the existing serialized count of redundant inputs folded into leaders.
                report.MergedShapePairs += mergedAway.Count;
                report.RenamedShapes += renameMap.Count;
                if (keepMmdTable)
                {
                    report.PreservedMmdShapeNames += count - renameMap.Count;
                    report.RenamedMmdShapeNames += renameMap.Count;
                }
                if (accessory == AccessoryPolicy.ProcessTable) deepAccessories.Add(renderer);
                if (selected != null) report.RenamedAccessoryShapes += renameMap.Keys.Count(selected.Contains);
                report.ShapesAfter += retained.Length;
                if (shuffled) report.ShuffledShapeMeshes++;
                if (settings.AuditBuild) TraceShapeChanges(renderer, weights, freeze, empty, mergedAway, renameMap);
            }
            catch (Exception exception)
            {
                // No renderer assignment has happened for data-read failures.
                if (copy != null && !owned.Contains(copy)) Object.DestroyImmediate(copy);
                if (renderer.sharedMesh != source) throw;
                preservedShapeTables[renderer] = RetentionReason.Layout;
                report.ShapesAfter += source.blendShapeCount;
                if (mmdRenderers.Contains(renderer)) report.PreservedMmdShapeNames += source.blendShapeCount;
                report.Note(renderer.name + "：" + exception.GetType().Name + "，保留原形变（" + exception.Message + "）");
            }
        }

        private static bool Finite(Vector3 value)
        {
            return !(float.IsNaN(value.x) || float.IsInfinity(value.x) || float.IsNaN(value.y) ||
                float.IsInfinity(value.y) || float.IsNaN(value.z) || float.IsInfinity(value.z));
        }

        private void UpdateDescriptor(SkinnedMeshRenderer renderer, Dictionary<string, string> names, int[] indices)
        {
            var descriptor = root.GetComponent<VRCAvatarDescriptor>();
            if (descriptor == null) return;
            if (descriptor.VisemeSkinnedMesh == renderer)
            {
                var visemes = (string[])(descriptor.VisemeBlendShapes ?? new string[0]).Clone();
                for (int i = 0; i < visemes.Length; i++)
                    if (visemes[i] != null && names.TryGetValue(visemes[i], out var value)) visemes[i] = value;
                descriptor.VisemeBlendShapes = visemes;
                if (descriptor.MouthOpenBlendShapeName != null && names.TryGetValue(descriptor.MouthOpenBlendShapeName, out var mouth))
                    descriptor.MouthOpenBlendShapeName = mouth;
            }
            var eye = descriptor.customEyeLookSettings;
            if (eye.eyelidsSkinnedMesh == renderer && eye.eyelidsBlendshapes != null)
            {
                var result = (int[])eye.eyelidsBlendshapes.Clone();
                for (int i = 0; i < result.Length; i++)
                    if (result[i] >= 0 && result[i] < indices.Length) result[i] = indices[result[i]];
                eye.eyelidsBlendshapes = result;
                descriptor.customEyeLookSettings = eye;
            }
        }

        private void RewriteComponentAssets()
        {
            foreach (var component in root.GetComponentsInChildren<Component>(true))
            {
                if (component == null || component is Transform || component is AvatarBuildObfuscator) continue;
                if (sdkResourceCompletion && component is VRC.SDKBase.IEditorOnly) continue;
                var relativeRoot = component is Animator animator ? animator.transform : root.transform;
                bool mapStrings = parameterNames.Count != 0 || hierarchyPaths.ContainsKey(relativeRoot);
                using (var so = new SerializedObject(component))
                {
                    var p = so.GetIterator(); bool changed = false;
                    var walker = new SerializedReferenceWalker(component);
                    while (walker.Next(p))
                    {
                        if (p.propertyType == SerializedPropertyType.String)
                        {
                            if (!mapStrings) continue;
                            var value = p.stringValue;
                            var mapped = MapSerializedString(component, p, relativeRoot, value);
                            if (mapped != value) { p.stringValue = mapped; changed = true; }
                            continue;
                        }
                        if (p.propertyType != SerializedPropertyType.ObjectReference) continue;
                        var original = p.objectReferenceValue;
                        if (original == null || original is GameObject || original is Component || original is MonoScript) continue;
                        var replacement = CloneAsset(original, relativeRoot);
                        if (original != replacement) { p.objectReferenceValue = replacement; changed = true; }
                    }
                    if (changed) so.ApplyModifiedPropertiesWithoutUndo();
                }
            }
        }

        private Object CloneAsset(Object original, Transform relativeRoot)
        {
            if (original == null || owned.Contains(original)) return original;
            if (sharedAssets.TryGetValue(original, out var imported)) return imported;
            if (original is AnimationClip proxy && IsProxy(proxy))
            {
                // Upstream optimizers can hand us temporary copies of SDK marker clips.
                // Their temporary identity may be destroyed after this pass; recover the
                // registered original so the copied graph retains the SDK's special motion.
                var canonical = nadena.dev.ndmf.ObjectRegistry.GetReference(proxy).Object as AnimationClip;
                report.Note("SDK/内置代理动画保留名称和身份");
                return canonical != null && IsProxy(canonical) ? canonical : original;
            }
            bool animationObject = original is RuntimeAnimatorController || original is AnimatorStateMachine ||
                original is AnimatorState || original is AnimatorTransitionBase || original is StateMachineBehaviour ||
                original is BlendTree || original is AvatarMask || original is AnimationClip;
            bool namedAsset = original is RuntimeAnimatorController || original is BlendTree || original is AvatarMask ||
                original is AnimationClip || original is Mesh || original is Material || original is Texture2D ||
                original is Avatar || original is AudioClip || original is Shader || original is VRCExpressionsMenu || original is VRCExpressionParameters;
            if (!animationObject && !namedAsset) return original;
            // Expression parameters and menu bindings must follow controller parameters
            // even when the user wants to keep the names of the assets themselves.
            bool rewriteExpressions = parameterNames.Count != 0 &&
                (original is VRCExpressionsMenu || original is VRCExpressionParameters);
            if (!settings.RenameAssets && !animationObject && !rewriteExpressions &&
                !(original is Mesh mesh && (settings.ReorderVertices || ProcessUv || NeedsPaletteCopy(mesh))) &&
                !((settings.EmbedNotice || settings.EmbedFingerprint || ProcessTextures) && original is Material)) return original;
            if (original is Texture2D mobile && texturePolicy.Mobile &&
                (!mobile.isReadable || !texturePolicy.CanCopy(mobile.format, false)))
                return RetainMobileTexture(mobile);
            if (original is Texture2D texture && (!texture.isReadable || IsCrunch(texture)))
            {
                report.Note(!sdkResourceCompletion && AllowGeneratedCrunchCopies && texture.isReadable && settings.RenameAssets
                    ? "已推迟处理生成的 Crunch 贴图，SDK 收尾时复查已保存的 NDMF 容器"
                    : "无法安全独立复制的贴图保留原引用，可能不可读或使用 Crunch 压缩");
                return original;
            }
            var map = sharedAssets;
            if (animationObject)
            {
                if (!animationAssets.TryGetValue(relativeRoot, out map))
                    animationAssets[relativeRoot] = map = new Dictionary<Object, Object>();
                else if (map.TryGetValue(original, out var existing)) return existing;
            }
            Object copy;
            try { copy = original is Shader shader ? CopyShader(shader) : CreateAssetCopy(original); }
            catch (OperationCanceledException) { throw; }
            catch (Exception e)
            {
                // A failed animation-graph clone cannot safely be mixed with renamed shape bindings.
                if (animationObject) throw new InvalidOperationException("Cannot safely copy animation graph: " + original.name, e);
                report.Note(original.GetType().Name + "：无法安全复制，保留原资源"); return original;
            }
            if (copy == original) return original;
            if (!(copy is Shader)) copy.name = settings.RenameAssets && namedAsset ? NewName() : original.name;
            map[original] = copy; // Register before walking cyclic state machines or menus.
            if (TrackTextureCopies && original is Texture input && copy is Texture output)
                TrackTextureCopy(input, output, false);
            if (animationObject) copiedAnimationRoots[copy] = relativeRoot;
            nadena.dev.ndmf.ObjectRegistry.TryRegisterReplacedObject(nadena.dev.ndmf.ObjectRegistry.GetReference(original), copy);
            Own(copy, namedAsset);
            if (settings.RenameAssets && namedAsset) report.RenamedAssets++;
            if (original is AnimatorOverrideController overrides)
            {
                // Unity rebuilds native override keys when the base controller changes. Restore
                // overrides after assigning the copied base, using its copied clip identities.
                var target = (AnimatorOverrideController)copy;
                target.runtimeAnimatorController = (RuntimeAnimatorController)CloneAsset(overrides.runtimeAnimatorController, relativeRoot);
                var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                overrides.GetOverrides(pairs);
                target.ApplyOverrides(pairs.Select(pair => new KeyValuePair<AnimationClip, AnimationClip>(
                    (AnimationClip)CloneAsset(pair.Key, relativeRoot),
                    (AnimationClip)CloneAsset(pair.Value, relativeRoot))).ToList());
            }
            else if (original is AnimationClip clip) RewriteClip(clip, (AnimationClip)copy, relativeRoot);
            else if (original is Material material) RewriteMaterialReferences(material, (Material)copy, relativeRoot);
            else if (copy is AvatarMask mask)
            {
                for (int i = 0; i < mask.transformCount; i++)
                {
                    var path = mask.GetTransformPath(i); var mapped = MapPath(path, relativeRoot);
                    if (path != mapped) { mask.SetTransformPath(i, mapped); report.RewrittenPaths++; }
                }
            }
            else if (!(original is Mesh || original is Texture2D || original is Avatar || original is AudioClip || original is Shader))
                RewriteSerializedReferences(original, copy, relativeRoot);
            RewriteAnimatorNames(copy);
            return copy;
        }

        private readonly struct TextureSlot
        {
            public readonly int Property;
            public readonly Texture Texture;
            public readonly Vector2 Scale, Offset;

            public TextureSlot(Material source, int property)
            {
                Property = property;
                Texture = source.GetTexture(property);
                Scale = source.GetTextureScale(property);
                Offset = source.GetTextureOffset(property);
            }
        }

        private void RewriteMaterialReferences(Material source, Material copy, Transform relativeRoot, int[] properties = null)
        {
            // In-place SDK rewrites must capture every slot before changing the shader.
            properties = properties ?? source.GetTexturePropertyNameIDs();
            var textures = new TextureSlot[properties.Length];
            for (int i = 0; i < properties.Length; i++) textures[i] = new TextureSlot(source, properties[i]);
            var sourceShader = source.shader;
            if (sourceShader != null)
            {
                var shader = (Shader)CloneAsset(sourceShader, relativeRoot);
                if (copy.shader != shader) copy.shader = shader;
            }
            // SDK completion revisits owned materials in place. Unity's native
            // property vectors do not support assigning themselves as the source.
            if (copy != source) copy.CopyPropertiesFromMaterial(source);
            foreach (var binding in textures)
            {
                // SerializedObject assignments on a saved material can silently discard an
                // unsaved generated texture. Such textures are intentionally retained when
                // unreadable; native Material setters keep them until NDMF serializes the graph.
                var replacement = (Texture)CloneAsset(binding.Texture, relativeRoot);
                if (copy.GetTexture(binding.Property) != replacement) copy.SetTexture(binding.Property, replacement);
                if (copy.GetTextureScale(binding.Property) != binding.Scale) copy.SetTextureScale(binding.Property, binding.Scale);
                if (copy.GetTextureOffset(binding.Property) != binding.Offset) copy.SetTextureOffset(binding.Property, binding.Offset);
                if (copy.GetTexture(binding.Property) != replacement)
                    throw new InvalidOperationException("Material texture reference was not retained: " + binding.Property);
            }
        }

        private void RewriteSerializedReferences(Object source, Object copy, Transform relativeRoot)
        {
            using (var read = new SerializedObject(source))
            using (var write = new SerializedObject(copy))
            {
                var p = read.GetIterator();
                var walker = new SerializedReferenceWalker(source);
                bool changed = false;
                while (walker.Next(p))
                {
                    // Names have already been assigned on the new asset. Copying all
                    // source strings again would silently restore m_Name on materials,
                    // controllers, BlendTrees and expression assets.
                    if (p.propertyType == SerializedPropertyType.String)
                    {
                        string path = p.propertyPath;
                        if (path == "m_Name") continue;
                        var targetString = write.FindProperty(path);
                        if (targetString == null) continue;
                        var mapped = MapSerializedString(source, p, relativeRoot, p.stringValue);
                        if (targetString.stringValue != mapped) { targetString.stringValue = mapped; changed = true; }
                        continue;
                    }
                    if (p.propertyType != SerializedPropertyType.ObjectReference) continue;
                    var original = p.objectReferenceValue;
                    if (original == null) continue;
                    var replacement = CloneAsset(original, relativeRoot);
                    // Always resolve from source, including implicit child copies. Avoid
                    // rewriting matching fields already transferred by CopySerialized.
                    var target = write.FindProperty(p.propertyPath);
                    if (target != null && target.objectReferenceValue != replacement)
                    { target.objectReferenceValue = replacement; changed = true; }
                }
                if (changed) write.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private void RewriteClip(AnimationClip source, AnimationClip copy, Transform relativeRoot)
        {
            var oldBindings = new List<EditorCurveBinding>();
            var newBindings = new List<EditorCurveBinding>();
            var curves = new List<AnimationCurve>();
            var bindings = ReadBindings(source);
            bool removedConstant = false;
            foreach (var binding in bindings.Floats)
            {
                if (RemoveConstantDriveBinding(source, relativeRoot, binding))
                {
                    oldBindings.Add(binding); removedConstant = true; continue;
                }
                if (RemoveShapeBinding(binding, relativeRoot)) { oldBindings.Add(binding); continue; }
                var mapped = MapBinding(binding, relativeRoot);
                if (mapped.propertyName == binding.propertyName && mapped.path == binding.path) continue;
                oldBindings.Add(binding); newBindings.Add(mapped);
                curves.Add(AnimationUtility.GetEditorCurve(source, binding));
            }
            if (oldBindings.Count > 0)
            {
                AnimationUtility.SetEditorCurves(copy, oldBindings.ToArray(), new AnimationCurve[oldBindings.Count]);
                AnimationUtility.SetEditorCurves(copy, newBindings.ToArray(), curves.ToArray());
            }
            var objectBindings = bindings.Objects;
            var mappedObjectBindings = objectBindings.Select(b => MapBinding(b, relativeRoot)).ToArray();
            var objectCurves = new ObjectReferenceKeyframe[objectBindings.Length][];
            for (int i = 0; i < objectBindings.Length; i++)
            {
                var values = AnimationUtility.GetObjectReferenceCurve(source, objectBindings[i]);
                for (int f = 0; f < values.Length; f++) values[f].value = CloneAsset(values[f].value, relativeRoot);
                objectCurves[i] = values;
            }
            if (objectBindings.Length > 0)
            {
                AnimationUtility.SetObjectReferenceCurves(copy, objectBindings, new ObjectReferenceKeyframe[objectBindings.Length][]);
                AnimationUtility.SetObjectReferenceCurves(copy, mappedObjectBindings, objectCurves);
            }
            // Deleting then re-adding mapped bindings temporarily changes clip length.
            // Restore source timing and events even if the intermediate clip was empty.
            var clipSettings = AnimationUtility.GetAnimationClipSettings(removedConstant ? source : copy);
            if (clipSettings.additiveReferencePoseClip != null)
                clipSettings.additiveReferencePoseClip = (AnimationClip)CloneAsset(clipSettings.additiveReferencePoseClip, relativeRoot);
            if (removedConstant || clipSettings.additiveReferencePoseClip != null)
                AnimationUtility.SetAnimationClipSettings(copy, clipSettings);
            var events = AnimationUtility.GetAnimationEvents(source);
            foreach (var evt in events) evt.objectReferenceParameter = CloneAsset(evt.objectReferenceParameter, relativeRoot);
            if (events.Length > 0) AnimationUtility.SetAnimationEvents(copy, events);
        }

        private EditorCurveBinding MapBinding(EditorCurveBinding binding, Transform relativeRoot)
        {
            var path = MapPath(binding.path, relativeRoot);
            if (IsShapeBinding(binding))
            {
                var targets = ResolveRenderers(relativeRoot, sdkResourceCompletion ? path : binding.path);
                if (targets.Count() == 1 && shapeRenames.TryGetValue(targets.First(), out var names) &&
                    names.TryGetValue(binding.propertyName.Substring(11), out var name)) binding.propertyName = "blendShape." + name;
            }
            if (binding.type == typeof(Animator)) binding.propertyName = MapParameter(binding.propertyName);
            if (path != binding.path) { binding.path = path; report.RewrittenPaths++; }
            return binding;
        }

        private static bool IsProxy(AnimationClip clip)
        {
            var path = AssetDatabase.GetAssetPath(clip).Replace('\\', '/');
            return clip.name.StartsWith("proxy_", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("Packages/com.vrchat.", StringComparison.Ordinal) ||
                path.IndexOf("/VRCSDK/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                path == "Resources/unity_builtin_extra" || path == "Library/unity default resources";
        }

        private Material CreateMaterialCopy(Material source)
        {
            // The first user resolves the shader in the usual order. Later users can start
            // with the same build shader, avoiding a second initialization of its property sheet.
            // Keep variant inheritance and unresolved or retained shaders on the original route.
            var shader = source.shader;
            if (shader == null || source.isVariant || !sharedAssets.TryGetValue(shader, out var mapped) ||
                !(mapped is Shader target) || target == null || target == shader || !owned.Contains(target))
                return new Material(source);

            var copy = new Material(target);
            try
            {
                // AssetSaver may inspect this material before texture references are remapped.
                copy.CopyPropertiesFromMaterial(source);
                return copy;
            }
            catch (Exception error)
            {
                Object.DestroyImmediate(copy);
                if (error is OperationCanceledException) throw;
                return new Material(source);
            }
        }

        private Object CreateAssetCopy(Object source)
        {
            if (texturePolicy.Mobile && source is Texture2D image) return CopyMobileTexture(image);
            Object copy;
            // Instantiate recursively duplicates Unity's native strong references inside NDMF's
            // temporary controller graphs and can emit kStrongPPtrMask assertions. CopySerialized
            // preserves all fields without implicitly cloning that graph; our explicit traversal
            // below then replaces every supported reference, including cycles and overrides.
            if (source is AnimatorOverrideController) return new AnimatorOverrideController();
            if (source is AnimatorController) copy = new AnimatorController();
            else if (source is AnimatorStateMachine) copy = new AnimatorStateMachine();
            else if (source is AnimatorState) copy = new AnimatorState();
            else if (source is AnimatorStateTransition) copy = new AnimatorStateTransition();
            else if (source is AnimatorTransition) copy = new AnimatorTransition();
            else if (source is BlendTree) copy = new BlendTree();
            else if (source is AvatarMask) copy = new AvatarMask();
            else if (source is AnimationClip) copy = new AnimationClip();
            else if (source is ScriptableObject) copy = ScriptableObject.CreateInstance(source.GetType());
            else if (source is Material material) return CreateMaterialCopy(material);
            else return Object.Instantiate(source);
            EditorUtility.CopySerialized(source, copy);
            return copy;
        }

        private void Own(Object value, bool namedAsset = true)
        {
            if (settings.AuditBuild && namedAsset && settings.RenameAssets) assignedAssetNames[value] = value.name;
            owned.Add(value); report.CopiedObjects++;
            if (sdkResourceCompletion) SaveSdkResource(value);
            else saveAsset?.Invoke(value);
        }

        private string NewName()
        {
            string value;
            do { value = names.Next(); } while (!usedNames.Add(value));
            return value;
        }
    }
}
