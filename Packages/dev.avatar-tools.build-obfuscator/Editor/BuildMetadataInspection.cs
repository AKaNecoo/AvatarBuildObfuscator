// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    [Serializable]
    public sealed class MetadataReadback
    {
        // Counts and flags only. Never persist labels, contact text or encoded names.
        public int Version;
        public int InvalidFingerprints, InvalidNotices, MissingFingerprints, MissingNotices;
        public bool FingerprintConflict, NoticeConflict, DuplicateHierarchy;
        public bool DeliveryWritten, DeliveryConflict, IncompleteDelivery, DuplicateDelivery, CrossChannelConflict;
        public int InvalidDeliveryLabels, DeliveryHierarchyPairs, DeliveryMaterialPairs;
        public int ExpectedDeliveryMaterials, MissingDeliveryMaterials;

        public int Issues => InvalidFingerprints + InvalidNotices + MissingFingerprints + MissingNotices +
            (FingerprintConflict ? 1 : 0) + (NoticeConflict ? 1 : 0) + (DuplicateHierarchy ? 1 : 0) +
            (DeliveryConflict ? 1 : 0) + (IncompleteDelivery ? 1 : 0) + (DuplicateDelivery ? 1 : 0);
    }

    [Serializable]
    public sealed class BuildMetadataResult
    {
        public int materials, noticeMaterials, fingerprintMaterials, hierarchyNotices, hierarchyFingerprints, invalidFingerprints;
        public List<string> fingerprints = new List<string>();
        public MetadataReadback readback = new MetadataReadback { Version = 1 };
        [NonSerialized] public DeliveryInspection delivery;
        public List<string> matchingReports = new List<string>();
        public bool CanLookup => fingerprints.Count == 1 && invalidFingerprints == 0 && !readback.FingerprintConflict &&
            !readback.DuplicateHierarchy && !readback.NoticeConflict && readback.InvalidNotices == 0 &&
            !readback.DeliveryConflict && !readback.DuplicateDelivery && readback.InvalidDeliveryLabels == 0;
    }

    // Visit only object and string fields. Do not descend into strings (one
    // property per character) or revisit shared managed data on the same host.
    internal struct SerializedReferenceWalker
    {
        private readonly bool material;
        private readonly bool skin;
        private readonly bool clip;
        private HashSet<long> visited;
        private bool first;
        internal bool HasManagedReferences => visited != null;

        internal SerializedReferenceWalker(Object target)
        {
            material = target is Material;
            skin = target is SkinnedMeshRenderer;
            clip = target is AnimationClip;
            visited = null;
            first = true;
        }

        internal bool Next(SerializedProperty field)
        {
            bool children = first;
            first = false;
            while (field.Next(children))
            {
                children = false;
                switch (field.propertyType)
                {
                    case SerializedPropertyType.ObjectReference:
                    case SerializedPropertyType.String:
                        return true;
                    case SerializedPropertyType.ManagedReference:
                        if (visited == null) visited = new HashSet<long>();
                        children = visited.Add(field.managedReferenceId);
                        break;
                    case SerializedPropertyType.ExposedReference:
                        children = true;
                        break;
                    case SerializedPropertyType.Generic:
                        children = true;
                        // Only known numeric tables can be omitted. Keep texture
                        // environments, object curves, events and custom arrays.
                        // The dependency and SDK repair passes ignore Transform and
                        // MonoScript references. Never skip object curves, bindings,
                        // clip settings (additive pose), events or unknown containers.
                        if ((skin || clip) && field.depth == 0)
                        {
                            string table = field.propertyPath;
                            if (skin)
                                children = table != "m_Bones" && table != "m_BlendShapeWeights";
                            else
                                children = table != "m_PositionCurves" && table != "m_RotationCurves" &&
                                    table != "m_ScaleCurves" && table != "m_EulerCurves" &&
                                    table != "m_FloatCurves" && table != "m_EditorCurves" &&
                                    table != "m_EulerEditorCurves";
                        }
                        else if (material && field.depth == 1)
                        {
                            string path = field.propertyPath;
                            children = path != "m_SavedProperties.m_Floats" &&
                                path != "m_SavedProperties.m_Ints" && path != "m_SavedProperties.m_Colors";
                        }
                        break;
                }
            }
            return false;
        }
    }

    public static partial class BuildMetadataInspection
    {
        internal static Object[] Dependencies(GameObject avatar) => CollectDependencies(avatar, null);

        // Count serialized slots while walking each owner once. Reusing a material
        // on two renderers does not create a second copy of its texture slots.
        internal static Object[] CollectDependencies(GameObject avatar, Dictionary<Texture, int> references,
            Dictionary<Object, int> layoutUsers = null, HashSet<Object> owned = null, HashSet<Object> closed = null)
        {
            var visited = new HashSet<Object>();
            var queue = new Queue<Object>(avatar.GetComponentsInChildren<Component>(true).Where(c => c != null && !(c is Transform) && !(c is AvatarBuildObfuscator)));
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                if (current == null || !visited.Add(current)) continue;
                if (current is Texture || current is AudioClip || current is Mesh || current is Avatar || current is Shader) continue;
                if (!(current is Component || current is RuntimeAnimatorController || current is ScriptableObject || current is AnimationClip || current is Material ||
                    current is AnimatorStateMachine || current is AnimatorState || current is AnimatorTransitionBase || current is BlendTree)) continue;
                // The SDK repair pass uses this same walker and ignores the same scene/script
                // links. Only a native graph owner with exclusively owned dependencies is
                // complete. A serialization callback can invalidate earlier observations.
                bool checkOwner = false;
                if (closed != null && owned != null)
                {
                    if (current is ISerializationCallbackReceiver) closed.Clear();
                    var type = current.GetType();
                    checkOwner = (type == typeof(AnimatorController) || type == typeof(AnimatorOverrideController) ||
                        type == typeof(AnimationClip) || type == typeof(AnimatorStateMachine) ||
                        type == typeof(AnimatorState) || type == typeof(AnimatorTransition) ||
                        type == typeof(AnimatorStateTransition) || type == typeof(BlendTree)) && owned.Contains(current);
                }
                using (var serialized = new SerializedObject(current))
                {
                    var property = serialized.GetIterator();
                    var walker = new SerializedReferenceWalker(current);
                    while (walker.Next(property))
                    {
                        if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                        var dependency = property.objectReferenceValue;
                        if (layoutUsers != null && (dependency is Mesh || dependency is Material) && dependency != null)
                        {
                            layoutUsers.TryGetValue(dependency, out int uses);
                            layoutUsers[dependency] = uses + 1;
                        }
                        if (references != null && dependency is Texture texture && texture != null)
                        {
                            references.TryGetValue(texture, out int count);
                            references[texture] = count + 1;
                        }
                        if (dependency == null || dependency is GameObject || dependency is Component || dependency is MonoScript) continue;
                        queue.Enqueue(dependency);
                        if (checkOwner && !owned.Contains(dependency)) checkOwner = false;
                    }
                    // A managed child may implement callbacks independently of its host.
                    if (closed != null && walker.HasManagedReferences) { closed.Clear(); checkOwner = false; }
                }
                if (checkOwner) closed.Add(current);
            }
            return visited.ToArray();
        }

        public static BuildMetadataResult Inspect(GameObject avatar, IEnumerable<Material> materials = null, bool matchLocalReports = true)
            => InspectCore(avatar, materials, matchLocalReports);

        internal static BuildMetadataResult InspectCore(GameObject avatar, IEnumerable<Material> materials, bool matchLocalReports,
            HashSet<Object> owned = null, string expectedFingerprint = null, string expectedNotice = null, bool delivered = false)
        {
            if (avatar == null) throw new ArgumentNullException(nameof(avatar));
            var result = new BuildMetadataResult { delivery = new DeliveryInspection() };
            var readback = result.readback;
            var all = (materials ?? Dependencies(avatar).OfType<Material>())
                .Where(m => m != null).Distinct().ToArray();
            result.materials = all.Length;
            var hierarchy = avatar.GetComponentsInChildren<Transform>(true);
            result.delivery.ReadHierarchy(avatar, hierarchy);
            string firstNotice = null;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var material in all)
            {
                bool copy = owned != null && owned.Contains(material);
                bool hasPair = result.delivery.ReadMaterial(material);
                if (delivered && copy && material.shader != null)
                {
                    readback.ExpectedDeliveryMaterials++;
                    if (!hasPair) readback.MissingDeliveryMaterials++;
                }
                string value = material.GetTag(GuardProcessor.FingerprintTag, false, "");
                if (value.Length > 0) { result.fingerprintMaterials++; AddFingerprint(value); }
                else if (copy && expectedFingerprint != null) readback.MissingFingerprints++;
                string notice = material.GetTag(GuardProcessor.NoticeTag, false, "");
                if (notice.Length == 0)
                {
                    if (copy && expectedNotice != null) readback.MissingNotices++;
                    continue;
                }
                result.noticeMaterials++;
                if (firstNotice == null) firstNotice = notice;
                if (notice != firstNotice || (copy && expectedNotice != null && expectedNotice != notice))
                    readback.NoticeConflict = true;
                // The optional fingerprint is also the last field of the material notice.
                // Never use arbitrary notice text as a report lookup key.
                const string marker = "\nBuild fingerprint: ";
                int at = notice.LastIndexOf(marker, StringComparison.Ordinal);
                if (at < 0 || !notice.Contains(OwnershipNotice.Chinese) || !notice.Contains(OwnershipNotice.English) ||
                    !notice.Contains(OwnershipNotice.Japanese)) readback.InvalidNotices++;
                else if (notice.Substring(at + marker.Length) != value) readback.NoticeConflict = true;
            }
            int languages = 0;
            Transform metadataParent = null;
            foreach (var t in hierarchy)
            {
                string name = t.name;
                int bit = name == OwnershipNotice.Chinese ? 1 : name == OwnershipNotice.Japanese ? 2 :
                    name == "AUTHORIZATION_NOTICE: " + OwnershipNotice.English ? 4 : 0;
                const string prefix = "BUILD_FINGERPRINT_";
                if (bit != 0)
                {
                    if ((languages & bit) != 0) readback.DuplicateHierarchy = true;
                    languages |= bit;
                    result.hierarchyNotices++;
                }
                else if (name.StartsWith(prefix, StringComparison.Ordinal))
                {
                    if (++result.hierarchyFingerprints > 1) readback.DuplicateHierarchy = true;
                    AddFingerprint(name.Substring(prefix.Length));
                }
                else continue;
                if (t == avatar.transform || (metadataParent != null && metadataParent != t.parent))
                    readback.DuplicateHierarchy = true;
                metadataParent = t.parent;
            }
            if ((expectedNotice != null || result.noticeMaterials != 0 || languages != 0) && languages != 7)
                readback.MissingNotices++;
            if ((expectedFingerprint != null || result.fingerprintMaterials != 0) && result.hierarchyFingerprints == 0)
                readback.MissingFingerprints++;
            readback.InvalidFingerprints = result.invalidFingerprints;
            readback.FingerprintConflict = seen.Count > 1 || (expectedFingerprint != null && seen.Any(id => id != expectedFingerprint));
            var delivery = result.delivery;
            readback.DeliveryWritten = delivered;
            readback.DeliveryHierarchyPairs = delivery.HierarchyPairs;
            readback.DeliveryMaterialPairs = delivery.MaterialPairs;
            readback.InvalidDeliveryLabels = delivery.Malformed;
            readback.DuplicateDelivery = delivery.Duplicate;
            readback.DeliveryConflict = delivery.Conflict;
            readback.CrossChannelConflict = delivery.CrossChannelConflict;
            readback.IncompleteDelivery = delivery.Incomplete || (delivered &&
                (delivery.HierarchyPairs != 1 || readback.MissingDeliveryMaterials != 0));
            if (matchLocalReports && result.CanLookup)
                result.matchingReports.AddRange(FindReports(result.fingerprints[0]).Select(file => file.FullName));
            return result;

            void AddFingerprint(string value)
            {
                if (!ValidFingerprint(value)) result.invalidFingerprints++;
                else if (seen.Add(value)) result.fingerprints.Add(value);
            }
        }
    }
}
