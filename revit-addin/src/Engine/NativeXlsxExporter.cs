using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using DrawingAudit.Models;

namespace DrawingAudit.Engine
{
    public static class NativeXlsxExporter
    {
        private class SheetSpec
        {
            public string Name { get; set; } = "";
            public string SafeName { get; set; } = "";
            public List<ColumnSpec> Columns { get; set; } = new List<ColumnSpec>();
            public List<object[]> Rows { get; set; } = new List<object[]>();
            public int? RowSeverityColIndex { get; set; }
        }

        private class ColumnSpec
        {
            public string Header { get; set; }
            public int Width { get; set; }

            public ColumnSpec(string header, int width)
            {
                Header = header;
                Width = width;
            }
        }

        public static string SanitizeXmlText(object val)
        {
            if (val == null) return string.Empty;
            string s = Convert.ToString(val, CultureInfo.InvariantCulture) ?? string.Empty;
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch == '\r') continue;
                if (ch < 0x20 && ch != '\n' && ch != '\t') continue;
                if (ch == '&') sb.Append("&amp;");
                else if (ch == '<') sb.Append("&lt;");
                else if (ch == '>') sb.Append("&gt;");
                else if (ch == '"') sb.Append("&quot;");
                else if (ch == '\'') sb.Append("&apos;");
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        private static string SanitizeSheetName(string name, HashSet<string> usedNames)
        {
            string raw = string.IsNullOrWhiteSpace(name) ? "Sheet" : name;
            StringBuilder sb = new StringBuilder(raw.Length);
            foreach (char ch in raw)
            {
                if (ch < 0x20 || ch == ':' || ch == '\\' || ch == '/' || ch == '?' || ch == '*' || ch == '[' || ch == ']')
                    sb.Append('_');
                else
                    sb.Append(ch);
            }
            string clean = sb.ToString().Trim();
            if (clean.Length == 0) clean = "Sheet";
            if (clean.Length > 31) clean = clean.Substring(0, 31);

            string candidate = clean;
            int idx = 1;
            while (usedNames.Contains(candidate))
            {
                string suffix = "_" + idx++;
                int maxPrefix = Math.Max(1, 31 - suffix.Length);
                candidate = (clean.Length > maxPrefix ? clean.Substring(0, maxPrefix) : clean) + suffix;
            }
            usedNames.Add(candidate);
            return candidate;
        }

        private static string ColLetter(int colIndexZeroBased)
        {
            int n = colIndexZeroBased + 1;
            string s = "";
            while (n > 0)
            {
                int rem = (n - 1) % 26;
                s = (char)('A' + rem) + s;
                n = (n - 1) / 26;
            }
            return s;
        }

        private static int ResolveSeverityStyle(object val)
        {
            if (val == null) return 0;
            string s = Convert.ToString(val, CultureInfo.InvariantCulture)?.Trim().ToUpperInvariant() ?? "";
            if (s == "BLOCKER" || s == "FAIL" || s == "禁止出圖") return 2;
            if (s == "WARNING" || s == "WARN" || s == "需複核") return 3;
            if (s == "INFO" || s == "MANUAL" || s == "待確認") return 4;
            if (s == "PASS" || s == "OK" || s == "可出圖") return 5;
            return 0;
        }

        private static bool TryGetNumeric(object val, out double num)
        {
            if (val is int i) { num = i; return true; }
            if (val is long l) { num = l; return true; }
            if (val is double d && !double.IsNaN(d) && !double.IsInfinity(d)) { num = d; return true; }
            if (val is float f && !float.IsNaN(f) && !float.IsInfinity(f)) { num = f; return true; }
            if (val is decimal dec) { num = (double)dec; return true; }
            num = 0;
            return false;
        }

        public static void Export(AuditResult result, string filePath, bool showIds = false)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentNullException(nameof(filePath));

            List<SheetSpec> sheets = BuildWorkbookSheets(result, showIds);
            WriteWorkbook(filePath, sheets);
        }

