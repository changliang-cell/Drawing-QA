using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DrawingAudit.Engine;
using DrawingAudit.Models;
using DrawingAudit.RevitBridge;
using Microsoft.Win32;

namespace DrawingAudit.UI
{
    public partial class AuditWindow : Window
    {
        private class RulePresetItem
        {
            public string DisplayName { get; set; }
            public string FilePath { get; set; }
        }

        private readonly AuditExternalEventHandler _eventHandler;
        private readonly List<RulePresetItem> _presets = new List<RulePresetItem>();
        private AuditResult _currentResult;

        public AuditWindow(AuditExternalEventHandler eventHandler)
        {
            InitializeComponent();
            _eventHandler = eventHandler;
            LoadDefaultRulePresets();
        }

        public static string GetRulesDirectory()
        {
            string asmDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "";
            string direct = Path.Combine(asmDir, "rules");
            if (Directory.Exists(direct)) return direct;
            return asmDir;
        }

        private void LoadDefaultRulePresets()
        {
            _presets.Clear();
            string rulesDir = GetRulesDirectory();
            if (Directory.Exists(rulesDir))
            {
                foreach (string file in Directory.GetFiles(rulesDir, "*.json").OrderBy(f => f))
                {
                    string name = Path.GetFileName(file);
                    try
                    {
                        AuditRules parsed = AuditRules.LoadFromFile(file);
                        if (!string.IsNullOrWhiteSpace(parsed.ProfileName))
                        {
                            name = parsed.ProfileName + " (" + Path.GetFileName(file) + ")";
                        }
                    }
                    catch
                    {
                        // keep filename if custom parse fails
                    }
                    _presets.Add(new RulePresetItem { DisplayName = name, FilePath = file });
                }
            }
            CboRules.ItemsSource = null;
            CboRules.ItemsSource = _presets;
            if (_presets.Count > 0)
            {
                RulePresetItem prefer = _presets.FirstOrDefault(p => p.FilePath.IndexOf("tw-ar-dd", StringComparison.OrdinalIgnoreCase) >= 0) ?? _presets[0];
                CboRules.SelectedItem = prefer;
            }
        }

        public void SelectTab(int index)
        {
            if (MainTabControl != null && index >= 0 && index < MainTabControl.Items.Count)
            {
                MainTabControl.SelectedIndex = index;
            }
        }

        public void ClearOnDocumentClosed()
        {
            _currentResult = null;
            GridIssues.ItemsSource = null;
            GridBuildingCode.ItemsSource = null;
            GridCodeIssues.ItemsSource = null;
            GridSheets.ItemsSource = null;
            GridRegulatory.ItemsSource = null;
            GridWarnings.ItemsSource = null;
            GridModules.ItemsSource = null;
            BtnExportHtml.IsEnabled = false;
            BtnExportXlsx.IsEnabled = false;
            KpiScore.Text = "-";
            KpiGate.Text = "文件已關閉";
            KpiBlocker.Text = "0";
            KpiWarning.Text = "0";
            KpiInfo.Text = "0";
            KpiSheetsWarnings.Text = "- / -";
            KpiCodeStatus.Text = "-";
            KpiCodeSub.Text = "§32~§167 條文預檢";
            TxtCodeOccupancyInfo.Text = "適用用途類組：待檢核";
            TxtProjectMeta.Text = "原模型文件已關閉 — 請於新模型中重新執行唯讀檢核";
            TxtStatus.Text = "已清除上一份模型的檢核結果。";
        }

        private void BtnBrowseRule_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dlg = new OpenFileDialog
            {
                Title = "選擇圖面檢核規則 JSON 檔",
                Filter = "規則設定檔 (*.json)|*.json|所有檔案 (*.*)|*.*",
                InitialDirectory = GetRulesDirectory()
            };
            if (dlg.ShowDialog(this) == true)
            {
                RulePresetItem existing = _presets.FirstOrDefault(p => string.Equals(p.FilePath, dlg.FileName, StringComparison.OrdinalIgnoreCase));
                if (existing == null)
                {
                    existing = new RulePresetItem
                    {
                        DisplayName = "[自訂] " + Path.GetFileName(dlg.FileName),
                        FilePath = dlg.FileName
                    };
                    _presets.Add(existing);
                    CboRules.ItemsSource = null;
                    CboRules.ItemsSource = _presets;
                }
                CboRules.SelectedItem = existing;
                TxtStatus.Text = "已載入規則檔：" + dlg.FileName;
            }
        }

