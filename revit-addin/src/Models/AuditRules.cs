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

        [JsonProperty("buildingCodeConfig")]
        public BuildingCodeConfig BuildingCodeConfig { get; set; } = new BuildingCodeConfig();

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

    public class BuildingCodeConfig
    {
        [JsonProperty("enabled")]
        public bool Enabled { get; set; } = true;

        [JsonProperty("codeEdition")]
        public string CodeEdition { get; set; } = "台灣建築技術規則建築設計施工編";

        [JsonProperty("occupancyProfile")]
        public string OccupancyProfile { get; set; } = "office_commercial";

        [JsonProperty("article33Column")]
        public int Article33Column { get; set; } = 3;

        [JsonProperty("useStrictInternalStairControl")]
        public bool UseStrictInternalStairControl { get; set; } = true;

        [JsonProperty("isUrbanPlanning")]
        public bool IsUrbanPlanning { get; set; } = true;

        [JsonProperty("parkingUsageCategory")]
        public int ParkingUsageCategory { get; set; } = 1;

        [JsonProperty("roomMinClearHeightCm")]
        public double RoomMinClearHeightCm { get; set; } = 210.0;

        [JsonProperty("classroomMinClearHeightCm")]
        public double ClassroomMinClearHeightCm { get; set; } = 300.0;

        [JsonProperty("stairFinishAllowanceCm")]
        public double StairFinishAllowanceCm { get; set; } = 0.0;

        [JsonProperty("stairMinRailingHeightCm")]
        public double StairMinRailingHeightCm { get; set; } = 75.0;

        [JsonProperty("guardrailMinHeightCm")]
        public double GuardrailMinHeightCm { get; set; } = 110.0;

        [JsonProperty("guardrailHighRiseMinHeightCm")]
        public double GuardrailHighRiseMinHeightCm { get; set; } = 120.0;

        [JsonProperty("highRiseFloorElevationM")]
        public double HighRiseFloorElevationM { get; set; } = 27.0;

        [JsonProperty("daylightGeneralRatio")]
        public double DaylightGeneralRatio { get; set; } = 0.125;

        [JsonProperty("daylightClassroomRatio")]
        public double DaylightClassroomRatio { get; set; } = 0.2;

        [JsonProperty("daylightSillCutoffCm")]
        public double DaylightSillCutoffCm { get; set; } = 75.0;

        [JsonProperty("exteriorOpeningMinBoundaryDistM")]
        public double ExteriorOpeningMinBoundaryDistM { get; set; } = 1.0;

        [JsonProperty("exteriorFireSetback1HrM")]
        public double ExteriorFireSetback1HrM { get; set; } = 1.5;

        [JsonProperty("exteriorFireSetbackHalfHrM")]
        public double ExteriorFireSetbackHalfHrM { get; set; } = 3.0;

        [JsonProperty("windowSillSafetyLowRiseCm")]
        public double WindowSillSafetyLowRiseCm { get; set; } = 110.0;

        [JsonProperty("windowSillSafetyHighRiseCm")]
        public double WindowSillSafetyHighRiseCm { get; set; } = 120.0;

        [JsonProperty("checkWindowSillSafety")]
        public bool CheckWindowSillSafety { get; set; } = true;

        [JsonProperty("parkingStandardWidthCm")]
        public double ParkingStandardWidthCm { get; set; } = 250.0;

        [JsonProperty("parkingStandardLengthCm")]
        public double ParkingStandardLengthCm { get; set; } = 550.0;

        [JsonProperty("parkingAccessibleWidthCm")]
        public double ParkingAccessibleWidthCm { get; set; } = 350.0;

        [JsonProperty("parkingAccessibleLengthCm")]
        public double ParkingAccessibleLengthCm { get; set; } = 550.0;

        [JsonProperty("parkingMinClearHeightCm")]
        public double ParkingMinClearHeightCm { get; set; } = 210.0;

        [JsonProperty("parkingLoadingClearHeightCm")]
        public double ParkingLoadingClearHeightCm { get; set; } = 270.0;

        [JsonProperty("parkingBusClearHeightCm")]
        public double ParkingBusClearHeightCm { get; set; } = 380.0;

        [JsonProperty("accessibleParkingMinRatio")]
        public double AccessibleParkingMinRatio { get; set; } = 0.02;

        [JsonProperty("corridorDoubleSidedMinWidthMm")]
        public double CorridorDoubleSidedMinWidthMm { get; set; } = 1600.0;

        [JsonProperty("corridorSingleSidedMinWidthMm")]
        public double CorridorSingleSidedMinWidthMm { get; set; } = 1200.0;

        [JsonProperty("smokeWindowRoomAreaThresholdM2")]
        public double SmokeWindowRoomAreaThresholdM2 { get; set; } = 50.0;

        [JsonProperty("smokeZoneMaxAreaM2")]
        public double SmokeZoneMaxAreaM2 { get; set; } = 500.0;

        [JsonProperty("smokeZoneBandHeightCm")]
        public double SmokeZoneBandHeightCm { get; set; } = 80.0;

        [JsonProperty("smokeWindowMinAreaRatio")]
        public double SmokeWindowMinAreaRatio { get; set; } = 0.02;

        [JsonProperty("windowlessFloorAreaThresholdM2")]
        public double WindowlessFloorAreaThresholdM2 { get; set; } = 1000.0;

        [JsonProperty("windowlessFloorOpeningRatio")]
        public double WindowlessFloorOpeningRatio { get; set; } = 0.0333333;

        [JsonProperty("sanitaryAreaPerPersonM2")]
        public double SanitaryAreaPerPersonM2 { get; set; } = 10.0;

        [JsonProperty("sanitaryMaleRatio")]
        public double SanitaryMaleRatio { get; set; } = 0.5;

        [JsonProperty("accessibleEntranceDoorMinWidthCm")]
        public double AccessibleEntranceDoorMinWidthCm { get; set; } = 90.0;

        [JsonProperty("accessibleInteriorDoorMinWidthCm")]
        public double AccessibleInteriorDoorMinWidthCm { get; set; } = 80.0;

        [JsonProperty("rampMaxSlopeRatio")]
        public double RampMaxSlopeRatio { get; set; } = 0.0833333;

        [JsonProperty("rampMinWidthCm")]
        public double RampMinWidthCm { get; set; } = 90.0;

        [JsonProperty("habitableRoomKeywords")]
        public List<string> HabitableRoomKeywords { get; set; } = new List<string>
        {
            "臥", "客廳", "起居", "餐廳", "辦公", "會議", "教室", "病房", "客房", "大廳",
            "商店", "商場", "賣場", "閱覽", "展示", "書房", "工作室",
            "Office", "Bedroom", "Living", "Classroom", "Meeting"
        };

        [JsonProperty("classroomKeywords")]
        public List<string> ClassroomKeywords { get; set; } = new List<string>
        {
            "教室", "幼兒園", "Classroom"
        };

        [JsonProperty("nonHabitableRoomKeywords")]
        public List<string> NonHabitableRoomKeywords { get; set; } = new List<string>
        {
            "梯", "Stair", "管道", "Shaft", "機房", "電氣", "變電", "水箱", "電梯", "Elevator", "昇降",
            "廁", "浴", "衛", "WC", "Toilet", "儲藏", "倉庫", "Storage", "停車", "車道", "Parking",
            "陽台", "露台", "Balcony", "走廊", "Corridor", "廊", "玄關", "排煙室", "防空", "茶水"
        };

        [JsonProperty("corridorKeywords")]
        public List<string> CorridorKeywords { get; set; } = new List<string>
        {
            "走廊", "Corridor", "廊道", "通道", "廊"
        };

        [JsonProperty("serviceDoorExcludeKeywords")]
        public List<string> ServiceDoorExcludeKeywords { get; set; } = new List<string>
        {
            "管道", "機房", "檢修", "維修", "配電", "弱電", "電氣", "水錶", "消防栓", "Shaft", "MEP", "Access", "Service"
        };

        [JsonProperty("accessibleKeywords")]
        public List<string> AccessibleKeywords { get; set; } = new List<string>
        {
            "無障礙", "行動不便", "Accessible", "ADA"
        };

        [JsonProperty("accessibleDoorKeywords")]
        public List<string> AccessibleDoorKeywords { get; set; } = new List<string>
        {
            "無障礙", "出入口", "大門", "主入口", "梯廳", "安全梯", "逃生", "Accessible", "Entrance"
        };

        [JsonProperty("parkingExcludeAreaKeywords")]
        public List<string> ParkingExcludeAreaKeywords { get; set; } = new List<string>
        {
            "停車", "車道", "防空", "避難", "騎樓", "門廊", "機房", "變電", "水箱", "蓄水", "屋頂突出", "Parking", "Mechanical", "Shelter"
        };

        public BuildingCodeConfig ResolveEffective(string occupancyOverride, RegulatoryThresholdsConfig legacyReg)
        {
            BuildingCodeConfig clone = new BuildingCodeConfig
            {
                Enabled = Enabled,
                CodeEdition = string.IsNullOrWhiteSpace(CodeEdition) ? "台灣建築技術規則建築設計施工編" : CodeEdition,
                OccupancyProfile = string.IsNullOrWhiteSpace(OccupancyProfile) ? "office_commercial" : OccupancyProfile,
                Article33Column = Article33Column,
                UseStrictInternalStairControl = UseStrictInternalStairControl,
                IsUrbanPlanning = IsUrbanPlanning,
                ParkingUsageCategory = ParkingUsageCategory,
                RoomMinClearHeightCm = RoomMinClearHeightCm,
                ClassroomMinClearHeightCm = ClassroomMinClearHeightCm,
                StairFinishAllowanceCm = StairFinishAllowanceCm,
                StairMinRailingHeightCm = StairMinRailingHeightCm,
                GuardrailMinHeightCm = GuardrailMinHeightCm,
                GuardrailHighRiseMinHeightCm = GuardrailHighRiseMinHeightCm,
                HighRiseFloorElevationM = HighRiseFloorElevationM,
                DaylightGeneralRatio = DaylightGeneralRatio,
                DaylightClassroomRatio = DaylightClassroomRatio,
                DaylightSillCutoffCm = DaylightSillCutoffCm,
                ExteriorOpeningMinBoundaryDistM = ExteriorOpeningMinBoundaryDistM,
                ExteriorFireSetback1HrM = ExteriorFireSetback1HrM,
                ExteriorFireSetbackHalfHrM = ExteriorFireSetbackHalfHrM,
                WindowSillSafetyLowRiseCm = WindowSillSafetyLowRiseCm,
                WindowSillSafetyHighRiseCm = WindowSillSafetyHighRiseCm,
                CheckWindowSillSafety = CheckWindowSillSafety,
                ParkingStandardWidthCm = ParkingStandardWidthCm,
                ParkingStandardLengthCm = ParkingStandardLengthCm,
                ParkingAccessibleWidthCm = ParkingAccessibleWidthCm,
                ParkingAccessibleLengthCm = ParkingAccessibleLengthCm,
                ParkingMinClearHeightCm = ParkingMinClearHeightCm,
                ParkingLoadingClearHeightCm = ParkingLoadingClearHeightCm,
                ParkingBusClearHeightCm = ParkingBusClearHeightCm,
                AccessibleParkingMinRatio = AccessibleParkingMinRatio,
                CorridorDoubleSidedMinWidthMm = CorridorDoubleSidedMinWidthMm,
                CorridorSingleSidedMinWidthMm = CorridorSingleSidedMinWidthMm,
                SmokeWindowRoomAreaThresholdM2 = SmokeWindowRoomAreaThresholdM2,
                SmokeZoneMaxAreaM2 = SmokeZoneMaxAreaM2,
                SmokeZoneBandHeightCm = SmokeZoneBandHeightCm,
                SmokeWindowMinAreaRatio = SmokeWindowMinAreaRatio,
                WindowlessFloorAreaThresholdM2 = WindowlessFloorAreaThresholdM2,
                WindowlessFloorOpeningRatio = WindowlessFloorOpeningRatio,
                SanitaryAreaPerPersonM2 = SanitaryAreaPerPersonM2,
                SanitaryMaleRatio = SanitaryMaleRatio,
                AccessibleEntranceDoorMinWidthCm = AccessibleEntranceDoorMinWidthCm,
                AccessibleInteriorDoorMinWidthCm = AccessibleInteriorDoorMinWidthCm,
                RampMaxSlopeRatio = RampMaxSlopeRatio,
                RampMinWidthCm = RampMinWidthCm,
                HabitableRoomKeywords = new List<string>(HabitableRoomKeywords ?? new List<string>()),
                ClassroomKeywords = new List<string>(ClassroomKeywords ?? new List<string>()),
                NonHabitableRoomKeywords = new List<string>(NonHabitableRoomKeywords ?? new List<string>()),
                CorridorKeywords = new List<string>(CorridorKeywords ?? new List<string>()),
                ServiceDoorExcludeKeywords = new List<string>(ServiceDoorExcludeKeywords ?? new List<string>()),
                AccessibleKeywords = new List<string>(AccessibleKeywords ?? new List<string>()),
                AccessibleDoorKeywords = new List<string>(AccessibleDoorKeywords ?? new List<string>()),
                ParkingExcludeAreaKeywords = new List<string>(ParkingExcludeAreaKeywords ?? new List<string>())
            };

            if (legacyReg != null)
            {
                if (legacyReg.BeamMinClearHeightMm > 0 && Math.Abs(clone.ParkingMinClearHeightCm - 210.0) < 0.01)
                {
                    clone.ParkingMinClearHeightCm = legacyReg.BeamMinClearHeightMm / 10.0;
                }
                if (legacyReg.CorridorMinWidthMm > 0 && string.IsNullOrWhiteSpace(occupancyOverride))
                {
                    clone.CorridorSingleSidedMinWidthMm = Math.Max(clone.CorridorSingleSidedMinWidthMm, legacyReg.CorridorMinWidthMm);
                }
            }

            if (!string.IsNullOrWhiteSpace(occupancyOverride))
            {
                string ov = occupancyOverride.Trim().ToLowerInvariant();
                clone.OccupancyProfile = ov;
                switch (ov)
                {
                    case "residential":
                        clone.Article33Column = 3;
                        clone.ParkingUsageCategory = 2;
                        clone.CorridorDoubleSidedMinWidthMm = 1200.0;
                        clone.CorridorSingleSidedMinWidthMm = 900.0;
                        clone.DaylightGeneralRatio = 0.125;
                        clone.CheckWindowSillSafety = true;
                        break;
                    case "office_commercial":
                        clone.Article33Column = 3;
                        clone.ParkingUsageCategory = 1;
                        clone.CorridorDoubleSidedMinWidthMm = 1600.0;
                        clone.CorridorSingleSidedMinWidthMm = 1200.0;
                        clone.SanitaryAreaPerPersonM2 = 10.0;
                        break;
                    case "assembly_mall":
                        clone.Article33Column = 2;
                        clone.ParkingUsageCategory = 1;
                        clone.CorridorDoubleSidedMinWidthMm = 1600.0;
                        clone.CorridorSingleSidedMinWidthMm = 1200.0;
                        clone.SanitaryAreaPerPersonM2 = 3.0;
                        break;
                    case "school":
                        clone.Article33Column = 1;
                        clone.ParkingUsageCategory = 4;
                        clone.CorridorDoubleSidedMinWidthMm = 2400.0;
                        clone.CorridorSingleSidedMinWidthMm = 1800.0;
                        clone.DaylightClassroomRatio = 0.2;
                        clone.ClassroomMinClearHeightCm = 300.0;
                        clone.CheckWindowSillSafety = true;
                        clone.SanitaryAreaPerPersonM2 = 2.0;
                        break;
                    case "hospital":
                        clone.Article33Column = 2;
                        clone.ParkingUsageCategory = 3;
                        clone.CorridorDoubleSidedMinWidthMm = 2400.0;
                        clone.CorridorSingleSidedMinWidthMm = 2100.0;
                        clone.CheckWindowSillSafety = true;
                        clone.SanitaryAreaPerPersonM2 = 10.0;
                        break;
                    case "factory_warehouse":
                        clone.Article33Column = 3;
                        clone.ParkingUsageCategory = 4;
                        clone.CorridorDoubleSidedMinWidthMm = 1600.0;
                        clone.CorridorSingleSidedMinWidthMm = 1200.0;
                        clone.SanitaryAreaPerPersonM2 = 10.0;
                        break;
                }
            }

            return clone;
        }

        public static string GetOccupancyDisplayName(string profileKey)
        {
            switch ((profileKey ?? "").Trim().ToLowerInvariant())
            {
                case "residential": return "住宅・集合住宅 (H-2)";
                case "office_commercial": return "辦公・旅館 (G-2/B-4)";
                case "assembly_mall": return "商場・集會 (B-2/A-1)";
                case "school": return "學校教室 (D-3)";
                case "hospital": return "醫院病房 (F-1)";
                case "factory_warehouse": return "工廠・倉儲 (C-1)";
                default: return string.IsNullOrWhiteSpace(profileKey) ? "辦公・旅館 (預設)" : profileKey;
            }
        }

        public void GetArticle33Thresholds(out double minWidthCm, out double maxRiserCm, out double minTreadCm, out double maxRunRiseCm)
        {
            switch (Article33Column)
            {
                case 1:
                    minWidthCm = 140.0;
                    maxRiserCm = 16.0;
                    minTreadCm = 26.0;
                    maxRunRiseCm = 300.0;
                    break;
                case 2:
                    minWidthCm = 140.0;
                    maxRiserCm = 18.0;
                    minTreadCm = 26.0;
                    maxRunRiseCm = 300.0;
                    break;
                case 4:
                    minWidthCm = 75.0;
                    maxRiserCm = 20.0;
                    minTreadCm = 21.0;
                    maxRunRiseCm = 400.0;
                    break;
                default:
                    minWidthCm = 120.0;
                    maxRiserCm = UseStrictInternalStairControl ? 18.0 : 20.0;
                    minTreadCm = UseStrictInternalStairControl ? 26.0 : 24.0;
                    maxRunRiseCm = 400.0;
                    break;
            }
        }
    }
}