        private static List<SheetSpec> BuildWorkbookSheets(AuditResult result, bool showIds = false)
        {
            AuditMeta meta = result.Meta ?? new AuditMeta();
            AuditSummary summary = result.Summary ?? new AuditSummary();

            // 00_總覽摘要
            List<object[]> overviewRows = new List<object[]>
            {
                new object[] { "專案名稱", meta.DocumentTitle, "目前開啟之 Revit 模型" },
                new object[] { "檢核規則檔", meta.ProfileName, "可切換專案自訂 JSON 規則檔" },
                new object[] { "產出時間", meta.GeneratedAt, "Revit 內建唯讀五層檢核引擎" },
                new object[] { "執行耗時", meta.ElapsedMs + " ms", "零交易、零模型修改" },
                new object[] { "目標檢核圖紙數", summary.TargetSheetCount, "全模型共 " + summary.TotalSheetsInModel + " 張圖紙" },
                new object[] { "出圖準備度評分", summary.ReadinessScore + "%", summary.BlockerCount > 0 ? "禁止出圖 (含 Blocker)" : "無 Blocker" },
                new object[] { "BLOCKER 總數", summary.BlockerCount, "須全數排除才能發圖" },
                new object[] { "WARNING 總數", summary.WarningCount, "須人工複核簽認" },
                new object[] { "INFO 總數", summary.InfoCount, "建議改善項目" },
                new object[] { "Revit 模型警告總數", summary.TotalModelWarnings, "共 " + summary.ModelWarningGroups + " 個警告群組" },
                new object[] { "建築技術規則用途類組", string.IsNullOrEmpty(meta.OccupancyProfile) ? "依規則檔預設" : meta.OccupancyProfile, "台灣建築技術規則建築設計施工編" },
                new object[] { "技術規則檢討 (L5)", "通過 " + summary.BuildingCodePassed + " / 警告 " + summary.BuildingCodeWarnings + " / 禁止 " + summary.BuildingCodeBlockers + " / 人工 " + summary.BuildingCodeManual, "詳見 05_技術規則檢討 工作表" },
                new object[] { "空間定位資料", string.IsNullOrEmpty(meta.SpatialSummary) ? "未啟用" : meta.SpatialSummary, "樓層／空間房間／結構軸網／圖紙視圖對照" }
            };
            foreach (LayerStatRow l in result.LayerStats)
            {
                overviewRows.Add(new object[]
                {
                    l.Label,
                    "B:" + l.Blocker + " / W:" + l.Warning + " / I:" + l.Info,
                    "五層分類統計"
                });
            }

            SheetSpec sheet0 = new SheetSpec
            {
                Name = "00_總覽摘要",
                Columns = new List<ColumnSpec>
                {
                    new ColumnSpec("檢核指標", 28),
                    new ColumnSpec("數值 / 狀態", 32),
                    new ColumnSpec("說明", 52)
                },
                Rows = overviewRows
            };

            // 01_待修正清單_全表
            List<object[]> issueRows = new List<object[]>();
            foreach (AuditIssue i in result.Issues)
            {
                string sheetView = !string.IsNullOrEmpty(i.SheetNumber)
                    ? (!string.IsNullOrEmpty(i.SheetName) ? (i.SheetNumber + " " + i.SheetName) : i.SheetNumber)
                    : (!string.IsNullOrEmpty(i.ViewName) ? i.ViewName : "全案模型");
                string locDisp = !string.IsNullOrEmpty(i.Location) ? i.Location : i.SheetAndViewDisplay;
                if (showIds)
                {
                    issueRows.Add(new object[]
                    {
                        i.Id,
                        i.Severity,
                        i.Layer,
                        i.Series,
                        sheetView,
                        i.Level,
                        locDisp,
                        i.ViewId > 0 ? i.ViewId.ToString(CultureInfo.InvariantCulture) : "",
                        i.ElementIdText,
                        i.Summary,
                        i.Detail,
                        i.RecommendedAction,
                        "",
                        "待處理"
                    });
                }
                else
                {
                    issueRows.Add(new object[]
                    {
                        i.Id,
                        i.Severity,
                        i.Layer,
                        i.Series,
                        sheetView,
                        i.Level,
                        locDisp,
                        i.Summary,
                        i.Detail,
                        i.RecommendedAction,
                        "",
                        "待處理"
                    });
                }
            }

            List<ColumnSpec> sheet1Cols = new List<ColumnSpec>
            {
                new ColumnSpec("編號", 12),
                new ColumnSpec("等級", 12),
                new ColumnSpec("檢核層", 20),
                new ColumnSpec("系列", 10),
                new ColumnSpec("圖紙／視圖名稱", 28),
                new ColumnSpec("樓層", 12),
                new ColumnSpec("所在位置（空間／軸網）", 38)
            };
            if (showIds)
            {
                sheet1Cols.Add(new ColumnSpec("ViewId", 12));
                sheet1Cols.Add(new ColumnSpec("ElementId", 18));
            }
            sheet1Cols.Add(new ColumnSpec("問題摘要", 40));
            sheet1Cols.Add(new ColumnSpec("詳細說明", 50));
            sheet1Cols.Add(new ColumnSpec("建議處置", 40));
            sheet1Cols.Add(new ColumnSpec("負責人", 14));
            sheet1Cols.Add(new ColumnSpec("簽核狀態", 14));

            SheetSpec sheet1 = new SheetSpec
            {
                Name = "01_待修正清單_全表",
                RowSeverityColIndex = 1,
                Columns = sheet1Cols,
                Rows = issueRows
            };

            // 02_圖紙清單檢核
            List<object[]> matrixRows = new List<object[]>();
            foreach (SheetMatrixRow s in result.SheetMatrix)
            {
                matrixRows.Add(new object[]
                {
                    s.SheetNumber,
                    s.SheetName,
                    s.Indexed ? "是" : "否",
                    s.ViewportCount,
                    s.IsEmpty ? "是" : "否",
                    s.OverlapCount,
                    s.TitleblockStatus,
                    s.IssueCount,
                    s.Status
                });
            }

            SheetSpec sheet2 = new SheetSpec
            {
                Name = "02_圖紙清單檢核",
                RowSeverityColIndex = 8,
                Columns = new List<ColumnSpec>
                {
                    new ColumnSpec("圖號", 14),
                    new ColumnSpec("圖紙名稱", 38),
                    new ColumnSpec("索引納管", 12),
                    new ColumnSpec("視埠數", 10),
                    new ColumnSpec("空圖", 10),
                    new ColumnSpec("視埠重疊數", 12),
                    new ColumnSpec("圖框狀態", 24),
                    new ColumnSpec("問題數", 10),
                    new ColumnSpec("狀態", 12)
                },
                Rows = matrixRows
            };

            // 03_門窗表對帳
            List<object[]> dwRows = new List<object[]>();
            foreach (DoorWindowAuditRow d in result.DoorWindowRows)
            {
                string dwLoc = !string.IsNullOrEmpty(d.Location)
                    ? d.Location
                    : (!string.IsNullOrEmpty(d.SheetNumber) ? ("圖紙 " + d.SheetNumber) : d.LegendViewName);
                if (showIds)
                {
                    dwRows.Add(new object[]
                    {
                        d.Severity,
                        d.Category,
                        d.Check,
                        d.Mark,
                        d.SheetNumber,
                        d.LegendViewName,
                        dwLoc,
                        d.ElementId,
                        d.Detail
                    });
                }
                else
                {
                    dwRows.Add(new object[]
                    {
                        d.Severity,
                        d.Category,
                        d.Check,
                        d.Mark,
                        d.SheetNumber,
                        d.LegendViewName,
                        dwLoc,
                        d.Detail
                    });
                }
            }

            List<ColumnSpec> dwCols = new List<ColumnSpec>
            {
                new ColumnSpec("等級", 12),
                new ColumnSpec("類別", 8),
                new ColumnSpec("檢核項目", 24),
                new ColumnSpec("門窗編號", 12),
                new ColumnSpec("圖紙", 14),
                new ColumnSpec("圖例視圖", 18),
                new ColumnSpec("所在位置（樓層／空間／軸網）", 34)
            };
            if (showIds) dwCols.Add(new ColumnSpec("元素 ID", 16));
            dwCols.Add(new ColumnSpec("差異明細", 55));

            SheetSpec sheet3 = new SheetSpec
            {
                Name = "03_門窗表對帳",
                RowSeverityColIndex = 0,
                Columns = dwCols,
                Rows = dwRows
            };

            // 04_模型警告與法規
            List<object[]> healthRows = new List<object[]>();
            foreach (RegulatoryRow r in result.Regulatory)
            {
                healthRows.Add(new object[]
                {
                    r.Status,
                    "法規預檢",
                    r.Title + "：" + r.Summary,
                    r.Detail
                });
            }
            foreach (ModelWarningRow w in result.ModelWarnings)
            {
                string wText = w.SampleLocationsText;
                if (showIds && !string.IsNullOrEmpty(w.SampleIdsText))
                {
                    wText = string.IsNullOrEmpty(wText) ? w.SampleIdsText : (wText + " (ID: " + w.SampleIdsText + ")");
                }
                healthRows.Add(new object[]
                {
                    w.Severity,
                    w.Count,
                    w.Message,
                    wText
                });
            }

            SheetSpec sheet4 = new SheetSpec
            {
                Name = "04_模型警告與法規",
                RowSeverityColIndex = 0,
                Columns = new List<ColumnSpec>
                {
                    new ColumnSpec("等級", 12),
                    new ColumnSpec("類別 / 數量", 14),
                    new ColumnSpec("項目 / 警告訊息", 55),
                    new ColumnSpec(showIds ? "明細 / 代表位置與範例 ID" : "明細 / 代表位置（樓層／空間／軸網）", 52)
                },
                Rows = healthRows
            };

            // 05_技術規則檢討
            List<object[]> codeRows = new List<object[]>();
            if (result.BuildingCodeChecks != null)
            {
                foreach (BuildingCodeCheckRow c in result.BuildingCodeChecks)
                {
                    string det = c.Detail ?? "";
                    string locPart = !string.IsNullOrEmpty(c.SampleLocationsText) ? ("位置：" + c.SampleLocationsText) : "";
                    string idPart = (showIds && !string.IsNullOrEmpty(c.SampleIdsText)) ? ("ID: " + c.SampleIdsText) : "";
                    string extra = string.Join(" ｜ ", new[] { locPart, idPart }.Where(x => !string.IsNullOrEmpty(x)));
                    if (!string.IsNullOrEmpty(extra))
                    {
                        det = string.IsNullOrEmpty(det) ? extra : (det + " ｜ " + extra);
                    }
                    codeRows.Add(new object[]
                    {
                        c.Status,
                        c.Article,
                        c.Category,
                        c.Title,
                        c.CheckedCount,
                        c.FailCount,
                        c.Threshold,
                        c.Summary,
                        det,
                        c.Status == "PASS" ? "符合" : (c.Status == "MANUAL" ? "待設計端補齊/確認" : "待修正複核")
                    });
                }
            }

            SheetSpec sheet5 = new SheetSpec
            {
                Name = "05_技術規則檢討",
                RowSeverityColIndex = 0,
                Columns = new List<ColumnSpec>
                {
                    new ColumnSpec("狀態", 12),
                    new ColumnSpec("法規條文", 18),
                    new ColumnSpec("檢討類別", 16),
                    new ColumnSpec("檢討項目", 26),
                    new ColumnSpec("檢核數", 10),
                    new ColumnSpec("異常數", 10),
                    new ColumnSpec("法定基準門檻", 34),
                    new ColumnSpec("實測摘要", 38),
                    new ColumnSpec(showIds ? "明細與代表位置 / 範例 ID" : "明細與代表位置（樓層／空間／軸網）", 54),
                    new ColumnSpec("設計確認 / 簽核備註", 20)
                },
                Rows = codeRows
            };

            return new List<SheetSpec> { sheet0, sheet1, sheet2, sheet3, sheet4, sheet5 };
        }

