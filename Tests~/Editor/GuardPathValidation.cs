// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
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
        public static string RunBindingPaths(string output)
        {
            results = new Results();
            foreach (ProtectionMode mode in Enum.GetValues(typeof(ProtectionMode)))
                foreach (string kind in new[] { "nested", "inactive", "duplicate", "empty", "slash", "unicode",
                    "preserved", "no-rename", "detached", "late", "destroyed", "cached" })
                    Run(mode + " binding paths " + kind, () => BindingPathsCase(mode, kind));
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var json = JsonUtility.ToJson(results, true);
            File.WriteAllText(output, json);
            return json;
        }

        private static void BindingPathsCase(ProtectionMode mode, string kind)
        {
            var root = Root();
            var marker = root.GetComponent<AvatarBuildObfuscator>();
            marker.mode = mode;
            marker.renameGameObjects = kind != "no-rename";
            marker.shuffleGameObjectOrder = true;
            Transform Child(Transform parent, string name)
            {
                var t = new GameObject(name).transform;
                t.SetParent(parent, false);
                return t;
            }
            var nested = Child(root.transform, "Inner");
            nested.gameObject.AddComponent<Animator>();
            var branch = Child(nested, kind == "empty" ? "" : "Branch");
            var leaf = Child(branch, kind == "unicode" ? "手 ✿" : "Target");
            var peer = Child(root.transform, "Branch");
            Child(peer, "Target");
            if (kind == "inactive") branch.gameObject.SetActive(false);
            if (kind == "preserved") marker.preserveGameObjects = new[] { branch };
            if (kind == "duplicate")
            {
                Child(branch, "Target");
                Child(branch, "Target");
            }
            if (kind == "slash") Child(nested, "Branch/Target");
            string path = AnimationUtility.CalculateTransformPath(leaf, root.transform);
            string relative = AnimationUtility.CalculateTransformPath(leaf, nested);
            var processor = new GuardProcessor(root, new GuardSettings(marker), o => Track(o));
            processor.Run();
            var method = typeof(GuardProcessor).GetMethod("MapPath", BindingFlags.NonPublic | BindingFlags.Instance);
            string Resolve(Transform at, string key) => (string)method.Invoke(processor, new object[] { key, at });
            var mapped = AnimationUtility.CalculateTransformPath(leaf, root.transform);
            var nestedPath = AnimationUtility.CalculateTransformPath(leaf, nested);
            if (kind == "late") leaf.name = "changed-after-pass";
            if (kind == "detached") leaf.SetParent(root.transform, false);
            if (kind == "destroyed") UnityEngine.Object.DestroyImmediate(leaf.gameObject);
            if (kind == "duplicate" || kind == "slash")
                Check(path == mapped && relative == nestedPath, "Ambiguous nodes should keep their paths");
            Check(Resolve(root.transform, path) == mapped && Resolve(nested, relative) == nestedPath, "Wrong path or Animator scope");
            Check(Resolve(nested, "") == "" && Resolve(root.transform, "Unknown/Path") == "Unknown/Path", "Root or missing path");
            if (kind == "cached")
            {
                Check(path != mapped, "Fixture did not rename");
                Check(ReferenceEquals(Resolve(root.transform, path), Resolve(root.transform, path)), "Repeated lookup allocated another string");
            }
        }
    }
}
