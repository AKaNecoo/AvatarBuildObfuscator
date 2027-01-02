// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class GuardProcessor
    {
        // VRChat supplies these by their exact protocol names. Custom aliases used by
        // the SDK fallback controllers are also contractual rather than user labels.
        private static readonly HashSet<string> ReservedParameters = new HashSet<string>(StringComparer.Ordinal)
        {
            "IsLocal", "PreviewMode", "Viseme", "Voice", "GestureLeft", "GestureRight",
            "GestureLeftWeight", "GestureRightWeight", "AngularY", "VelocityX", "VelocityY", "VelocityZ",
            "VelocityMagnitude", "Upright", "Grounded", "Seated", "AFK", "TrackingType", "VRMode",
            "MuteSelf", "InStation", "Earmuffs", "IsOnFriendsList", "AvatarVersion", "IsAnimatorEnabled",
            "ScaleModified", "ScaleFactor", "ScaleFactorInverse", "EyeHeightAsMeters", "EyeHeightAsPercent",
            "VRCEmote", "VRCFaceBlendH", "VRCFaceBlendV"
        };
        private readonly Dictionary<string, string> parameterNames = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly HashSet<Object> namedAnimatorObjects = new HashSet<Object>();

        private static IEnumerable<AnimatorController> BaseControllers(RuntimeAnimatorController controller)
        {
            var visited = new HashSet<RuntimeAnimatorController>();
            while (controller != null && visited.Add(controller))
            {
                if (controller is AnimatorController ac) { yield return ac; yield break; }
                controller = (controller as AnimatorOverrideController)?.runtimeAnimatorController;
            }
        }

        private bool KeepParameter(string value)
        {
            if (string.IsNullOrEmpty(value) || ReservedParameters.Contains(value)) return true;
            foreach (var pattern in settings.PreserveParameters)
            {
                if (string.IsNullOrEmpty(pattern)) continue;
                if (pattern.EndsWith("*", StringComparison.Ordinal)
                    ? value.StartsWith(pattern.Substring(0, pattern.Length - 1), StringComparison.Ordinal)
                    : value == pattern) return true;
            }
            // These are published OSC/face-tracking interfaces. Renaming them without
            // changing the external sender is a known functional break in either mode.
            if (value.StartsWith("FT/v2/", StringComparison.Ordinal) || value.StartsWith("Drive/FT/", StringComparison.Ordinal) ||
                value.StartsWith("v2/", StringComparison.Ordinal) || value.StartsWith("VRCFaceTracking/", StringComparison.Ordinal)) return true;
            return settings.GlobalMode == ProtectionMode.Conservative && value.StartsWith("FT/", StringComparison.Ordinal);
        }

        private void PlanParameterNames()
        {
            if (!settings.RenameParameters) return;
            if (unknownDriver && settings.GlobalMode == ProtectionMode.Conservative)
            { report.Note("未知驱动：保守模式保留运行参数与动画内部名称"); return; }
            var all = new HashSet<string>(controllers.SelectMany(BaseControllers).Distinct().SelectMany(c => c.parameters).Select(p => p.name), StringComparer.Ordinal);
            var synced = new HashSet<string>(StringComparer.Ordinal);
            foreach (var d in root.GetComponentsInChildren<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>(true))
            {
                foreach (var p in d.expressionParameters?.parameters ?? Array.Empty<VRCExpressionParameters.Parameter>())
                {
                    if (p == null || string.IsNullOrEmpty(p.name)) continue;
                    all.Add(p.name);
                    if (p.networkSynced) synced.Add(p.name);
                }
            }
            // SDK 3.11 matches synced parameters by name across platform builds.
            // Also preserve the base of any PhysBone parameter family that uses one.
            bool KeepName(string name) => synced.Contains(name) || KeepParameter(name);
            var prefixes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var component in AnalysisComponents)
            {
                if (component == null) continue;
                var type = component.GetType().FullName ?? "";
                if (!type.StartsWith("VRC.SDK3.Dynamics.", StringComparison.Ordinal)) continue;
                using (var so = new SerializedObject(component))
                {
                    var p = so.FindProperty("parameter");
                    if (p == null || p.propertyType != SerializedPropertyType.String || string.IsNullOrEmpty(p.stringValue)) continue;
                    all.Add(p.stringValue);
                    if (type.Contains("PhysBone")) prefixes.Add(p.stringValue);
                }
            }
            foreach (var value in all) if (value != null) usedNames.Add(value);
            foreach (var prefix in prefixes.OrderByDescending(x => x.Length).ThenBy(x => x, StringComparer.Ordinal))
            {
                if (KeepName(prefix) || all.Any(x => x != null && x.StartsWith(prefix + "_", StringComparison.Ordinal) && KeepName(x))) continue;
                parameterNames[prefix] = NewName();
            }
            foreach (var name in all.Where(x => !string.IsNullOrEmpty(x)).OrderBy(x => x, StringComparer.Ordinal))
            {
                if (KeepName(name) || prefixes.Contains(name) || parameterNames.ContainsKey(name)) continue;
                var prefix = prefixes.OrderByDescending(x => x.Length).FirstOrDefault(x => name.StartsWith(x + "_", StringComparison.Ordinal));
                if (prefix != null)
                {
                    if (parameterNames.TryGetValue(prefix, out var mapped)) parameterNames[name] = mapped + name.Substring(prefix.Length);
                    continue;
                }
                parameterNames[name] = NewName();
            }
            report.RenamedParameters = parameterNames.Count;
            if (synced.Count > 0) report.Note("保留 " + synced.Count + " 个网络同步参数的原名，以兼容跨平台构建");
            if (all.Any(KeepParameter)) report.Note("VRChat 内置参数、明确的面捕/OSC 接口及手动保留参数维持契约名称");
        }

        private string MapParameter(string value)
        { return value != null && parameterNames.TryGetValue(value, out var result) ? result : value; }

        private string MapSerializedString(Object owner, SerializedProperty p, Transform relativeRoot, string value)
        {
            if (parameterNames.Count == 0 && hierarchyPaths.Count == 0) return value;
            var type = owner.GetType().FullName ?? "";
            string field = null;
            if (hierarchyPaths.Count != 0 && type.StartsWith("VRC.", StringComparison.Ordinal))
            {
                field = p.name;
                if (field == "SourcePath") return MapPath(value, relativeRoot);
            }
            // Most controller strings and visible labels are absent from the map.
            // Only materialize field names and paths for plausible parameter uses.
            if (value == null || !parameterNames.TryGetValue(value, out var mapped)) return value;
            field = field ?? p.name;
            if (owner is VRCExpressionParameters && field == "name" && p.propertyPath.StartsWith("parameters.", StringComparison.Ordinal))
                return mapped;
            if (owner is VRCExpressionsMenu && field == "name")
            {
                var path = p.propertyPath;
                if (path.Contains(".parameter.") || path.Contains(".subParameters.")) return mapped;
            }
            if (type.Contains("AvatarParameterDriver") && (field == "name" || field == "source") &&
                p.propertyPath.StartsWith("parameters.", StringComparison.Ordinal)) return mapped;
            if (type.StartsWith("VRC.SDK3.Dynamics.", StringComparison.Ordinal) && field == "parameter") return mapped;
            // Unknown custom drivers are permitted in Aggressive; update explicit parameter
            // fields, but never indiscriminately replace all user-facing strings.
            if (settings.GlobalMode == ProtectionMode.Aggressive && (field == "parameter" || field == "parameterName")) return mapped;
            return value;
        }

        private bool RemapParameter(string value, out string mapped)
        {
            mapped = MapParameter(value);
            return mapped != value;
        }

        private void RewriteAnimatorNames(Object copy)
        {
            if (!namedAnimatorObjects.Add(copy)) return;
            bool graphNames = settings.RenameAnimatorInternals && (!unknownDriver || settings.GlobalMode == ProtectionMode.Aggressive);
            bool parametersEnabled = parameterNames.Count != 0;
            if (copy is AnimatorController controller)
            {
                // Native array setters rewrite the entire table. Late SDK controllers
                // often reference only protocol names or already remapped parameters.
                if (parametersEnabled)
                {
                    var parameters = controller.parameters;
                    bool changed = false;
                    foreach (var p in parameters)
                        if (RemapParameter(p.name, out var name)) { p.name = name; changed = true; }
                    if (changed) controller.parameters = parameters;
                }
                if (graphNames)
                {
                    var layers = controller.layers;
                    bool changed = false;
                    foreach (var layer in layers)
                        if (!sdkResourceCompletion || !UsernameNameGenerator.IsGeneratedName(layer.name))
                        { layer.name = NewName(); report.RenamedAnimatorNames++; changed = true; }
                    if (changed) controller.layers = layers;
                }
                // The graph has been deep-copied. Do this before a containing
                // AnimatorOverrideController binds its copied clip keys.
                if (settings.ReorderAnimator) ReorderAnimatorController(controller);
            }
            if (parametersEnabled && copy is AnimatorState state)
            {
                if (RemapParameter(state.speedParameter, out var name)) state.speedParameter = name;
                if (RemapParameter(state.cycleOffsetParameter, out name)) state.cycleOffsetParameter = name;
                if (RemapParameter(state.mirrorParameter, out name)) state.mirrorParameter = name;
                if (RemapParameter(state.timeParameter, out name)) state.timeParameter = name;
            }
            if (parametersEnabled && copy is AnimatorTransitionBase transition)
            {
                var conditions = transition.conditions;
                bool changed = false;
                for (int i = 0; i < conditions.Length; i++)
                    if (RemapParameter(conditions[i].parameter, out var name)) { conditions[i].parameter = name; changed = true; }
                if (changed) transition.conditions = conditions;
            }
            if (parametersEnabled && copy is BlendTree tree)
            {
                if (RemapParameter(tree.blendParameter, out var name)) tree.blendParameter = name;
                if (RemapParameter(tree.blendParameterY, out name)) tree.blendParameterY = name;
                var children = tree.children;
                bool changed = false;
                for (int i = 0; i < children.Length; i++)
                    if (RemapParameter(children[i].directBlendParameter, out name))
                    { children[i].directBlendParameter = name; changed = true; }
                if (changed) tree.children = children;
            }
            if (graphNames && (copy is AnimatorState || copy is AnimatorStateMachine || copy is AnimatorTransitionBase))
            {
                copy.name = NewName();
                if (settings.AuditBuild) assignedAssetNames[copy] = copy.name;
                report.RenamedAnimatorNames++;
            }
        }
    }
}
