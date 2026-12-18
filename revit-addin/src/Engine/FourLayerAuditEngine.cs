using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using DrawingAudit.Models;

namespace DrawingAudit.Engine
{
    public static class FourLayerAuditEngine
    {
        private static bool ContainsIgnoreCase(string source, string value)
        {
            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(value)) return false;
            return source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string ExtractSeries(string sheetNumber)
        {
            if (string.IsNullOrWhiteSpace(sheetNumber)) return "OTHER";
            Match m = Regex.Match(sheetNumber.Trim(), @"^([A-Za-z]+\d*)");
            return m.Success ? m.Groups[1].Value : "OTHER";
        }

        private static int CompareNatural(string a, string b)
        {
            string[] pa = Regex.Split(a ?? "", @"(\d+)");
            string[] pb = Regex.Split(b ?? "", @"(\d+)");
            int len = Math.Min(pa.Length, pb.Length);
            for (int i = 0; i < len; i++)
            {
                if (int.TryParse(pa[i], out int na) && int.TryParse(pb[i], out int nb))
                {
                    int cmp = na.CompareTo(nb);
                    if (cmp != 0) return cmp;
                }
                else
                {
                    int cmp = string.Compare(pa[i], pb[i], StringComparison.OrdinalIgnoreCase);
                    if (cmp != 0) return cmp;
                }
            }
            return pa.Length.CompareTo(pb.Length);
        }

        private static string GetProjectInfoFieldLabel(string field)
        {
            switch ((field ?? "").Trim())
            {
                case "ProjectName": return "專案名稱";
                case "ClientName": return "業主名稱";
                case "ProjectNumber": return "專案編號";
                case "Address": return "專案地址";
                case "ProjectStatus": return "專案狀態";
                case "BuildingName": return "建築物名稱";
                case "Author": return "作者";
                default: return field ?? "";
            }
        }

        internal sealed class IssueSink
        {
            private readonly List<AuditIssue> _issues;
            private readonly SpatialLocationResolver _spatial;
            private int _seq = 1;

            public IssueSink(List<AuditIssue> issues, SpatialLocationResolver spatial = null)
            {
                _issues = issues;
                _spatial = spatial;
            }

            public void Add(
                string severity,
                string layer,
                string ruleId,
                string series,
                string summary,
                string detail = "",
                string recommendedAction = "",
                string sheetNumber = "",
                long sheetId = 0,
                long viewId = 0,
                IEnumerable<long> elementIds = null,
                string location = "",
                string level = "",
                string roomName = "",
                string gridRef = "",
                string viewName = "",
                string sheetName = "",
                string elementDesc = "",
                XYZ worldPoint = null)
            {
                List<long> idList = elementIds != null
                    ? elementIds.Where(x => x > 0).Distinct().ToList()
                    : new List<long>();
                long primaryId = idList.Count > 0 ? idList[0] : (sheetId > 0 ? sheetId : (viewId > 0 ? viewId : 0));
                string idText = idList.Count > 0
                    ? string.Join(", ", idList.Take(8)) + (idList.Count > 8 ? " ..." : "")
                    : "";

                string finalSheetNumber = sheetNumber ?? "";
                string finalSheetName = sheetName ?? "";
                string finalViewName = viewName ?? "";
                string finalLevel = level ?? "";
                string finalRoom = roomName ?? "";
                string finalGrid = gridRef ?? "";
                string finalLoc = (location ?? "").Trim();
                string finalDesc = elementDesc ?? "";

                if (_spatial != null)
                {
                    if (string.IsNullOrEmpty(finalSheetNumber) && sheetId > 0)
                        finalSheetNumber = _spatial.GetSheetNumberById(sheetId);
                    if (string.IsNullOrEmpty(finalSheetNumber) && viewId > 0)
                        finalSheetNumber = _spatial.GetSheetNumberForView(viewId);
                    if (string.IsNullOrEmpty(finalSheetName) && !string.IsNullOrEmpty(finalSheetNumber))
                        finalSheetName = _spatial.GetSheetName(finalSheetNumber);
                    if (string.IsNullOrEmpty(finalViewName) && viewId > 0)
                        finalViewName = _spatial.GetViewDisplayName(viewId);

                    if (worldPoint != null && (string.IsNullOrEmpty(finalLoc) || string.IsNullOrEmpty(finalLevel)))
                    {
                        SpatialResolution ptRes = _spatial.ResolvePoint(worldPoint, finalLevel, finalRoom);
                        if (string.IsNullOrEmpty(finalLevel)) finalLevel = ptRes.Level;
                        if (string.IsNullOrEmpty(finalRoom)) finalRoom = ptRes.RoomName;
                        if (string.IsNullOrEmpty(finalGrid)) finalGrid = ptRes.GridRef;
                        if (string.IsNullOrEmpty(finalLoc)) finalLoc = ptRes.Location;
                    }
                    else if (idList.Count > 0 && (string.IsNullOrEmpty(finalLoc) || string.IsNullOrEmpty(finalLevel)))
                    {
                        long probeId = idList[0];
                        if (probeId != sheetId && (probeId != viewId || string.IsNullOrEmpty(finalSheetNumber)))
                        {
                            SpatialResolution elRes = _spatial.ResolveElementId(probeId);
                            if (elRes.Resolved)
                            {
                                if (string.IsNullOrEmpty(finalLevel)) finalLevel = elRes.Level;
                                if (string.IsNullOrEmpty(finalRoom)) finalRoom = elRes.RoomName;
                                if (string.IsNullOrEmpty(finalGrid)) finalGrid = elRes.GridRef;
                                if (string.IsNullOrEmpty(finalDesc)) finalDesc = elRes.ElementDesc;
                                if (string.IsNullOrEmpty(finalLoc)) finalLoc = elRes.Location;
                            }
                        }
                    }
                }

                if (string.IsNullOrEmpty(finalLoc))
                {
                    string spatialLoc = SpatialMath.ComposeLocation(finalLevel, finalRoom, finalGrid);
                    if (!string.IsNullOrEmpty(spatialLoc))
                    {
                        finalLoc = spatialLoc;
                    }
                    else if (!string.IsNullOrEmpty(finalSheetNumber))
                    {
                        finalLoc = "圖紙 " + finalSheetNumber
                            + (string.IsNullOrEmpty(finalSheetName) ? "" : " " + finalSheetName)
                            + (string.IsNullOrEmpty(finalViewName) ? "" : "｜視圖「" + finalViewName + "」");
                    }
                    else if (!string.IsNullOrEmpty(finalViewName))
                    {
                        finalLoc = "視圖「" + finalViewName + "」";
                    }
                    else
                    {
                        finalLoc = "全案模型";
                    }
                }

                _issues.Add(new AuditIssue
                {
                    Id = "QA-" + (_seq++).ToString("D4", CultureInfo.InvariantCulture),
                    Severity = (severity ?? "INFO").ToUpperInvariant(),
                    Layer = layer ?? "",
                    RuleId = ruleId ?? "",
                    Series = !string.IsNullOrEmpty(series) ? series : (!string.IsNullOrEmpty(finalSheetNumber) ? ExtractSeries(finalSheetNumber) : "MODEL"),
                    SheetNumber = finalSheetNumber,
                    SheetName = finalSheetName,
                    ViewName = finalViewName,
                    Level = finalLevel,
                    RoomName = finalRoom,
                    GridRef = finalGrid,
                    Location = finalLoc,
                    ElementDesc = finalDesc,
                    SheetId = sheetId,
                    ViewId = viewId,
                    ElementIdText = idText,
                    PrimaryElementId = primaryId,
                    AllElementIds = idList,
                    Summary = summary ?? "",
                    Detail = detail ?? "",
                    RecommendedAction = recommendedAction ?? ""
                });
            }
        }

