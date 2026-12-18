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

            // 1.5 Unit tests for SpatialMath (multi-zone grids, slanted grid, Z-to-level, room + door facing)
            var levels = new List<SpatialLevel>
            {
                new SpatialLevel { Name = "GL", ElevationMm = 0 },
                new SpatialLevel { Name = "1FL", ElevationMm = 500 },
                new SpatialLevel { Name = "2FL梁底", ElevationMm = 3600 },
                new SpatialLevel { Name = "2FL", ElevationMm = 4200 },
                new SpatialLevel { Name = "3FL", ElevationMm = 7900 }
            };
            AssertTrue(SpatialMath.ResolveLevelByZ(levels, 4300) == "2FL", "Z=4300 should resolve to 2FL");
            AssertTrue(SpatialMath.ResolveLevelByZ(levels, 400) == "1FL", "Z=400 within 300mm below 1FL should resolve to 1FL");

            var grids = new List<SpatialGrid>
            {
                new SpatialGrid { Name = "Xa3", Direction = "垂直", StartX = 15000, StartY = 0, EndX = 15000, EndY = 40000, Theta = SpatialGrid.ComputeTheta(15000, 0, 15000, 40000) },
                new SpatialGrid { Name = "Ya2", Direction = "水平", StartX = 0, StartY = 12000, EndX = 40000, EndY = 12000, Theta = SpatialGrid.ComputeTheta(0, 12000, 40000, 12000) },
                new SpatialGrid { Name = "Xb1", Direction = "垂直", StartX = 75000, StartY = 0, EndX = 75000, EndY = 40000, Theta = SpatialGrid.ComputeTheta(75000, 0, 75000, 40000) },
                new SpatialGrid { Name = "Yb2", Direction = "水平", StartX = 60000, StartY = 12000, EndX = 100000, EndY = 12000, Theta = SpatialGrid.ComputeTheta(60000, 12000, 100000, 12000) },
                new SpatialGrid { Name = "W1", Direction = "斜向", StartX = 10000, StartY = 15000, EndX = 20000, EndY = 20773, Theta = SpatialGrid.ComputeTheta(10000, 15000, 20000, 20773) }
            };
            AssertTrue(SpatialMath.ResolveNearestGrid(grids, 75100, 12100) == "軸網 Xb1-Yb2 交點", "Zone B point must resolve to Xb1-Yb2, not Ya2");
            string slantRes = SpatialMath.ResolveNearestGrid(grids, 15050, 17950);
            AssertTrue(slantRes.Contains("W1") && slantRes.Contains("Xa3") && slantRes.Contains("交點"), "Slanted wing grid must intersect Xa3: " + slantRes);

            var rooms = new List<SpatialRoom>
            {
                new SpatialRoom { Id = 10, LevelName = "1FL", Name = "客廳", Number = "", MinX = 0, MinY = 0, MaxX = 5000, MaxY = 5000, CenterX = 2500, CenterY = 2500, HasBbox = true, HasCenter = true },
                new SpatialRoom { Id = 11, LevelName = "1FL", Name = "廚房", Number = "102", MinX = 5000, MinY = 0, MaxX = 9000, MaxY = 5000, CenterX = 7000, CenterY = 2500, HasBbox = true, HasCenter = true }
            };
            AssertTrue(SpatialMath.ResolveRoomAtPoint(rooms, levels, 5000, 2500, 600, "1FL", 1.0, 0.0) == "客廳 ↔ 廚房 (102)", "Door facing resolution failed");
            AssertTrue(SpatialMath.ComposeLocation("1FL", "客廳", "軸網 Xb1-Yb2 交點") == "1FL｜客廳｜軸網 Xb1-Yb2 交點", "ComposeLocation format failed");
            Console.WriteLine("PASS_SPATIAL_MATH");

            // 2. Build synthetic AuditResult with tricky XML control chars, </script> payload, AND spatial metadata + internal IDs
            AuditResult res = new AuditResult();
            res.Meta.DocumentTitle = "TEST_PROJECT & <Demo>";
            res.Meta.ProfileName = "TW-AR-DD";
            res.Meta.GeneratedAt = "2026-12-18 15:30:00";
            res.Meta.ElapsedMs = 42;
            res.Meta.LinkedModelSummary = "STRUCT.rvt (已載入)";
            res.Meta.OccupancyProfile = "辦公・旅館 (G-2/B-4)";
            res.Meta.SpatialSummary = "樓層 5 / 空間 12 / 軸網 18";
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
                SheetName = "貳層樓梯詳圖",
                ViewName = "2FL 樓梯平面詳圖",
                Level = "2FL",
                RoomName = "室內安全梯",
                GridRef = "軸網 Xb1-Yb2 交點",
                Location = "2FL｜室內安全梯｜軸網 Xb1-Yb2 交點",
                ElementDesc = "樓梯詳圖視埠",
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
                SheetName = "樓梯剖面詳圖",
                ViewName = "A-A' 樓梯剖面圖",
                Location = "圖紙 AR5-02A 樓梯剖面詳圖",
                Summary = "視埠重疊測試",
                Detail = "重疊視埠：樓梯平面圖 與 樓梯剖面圖",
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
                Location = "1FL｜大廳入口｜軸網 Xa3-Ya2 交點",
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
                SampleElementIds = new List<long> { 3001, 3002 },
                SampleLocations = new List<string> { "2FL｜東北走廊｜軸網 Xb1-Yb2 附近 [牆 W-200]" }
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
                Detail = "主要樓梯 </script>",
                SampleElementIds = new List<long> { 7001 },
                SampleLocations = new List<string> { "2FL｜室內安全梯｜軸網 Xb1-Yb2 交點 [樓梯 ST-1]" }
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
                Detail = "已依 §42 扣除 75 cm 以下",
                SampleElementIds = new List<long> { 8001, 8002 },
                SampleLocations = new List<string> { "3FL｜會議室 (301)", "3FL｜辦公室 (302)" }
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
                // 3. Test Offline HTML Export (default showIds=false: zero raw ID leakage)
                string htmlPath = Path.Combine(tmpDir, "qa-report.html");
                OfflineHtmlExporter.Export(res, htmlPath);
                string html = File.ReadAllText(htmlPath, Encoding.UTF8);
                AssertTrue(!html.Contains("http://") && !html.Contains("https://"), "HTML must contain zero external URLs");
                AssertTrue(html.Contains("<\\/script>"), "HTML embedded JSON must escape </script>");
                AssertTrue(html.Contains("技術規則檢討") && html.Contains("建技規 §33"), "HTML missing Building Code review content");
                AssertTrue(html.Contains("2FL｜室內安全梯｜軸網 Xb1-Yb2 交點"), "HTML missing resolved spatial location");
                AssertTrue(html.Contains("3FL｜會議室 (301)"), "HTML missing BuildingCode sample location");
                AssertTrue(html.Contains("levelFilter"), "HTML missing levelFilter dropdown");
                foreach (string forbidden in new[] { "1001", "2001", "5001", "3001", "3002", "7001", "8001", "8002", "ViewId / ElementId", "範例 ElementId", "\"elementId\":", "\"viewId\":", "\"sampleElementIds\":" })
                {
                    AssertTrue(!html.Contains(forbidden), "HTML default output leaked raw ID or header: " + forbidden);
                }

                // Verify opt-in showIds=true includes raw IDs when requested
                string htmlWithIds = OfflineHtmlExporter.Render(res, showIds: true);
                AssertTrue(htmlWithIds.Contains("2001") && htmlWithIds.Contains("7001"), "HTML with showIds=true should include raw IDs");
                Console.WriteLine("PASS_OFFLINE_HTML: " + htmlPath);

                // 4. Test Native OOXML .xlsx Export + full ZIP/XML parse check + zero ID leakage
                string xlsxPath = Path.Combine(tmpDir, "qa-signoff.xlsx");
                NativeXlsxExporter.Export(res, xlsxPath);
                AssertTrue(File.Exists(xlsxPath), "xlsx file missing");

                int xmlEntries = 0;
                bool hasSheet5 = false;
                bool hasSheet6 = false;
                string sharedStringsXml = "";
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
                                if (entry.FullName == "xl/sharedStrings.xml")
                                {
                                    sharedStringsXml = xmlContent;
                                }
                                xmlEntries++;
                            }
                        }
                    }
                }
                AssertTrue(hasSheet5, "Missing xl/worksheets/sheet5.xml");
                AssertTrue(hasSheet6, "Missing xl/worksheets/sheet6.xml (05_技術規則檢討)");
                AssertTrue(xmlEntries >= 12, "Unexpectedly few XML entries: " + xmlEntries);
                AssertTrue(sharedStringsXml.Contains("2FL｜室內安全梯｜軸網 Xb1-Yb2 交點"), "XLSX sharedStrings missing resolved spatial location");
                AssertTrue(sharedStringsXml.Contains("1FL｜大廳入口｜軸網 Xa3-Ya2 交點"), "XLSX sharedStrings missing DoorWindow spatial location");
                foreach (string forbidden in new[] { "1001", "2001", "5001", "3001", "3002", "7001", "8001", "8002", "範例 ElementId", "範例元素 ID" })
                {
                    AssertTrue(!sharedStringsXml.Contains(forbidden), "XLSX default output leaked raw ID or header: " + forbidden);
                }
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
