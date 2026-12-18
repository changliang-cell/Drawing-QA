using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace DrawingAudit.Models
{
    public class AuditRules
    {
        [JsonProperty("profileName")]
        public string ProfileName { get; set; } = "Custom";

        [JsonProperty("sheetPrefixPattern")]
        public string SheetPrefixPattern { get; set; } = "^AR\\d+";

        [JsonProperty("deprecatedSheetPattern")]
        public string DeprecatedSheetPattern { get; set; } = "^AR\\d+-x";

        [JsonProperty("defaultPlanSeries")]
        public string DefaultPlanSeries { get; set; } = "PLAN";

        [JsonProperty("stairSeries")]
        public string StairSeries { get; set; } = "STAIR";

        [JsonProperty("columnLayoutSeries")]
        public string ColumnLayoutSeries { get; set; } = "COL";

        [JsonProperty("indexScheduleNames")]
        public List<string> IndexScheduleNames { get; set; } = new List<string>();

        [JsonProperty("scheduleSeriesDefaults")]
        public Dictionary<string, string> ScheduleSeriesDefaults { get; set; } = new Dictionary<string, string>();

        [JsonProperty("scheduleSheetDefaults")]
        public Dictionary<string, string> ScheduleSheetDefaults { get; set; } = new Dictionary<string, string>();

        [JsonProperty("expectedTitleblockNames")]
        public List<string> ExpectedTitleblockNames { get; set; } = new List<string>();

        [JsonProperty("projectInfoPlaceholders")]
        public List<string> ProjectInfoPlaceholders { get; set; } = new List<string>();

        [JsonProperty("requiredProjectInfoFields")]
        public List<string> RequiredProjectInfoFields { get; set; } = new List<string>();

        [JsonProperty("warningSeverityRules")]
        public WarningSeverityRules WarningSeverityRules { get; set; } = new WarningSeverityRules();

        [JsonProperty("seriesRules")]
        public Dictionary<string, SeriesRuleConfig> SeriesRules { get; set; } = new Dictionary<string, SeriesRuleConfig>();

        [JsonProperty("dirtyViewTemplatePatterns")]
        public List<string> DirtyViewTemplatePatterns { get; set; } = new List<string>();

        [JsonProperty("namingRules")]
        public NamingRulesConfig NamingRules { get; set; } = new NamingRulesConfig();

        [JsonProperty("doorWindowAuditConfig")]
        public DoorWindowAuditConfig DoorWindowAuditConfig { get; set; } = new DoorWindowAuditConfig();

        [JsonProperty("regulatoryThresholds")]
        public RegulatoryThresholdsConfig RegulatoryThresholds { get; set; } = new RegulatoryThresholdsConfig();

        public static AuditRules LoadFromFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                throw new FileNotFoundException("找不到規則設定檔: " + path, path);
            }
            string raw = File.ReadAllText(path, Encoding.UTF8);
            if (raw.Length > 0 && raw[0] == '\uFEFF')
            {
                raw = raw.Substring(1);
            }
            AuditRules rules = JsonConvert.DeserializeObject<AuditRules>(raw);
            if (rules == null)
            {
                throw new InvalidDataException("規則設定檔解析結果為空: " + path);
            }
            return rules;
        }

        public static Regex ToRegex(string pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern)) return null;
            RegexOptions opts = RegexOptions.Compiled;
            string src = pattern;
            if (src.StartsWith("(?i)", StringComparison.Ordinal))
            {
                opts |= RegexOptions.IgnoreCase;
                src = src.Substring(4);
            }
            return new Regex(src, opts);
        }
    }

    public class WarningSeverityRules
    {
        [JsonProperty("BLOCKER")]
        public List<string> Blocker { get; set; } = new List<string>();

        [JsonProperty("WARNING")]
        public List<string> Warning { get; set; } = new List<string>();

        [JsonProperty("INFO")]
        public List<string> Info { get; set; } = new List<string>();
    }

    public class SeriesRuleConfig
    {
        [JsonProperty("sheetPattern")]
        public string SheetPattern { get; set; } = "";

        [JsonProperty("viewType")]
        public string ViewType { get; set; } = "";

        [JsonProperty("expectedTemplates")]
        public List<string> ExpectedTemplates { get; set; } = new List<string>();

        [JsonProperty("expectedScale")]
        public int? ExpectedScale { get; set; }

        [JsonProperty("allowedScales")]
        public List<int> AllowedScales { get; set; } = new List<int>();

        [JsonProperty("scaleGuidance")]
        public string ScaleGuidance { get; set; } = "";

        [JsonProperty("maxTags")]
        public int? MaxTags { get; set; }

        [JsonProperty("maxViewports")]
        public int? MaxViewports { get; set; }
    }

    public class NamingRulesConfig
    {
        [JsonProperty("punctuationSpacePattern")]
        public string PunctuationSpacePattern { get; set; } = "";

        [JsonProperty("doubleSpacePattern")]
        public string DoubleSpacePattern { get; set; } = "";

        [JsonProperty("buildingTermMismatches")]
        public List<BuildingTermMismatch> BuildingTermMismatches { get; set; } = new List<BuildingTermMismatch>();

        [JsonProperty("multiFloorSeparatorPattern")]
        public string MultiFloorSeparatorPattern { get; set; } = "";
    }

    public class BuildingTermMismatch
    {
        [JsonProperty("sheetTerm")]
        public string SheetTerm { get; set; } = "";

        [JsonProperty("viewMismatchTerm")]
        public string ViewMismatchTerm { get; set; } = "";
    }

    public class DoorWindowAuditConfig
    {
        [JsonProperty("door")]
        public DoorWindowKindConfig Door { get; set; } = new DoorWindowKindConfig();

        [JsonProperty("window")]
        public DoorWindowKindConfig Window { get; set; } = new DoorWindowKindConfig();

        [JsonProperty("issueSeverityMap")]
        public IssueSeverityMapConfig IssueSeverityMap { get; set; } = new IssueSeverityMapConfig();
    }

    public class DoorWindowKindConfig
    {
        [JsonProperty("legendNamesPattern")]
        public string LegendNamesPattern { get; set; } = "";

        [JsonProperty("scheduleName")]
        public string ScheduleName { get; set; } = "";

        [JsonProperty("series")]
        public string Series { get; set; } = "";

        [JsonProperty("defaultSheetRange")]
        public string DefaultSheetRange { get; set; } = "";
    }

    public class IssueSeverityMapConfig
    {
        [JsonProperty("BLOCKER")]
        public List<string> Blocker { get; set; } = new List<string>();

        [JsonProperty("WARNING")]
        public List<string> Warning { get; set; } = new List<string>();
    }

    public class RegulatoryThresholdsConfig
    {
        [JsonProperty("stairMinHeadroomCm")]
        public double StairMinHeadroomCm { get; set; } = 190.0;

        [JsonProperty("stairMaxRiserGeneralCm")]
        public double StairMaxRiserGeneralCm { get; set; } = 18.0;

        [JsonProperty("stairMaxRiserAccessibleCm")]
        public double StairMaxRiserAccessibleCm { get; set; } = 16.0;

        [JsonProperty("stairMinTreadCm")]
        public double StairMinTreadCm { get; set; } = 26.0;

        [JsonProperty("beamMinClearHeightMm")]
        public double BeamMinClearHeightMm { get; set; } = 2100.0;

        [JsonProperty("beamClearHeightLevels")]
        public List<string> BeamClearHeightLevels { get; set; } = new List<string>();

        [JsonProperty("corridorMinWidthMm")]
        public double CorridorMinWidthMm { get; set; } = 1200.0;

        [JsonProperty("smokeExhaustLevels")]
        public List<string> SmokeExhaustLevels { get; set; } = new List<string>();
    }
}
