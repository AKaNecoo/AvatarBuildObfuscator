// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace AvatarTools.Obfuscation.Editor
{
    // Read pending Inspector edits without applying them. Neither the preview nor
    // a review of the SDK name participates in the build or grants upload consent.
    internal sealed class DeliveryPreflight
    {
        internal readonly List<string> Warnings = new List<string>();
        internal readonly string Prefix = "", Creator = "";
        internal readonly bool Delivery, Notice, Holder, Contact, Terms, Fingerprint, Randomized;
        internal readonly string MmdRisk;

        internal DeliveryPreflight(SerializedObject target)
        {
            bool On(string key) => target.FindProperty(key).boolValue;
            string Value(string key) => target.FindProperty(key).stringValue;
            string input = Value("userName");
            if (!string.IsNullOrWhiteSpace(input))
            {
                // Incomplete Unicode input must not interrupt a text edit.
                string normalized = null;
                try { normalized = UsernameNameGenerator.NormalizeUserName(input); }
                catch (ArgumentException) { Warnings.Add("preflightInvalidName"); }
                if (normalized != null)
                {
                    Prefix = UsernameNameGenerator.PublicPrefix(normalized);
                    if (normalized.StartsWith("avtr_", StringComparison.OrdinalIgnoreCase))
                    {
                        var current = Blueprint((AvatarBuildObfuscator)target.targetObject);
                        Warnings.Add(current == "" ? "preflightDetached" :
                            string.Equals(current, normalized, StringComparison.OrdinalIgnoreCase) ?
                                "preflightAvatarId" : "preflightStaleId");
                    }
                    else if (Prefix != normalized) Warnings.Add("preflightAdjusted");
                }
            }

            Notice = On("embedOwnershipNotice");
            Fingerprint = On("embedBuildFingerprint");
            Randomized = On("randomizeEachBuild");
            if (Notice)
            {
                Holder = OwnershipNotice.Clean(Value("rightsHolder"), OwnershipNotice.HolderLimit).Length > 0;
                Contact = OwnershipNotice.Clean(Value("rightsContact"), OwnershipNotice.ContactLimit).Length > 0;
                Terms = OwnershipNotice.Clean(Value("usageRestrictions"), OwnershipNotice.TermsLimit).Length > 0;
                if (Contact || Terms) Warnings.Add("preflightDisclosure");
            }
            if (On("allowMmdObfuscation")) MmdRisk = "allowMmdObfuscation";
            else if (On("renameGameObjects") && On("renameMmdObjectNames")) MmdRisk = "renameMmdObjectNames";

            Delivery = On("embedDeliveryWatermark");
            if (!Delivery) return;
            bool reuse = On("useRightsHolderForDelivery");
            var raw = Value(reuse ? "rightsHolder" : "deliveryCreator");
            Creator = DeliveryInspection.Clean(raw);
            if (Creator.Length == 0) Warnings.Add(reuse ? "preflightNoHolder" : "preflightNoCreator");
            else if (Creator != raw) Warnings.Add("preflightCreatorAdjusted");
        }

        // Match Reset's read-only PipelineManager lookup. Never copy a changed ID
        // into the component or display the full ID as part of a diagnostic.
        private static string Blueprint(AvatarBuildObfuscator marker)
        {
            foreach (var component in marker.GetComponents<Component>())
            {
                if (!component || component.GetType().FullName != "VRC.Core.PipelineManager") continue;
                using (var serialized = new SerializedObject(component))
                {
                    var id = serialized.FindProperty("blueprintId");
                    if (id != null && id.propertyType == SerializedPropertyType.String &&
                        id.stringValue.StartsWith("avtr_", StringComparison.Ordinal)) return id.stringValue;
                }
            }
            return "";
        }

        internal bool CanPreview(bool expanded, bool paused) =>
            expanded && !paused && Delivery && Creator.Length != 0;

        internal string Summary(InspectorLanguage language)
        {
            string Text(string key) => InspectorLocalization.Text(key, language);
            string Flag(bool value) => Text(value ? "preflightOn" : "preflightOff");
            var fields = new List<string>();
            if (Holder) fields.Add(Text("rightsHolder"));
            if (Contact) fields.Add(Text("rightsContact"));
            if (Terms) fields.Add(Text("usageRestrictions"));
            var lines = new List<string>
            {
                Text("preflightPrefix") + " · " + (Prefix.Length == 0 ? "—" : Prefix),
                Text("embedOwnershipNotice") + " · " + Flag(Notice) +
                    (fields.Count == 0 ? "" : " · " + string.Join(" / ", fields)),
                Text("embedBuildFingerprint") + " · " +
                    (Fingerprint && !Randomized ? Text("preflightRepeatable") : Flag(Fingerprint)),
                Text("embedDeliveryWatermark") + " · " + Flag(Delivery)
            };
            if (MmdRisk != null) lines.Add(Text("preflightRisk") + " · " + Text(MmdRisk));
            return string.Join("\n", lines);
        }

        // Only comparison tokens survive repaint, scoped to one Inspector.
        // A sign-out keeps the previous reference so switching users is detectable.
        internal sealed class NameReview
        {
            private Hash128? reference, displayed;
            internal bool Changed { get; private set; }

            internal void Observe(string current, bool repaint)
            {
                if (string.IsNullOrEmpty(current))
                {
                    if (repaint) displayed = null;
                    return;
                }
                var token = Hash128.Compute(current);
                if (repaint)
                {
                    displayed = token;
                    if (!reference.HasValue) reference = token;
                }
                Changed = reference.HasValue && reference.Value != token;
            }

            internal void Acknowledge(string current)
            {
                // The account can switch again between drawing and clicking.
                if (string.IsNullOrEmpty(current) || !displayed.HasValue || displayed.Value != Hash128.Compute(current)) return;
                reference = displayed;
                Changed = false;
            }

            internal void Reset() { reference = displayed = null; Changed = false; }
        }
    }
}