        public static AuditResult Run(Document doc, AuditRules rules, AuditRunOptions opts)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));
            if (rules == null) throw new ArgumentNullException(nameof(rules));
            if (opts == null) opts = new AuditRunOptions();

            Stopwatch sw = Stopwatch.StartNew();
            AuditResult result = new AuditResult();
            List<AuditIssue> issues = result.Issues;
            List<ModuleStatusRow> moduleStatus = result.Meta.ModuleStatus;
            SpatialLocationResolver spatial = new SpatialLocationResolver(doc);
            result.Meta.SpatialSummary = spatial.GetSpatialStatsSummary();
            IssueSink sink = new IssueSink(issues, spatial);

            string effectivePrefix = !string.IsNullOrWhiteSpace(opts.PrefixOverride)
                ? opts.PrefixOverride.Trim()
                : (string.IsNullOrWhiteSpace(rules.SheetPrefixPattern) ? "^AR\\d+" : rules.SheetPrefixPattern);

            Regex sheetPattern = AuditRules.ToRegex(effectivePrefix) ?? new Regex(@"^AR\d+");
            Regex deprecatedPattern = AuditRules.ToRegex(rules.DeprecatedSheetPattern);
            string defaultPlanSeries = string.IsNullOrWhiteSpace(rules.DefaultPlanSeries) ? "PLAN" : rules.DefaultPlanSeries;
            string stairSeries = string.IsNullOrWhiteSpace(rules.StairSeries) ? "STAIR" : rules.StairSeries;
            string columnLayoutSeries = string.IsNullOrWhiteSpace(rules.ColumnLayoutSeries) ? "COL" : rules.ColumnLayoutSeries;
            string primaryIndexName = (rules.IndexScheduleNames != null && rules.IndexScheduleNames.Count > 0)
                ? rules.IndexScheduleNames[0]
                : "圖說索引表";

            void AddIssue(
                string severity,
                string layer,
                string ruleId,
                string series,
                string summary,
                string detail = "",
                string recommendedAction = "",
                string sheetNumber = "",
                long sheetId = 0,
                long viewId = 0,
                IEnumerable<long> elementIds = null,
                string location = "",
                string viewName = "")
            {
                sink.Add(severity, layer, ruleId, series, summary, detail, recommendedAction, sheetNumber, sheetId, viewId, elementIds, location: location, viewName: viewName);
            }

            // Collect sheets once (needed by multiple layers & summary)
            List<ViewSheet> allSheets = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewSheet))
                .Cast<ViewSheet>()
                .Where(s => s != null && !s.IsPlaceholder)
                .ToList();

            List<ViewSheet> targetSheets = allSheets
                .Where(s => sheetPattern.IsMatch(s.SheetNumber ?? ""))
                .OrderBy(s => s.SheetNumber ?? "", Comparer<string>.Create(CompareNatural))
                .ToList();

            Dictionary<string, ViewSheet> targetSheetByNum = new Dictionary<string, ViewSheet>(StringComparer.Ordinal);
            Dictionary<long, ViewSheet> targetSheetById = new Dictionary<long, ViewSheet>();
            foreach (ViewSheet sh in targetSheets)
            {
                string snum = (sh.SheetNumber ?? "").Trim();
                long sid = sh.Id.GetIdVal();
                if (!targetSheetByNum.ContainsKey(snum)) targetSheetByNum[snum] = sh;
                targetSheetById[sid] = sh;
            }

            // Pre-build ViewId -> Sheet lookup across target sheets
            Dictionary<long, ViewSheet> viewIdToTargetSheet = new Dictionary<long, ViewSheet>();
            Dictionary<long, List<Viewport>> viewportsBySheetId = new Dictionary<long, List<Viewport>>();
            foreach (ViewSheet sh in targetSheets)
            {
                long sid = sh.Id.GetIdVal();
                List<Viewport> vps = new List<Viewport>();
                foreach (ElementId vpId in sh.GetAllViewports())
                {
                    Viewport vp = doc.GetElement(vpId) as Viewport;
                    if (vp == null) continue;
                    vps.Add(vp);
                    long vid = vp.ViewId.GetIdVal();
                    if (vid > 0 && !viewIdToTargetSheet.ContainsKey(vid))
                    {
                        viewIdToTargetSheet[vid] = sh;
                    }
                }
                viewportsBySheetId[sid] = vps;
            }

            // Linked models summary
            List<RevitLinkInstance> linkInstances = new FilteredElementCollector(doc)
                .OfClass(typeof(RevitLinkInstance))
                .Cast<RevitLinkInstance>()
                .ToList();
            List<string> linkDesc = new List<string>();
            foreach (RevitLinkInstance lnk in linkInstances)
            {
                RevitLinkType lType = doc.GetElement(lnk.GetTypeId()) as RevitLinkType;
                bool isLoaded = lType != null && lType.GetLinkedFileStatus() == LinkedFileStatus.Loaded;
                string lName = lType != null ? lType.Name : lnk.Name;
                linkDesc.Add(lName + " (" + (isLoaded ? "已載入" : "未載入") + ")");
            }
            result.Meta.LinkedModelSummary = linkDesc.Count > 0 ? string.Join("、", linkDesc) : "無連結模型";

            // =====================================================================
            // LAYER 1: Model Health, ProjectInfo, Links, Warnings & Stair Code Checks
            // =====================================================================
            int regFailures = 0;
            if (opts.RunLayer1)
            {
                // L1.1 ProjectInfo
                moduleStatus.Add(new ModuleStatusRow { Module = "ProjectInfo", Status = "RAN", Note = "專案資訊必填與佔位字檢查" });
                ProjectInfo pi = doc.ProjectInformation;
                HashSet<string> placeholders = new HashSet<string>(
                    (rules.ProjectInfoPlaceholders ?? new List<string>()).Select(x => (x ?? "").Trim()),
                    StringComparer.OrdinalIgnoreCase);

                if (pi != null && rules.RequiredProjectInfoFields != null)
                {
                    foreach (string field in rules.RequiredProjectInfoFields)
                    {
                        string val = ReadProjectInfoField(pi, field);
                        if (string.IsNullOrWhiteSpace(val) || placeholders.Contains(val.Trim()))
                        {
                            string fieldLabel = GetProjectInfoFieldLabel(field);
                            AddIssue(
                                "BLOCKER",
                                "L1_模型健康與法規",
                                "L1-PROJ-INFO",
                                "MODEL",
                                "專案資訊欄位「" + fieldLabel + "」為空白或預設佔位文字",
                                "目前值為「" + (string.IsNullOrWhiteSpace(val) ? "(空白)" : val) + "」，將導致所有圖框表頭印出錯誤資訊。",
                                "於 Revit「管理 > 專案資訊」補齊正式專案資訊。",
                                elementIds: new[] { pi.Id.GetIdVal() },
                                location: "全案專案資訊（所有圖紙圖框）");
                        }
                    }
                }

                // L1.2 Linked Models
                moduleStatus.Add(new ModuleStatusRow { Module = "LinkedModels", Status = "RAN", Note = "連結模型載入狀態與原點檢查" });
                foreach (RevitLinkInstance lnk in linkInstances)
                {
                    long lid = lnk.Id.GetIdVal();
                    RevitLinkType lType = doc.GetElement(lnk.GetTypeId()) as RevitLinkType;
                    string lName = lType != null ? lType.Name : lnk.Name;
                    bool isLoaded = lType != null && lType.GetLinkedFileStatus() == LinkedFileStatus.Loaded;
                    if (!isLoaded)
                    {
                        AddIssue(
                            "BLOCKER",
                            "L1_模型健康與法規",
                            "L1-LINK-UNLOADED",
                            "MODEL",
                            "連結模型未載入：" + lName,
                            "目前連結狀態：" + (lType != null ? lType.GetLinkedFileStatus().ToString() : "未知"),
                            "於「管理連結」重新載入連結模型後再出圖。",
                            elementIds: new[] { lid });
                    }
                    Transform tr = lnk.GetTotalTransform();
                    if (tr != null && !tr.IsIdentity)
                    {
                        AddIssue(
                            "WARNING",
                            "L1_模型健康與法規",
                            "L1-LINK-ORIGIN",
                            "MODEL",
                            "連結模型座標原點非零移位：" + lName,
                            string.Format(CultureInfo.InvariantCulture, "Origin=({0:F1}, {1:F1}, {2:F1}) mm",
                                RevitCompat.FeetToMm(tr.Origin.X),
                                RevitCompat.FeetToMm(tr.Origin.Y),
                                RevitCompat.FeetToMm(tr.Origin.Z)),
                            "確認結構/MEP 連結模型對位是否符合原點或共用座標規範。",
                            elementIds: new[] { lid });
                    }
                }

                // L1.3 Model Warnings
                moduleStatus.Add(new ModuleStatusRow { Module = "ModelWarnings", Status = "RAN", Note = "原生 Revit 警告群組分級" });
                IList<FailureMessage> rawWarnings = doc.GetWarnings();
                result.Summary.TotalModelWarnings = rawWarnings.Count;
                var groupedWarnings = rawWarnings
                    .GroupBy(w => w.GetDescriptionText() ?? "(未知警告)")
                    .Select(g => new
                    {
                        Message = g.Key,
                        Count = g.Count(),
                        Samples = g.SelectMany(x => x.GetFailingElements())
                                   .Select(id => id.GetIdVal())
                                   .Where(v => v > 0)
                                   .Distinct()
                                   .Take(10)
                                   .ToList()
                    })
                    .OrderByDescending(g => g.Count)
                    .ToList();

                result.Summary.ModelWarningGroups = groupedWarnings.Count;
                WarningSeverityRules sevRules = rules.WarningSeverityRules ?? new WarningSeverityRules();

                foreach (var g in groupedWarnings)
                {
                    string sev = "INFO";
                    if (sevRules.Blocker != null && sevRules.Blocker.Any(kw => ContainsIgnoreCase(g.Message, kw)))
                        sev = "BLOCKER";
                    else if (sevRules.Warning != null && sevRules.Warning.Any(kw => ContainsIgnoreCase(g.Message, kw)))
                        sev = "WARNING";

                    List<string> sampleLocs = spatial.DescribeSampleElements(g.Samples, 6);
                    result.ModelWarnings.Add(new ModelWarningRow
                    {
                        Severity = sev,
                        Count = g.Count,
                        Message = g.Message,
                        SampleElementIds = g.Samples,
                        SampleLocations = sampleLocs
                    });

                    if (sev == "BLOCKER" || sev == "WARNING")
                    {
                        string shortMsg = g.Message.Length > 60 ? g.Message.Substring(0, 60) + "..." : g.Message;
                        string primaryLoc = sampleLocs.Count > 0
                            ? (sampleLocs[0] + (g.Count > 1 ? "（等共 " + g.Count + " 處）" : ""))
                            : ("全案模型（共 " + g.Count + " 處）");
                        string warnDetail = sampleLocs.Count > 0
                            ? (g.Message + "。代表位置：" + string.Join("；", sampleLocs.Take(5)))
                            : g.Message;
                        AddIssue(
                            sev,
                            "L1_模型健康與法規",
                            "L1-REVIT-WARN",
                            "MODEL",
                            "Revit 模型警告 (" + g.Count + " 處)：" + shortMsg,
                            warnDetail,
                            "雙擊此列定位範例元素，清理重疊、未封閉或重複標記問題。",
                            elementIds: g.Samples,
                            location: primaryLoc);
                    }
                }

                // L1.4 Stairs & Building Code checks are evaluated in Layer 5 (L5_建築技術規則檢討)
            }
            else
            {
                moduleStatus.Add(new ModuleStatusRow { Module = "Layer1_ModelHealth", Status = "SKIPPED", Note = "使用者取消勾選 Layer 1" });
            }

            // =====================================================================
            // LAYER 2: Door/Window Tags, TypeMark/Legend Audit & Room Enclosure
            // =====================================================================
            if (opts.RunLayer2)
            {
                EvaluateLayer2(doc, rules, defaultPlanSeries, result, moduleStatus, sink, spatial);
            }
            else
            {
                moduleStatus.Add(new ModuleStatusRow { Module = "Layer2_SchedulesAndTags", Status = "SKIPPED", Note = "使用者取消勾選 Layer 2" });
            }

            // =====================================================================
            // LAYER 3: Dirty View Templates & Series Template/Scale/Viewport/Tag=0
            // =====================================================================
            List<KeyValuePair<string, SeriesRuleConfig>> seriesRuleList = (rules.SeriesRules ?? new Dictionary<string, SeriesRuleConfig>())
                .Select(kv => new KeyValuePair<string, SeriesRuleConfig>(kv.Key, kv.Value))
                .ToList();
            Dictionary<string, Regex> seriesRegexMap = new Dictionary<string, Regex>();
            foreach (var sr in seriesRuleList)
            {
                seriesRegexMap[sr.Key] = AuditRules.ToRegex(sr.Value.SheetPattern);
            }

            if (opts.RunLayer3)
            {
                moduleStatus.Add(new ModuleStatusRow { Module = "ViewTemplates", Status = "RAN", Note = "視圖樣板雜質與標準合規檢查" });
                List<View> templates = new FilteredElementCollector(doc)
                    .OfClass(typeof(View))
                    .Cast<View>()
                    .Where(v => v != null && v.IsTemplate)
                    .ToList();

                List<Regex> dirtyPatterns = (rules.DirtyViewTemplatePatterns ?? new List<string>())
                    .Select(AuditRules.ToRegex)
                    .Where(r => r != null)
                    .ToList();

                List<View> dirtyFound = templates
                    .Where(vt => dirtyPatterns.Any(p => p.IsMatch(vt.Name ?? "")))
                    .ToList();

                if (dirtyFound.Count > 0)
                {
                    AddIssue(
                        "INFO",
                        "L3_視圖與樣板標準",
                        "L3-DIRTY-VT",
                        "MODEL",
                        "專案存在 " + dirtyFound.Count + " 個疑似測試／錯字視圖樣板",
                        "疑似測試樣板：" + string.Join("、", dirtyFound.Take(12).Select(x => x.Name)),
                        "確認未誤套用於正式出圖視圖，並於模型清理期整併移除。",
                        elementIds: dirtyFound.Select(x => x.Id.GetIdVal()),
                        location: "專案視圖樣板管理");
                }
            }
            else
            {
                moduleStatus.Add(new ModuleStatusRow { Module = "Layer3_ViewStandards", Status = "SKIPPED", Note = "使用者取消勾選 Layer 3" });
            }

            // =====================================================================
            // LAYER 4: Sheet Index, Empty Sheets, Overlaps, Titleblocks, Naming + L3 Per-Sheet
            // =====================================================================
            Dictionary<string, string> indexMap = new Dictionary<string, string>(StringComparer.Ordinal);
            bool hasIndexSchedule = false;

            if (opts.RunLayer4)
            {
                hasIndexSchedule = TryLoadIndexSchedule(doc, rules, sheetPattern, indexMap, out string matchedIndexName);
                if (hasIndexSchedule)
                {
                    moduleStatus.Add(new ModuleStatusRow { Module = "SheetIndexReconciliation", Status = "RAN", Note = "對帳明細表：" + matchedIndexName });

                    foreach (var kv in targetSheetByNum)
                    {
                        string num = kv.Key;
                        ViewSheet sh = kv.Value;
                        long sid = sh.Id.GetIdVal();
                        string sName = (sh.Name ?? "").Trim();

                        if (!indexMap.ContainsKey(num))
                        {
                            bool isDep = deprecatedPattern != null && deprecatedPattern.IsMatch(num);
                            AddIssue(
                                isDep ? "WARNING" : "BLOCKER",
                                "L4_圖紙版面與索引",
                                isDep ? "L4-DEPRECATED-SHEET" : "L4-INDEX-MISSING-SHEET",
                                ExtractSeries(num),
                                isDep ? ("模型殘留疑似廢棄／備用圖紙：" + num + " " + sName) : ("圖紙未納入「" + matchedIndexName + "」：" + num + " " + sName),
                                isDep ? "圖號符合廢棄模式 (-x*)，出圖前應確認是否刪除或取消列印。" : "模型存在此圖紙，但索引表未列出，出圖目錄將漏列。",
                                "確認該圖紙是否為正式出圖張數，並勾選「顯示於圖紙清單」或移除廢棄圖紙。",
                                sheetNumber: num,
                                sheetId: sid,
                                elementIds: new[] { sid });
                        }
                        else if (!string.IsNullOrEmpty(indexMap[num]) && !string.IsNullOrEmpty(sName) && indexMap[num] != sName)
                        {
                            AddIssue(
                                "WARNING",
                                "L4_圖紙版面與索引",
                                "L4-INDEX-NAME-DIFF",
                                ExtractSeries(num),
                                "索引表圖名與圖紙不一致：" + num,
                                "索引表=\"" + indexMap[num] + "\" vs 圖紙=\"" + sName + "\"",
                                "重新同步圖紙名稱。",
                                sheetNumber: num,
                                sheetId: sid,
                                elementIds: new[] { sid });
                        }
                    }

                    foreach (var kv in indexMap)
                    {
                        if (!targetSheetByNum.ContainsKey(kv.Key))
                        {
                            AddIssue(
                                "BLOCKER",
                                "L4_圖紙版面與索引",
                                "L4-INDEX-GHOST",
                                ExtractSeries(kv.Key),
                                "索引表列有但模型無此圖紙：" + kv.Key + " " + kv.Value,
                                "可能是預留空號或已被刪除之圖紙。",
                                "於圖紙清單補建圖紙或從索引表移除。",
                                sheetNumber: kv.Key);
                        }
                    }
                }
                else
                {
                    moduleStatus.Add(new ModuleStatusRow { Module = "SheetIndexReconciliation", Status = "RAN", Note = "未尋獲具名索引表，改檢核 SHEET_SCHEDULED" });
                    foreach (ViewSheet sh in targetSheets)
                    {
                        Parameter p = sh.get_Parameter(BuiltInParameter.SHEET_SCHEDULED);
                        if (p != null && p.AsInteger() == 0)
                        {
                            string num = (sh.SheetNumber ?? "").Trim();
                            string sName = (sh.Name ?? "").Trim();
                            long sid = sh.Id.GetIdVal();
                            bool isDep = deprecatedPattern != null && deprecatedPattern.IsMatch(num);
                            AddIssue(
                                isDep ? "WARNING" : "BLOCKER",
                                "L4_圖紙版面與索引",
                                isDep ? "L4-DEPRECATED-SHEET" : "L4-INDEX-MISSING-SHEET",
                                ExtractSeries(num),
                                isDep ? ("模型殘留疑似廢棄／備用圖紙：" + num + " " + sName) : ("圖紙未勾選「顯示於圖紙清單」：" + num + " " + sName),
                                "未找到具名「" + primaryIndexName + "」，依 SHEET_SCHEDULED 參數判定為未入冊圖紙。",
                                "確認是否納入正式圖紙清單。",
                                sheetNumber: num,
                                sheetId: sid,
                                elementIds: new[] { sid });
                        }
                    }
                }
            }
            else
            {
                moduleStatus.Add(new ModuleStatusRow { Module = "Layer4_SheetsAndLayout", Status = "SKIPPED", Note = "使用者取消勾選 Layer 4" });
            }

            // Reference titleblock top-left point for alignment check
            bool hasRefTitleblock = false;
            double refTbXmm = 0, refTbYmm = 0;
            List<string> expectedTitleblocks = rules.ExpectedTitleblockNames ?? new List<string>();
            Regex punctRe = AuditRules.ToRegex(rules.NamingRules?.PunctuationSpacePattern);
            Regex dblSpaceRe = AuditRules.ToRegex(rules.NamingRules?.DoubleSpacePattern);
            double overlapTolFt = UnitUtils.ConvertToInternalUnits(2.0, UnitTypeId.Millimeters);

            if (opts.RunLayer4 || opts.RunLayer3)
            {
                if (opts.RunLayer4)
                {
                    moduleStatus.Add(new ModuleStatusRow { Module = "ViewportOverlapAndTitleblock", Status = "RAN", Note = "空圖紙、視埠重疊、圖框型式與對位" });
                }

                foreach (ViewSheet sh in targetSheets)
                {
                    long sid = sh.Id.GetIdVal();
                    string snum = (sh.SheetNumber ?? "").Trim();
                    string sname = (sh.Name ?? "").Trim();

                    List<Viewport> vps = viewportsBySheetId.TryGetValue(sid, out List<Viewport> listVps) ? listVps : new List<Viewport>();
                    List<View> placedViews = new List<View>();
                    foreach (Viewport vp in vps)
                    {
                        View pv = doc.GetElement(vp.ViewId) as View;
                        if (pv != null) placedViews.Add(pv);
                    }

                    List<ScheduleSheetInstance> schedulesOnSheet = new FilteredElementCollector(doc, sh.Id)
                        .OfClass(typeof(ScheduleSheetInstance))
                        .Cast<ScheduleSheetInstance>()
                        .Where(ssi => ssi != null && !ssi.IsTitleblockRevisionSchedule)
                        .ToList();

                    bool isEmpty = (vps.Count + schedulesOnSheet.Count) == 0;
                    int overlapCount = 0;
                    string tbStatus = "未檢";

                    if (opts.RunLayer4)
                    {
                        if (isEmpty)
                        {
                            AddIssue(
                                "BLOCKER",
                                "L4_圖紙版面與索引",
                                "L4-EMPTY-SHEET",
                                ExtractSeries(snum),
                                "空圖紙（無任何視埠或明細表）：" + snum + " " + sname,
                                "圖紙上未放置任何視圖或明細表，直接出圖將印出空白圖框。",
                                "補上對應視圖或明細表，或將未完成圖紙移出本批出圖範圍。",
                                sheetNumber: snum,
                                sheetId: sid,
                                elementIds: new[] { sid });
                        }

                        // Viewport overlap pairwise AABB check
                        List<Outline> boxes = new List<Outline>();
                        foreach (Viewport vp in vps)
                        {
                            try { boxes.Add(vp.GetBoxOutline()); }
                            catch { boxes.Add(null); }
                        }
                        for (int i = 0; i < vps.Count; i++)
                        {
                            if (boxes[i] == null) continue;
                            XYZ aMin = boxes[i].MinimumPoint;
                            XYZ aMax = boxes[i].MaximumPoint;
                            for (int j = i + 1; j < vps.Count; j++)
                            {
                                if (boxes[j] == null) continue;
                                XYZ bMin = boxes[j].MinimumPoint;
                                XYZ bMax = boxes[j].MaximumPoint;
                                bool overlaps = (aMin.X + overlapTolFt < bMax.X) && (aMax.X - overlapTolFt > bMin.X)
                                             && (aMin.Y + overlapTolFt < bMax.Y) && (aMax.Y - overlapTolFt > bMin.Y);
                                if (overlaps)
                                {
                                    overlapCount++;
                                    long vp1 = vps[i].Id.GetIdVal();
                                    long vp2 = vps[j].Id.GetIdVal();
                                    string vn1 = spatial.GetViewDisplayName(vps[i].ViewId.GetIdVal());
                                    string vn2 = spatial.GetViewDisplayName(vps[j].ViewId.GetIdVal());
                                    if (string.IsNullOrEmpty(vn1)) vn1 = "視埠1";
                                    if (string.IsNullOrEmpty(vn2)) vn2 = "視埠2";
                                    double ovW = RevitCompat.FeetToMm(Math.Max(0.0, Math.Min(aMax.X, bMax.X) - Math.Max(aMin.X, bMin.X)));
                                    double ovH = RevitCompat.FeetToMm(Math.Max(0.0, Math.Min(aMax.Y, bMax.Y) - Math.Max(aMin.Y, bMin.Y)));
                                    string pairTitle = "「" + vn1 + "」與「" + vn2 + "」";
                                    AddIssue(
                                        "WARNING",
                                        "L4_圖紙版面與索引",
                                        "L4-VIEWPORT-OVERLAP",
                                        ExtractSeries(snum),
                                        "視埠外框重疊，需目視確認：" + snum + " " + sname,
                                        string.Format(CultureInfo.InvariantCulture, "{0}視埠範圍重疊（重疊區約 {1:F0} × {2:F0} mm）", pairTitle, ovW, ovH),
                                        "調整視埠位置或視圖裁剪框範圍，消除重疊遮蔽。",
                                        sheetNumber: snum,
                                        sheetId: sid,
                                        viewId: vps[i].ViewId.GetIdVal(),
                                        elementIds: new[] { vp1, vp2 },
                                        location: "圖紙 " + snum + (string.IsNullOrEmpty(sname) ? "" : " " + sname) + "｜" + pairTitle,
                                        viewName: pairTitle);
                                }
                            }
                        }

                        // Titleblock check
                        FamilyInstance tb = new FilteredElementCollector(doc, sh.Id)
                            .OfCategory(BuiltInCategory.OST_TitleBlocks)
                            .WhereElementIsNotElementType()
                            .OfType<FamilyInstance>()
                            .FirstOrDefault();

                        if (tb != null)
                        {
                            long tbId = tb.Id.GetIdVal();
                            Element tbType = doc.GetElement(tb.GetTypeId());
                            string tbTypeName = tbType != null ? tbType.Name : "";

                            if (expectedTitleblocks.Count > 0 && !expectedTitleblocks.Contains(tbTypeName))
                            {
                                tbStatus = "錯用圖框 (" + tbTypeName + ")";
                                AddIssue(
                                    "BLOCKER",
                                    "L4_圖紙版面與索引",
                                    "L4-TITLEBLOCK-TYPE",
                                    ExtractSeries(snum),
                                    "圖框類型不符規範：" + snum,
                                    "目前為 \"" + tbTypeName + "\"，預期應為 \"" + string.Join(" / ", expectedTitleblocks) + "\"。",
                                    "替換為專案標準圖框類型。",
                                    sheetNumber: snum,
                                    sheetId: sid,
                                    elementIds: new[] { tbId });
                            }
                            else
                            {
                                BoundingBoxXYZ bb = tb.get_BoundingBox(sh);
                                if (bb != null)
                                {
                                    double xMm = RevitCompat.FeetToMm(bb.Min.X);
                                    double yMm = RevitCompat.FeetToMm(bb.Max.Y);
                                    if (!hasRefTitleblock)
                                    {
                                        hasRefTitleblock = true;
                                        refTbXmm = xMm;
                                        refTbYmm = yMm;
                                        tbStatus = "OK (基準)";
                                    }
                                    else
                                    {
                                        double dx = xMm - refTbXmm;
                                        double dy = yMm - refTbYmm;
                                        if (Math.Abs(dx) > 1.0 || Math.Abs(dy) > 1.0)
                                        {
                                            tbStatus = string.Format(CultureInfo.InvariantCulture, "偏移 ({0:F2}, {1:F2})mm", dx, dy);
                                            AddIssue(
                                                "WARNING",
                                                "L4_圖紙版面與索引",
                                                "L4-TITLEBLOCK-SHIFT",
                                                ExtractSeries(snum),
                                                "圖框原點未對齊基準點：" + snum,
                                                string.Format(CultureInfo.InvariantCulture, "相較首張目標圖紙偏移 ΔX={0:F2} mm, ΔY={1:F2} mm", dx, dy),
                                                "對齊圖框基準角點位置。",
                                                sheetNumber: snum,
                                                sheetId: sid,
                                                elementIds: new[] { tbId });
                                        }
                                        else
                                        {
                                            tbStatus = "OK";
                                        }
                                    }
                                }
                                else
                                {
                                    tbStatus = "OK";
                                }
                            }
                        }
                        else
                        {
                            tbStatus = "無圖框";
                        }

                        // Naming quality checks
                        if (string.IsNullOrWhiteSpace(sname))
                        {
                            AddIssue(
                                "BLOCKER",
                                "L4_圖紙版面與索引",
                                "L4-BLANK-SHEETNAME",
                                ExtractSeries(snum),
                                "圖紙名稱為空白：" + snum,
                                "",
                                "補齊圖紙名稱。",
                                sheetNumber: snum,
                                sheetId: sid,
                                elementIds: new[] { sid });
                        }
                        else if ((punctRe != null && punctRe.IsMatch(sname)) || (dblSpaceRe != null && dblSpaceRe.IsMatch(sname)))
                        {
                            AddIssue(
                                "INFO",
                                "L4_圖紙版面與索引",
                                "L4-NAMING-FORMAT",
                                ExtractSeries(snum),
                                "圖紙名稱標點後含多餘空白：" + snum,
                                "目前圖名：「" + sname + "」",
                                "移除全形標點後或連續多餘空白。",
                                sheetNumber: snum,
                                sheetId: sid,
                                elementIds: new[] { sid });
                        }

                        if (rules.NamingRules?.BuildingTermMismatches != null)
                        {
                            foreach (BuildingTermMismatch tm in rules.NamingRules.BuildingTermMismatches)
                            {
                                if (string.IsNullOrEmpty(tm.SheetTerm) || string.IsNullOrEmpty(tm.ViewMismatchTerm)) continue;
                                if (sname.IndexOf(tm.SheetTerm, StringComparison.Ordinal) >= 0 &&
                                    placedViews.Any(v => (v.Name ?? "").IndexOf(tm.ViewMismatchTerm, StringComparison.Ordinal) >= 0))
                                {
                                    AddIssue(
                                        "WARNING",
                                        "L4_圖紙版面與索引",
                                        "L4-TERM-MISMATCH",
                                        ExtractSeries(snum),
                                        "圖名與視圖棟別用詞不一致：" + snum,
                                        "圖名含「" + tm.SheetTerm + "」，但視圖名含「" + tm.ViewMismatchTerm + "」",
                                        "統一圖名與視圖命名之棟別稱呼。",
                                        sheetNumber: snum,
                                        sheetId: sid,
                                        viewId: placedViews.Count > 0 ? placedViews[0].Id.GetIdVal() : 0,
                                        elementIds: new[] { sid });
                                }
                            }
                        }
                    }

                    // Layer 3 Per-Sheet Series Rules (Templates, Scales, MaxViewports, Column Tag=0)
                    if (opts.RunLayer3)
                    {
                        foreach (var srPair in seriesRuleList)
                        {
                            string ruleName = srPair.Key;
                            SeriesRuleConfig sr = srPair.Value;
                            Regex srRegex = seriesRegexMap[ruleName];
                            if (srRegex == null || !srRegex.IsMatch(snum)) continue;

                            if (sr.MaxViewports.HasValue && placedViews.Count > sr.MaxViewports.Value)
                            {
                                AddIssue(
                                    "WARNING",
                                    "L3_視圖與樣板標準",
                                    "L3-VP-COUNT-" + ruleName,
                                    ExtractSeries(snum),
                                    "圖紙視埠數超過規範上限 (" + placedViews.Count + " > " + sr.MaxViewports.Value + ")：" + snum,
                                    "",
                                    "核對是否符合單張圖紙視埠數量規範。",
                                    sheetNumber: snum,
                                    sheetId: sid,
                                    elementIds: new[] { sid });
                            }

                            foreach (View v in placedViews)
                            {
                                string vTypeStr = v.ViewType.ToString();
                                if (!string.IsNullOrEmpty(sr.ViewType) && !string.Equals(vTypeStr, sr.ViewType, StringComparison.OrdinalIgnoreCase))
                                    continue;

                                long vid = v.Id.GetIdVal();

                                // Template check
                                if (sr.ExpectedTemplates != null && sr.ExpectedTemplates.Count > 0)
                                {
                                    string curTplName = "無";
                                    if (v.ViewTemplateId != null && v.ViewTemplateId != ElementId.InvalidElementId)
                                    {
                                        Element tplElem = doc.GetElement(v.ViewTemplateId);
                                        curTplName = tplElem != null ? tplElem.Name : "無";
                                    }
                                    if (!sr.ExpectedTemplates.Contains(curTplName))
                                    {
                                        AddIssue(
                                            "BLOCKER",
                                            "L3_視圖與樣板標準",
                                            "L3-TEMPLATE-MISMATCH",
                                            ExtractSeries(snum),
                                            "視圖未套用指定樣板「" + string.Join(" / ", sr.ExpectedTemplates) + "」：" + v.Name,
                                            "目前樣板為「" + curTplName + "」（" + vTypeStr + "）",
                                            "為視圖套用標準 View Template。",
                                            sheetNumber: snum,
                                            sheetId: sid,
                                            viewId: vid,
                                            elementIds: new[] { vid });
                                    }
                                }

                                // Scale checks
                                if (sr.ExpectedScale.HasValue && v.Scale != sr.ExpectedScale.Value)
                                {
                                    AddIssue(
                                        "BLOCKER",
                                        "L3_視圖與樣板標準",
                                        "L3-SCALE-" + ruleName,
                                        ExtractSeries(snum),
                                        "視圖比例不符標準 1:" + sr.ExpectedScale.Value + "（目前 1:" + v.Scale + "）：" + snum,
                                        "視圖：" + v.Name,
                                        "將視圖比例調整為 1:" + sr.ExpectedScale.Value + " 或檢查所套用視圖樣板。",
                                        sheetNumber: snum,
                                        sheetId: sid,
                                        viewId: vid,
                                        elementIds: new[] { vid });
                                }

                                if (sr.AllowedScales != null && sr.AllowedScales.Count > 0 && !sr.AllowedScales.Contains(v.Scale))
                                {
                                    string guidance = !string.IsNullOrWhiteSpace(sr.ScaleGuidance)
                                        ? sr.ScaleGuidance
                                        : ("依專案規則調整視圖比例至允許清單 [" + string.Join("/", sr.AllowedScales) + "]。");
                                    AddIssue(
                                        "WARNING",
                                        "L3_視圖與樣板標準",
                                        "L3-SCALE-ALLOW-" + ruleName,
                                        ExtractSeries(snum),
                                        "視圖比例 1:" + v.Scale + " 不在允許清單 [" + string.Join("/", sr.AllowedScales) + "]：" + snum,
                                        "視圖：" + v.Name,
                                        guidance,
                                        sheetNumber: snum,
                                        sheetId: sid,
                                        viewId: vid,
                                        elementIds: new[] { vid });
                                }

                                // Column Tag = 0 check
                                if (sr.MaxTags.HasValue && sr.MaxTags.Value == 0)
                                {
                                    List<long> colTagIds = new FilteredElementCollector(doc, v.Id)
                                        .OfCategory(BuiltInCategory.OST_StructuralColumnTags)
                                        .WhereElementIsNotElementType()
                                        .ToElementIds()
                                        .Select(x => x.GetIdVal())
                                        .ToList();
                                    if (colTagIds.Count > 0)
                                    {
                                        AddIssue(
                                            "WARNING",
                                            "L3_視圖與樣板標準",
                                            "L3-COL-TAG-NONZERO",
                                            columnLayoutSeries,
                                            "柱位放樣圖違規放置柱標籤（" + v.Name + " 共 " + colTagIds.Count + " 個）",
                                            "依柱位放樣標準規定，柱位放樣平面圖 Tag 數量必須為 0。",
                                            "隱藏結構柱標籤品類或移除該視圖中之柱標籤。",
                                            sheetNumber: snum,
                                            sheetId: sid,
                                            viewId: vid,
                                            elementIds: colTagIds);
                                    }
                                }
                            }
                        }
                    }

                    List<AuditIssue> sheetIssues = issues.Where(i => i.SheetNumber == snum).ToList();
                    bool hasB = sheetIssues.Any(i => i.Severity == "BLOCKER");
                    bool hasW = sheetIssues.Any(i => i.Severity == "WARNING");

                    result.SheetMatrix.Add(new SheetMatrixRow
                    {
                        SheetId = sid,
                        SheetNumber = snum,
                        SheetName = sname,
                        Indexed = !hasIndexSchedule || indexMap.ContainsKey(snum),
                        ViewportCount = placedViews.Count,
                        IsEmpty = isEmpty,
                        OverlapCount = overlapCount,
                        TitleblockStatus = tbStatus,
                        IssueCount = sheetIssues.Count,
                        Status = hasB ? "BLOCKER" : (hasW ? "WARNING" : "PASS")
                    });
                }
            }

            // =====================================================================
            // LAYER 5: Taiwan Building Technical Regulations Review (建築技術規則檢討)
            // =====================================================================
            if (opts.RunBuildingCodeReview)
            {
                BuildingCodeReviewEngine.Evaluate(doc, rules, opts, ref regFailures, result, moduleStatus, sink, spatial);
            }
            else
            {
                moduleStatus.Add(new ModuleStatusRow { Module = "Layer5_BuildingCodeReview", Status = "SKIPPED", Note = "使用者取消勾選技術規則檢討" });
            }

            // Final stats & readiness score
            int blockerCount = issues.Count(i => i.Severity == "BLOCKER");
            int warningCount = issues.Count(i => i.Severity == "WARNING");
            int infoCount = issues.Count(i => i.Severity == "INFO");

            string[] layersOrder = new[]
            {
                "L1_模型健康與法規",
                "L2_圖表與元件對帳",
                "L3_視圖與樣板標準",
                "L4_圖紙版面與索引",
                "L5_建築技術規則檢討"
            };
            foreach (string l in layersOrder)
            {
                List<AuditIssue> arr = issues.Where(i => i.Layer == l).ToList();
                result.LayerStats.Add(new LayerStatRow
                {
                    Label = l,
                    Blocker = arr.Count(i => i.Severity == "BLOCKER"),
                    Warning = arr.Count(i => i.Severity == "WARNING"),
                    Info = arr.Count(i => i.Severity == "INFO")
                });
            }

            foreach (string ser in issues.Select(i => i.Series).Distinct().OrderBy(x => x, Comparer<string>.Create(CompareNatural)))
            {
                List<AuditIssue> arr = issues.Where(i => i.Series == ser).ToList();
                result.SeriesStats.Add(new SeriesStatRow
                {
                    Label = ser,
                    Blocker = arr.Count(i => i.Severity == "BLOCKER"),
                    Warning = arr.Count(i => i.Severity == "WARNING"),
                    Info = arr.Count(i => i.Severity == "INFO")
                });
            }

            int blockerSheets = result.SheetMatrix.Count(s => s.Status == "BLOCKER");
            int warningSheets = result.SheetMatrix.Count(s => s.Status == "WARNING");
            double sheetPenalty = targetSheets.Count > 0
                ? ((blockerSheets * 1.0 + warningSheets * 0.35) / targetSheets.Count) * 65.0
                : 0.0;
            double issuePenalty = Math.Min(35.0, blockerCount * 0.6 + warningCount * 0.15);
            int readinessScore = Math.Max(0, (int)Math.Round(100.0 - sheetPenalty - issuePenalty));

            sw.Stop();
            result.Meta.DocumentTitle = !string.IsNullOrWhiteSpace(doc.Title) ? doc.Title : "Untitled";
            result.Meta.ProfileName = rules.ProfileName ?? "Custom";
            result.Meta.GeneratedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            result.Meta.ElapsedMs = sw.ElapsedMilliseconds;

            result.Summary.TotalSheetsInModel = allSheets.Count;
            result.Summary.TargetSheetCount = targetSheets.Count;
            result.Summary.BlockerCount = blockerCount;
            result.Summary.WarningCount = warningCount;
            result.Summary.InfoCount = infoCount;
            result.Summary.RegulatoryChecksRan = result.BuildingCodeChecks.Count > 0 ? result.BuildingCodeChecks.Count : result.Regulatory.Count;
            result.Summary.RegulatoryFailures = regFailures;
            result.Summary.BuildingCodePassed = result.BuildingCodeChecks.Count(c => c.Status == "PASS");
            result.Summary.BuildingCodeWarnings = result.BuildingCodeChecks.Count(c => c.Status == "WARNING");
            result.Summary.BuildingCodeBlockers = result.BuildingCodeChecks.Count(c => c.Status == "BLOCKER");
            result.Summary.BuildingCodeManual = result.BuildingCodeChecks.Count(c => c.Status == "MANUAL" || c.Status == "SKIPPED");
            result.Summary.ReadinessScore = readinessScore;

            return result;
        }

        private static string ReadProjectInfoField(ProjectInfo pi, string field)
        {
            switch ((field ?? "").Trim())
            {
                case "ProjectName": return pi.Name ?? "";
                case "ClientName": return pi.ClientName ?? "";
                case "ProjectNumber": return pi.Number ?? "";
                case "Address": return pi.Address ?? "";
                case "ProjectStatus": return pi.Status ?? "";
                case "BuildingName": return pi.BuildingName ?? "";
                case "Author": return pi.Author ?? "";
                default:
                    Parameter p = pi.LookupParameter(field);
                    return p != null ? (p.AsString() ?? "") : "";
            }
        }

        private static void EvaluateStairRegulations(
            Document doc,
            AuditRules rules,
            AuditRunOptions opts,
            string stairSeries,
            ref int regFailures,
            AuditResult result,
            List<ModuleStatusRow> moduleStatus,
            IssueSink sink)
        {
            RegulatoryThresholdsConfig reg = rules.RegulatoryThresholds ?? new RegulatoryThresholdsConfig();
            List<Stairs> stairs = new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_Stairs)
                .WhereElementIsNotElementType()
                .OfType<Stairs>()
                .ToList();

            moduleStatus.Add(new ModuleStatusRow { Module = "Regulatory_Stairs", Status = "RAN", Note = "已掃描 " + stairs.Count + " 座樓梯" });

            int stairProblems = 0;
            foreach (Stairs st in stairs)
            {
                long stId = st.Id.GetIdVal();
                Element stType = doc.GetElement(st.GetTypeId());
                string stName = (stType != null ? stType.Name : st.Name) ?? "樓梯";
                bool isAccessible = ContainsIgnoreCase(stName, "無障礙") || ContainsIgnoreCase(st.Name, "無障礙");
                double maxRiserCm = isAccessible ? reg.StairMaxRiserAccessibleCm : reg.StairMaxRiserGeneralCm;
                double minTreadCm = reg.StairMinTreadCm;

                double riserCm = RevitCompat.FeetToCm(st.ActualRiserHeight);
                double treadCm = RevitCompat.FeetToCm(st.ActualTreadDepth);

                if (riserCm > 0.01 && riserCm > maxRiserCm + 0.05)
                {
                    stairProblems++;
                    sink.Add(
                        "WARNING",
                        "L1_模型健康與法規",
                        "L1-REG-STAIR-RISER",
                        stairSeries,
                        string.Format(CultureInfo.InvariantCulture, "樓梯級高超出 {0:0.#} cm（實測 {1:F1} cm）：{2}", maxRiserCm, riserCm, stName),
                        string.Format(CultureInfo.InvariantCulture, "級深={0:F1} cm", treadCm),
                        "確認是否符合建築技術規則第33條適用欄別或調整梯階數。",
                        elementIds: new[] { stId });
                }

                if (treadCm > 0.01 && treadCm < minTreadCm - 0.05)
                {
                    stairProblems++;
                    sink.Add(
                        "WARNING",
                        "L1_模型健康與法規",
                        "L1-REG-STAIR-TREAD",
                        stairSeries,
                        string.Format(CultureInfo.InvariantCulture, "樓梯級深小於 {0:0.#} cm（實測 {1:F1} cm）：{2}", minTreadCm, treadCm, stName),
                        "",
                        "核對樓梯級深是否符合第33條適用欄別。",
                        elementIds: new[] { stId });
                }
            }

            // Optional 3D Raycast Headroom Check
            int headroomChecked = 0;
            int headroomFail = 0;
            if (opts.RunStairHeadroomCheck && stairs.Count > 0)
            {
                View3D view3d = new FilteredElementCollector(doc)
                    .OfClass(typeof(View3D))
                    .Cast<View3D>()
                    .FirstOrDefault(v => v != null && !v.IsTemplate && !v.IsPerspective);

                if (view3d != null)
                {
                    try
                    {
                        ElementMulticategoryFilter catFilter = new ElementMulticategoryFilter(new[]
                        {
                            BuiltInCategory.OST_StructuralFraming,
                            BuiltInCategory.OST_Floors,
                            BuiltInCategory.OST_Stairs
                        });
                        ReferenceIntersector intersector = new ReferenceIntersector(catFilter, FindReferenceTarget.Element, view3d);
                        intersector.FindReferencesInRevitLinks = true;

                        double limitCm = reg.StairMinHeadroomCm > 0 ? reg.StairMinHeadroomCm : 190.0;
                        foreach (Stairs st in stairs.Take(50))
                        {
                            long stId = st.Id.GetIdVal();
                            HashSet<long> selfIds = new HashSet<long> { stId };
                            foreach (ElementId rId in st.GetStairsRuns()) selfIds.Add(rId.GetIdVal());
                            foreach (ElementId lId in st.GetStairsLandings()) selfIds.Add(lId.GetIdVal());

                            double minFoundCm = double.MaxValue;
                            long hitElemId = 0;
                            foreach (ElementId rId in st.GetStairsRuns())
                            {
                                Element runElem = doc.GetElement(rId);
                                BoundingBoxXYZ bb = runElem != null ? runElem.get_BoundingBox(null) : null;
                                if (bb == null) continue;
                                headroomChecked++;
                                XYZ mid = new XYZ(
                                    0.5 * (bb.Min.X + bb.Max.X),
                                    0.5 * (bb.Min.Y + bb.Max.Y),
                                    0.5 * (bb.Min.Z + bb.Max.Z) + 0.5);
                                IList<ReferenceWithContext> refs = intersector.Find(mid, XYZ.BasisZ);
                                if (refs == null) continue;
                                foreach (ReferenceWithContext rc in refs)
                                {
                                    long refId = rc.GetReference().ElementId.GetIdVal();
                                    if (selfIds.Contains(refId)) continue;
                                    double clearCm = RevitCompat.FeetToCm(rc.Proximity + 0.5);
                                    if (clearCm > 30.0 && clearCm < minFoundCm)
                                    {
                                        minFoundCm = clearCm;
                                        hitElemId = refId;
                                    }
                                    break;
                                }
                            }

                            if (minFoundCm < limitCm)
                            {
                                headroomFail++;
                                stairProblems++;
                                Element stElem = doc.GetElement(st.Id);
                                Element stTypeElem = stElem != null ? doc.GetElement(stElem.GetTypeId()) : null;
                                string stLabel = (stTypeElem != null ? stTypeElem.Name : st.Name) ?? "樓梯";
                                Element hitElem = hitElemId > 0 ? doc.GetElement(RevitCompat.ToElementId(hitElemId)) : null;
                                string hitCat = (hitElem != null && hitElem.Category != null) ? hitElem.Category.Name : "構造元件";
                                sink.Add(
                                    "BLOCKER",
                                    "L1_模型健康與法規",
                                    "L1-REG-STAIR-HEADROOM",
                                    stairSeries,
                                    string.Format(CultureInfo.InvariantCulture, "樓梯垂直淨高疑似不足 {0:0.#} cm（實測約 {1:F1} cm）：{2}", limitCm, minFoundCm, stLabel),
                                    hitElemId > 0 ? ("上方障礙：" + hitCat) : "",
                                    "檢查梯段上方大梁底或上層梯版底高程，並加上裝修厚度覆核。",
                                    elementIds: hitElemId > 0 ? new[] { stId, hitElemId } : new[] { stId });
                            }
                        }
                        moduleStatus.Add(new ModuleStatusRow { Module = "Regulatory_StairHeadroom3D", Status = "RAN", Note = "3D 射線淨高檢查 " + headroomChecked + " 梯段" });
                    }
                    catch (Exception ex)
                    {
                        moduleStatus.Add(new ModuleStatusRow { Module = "Regulatory_StairHeadroom3D", Status = "SKIPPED", Note = "3D 射線略過：" + ex.Message });
                    }
                }
                else
                {
                    moduleStatus.Add(new ModuleStatusRow { Module = "Regulatory_StairHeadroom3D", Status = "SKIPPED", Note = "模型缺少正交 3D 視圖" });
                }
            }

            if (stairProblems > 0) regFailures++;
            result.Regulatory.Add(new RegulatoryRow
            {
                Title = "樓梯級高級深與淨高預檢",
                Status = headroomFail > 0 ? "BLOCKER" : (stairProblems > 0 ? "WARNING" : "PASS"),
                Summary = stairProblems > 0
                    ? ("已查核 " + stairs.Count + " 座樓梯，檢出 " + stairProblems + " 項異常")
                    : ("已查核 " + stairs.Count + " 座樓梯，全數合格"),
                Detail = string.Format(CultureInfo.InvariantCulture, "門檻：淨高 ≥ {0:0.#} cm、級高 ≤ {1:0.#}/{2:0.#} cm、級深 ≥ {3:0.#} cm",
                    reg.StairMinHeadroomCm, reg.StairMaxRiserGeneralCm, reg.StairMaxRiserAccessibleCm, reg.StairMinTreadCm)
            });
        }

        private static void EvaluateLayer2(
            Document doc,
            AuditRules rules,
            string defaultPlanSeries,
            AuditResult result,
            List<ModuleStatusRow> moduleStatus,
            IssueSink sink,
            SpatialLocationResolver spatial)
        {
            // L2.1 Door/Window Blank or '?' Tags (grouped by view)
            foreach (var tagSpec in new[]
            {
                new { Cat = BuiltInCategory.OST_DoorTags, Label = "門" },
                new { Cat = BuiltInCategory.OST_WindowTags, Label = "窗" }
            })
            {
                List<IndependentTag> badTags = new FilteredElementCollector(doc)
                    .OfCategory(tagSpec.Cat)
                    .WhereElementIsNotElementType()
                    .OfType<IndependentTag>()
                    .Where(t =>
                    {
                        string txt = (t.TagText ?? "").Trim();
                        return string.IsNullOrEmpty(txt) || txt == "?";
                    })
                    .ToList();

                moduleStatus.Add(new ModuleStatusRow { Module = "Tags_" + tagSpec.Label, Status = "RAN", Note = "異常標籤數：" + badTags.Count });
                if (badTags.Count > 0)
                {
                    foreach (var grp in badTags.GroupBy(t => t.OwnerViewId != null ? t.OwnerViewId.GetIdVal() : 0).Take(15))
                    {
                        long vid = grp.Key;
                        List<IndependentTag> grpList = grp.ToList();
                        string vName = spatial.GetViewDisplayName(vid);
                        if (string.IsNullOrEmpty(vName)) vName = "未知視圖";
                        string sNum = spatial.GetSheetNumberForView(vid);
                        string sName = spatial.GetSheetName(sNum);
                        List<string> tagLocs = new List<string>();
                        string firstLevel = "";
                        string firstRoom = "";
                        string firstGrid = "";
                        foreach (IndependentTag t in grpList.Take(10))
                        {
                            SpatialResolution tr = spatial.ResolveElement(t);
                            string subLoc = SpatialMath.ComposeLocation(tr.Level, tr.RoomName, tr.GridRef);
                            string addStr = !string.IsNullOrEmpty(subLoc) ? subLoc : tr.Location;
                            if (!string.IsNullOrEmpty(addStr) && !tagLocs.Contains(addStr))
                            {
                                tagLocs.Add(addStr);
                                if (string.IsNullOrEmpty(firstLevel))
                                {
                                    firstLevel = tr.Level;
                                    firstRoom = tr.RoomName;
                                    firstGrid = tr.GridRef;
                                }
                            }
                        }
                        string viewLoc = (!string.IsNullOrEmpty(sNum)
                            ? ("圖紙 " + sNum + (string.IsNullOrEmpty(sName) ? "" : " " + sName) + "｜")
                            : "") + "視圖「" + vName + "」" + (tagLocs.Count > 0 ? "｜" + tagLocs[0] : "");
                        string det = "視圖「" + vName + "」共 " + grpList.Count + " 處"
                            + (tagLocs.Count > 0 ? "，代表位置：" + string.Join("；", tagLocs.Take(5)) : "");

                        sink.Add(
                            "BLOCKER",
                            "L2_圖表與元件對帳",
                            "L2-TAG-BLANK",
                            !string.IsNullOrEmpty(sNum) ? ExtractSeries(sNum) : defaultPlanSeries,
                            "發現 " + grpList.Count + " 個" + tagSpec.Label + "標籤顯示空白或 \"?\"（" + vName + "）",
                            det,
                            "補齊門窗類型標記或標記參數，使圖面標籤正確顯示。",
                            sheetNumber: sNum,
                            viewId: vid,
                            elementIds: grpList.Take(8).Select(x => x.Id.GetIdVal()),
                            location: viewLoc,
                            level: firstLevel,
                            roomName: firstRoom,
                            gridRef: firstGrid,
                            viewName: vName,
                            sheetName: sName);
                    }
                }
            }

            // L2.2 Door & Window Type Mark / Legend / Schedule Cross-Check
            AuditDoorWindowKind(doc, rules, BuiltInCategory.OST_Doors, "門", rules.DoorWindowAuditConfig?.Door, result, moduleStatus, sink, spatial);
            AuditDoorWindowKind(doc, rules, BuiltInCategory.OST_Windows, "窗", rules.DoorWindowAuditConfig?.Window, result, moduleStatus, sink, spatial);

            // L2.3 Unplaced / Unclosed Rooms
            List<Room> badRooms = new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_Rooms)
                .WhereElementIsNotElementType()
                .OfType<Room>()
                .Where(r => r.Location == null || r.Area <= 1e-6)
                .ToList();

            moduleStatus.Add(new ModuleStatusRow { Module = "Rooms_SanityCheck", Status = "RAN", Note = "異常房間數：" + badRooms.Count });
            if (badRooms.Count > 0)
            {
                string schSeries = "SCHEDULE";
                if (rules.ScheduleSeriesDefaults != null && rules.ScheduleSeriesDefaults.TryGetValue("房間明細表", out string sDef))
                    schSeries = sDef;
                string schSheet = "";
                if (rules.ScheduleSheetDefaults != null && rules.ScheduleSheetDefaults.TryGetValue("房間明細表", out string shDef))
                    schSheet = shDef;

                List<string> badLocs = new List<string>();
                SpatialResolution firstRes = null;
                foreach (Room br in badRooms.Take(8))
                {
                    SpatialResolution rr = spatial.ResolveElement(br);
                    if (firstRes == null) firstRes = rr;
                    if (!string.IsNullOrEmpty(rr.Location) && !badLocs.Contains(rr.Location))
                        badLocs.Add(rr.Location);
                }

                sink.Add(
                    "BLOCKER",
                    "L2_圖表與元件對帳",
                    "L2-SCH-UNCLOSED",
                    schSeries,
                    "模型含有 " + badRooms.Count + " 筆「未閉合／冗餘／未放置」房間",
                    "異常房間位置：" + string.Join("；", badLocs),
                    "檢視房間明細表篩選「未放置／未閉合」，刪除多餘房間或修正牆／房間分隔線邊界。",
                    sheetNumber: schSheet,
                    elementIds: badRooms.Take(10).Select(r => r.Id.GetIdVal()),
                    location: string.Join("；", badLocs.Take(3)),
                    level: firstRes != null ? firstRes.Level : "",
                    roomName: firstRes != null ? firstRes.RoomName : "");
            }
        }

        private static void AuditDoorWindowKind(
            Document doc,
            AuditRules rules,
            BuiltInCategory cat,
            string kindLabel,
            DoorWindowKindConfig cfg,
            AuditResult result,
            List<ModuleStatusRow> moduleStatus,
            IssueSink sink,
            SpatialLocationResolver spatial)
        {
            List<FamilyInstance> instances = new FilteredElementCollector(doc)
                .OfCategory(cat)
                .WhereElementIsNotElementType()
                .OfType<FamilyInstance>()
                .ToList();

            moduleStatus.Add(new ModuleStatusRow { Module = "DoorWindowAudit_" + kindLabel, Status = "RAN", Note = "模型實例 " + instances.Count + " 樘" });
            if (instances.Count == 0) return;

            HashSet<string> blockers = new HashSet<string>(
                rules.DoorWindowAuditConfig?.IssueSeverityMap?.Blocker ?? new List<string>(),
                StringComparer.Ordinal);
            string resolvedSeries = !string.IsNullOrWhiteSpace(cfg?.Series) ? cfg.Series : "DW";
            string defaultSheet = !string.IsNullOrWhiteSpace(cfg?.DefaultSheetRange) ? cfg.DefaultSheetRange : (kindLabel + "表圖紙");

            void RecordDwIssue(string checkName, string mark, string sheetNum, string legendName, long viewId, List<long> elemIds, string detail, string recAction)
            {
                string sev = blockers.Contains(checkName) ? "BLOCKER" : "WARNING";
                string idStr = elemIds != null && elemIds.Count > 0 ? elemIds[0].ToString(CultureInfo.InvariantCulture) : "";

                List<string> instLocs = spatial.DescribeSampleElements(elemIds, 4);
                SpatialResolution firstInstRes = (elemIds != null && elemIds.Count > 0) ? spatial.ResolveElementId(elemIds[0]) : null;
                string locStr = !string.IsNullOrEmpty(legendName)
                    ? ("圖紙 " + sheetNum + "｜" + legendName + (!string.IsNullOrEmpty(mark) ? "（編號 " + mark + "）" : ""))
                    : (instLocs.Count > 0
                        ? (instLocs[0] + (elemIds != null && elemIds.Count > 1 ? "（等共 " + elemIds.Count + " 處）" : ""))
                        : ("圖紙 " + sheetNum + (!string.IsNullOrEmpty(mark) ? "｜編號 " + mark : "")));
                string enrichedDetail = detail ?? "";
                if (instLocs.Count > 0)
                {
                    string locNote = "代表位置：" + string.Join("；", instLocs);
                    enrichedDetail = string.IsNullOrEmpty(enrichedDetail) ? locNote : (enrichedDetail + "；" + locNote);
                }

                sink.Add(
                    sev,
                    "L2_圖表與元件對帳",
                    "L2-DW-" + kindLabel,
                    resolvedSeries,
                    "[" + kindLabel + "表] " + checkName + (!string.IsNullOrEmpty(mark) ? "（" + mark + "）" : ""),
                    enrichedDetail,
                    recAction,
                    sheetNumber: sheetNum,
                    viewId: viewId,
                    elementIds: elemIds,
                    location: locStr,
                    level: firstInstRes != null ? firstInstRes.Level : "",
                    roomName: firstInstRes != null ? firstInstRes.RoomName : "",
                    gridRef: firstInstRes != null ? firstInstRes.GridRef : "",
                    viewName: legendName ?? "");
                result.DoorWindowRows.Add(new DoorWindowAuditRow
                {
                    Severity = sev,
                    Category = kindLabel,
                    Check = checkName,
                    Mark = mark ?? "",
                    SheetNumber = sheetNum ?? "",
                    LegendViewName = legendName ?? "",
                    ElementId = idStr,
                    Location = locStr,
                    Detail = enrichedDetail
                });
            }

            // Group placed instances by ElementType and check ALL_MODEL_TYPE_MARK
            Dictionary<string, HashSet<long>> markToTypeIds = new Dictionary<string, HashSet<long>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<long, List<long>> typeIdToInstanceIds = new Dictionary<long, List<long>>();
            Dictionary<long, string> typeIdToName = new Dictionary<long, string>();
            List<long> blankMarkInstanceIds = new List<long>();

            foreach (FamilyInstance fi in instances)
            {
                long tid = fi.GetTypeId().GetIdVal();
                long iid = fi.Id.GetIdVal();
                if (!typeIdToInstanceIds.TryGetValue(tid, out List<long> list))
                {
                    list = new List<long>();
                    typeIdToInstanceIds[tid] = list;
                }
                list.Add(iid);

                if (typeIdToName.ContainsKey(tid)) continue;
                ElementType et = doc.GetElement(fi.GetTypeId()) as ElementType;
                string typeName = et != null ? et.Name : tid.ToString(CultureInfo.InvariantCulture);
                typeIdToName[tid] = typeName;

                Parameter tmParam = et != null ? et.get_Parameter(BuiltInParameter.ALL_MODEL_TYPE_MARK) : null;
                string mark = (tmParam != null ? tmParam.AsString() : "") ?? "";
                mark = mark.Trim();
                if (string.IsNullOrEmpty(mark))
                {
                    blankMarkInstanceIds.Add(iid);
                }
                else
                {
                    if (!markToTypeIds.TryGetValue(mark, out HashSet<long> tids))
                    {
                        tids = new HashSet<long>();
                        markToTypeIds[mark] = tids;
                    }
                    tids.Add(tid);
                }
            }

            // Also include any instances of types with blank Type Mark
            foreach (var kv in typeIdToName)
            {
                ElementType et = doc.GetElement(RevitCompat.ToElementId(kv.Key)) as ElementType;
                Parameter tmParam = et != null ? et.get_Parameter(BuiltInParameter.ALL_MODEL_TYPE_MARK) : null;
                string mark = (tmParam != null ? tmParam.AsString() : "") ?? "";
                if (string.IsNullOrWhiteSpace(mark))
                {
                    List<long> insts = typeIdToInstanceIds[kv.Key];
                    RecordDwIssue(
                        "模型類型標記空白",
                        "",
                        defaultSheet,
                        "",
                        0,
                        insts,
                        "類型「" + kv.Value + "」共 " + insts.Count + " 樘未設定類型標記 (Type Mark)",
                        "為該門窗類型填入唯一類型標記後重新對帳。");
                }
            }

            foreach (var kv in markToTypeIds)
            {
                if (kv.Value.Count > 1)
                {
                    List<long> sampleInsts = kv.Value.SelectMany(tid => typeIdToInstanceIds[tid].Take(2)).ToList();
                    string typeNames = string.Join("、", kv.Value.Select(tid => typeIdToName[tid]));
                    RecordDwIssue(
                        "重複類型標記",
                        kv.Key,
                        defaultSheet,
                        "",
                        0,
                        sampleInsts,
                        "編號「" + kv.Key + "」同時對應 " + kv.Value.Count + " 個不同類型：" + typeNames,
                        "統一或重新拆分門窗類型編號，避免同號異型。");
                }
            }

            // Legend view cross-check
            Regex legRegex = AuditRules.ToRegex(cfg?.LegendNamesPattern);
            List<View> legendViews = new FilteredElementCollector(doc)
                .OfClass(typeof(View))
                .Cast<View>()
                .Where(v => v != null && !v.IsTemplate && v.ViewType == ViewType.Legend && (legRegex == null || legRegex.IsMatch(v.Name ?? "")))
                .ToList();

            if (legendViews.Count > 0)
            {
                HashSet<string> legendTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Regex markTokenRegex = new Regex(@"\b[A-Za-z]{1,4}\d{1,4}[A-Za-z0-9\-]*\b");
                foreach (View lv in legendViews)
                {
                    foreach (TextNote tn in new FilteredElementCollector(doc, lv.Id).OfClass(typeof(TextNote)).Cast<TextNote>())
                    {
                        string txt = (tn.Text ?? "").Trim();
                        if (string.IsNullOrEmpty(txt)) continue;
                        if (txt.Length <= 16) legendTokens.Add(txt);
                        foreach (Match m in markTokenRegex.Matches(txt))
                        {
                            legendTokens.Add(m.Value);
                        }
                    }
                }

                foreach (string modelMark in markToTypeIds.Keys.OrderBy(x => x, Comparer<string>.Create(CompareNatural)))
                {
                    if (!legendTokens.Contains(modelMark))
                    {
                        List<long> insts = markToTypeIds[modelMark].SelectMany(tid => typeIdToInstanceIds[tid].Take(2)).ToList();
                        RecordDwIssue(
                            "指定圖例範圍缺格",
                            modelMark,
                            defaultSheet,
                            legendViews[0].Name,
                            legendViews[0].Id.GetIdVal(),
                            insts,
                            "模型已放置 " + markToTypeIds[modelMark].SelectMany(tid => typeIdToInstanceIds[tid]).Count() + " 樘，但匹配圖例視圖未見標號文字。",
                            "於門／窗圖例補齊該編號立面格位與 6 列屬性欄。");
                    }
                }
            }

            // Schedule existence check
            if (!string.IsNullOrWhiteSpace(cfg?.ScheduleName))
            {
                ViewSchedule vs = new FilteredElementCollector(doc)
                    .OfClass(typeof(ViewSchedule))
                    .Cast<ViewSchedule>()
                    .FirstOrDefault(s => s != null && !s.IsTemplate && string.Equals((s.Name ?? "").Trim(), cfg.ScheduleName.Trim(), StringComparison.OrdinalIgnoreCase));
                if (vs == null)
                {
                    RecordDwIssue(
                        "數量不符",
                        "",
                        defaultSheet,
                        cfg.ScheduleName,
                        0,
                        null,
                        "找不到標準明細表「" + cfg.ScheduleName + "」",
                        "建立或確認專案明細表名稱與規則檔設定一致。");
                }
            }
        }

        private static bool TryLoadIndexSchedule(
            Document doc,
            AuditRules rules,
            Regex sheetPattern,
            Dictionary<string, string> indexMap,
            out string matchedName)
        {
            matchedName = "";
            if (rules.IndexScheduleNames == null || rules.IndexScheduleNames.Count == 0) return false;

            List<ViewSchedule> schedules = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewSchedule))
                .Cast<ViewSchedule>()
                .Where(s => s != null && !s.IsTemplate)
                .ToList();

            ViewSchedule targetVs = null;
            foreach (string candidateName in rules.IndexScheduleNames)
            {
                targetVs = schedules.FirstOrDefault(s => string.Equals((s.Name ?? "").Trim(), candidateName.Trim(), StringComparison.OrdinalIgnoreCase));
                if (targetVs != null) break;
            }
            if (targetVs == null) return false;

            matchedName = targetVs.Name;
            TableData td = targetVs.GetTableData();
            TableSectionData body = td != null ? td.GetSectionData(SectionType.Body) : null;
            if (body == null) return true;

            int rows = body.NumberOfRows;
            int cols = body.NumberOfColumns;
            for (int r = 0; r < rows; r++)
            {
                string col0 = cols > 0 ? (targetVs.GetCellText(SectionType.Body, r, 0) ?? "").Trim() : "";
                string col1 = cols > 1 ? (targetVs.GetCellText(SectionType.Body, r, 1) ?? "").Trim() : "";
                if (string.IsNullOrEmpty(col0) || col0 == "圖紙號碼" || col0 == "Sheet Number") continue;
                if (!sheetPattern.IsMatch(col0)) continue;
                if (!indexMap.ContainsKey(col0)) indexMap[col0] = col1;
            }
            return true;
        }

        public static string InspectModelMetadata(Document doc)
        {
            if (doc == null) return "目前無開啟之 Revit 文件。";

            List<string> titleblocks = new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_TitleBlocks)
                .WhereElementIsElementType()
                .Select(e => e.Name)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct()
                .OrderBy(n => n)
                .ToList();

            List<string> schedules = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewSchedule))
                .Cast<ViewSchedule>()
                .Where(s => s != null && !s.IsTemplate)
                .Select(s => s.Name)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .OrderBy(n => n)
                .ToList();

            List<string> templates = new FilteredElementCollector(doc)
                .OfClass(typeof(View))
                .Cast<View>()
                .Where(v => v != null && v.IsTemplate)
                .Select(v => v.Name)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .OrderBy(n => n)
                .ToList();

            List<string> levels = new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.Elevation)
                .Select(l => l.Name)
                .ToList();

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("模型名稱：" + doc.Title);
            sb.AppendLine("========================================");
            sb.AppendLine("【圖框類型名稱 (expectedTitleblockNames)】(" + titleblocks.Count + ")");
            foreach (string t in titleblocks.Take(20)) sb.AppendLine("  - \"" + t + "\"");
            sb.AppendLine();
            sb.AppendLine("【樓層名稱 (beamClearHeightLevels / smokeExhaustLevels)】(" + levels.Count + ")");
            sb.AppendLine("  " + string.Join(", ", levels.Select(l => "\"" + l + "\"")));
            sb.AppendLine();
            sb.AppendLine("【視圖樣板 (seriesRules.*.expectedTemplates)】(" + templates.Count + ")");
            foreach (string vt in templates.Take(35)) sb.AppendLine("  - \"" + vt + "\"");
            sb.AppendLine();
            sb.AppendLine("【明細表名稱 (indexScheduleNames / doorWindowAuditConfig)】(" + schedules.Count + ")");
            foreach (string sch in schedules.Take(35)) sb.AppendLine("  - \"" + sch + "\"");
            return sb.ToString();
        }
    }
}
