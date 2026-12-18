using System.Collections.Generic;
using Newtonsoft.Json;

namespace DrawingAudit.Models
{
    public class AuditRunOptions
    {
        public string RulesFilePath { get; set; } = "";
        public string PrefixOverride { get; set; } = "";
        public bool RunLayer1 { get; set; } = true;
        public bool RunLayer2 { get; set; } = true;
        public bool RunLayer3 { get; set; } = true;
        public bool RunLayer4 { get; set; } = true;
        public bool RunBuildingCodeReview { get; set; } = true;
        public bool Run3DRaycastChecks { get; set; } = true;
        public string OccupancyOverride { get; set; } = "";
        public bool RunStairHeadroomCheck { get; set; } = true;
    }

    public class AuditIssue
    {
        [JsonProperty("id")]
        public string Id { get; set; } = "";

        [JsonProperty("severity")]
        public string Severity { get; set; } = "INFO";

        [JsonProperty("layer")]
        public string Layer { get; set; } = "";

        [JsonProperty("ruleId")]
        public string RuleId { get; set; } = "";

        [JsonProperty("series")]
        public string Series { get; set; } = "";

        [JsonProperty("sheetNumber")]
        public string SheetNumber { get; set; } = "";

        [JsonProperty("sheetName")]
        public string SheetName { get; set; } = "";

        [JsonProperty("viewName")]
        public string ViewName { get; set; } = "";

        [JsonProperty("level")]
        public string Level { get; set; } = "";

        [JsonProperty("roomName")]
        public string RoomName { get; set; } = "";

        [JsonProperty("gridRef")]
        public string GridRef { get; set; } = "";

        [JsonProperty("location")]
        public string Location { get; set; } = "";

        [JsonProperty("elementDesc")]
        public string ElementDesc { get; set; } = "";

        [JsonProperty("sheetId")]
        public long SheetId { get; set; }

        [JsonProperty("viewId")]
        public long ViewId { get; set; }

        [JsonProperty("elementId")]
        public string ElementIdText { get; set; } = "";

        [JsonProperty("primaryElementId")]
        public long PrimaryElementId { get; set; }

        [JsonProperty("allElementIds")]
        public List<long> AllElementIds { get; set; } = new List<long>();

        [JsonProperty("summary")]
        public string Summary { get; set; } = "";

        [JsonProperty("detail")]
        public string Detail { get; set; } = "";

        [JsonProperty("recommendedAction")]
        public string RecommendedAction { get; set; } = "";

        [JsonIgnore]
        public string ViewIdDisplay => ViewId > 0 ? ViewId.ToString() : "";

        [JsonIgnore]
        public string SheetAndViewDisplay
        {
            get
            {
                if (!string.IsNullOrEmpty(SheetName) && !string.IsNullOrEmpty(ViewName))
                    return SheetName + "｜" + ViewName;
                if (!string.IsNullOrEmpty(SheetName)) return SheetName;
                if (!string.IsNullOrEmpty(ViewName)) return ViewName;
                if (!string.IsNullOrEmpty(SheetNumber)) return SheetNumber;
                return "全案模型";
            }
        }
    }

    public class SheetMatrixRow
    {
        [JsonProperty("sheetId")]
        public long SheetId { get; set; }

        [JsonProperty("sheetNumber")]
        public string SheetNumber { get; set; } = "";

        [JsonProperty("sheetName")]
        public string SheetName { get; set; } = "";

        [JsonProperty("indexed")]
        public bool Indexed { get; set; }

        [JsonProperty("viewportCount")]
        public int ViewportCount { get; set; }

        [JsonProperty("isEmpty")]
        public bool IsEmpty { get; set; }

        [JsonProperty("overlapCount")]
        public int OverlapCount { get; set; }

        [JsonProperty("titleblockStatus")]
        public string TitleblockStatus { get; set; } = "未檢";

        [JsonProperty("issueCount")]
        public int IssueCount { get; set; }

        [JsonProperty("status")]
        public string Status { get; set; } = "PASS";

