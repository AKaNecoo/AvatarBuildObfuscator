// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 Avatar Build Obfuscator contributors

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace AvatarTools.Obfuscation.Editor
{
    public sealed partial class BuildReportWindow
    {
        private FileInfo selectedFile;
        private ToolbarButton removeHistory;
        private TextField fingerprintInput;
        private string fingerprintFilter;
        private bool modelLookup;
        private int matchedHistoryCount;

        private void AddHistoryControls(VisualElement root, Toolbar toolbar)
        {
            removeHistory = new ToolbarButton(RemoveSelectedHistory)
            {
                name = "remove-history",
                text = T("删除所选历史…", "Delete selected record…", "選択した履歴を削除…"),
                tooltip = T("仅删除选中的一份构建历史。保留 latest.json。",
                    "Delete one selected build record. Keep latest.json.",
                    "選択したビルド履歴を 1 件だけ削除します。latest.json は残ります。")
            };
            toolbar.Add(removeHistory);
            var row = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            fingerprintInput = new TextField(T("完整构建指纹", "Full fingerprint", "ビルド識別子"))
            {
                name = "fingerprint-input", value = fingerprintFilter ?? ""
            };
            fingerprintInput.style.flexGrow = 1;
            fingerprintInput.style.minWidth = 0;
            fingerprintInput.labelElement.style.minWidth = 105;
            fingerprintInput.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter) return;
                LookupFingerprint();
                e.StopPropagation();
            });
            row.Add(fingerprintInput);
            row.Add(new Button(LookupFingerprint) { name = "lookup-fingerprint", text = T("本地查找", "Find locally", "ローカル検索") });
            row.Add(new Button(() => ShowFingerprint(null, false)) { name = "all-history", text = T("全部", "All", "すべて") });
            root.Add(row);
        }

        private void LookupFingerprint() => ShowFingerprint(fingerprintInput.value ?? "", false);

        private void ShowFingerprint(string value, bool fromModel)
        {
            fingerprintFilter = value;
            modelLookup = fromModel;
            fingerprintInput.SetValueWithoutNotify(value ?? "");
            RefreshHistory();
        }

        private void ClearModelLookup()
        {
            if (modelLookup) ShowFingerprint(null, false);
        }

        private FileInfo[] HistorySelection()
        {
            if (fingerprintFilter == null)
            {
                var history = BuildMetadataInspection.ReportHistory().OrderByDescending(f => f.LastWriteTimeUtc).ToArray();
                if (history.Length != 0) return history;
                var latest = BuildMetadataInspection.LatestSnapshot;
                return BuildMetadataInspection.TryReadReport(latest, out _) ? new[] { latest } : Array.Empty<FileInfo>();
            }
            if (!BuildMetadataInspection.ValidFingerprint(fingerprintFilter))
            {
                body.Add(new HelpBox(T("请输入完整的 32 位小写十六进制指纹（0–9、a–f）。",
                    "Enter exactly 32 lowercase hexadecimal characters (0–9, a–f).",
                    "小文字の 16 進数（0–9、a–f）を 32 桁すべて入力してください。"), HelpBoxMessageType.Warning));
                return Array.Empty<FileInfo>();
            }
            var matches = BuildMetadataInspection.FindReports(fingerprintFilter);
            matchedHistoryCount = matches.Length;
            string status = matches.Length == 0 ? T("本工程没有匹配的报告。历史可能已清理，或当时未启用报告。",
                "No matching report in this project. The history may have expired or auditing may have been off.",
                "このプロジェクトに該当するレポートはありません。履歴が削除済みか、監査が無効だった可能性があります。") :
                T("本地匹配", "Local matches", "ローカルの一致件数") + " " + matches.Length + " · " +
                T("指纹可以重复或被复制，不能证明归属。", "IDs can repeat or be copied. A match cannot prove ownership.",
                    "識別子は重複や複製が可能で、所有権を証明できません。");
            body.Add(new HelpBox(status, HelpBoxMessageType.Info) { name = "lookup-status" });
            return matches;
        }

        private void RemoveSelectedHistory()
        {
            var file = selectedFile;
            var displayed = report;
            if (!BuildMetadataInspection.CanRemoveHistory(file, displayed)) return;
            bool active = BuildMetadataInspection.TryReadReport(BuildMetadataInspection.LatestSnapshot, out var latest) &&
                BuildMetadataInspection.SameBuild(latest, displayed);
            string message = T("永久删除本工程的以下一份历史记录？", "Permanently delete this one project history record?",
                "このプロジェクトの次の履歴 1 件を完全に削除しますか？") + "\n\n" + file.Name + "\n\n" +
                (active ? T("latest.json 仍保留这次构建的快照。其他历史记录不受影响。",
                    "The latest.json snapshot of this build and all other records will be kept.",
                    "このビルドの latest.json とほかの履歴は残ります。") :
                    T("保留 latest.json 和其他记录。", "Keep latest.json and all other records.", "latest.json とほかの履歴は残ります。"));
            string title = T("删除所选构建历史", "Delete selected build record", "選択したビルド履歴の削除");
            if (!EditorUtility.DisplayDialog(title, message, T("永久删除", "Delete permanently", "完全に削除"),
                T("取消", "Cancel", "キャンセル"))) return;
            if (!BuildMetadataInspection.TryRemoveHistory(file, displayed))
                EditorUtility.DisplayDialog(title, T("未删除。文件已变化或无法安全访问，请刷新后检查。",
                    "Nothing deleted. The file changed or is inaccessible. Refresh and review the selection.",
                    "削除しませんでした。ファイルが変更されたか、アクセスできません。更新して確認してください。"),
                    T("确定", "OK", "閉じる"));
            metadataStatus.text = "";
            RefreshHistory();
        }

        private void AddReadback(VisualElement details)
        {
            var check = report.MetadataCheck;
            if (check == null || check.Version != 1) return;
            if (!report.NoticeEnabled && !report.FingerprintEnabled && !check.DeliveryWritten && check.Issues == 0) return;
            string status = report.AuditStage == "sdk-preprocess" ?
                T("SDK 预处理回读", "SDK preprocess readback", "SDK 前処理後の読み取り") :
                T("构建副本回读", "Build-copy readback", "ビルドコピーの読み取り");
            status += " · " + (check.Issues == 0 ? T("未发现异常", "No issues detected", "異常なし") : IssueSummary(check));
            if (check.DeliveryWritten)
                status += "\n" + T("交付信息完整配对（层级／材质／应写材质）",
                    "Delivery pairs (hierarchy / materials / expected materials)",
                    "納品情報の完全な組（階層／マテリアル／対象マテリアル）") + " " + check.DeliveryHierarchyPairs +
                    " / " + check.DeliveryMaterialPairs + " / " + check.ExpectedDeliveryMaterials;
            details.Add(new HelpBox(status, check.Issues == 0 ? HelpBoxMessageType.Info : HelpBoxMessageType.Warning)
                { name = "metadata-readback" });
        }

        private string IssueSummary(MetadataReadback check)
        {
            var issues = new List<string>();
            if (check.FingerprintConflict) issues.Add(T("指纹冲突", "Fingerprint conflict", "識別子の不一致"));
            if (check.NoticeConflict) issues.Add(T("声明内容或指纹不一致", "Notice text or ID mismatch", "声明または識別子の不一致"));
            if (check.InvalidFingerprints + check.InvalidNotices > 0)
                issues.Add(T("无效指纹／声明", "Invalid IDs / notices", "無効な識別子／声明") + " " +
                    check.InvalidFingerprints + " / " + check.InvalidNotices);
            if (check.MissingFingerprints + check.MissingNotices > 0)
                issues.Add(T("缺失指纹／声明", "Missing IDs / notices", "識別子／声明の欠落") + " " +
                    check.MissingFingerprints + " / " + check.MissingNotices);
            if (check.DuplicateHierarchy) issues.Add(T("层级标记重复或分散", "Duplicate or split hierarchy labels", "階層ラベルの重複または分散"));
            if (check.DuplicateDelivery) issues.Add(T("交付标签重复", "Duplicate delivery labels", "納品ラベルの重複"));
            if (check.CrossChannelConflict) issues.Add(T("交付信息在层级和材质间不一致", "Hierarchy and material delivery labels disagree", "階層とマテリアルの納品情報が不一致"));
            else if (check.DeliveryConflict) issues.Add(T("交付信息冲突", "Delivery conflict", "納品情報の不一致"));
            if (check.InvalidDeliveryLabels > 0)
                issues.Add(T("无效交付标签", "Invalid delivery labels", "無効な納品ラベル") + " " + check.InvalidDeliveryLabels);
            if (check.IncompleteDelivery) issues.Add(T("交付信息缺失或不完整", "Delivery labels missing or incomplete", "納品情報の欠落または不備"));
            return string.Join(" · ", issues);
        }
    }
}