        private void BtnRunAudit_Click(object sender, RoutedEventArgs e)
        {
            RulePresetItem selected = CboRules.SelectedItem as RulePresetItem;
            if (selected == null || !File.Exists(selected.FilePath))
            {
                MessageBox.Show(this, "找不到有效的規則設定 JSON 檔，請點擊「瀏覽 JSON...」指定檔案。", "DrawingAudit", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            BtnRunAudit.IsEnabled = false;
            TxtStatus.Text = "正在執行四層唯讀檢核，請稍候...";

            string occOverride = "";
            if (CboOccupancy.SelectedItem is ComboBoxItem occItem && occItem.Tag is string tagStr)
            {
                occOverride = tagStr;
            }

            AuditRunOptions opts = new AuditRunOptions
            {
                RulesFilePath = selected.FilePath,
                PrefixOverride = TxtPrefixOverride.Text ?? "",
                RunLayer1 = ChkL1.IsChecked == true,
                RunLayer2 = ChkL2.IsChecked == true,
                RunLayer3 = ChkL3.IsChecked == true,
                RunLayer4 = ChkL4.IsChecked == true,
                RunBuildingCodeReview = ChkBuildingCode.IsChecked == true,
                Run3DRaycastChecks = Chk3DRaycast.IsChecked == true,
                RunStairHeadroomCheck = Chk3DRaycast.IsChecked == true,
                OccupancyOverride = occOverride
            };

            _eventHandler.Enqueue(new AuditPendingRequest
            {
                Kind = AuditActionKind.RunAudit,
                RunOptions = opts,
                UiDispatcher = Dispatcher,
                OnStatus = msg => TxtStatus.Text = msg,
                OnAuditDone = (res, err) =>
                {
                    BtnRunAudit.IsEnabled = true;
                    if (!string.IsNullOrEmpty(err) || res == null)
                    {
                        TxtStatus.Text = "檢核失敗：" + (err ?? "未知錯誤");
                        MessageBox.Show(this, "檢核失敗：\n" + (err ?? "未知錯誤"), "DrawingAudit", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }
                    BindAuditResult(res);
                }
            });
        }

        private void BindAuditResult(AuditResult res)
        {
            _currentResult = res;
            BtnExportHtml.IsEnabled = true;
            BtnExportXlsx.IsEnabled = true;

            TxtProjectMeta.Text = string.Format(
                "專案：{0} ｜ 規則：{1} ｜ 產出時間：{2} ｜ 耗時：{3} ms",
                res.Meta.DocumentTitle, res.Meta.ProfileName, res.Meta.GeneratedAt, res.Meta.ElapsedMs);

            KpiScore.Text = res.Summary.ReadinessScore + "%";
            KpiGate.Text = res.Summary.BlockerCount > 0
                ? "禁止出圖 (含 BLOCKER)"
                : (res.Summary.WarningCount > 0 ? "須工程師複核簽認" : "可出圖 (PASS)");
            KpiBlocker.Text = res.Summary.BlockerCount.ToString();
            KpiWarning.Text = res.Summary.WarningCount.ToString();
            KpiInfo.Text = res.Summary.InfoCount.ToString();
            KpiSheetsWarnings.Text = res.Summary.TargetSheetCount + " / " + res.Summary.TotalModelWarnings;
            KpiTotalSheets.Text = "全模型共 " + res.Summary.TotalSheetsInModel + " 張圖紙";
            int codeTotal = res.BuildingCodeChecks.Count;
            int codeFails = res.Summary.BuildingCodeBlockers + res.Summary.BuildingCodeWarnings;
            KpiCodeStatus.Text = codeTotal > 0 ? (res.Summary.BuildingCodePassed + " 過 / " + codeFails + " 異") : "已略過";
            KpiCodeSub.Text = codeTotal > 0
                ? ("共 " + codeTotal + " 項・人工確認 " + res.Summary.BuildingCodeManual + " 項")
                : "未啟用 L5 檢核";
            TxtCodeOccupancyInfo.Text = "適用用途類組：" + (string.IsNullOrEmpty(res.Meta.OccupancyProfile) ? "依規則檔" : res.Meta.OccupancyProfile);
            TxtLinkedModels.Text = "連結模型：" + (string.IsNullOrEmpty(res.Meta.LinkedModelSummary) ? "無" : res.Meta.LinkedModelSummary)
                + (string.IsNullOrEmpty(res.Meta.SpatialSummary) ? "" : (" ｜ 空間索引：" + res.Meta.SpatialSummary));

            // Populate Layer filter dropdown
            CboLayerFilter.SelectionChanged -= IssueFilterChanged;
            CboLayerFilter.Items.Clear();
            CboLayerFilter.Items.Add("全部檢核層");
            foreach (string l in res.Issues.Select(i => i.Layer).Where(l => !string.IsNullOrEmpty(l)).Distinct())
            {
                CboLayerFilter.Items.Add(l);
            }
            CboLayerFilter.SelectedIndex = 0;
            CboLayerFilter.SelectionChanged += IssueFilterChanged;

            // Populate Level filter dropdown
            CboLevelFilter.SelectionChanged -= IssueFilterChanged;
            CboLevelFilter.Items.Clear();
            CboLevelFilter.Items.Add("全部樓層");
            List<string> levelList = res.Issues
                .Select(i => i.Level)
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .Distinct()
                .ToList();
            levelList.Sort(SpatialMath.CompareNatural);
            foreach (string lv in levelList)
            {
                CboLevelFilter.Items.Add(lv);
            }
            CboLevelFilter.SelectedIndex = 0;
            CboLevelFilter.SelectionChanged += IssueFilterChanged;

            ApplyIssueFilter();
            ApplyCodeFilter();
            ApplyCodeIssueFilter(null);
            ApplySheetFilter();
            GridRegulatory.ItemsSource = res.Regulatory;
            GridWarnings.ItemsSource = res.ModelWarnings;
            GridModules.ItemsSource = res.Meta.ModuleStatus;

            TxtStatus.Text = string.Format(
                "檢核完成（耗時 {0} ms）：目標圖紙 {1} 張，技術規則 {2} 項，BLOCKER={3}，WARNING={4}，INFO={5}。",
                res.Meta.ElapsedMs, res.Summary.TargetSheetCount, codeTotal, res.Summary.BlockerCount, res.Summary.WarningCount, res.Summary.InfoCount);
        }

        private void IssueFilterChanged(object sender, EventArgs e)
        {
            ApplyIssueFilter();
        }

        private void ApplyIssueFilter()
        {
            if (_currentResult == null) return;
            string q = (TxtIssueSearch.Text ?? "").Trim();
            bool incB = ChkSevBlocker.IsChecked == true;
            bool incW = ChkSevWarning.IsChecked == true;
            bool incI = ChkSevInfo.IsChecked == true;
            string layerFilter = CboLayerFilter.SelectedItem as string;
            if (layerFilter == "全部檢核層") layerFilter = null;
            string levelFilter = CboLevelFilter.SelectedItem as string;
            if (levelFilter == "全部樓層") levelFilter = null;

            List<AuditIssue> filtered = _currentResult.Issues.Where(it =>
            {
                if (it.Severity == "BLOCKER" && !incB) return false;
                if (it.Severity == "WARNING" && !incW) return false;
                if (it.Severity == "INFO" && !incI) return false;
                if (!string.IsNullOrEmpty(layerFilter) && it.Layer != layerFilter) return false;
                if (!string.IsNullOrEmpty(levelFilter) && !string.Equals(it.Level, levelFilter, StringComparison.Ordinal)) return false;
                if (!string.IsNullOrEmpty(q))
                {
                    bool hit = (it.Id ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.SheetNumber ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.SheetName ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.ViewName ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.Level ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.RoomName ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.GridRef ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.Location ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.ElementDesc ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.RuleId ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.Summary ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                            || (it.Detail ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!hit) return false;
                }
                return true;
            }).ToList();

            GridIssues.ItemsSource = filtered;
            TxtFilteredCount.Text = "顯示 " + filtered.Count + " / " + _currentResult.Issues.Count + " 筆";
        }

        private void SheetFilterChanged(object sender, EventArgs e)
        {
            ApplySheetFilter();
        }

        private void CodeFilterChanged(object sender, EventArgs e)
        {
            ApplyCodeFilter();
        }

        private void ApplyCodeFilter()
        {
            if (_currentResult == null) return;
            string q = (TxtCodeSearch.Text ?? "").Trim();
            string statusFilter = null;
            if (CboCodeStatus.SelectedItem is ComboBoxItem cbi)
            {
                string val = cbi.Content as string;
                if (val == "BLOCKER" || val == "WARNING" || val == "PASS" || val == "MANUAL" || val == "SKIPPED")
                    statusFilter = val;
            }

            List<BuildingCodeCheckRow> filtered = _currentResult.BuildingCodeChecks.Where(c =>
            {
                if (!string.IsNullOrEmpty(statusFilter) && c.Status != statusFilter) return false;
                if (!string.IsNullOrEmpty(q))
                {
                    bool hit = (c.Article ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                            || (c.Category ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                            || (c.Title ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                            || (c.Summary ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                            || (c.Detail ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                            || (c.SampleLocationsText ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!hit) return false;
                }
                return true;
            }).ToList();

            GridBuildingCode.ItemsSource = filtered;
        }

        private void GridBuildingCode_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            BuildingCodeCheckRow sel = GridBuildingCode.SelectedItem as BuildingCodeCheckRow;
            ApplyCodeIssueFilter(sel);
        }

        private void ApplyCodeIssueFilter(BuildingCodeCheckRow selectedArticle)
        {
            if (_currentResult == null) return;
            IEnumerable<AuditIssue> l5 = _currentResult.Issues.Where(i => i.Layer == "L5_建築技術規則檢討");
            if (selectedArticle != null && !string.IsNullOrWhiteSpace(selectedArticle.Article))
            {
                List<string> tokens = ExtractArticleTokens(selectedArticle.Article);
                if (tokens.Count > 0)
                {
                    List<AuditIssue> matched = l5.Where(i =>
                        tokens.Any(t => (i.RuleId ?? "").IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0
                                     || (i.Summary ?? "").IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
                    if (matched.Count > 0 || selectedArticle.FailCount == 0)
                    {
                        GridCodeIssues.ItemsSource = matched;
                        TxtCodeIssuesTitle.Text = "所選條文異常明細（" + selectedArticle.Article + " " + selectedArticle.Title + "：" + matched.Count + " 筆；雙擊定位）";
                        return;
                    }
                }
            }
            List<AuditIssue> allL5 = l5.ToList();
            GridCodeIssues.ItemsSource = allL5;
            TxtCodeIssuesTitle.Text = "L5 建築技術規則個別異常明細（共 " + allL5.Count + " 筆；雙擊定位元件）";
        }

        private static List<string> ExtractArticleTokens(string article)
        {
            List<string> list = new List<string>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(article ?? "", @"\d+"))
            {
                list.Add(m.Value);
            }
            return list;
        }

        private void LocateSelectedCodeSample()
        {
            BuildingCodeCheckRow row = GridBuildingCode.SelectedItem as BuildingCodeCheckRow;
            if (row == null || row.SampleElementIds == null || row.SampleElementIds.Count == 0)
            {
                TxtStatus.Text = "選取條文無異常範例元素可定位（可點選下方異常明細列雙擊定位）。";
                return;
            }
            _eventHandler.Enqueue(new AuditPendingRequest
            {
                Kind = AuditActionKind.SelectAndZoom,
                ElementIds = row.SampleElementIds,
                UiDispatcher = Dispatcher,
                OnStatus = msg => TxtStatus.Text = msg
            });
        }

        private void BtnLocateCodeSample_Click(object sender, RoutedEventArgs e) => LocateSelectedCodeSample();
        private void GridBuildingCode_MouseDoubleClick(object sender, MouseButtonEventArgs e) => LocateSelectedCodeSample();

        private void GridCodeIssues_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            AuditIssue issue = GridCodeIssues.SelectedItem as AuditIssue;
            if (issue == null) return;
            _eventHandler.Enqueue(new AuditPendingRequest
            {
                Kind = AuditActionKind.SelectAndZoom,
                SheetId = issue.SheetId,
                ViewId = issue.ViewId,
                ElementIds = issue.AllElementIds ?? new List<long>(),
                UiDispatcher = Dispatcher,
                OnStatus = msg => TxtStatus.Text = msg
            });
        }

        private void ApplySheetFilter()
        {
            if (_currentResult == null) return;
            string q = (TxtSheetSearch.Text ?? "").Trim();
            string statusFilter = null;
            if (CboSheetStatus.SelectedItem is ComboBoxItem cbi)
            {
                string val = cbi.Content as string;
                if (val == "BLOCKER" || val == "WARNING" || val == "PASS") statusFilter = val;
            }

            List<SheetMatrixRow> filtered = _currentResult.SheetMatrix.Where(s =>
            {
                if (!string.IsNullOrEmpty(statusFilter) && s.Status != statusFilter) return false;
                if (!string.IsNullOrEmpty(q))
                {
                    bool hit = (s.SheetNumber ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                            || (s.SheetName ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!hit) return false;
                }
                return true;
            }).ToList();

            GridSheets.ItemsSource = filtered;
        }

        private void LocateSelectedIssue()
        {
            AuditIssue issue = GridIssues.SelectedItem as AuditIssue;
            if (issue == null)
            {
                TxtStatus.Text = "請先於「待修正清單」選取一筆項目。";
                return;
            }
            _eventHandler.Enqueue(new AuditPendingRequest
            {
                Kind = AuditActionKind.SelectAndZoom,
                SheetId = issue.SheetId,
                ViewId = issue.ViewId,
                ElementIds = issue.AllElementIds ?? new List<long>(),
                UiDispatcher = Dispatcher,
                OnStatus = msg => TxtStatus.Text = msg
            });
        }

        private void BtnLocateElement_Click(object sender, RoutedEventArgs e) => LocateSelectedIssue();
        private void GridIssues_MouseDoubleClick(object sender, MouseButtonEventArgs e) => LocateSelectedIssue();

        private void BtnCopyLocation_Click(object sender, RoutedEventArgs e)
        {
            AuditIssue issue = GridIssues.SelectedItem as AuditIssue;
            if (issue == null)
            {
                TxtStatus.Text = "請先選取一筆問題列。";
                return;
            }
            string loc = !string.IsNullOrWhiteSpace(issue.Location) ? issue.Location : issue.SheetAndViewDisplay;
            string txt = string.IsNullOrWhiteSpace(loc)
                ? (issue.Summary ?? "")
                : (loc + " — " + (issue.Summary ?? ""));
            if (string.IsNullOrWhiteSpace(txt))
            {
                TxtStatus.Text = "選取列沒有位置資訊可複製。";
                return;
            }
            Clipboard.SetText(txt);
            TxtStatus.Text = "已複製位置描述至剪貼簿：" + loc;
        }

        private void OpenSelectedSheet()
        {
            SheetMatrixRow row = GridSheets.SelectedItem as SheetMatrixRow;
            if (row == null) return;
            _eventHandler.Enqueue(new AuditPendingRequest
            {
                Kind = AuditActionKind.OpenSheet,
                SheetId = row.SheetId,
                UiDispatcher = Dispatcher,
                OnStatus = msg => TxtStatus.Text = msg
            });
        }

        private void BtnOpenSheet_Click(object sender, RoutedEventArgs e) => OpenSelectedSheet();
        private void GridSheets_MouseDoubleClick(object sender, MouseButtonEventArgs e) => OpenSelectedSheet();

        private void GridWarnings_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            ModelWarningRow row = GridWarnings.SelectedItem as ModelWarningRow;
            if (row == null || row.SampleElementIds == null || row.SampleElementIds.Count == 0) return;
            _eventHandler.Enqueue(new AuditPendingRequest
            {
                Kind = AuditActionKind.SelectAndZoom,
                ElementIds = row.SampleElementIds,
                UiDispatcher = Dispatcher,
                OnStatus = msg => TxtStatus.Text = msg
            });
        }

        private void BtnInspectModel_Click(object sender, RoutedEventArgs e)
        {
            _eventHandler.Enqueue(new AuditPendingRequest
            {
                Kind = AuditActionKind.InspectMetadata,
                UiDispatcher = Dispatcher,
                OnStatus = msg => TxtStatus.Text = msg,
                OnMetadataDone = info =>
                {
                    Window dlg = new Window
                    {
                        Title = "目前模型參數探勘（供新專案規則 JSON 填寫參考）",
                        Width = 680,
                        Height = 560,
                        Owner = this,
                        WindowStartupLocation = WindowStartupLocation.CenterOwner,
                        Background = System.Windows.Media.Brushes.White
                    };
                    TextBox tb = new TextBox
                    {
                        Text = info,
                        IsReadOnly = true,
                        AcceptsReturn = true,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                        FontFamily = new System.Windows.Media.FontFamily("Consolas, Microsoft JhengHei"),
                        FontSize = 12,
                        Margin = new Thickness(12)
                    };
                    dlg.Content = tb;
                    dlg.ShowDialog();
                }
            });
        }

        private void BtnExportHtml_Click(object sender, RoutedEventArgs e)
        {
            if (_currentResult == null) return;
            string safeDoc = SanitizeFilePart(_currentResult.Meta.DocumentTitle);
            SaveFileDialog dlg = new SaveFileDialog
            {
                Title = "匯出離線互動式 HTML 檢核儀表板",
                Filter = "HTML 儀表板 (*.html)|*.html",
                FileName = safeDoc + "_qa-report.html"
            };
            if (dlg.ShowDialog(this) != true) return;

            OfflineHtmlExporter.Export(_currentResult, dlg.FileName);
            App.LastExportedHtmlPath = dlg.FileName;
            TxtStatus.Text = "已匯出 HTML 報告：" + dlg.FileName;

            if (MessageBox.Show(this, "已成功匯出離線 HTML 儀表板：\n" + dlg.FileName + "\n\n是否立即以瀏覽器開啟？",
                "DrawingAudit", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            {
                Process.Start(new ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
            }
        }

        private void BtnExportXlsx_Click(object sender, RoutedEventArgs e)
        {
            if (_currentResult == null) return;
            string safeDoc = SanitizeFilePart(_currentResult.Meta.DocumentTitle);
            SaveFileDialog dlg = new SaveFileDialog
            {
                Title = "匯出五工作表 Excel 簽核追蹤簿",
                Filter = "Excel 活頁簿 (*.xlsx)|*.xlsx",
                FileName = safeDoc + "_qa-signoff.xlsx"
            };
            if (dlg.ShowDialog(this) != true) return;

            NativeXlsxExporter.Export(_currentResult, dlg.FileName);
            TxtStatus.Text = "已匯出 Excel 簽核表：" + dlg.FileName;

            if (MessageBox.Show(this, "已成功匯出 Excel 簽核表：\n" + dlg.FileName + "\n\n是否立即開啟？",
                "DrawingAudit", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            {
                Process.Start(new ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
            }
        }

        private static string SanitizeFilePart(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "RevitProject";
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                s = s.Replace(c, '_');
            }
            return s.Trim();
        }
    }
}
