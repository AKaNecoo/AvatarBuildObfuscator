// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace AvatarTools.Obfuscation.Editor
{
    // Capture once per build. A Windows Editor can be preparing an Android or iOS avatar.
    // The host GPU says nothing about the texture formats available on that device.
    internal readonly struct TextureBuildPolicy
    {
        internal readonly BuildTarget Target;
        internal readonly bool Mobile, AllowExperiments, AllowNativeCopies;
        internal string ImporterPlatform => Target == BuildTarget.Android ? "Android" : "iPhone";

        internal static TextureBuildPolicy Capture(BuildTarget target) =>
            new TextureBuildPolicy(target, Application.platform, SystemInfo.graphicsDeviceType,
                GraphicsSettings.currentRenderPipeline == null);

        internal string ExperimentHelp(InspectorLanguage language) =>
            string.Format(InspectorLocalization.Text(Mobile ? "mobileTextureHelp" : "texturePlatformHelp", language), Target);

        internal TextureBuildPolicy(BuildTarget target, RuntimePlatform host, GraphicsDeviceType graphics, bool builtIn)
        {
            Target = target;
            Mobile = target == BuildTarget.Android || target == BuildTarget.iOS;
            bool windows = target == BuildTarget.StandaloneWindows64 && host == RuntimePlatform.WindowsEditor &&
                graphics == GraphicsDeviceType.Direct3D11;
            AllowExperiments = windows && builtIn;
#if UNITY_6000_0
            AllowNativeCopies = windows;
#else
            AllowNativeCopies = false;
#endif
        }

        // A file copy keeps the target importer. Never turn a mobile compressed import
        // into a generated texture, or generate a duplicate carrying desktop BC data.
        internal bool CanCopy(TextureFormat format, bool imported)
        {
            if (!Mobile) return true;
            switch (format)
            {
                case TextureFormat.Alpha8:
                case TextureFormat.RGB24:
                case TextureFormat.RGBA32:
                case TextureFormat.ARGB32:
                case TextureFormat.BGRA32:
                    return true;
                case TextureFormat.ASTC_4x4:
                case TextureFormat.ASTC_5x5:
                case TextureFormat.ASTC_6x6:
                case TextureFormat.ASTC_8x8:
                case TextureFormat.ASTC_10x10:
                case TextureFormat.ASTC_12x12:
                    return imported;
                case TextureFormat.ETC_RGB4:
                case TextureFormat.ETC_RGB4Crunched:
                case TextureFormat.ETC2_RGB:
                case TextureFormat.ETC2_RGBA1:
                case TextureFormat.ETC2_RGBA8:
                case TextureFormat.ETC2_RGBA8Crunched:
                case TextureFormat.EAC_R:
                case TextureFormat.EAC_R_SIGNED:
                case TextureFormat.EAC_RG:
                case TextureFormat.EAC_RG_SIGNED:
                    return imported && Target == BuildTarget.Android;
                default:
                    return false;
            }
        }

        // A desktop Editor can expose decompressed pixels for a mobile import.
        // Check the explicit target override too, even if Texture2D reports RGBA.
        internal bool CanCopyOverride(TextureImporterFormat format)
        {
            if (!Mobile) return true;
            switch (format)
            {
                case TextureImporterFormat.DXT1:
                case TextureImporterFormat.DXT5:
                case TextureImporterFormat.DXT1Crunched:
                case TextureImporterFormat.DXT5Crunched:
                case TextureImporterFormat.BC4:
                case TextureImporterFormat.BC5:
                case TextureImporterFormat.BC6H:
                case TextureImporterFormat.BC7:
                    return false;
                default:
                    return true;
            }
        }
    }
}