        [JsonIgnore]
        public string IndexedDisplay => Indexed ? "是" : "否";

        [JsonIgnore]
        public string IsEmptyDisplay => IsEmpty ? "是" : "否";
    }

    public class RegulatoryRow
    {
        [JsonProperty("title")]
        public string Title { get; set; } = "";

        [JsonProperty("status")]
        public string Status { get; set; } = "PASS";

        [JsonProperty("summary")]
        public string Summary { get; set; } = "";

        [JsonProperty("detail")]
        public string Detail { get; set; } = "";
    }

    public class BuildingCodeCheckRow
    {
        [JsonProperty("article")]
        public string Article { get; set; } = "";

        [JsonProperty("category")]
        public string Category { get; set; } = "";

        [JsonProperty("title")]
        public string Title { get; set; } = "";

        [JsonProperty("status")]
        public string Status { get; set; } = "PASS";

        [JsonProperty("checkedCount")]
        public int CheckedCount { get; set; }

        [JsonProperty("failCount")]
        public int FailCount { get; set; }

        [JsonProperty("threshold")]
        public string Threshold { get; set; } = "";

        [JsonProperty("summary")]
        public string Summary { get; set; } = "";

        [JsonProperty("detail")]
        public string Detail { get; set; } = "";

        [JsonProperty("sampleElementIds")]
        public List<long> SampleElementIds { get; set; } = new List<long>();

        [JsonProperty("sampleLocations")]
        public List<string> SampleLocations { get; set; } = new List<string>();

        [JsonIgnore]
        public string SampleIdsText => SampleElementIds != null && SampleElementIds.Count > 0
            ? string.Join(", ", SampleElementIds)
            : "";

        [JsonIgnore]
        public string SampleLocationsText => SampleLocations != null && SampleLocations.Count > 0
            ? string.Join("；", SampleLocations)
            : "";
    }

    public class ModelWarningRow
    {
        [JsonProperty("severity")]
        public string Severity { get; set; } = "INFO";

        [JsonProperty("count")]
        public int Count { get; set; }

        [JsonProperty("message")]
        public string Message { get; set; } = "";

        [JsonProperty("sampleElementIds")]
        public List<long> SampleElementIds { get; set; } = new List<long>();

        [JsonProperty("sampleLocations")]
        public List<string> SampleLocations { get; set; } = new List<string>();

        [JsonIgnore]
        public string SampleIdsText => SampleElementIds != null && SampleElementIds.Count > 0
            ? string.Join(", ", SampleElementIds)
            : "";

        [JsonIgnore]
        public string SampleLocationsText => SampleLocations != null && SampleLocations.Count > 0
            ? string.Join("；", SampleLocations)
            : ("尚未反查空間位置（共 " + Count + " 處）");
    }

    public class DoorWindowAuditRow
    {
        [JsonProperty("severity")]
        public string Severity { get; set; } = "WARNING";

        [JsonProperty("category")]
        public string Category { get; set; } = "";

        [JsonProperty("check")]
        public string Check { get; set; } = "";

        [JsonProperty("mark")]
        public string Mark { get; set; } = "";

        [JsonProperty("sheetNumber")]
        public string SheetNumber { get; set; } = "";

        [JsonProperty("legendViewName")]
        public string LegendViewName { get; set; } = "";

        [JsonProperty("elementId")]
        public string ElementId { get; set; } = "";

        [JsonProperty("location")]
        public string Location { get; set; } = "";

        [JsonProperty("detail")]
        public string Detail { get; set; } = "";
    }

    public class ModuleStatusRow
    {
        [JsonProperty("module")]
        public string Module { get; set; } = "";

        [JsonProperty("status")]
        public string Status { get; set; } = "RAN";

        [JsonProperty("note")]
        public string Note { get; set; } = "";
    }

    public class LayerStatRow
    {
        [JsonProperty("label")]
        public string Label { get; set; } = "";

        [JsonProperty("blocker")]
        public int Blocker { get; set; }

        [JsonProperty("warning")]
        public int Warning { get; set; }

