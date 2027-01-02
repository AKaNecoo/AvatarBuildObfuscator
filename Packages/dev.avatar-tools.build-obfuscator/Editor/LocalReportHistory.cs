// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace AvatarTools.Obfuscation.Editor
{
    public static partial class BuildMetadataInspection
    {
        private static readonly Regex HistoryName = new Regex(@"\A[0-9a-f]{32}(-[0-9a-f]{32})?\.json\z");
        public static string ReportsFolder => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Application.dataPath),
            "Library", "AvatarBuildObfuscator", "Reports"));
        internal static FileInfo LatestSnapshot => new FileInfo(Path.Combine(ReportsFolder, "latest.json"));

        internal static bool ValidFingerprint(string value) => value != null && value.Length == 32 &&
            value.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));

        private static bool FileError(Exception e) => e is IOException || e is UnauthorizedAccessException ||
            e is ArgumentException || e is NotSupportedException || e is System.Security.SecurityException;

        // Include the project directory and ancestors to reject redirected Library
        // trees, junctions and symlinked projects. Never follow individual file links.
        private static bool LocalDirectory()
        {
            for (var folder = new DirectoryInfo(ReportsFolder); folder != null; folder = folder.Parent)
                if (!folder.Exists || (folder.Attributes & FileAttributes.ReparsePoint) != 0) return false;
            return true;
        }

        private static bool OrdinaryFile(FileInfo file) => file.Exists &&
            (file.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0;

        internal static IEnumerable<FileInfo> ReportHistory()
        {
            try
            {
                if (LocalDirectory())
                    return new DirectoryInfo(ReportsFolder).GetFiles("*.json")
                        .Where(f => HistoryName.IsMatch(f.Name) && OrdinaryFile(f)).ToArray();
            }
            catch (Exception e) when (FileError(e)) { }
            return Array.Empty<FileInfo>();
        }

        internal static bool TryReadReport(FileInfo file, out GuardReport report)
        {
            report = null;
            try
            {
                if (file == null || file.DirectoryName != ReportsFolder || !LocalDirectory() ||
                    (file.Name != "latest.json" && !HistoryName.IsMatch(file.Name))) return false;
                file.Refresh();
                if (!OrdinaryFile(file)) return false;
                var parsed = JsonUtility.FromJson<GuardReport>(File.ReadAllText(file.FullName));
                if (!ValidFingerprint(parsed?.BuildFingerprint) || string.IsNullOrWhiteSpace(parsed.AuditStage) ||
                    parsed.AuditEntries?.Any(entry => entry == null) == true ||
                    (file.Name != "latest.json" && file.Name.Substring(0, 32) != parsed.BuildFingerprint)) return false;
                report = parsed;
                return true;
            }
            catch (Exception e) when (FileError(e) || e is UnityException) { return false; }
        }

        // Only compare with names enumerated under the project's fixed reports folder.
        // A deterministic build may have several matches. Never treat latest as another build.
        internal static FileInfo[] FindReports(string fingerprint)
        {
            if (!ValidFingerprint(fingerprint)) return Array.Empty<FileInfo>();
            var files = ReportHistory().Where(f => f.Name.StartsWith(fingerprint, StringComparison.Ordinal) &&
                TryReadReport(f, out var report) && report.BuildFingerprint == fingerprint)
                .OrderByDescending(f => f.LastWriteTimeUtc).ToArray();
            if (files.Length != 0) return files;
            var latest = LatestSnapshot;
            return TryReadReport(latest, out var snapshot) && snapshot.BuildFingerprint == fingerprint
                ? new[] { latest } : Array.Empty<FileInfo>();
        }

        internal static bool CanRemoveHistory(FileInfo file, GuardReport report) =>
            file != null && file.DirectoryName == ReportsFolder && HistoryName.IsMatch(file.Name) &&
            report != null && file.Name.Substring(0, 32) == report.BuildFingerprint &&
            (report.AuditStage == "ndmf-pass" || report.AuditStage == "sdk-preprocess") &&
            !string.IsNullOrEmpty(report.PackageVersion) && !string.IsNullOrEmpty(report.Mode) &&
            DateTime.TryParseExact(report.CreatedUtc, "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _);

        internal static bool SameBuild(GuardReport a, GuardReport b) => a != null && b != null &&
            a.BuildFingerprint == b.BuildFingerprint && a.CreatedUtc == b.CreatedUtc &&
            a.AuditStage == b.AuditStage && a.PackageVersion == b.PackageVersion && a.Mode == b.Mode;

        // The window passes the displayed file snapshot after confirmation. The
        // existing 12-build retention limit uses the same checks for expired files.
        internal static bool TryRemoveHistory(FileInfo selected, GuardReport displayed)
        {
            try
            {
                if (!CanRemoveHistory(selected, displayed)) return false;
                var current = ReportHistory().FirstOrDefault(f => f.FullName == selected.FullName);
                if (!TryReadReport(current, out var fresh) || !SameBuild(displayed, fresh) ||
                    selected.Length != current.Length || selected.LastWriteTimeUtc != current.LastWriteTimeUtc ||
                    !LocalDirectory()) return false;
                current.Refresh();
                if (!OrdinaryFile(current) || current.Length != selected.Length ||
                    current.LastWriteTimeUtc != selected.LastWriteTimeUtc) return false;
                current.Delete();
                return true;
            }
            catch (Exception e) when (FileError(e)) { return false; }
        }
    }
}
