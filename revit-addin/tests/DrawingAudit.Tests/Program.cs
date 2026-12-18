using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;
using DrawingAudit.Engine;
using DrawingAudit.Models;

namespace DrawingAudit.Tests
{
    internal static class Program
    {
        private static void AssertTrue(bool cond, string msg)
        {
            if (!cond) throw new Exception("ASSERTION FAILED: " + msg);
        }

        private static int Main(string[] args)
        {
            string testDir = AppContext.BaseDirectory;
            string kitRoot = Path.GetFullPath(Path.Combine(testDir, "..", "..", "..", "..", "..", ".."));
            string rulesDir = Path.Combine(kitRoot, "revit-addin", "dist", "rules");
            if (!Directory.Exists(rulesDir))
            {
                throw new DirectoryNotFoundException("Rules directory not found: " + rulesDir);
            }

            // 1. Deserialize all 3 preset JSON rule files and validate compiled regexes
            string[] ruleFiles = new[]
            {
                "tw-ar-dd.preset.json",
                "tw-permit-a.preset.json",
                "project-profile.template.json"
            };
            foreach (string rf in ruleFiles)
            {
                string full = Path.Combine(rulesDir, rf);
                AuditRules rules = AuditRules.LoadFromFile(full);
                AssertTrue(!string.IsNullOrWhiteSpace(rules.ProfileName), "ProfileName empty in " + rf);
                AssertTrue(AuditRules.ToRegex(rules.SheetPrefixPattern) != null, "SheetPrefixPattern regex invalid in " + rf);
                AssertTrue(rules.SeriesRules != null && rules.SeriesRules.Count > 0, "SeriesRules missing in " + rf);
                foreach (var kv in rules.SeriesRules)
                {
                    AssertTrue(AuditRules.ToRegex(kv.Value.SheetPattern) != null, "Invalid series regex " + kv.Key + " in " + rf);
                }
                AssertTrue(rules.BuildingCodeConfig != null && rules.BuildingCodeConfig.Enabled, "BuildingCodeConfig missing/disabled in " + rf);
                foreach (string occ in new[] { "residential", "office_commercial", "assembly_mall", "school", "hospital", "factory_warehouse" })
                {
                    BuildingCodeConfig eff = rules.BuildingCodeConfig.ResolveEffective(occ, rules.RegulatoryThresholds);
                    eff.GetArticle33Thresholds(out double w, out double r, out double t, out double rr);
                    AssertTrue(w >= 75.0 && r > 0 && t > 0 && rr >= 300.0, "Invalid Article33 thresholds for " + occ);
                }
                Console.WriteLine("PASS_RULE_LOAD: " + rf + " (" + rules.ProfileName + ")");
            }

            // 2. Build synthetic AuditResult with tricky XML control chars & </script> payload
            AuditResult res = new AuditResult();
            res.Meta.DocumentTitle = "TEST_PROJECT & <Demo>";
            res.Meta.ProfileName = "TW-AR-DD";
            res.Meta.GeneratedAt = "2026-12-18 15:30:00";
            res.Meta.ElapsedMs = 42;
            res.Meta.LinkedModelSummary = "STRUCT.rvt (已載入)";
            res.Meta.OccupancyProfile = "辦公・旅館 (G-2/B-4)";
            res.Meta.ModuleStatus.Add(new ModuleStatusRow { Module = "ProjectInfo", Status = "RAN", Note = "OK" });

            res.Summary.TotalSheetsInModel = 10;
            res.Summary.TargetSheetCount = 3;
            res.Summary.BlockerCount = 1;
            res.Summary.WarningCount = 1;
            res.Summary.InfoCount = 0;
            res.Summary.BuildingCodePassed = 1;
            res.Summary.BuildingCodeWarnings = 1;
            res.Summary.BuildingCodeBlockers = 1;
            res.Summary.BuildingCodeManual = 1;
            res.Summary.ReadinessScore = 76;

            res.LayerStats.Add(new LayerStatRow { Label = "L4_圖紙版面與索引", Blocker = 1, Warning = 1, Info = 0 });
            res.SeriesStats.Add(new SeriesStatRow { Label = "AR5", Blocker = 1, Warning = 0, Info = 0 });

            res.Issues.Add(new AuditIssue
            {
                Id = "QA-0001",
                Severity = "BLOCKER",
                Layer = "L4_圖紙版面與索引",
                RuleId = "L4-EMPTY-SHEET",
                Series = "AR5",
                SheetNumber = "AR5-01A",
                SheetId = 1001,
                ViewId = 2001,
                ElementIdText = "1001",
                PrimaryElementId = 1001,
                AllElementIds = new List<long> { 1001 },
                Summary = "空圖紙測試 </script><alert> & \x01\r\n",
                Detail = "包含特殊字元 \x07 與引號 \"test\" 'single'",
                RecommendedAction = "補上視埠"
            });
            res.Issues.Add(new AuditIssue
            {
                Id = "QA-0002",
                Severity = "WARNING",
                Layer = "L4_圖紙版面與索引",
                RuleId = "L4-VIEWPORT-OVERLAP",
                Series = "AR5",
                SheetNumber = "AR5-02A",
                Summary = "視埠重疊測試",
                Detail = "First=1, Second=2",
                RecommendedAction = "調整位置"
            });

            res.SheetMatrix.Add(new SheetMatrixRow
            {
                SheetId = 1001,
                SheetNumber = "AR5-01A",
                SheetName = "樓梯平面",
                Indexed = true,
                ViewportCount = 0,
                IsEmpty = true,
                OverlapCount = 0,
                TitleblockStatus = "OK",
                IssueCount = 1,
                Status = "BLOCKER"
            });

            res.DoorWindowRows.Add(new DoorWindowAuditRow
            {
                Severity = "BLOCKER",
                Category = "門",
                Check = "指定圖例範圍缺格",
                Mark = "SD1",
                SheetNumber = "AR6-01",
                LegendViewName = "門表",
                ElementId = "5001",
                Detail = "490 x 220cm\r\x01</script>"
            });

            res.Regulatory.Add(new RegulatoryRow
            {
                Title = "樓梯級高級深與淨高預檢",
                Status = "PASS",
                Summary = "全數合格",
                Detail = "門檻 >= 190cm"
            });

            res.ModelWarnings.Add(new ModelWarningRow
            {
                Severity = "WARNING",
                Count = 2,
                Message = "亮顯的牆重疊",
                SampleElementIds = new List<long> { 3001, 3002 }
            });

            res.BuildingCodeChecks.Add(new BuildingCodeCheckRow
            {
                Article = "建技規 §33·§34",
                Category = "垂直交通",
                Title = "樓梯寬度、級高級深與平台",
                Status = "PASS",
                CheckedCount = 4,
                FailCount = 0,
                Threshold = "第3類 寬≥120／R≤18／T≥26 cm",
                Summary = "查核 4 座樓梯，全數合格",
                Detail = "含 ActualRunWidth 驗證"
            });
            res.BuildingCodeChecks.Add(new BuildingCodeCheckRow
            {
                Article = "建技規 §35",
                Category = "垂直交通",
                Title = "樓梯垂直淨高 (3D 射線)",
                Status = "BLOCKER",
                CheckedCount = 4,
                FailCount = 1,
                Threshold = "≥ 190 cm",
                Summary = "1 座樓梯淨高不足 190 cm",
                Detail = "Stair 7001 </script>",
                SampleElementIds = new List<long> { 7001 }
            });
            res.BuildingCodeChecks.Add(new BuildingCodeCheckRow
            {
                Article = "建技規 §40~§42",
                Category = "採光與通風",
                Title = "居室自然採光有效面積",
                Status = "WARNING",
                CheckedCount = 12,
                FailCount = 2,
                Threshold = "一般 ≥ 12.5%",
                Summary = "2 間居室有效採光不足",
                Detail = "Room 8001, 8002",
                SampleElementIds = new List<long> { 8001, 8002 }
            });
            res.BuildingCodeChecks.Add(new BuildingCodeCheckRow
            {
                Article = "建技規 §37",
                Category = "衛生設備",
                Title = "衛生設備基本配置數量",
                Status = "MANUAL",
                CheckedCount = 0,
                FailCount = 0,
                Threshold = "10 m²/人",
                Summary = "模型未放置衛浴設備，待水電確認",
                Detail = ""
            });

            string tmpDir = Path.Combine(Path.GetTempPath(), "drawing-audit-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                // 3. Test Offline HTML Export
                string htmlPath = Path.Combine(tmpDir, "qa-report.html");
                OfflineHtmlExporter.Export(res, htmlPath);
                string html = File.ReadAllText(htmlPath, Encoding.UTF8);
                AssertTrue(!html.Contains("http://") && !html.Contains("https://"), "HTML must contain zero external URLs");
                AssertTrue(html.Contains("<\\/script>"), "HTML embedded JSON must escape </script>");
                AssertTrue(html.Contains("技術規則檢討") && html.Contains("建技規 §33"), "HTML missing Building Code review content");
                Console.WriteLine("PASS_OFFLINE_HTML: " + htmlPath);

                // 4. Test Native OOXML .xlsx Export + full ZIP/XML parse check
                string xlsxPath = Path.Combine(tmpDir, "qa-signoff.xlsx");
                NativeXlsxExporter.Export(res, xlsxPath);
                AssertTrue(File.Exists(xlsxPath), "xlsx file missing");

                int xmlEntries = 0;
                bool hasSheet5 = false;
                bool hasSheet6 = false;
                using (ZipArchive zip = ZipFile.OpenRead(xlsxPath))
                {
                    foreach (ZipArchiveEntry entry in zip.Entries)
                    {
                        if (entry.FullName == "xl/worksheets/sheet5.xml") hasSheet5 = true;
                        if (entry.FullName == "xl/worksheets/sheet6.xml") hasSheet6 = true;
                        if (entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                            entry.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
                        {
                            using (Stream s = entry.Open())
                            using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
                            {
                                string xmlContent = sr.ReadToEnd();
                                XmlDocument doc = new XmlDocument();
                                doc.LoadXml(xmlContent);
                                xmlEntries++;
                            }
                        }
                    }
                }
                AssertTrue(hasSheet5, "Missing xl/worksheets/sheet5.xml");
                AssertTrue(hasSheet6, "Missing xl/worksheets/sheet6.xml (05_技術規則檢討)");
                AssertTrue(xmlEntries >= 12, "Unexpectedly few XML entries: " + xmlEntries);
                Console.WriteLine("PASS_NATIVE_XLSX: xmlEntries=" + xmlEntries);
            }
            finally
            {
                Directory.Delete(tmpDir, true);
            }

            Console.WriteLine("ALL_DRAWING_AUDIT_TESTS_PASSED");
            return 0;
        }
    }
}
