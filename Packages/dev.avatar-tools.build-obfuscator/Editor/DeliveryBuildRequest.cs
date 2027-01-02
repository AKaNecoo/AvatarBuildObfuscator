// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using UnityEditor;
using VRC.SDKBase.Editor.BuildPipeline;

namespace AvatarTools.Obfuscation.Editor
{
    // ActiveBuildType alone can still be Publish when a tool calls the SDK's local
    // Build() API. Arm only inside the SDK's BuildAndUpload -> Build request.
    // The permit follows that async call across the await before avatar export.
    public sealed class DeliveryBuildRequest : IVRCSDKBuildRequestedCallback
    {
        private sealed class Permit { internal bool Used; }
        private static readonly AsyncLocal<Permit> Request = new AsyncLocal<Permit>();
        public int callbackOrder => int.MinValue;

        public bool OnBuildRequested(VRCSDKRequestedBuildType type, BuildTarget target) => OnBuildRequested(type);

        public bool OnBuildRequested(VRCSDKRequestedBuildType type)
            => Begin(type, () => new StackTrace(false).GetFrames()?.Select(f => f.GetMethod()));

        private static bool Begin(VRCSDKRequestedBuildType type, Func<IEnumerable<MethodBase>> frames)
        {
            Request.Value = null;
            if (type != VRCSDKRequestedBuildType.Avatar || !Publishing()) return true;
            try
            {
                if (frames()?.Any(UploadFrame) == true) Request.Value = new Permit();
            }
            catch (Exception) { /* Unknown SDK route. Never block the build. */ }
            return true;
        }

        private static bool UploadFrame(MethodBase method)
        {
            const string builder = "VRC.SDK3A.Editor.VRCSdkControlPanelAvatarBuilder";
            var type = method?.DeclaringType;
            if (type == null || type.Assembly.GetName().Name != "VRC.SDK3A.Editor") return false;
            if (type.FullName == builder) return method.Name == "BuildAndUpload" || method.Name == "BuildAndUploadMultiPlatform";
            return method.Name == "MoveNext" && type.DeclaringType?.FullName == builder &&
                (type.Name.StartsWith("<BuildAndUpload>", StringComparison.Ordinal) ||
                 type.Name.StartsWith("<BuildAndUploadMultiPlatform>", StringComparison.Ordinal));
        }

        internal static bool Publishing()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || UnityEngine.Application.isPlaying) return false;
            try
            {
                // Older SDKs may not expose this property. Fail closed on an unknown SDK.
                var builder = typeof(IVRCSDKBuildRequestedCallback).Assembly.GetType("VRC.SDKBase.Editor.VRC_SdkBuilder");
                return builder?.GetProperty("ActiveBuildType", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                    ?.GetValue(null)?.ToString() == "Publish";
            }
            catch (Exception) { return false; }
        }

        internal static bool Take()
        {
            var permit = Request.Value;
            Request.Value = null;
            if (permit == null || permit.Used) return false;
            permit.Used = true;
            return Publishing();
        }

        // Only the SDK's public login state and display name. No account data is cached.
        internal static string DisplayName() => ReadDisplayName(out _);

        internal static string ReadDisplayName(out string issue) =>
            ReadPublicName(() => Type.GetType("VRC.Core.APIUser, VRCCore-Editor", false), out issue);

        private static string ReadPublicName(Func<Type> getApi, out string issue)
        {
            issue = "deliveryUnavailable";
            try
            {
                var api = getApi();
                if (!(api?.GetProperty("IsLoggedIn")?.GetValue(null) is bool loggedIn)) return "";
                if (!loggedIn) { issue = "deliverySignedOut"; return ""; }
                var user = api.GetProperty("CurrentUser")?.GetValue(null);
                if (user == null || !(api.GetProperty("displayName")?.GetValue(user) is string value)) return "";
                string name = DeliveryInspection.Clean(value);
                issue = name.Length == 0 ? "deliveryEmptyName" : name != value ? "deliveryAdjustedName" : null;
                return name;
            }
            catch (Exception) { /* Do not log account details or SDK exceptions. */ }
            return "";
        }
    }
}