        private static void WriteWorkbook(string filePath, List<SheetSpec> sheets)
        {
            HashSet<string> usedNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (SheetSpec sh in sheets)
            {
                sh.SafeName = SanitizeSheetName(sh.Name, usedNames);
            }

            List<string> sharedStrings = new List<string>();
            Dictionary<string, int> stringMap = new Dictionary<string, int>(StringComparer.Ordinal);

            int InternString(string str)
            {
                string clean = SanitizeXmlText(str);
                if (stringMap.TryGetValue(clean, out int existing)) return existing;
                int idx = sharedStrings.Count;
                sharedStrings.Add(clean);
                stringMap[clean] = idx;
                return idx;
            }

            List<KeyValuePair<string, string>> sheetFiles = new List<KeyValuePair<string, string>>();

            for (int sIdx = 0; sIdx < sheets.Count; sIdx++)
            {
                SheetSpec sh = sheets[sIdx];
                int colCount = Math.Max(sh.Columns.Count, 1);
                string lastCol = ColLetter(colCount - 1);
                int lastRow = sh.Rows.Count + 1;

                StringBuilder colsSb = new StringBuilder();
                if (sh.Columns.Count > 0)
                {
                    colsSb.Append("<cols>");
                    for (int idx = 0; idx < sh.Columns.Count; idx++)
                    {
                        int width = sh.Columns[idx].Width > 0 ? sh.Columns[idx].Width : 18;
                        colsSb.Append("<col min=\"").Append(idx + 1).Append("\" max=\"").Append(idx + 1)
                              .Append("\" width=\"").Append(width).Append("\" customWidth=\"1\"/>");
                    }
                    colsSb.Append("</cols>");
                }

                StringBuilder headerCellsSb = new StringBuilder();
                for (int cIdx = 0; cIdx < sh.Columns.Count; cIdx++)
                {
                    string refCell = ColLetter(cIdx) + "1";
                    int sId = InternString(sh.Columns[cIdx].Header ?? "");
                    headerCellsSb.Append("<c r=\"").Append(refCell).Append("\" t=\"s\" s=\"1\"><v>").Append(sId).Append("</v></c>");
                }
                string headerRowXml = "<row r=\"1\" ht=\"24\" customHeight=\"1\">" + headerCellsSb + "</row>";

                StringBuilder bodyRowsSb = new StringBuilder();
                for (int rIdx = 0; rIdx < sh.Rows.Count; rIdx++)
                {
                    object[] row = sh.Rows[rIdx];
                    int excelRow = rIdx + 2;
                    int sevStyle = (sh.RowSeverityColIndex.HasValue && sh.RowSeverityColIndex.Value < row.Length)
                        ? ResolveSeverityStyle(row[sh.RowSeverityColIndex.Value])
                        : 0;

                    bodyRowsSb.Append("<row r=\"").Append(excelRow).Append("\">");
                    for (int cIdx = 0; cIdx < sh.Columns.Count; cIdx++)
                    {
                        string refCell = ColLetter(cIdx) + excelRow;
                        object rawVal = cIdx < row.Length ? row[cIdx] : "";
                        int cellStyle = (sh.RowSeverityColIndex.HasValue && cIdx == sh.RowSeverityColIndex.Value && sevStyle != 0)
                            ? sevStyle
                            : 0;

                        if (TryGetNumeric(rawVal, out double num))
                        {
                            bodyRowsSb.Append("<c r=\"").Append(refCell).Append("\" s=\"").Append(cellStyle).Append("\"><v>")
                                      .Append(num.ToString(CultureInfo.InvariantCulture)).Append("</v></c>");
                        }
                        else
                        {
                            int sId = InternString(rawVal == null ? "" : Convert.ToString(rawVal, CultureInfo.InvariantCulture));
                            bodyRowsSb.Append("<c r=\"").Append(refCell).Append("\" t=\"s\" s=\"").Append(cellStyle).Append("\"><v>")
                                      .Append(sId).Append("</v></c>");
                        }
                    }
                    bodyRowsSb.Append("</row>");
                }

                string autoFilterXml = sh.Columns.Count > 0 ? "<autoFilter ref=\"A1:" + lastCol + lastRow + "\"/>" : "";
                string sheetXml = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n"
                    + "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/relationships\">\n"
                    + "  <sheetViews>\n"
                    + "    <sheetView workbookViewId=\"0\">\n"
                    + "      <pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/>\n"
                    + "    </sheetView>\n"
                    + "  </sheetViews>\n"
                    + "  <sheetFormatPr defaultRowHeight=\"20\"/>\n"
                    + "  " + colsSb + "\n"
                    + "  <sheetData>" + headerRowXml + bodyRowsSb + "</sheetData>\n"
                    + "  " + autoFilterXml + "\n"
                    + "</worksheet>";

                sheetFiles.Add(new KeyValuePair<string, string>("xl/worksheets/sheet" + (sIdx + 1) + ".xml", sheetXml));
            }

            StringBuilder sstSb = new StringBuilder();
            sstSb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n");
            sstSb.Append("<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" count=\"")
                 .Append(sharedStrings.Count).Append("\" uniqueCount=\"").Append(sharedStrings.Count).Append("\">\n");
            foreach (string s in sharedStrings)
            {
                sstSb.Append("  <si><t xml:space=\"preserve\">").Append(s).Append("</t></si>\n");
            }
            sstSb.Append("</sst>");

            const string stylesXml = @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<styleSheet xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"">
  <fonts count=""6"">
    <font><sz val=""10""/><color rgb=""FF0F172A""/><name val=""Microsoft JhengHei""/></font>
    <font><b/><sz val=""10""/><color rgb=""FFFFFFFF""/><name val=""Microsoft JhengHei""/></font>
    <font><b/><sz val=""10""/><color rgb=""FF991B1B""/><name val=""Microsoft JhengHei""/></font>
    <font><b/><sz val=""10""/><color rgb=""FF92400E""/><name val=""Microsoft JhengHei""/></font>
    <font><b/><sz val=""10""/><color rgb=""FF1E40AF""/><name val=""Microsoft JhengHei""/></font>
    <font><b/><sz val=""10""/><color rgb=""FF166534""/><name val=""Microsoft JhengHei""/></font>
  </fonts>
  <fills count=""7"">
    <fill><patternFill patternType=""none""/></fill>
    <fill><patternFill patternType=""gray125""/></fill>
    <fill><patternFill patternType=""solid""><fgColor rgb=""FF1E293B""/></patternFill></fill>
    <fill><patternFill patternType=""solid""><fgColor rgb=""FFFEE2E2""/></patternFill></fill>
    <fill><patternFill patternType=""solid""><fgColor rgb=""FFFEF3C7""/></patternFill></fill>
    <fill><patternFill patternType=""solid""><fgColor rgb=""FFDBEAFE""/></patternFill></fill>
    <fill><patternFill patternType=""solid""><fgColor rgb=""FFDCFCE7""/></patternFill></fill>
  </fills>
  <borders count=""2"">
    <border><left/><right/><top/><bottom/><diagonal/></border>
    <border>
      <left style=""thin""><color rgb=""FFE2E8F0""/></left>
      <right style=""thin""><color rgb=""FFE2E8F0""/></right>
      <top style=""thin""><color rgb=""FFE2E8F0""/></top>
      <bottom style=""thin""><color rgb=""FFE2E8F0""/></bottom>
      <diagonal/>
    </border>
  </borders>
  <cellStyleXfs count=""1"">
    <xf numFmtId=""0"" fontId=""0"" fillId=""0"" borderId=""0""/>
  </cellStyleXfs>
  <cellXfs count=""6"">
    <xf numFmtId=""0"" fontId=""0"" fillId=""0"" borderId=""1"" xfId=""0"" applyBorder=""1"" applyAlignment=""1""><alignment vertical=""top"" wrapText=""1""/></xf>
    <xf numFmtId=""0"" fontId=""1"" fillId=""2"" borderId=""1"" xfId=""0"" applyFont=""1"" applyFill=""1"" applyBorder=""1"" applyAlignment=""1""><alignment horizontal=""center"" vertical=""center"" wrapText=""1""/></xf>
    <xf numFmtId=""0"" fontId=""2"" fillId=""3"" borderId=""1"" xfId=""0"" applyFont=""1"" applyFill=""1"" applyBorder=""1"" applyAlignment=""1""><alignment horizontal=""center"" vertical=""center""/></xf>
    <xf numFmtId=""0"" fontId=""3"" fillId=""4"" borderId=""1"" xfId=""0"" applyFont=""1"" applyFill=""1"" applyBorder=""1"" applyAlignment=""1""><alignment horizontal=""center"" vertical=""center""/></xf>
    <xf numFmtId=""0"" fontId=""4"" fillId=""5"" borderId=""1"" xfId=""0"" applyFont=""1"" applyFill=""1"" applyBorder=""1"" applyAlignment=""1""><alignment horizontal=""center"" vertical=""center""/></xf>
    <xf numFmtId=""0"" fontId=""5"" fillId=""6"" borderId=""1"" xfId=""0"" applyFont=""1"" applyFill=""1"" applyBorder=""1"" applyAlignment=""1""><alignment horizontal=""center"" vertical=""center""/></xf>
  </cellXfs>
  <cellStyles count=""1"">
    <cellStyle name=""Normal"" xfId=""0"" builtinId=""0""/>
  </cellStyles>
</styleSheet>";

            StringBuilder wbSb = new StringBuilder();
            wbSb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n");
            wbSb.Append("<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/relationships\">\n  <sheets>\n");
            for (int i = 0; i < sheets.Count; i++)
            {
                wbSb.Append("    <sheet name=\"").Append(SanitizeXmlText(sheets[i].SafeName)).Append("\" sheetId=\"")
                    .Append(i + 1).Append("\" r:id=\"rId").Append(i + 1).Append("\"/>\n");
            }
            wbSb.Append("  </sheets>\n</workbook>");

            StringBuilder wbRelsSb = new StringBuilder();
            wbRelsSb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n");
            wbRelsSb.Append("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">\n");
            for (int i = 0; i < sheets.Count; i++)
            {
                wbRelsSb.Append("  <Relationship Id=\"rId").Append(i + 1).Append("\" Type=\"http://schemas.openxmlformats.org/officeDocument/relationships/worksheet\" Target=\"worksheets/sheet")
                        .Append(i + 1).Append(".xml\"/>\n");
            }
            wbRelsSb.Append("  <Relationship Id=\"rId").Append(sheets.Count + 1).Append("\" Type=\"http://schemas.openxmlformats.org/officeDocument/relationships/styles\" Target=\"styles.xml\"/>\n");
            wbRelsSb.Append("  <Relationship Id=\"rId").Append(sheets.Count + 2).Append("\" Type=\"http://schemas.openxmlformats.org/officeDocument/relationships/sharedStrings\" Target=\"sharedStrings.xml\"/>\n");
            wbRelsSb.Append("</Relationships>");

            const string rootRelsXml = @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
  <Relationship Id=""rId1"" Type=""http://schemas.openxmlformats.org/officeDocument/relationships/officeDocument"" Target=""xl/workbook.xml""/>
</Relationships>";

            StringBuilder ctSb = new StringBuilder();
            ctSb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n");
            ctSb.Append("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">\n");
            ctSb.Append("  <Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>\n");
            ctSb.Append("  <Default Extension=\"xml\" ContentType=\"application/xml\"/>\n");
            ctSb.Append("  <Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>\n");
            ctSb.Append("  <Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>\n");
            ctSb.Append("  <Override PartName=\"/xl/sharedStrings.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml\"/>\n");
            for (int i = 0; i < sheets.Count; i++)
            {
                ctSb.Append("  <Override PartName=\"/xl/worksheets/sheet").Append(i + 1).Append(".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>\n");
            }
            ctSb.Append("</Types>");

            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (File.Exists(filePath)) File.Delete(filePath);

            Encoding utf8NoBom = new UTF8Encoding(false);
            using (FileStream fs = new FileStream(filePath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            using (ZipArchive zip = new ZipArchive(fs, ZipArchiveMode.Create, false, utf8NoBom))
            {
                void AddTextEntry(string entryName, string text)
                {
                    ZipArchiveEntry entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
                    using (Stream s = entry.Open())
                    using (StreamWriter sw = new StreamWriter(s, utf8NoBom))
                    {
                        sw.Write(text);
                    }
                }

                AddTextEntry("[Content_Types].xml", ctSb.ToString());
                AddTextEntry("_rels/.rels", rootRelsXml);
                AddTextEntry("xl/workbook.xml", wbSb.ToString());
                AddTextEntry("xl/_rels/workbook.xml.rels", wbRelsSb.ToString());
                AddTextEntry("xl/styles.xml", stylesXml);
                AddTextEntry("xl/sharedStrings.xml", sstSb.ToString());
                foreach (KeyValuePair<string, string> kv in sheetFiles)
                {
                    AddTextEntry(kv.Key, kv.Value);
                }
            }
        }
    }
}
