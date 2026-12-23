// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace AvatarTools.Obfuscation.Editor
{
    // Transient result for the explicit inspection UI only. Never serialize into a report.
    public sealed class DeliveryInspection
    {
        public const string CreatorTag = "ABO.DeliveryCreator", AccountTag = "ABO.DeliveryAccount";
        public const string CreatorPrefix = "ABO_CREATOR: ", AccountPrefix = "ABO_UPLOAD_ACCOUNT: ";
        private readonly HashSet<string> creators = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> accounts = new HashSet<string>(StringComparer.Ordinal);
        public IEnumerable<string> Creators => creators;
        public IEnumerable<string> Accounts => accounts;
        public int Materials { get; private set; }
        public int Containers { get; private set; }
        public bool Incomplete { get; private set; }
        public bool Conflict => creators.Count > 1 || accounts.Count > 1;
        public bool Found => Materials + Containers > 0;

        internal static string Clean(string value)
        {
            // Limit untrusted text and strip directional overrides and line separators.
            string text = OwnershipNotice.Clean(value, 128);
            return Regex.Replace(text, @"[\u2028-\u202E\u2066-\u2069\u200E\u200F\u061C]", "").Trim();
        }

        internal static string Encode(string value) => value.Replace("%", "%25").Replace("/", "%2F").Replace("\\", "%5C");
        private static string Decode(string value) => value.Replace("%2F", "/").Replace("%5C", "\\").Replace("%25", "%");

        private bool Add(HashSet<string> destination, string value)
        {
            string text = Clean(value);
            if (text.Length == 0 || text != value) { Incomplete = true; return false; }
            destination.Add(text);
            return true;
        }

        internal void ReadMaterial(Material material)
        {
            string creator = material.GetTag(CreatorTag, false, "");
            string account = material.GetTag(AccountTag, false, "");
            if (string.IsNullOrEmpty(creator) && string.IsNullOrEmpty(account)) return;
            Materials++;
            Add(creators, creator);
            Add(accounts, account);
        }

        internal void ReadHierarchy(GameObject root)
        {
            var groups = new Dictionary<Transform, int>();
            foreach (var child in root.GetComponentsInChildren<Transform>(true))
            {
                string name = child.name;
                bool creator = name.StartsWith(CreatorPrefix, StringComparison.Ordinal);
                if (!creator && !name.StartsWith(AccountPrefix, StringComparison.Ordinal)) continue;
                var parent = child.parent;
                if (parent == null || child == root.transform) { Incomplete = true; continue; }
                groups.TryGetValue(parent, out int mask);
                string raw = name.Substring(creator ? CreatorPrefix.Length : AccountPrefix.Length);
                if (Add(creator ? creators : accounts, Decode(raw))) mask |= creator ? 1 : 2;
                groups[parent] = mask;
            }
            Containers = groups.Count;
            foreach (int mask in groups.Values) if (mask != 3) Incomplete = true;
        }
    }
}
