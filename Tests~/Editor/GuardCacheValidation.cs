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
        // Always use a private folder. Never change the developer's cache preference.
        private static readonly FieldInfo CacheField = typeof(GuardProcessor)
            .GetField("buildCache", BindingFlags.Instance | BindingFlags.NonPublic);

        private static object OpenCache(string folder, BuildTarget target = BuildTarget.StandaloneWindows64) =>
            Activator.CreateInstance(CacheField.FieldType, BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { folder, target }, null);

        private static object CacheCall(object cache, string method, params object[] args) =>
            CacheField.FieldType.GetMethod(method, BindingFlags.NonPublic |
                (cache == null ? BindingFlags.Static : BindingFlags.Instance)).Invoke(cache, args);

        private static void CacheCase(string name, Action<string> test)
        {
            Run(name, () =>
            {
                var folder = Path.GetFullPath(Path.Combine("Library", "AvatarBuildObfuscator", "Test-" + Guid.NewGuid().ToString("N")));
                Directory.CreateDirectory(folder);
                try { test(folder); }
                finally
                {
                    foreach (string file in Directory.EnumerateFiles(folder)) File.Delete(file);
                    Directory.Delete(folder);
                }
            });
        }

        public static string RunCache(string output)
        {
            results = new Results();
            foreach (string edit in new[] { "unchanged", "moved", "removed", "normal", "tangent", "later-frame", "protected", "renamed", "disabled" })
                CacheCase("Recheck live shapes: " + edit, folder => CacheShapeChange(folder, edit));
            CacheCase("Late-frame hints recover from moved and invalid locations", CacheFrameHints);
            Run("Exact delta scan handles all streams, signed zeros and odd tails", CacheDeltaScan);
            CacheCase("Dense shapes and small inputs need no disk access", CacheDense);
            CacheCase("Disable, re-enable and clear only managed records", CacheControls);
            CacheCase("Platform, algorithm key and fixed slot separation", CacheSlots);
            CacheCase("Corrupt and incomplete entries fail open", CacheCorruption);
            CacheCase("BC7 keys include low mips, shader and texture import settings", CacheInputs);
            CacheCase("Repeat only deterministic BC7 quality rejections", CacheBc7);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var json = JsonUtility.ToJson(results, true);
            File.WriteAllText(output, json);
            return json;
        }

        private static GuardReport CachedProcess(GameObject root, string folder)
        {
            var processor = new GuardProcessor(root, new GuardSettings(root.GetComponent<AvatarBuildObfuscator>()), x => Track(x));
            CacheField.SetValue(processor, OpenCache(folder));
            return processor.Run();
        }

        private static GuardReport CacheMeshPass(string folder, string edit)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.pruneEmptyBlendShapes = true;
            marker.randomizeEachBuild = true;
            marker.freezeUnusedBlendShapes = false;
            if (edit == "protected") marker.preserveBlendShapes = new[] { "Detail7" };
            var mesh = Track(new Mesh());
            const int size = 4096;
            mesh.vertices = new Vector3[size];
            mesh.normals = Enumerable.Repeat(Vector3.forward, size).ToArray();
            mesh.tangents = Enumerable.Repeat(new Vector4(1, 0, 0, 1), size).ToArray();
            var vertices = new Vector3[size]; var normals = new Vector3[size]; var tangents = new Vector3[size];
            for (int i = 0; i < 16; i++)
            {
                string name = edit == "renamed" ? "New" + i : "Detail" + i;
                int index = edit == "dense" ? 0 : size - 1 - i;
                if (i == 7)
                {
                    if (edit == "later-frame") vertices[30] = Vector3.right;
                    if (edit == "earlier-only") tangents[index] = Vector3.up;
                    mesh.AddBlendShapeFrame(name, 50, vertices, normals, tangents);
                    vertices[30] = Vector3.zero;
                    tangents[index] = Vector3.zero;
                    if (edit == "moved" || edit == "later-frame") index = 35;
                    if (edit == "normal") normals[index] = Vector3.right;
                    else if (edit == "tangent") tangents[index] = Vector3.up;
                    else if (edit != "removed" && edit != "protected" && edit != "earlier-only") vertices[index] = Vector3.right;
                }
                else if (i != 15) vertices[index] = Vector3.forward;
                mesh.AddBlendShapeFrame(name, 100, vertices, normals, tangents);
                vertices[index] = normals[index] = tangents[index] = Vector3.zero;
            }
            var renderer = Renderer(root, "Accessory", mesh);
            var report = CachedProcess(root, folder);
            int expected = edit == "removed" ? 2 : 1;
            Check(report.PrunedEmptyShapes == expected && renderer.sharedMesh.blendShapeCount == 16 - expected,
                "Pruned / retained: " + report.PrunedEmptyShapes + " / " + renderer.sharedMesh.blendShapeCount);
            Check(mesh.blendShapeCount == 16 && mesh.GetBlendShapeFrameCount(7) == 2, "Source mesh changed");
            return report;
        }

        private static void CacheShapeChange(string folder, string edit)
        {
            var first = CacheMeshPass(folder, "unchanged");
            if (edit == "disabled") CacheCall(null, "SetEnabled", folder, false);
            var next = CacheMeshPass(folder, edit);
            int hits = edit == "disabled" || edit == "renamed" ? 0 :
                edit == "protected" || edit == "removed" || edit == "moved" || edit == "later-frame" ? 13 : 14;
            Check(first.ShapeHintHits == 0 && next.ShapeHintHits == hits, "Shape hits: " + next.ShapeHintHits);
            Check(!string.IsNullOrEmpty(next.BuildFingerprint) && first.BuildFingerprint != next.BuildFingerprint,
                "Reused a build fingerprint");
            if (edit == "moved") Check(CacheMeshPass(folder, edit).ShapeHintHits == 14, "Stale index was not replaced");
        }

        private static void CacheFrameHints(string folder)
        {
            CacheMeshPass(folder, "unchanged");
            var cache = OpenCache(folder);
            var record = File.ReadAllBytes(Directory.GetFiles(folder, "wm*.bin").Single());
            string key = System.Text.Encoding.ASCII.GetString(record, 32, 32);
            int[] Read() => (int[])CacheCall(cache, "Read", key, 16);
            Check(Read()[7] == 2 * 4096 - 7, "Missing late-frame location");
            Check(CacheMeshPass(folder, "earlier-only").ShapeHintHits == 13, "Trusted a stale frame");
            var hints = Read();
            Check(hints[7] == 4096 - 7, "Earlier tangent was not recorded");
            hints[7] = int.MinValue;
            hints[8] = int.MaxValue;
            CacheCall(cache, "Write", key, hints);
            Check(CacheMeshPass(folder, "unchanged").ShapeHintHits == 12, "Invalid locations counted as hits");
            Check(CacheMeshPass(folder, "unchanged").ShapeHintHits == 14, "Invalid locations were not repaired");
        }

        private static void CacheDeltaScan()
        {
            var method = typeof(GuardProcessor).GetMethod("FirstShapeDelta", BindingFlags.NonPublic | BindingFlags.Static);
            var scan = (Func<Vector3[], Vector3[], Vector3[], int>)Delegate.CreateDelegate(
                typeof(Func<Vector3[], Vector3[], Vector3[], int>), method);
            foreach (int count in new[] { 0, 1, 511, 512, 513, 4097 })
            {
                var streams = new[] { new Vector3[count], new Vector3[count], new Vector3[count] };
                int Scan() => scan(streams[0], streams[1], streams[2]);
                if (count > 0) streams[0][0] = new Vector3(-0f, +0f, -0f);
                Check(Scan() == -1, "Zero frame retained at size " + count);
                foreach (int v in new[] { 0, 1, 510, 511, count - 1 }.Where(i => i >= 0 && i < count))
                    foreach (var stream in streams)
                        for (int channel = 0; channel < 3; channel++)
                        {
                            stream[v][channel] = channel == 0 ? float.NaN : channel == 1 ? float.PositiveInfinity : -1e-12f;
                            Check(Scan() == v, "Missed delta at " + v + " of " + count);
                            stream[v] = Vector3.zero;
                        }
            }
        }

        private static void CacheDense(string folder)
        {
            Check(CacheMeshPass(folder, "dense").ShapeHintHits == 0 && !Directory.EnumerateFiles(folder).Any(), "Dense mesh cached");
            Check(CacheCall(OpenCache(folder), "ShapeKey", Mesh("X"), new[] { "X" }) == null, "Tiny mesh cached");
        }

        private static void CacheControls(string folder)
        {
            var key = new string('a', 32);
            File.WriteAllText(Path.Combine(folder, "other.bin"), "untouched");
            var cache = OpenCache(folder);
            CacheCall(cache, "Write", key, new[] { 2 });
            CacheCall(cache, "Write", key, Array.Empty<int>());
            Check((bool)CacheCall(null, "SetEnabled", folder, false), "Cannot disable");
            var off = OpenCache(folder);
            Check(CacheCall(off, "Read", key, 1) == null, "Disabled read");
            CacheCall(off, "Write", key, new[] { 5 });
            Check((bool)CacheCall(null, "SetEnabled", folder, true), "Cannot enable");
            Check(((int[])CacheCall(OpenCache(folder), "Read", key, 1)).Single() == 2, "Disabled write");
            CacheCall(null, "SetEnabled", folder, false);
            Check((bool)CacheCall(null, "Clear", folder) && !(bool)CacheCall(null, "Enabled", folder), "Clear changed preference");
            Check(Directory.GetFiles(folder).Length == 2 &&
                File.ReadAllText(Path.Combine(folder, "other.bin")) == "untouched", "Clear deleted unrelated files or left records");
        }

        private static void CacheSlots(string folder)
        {
            var key = new string('b', 32);
            var other = "bb" + new string('c', 30);
            foreach (var platform in new[] { BuildTarget.StandaloneWindows64, BuildTarget.Android, BuildTarget.iOS })
            {
                var cache = OpenCache(folder, platform);
                Check(CacheCall(cache, "Read", key, 1) == null, "Other platform reused");
                CacheCall(cache, "Write", key, new[] { 7 });
                Check(CacheCall(cache, "Read", other, 1) == null, "Wrong full key");
                CacheCall(cache, "Write", other, new[] { 9 });
                Check(CacheCall(cache, "Read", key, 1) == null && ((int[])CacheCall(cache, "Read", other, 1)).Single() == 9, "Collision");
                CacheCall(cache, "Write", key, new int[2049]);
            }
            CacheCall(OpenCache(folder, BuildTarget.StandaloneLinux64), "Write", key, new[] { 3 });
            Check(Directory.GetFiles(folder).Length == 3 && Directory.GetFiles(folder).All(f => new FileInfo(f).Length == 68),
                "Unexpected record count or size");
        }

        private static void CacheCorruption(string folder)
        {
            var key = new string('c', 32);
            var cache = OpenCache(folder);
            CacheCall(cache, "Write", key, new[] { 1 });
            var file = Directory.GetFiles(folder).Single();
            var bytes = File.ReadAllBytes(file);
            bytes[64] ^= 1;
            File.WriteAllBytes(file, bytes);
            Check(CacheCall(cache, "Read", key, 1) == null, "Bad checksum accepted");
            File.WriteAllBytes(file, new byte[3]);
            Check(CacheCall(cache, "Read", key, 1) == null, "Truncated file accepted");
            CacheCall(cache, "Write", key, new[] { 7 });
            Check(((int[])CacheCall(cache, "Read", key, 1)).Single() == 7, "Failed to recover");
        }

        private static void CacheInputs(string folder)
        {
            var path = "Assets/ABO-Test-" + Guid.NewGuid().ToString("N") + ".png";
            try
            {
                var texture = Track(new Texture2D(16, 16, TextureFormat.RGBA32, false));
                texture.Apply();
                File.WriteAllBytes(path, texture.EncodeToPNG());
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                var settings = importer.GetPlatformTextureSettings("Standalone");
                settings.overridden = true;
                settings.format = TextureImporterFormat.BC7;
                importer.SetPlatformTextureSettings(settings);
                importer.mipmapEnabled = true;
                importer.SaveAndReimport();
                var shader = Shader.Find("lilToon");
                var mips = Enumerable.Range(0, 5).Select(i => new byte[4 * (16 >> i) * (16 >> i)]).ToList();
                string Key(Shader sampler) => (string)CacheCall(OpenCache(folder), "QualityKey",
                    AssetDatabase.LoadAssetAtPath<Texture2D>(path), null, sampler, mips);
                string key = Key(shader);
                Check(key != null && key == Key(shader) && key != Key(null), "Shader dependency");
                mips[4][0]++;
                Check(Key(shader) != key, "Lowest mip ignored");
                mips[4][0]--;
                importer.wrapMode = importer.wrapMode == TextureWrapMode.Clamp ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
                importer.SaveAndReimport();
                Check(Key(shader) != null && Key(shader) != key, "Importer change ignored");
                mips.RemoveAt(4);
                Check(Key(shader) == null, "Incomplete mips");
            }
            finally { AssetDatabase.DeleteAsset(path); }
        }

        private static void CacheBc7(string folder)
        {
            var texture = ProfileMipInput(TextureFormat.BC7, true);
            var source = EditorJsonUtility.ToJson(texture);
            bool rejected = false;
            for (int i = 0; i < 3; i++)
            {
                if (i == 2) CacheCall(null, "Clear", folder);
                var f = ProfileFixture("lilToon", "_MainTex");
                var m = f.Item3;
                m.SetTexture("_EmissionBlendMask", f.Item4);
                m.SetFloat("_UseMain2ndTex", 1);
                m.SetTexture("_Main2ndTex", texture);
                var report = CachedProcess(f.Item1, folder);
                bool retained = report.Notes.Any(n => n.Contains("BC7逐Mip"));
                if (i == 0) rejected = retained;
                Check(retained == rejected && report.Bc7RejectionHits == (i == 1 && rejected ? 1 : 0), "BC7 cache hit or outcome");
                Check(f.Item2.sharedMaterial.GetTextureScale("_Main2ndTex") == (retained ? Vector2.one : -Vector2.one),
                    "BC7 compensation mismatch");
                Check(EditorJsonUtility.ToJson(texture) == source, "Modified source");
            }
        }
    }
}