        [JsonProperty("info")]
        public int Info { get; set; }
    }

    public class SeriesStatRow
    {
        [JsonProperty("label")]
        public string Label { get; set; } = "";

        [JsonProperty("blocker")]
        public int Blocker { get; set; }

        [JsonProperty("warning")]
        public int Warning { get; set; }

        [JsonProperty("info")]
        public int Info { get; set; }
    }

    public class AuditMeta
    {
        [JsonProperty("documentTitle")]
        public string DocumentTitle { get; set; } = "";

        [JsonProperty("profileName")]
        public string ProfileName { get; set; } = "";

        [JsonProperty("generatedAt")]
        public string GeneratedAt { get; set; } = "";

        [JsonProperty("elapsedMs")]
        public long ElapsedMs { get; set; }

        [JsonProperty("linkedModelSummary")]
        public string LinkedModelSummary { get; set; } = "";

        [JsonProperty("occupancyProfile")]
        public string OccupancyProfile { get; set; } = "";

        [JsonProperty("spatialSummary")]
        public string SpatialSummary { get; set; } = "";

        [JsonProperty("moduleStatus")]
        public List<ModuleStatusRow> ModuleStatus { get; set; } = new List<ModuleStatusRow>();
    }

    public class AuditSummary
    {
        [JsonProperty("totalSheetsInModel")]
        public int TotalSheetsInModel { get; set; }

        [JsonProperty("targetSheetCount")]
        public int TargetSheetCount { get; set; }

        [JsonProperty("blockerCount")]
        public int BlockerCount { get; set; }

        [JsonProperty("warningCount")]
        public int WarningCount { get; set; }

        [JsonProperty("infoCount")]
        public int InfoCount { get; set; }

        [JsonProperty("totalModelWarnings")]
        public int TotalModelWarnings { get; set; }

        [JsonProperty("modelWarningGroups")]
        public int ModelWarningGroups { get; set; }

        [JsonProperty("regulatoryChecksRan")]
        public int RegulatoryChecksRan { get; set; }

        [JsonProperty("regulatoryFailures")]
        public int RegulatoryFailures { get; set; }

        [JsonProperty("buildingCodePassed")]
        public int BuildingCodePassed { get; set; }

        [JsonProperty("buildingCodeWarnings")]
        public int BuildingCodeWarnings { get; set; }

        [JsonProperty("buildingCodeBlockers")]
        public int BuildingCodeBlockers { get; set; }

        [JsonProperty("buildingCodeManual")]
        public int BuildingCodeManual { get; set; }

        [JsonProperty("readinessScore")]
        public int ReadinessScore { get; set; }
    }

    public class AuditResult
    {
        [JsonProperty("meta")]
        public AuditMeta Meta { get; set; } = new AuditMeta();

        [JsonProperty("summary")]
        public AuditSummary Summary { get; set; } = new AuditSummary();

        [JsonProperty("layerStats")]
        public List<LayerStatRow> LayerStats { get; set; } = new List<LayerStatRow>();

        [JsonProperty("seriesStats")]
        public List<SeriesStatRow> SeriesStats { get; set; } = new List<SeriesStatRow>();

        [JsonProperty("issues")]
        public List<AuditIssue> Issues { get; set; } = new List<AuditIssue>();

        [JsonProperty("sheetMatrix")]
        public List<SheetMatrixRow> SheetMatrix { get; set; } = new List<SheetMatrixRow>();

        [JsonProperty("modelWarnings")]
        public List<ModelWarningRow> ModelWarnings { get; set; } = new List<ModelWarningRow>();

        [JsonProperty("regulatory")]
        public List<RegulatoryRow> Regulatory { get; set; } = new List<RegulatoryRow>();

        [JsonProperty("buildingCodeChecks")]
        public List<BuildingCodeCheckRow> BuildingCodeChecks { get; set; } = new List<BuildingCodeCheckRow>();

        [JsonProperty("doorWindowRows")]
        public List<DoorWindowAuditRow> DoorWindowRows { get; set; } = new List<DoorWindowAuditRow>();
    }
}
