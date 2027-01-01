// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AvatarTools.Obfuscation.Editor
{
    // Fixed slots bound growth without enumerating Library during a build. A collision
    // evicts the previous record. Only a complete key and checksum match can be read.
    internal sealed class AnalysisCache
    {
        internal const int MaxShapes = 2048;
        private const int Header = 64;
        private const string Algorithm = "abo-analysis-v1";
        private const string Disabled = "disabled";
        private static readonly Regex Slot = new Regex(@"\A[wai][mb][0-9a-f]{2}\.bin\z");
        internal static string Folder => Path.Combine(Path.GetDirectoryName(Application.dataPath),
            "Library", "AvatarBuildObfuscator", "AnalysisCache");

        private readonly string directory;
        private readonly string platform;
        private readonly Dictionary<string, string> dependencies = new Dictionary<string, string>();

        internal AnalysisCache(string folder, BuildTarget target)
        {
            directory = folder;
            platform = target == BuildTarget.StandaloneWindows64 ? "w" :
                target == BuildTarget.Android ? "a" : target == BuildTarget.iOS ? "i" : null;
            if (!Enabled(folder)) platform = null;
        }

        // Reject links for both the cache and individual records. Never traverse
        // directories or clear other ABO data such as reports.
        private static bool Linked(string path) =>
            (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

        private static bool Accessible(string folder) =>
            (!Directory.Exists(folder) || !Linked(folder)) &&
            (!Directory.Exists(Path.GetDirectoryName(folder)) || !Linked(Path.GetDirectoryName(folder)));

        internal static bool Enabled(string folder)
        {
            try { return Accessible(folder) && !File.Exists(Path.Combine(folder, Disabled)); }
            catch (Exception) { return false; }
        }

        internal static bool SetEnabled(string folder, bool enabled)
        {
            try
            {
                if (!Accessible(folder)) return false;
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, Disabled);
                if (enabled) File.Delete(path);
                else if (!File.Exists(path)) using (File.Open(path, FileMode.CreateNew)) { }
                return Enabled(folder) == enabled;
            }
            catch (Exception) { return false; }
        }

        internal static bool Clear(string folder)
        {
            try
            {
                if (!Accessible(folder)) return false;
                if (!Directory.Exists(folder)) return true;
                foreach (string path in Directory.EnumerateFiles(folder, "*.bin"))
                    if (Slot.IsMatch(Path.GetFileName(path)) && !Linked(path)) File.Delete(path);
                return true;
            }
            catch (Exception) { return false; }
        }

        private string Dependency(Object asset)
        {
            if (asset == null || !EditorUtility.IsPersistent(asset)) return "";
            string path = AssetDatabase.GetAssetPath(asset);
            if (string.IsNullOrEmpty(path)) return "";
            if (dependencies.TryGetValue(path, out var hash)) return hash;
            if (AssetImporter.GetAtPath(path) == null) return "";
            var dependency = AssetDatabase.GetAssetDependencyHash(path);
            if (!dependency.isValid) throw new InvalidDataException();
            return dependencies[path] = dependency.ToString();
        }

        internal string ShapeKey(Mesh mesh, string[] names)
        {
            if (platform == null || names.Length > MaxShapes || mesh.vertexCount < 4096 ||
                (long)mesh.vertexCount * names.Length < 65536) return null;
            try
            {
                // Layout only identifies where to start looking. No old verdict is
                // trusted, including for a generated mesh with no stable asset path.
                var hash = Hash128.Compute(Algorithm + "|frame-vertex-v2|" + platform + Application.unityVersion + Dependency(mesh));
                hash.Append(mesh.vertexCount);
                hash.Append(names.Length);
                for (int i = 0; i < names.Length; i++)
                {
                    hash.Append(names[i]);
                    hash.Append(mesh.GetBlendShapeFrameCount(i));
                }
                return hash.ToString();
            }
            catch (Exception) { return null; }
        }

        internal string QualityKey(Texture2D texture, Shader reader, Shader sampler, List<byte[]> mips)
        {
            if (platform == null || texture.format != TextureFormat.BC7 || mips.Count != texture.mipmapCount) return null;
            try
            {
                // The precise RGBA bytes the compressor sees are already in memory.
                // Include all mips, even when Unity says the imported image is unchanged.
                var hash = Hash128.Compute(Algorithm + platform + Application.unityVersion + "|" +
                    SystemInfo.graphicsDeviceType + "|" + SystemInfo.graphicsDeviceName + "|" +
                    SystemInfo.graphicsDeviceVersion + "|" + QualitySettings.activeColorSpace + "|" +
                    Dependency(texture) + "|" + Dependency(reader) + "|" + Dependency(sampler));
                hash.Append((int)texture.graphicsFormat);
                hash.Append(texture.width);
                hash.Append(texture.height);
                hash.Append(mips.Count);
                foreach (var mip in mips) hash.Append(mip);
                return hash.ToString();
            }
            catch (Exception) { return null; }
        }

        private string FileName(string key, int count) =>
            Path.Combine(directory, platform + (count == 0 ? "b" : "m") + key.Substring(0, 2) + ".bin");

        internal int[] Read(string key, int count)
        {
            if (platform == null || key == null || count < 0 || count > MaxShapes) return null;
            try
            {
                string path = FileName(key, count);
                if (!File.Exists(path) || Linked(path)) return null;
                int length = Header + count * sizeof(int);
                using (var file = File.OpenRead(path))
                {
                    if (file.Length != length) return null;
                    var bytes = new byte[length];
                    for (int offset = 0; offset < length;)
                    {
                        int read = file.Read(bytes, offset, length - offset);
                        if (read <= 0) return null;
                        offset += read;
                    }
                    if (Encoding.ASCII.GetString(bytes, 32, 32) != key ||
                        Encoding.ASCII.GetString(bytes, 0, 32) != Hash128.Compute(bytes, 32, length - 32).ToString()) return null;
                    var values = new int[count];
                    Buffer.BlockCopy(bytes, Header, values, 0, length - Header);
                    return values;
                }
            }
            catch (Exception) { return null; }
        }

        internal void Write(string key, int[] values)
        {
            if (platform == null || key == null || values.Length > MaxShapes) return;
            try
            {
                var bytes = new byte[Header + values.Length * sizeof(int)];
                Encoding.ASCII.GetBytes(key, 0, 32, bytes, 32);
                Buffer.BlockCopy(values, 0, bytes, Header, bytes.Length - Header);
                string checksum = Hash128.Compute(bytes, 32, bytes.Length - 32).ToString();
                Encoding.ASCII.GetBytes(checksum, 0, 32, bytes, 0);
                Directory.CreateDirectory(directory);
                string path = FileName(key, values.Length);
                // Never follow or truncate a pre-existing link. Interrupted writes are misses.
                if (File.Exists(path))
                {
                    if (Linked(path)) return;
                    File.Delete(path);
                }
                using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    file.Write(bytes, 0, bytes.Length);
            }
            catch (Exception) { /* Optional local optimization. */ }
        }
    }

    public sealed partial class GuardProcessor
    {
        private AnalysisCache buildCache;
        private AnalysisCache Cache => buildCache ?? (buildCache =
            new AnalysisCache(AnalysisCache.Folder, EditorUserBuildSettings.activeBuildTarget));
    }
}
