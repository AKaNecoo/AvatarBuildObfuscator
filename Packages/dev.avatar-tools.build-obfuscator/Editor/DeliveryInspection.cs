// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace AvatarTools.Obfuscation.Editor
{
    // Transient per-scan values. Only counts and flags may be copied into a report.
    public sealed class DeliveryInspection
    {
        public const string CreatorTag = "ABO.DeliveryCreator", AccountTag = "ABO.DeliveryAccount";
        public const string CreatorPrefix = "ABO_CREATOR: ", AccountPrefix = "ABO_UPLOAD_ACCOUNT: ";
        private readonly HashSet<string> creators = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> accounts = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> hierarchyCreators = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> hierarchyAccounts = new HashSet<string>(StringComparer.Ordinal);
        public IEnumerable<string> Creators => creators;
        public IEnumerable<string> Accounts => accounts;
        public int Materials { get; private set; }
        public int Containers { get; private set; }
        public int MaterialPairs { get; private set; }
        public int HierarchyPairs { get; private set; }
        public int Malformed { get; private set; }
        public bool Duplicate { get; private set; }
        public bool CrossChannelConflict { get; private set; }
        // A hierarchy-only mark is valid when no independent material copy exists.
        public bool Incomplete => Malformed != 0 || Containers != HierarchyPairs || Materials != MaterialPairs ||
            (Materials > 0 && Containers == 0);
        public bool Conflict => creators.Count > 1 || accounts.Count > 1;
        public bool Found => Materials + Containers + Malformed > 0;

        internal static string Clean(string value)
        {
            // Limit untrusted text and strip directional overrides and line separators.
            string text = OwnershipNotice.Clean(value, 128);
            return Regex.Replace(text, @"[\u2028-\u202E\u2066-\u2069\u200E\u200F\u061C]", "").Trim();
        }

        internal static string Encode(string value) => value.Replace("%", "%25").Replace("/", "%2F").Replace("\\", "%5C");
        private static string Decode(string value) => value.Replace("%2F", "/").Replace("%5C", "\\").Replace("%25", "%");

        internal static bool IsLabel(string name) => name.StartsWith("ABO_CREATOR:", StringComparison.Ordinal) ||
            name.StartsWith("ABO_UPLOAD_ACCOUNT:", StringComparison.Ordinal);

        // A foreign copy of a label or a child below it can also reach a retained
        // name/path row. Redact the whole value, without trying to parse separators.
        internal static string ForReport(string value) => value != null && (value.Contains("ABO_CREATOR:") ||
            value.Contains("ABO_UPLOAD_ACCOUNT:") || value.Contains("DECLARED_RIGHTS_HOLDER:")) ? "[ABO metadata]" : value;

        private bool Add(bool creator, string value, bool hierarchy)
        {
            if (value.Length == 0 || value.Length > 128 || Clean(value) != value)
            { Malformed++; return false; }
            (creator ? creators : accounts).Add(value);
            var labels = creator ? hierarchyCreators : hierarchyAccounts;
            if (hierarchy) labels.Add(value);
            else if (labels.Count != 0 && !labels.Contains(value)) CrossChannelConflict = true;
            return true;
        }

        internal bool ReadMaterial(Material material)
        {
            string creator = material.GetTag(CreatorTag, false, "");
            string account = material.GetTag(AccountTag, false, "");
            if (string.IsNullOrEmpty(creator) && string.IsNullOrEmpty(account)) return false;
            Materials++;
            bool validCreator = !string.IsNullOrEmpty(creator) && Add(true, creator, false);
            bool validAccount = !string.IsNullOrEmpty(account) && Add(false, account, false);
            if (!validCreator || !validAccount) return false;
            MaterialPairs++;
            return true;
        }

        internal void ReadHierarchy(GameObject root, Transform[] hierarchy)
        {
            var groups = new Dictionary<Transform, int>();
            foreach (var child in hierarchy)
            {
                string name = child.name;
                if (!IsLabel(name)) continue;
                bool creator = name.StartsWith("ABO_CREATOR:", StringComparison.Ordinal);
                var parent = child.parent;
                if (parent == null || child == root.transform) { Malformed++; continue; }
                groups.TryGetValue(parent, out int mask);
                // A pair must contain exactly one of each label under the same parent.
                // Bit 4 keeps malformed/duplicate groups from later becoming valid.
                int bit = creator ? 1 : 2;
                if ((mask & bit) != 0) { Duplicate = true; mask |= 4; }
                string prefix = creator ? CreatorPrefix : AccountPrefix;
                if (!name.StartsWith(prefix, StringComparison.Ordinal) || name.Length - prefix.Length > 384)
                { Malformed++; groups[parent] = mask | 4; continue; }
                string raw = name.Substring(prefix.Length);
                string decoded = Decode(raw);
                if (Encode(decoded) != raw) { Malformed++; mask |= 4; }
                else if (!Add(creator, decoded, true)) mask |= 4;
                groups[parent] = mask | bit;
            }
            Containers = groups.Count;
            foreach (int mask in groups.Values) if (mask == 3) HierarchyPairs++;
            if (HierarchyPairs > 1) Duplicate = true;
        }
    }
}
