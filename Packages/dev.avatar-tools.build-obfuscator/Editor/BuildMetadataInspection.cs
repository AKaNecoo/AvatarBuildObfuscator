// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    [Serializable]
    public sealed class BuildMetadataResult
    {
        public int materials, noticeMaterials, fingerprintMaterials, hierarchyNotices, hierarchyFingerprints, invalidFingerprints;
        public List<string> fingerprints = new List<string>();
        [NonSerialized] public DeliveryInspection delivery;
        public List<string> matchingReports = new List<string>();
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

    public static class BuildMetadataInspection
    {
        public static string ReportsFolder => Path.Combine(Path.GetDirectoryName(Application.dataPath), "Library/AvatarBuildObfuscator/Reports");
        internal static IEnumerable<FileInfo> ReportHistory()
        {
            if (!Directory.Exists(ReportsFolder)) return Array.Empty<FileInfo>();
            return new DirectoryInfo(ReportsFolder).GetFiles("*.json")
                .Where(f => Regex.IsMatch(f.Name, @"\A[0-9a-f]{32}(-[0-9a-f]{32})?\.json\z"));
        }
        internal static Object[] Dependencies(GameObject avatar) => CollectDependencies(avatar, null);

        // Count serialized slots while walking each owner once. Reusing a material
        // on two renderers does not create a second copy of its texture slots.
        internal static Object[] CollectDependencies(GameObject avatar, Dictionary<Texture, int> references,
            Dictionary<Object, int> layoutUsers = null)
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
                        if (dependency != null && !(dependency is GameObject || dependency is Component || dependency is MonoScript))
                            queue.Enqueue(dependency);
                    }
                }
            }
            return visited.ToArray();
        }

        public static BuildMetadataResult Inspect(GameObject avatar, IEnumerable<Material> materials = null, bool matchLocalReports = true)
            => InspectCore(avatar, materials, matchLocalReports, true);

        internal static BuildMetadataResult InspectForAudit(GameObject avatar, IEnumerable<Material> materials)
            => InspectCore(avatar, materials, false, false);

        private static BuildMetadataResult InspectCore(GameObject avatar, IEnumerable<Material> materials, bool matchLocalReports, bool readDelivery)
        {
            if (avatar == null) throw new ArgumentNullException(nameof(avatar));
            var result = new BuildMetadataResult();
            var all = (materials ?? Dependencies(avatar).OfType<Material>())
                .Where(m => m != null).Distinct().ToArray();
            result.materials = all.Length;
            if (readDelivery)
            {
                result.delivery = new DeliveryInspection();
                result.delivery.ReadHierarchy(avatar);
            }
            foreach (var material in all)
            {
                result.delivery?.ReadMaterial(material);
                if (!string.IsNullOrEmpty(material.GetTag(GuardProcessor.NoticeTag, false, ""))) result.noticeMaterials++;
                string value = material.GetTag(GuardProcessor.FingerprintTag, false, "");
                if (value.Length > 0) { result.fingerprintMaterials++; AddFingerprint(result, value); }
            }
            foreach (var t in avatar.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == OwnershipNotice.Chinese || t.name == OwnershipNotice.Japanese ||
                    t.name == "AUTHORIZATION_NOTICE: " + OwnershipNotice.English) result.hierarchyNotices++;
                const string prefix = "BUILD_FINGERPRINT_";
                if (t.name.StartsWith(prefix, StringComparison.Ordinal))
                { result.hierarchyFingerprints++; AddFingerprint(result, t.name.Substring(prefix.Length)); }
            }
            if (!matchLocalReports || result.fingerprints.Count == 0) return result;
            foreach (var file in ReportHistory().OrderByDescending(f => f.LastWriteTimeUtc))
            {
                string fingerprint = file.Name.Substring(0, 32);
                if (!result.fingerprints.Contains(fingerprint)) continue;
                try
                {
                    var report = JsonUtility.FromJson<GuardReport>(File.ReadAllText(file.FullName));
                    if (report != null && report.BuildFingerprint == fingerprint) result.matchingReports.Add(file.FullName);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { }
            }
            return result;
        }

        private static void AddFingerprint(BuildMetadataResult result, string value)
        {
            // Do not allow model metadata to become an arbitrary file path.
            if (Regex.IsMatch(value, "\\A[0-9a-f]{32}\\z") && !result.fingerprints.Contains(value)) result.fingerprints.Add(value);
            else if (!Regex.IsMatch(value, "\\A[0-9a-f]{32}\\z")) result.invalidFingerprints++;
        }
    }
}
