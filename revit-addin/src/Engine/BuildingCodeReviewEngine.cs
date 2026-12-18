using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using DrawingAudit.Models;

namespace DrawingAudit.Engine
{
    internal static class BuildingCodeReviewEngine
    {
        private const string LAYER_L5 = "L5_建築技術規則檢討";

        private sealed class OpeningRecord
        {
            public FamilyInstance Instance { get; set; }
            public long Id { get; set; }
            public long HostWallId { get; set; }
            public long LevelId { get; set; }
            public double LevelElevM { get; set; }
            public bool IsExteriorWall { get; set; }
            public bool IsGlassOrWindow { get; set; }
            public string TypeAndFamilyName { get; set; } = "";
            public double WidthCm { get; set; }
            public double HeightCm { get; set; }
            public double SillCm { get; set; }
            public XYZ CenterPoint { get; set; }
        }

        private delegate void RecordCodeCheckFn(
            string article,
            string category,
            string title,
            string status,
            int checkedCount,
            int failCount,
            string threshold,
            string summary,
            string detail,
            IEnumerable<long> sampleIds = null,
            IEnumerable<string> sampleLocations = null);

        private sealed class ModelContext
        {
            public Document Doc { get; set; }
            public SpatialLocationResolver Spatial { get; set; }
            public AuditRules Rules { get; set; }
            public RegulatoryThresholdsConfig LegacyReg { get; set; }
            public BuildingCodeConfig Cfg { get; set; }
            public bool Run3DRaycast { get; set; }
            public View3D RaycastView3D { get; set; }
            public List<Level> Levels { get; set; }
            public Dictionary<long, Level> LevelById { get; set; }
            public List<Room> PlacedRooms { get; set; }
            public List<OpeningRecord> Windows { get; set; }
            public List<OpeningRecord> Doors { get; set; }
            public Dictionary<long, List<OpeningRecord>> OpeningsByWallId { get; set; }
            public Dictionary<long, Wall> WallsById { get; set; }
            public List<Stairs> StairsList { get; set; }
            public List<Railing> Railings { get; set; }
            public List<RevitLinkInstance> LoadedLinks { get; set; }
        }

        public static void Evaluate(
            Document doc,
            AuditRules rules,
            AuditRunOptions opts,
            ref int regFailures,
            AuditResult result,
            List<ModuleStatusRow> moduleStatus,
            FourLayerAuditEngine.IssueSink sink,
            SpatialLocationResolver spatial = null)
        {
            BuildingCodeConfig cfg = (rules.BuildingCodeConfig ?? new BuildingCodeConfig())
                .ResolveEffective(opts.OccupancyOverride, rules.RegulatoryThresholds);

            result.Meta.OccupancyProfile = BuildingCodeConfig.GetOccupancyDisplayName(cfg.OccupancyProfile);

            if (!cfg.Enabled && string.IsNullOrWhiteSpace(opts.OccupancyOverride))
            {
                moduleStatus.Add(new ModuleStatusRow { Module = "Layer5_BuildingCodeReview", Status = "SKIPPED", Note = "規則檔設定 buildingCodeConfig.enabled=false" });
                return;
            }

            bool run3d = opts.Run3DRaycastChecks && opts.RunStairHeadroomCheck;
            ModelContext ctx = BuildContext(doc, rules, cfg, run3d, spatial ?? new SpatialLocationResolver(doc));
            moduleStatus.Add(new ModuleStatusRow
            {
                Module = "Layer5_BuildingCodeReview",
                Status = "RAN",
                Note = "用途類組：" + result.Meta.OccupancyProfile + "（共 11 項建築技術規則模組）"
            });

            void RecordCheck(
                string article,
                string category,
                string title,
                string status,
                int checkedCount,
                int failCount,
                string threshold,
                string summary,
                string detail,
                IEnumerable<long> sampleIds = null,
                IEnumerable<string> explicitSampleLocations = null)
            {
                List<long> ids = sampleIds != null ? sampleIds.Where(x => x > 0).Distinct().Take(12).ToList() : new List<long>();
                List<string> locs = explicitSampleLocations != null
                    ? explicitSampleLocations.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().Take(8).ToList()
                    : new List<string>();
                if (locs.Count == 0 && ids.Count > 0 && ctx.Spatial != null)
                {
                    locs = ctx.Spatial.DescribeSampleElements(ids, 6);
                }

                result.BuildingCodeChecks.Add(new BuildingCodeCheckRow
                {
                    Article = article,
                    Category = category,
                    Title = title,
                    Status = status,
                    CheckedCount = checkedCount,
                    FailCount = failCount,
                    Threshold = threshold,
                    Summary = summary,
                    Detail = detail,
                    SampleElementIds = ids,
                    SampleLocations = locs
                });
                result.Regulatory.Add(new RegulatoryRow
                {
                    Title = article + " " + title,
                    Status = status,
                    Summary = summary,
                    Detail = string.IsNullOrEmpty(detail) ? ("基準：" + threshold) : (detail + "（基準：" + threshold + "）")
                });
            }

            int localRegFails = 0;
            RunSafe("§32_居室淨高", moduleStatus, () => CheckRoomClearHeights(ctx, ref localRegFails, RecordCheck, sink));
            RunSafe("§33_34_樓梯尺度與平台", moduleStatus, () => CheckStairGeometryAndLandings(ctx, ref localRegFails, RecordCheck, sink));
            RunSafe("§35_樓梯垂直淨高3D", moduleStatus, () => CheckStairHeadroom3D(ctx, ref localRegFails, RecordCheck, sink));
            RunSafe("§36_樓梯扶手高度", moduleStatus, () => CheckStairRailings(ctx, ref localRegFails, RecordCheck, sink));
            RunSafe("§37_衛生設備數量", moduleStatus, () => CheckSanitaryFixtures(ctx, ref localRegFails, RecordCheck, sink));
            RunSafe("§38_防墜欄杆高度", moduleStatus, () => CheckGuardrailHeights(ctx, ref localRegFails, RecordCheck, sink));
            RunSafe("§40_42_居室自然採光", moduleStatus, () => CheckDaylightArea(ctx, ref localRegFails, RecordCheck, sink));
            RunSafe("§45_110_外牆開口與防火間隔", moduleStatus, () => CheckExteriorOpeningsAndSetbacks(ctx, ref localRegFails, RecordCheck, sink));
            RunSafe("§59_62_167_停車空間檢討", moduleStatus, () => CheckParkingCompliance(ctx, ref localRegFails, RecordCheck, sink));
            RunSafe("§62_梁下淨高3D", moduleStatus, () => CheckBeamClearHeight3D(ctx, ref localRegFails, RecordCheck, sink));
            RunSafe("§92_95_走廊淨寬與直通梯", moduleStatus, () => CheckCorridorAndEgressStairs(ctx, ref localRegFails, RecordCheck, sink));
            RunSafe("§100_101_排煙與無開口樓層", moduleStatus, () => CheckSmokeAndFloorOpenings(ctx, ref localRegFails, RecordCheck, sink));
            RunSafe("§167_無障礙門寬與坡道", moduleStatus, () => CheckAccessibleDoorsAndRamps(ctx, ref localRegFails, RecordCheck, sink));
            regFailures += localRegFails;
        }

        private static void RunSafe(string modName, List<ModuleStatusRow> moduleStatus, Action act)
        {
            try
            {
                act();
            }
            catch (Exception ex)
            {
                moduleStatus.Add(new ModuleStatusRow { Module = "L5_" + modName, Status = "SKIPPED", Note = "模組保護略過：" + ex.Message });
            }
        }

        private static ModelContext BuildContext(Document doc, AuditRules rules, BuildingCodeConfig cfg, bool run3d, SpatialLocationResolver spatial)
        {
            List<Level> levels = new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.Elevation)
                .ToList();
            Dictionary<long, Level> levelById = levels.ToDictionary(l => l.Id.GetIdVal(), l => l);

            List<Room> rooms = new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_Rooms)
                .WhereElementIsNotElementType()
                .OfType<Room>()
                .Where(r => r != null && r.Location != null && r.Area > 1e-6)
                .ToList();

            Dictionary<long, Wall> wallsById = new FilteredElementCollector(doc)
                .OfClass(typeof(Wall))
                .Cast<Wall>()
                .ToDictionary(w => w.Id.GetIdVal(), w => w);

            Dictionary<long, List<OpeningRecord>> openingsByWall = new Dictionary<long, List<OpeningRecord>>();
            List<OpeningRecord> windows = CollectOpenings(doc, BuiltInCategory.OST_Windows, true, wallsById, levelById, openingsByWall);
            List<OpeningRecord> doors = CollectOpenings(doc, BuiltInCategory.OST_Doors, false, wallsById, levelById, openingsByWall);

            List<Stairs> stairs = new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_Stairs)
                .WhereElementIsNotElementType()
                .OfType<Stairs>()
                .ToList();

            List<Railing> railings = new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_StairsRailing)
                .WhereElementIsNotElementType()
                .OfType<Railing>()
                .ToList();

            List<RevitLinkInstance> links = new FilteredElementCollector(doc)
                .OfClass(typeof(RevitLinkInstance))
                .Cast<RevitLinkInstance>()
                .Where(l =>
                {
                    RevitLinkType lt = doc.GetElement(l.GetTypeId()) as RevitLinkType;
                    return lt != null && lt.GetLinkedFileStatus() == LinkedFileStatus.Loaded;
                })
                .ToList();

            View3D v3d = null;
            if (run3d)
            {
                v3d = new FilteredElementCollector(doc)
                    .OfClass(typeof(View3D))
                    .Cast<View3D>()
                    .FirstOrDefault(v => v != null && !v.IsTemplate && !v.IsPerspective);
            }

            return new ModelContext
            {
                Doc = doc,
                Spatial = spatial,
                Rules = rules,
                LegacyReg = rules.RegulatoryThresholds ?? new RegulatoryThresholdsConfig(),
                Cfg = cfg,
                Run3DRaycast = run3d,
                RaycastView3D = v3d,
                Levels = levels,
                LevelById = levelById,
                PlacedRooms = rooms,
                Windows = windows,
                Doors = doors,
                OpeningsByWallId = openingsByWall,
                WallsById = wallsById,
                StairsList = stairs,
                Railings = railings,
                LoadedLinks = links
            };
        }

        private static List<OpeningRecord> CollectOpenings(
            Document doc,
            BuiltInCategory cat,
            bool isWindow,
            Dictionary<long, Wall> wallsById,
            Dictionary<long, Level> levelById,
            Dictionary<long, List<OpeningRecord>> byWall)
        {
            List<OpeningRecord> list = new List<OpeningRecord>();
            IEnumerable<FamilyInstance> elems = new FilteredElementCollector(doc)
                .OfCategory(cat)
                .WhereElementIsNotElementType()
                .OfType<FamilyInstance>();

            foreach (FamilyInstance fi in elems)
            {
                long id = fi.Id.GetIdVal();
                long wallId = fi.Host != null ? fi.Host.Id.GetIdVal() : 0;
                bool isExt = false;
                if (wallId > 0 && wallsById.TryGetValue(wallId, out Wall hostWall) && hostWall.WallType != null)
                {
                    isExt = hostWall.WallType.Function == WallFunction.Exterior;
                }
                if (!isExt && ((fi.FromRoom == null) != (fi.ToRoom == null)))
                {
                    isExt = true;
                }

                long lvlId = fi.LevelId != null ? fi.LevelId.GetIdVal() : 0;
                double elevM = levelById.TryGetValue(lvlId, out Level lvl) ? RevitCompat.FeetToMeters(lvl.Elevation) : 0.0;

                ElementType sym = doc.GetElement(fi.GetTypeId()) as ElementType;
                string famName = sym != null ? (sym.FamilyName ?? "") : "";
                string typeName = sym != null ? (sym.Name ?? "") : (fi.Name ?? "");
                string combined = (famName + " " + typeName).Trim();

                double wCm = ReadLengthCm(fi, sym, isWindow
                    ? new[] { BuiltInParameter.WINDOW_WIDTH, BuiltInParameter.FAMILY_WIDTH_PARAM, BuiltInParameter.GENERIC_WIDTH }
                    : new[] { BuiltInParameter.DOOR_WIDTH, BuiltInParameter.FAMILY_WIDTH_PARAM, BuiltInParameter.GENERIC_WIDTH },
                    new[] { "寬", "寬度", "Width", "淨寬" });

                double hCm = ReadLengthCm(fi, sym, isWindow
                    ? new[] { BuiltInParameter.WINDOW_HEIGHT, BuiltInParameter.FAMILY_HEIGHT_PARAM, BuiltInParameter.GENERIC_HEIGHT }
                    : new[] { BuiltInParameter.DOOR_HEIGHT, BuiltInParameter.FAMILY_HEIGHT_PARAM, BuiltInParameter.GENERIC_HEIGHT },
                    new[] { "高", "高度", "Height", "淨高" });

                double sillCm = 0.0;
                Parameter sillP = fi.get_Parameter(BuiltInParameter.INSTANCE_SILL_HEIGHT_PARAM);
                if (sillP != null && sillP.StorageType == StorageType.Double)
                {
                    sillCm = RevitCompat.FeetToCm(sillP.AsDouble());
                }

                XYZ pt = null;
                if (fi.Location is LocationPoint lp) pt = lp.Point;
                else
                {
                    BoundingBoxXYZ bb = fi.get_BoundingBox(null);
                    if (bb != null) pt = 0.5 * (bb.Min + bb.Max);
                }

                bool isGlass = isWindow || MatchesAny(combined, new[] { "玻璃", "落地", "鋁門", "Glass", "Sliding", "陽台" });

                OpeningRecord rec = new OpeningRecord
                {
                    Instance = fi,
                    Id = id,
                    HostWallId = wallId,
                    LevelId = lvlId,
                    LevelElevM = elevM,
                    IsExteriorWall = isExt,
                    IsGlassOrWindow = isGlass,
                    TypeAndFamilyName = combined,
                    WidthCm = wCm,
                    HeightCm = hCm,
                    SillCm = sillCm,
                    CenterPoint = pt
                };
                list.Add(rec);

                if (wallId > 0)
                {
                    if (!byWall.TryGetValue(wallId, out List<OpeningRecord> wl))
                    {
                        wl = new List<OpeningRecord>();
                        byWall[wallId] = wl;
                    }
                    wl.Add(rec);
                }
            }
            return list;
        }

        private static bool MatchesAny(string text, IEnumerable<string> keywords)
        {
            if (string.IsNullOrWhiteSpace(text) || keywords == null) return false;
            foreach (string kw in keywords)
            {
                if (string.IsNullOrWhiteSpace(kw)) continue;
                if (text.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private static string GetRoomLabel(Room r)
        {
            return ((r.Number ?? "") + " " + (r.Name ?? "")).Trim();
        }

        private static string GetLevelName(ModelContext ctx, long levelId)
        {
            return ctx.LevelById.TryGetValue(levelId, out Level l) ? l.Name : "";
        }

        private static double ReadLengthCm(Element inst, Element sym, BuiltInParameter[] bips, string[] customNames)
        {
            foreach (BuiltInParameter bip in bips)
            {
                Parameter p = inst != null ? inst.get_Parameter(bip) : null;
                if (p != null && p.StorageType == StorageType.Double)
                {
                    double val = RevitCompat.FeetToCm(p.AsDouble());
                    if (val > 0.1) return val;
                }
                Parameter sp = sym != null ? sym.get_Parameter(bip) : null;
                if (sp != null && sp.StorageType == StorageType.Double)
                {
                    double val = RevitCompat.FeetToCm(sp.AsDouble());
                    if (val > 0.1) return val;
                }
            }
            foreach (string name in customNames)
            {
                Parameter p = inst != null ? inst.LookupParameter(name) : null;
                if (p != null && p.StorageType == StorageType.Double)
                {
                    double val = RevitCompat.FeetToCm(p.AsDouble());
                    if (val > 0.1) return val;
                }
                Parameter sp = sym != null ? sym.LookupParameter(name) : null;
                if (sp != null && sp.StorageType == StorageType.Double)
                {
                    double val = RevitCompat.FeetToCm(sp.AsDouble());
                    if (val > 0.1) return val;
                }
            }
            return 0.0;
        }

        private static string ReadStringParam(Element inst, Element sym, string[] names)
        {
            foreach (string n in names)
            {
                Parameter p = inst != null ? inst.LookupParameter(n) : null;
                if (p != null && p.StorageType == StorageType.String && !string.IsNullOrWhiteSpace(p.AsString()))
                    return p.AsString().Trim();
                Parameter sp = sym != null ? sym.LookupParameter(n) : null;
                if (sp != null && sp.StorageType == StorageType.String && !string.IsNullOrWhiteSpace(sp.AsString()))
                    return sp.AsString().Trim();
            }
            return "";
        }

        private static double GetRoomParamHeightCm(ModelContext ctx, Room r)
        {
            double baseElev = ctx.LevelById.TryGetValue(r.LevelId.GetIdVal(), out Level bl) ? bl.Elevation : 0.0;
            double baseOff = r.BaseOffset;
            double upperElev = baseElev;
            if (r.UpperLimit != null)
            {
                upperElev = r.UpperLimit.Elevation;
            }
            else
            {
                Parameter upParam = r.get_Parameter(BuiltInParameter.ROOM_UPPER_LEVEL);
                if (upParam != null && upParam.StorageType == StorageType.ElementId &&
                    ctx.LevelById.TryGetValue(upParam.AsElementId().GetIdVal(), out Level ul))
                {
                    upperElev = ul.Elevation;
                }
                else if (r.UnboundedHeight > 0.5)
                {
                    return RevitCompat.FeetToCm(r.UnboundedHeight);
                }
            }
            double hFt = (upperElev - baseElev) + r.LimitOffset - baseOff;
            return hFt > 0.1 ? RevitCompat.FeetToCm(hFt) : 0.0;
        }

        private static double GetElementElevationMeters(ModelContext ctx, Element e)
        {
            if (e.LevelId != null && ctx.LevelById.TryGetValue(e.LevelId.GetIdVal(), out Level lvl))
                return RevitCompat.FeetToMeters(lvl.Elevation);
            BoundingBoxXYZ bb = e.get_BoundingBox(null);
            return bb != null ? RevitCompat.FeetToMeters(bb.Min.Z) : 0.0;
        }

        private static double GetRailingHeightCm(Document doc, Railing r)
        {
            RailingType rt = doc.GetElement(r.GetTypeId()) as RailingType;
            if (rt != null && rt.TopRailHeight > 0.01)
                return RevitCompat.FeetToCm(rt.TopRailHeight);
            return ReadLengthCm(r, rt, new[] { BuiltInParameter.STAIRS_RAILING_HEIGHT }, new[] { "扶手高度", "欄杆高度", "Height" });
        }

        // =========================================================================
        // 1. §32 居室淨高檢討
        // =========================================================================
        private static void CheckRoomClearHeights(
            ModelContext ctx,
            ref int regFailures,
            RecordCodeCheckFn record,
            FourLayerAuditEngine.IssueSink sink)
        {
            List<Room> habitable = ctx.PlacedRooms
                .Where(r => !MatchesAny(r.Name, ctx.Cfg.NonHabitableRoomKeywords))
                .ToList();

            if (habitable.Count == 0)
            {
                record("建技規 §32", "居室空間", "居室最小淨高", "MANUAL", 0, 0,
                    string.Format(CultureInfo.InvariantCulture, "一般居室 ≥ {0:0} cm／教室 ≥ {1:0} cm", ctx.Cfg.RoomMinClearHeightCm, ctx.Cfg.ClassroomMinClearHeightCm),
                    "模型未檢出可判定之居室 Room，請補建房間後重檢",
                    "確認平面已完成 Room 放置與命名。", null);
                return;
            }

            ReferenceIntersector intersector = null;
            if (ctx.Run3DRaycast && ctx.RaycastView3D != null)
            {
                ElementMulticategoryFilter cf = new ElementMulticategoryFilter(new[]
                {
                    BuiltInCategory.OST_Ceilings,
                    BuiltInCategory.OST_Floors,
                    BuiltInCategory.OST_StructuralFraming
                });
                intersector = new ReferenceIntersector(cf, FindReferenceTarget.Element, ctx.RaycastView3D)
                {
                    FindReferencesInRevitLinks = true
                };
            }

            int fails = 0;
            int blockers = 0;
            int rayHits = 0;
            List<long> failIds = new List<long>();
            string defaultSeries = string.IsNullOrWhiteSpace(ctx.Rules.DefaultPlanSeries) ? "PLAN" : ctx.Rules.DefaultPlanSeries;

            foreach (Room r in habitable.Take(350))
            {
                long rid = r.Id.GetIdVal();
                string rLabel = GetRoomLabel(r);
                string lvlName = GetLevelName(ctx, r.LevelId.GetIdVal());
                bool isClass = MatchesAny(r.Name, ctx.Cfg.ClassroomKeywords);
                double reqCm = isClass ? ctx.Cfg.ClassroomMinClearHeightCm : ctx.Cfg.RoomMinClearHeightCm;

                double measuredCm = 0.0;
                string sourceNote = "Room上限參數";
                if (intersector != null)
                {
                    BoundingBoxXYZ bb = r.get_BoundingBox(null);
                    if (bb != null)
                    {
                        double baseZ = (ctx.LevelById.TryGetValue(r.LevelId.GetIdVal(), out Level bl) ? bl.Elevation : bb.Min.Z) + r.BaseOffset;
                        XYZ pt = new XYZ(0.5 * (bb.Min.X + bb.Max.X), 0.5 * (bb.Min.Y + bb.Max.Y), baseZ + 0.5);
                        IList<ReferenceWithContext> refs = intersector.Find(pt, XYZ.BasisZ);
                        if (refs != null)
                        {
                            foreach (ReferenceWithContext rc in refs)
                            {
                                double distCm = RevitCompat.FeetToCm(rc.Proximity + 0.5);
                                if (distCm > 50.0 && distCm < 1200.0)
                                {
                                    measuredCm = distCm;
                                    sourceNote = "3D射線(天花/樓板/梁底)";
                                    rayHits++;
                                    break;
                                }
                            }
                        }
                    }
                }
                if (measuredCm <= 0.1)
                {
                    measuredCm = GetRoomParamHeightCm(ctx, r);
                }

                if (measuredCm > 1.0 && measuredCm < reqCm - 0.5)
                {
                    fails++;
                    failIds.Add(rid);
                    string sev = measuredCm < 190.0 ? "BLOCKER" : "WARNING";
                    if (sev == "BLOCKER") blockers++;
                    sink.Add(sev, LAYER_L5, "CODE-32-ROOM-HEIGHT", defaultSeries,
                        string.Format(CultureInfo.InvariantCulture, "[§32] 居室淨高不足 {0:0.#} cm（實測 {1:F1} cm）：{2} {3}", reqCm, measuredCm, lvlName, rLabel),
                        "量測來源：" + sourceNote,
                        "調整天花板高程、梁底高程或 Room 上限參數，確認居室淨高符合建技規 §32。",
                        elementIds: new[] { rid });
                }
            }

            if (fails > 0) regFailures++;
            string status = blockers > 0 ? "BLOCKER" : (fails > 0 ? "WARNING" : "PASS");
            record("建技規 §32", "居室空間", "居室最小淨高", status, habitable.Count, fails,
                string.Format(CultureInfo.InvariantCulture, "一般居室 ≥ {0:0} cm／教室 ≥ {1:0} cm", ctx.Cfg.RoomMinClearHeightCm, ctx.Cfg.ClassroomMinClearHeightCm),
                fails > 0 ? ("檢討 " + habitable.Count + " 間居室，" + fails + " 間淨高不足") : ("檢討 " + habitable.Count + " 間居室，全數合格"),
                intersector != null ? ("含 3D 射線命中 " + rayHits + " 間；其餘採 Room 參數") : "採 Room 上限參數檢討",
                failIds);
        }

        // =========================================================================
        // 2. §33 / §34 樓梯淨寬、級高級深、平台高差與無障礙比例
        // =========================================================================
        private static void CheckStairGeometryAndLandings(
            ModelContext ctx,
            ref int regFailures,
            RecordCodeCheckFn record,
            FourLayerAuditEngine.IssueSink sink)
        {
            string stairSeries = string.IsNullOrWhiteSpace(ctx.Rules.StairSeries) ? "STAIR" : ctx.Rules.StairSeries;
            ctx.Cfg.GetArticle33Thresholds(out double colWidthCm, out double colMaxRiserCm, out double colMinTreadCm, out double colMaxRiseCm);

            if (ctx.StairsList.Count == 0)
            {
                record("建技規 §33·§34", "垂直交通", "樓梯寬度、級高級深與平台", "MANUAL", 0, 0,
                    string.Format(CultureInfo.InvariantCulture, "第{0}類 寬≥{1:0}／R≤{2:0}／T≥{3:0}／梯高≤{4:0} cm", ctx.Cfg.Article33Column, colWidthCm, colMaxRiserCm, colMinTreadCm, colMaxRiseCm),
                    "模型未檢出原生 Stairs 元素",
                    "若樓梯以連結模型或樓板建置，請人工核對平面與剖面詳圖。", null);
                return;
            }

            int fails = 0;
            List<long> failIds = new List<long>();

            foreach (Stairs st in ctx.StairsList)
            {
                long stId = st.Id.GetIdVal();
                Element stType = ctx.Doc.GetElement(st.GetTypeId());
                Parameter tmP = stType != null ? stType.get_Parameter(BuiltInParameter.ALL_MODEL_TYPE_MARK) : null;
                string typeMark = tmP != null ? (tmP.AsString() ?? "") : "";
                string stName = ((stType != null ? stType.Name : st.Name) + " " + typeMark).Trim();
                bool isAcc = MatchesAny(stName, ctx.Cfg.AccessibleKeywords);

                double maxRiserCm = isAcc
                    ? (ctx.LegacyReg.StairMaxRiserAccessibleCm > 0 ? ctx.LegacyReg.StairMaxRiserAccessibleCm : 16.0)
                    : colMaxRiserCm;
                double minTreadCm = Math.Max(isAcc ? 26.0 : colMinTreadCm, ctx.LegacyReg.StairMinTreadCm > 0 && isAcc ? ctx.LegacyReg.StairMinTreadCm : 0);

                double riserCm = RevitCompat.FeetToCm(st.ActualRiserHeight);
                double treadCm = RevitCompat.FeetToCm(st.ActualTreadDepth);

                if (riserCm > 0.05 && riserCm > maxRiserCm + 0.05)
                {
                    fails++;
                    failIds.Add(stId);
                    sink.Add("WARNING", LAYER_L5, "CODE-33-STAIR-RISER", stairSeries,
                        string.Format(CultureInfo.InvariantCulture, "[§33] 樓梯級高超出 {0:0.#} cm（實測 {1:F1} cm）：{2}", maxRiserCm, riserCm, stName),
                        string.Format(CultureInfo.InvariantCulture, "級深={0:F1} cm（{1}）", treadCm, isAcc ? "無障礙" : "一般/第" + ctx.Cfg.Article33Column + "類"),
                        "增加梯階數或調整樓層高差以符合建技規 §33。",
                        elementIds: new[] { stId });
                }

                if (treadCm > 0.05 && treadCm < minTreadCm - 0.05)
                {
                    fails++;
                    failIds.Add(stId);
                    sink.Add("WARNING", LAYER_L5, "CODE-33-STAIR-TREAD", stairSeries,
                        string.Format(CultureInfo.InvariantCulture, "[§33] 樓梯級深小於 {0:0.#} cm（實測 {1:F1} cm）：{2}", minTreadCm, treadCm, stName),
                        string.Format(CultureInfo.InvariantCulture, "級高={0:F1} cm（{1}）", riserCm, isAcc ? "無障礙" : "一般/第" + ctx.Cfg.Article33Column + "類"),
                        "調整級深參數或重新設計梯段長度。",
                        elementIds: new[] { stId });
                }

                if (isAcc && riserCm > 0.1 && treadCm > 0.1)
                {
                    double ratio2RT = 2.0 * riserCm + treadCm;
                    if (ratio2RT < 55.0 - 0.1 || ratio2RT > 65.0 + 0.1)
                    {
                        fails++;
                        failIds.Add(stId);
                        sink.Add("WARNING", LAYER_L5, "CODE-33-STAIR-RATIO", stairSeries,
                            string.Format(CultureInfo.InvariantCulture, "[無障礙 302] 無障礙樓梯 2R+T={0:F1} cm 超出 55~65 cm 舒適範圍：{1}", ratio2RT, stName),
                            string.Format(CultureInfo.InvariantCulture, "R={0:F1} cm, T={1:F1} cm", riserCm, treadCm),
                            "微調級高與級深使 55 ≤ 2R+T ≤ 65 cm。",
                            elementIds: new[] { stId });
                    }
                }

                foreach (ElementId rId in st.GetStairsRuns())
                {
                    StairsRun run = ctx.Doc.GetElement(rId) as StairsRun;
                    if (run == null) continue;
                    long runId = run.Id.GetIdVal();
                    double actualWidthCm = RevitCompat.FeetToCm(run.ActualRunWidth);
                    if (actualWidthCm > 1.0 && actualWidthCm < colWidthCm - 0.5)
                    {
                        fails++;
                        failIds.Add(stId);
                        sink.Add("WARNING", LAYER_L5, "CODE-33-STAIR-WIDTH", stairSeries,
                            string.Format(CultureInfo.InvariantCulture, "[§33] 梯段實測寬度不足 {0:0} cm（ActualRunWidth={1:F1} cm）：{2}", colWidthCm, actualWidthCm, stName),
                            "依梯段實際寬度 (ActualRunWidth) 檢討，非類型最小寬度",
                            "加寬梯段或確認該樓梯適用第33條欄別。",
                            elementIds: new[] { stId, runId });
                    }

                    double runRiseCm = RevitCompat.FeetToCm(Math.Abs(run.TopElevation - run.BaseElevation));
                    if (runRiseCm > colMaxRiseCm + 1.0)
                    {
                        fails++;
                        failIds.Add(stId);
                        sink.Add("WARNING", LAYER_L5, "CODE-34-STAIR-RUN-RISE", stairSeries,
                            string.Format(CultureInfo.InvariantCulture, "[§34] 單段直行梯高度超過 {0:0} cm（實測 {1:F1} cm）未設轉折平台：{2}", colMaxRiseCm, runRiseCm, stName),
                            "單梯段高差未在規定高度內設置中間轉折平台",
                            "於高度每達 " + colMaxRiseCm + " cm 內增設中間平台。",
                            elementIds: new[] { stId, runId });
                    }
                }
            }

            if (fails > 0) regFailures++;
            record("建技規 §33·§34", "垂直交通", "樓梯寬度、級高級深與平台", fails > 0 ? "WARNING" : "PASS",
                ctx.StairsList.Count, fails,
                string.Format(CultureInfo.InvariantCulture, "第{0}類 寬≥{1:0}／R≤{2:0}／T≥{3:0}／梯高≤{4:0} cm", ctx.Cfg.Article33Column, colWidthCm, colMaxRiserCm, colMinTreadCm, colMaxRiseCm),
                fails > 0 ? ("查核 " + ctx.StairsList.Count + " 座樓梯，檢出 " + fails + " 項尺度或平台異常") : ("查核 " + ctx.StairsList.Count + " 座樓梯，尺度與平台全數合格"),
                "含無障礙樓梯 2R+T 與 StairsRun.ActualRunWidth 實寬驗證。",
                failIds);
        }

        // =========================================================================
        // 3. §35 樓梯垂直淨高 3D 射線預檢
        // =========================================================================
        private static void CheckStairHeadroom3D(
            ModelContext ctx,
            ref int regFailures,
            RecordCodeCheckFn record,
            FourLayerAuditEngine.IssueSink sink)
        {
            double limitCm = ctx.LegacyReg.StairMinHeadroomCm > 0 ? ctx.LegacyReg.StairMinHeadroomCm : 190.0;
            string stairSeries = string.IsNullOrWhiteSpace(ctx.Rules.StairSeries) ? "STAIR" : ctx.Rules.StairSeries;

            if (ctx.StairsList.Count == 0)
            {
                record("建技規 §35", "垂直交通", "樓梯垂直淨高 (3D 射線)", "MANUAL", 0, 0,
                    string.Format(CultureInfo.InvariantCulture, "≥ {0:0} cm（扣裝修 {1:0.#} cm）", limitCm, ctx.Cfg.StairFinishAllowanceCm),
                    "模型無原生 Stairs 元素可施作 3D 射線", "", null);
                return;
            }
            if (!ctx.Run3DRaycast || ctx.RaycastView3D == null)
            {
                record("建技規 §35", "垂直交通", "樓梯垂直淨高 (3D 射線)", "MANUAL", 0, 0,
                    string.Format(CultureInfo.InvariantCulture, "≥ {0:0} cm", limitCm),
                    ctx.Run3DRaycast ? "模型缺少正交 3D 視圖，無法執行射線淨高檢查" : "使用者取消勾選 3D 射線檢查",
                    "建立非透視正交 3D 視圖或勾選「3D 射線淨高」後重檢。", null);
                return;
            }

            ElementMulticategoryFilter catFilter = new ElementMulticategoryFilter(new[]
            {
                BuiltInCategory.OST_StructuralFraming,
                BuiltInCategory.OST_Floors,
                BuiltInCategory.OST_Stairs,
                BuiltInCategory.OST_Ceilings
            });
            ReferenceIntersector intersector = new ReferenceIntersector(catFilter, FindReferenceTarget.Element, ctx.RaycastView3D)
            {
                FindReferencesInRevitLinks = true
            };

            HashSet<long> railingIds = new HashSet<long>(ctx.Railings.Select(x => x.Id.GetIdVal()));
            int runsSampled = 0;
            int fails = 0;
            List<long> failIds = new List<long>();

            foreach (Stairs st in ctx.StairsList.Take(60))
            {
                long stId = st.Id.GetIdVal();
                HashSet<long> selfIds = new HashSet<long>(railingIds) { stId };
                foreach (ElementId rId in st.GetStairsRuns()) selfIds.Add(rId.GetIdVal());
                foreach (ElementId lId in st.GetStairsLandings()) selfIds.Add(lId.GetIdVal());

                double minClearCm = double.MaxValue;
                long hitElemId = 0;

                foreach (ElementId rId in st.GetStairsRuns())
                {
                    StairsRun run = ctx.Doc.GetElement(rId) as StairsRun;
                    BoundingBoxXYZ bb = run != null ? run.get_BoundingBox(null) : null;
                    if (run == null || bb == null) continue;

                    List<XYZ> samplePts = SampleStairsRunPoints(run, bb);
                    foreach (XYZ sp in samplePts)
                    {
                        runsSampled++;
                        XYZ rayStart = new XYZ(sp.X, sp.Y, sp.Z + 0.1);
                        IList<ReferenceWithContext> refs = intersector.Find(rayStart, XYZ.BasisZ);
                        if (refs == null) continue;
                        foreach (ReferenceWithContext rc in refs)
                        {
                            long refId = rc.GetReference().ElementId.GetIdVal();
                            if (selfIds.Contains(refId)) continue;
                            double clearCm = RevitCompat.FeetToCm(rc.Proximity + 0.1) - ctx.Cfg.StairFinishAllowanceCm;
                            if (clearCm > 15.0 && clearCm < minClearCm)
                            {
                                minClearCm = clearCm;
                                hitElemId = refId;
                            }
                            break;
                        }
                    }
                }

                if (minClearCm < limitCm)
                {
                    fails++;
                    failIds.Add(stId);
                    SpatialResolution sLoc = ctx.Spatial.ResolveElement(st);
                    string stLabel = !string.IsNullOrEmpty(sLoc.ElementDesc) ? sLoc.ElementDesc : "樓梯";
                    Element hitEl = hitElemId > 0 ? ctx.Doc.GetElement(RevitCompat.ToElementId(hitElemId)) : null;
                    string hitDesc = hitEl != null ? ctx.Spatial.BuildElementDesc(hitEl) : (hitElemId > 0 ? "上方結構／連結構件" : "");
                    List<long> relIds = hitElemId > 0 ? new List<long> { stId, hitElemId } : new List<long> { stId };
                    sink.Add("BLOCKER", LAYER_L5, "CODE-35-STAIR-HEADROOM", stairSeries,
                        string.Format(CultureInfo.InvariantCulture, "[§35] 樓梯垂直淨高不足 {0:0} cm（實測約 {1:F1} cm）：{2}", limitCm, minClearCm, stLabel),
                        !string.IsNullOrEmpty(hitDesc) ? ("上方障礙構件：" + hitDesc + "（已取 3 測點最不利值）") : "依梯段多點射線取最不利值",
                        "調整上層大梁底或上層梯版底高程，並核對裝修完成面厚度。",
                        elementIds: relIds,
                        location: sLoc.Location,
                        level: sLoc.Level,
                        roomName: sLoc.RoomName,
                        gridRef: sLoc.GridRef,
                        elementDesc: stLabel);
                }
            }

            if (fails > 0) regFailures++;
            record("建技規 §35", "垂直交通", "樓梯垂直淨高 (3D 射線)", fails > 0 ? "BLOCKER" : "PASS",
                ctx.StairsList.Count, fails,
                string.Format(CultureInfo.InvariantCulture, "≥ {0:0} cm（含裝修餘裕 {1:0.#} cm）", limitCm, ctx.Cfg.StairFinishAllowanceCm),
                fails > 0 ? (fails + " 座樓梯淨高疑似不足 " + limitCm + " cm") : ("已採樣 " + runsSampled + " 處梯段測點，淨高全數合格"),
                "每梯段採起/中/終 3 點 +Z 射線偵測梁、樓板、上跑梯段與天花底。",
                failIds);
        }

        private static List<XYZ> SampleStairsRunPoints(StairsRun run, BoundingBoxXYZ bb)
        {
            List<XYZ> pts = new List<XYZ>();
            double zSpan = Math.Max(0.0, bb.Max.Z - bb.Min.Z);
            double[] ts = new[] { 0.2, 0.5, 0.8 };
            try
            {
                CurveLoop loop = run.GetStairsPath();
                if (loop != null)
                {
                    List<Curve> curves = loop.Cast<Curve>().ToList();
                    double totalLen = curves.Sum(c => c.Length);
                    if (totalLen > 0.1)
                    {
                        foreach (double t in ts)
                        {
                            double targetDist = t * totalLen;
                            double acc = 0.0;
                            foreach (Curve c in curves)
                            {
                                if (acc + c.Length >= targetDist || c == curves[curves.Count - 1])
                                {
                                    double localNorm = c.Length > 1e-6 ? Math.Max(0.0, Math.Min(1.0, (targetDist - acc) / c.Length)) : 0.5;
                                    XYZ p = c.Evaluate(localNorm, true);
                                    pts.Add(new XYZ(p.X, p.Y, bb.Min.Z + t * zSpan));
                                    break;
                                }
                                acc += c.Length;
                            }
                        }
                        if (pts.Count > 0) return pts;
                    }
                }
            }
            catch
            {
                // fallback to bounding box center interpolation
            }

            foreach (double t in ts)
            {
                pts.Add(new XYZ(0.5 * (bb.Min.X + bb.Max.X), 0.5 * (bb.Min.Y + bb.Max.Y), bb.Min.Z + t * zSpan));
            }
            return pts;
        }

        // =========================================================================
        // 4. §36 樓梯扶手高度檢討
        // =========================================================================
        private static void CheckStairRailings(
            ModelContext ctx,
            ref int regFailures,
            RecordCodeCheckFn record,
            FourLayerAuditEngine.IssueSink sink)
        {
            HashSet<long> stairIdSet = new HashSet<long>(ctx.StairsList.Select(s => s.Id.GetIdVal()));
            List<Railing> stairRailings = ctx.Railings
                .Where(r => r.HostId != null && stairIdSet.Contains(r.HostId.GetIdVal()))
                .ToList();

            if (stairRailings.Count == 0)
            {
                record("建技規 §36", "垂直交通", "樓梯扶手高度", "MANUAL", 0, 0,
                    string.Format(CultureInfo.InvariantCulture, "≥ {0:0} cm", ctx.Cfg.StairMinRailingHeightCm),
                    "未偵測到附掛於 Stairs 之原生扶手元素",
                    "若扶手繪製於樓梯詳圖註解或以一般模型建置，請人工確認高度 ≥ 75 cm（無障礙 75~85 cm）。", null);
                return;
            }

            int fails = 0;
            List<long> failIds = new List<long>();
            string stairSeries = string.IsNullOrWhiteSpace(ctx.Rules.StairSeries) ? "STAIR" : ctx.Rules.StairSeries;

            foreach (Railing r in stairRailings)
            {
                long rid = r.Id.GetIdVal();
                double hCm = GetRailingHeightCm(ctx.Doc, r);
                if (hCm > 1.0 && hCm < ctx.Cfg.StairMinRailingHeightCm - 0.5)
                {
                    fails++;
                    failIds.Add(rid);
                    ElementType rType = ctx.Doc.GetElement(r.GetTypeId()) as ElementType;
                    string rName = (rType != null ? rType.Name : r.Name) ?? "樓梯扶手";
                    sink.Add("WARNING", LAYER_L5, "CODE-36-RAILING-HEIGHT", stairSeries,
                        string.Format(CultureInfo.InvariantCulture, "[§36] 樓梯扶手高度不足 {0:0} cm（實測 {1:F1} cm）：{2}", ctx.Cfg.StairMinRailingHeightCm, hCm, rName),
                        "附掛於樓梯梯段／平台",
                        "調整欄杆類型 TopRailHeight 至 ≥ 75 cm（無障礙雙道扶手 85/65 cm）。",
                        elementIds: new[] { rid });
                }
            }

            if (fails > 0) regFailures++;
            record("建技規 §36", "垂直交通", "樓梯扶手高度", fails > 0 ? "WARNING" : "PASS",
                stairRailings.Count, fails,
                string.Format(CultureInfo.InvariantCulture, "≥ {0:0} cm", ctx.Cfg.StairMinRailingHeightCm),
                fails > 0 ? ("檢核 " + stairRailings.Count + " 座扶手，" + fails + " 座高度不足") : ("檢核 " + stairRailings.Count + " 座樓梯扶手，高度全數合格"),
                "讀取 RailingType.TopRailHeight。", failIds);
        }

        // =========================================================================
        // 5. §37 衛生設備數量檢討
        // =========================================================================
        private static void CheckSanitaryFixtures(
            ModelContext ctx,
            ref int regFailures,
            RecordCodeCheckFn record,
            FourLayerAuditEngine.IssueSink sink)
        {
            List<FamilyInstance> fixtures = new FilteredElementCollector(ctx.Doc)
                .OfCategory(BuiltInCategory.OST_PlumbingFixtures)
                .WhereElementIsNotElementType()
                .OfType<FamilyInstance>()
                .ToList();

            double netAreaM2 = ctx.PlacedRooms
                .Where(r => !MatchesAny(r.Name, ctx.Cfg.ParkingExcludeAreaKeywords) && !MatchesAny(r.Name, new[] { "梯", "Stair", "電梯", "Elevator" }))
                .Sum(r => RevitCompat.SqFeetToSqMeters(r.Area));

            if (fixtures.Count == 0)
            {
                record("建技規 §37", "衛生設備", "衛生設備基本配置數量", "MANUAL", 0, 0,
                    string.Format(CultureInfo.InvariantCulture, "依用途人數 {0:0.#} m²/人換算", ctx.Cfg.SanitaryAreaPerPersonM2),
                    "模型未放置衛浴設備 (PlumbingFixtures)，待建築/MEP 圖說確認",
                    string.Format(CultureInfo.InvariantCulture, "可計淨樓地板面積約 {0:F1} m²。", netAreaM2), null);
                return;
            }

            int wc = 0, urinal = 0, lav = 0;
            foreach (FamilyInstance fi in fixtures)
            {
                ElementType et = ctx.Doc.GetElement(fi.GetTypeId()) as ElementType;
                string label = ((et != null ? (et.FamilyName + " " + et.Name) : fi.Name) ?? "").Trim();
                if (MatchesAny(label, new[] { "小便", "Urinal" })) urinal++;
                else if (MatchesAny(label, new[] { "馬桶", "大便", "坐式", "蹲式", "WC", "Toilet", "Water Closet" })) wc++;
                else if (MatchesAny(label, new[] { "洗面", "洗手", "臉盆", "Lavatory", "Basin", "Sink" })) lav++;
            }

            if (string.Equals(ctx.Cfg.OccupancyProfile, "residential", StringComparison.OrdinalIgnoreCase))
            {
                record("建技規 §37", "衛生設備", "衛生設備基本配置數量", "PASS", fixtures.Count, 0,
                    "住宅依戶配置獨立衛浴",
                    string.Format(CultureInfo.InvariantCulture, "已配置大便器 {0}、小便器 {1}、洗面盆 {2}", wc, urinal, lav),
                    "住宅案依各戶實際套數於平面核對。", null);
                return;
            }

            if (netAreaM2 <= 10.0)
            {
                record("建技規 §37", "衛生設備", "衛生設備基本配置數量", "MANUAL", fixtures.Count, 0,
                    "需淨居室面積估算人數",
                    string.Format(CultureInfo.InvariantCulture, "已配置大便器 {0}、小便器 {1}、洗面盆 {2}，但模型缺少已閉合房間面積", wc, urinal, lav),
                    "補齊 Room 房間後可自動估算應設男女大便器與洗面盆數。", null);
                return;
            }

            int occ = Math.Max(1, (int)Math.Ceiling(netAreaM2 / Math.Max(1.0, ctx.Cfg.SanitaryAreaPerPersonM2)));
            double male = occ * ctx.Cfg.SanitaryMaleRatio;
            double female = Math.Max(0.0, occ - male);
            int reqMaleWc = Math.Max(1, (int)Math.Ceiling(male / 25.0));
            int reqMaleUrinal = male >= 10.0 ? Math.Max(1, (int)Math.Ceiling(male / 30.0)) : 0;
            int reqFemaleWc = Math.Max(1, (int)Math.Ceiling(female / (ctx.Cfg.OccupancyProfile == "school" || ctx.Cfg.OccupancyProfile == "assembly_mall" ? 10.0 : 15.0)));
            int reqTotalWc = reqMaleWc + reqFemaleWc;
            int reqLav = Math.Max(1, (int)Math.Ceiling(occ / 30.0));

            int failTypes = 0;
            if (wc < reqTotalWc) failTypes++;
            if (lav < reqLav) failTypes++;
            if (reqMaleUrinal > 0 && urinal < reqMaleUrinal) failTypes++;

            string summary = string.Format(CultureInfo.InvariantCulture,
                "實設 WC={0}(估需≥{1})、小便器={2}(估需≥{3})、洗面盆={4}(估需≥{5})",
                wc, reqTotalWc, urinal, reqMaleUrinal, lav, reqLav);
            string detail = string.Format(CultureInfo.InvariantCulture,
                "依淨面積 {0:F0} m² / {1:0.#} m²/人 ≈ {2} 人推估（男/女比 {3:P0}），最終請依第37條各類場所明細核對。",
                netAreaM2, ctx.Cfg.SanitaryAreaPerPersonM2, occ, ctx.Cfg.SanitaryMaleRatio);

            if (failTypes > 0)
            {
                regFailures++;
                sink.Add("WARNING", LAYER_L5, "CODE-37-SANITARY", "MODEL",
                    "[§37] 衛浴設備估算數量可能不足：" + summary, detail,
                    "確認無障礙廁所、性別比例與連結水電模型內之衛浴設備數是否補齊。",
                    location: "全案衛生設備配置");
            }

            record("建技規 §37", "衛生設備", "衛生設備基本配置數量", failTypes > 0 ? "WARNING" : "PASS",
                fixtures.Count, failTypes,
                string.Format(CultureInfo.InvariantCulture, "估算 WC≥{0}、小便≥{1}、盆≥{2}", reqTotalWc, reqMaleUrinal, reqLav),
                summary, detail, null, failTypes > 0 ? new[] { "全案衛生設備配置" } : null);
        }

        // =========================================================================
        // 6. §38 陽台／露台／室外欄杆防墜高度
        // =========================================================================
        private static void CheckGuardrailHeights(
            ModelContext ctx,
            ref int regFailures,
            RecordCodeCheckFn record,
            FourLayerAuditEngine.IssueSink sink)
        {
            HashSet<long> stairIdSet = new HashSet<long>(ctx.StairsList.Select(s => s.Id.GetIdVal()));
            List<Railing> guardrails = ctx.Railings
                .Where(r => r.HostId == null || !stairIdSet.Contains(r.HostId.GetIdVal()))
                .ToList();

            if (guardrails.Count == 0)
            {
                record("建技規 §38", "防墜安全", "陽台／露台欄杆高度", "MANUAL", 0, 0,
                    string.Format(CultureInfo.InvariantCulture, "一般 ≥ {0:0} cm／高層(≥{1:0}m) ≥ {2:0} cm", ctx.Cfg.GuardrailMinHeightCm, ctx.Cfg.HighRiseFloorElevationM, ctx.Cfg.GuardrailHighRiseMinHeightCm),
                    "模型未檢出非樓梯之欄杆元素",
                    "若陽台矮牆／玻璃欄杆以牆或帷幕牆建置，請於立剖面確認頂高符合 110 / 120 cm。", null);
                return;
            }

            int fails = 0;
            List<long> failIds = new List<long>();
            string defaultSeries = string.IsNullOrWhiteSpace(ctx.Rules.DefaultPlanSeries) ? "PLAN" : ctx.Rules.DefaultPlanSeries;

            foreach (Railing r in guardrails)
            {
                long rid = r.Id.GetIdVal();
                double hCm = GetRailingHeightCm(ctx.Doc, r);
                double elevM = GetElementElevationMeters(ctx, r);
                bool isHighRise = elevM >= ctx.Cfg.HighRiseFloorElevationM;
                double reqCm = isHighRise ? ctx.Cfg.GuardrailHighRiseMinHeightCm : ctx.Cfg.GuardrailMinHeightCm;

                if (hCm > 1.0 && hCm < reqCm - 0.5)
                {
                    fails++;
                    failIds.Add(rid);
                    ElementType rType = ctx.Doc.GetElement(r.GetTypeId()) as ElementType;
                    string rName = (rType != null ? rType.Name : r.Name) ?? "防墜欄杆";
                    sink.Add("WARNING", LAYER_L5, "CODE-38-GUARDRAIL-HEIGHT", defaultSeries,
                        string.Format(CultureInfo.InvariantCulture, "[§38] 欄杆高度不足 {0:0} cm（實測 {1:F1} cm，樓高 {2:F1} m）：{3}", reqCm, hCm, elevM, rName),
                        "若附設於女兒牆或矮牆頂面，應連同牆高合併計算。",
                        "確認完成面至欄杆頂高度達 110 cm（10層/27m以上達 120 cm）。",
                        elementIds: new[] { rid });
                }
            }

            if (fails > 0) regFailures++;
            record("建技規 §38", "防墜安全", "陽台／露台欄杆高度", fails > 0 ? "WARNING" : "PASS",
                guardrails.Count, fails,
                string.Format(CultureInfo.InvariantCulture, "一般 ≥ {0:0} cm／10樓或≥{1:0}m ≥ {2:0} cm", ctx.Cfg.GuardrailMinHeightCm, ctx.Cfg.HighRiseFloorElevationM, ctx.Cfg.GuardrailHighRiseMinHeightCm),
                fails > 0 ? ("檢核 " + guardrails.Count + " 座欄杆，" + fails + " 座低於門檻（請扣合矮牆高複核）") : ("檢核 " + guardrails.Count + " 座防墜欄杆，全數合格"),
                "讀取 RailingType.TopRailHeight。", failIds);
        }

        // =========================================================================
        // 7. §40~§42 居室自然採光有效面積
        // =========================================================================
        private static void CheckDaylightArea(
            ModelContext ctx,
            ref int regFailures,
            RecordCodeCheckFn record,
            FourLayerAuditEngine.IssueSink sink)
        {
            List<Room> habitable = ctx.PlacedRooms
                .Where(r => !MatchesAny(r.Name, ctx.Cfg.NonHabitableRoomKeywords))
                .ToList();
            List<Room> priority = habitable.Where(r => MatchesAny(r.Name, ctx.Cfg.HabitableRoomKeywords)).ToList();
            if (priority.Count > 0) habitable = priority;

            if (habitable.Count == 0)
            {
                record("建技規 §40~§42", "採光與通風", "居室自然採光有效面積", "MANUAL", 0, 0,
                    string.Format(CultureInfo.InvariantCulture, "一般居室 ≥ {0:P1}／教室 ≥ {1:P1}（扣 75 cm 以下）", ctx.Cfg.DaylightGeneralRatio, ctx.Cfg.DaylightClassroomRatio),
                    "模型無可供計算採光之居室 Room", "", null);
                return;
            }

            SpatialElementBoundaryOptions bOpts = new SpatialElementBoundaryOptions();
            string defaultSeries = string.IsNullOrWhiteSpace(ctx.Rules.DefaultPlanSeries) ? "PLAN" : ctx.Rules.DefaultPlanSeries;
            int fails = 0;
            int curtainManual = 0;
            List<long> failIds = new List<long>();

            foreach (Room r in habitable.Take(350))
            {
                long rid = r.Id.GetIdVal();
                double roomAreaM2 = RevitCompat.SqFeetToSqMeters(r.Area);
                if (roomAreaM2 <= 0.1) continue;

                string rLabel = GetRoomLabel(r);
                string lvlName = GetLevelName(ctx, r.LevelId.GetIdVal());
                bool isClass = MatchesAny(r.Name, ctx.Cfg.ClassroomKeywords);
                double reqRatio = isClass ? ctx.Cfg.DaylightClassroomRatio : ctx.Cfg.DaylightGeneralRatio;

                HashSet<long> boundaryWallIds = new HashSet<long>();
                bool hasCurtainWall = false;
                try
                {
                    IList<IList<BoundarySegment>> loops = r.GetBoundarySegments(bOpts);
                    if (loops != null)
                    {
                        foreach (IList<BoundarySegment> loop in loops)
                        {
                            foreach (BoundarySegment seg in loop)
                            {
                                long wId = seg.ElementId != null ? seg.ElementId.GetIdVal() : 0;
                                if (wId <= 0) continue;
                                boundaryWallIds.Add(wId);
                                if (ctx.WallsById.TryGetValue(wId, out Wall w) && w.WallType != null && w.WallType.Kind == WallKind.Curtain)
                                {
                                    hasCurtainWall = true;
                                }
                            }
                        }
                    }
                }
                catch { }

                HashSet<long> seenOpenings = new HashSet<long>();
                double effAreaM2 = 0.0;
                int extOpeningCount = 0;

                foreach (long wId in boundaryWallIds)
                {
                    if (!ctx.OpeningsByWallId.TryGetValue(wId, out List<OpeningRecord> ops)) continue;
                    foreach (OpeningRecord op in ops)
                    {
                        if (!op.IsExteriorWall || !op.IsGlassOrWindow || !seenOpenings.Add(op.Id)) continue;
                        extOpeningCount++;
                        double topCm = op.SillCm + op.HeightCm;
                        double cutBottomCm = Math.Max(op.SillCm, ctx.Cfg.DaylightSillCutoffCm);
                        double effHCm = Math.Max(0.0, topCm - cutBottomCm);
                        effAreaM2 += (op.WidthCm * effHCm) / 10000.0;
                    }
                }

                // Also inspect FromRoom/ToRoom directly in case host wall wasn't in boundary segment
                foreach (OpeningRecord op in ctx.Windows)
                {
                    if (!op.IsExteriorWall || seenOpenings.Contains(op.Id)) continue;
                    bool belongs = (op.Instance.FromRoom != null && op.Instance.FromRoom.Id.GetIdVal() == rid)
                                || (op.Instance.ToRoom != null && op.Instance.ToRoom.Id.GetIdVal() == rid);
                    if (!belongs) continue;
                    seenOpenings.Add(op.Id);
                    extOpeningCount++;
                    double topCm = op.SillCm + op.HeightCm;
                    double cutBottomCm = Math.Max(op.SillCm, ctx.Cfg.DaylightSillCutoffCm);
                    double effHCm = Math.Max(0.0, topCm - cutBottomCm);
                    effAreaM2 += (op.WidthCm * effHCm) / 10000.0;
                }

                double actualRatio = effAreaM2 / roomAreaM2;
                if (actualRatio < reqRatio - 0.002)
                {
                    if (hasCurtainWall && extOpeningCount == 0)
                    {
                        curtainManual++;
                        continue;
                    }
                    fails++;
                    failIds.Add(rid);
                    sink.Add("WARNING", LAYER_L5, "CODE-41-DAYLIGHT", defaultSeries,
                        string.Format(CultureInfo.InvariantCulture, "[§41] 居室有效採光比例不足 {0:P1}（實測 {1:P1}）：{2} {3}", reqRatio, actualRatio, lvlName, rLabel),
                        string.Format(CultureInfo.InvariantCulture, "有效採光={0:F2} m²／居室面積={1:F2} m²（外窗 {2} 樘，已依 §42 扣除 {3:0} cm 以下）", effAreaM2, roomAreaM2, extOpeningCount, ctx.Cfg.DaylightSillCutoffCm),
                        "核對外窗寬高／窗台高或確認是否屬人工採光免計空間。",
                        elementIds: new[] { rid });
                }
            }

            if (fails > 0) regFailures++;
            string status = fails > 0 ? "WARNING" : (curtainManual == habitable.Count ? "MANUAL" : "PASS");
            record("建技規 §40~§42", "採光與通風", "居室自然採光有效面積", status, habitable.Count, fails,
                string.Format(CultureInfo.InvariantCulture, "一般 ≥ {0:P1}／教室 ≥ {1:P1}（扣 {2:0}cm 以下）", ctx.Cfg.DaylightGeneralRatio, ctx.Cfg.DaylightClassroomRatio, ctx.Cfg.DaylightSillCutoffCm),
                fails > 0 ? ("檢討 " + habitable.Count + " 間居室，" + fails + " 間有效採光面積不足") : ("檢討 " + habitable.Count + " 間居室，有效採光符合門檻"),
                curtainManual > 0 ? ("另有 " + curtainManual + " 間含帷幕牆外牆，請於立面手動核計玻璃透光面積。") : "已扣合 §42 樓板面以上 75 cm 折減規定。",
                failIds);
        }

        // =========================================================================
        // 8. §45 / §110 外牆開口鄰地距離、防火間隔與窗台防墜高度
        // =========================================================================
        private static void CheckExteriorOpeningsAndSetbacks(
            ModelContext ctx,
            ref int regFailures,
            RecordCodeCheckFn record,
            FourLayerAuditEngine.IssueSink sink)
        {
            List<OpeningRecord> extWindows = ctx.Windows.Where(w => w.IsExteriorWall).ToList();
            List<OpeningRecord> extAll = extWindows.Concat(ctx.Doors.Where(d => d.IsExteriorWall)).ToList();

            List<Tuple<XYZ, XYZ>> boundarySegs = ExtractPropertyLineSegments(ctx.Doc);
            bool hasPropLine = boundarySegs.Count > 0;
            string defaultSeries = string.IsNullOrWhiteSpace(ctx.Rules.DefaultPlanSeries) ? "PLAN" : ctx.Rules.DefaultPlanSeries;

            int fails = 0;
            int sillFails = 0;
            int boundaryFails = 0;
            int fireSetbackFails = 0;
            List<long> failIds = new List<long>();

            if (ctx.Cfg.CheckWindowSillSafety)
            {
                foreach (OpeningRecord w in extWindows)
                {
                    if (w.LevelElevM <= 2.0 || w.HeightCm <= 1.0) continue;
                    if (MatchesAny(w.TypeAndFamilyName, new[] { "固定", "景觀", "玻璃磚", "Fixed" })) continue;
                    double reqSillCm = w.LevelElevM >= ctx.Cfg.HighRiseFloorElevationM
                        ? ctx.Cfg.WindowSillSafetyHighRiseCm
                        : ctx.Cfg.WindowSillSafetyLowRiseCm;
                    if (w.SillCm >= 0.0 && w.SillCm < reqSillCm - 0.5)
                    {
                        sillFails++;
                        fails++;
                        failIds.Add(w.Id);
                        sink.Add("WARNING", LAYER_L5, "CODE-45-SILL-HEIGHT", defaultSeries,
                            string.Format(CultureInfo.InvariantCulture, "[§45⑤] 樓上外窗窗台高不足 {0:0} cm（實測 {1:F1} cm）：{2}", reqSillCm, w.SillCm, w.TypeAndFamilyName),
                            string.Format(CultureInfo.InvariantCulture, "所在樓高 {0:F1} m，若設防護欄杆或防墜開啟限制器可免。", w.LevelElevM),
                            "確認住宅/學校/醫院用途適用性及安全防墜護欄設置。",
                            elementIds: new[] { w.Id });
                    }
                }
            }

            if (hasPropLine)
            {
                foreach (OpeningRecord op in extAll)
                {
                    if (op.CenterPoint == null) continue;
                    double distM = MinDistance2DToSegmentsM(op.CenterPoint, boundarySegs);

                    if (distM < ctx.Cfg.ExteriorOpeningMinBoundaryDistM - 0.01 &&
                        !MatchesAny(op.TypeAndFamilyName, new[] { "玻璃磚", "GlassBlock" }))
                    {
                        boundaryFails++;
                        fails++;
                        failIds.Add(op.Id);
                        sink.Add("WARNING", LAYER_L5, "CODE-45-BOUNDARY-DIST", defaultSeries,
                            string.Format(CultureInfo.InvariantCulture, "[§45①] 外牆開口距地界僅 {0:F2} m（< {1:F1} m）：{2}", distM, ctx.Cfg.ExteriorOpeningMinBoundaryDistM, op.TypeAndFamilyName),
                            "面臨地界距離未達退縮基準（若該側緊鄰道路或永久空地則免受鄰地限制）",
                            "核對是否面臨鄰地境界線，改設距界 ≥ 1.0 m 或採用不透視固定玻璃磚。",
                            elementIds: new[] { op.Id });
                    }

                    if (distM < ctx.Cfg.ExteriorFireSetback1HrM - 0.01)
                    {
                        if (!HasFireRatingMinutes(ctx.Doc, op.Instance, 60))
                        {
                            fireSetbackFails++;
                            fails++;
                            failIds.Add(op.Id);
                            sink.Add("WARNING", LAYER_L5, "CODE-110-FIRE-SETBACK", defaultSeries,
                                string.Format(CultureInfo.InvariantCulture, "[§110] 退縮 < {0:F1} m（實測 {1:F2} m）應設 1 小時防火門窗：{2}", ctx.Cfg.ExteriorFireSetback1HrM, distM, op.TypeAndFamilyName),
                                "未於防火等級參數或類型名稱見 1HR/60A 標示",
                                "確認是否鄰接 ≥ 6m 道路／空地或具備 1 小時以上防火時效門窗（若居室開口 ≤ 3m² 且有半小時區劃得適用例外）。",
                                elementIds: new[] { op.Id });
                        }
                    }
                    else if (distM < ctx.Cfg.ExteriorFireSetbackHalfHrM - 0.01)
                    {
                        if (!HasFireRatingMinutes(ctx.Doc, op.Instance, 30))
                        {
                            fireSetbackFails++;
                            fails++;
                            failIds.Add(op.Id);
                            sink.Add("WARNING", LAYER_L5, "CODE-110-FIRE-SETBACK", defaultSeries,
                                string.Format(CultureInfo.InvariantCulture, "[§110] 退縮 {0:F1}~{1:F1} m（實測 {2:F2} m）應設半小時防火門窗：{3}", ctx.Cfg.ExteriorFireSetback1HrM, ctx.Cfg.ExteriorFireSetbackHalfHrM, distM, op.TypeAndFamilyName),
                                "未於防火等級參數或類型名稱見半小時／30分鐘防火時效標示",
                                "核對該開口防火時效（≥30 分鐘）或是否鄰接 ≥ 6m 道路／適用 §110 例外規定。",
                                elementIds: new[] { op.Id });
                        }
                    }
                }
            }

            if (fails > 0) regFailures++;
            string status = fails > 0 ? "WARNING" : (extAll.Count == 0 ? "MANUAL" : "PASS");
            string summary = extAll.Count == 0
                ? "模型未檢出外牆開口"
                : (fails > 0
                    ? string.Format(CultureInfo.InvariantCulture, "檢查 {0} 處外牆開口：窗台={1}、鄰界<1m={2}、防火間隔={3} 處需複核", extAll.Count, sillFails, boundaryFails, fireSetbackFails)
                    : string.Format(CultureInfo.InvariantCulture, "檢查 {0} 處外牆開口，窗台高度與防火退縮皆符合基準", extAll.Count));
            string detail = hasPropLine
                ? ("已讀取地界線共 " + boundarySegs.Count + " 條線段參與水平退縮檢討。")
                : "模型未繪製地界線 (PropertyLine)，§45① 鄰地距與 §110 防火間隔略過；已檢核 §45⑤ 樓上窗台防墜高度。";

            record("建技規 §45·§110", "外牆開口與防火", "外牆開口鄰地距、防火間隔與窗台高", status, extAll.Count, fails,
                string.Format(CultureInfo.InvariantCulture, "鄰界≥{0:F1}m／防火1.5m(1hr)·3m(0.5hr)／窗台≥{1:0}/{2:0}cm", ctx.Cfg.ExteriorOpeningMinBoundaryDistM, ctx.Cfg.WindowSillSafetyLowRiseCm, ctx.Cfg.WindowSillSafetyHighRiseCm),
                summary, detail, failIds);
        }

        private static List<Tuple<XYZ, XYZ>> ExtractPropertyLineSegments(Document doc)
        {
            List<Tuple<XYZ, XYZ>> segs = new List<Tuple<XYZ, XYZ>>();
            List<PropertyLine> pls = new FilteredElementCollector(doc)
                .OfClass(typeof(PropertyLine))
                .Cast<PropertyLine>()
                .ToList();
            if (pls.Count == 0) return segs;

            Options opt = new Options { DetailLevel = ViewDetailLevel.Medium };
            foreach (PropertyLine pl in pls)
            {
                GeometryElement ge = pl.get_Geometry(opt);
                if (ge == null) continue;
                CollectGeometryLines(ge, segs);
            }
            return segs;
        }

        private static void CollectGeometryLines(GeometryElement ge, List<Tuple<XYZ, XYZ>> segs)
        {
            foreach (GeometryObject go in ge)
            {
                if (go is Curve c)
                {
                    IList<XYZ> pts = c.Tessellate();
                    for (int i = 0; i + 1 < pts.Count; i++)
                    {
                        if (pts[i].DistanceTo(pts[i + 1]) > 1e-4)
                            segs.Add(Tuple.Create(pts[i], pts[i + 1]));
                    }
                }
                else if (go is PolyLine pl)
                {
                    IList<XYZ> pts = pl.GetCoordinates();
                    for (int i = 0; i + 1 < pts.Count; i++)
                    {
                        if (pts[i].DistanceTo(pts[i + 1]) > 1e-4)
                            segs.Add(Tuple.Create(pts[i], pts[i + 1]));
                    }
                }
                else if (go is GeometryInstance gi)
                {
                    GeometryElement instGe = gi.GetInstanceGeometry();
                    if (instGe != null) CollectGeometryLines(instGe, segs);
                }
            }
        }

        private static double MinDistance2DToSegmentsM(XYZ pt, List<Tuple<XYZ, XYZ>> segs)
        {
            double minFt = double.MaxValue;
            foreach (var seg in segs)
            {
                double ax = seg.Item1.X, ay = seg.Item1.Y;
                double bx = seg.Item2.X, by = seg.Item2.Y;
                double dx = bx - ax, dy = by - ay;
                double lenSq = dx * dx + dy * dy;
                double t = lenSq > 1e-9 ? ((pt.X - ax) * dx + (pt.Y - ay) * dy) / lenSq : 0.0;
                t = Math.Max(0.0, Math.Min(1.0, t));
                double px = ax + t * dx;
                double py = ay + t * dy;
                double d = Math.Sqrt((pt.X - px) * (pt.X - px) + (pt.Y - py) * (pt.Y - py));
                if (d < minFt) minFt = d;
            }
            return RevitCompat.FeetToMeters(minFt);
        }

        private static bool HasFireRatingMinutes(Document doc, FamilyInstance fi, int minMinutes)
        {
            ElementType et = doc.GetElement(fi.GetTypeId()) as ElementType;
            Parameter frInst = fi.get_Parameter(BuiltInParameter.FIRE_RATING);
            Parameter frType = et != null ? et.get_Parameter(BuiltInParameter.FIRE_RATING) : null;
            string fr = ((frInst != null ? frInst.AsString() : "") + " " + (frType != null ? frType.AsString() : "") + " " + (et != null ? et.Name : "") + " " + fi.Name).Trim();
            if (minMinutes >= 60)
            {
                return MatchesAny(fr, new[] { "60", "90", "120", "180", "1H", "1小時", "2H", "2小時", "3H", "F60", "F120" });
            }
            return MatchesAny(fr, new[] { "30", "45", "60", "90", "120", "0.5H", "半小時", "1H", "1小時", "F30", "F60" });
        }

        // =========================================================================
        // 9. §59 / §60 / §62 / §167-6 停車空間尺寸、數量與淨高
        // =========================================================================
        private static void CheckParkingCompliance(
            ModelContext ctx,
            ref int regFailures,
            RecordCodeCheckFn record,
            FourLayerAuditEngine.IssueSink sink)
        {
            List<FamilyInstance> stalls = new FilteredElementCollector(ctx.Doc)
                .OfCategory(BuiltInCategory.OST_Parking)
                .WhereElementIsNotElementType()
                .OfType<FamilyInstance>()
                .ToList();

            double effAreaM2 = ctx.PlacedRooms
                .Where(r => !MatchesAny(r.Name, ctx.Cfg.ParkingExcludeAreaKeywords))
                .Sum(r => RevitCompat.SqFeetToSqMeters(r.Area));

            GetParkingRuleParams(ctx.Cfg.ParkingUsageCategory, ctx.Cfg.IsUrbanPlanning, out double freeM2, out double perCarM2);
            int reqStatutoryCars = effAreaM2 > freeM2 ? (int)Math.Ceiling((effAreaM2 - freeM2) / perCarM2) : 0;

            if (stalls.Count == 0)
            {
                string noParkStatus = reqStatutoryCars > 0 ? "MANUAL" : "PASS";
                record("建技規 §59·§60·§62·§167-6", "停車空間", "停車位尺寸、法定數量與淨高", noParkStatus, 0, 0,
                    string.Format(CultureInfo.InvariantCulture, "一般 250×550／無障礙 350×550 cm／淨高 ≥ {0:0} cm", ctx.Cfg.ParkingMinClearHeightCm),
                    reqStatutoryCars > 0
                        ? string.Format(CultureInfo.InvariantCulture, "模型未放置 Parking 車位，依有效面積 {0:F0} m² 估需法定汽車 {1} 輛", effAreaM2, reqStatutoryCars)
                        : "模型無車位且有效面積未達法定門檻",
                    "第" + ctx.Cfg.ParkingUsageCategory + "類用途(" + (ctx.Cfg.IsUrbanPlanning ? "都市計畫內" : "都市計畫外") + ")。", null);
                return;
            }

            int stdCars = 0, accCars = 0, loading = 0, bus = 0, moto = 0;
            int sizeFails = 0, clearFails = 0, countFails = 0;
            List<long> failIds = new List<long>();
            string defaultSeries = string.IsNullOrWhiteSpace(ctx.Rules.DefaultPlanSeries) ? "PLAN" : ctx.Rules.DefaultPlanSeries;

            ReferenceIntersector parkRay = null;
            if (ctx.Run3DRaycast && ctx.RaycastView3D != null)
            {
                ElementMulticategoryFilter pf = new ElementMulticategoryFilter(new[]
                {
                    BuiltInCategory.OST_StructuralFraming,
                    BuiltInCategory.OST_Floors,
                    BuiltInCategory.OST_Ceilings,
                    BuiltInCategory.OST_DuctCurves,
                    BuiltInCategory.OST_PipeCurves
                });
                parkRay = new ReferenceIntersector(pf, FindReferenceTarget.Element, ctx.RaycastView3D)
                {
                    FindReferencesInRevitLinks = true
                };
            }

            int rayIdx = 0;
            foreach (FamilyInstance fi in stalls)
            {
                long id = fi.Id.GetIdVal();
                ElementType sym = ctx.Doc.GetElement(fi.GetTypeId()) as ElementType;
                string typeText = ((sym != null ? sym.FamilyName + " " + sym.Name : fi.Name) + " "
                    + ReadStringParam(fi, sym, new[] { "停車位類型", "Comments", "註解", "Type Mark", "類型標記" })).Trim();

                bool isAcc = MatchesAny(typeText, ctx.Cfg.AccessibleKeywords);
                bool isMoto = MatchesAny(typeText, new[] { "機車", "Moto", "Scooter" });
                bool isBus = MatchesAny(typeText, new[] { "大客車", "Bus" });
                bool isLoad = MatchesAny(typeText, new[] { "裝卸", "Loading" });

                if (isMoto) moto++;
                else if (isBus) bus++;
                else if (isLoad) loading++;
                else if (isAcc) accCars++;
                else stdCars++;

                MeasureParkingDimensionsCm(fi, sym, out double widthCm, out double lengthCm);
                if (!isMoto && !isBus && !isLoad && widthCm > 10.0 && lengthCm > 10.0)
                {
                    double reqW = isAcc ? ctx.Cfg.ParkingAccessibleWidthCm : ctx.Cfg.ParkingStandardWidthCm;
                    double reqL = isAcc ? ctx.Cfg.ParkingAccessibleLengthCm : ctx.Cfg.ParkingStandardLengthCm;
                    if (widthCm < reqW - 1.5 || lengthCm < reqL - 1.5)
                    {
                        sizeFails++;
                        failIds.Add(id);
                        sink.Add("WARNING", LAYER_L5, "CODE-60-PARKING-SIZE", defaultSeries,
                            string.Format(CultureInfo.InvariantCulture, "[§60/無障礙] 車位尺寸不足 {0:0}×{1:0} cm（實測 {2:F0}×{3:F0} cm）：{4}", reqW, reqL, widthCm, lengthCm, sym != null ? sym.Name : fi.Name),
                            "車位類型：" + typeText,
                            "確認是否為斜向車位或調整車位尺寸達法規下限。",
                            elementIds: new[] { id });
                    }
                }

                if (parkRay != null && rayIdx < 200)
                {
                    rayIdx++;
                    BoundingBoxXYZ bb = fi.get_BoundingBox(null);
                    if (bb != null)
                    {
                        double reqClearCm = isBus ? ctx.Cfg.ParkingBusClearHeightCm : (isLoad ? ctx.Cfg.ParkingLoadingClearHeightCm : (isMoto ? 190.0 : ctx.Cfg.ParkingMinClearHeightCm));
                        XYZ center = new XYZ(0.5 * (bb.Min.X + bb.Max.X), 0.5 * (bb.Min.Y + bb.Max.Y), bb.Min.Z + 0.3);
                        IList<ReferenceWithContext> refs = parkRay.Find(center, XYZ.BasisZ);
                        if (refs != null)
                        {
                            foreach (ReferenceWithContext rc in refs)
                            {
                                double clearCm = RevitCompat.FeetToCm(rc.Proximity + 0.3);
                                if (clearCm > 30.0 && clearCm < reqClearCm - 0.5)
                                {
                                    clearFails++;
                                    failIds.Add(id);
                                    long hitId = rc.GetReference().ElementId.GetIdVal();
                                    Element hitElem = hitId > 0 ? ctx.Doc.GetElement(rc.GetReference().ElementId) : null;
                                    string hitDesc = (hitElem != null && ctx.Spatial != null) ? ctx.Spatial.BuildElementDesc(hitElem) : "";
                                    sink.Add("WARNING", LAYER_L5, "CODE-62-PARKING-CLEARANCE", defaultSeries,
                                        string.Format(CultureInfo.InvariantCulture, "[§62] 車位上方淨高不足 {0:0} cm（實測 {1:F1} cm）：{2}", reqClearCm, clearCm, sym != null ? sym.Name : fi.Name),
                                        "上方障礙：" + (string.IsNullOrEmpty(hitDesc) ? "構造／管線構件" : hitDesc) + "（含結構梁／版／天花／MEP 幹管）",
                                        "核對梁底或管線底高程，確保停車空間淨高符合 §62。",
                                        elementIds: hitId > 0 ? new[] { id, hitId } : new[] { id });
                                    break;
                                }
                                if (clearCm > 30.0) break;
                            }
                        }
                    }
                }
            }

            int totalCars = stdCars + accCars;
            if (effAreaM2 > 10.0 && reqStatutoryCars > 0 && totalCars < reqStatutoryCars)
            {
                countFails++;
                sink.Add("WARNING", LAYER_L5, "CODE-59-PARKING-COUNT", defaultSeries,
                    string.Format(CultureInfo.InvariantCulture, "[§59] 汽車位數({0})低於依第{1}類面積估算之法定需求({2} 輛)", totalCars, ctx.Cfg.ParkingUsageCategory, reqStatutoryCars),
                    string.Format(CultureInfo.InvariantCulture, "已排除免計面積後可計面積約 {0:F0} m²（{1}）", effAreaM2, ctx.Cfg.IsUrbanPlanning ? "都市計畫內" : "都市計畫外"),
                    "核對免計面積項目、多用途計算或增設停車位。", null, location: "全案停車空間");
            }

            int reqAccCars = totalCars > 0 ? Math.Max(1, (int)Math.Ceiling(totalCars * ctx.Cfg.AccessibleParkingMinRatio)) : 0;
            if (totalCars > 0 && accCars < reqAccCars)
            {
                countFails++;
                sink.Add("WARNING", LAYER_L5, "CODE-167-ACCESSIBLE-PARKING", defaultSeries,
                    string.Format(CultureInfo.InvariantCulture, "[§167-6] 無障礙汽車位數({0})低於比例估算需求({1} 輛)", accCars, reqAccCars),
                    string.Format(CultureInfo.InvariantCulture, "總汽車位={0}，預設最低比例={1:P1}", totalCars, ctx.Cfg.AccessibleParkingMinRatio),
                    "確認行動不便者專用車位標示與數量是否符合 §167-6。", null, location: "全案無障礙停車空間");
            }

            int totalFails = sizeFails + clearFails + countFails;
            if (totalFails > 0) regFailures++;
            string summary = string.Format(CultureInfo.InvariantCulture,
                "車位 {0} 處（一般汽車 {1}、無障礙 {2}、裝卸 {3}、大客車 {4}、機車 {5}）；尺寸異常 {6}、淨高異常 {7}",
                stalls.Count, stdCars, accCars, loading, bus, moto, sizeFails, clearFails);
            string detail = effAreaM2 > 10.0
                ? string.Format(CultureInfo.InvariantCulture, "依可計面積 {0:F0} m² 估算法定汽車 {1} 輛、無障礙 {2} 輛。", effAreaM2, reqStatutoryCars, reqAccCars)
                : "模型無閉合房間可自動推估 §59 法定輛數，已完成實尺寸與 3D 淨高掃描。";

            record("建技規 §59·§60·§62·§167-6", "停車空間", "停車位尺寸、法定數量與淨高",
                totalFails > 0 ? "WARNING" : "PASS", stalls.Count, totalFails,
                string.Format(CultureInfo.InvariantCulture, "一般 250×550／無障礙 350×550 cm／淨高 ≥ {0:0} cm", ctx.Cfg.ParkingMinClearHeightCm),
                summary, detail, failIds, failIds.Count == 0 && countFails > 0 ? new[] { "全案停車空間" } : null);
        }

        private static void GetParkingRuleParams(int cat, bool urban, out double freeM2, out double perCarM2)
        {
            switch (cat)
            {
                case 2: freeM2 = 500.0; perCarM2 = urban ? 150.0 : 300.0; break;
                case 3: freeM2 = 500.0; perCarM2 = urban ? 200.0 : 350.0; break;
                case 4: freeM2 = 500.0; perCarM2 = urban ? 250.0 : 350.0; break;
                default: freeM2 = 300.0; perCarM2 = urban ? 150.0 : 250.0; break;
            }
        }

        private static void MeasureParkingDimensionsCm(FamilyInstance fi, ElementType sym, out double widthCm, out double lengthCm)
        {
            double pW = ReadLengthCm(fi, sym, new[] { BuiltInParameter.FAMILY_WIDTH_PARAM, BuiltInParameter.GENERIC_WIDTH }, new[] { "寬度", "車位寬", "Width", "W" });
            double pL = ReadLengthCm(fi, sym, new[] { BuiltInParameter.FAMILY_HEIGHT_PARAM, BuiltInParameter.GENERIC_HEIGHT }, new[] { "長度", "車位長", "Length", "L", "Depth" });
            if (pW > 40.0 && pL > 40.0)
            {
                widthCm = Math.Min(pW, pL);
                lengthCm = Math.Max(pW, pL);
                return;
            }

            BoundingBoxXYZ bb = fi.get_BoundingBox(null);
            if (bb != null)
            {
                Transform inv = fi.GetTransform().Inverse;
                XYZ[] corners = new[]
                {
                    inv.OfPoint(new XYZ(bb.Min.X, bb.Min.Y, bb.Min.Z)),
                    inv.OfPoint(new XYZ(bb.Max.X, bb.Min.Y, bb.Min.Z)),
                    inv.OfPoint(new XYZ(bb.Min.X, bb.Max.Y, bb.Min.Z)),
                    inv.OfPoint(new XYZ(bb.Max.X, bb.Max.Y, bb.Min.Z))
                };
                double minX = corners.Min(c => c.X), maxX = corners.Max(c => c.X);
                double minY = corners.Min(c => c.Y), maxY = corners.Max(c => c.Y);
                double dxCm = RevitCompat.FeetToCm(maxX - minX);
                double dyCm = RevitCompat.FeetToCm(maxY - minY);
                widthCm = Math.Min(dxCm, dyCm);
                lengthCm = Math.Max(dxCm, dyCm);
                return;
            }
            widthCm = 0.0;
            lengthCm = 0.0;
        }

        // =========================================================================
        // 10. §62 / §32 梁下淨高 3D 射線檢討
        // =========================================================================
        private static void CheckBeamClearHeight3D(
            ModelContext ctx,
            ref int regFailures,
            RecordCodeCheckFn record,
            FourLayerAuditEngine.IssueSink sink)
        {
            double reqMm = ctx.LegacyReg.BeamMinClearHeightMm > 0 ? ctx.LegacyReg.BeamMinClearHeightMm : 2100.0;
            if (!ctx.Run3DRaycast || ctx.RaycastView3D == null)
            {
                record("建技規 §62·§32", "結構與空間淨高", "梁下淨高檢討 (3D 射線)", "MANUAL", 0, 0,
                    string.Format(CultureInfo.InvariantCulture, "≥ {0:0} mm", reqMm),
                    ctx.Run3DRaycast ? "模型缺少正交 3D 視圖，無法執行梁下射線" : "使用者取消勾選 3D 射線檢查",
                    "支援偵測主模型與已載入連結結構模型之梁下淨高。", null);
                return;
            }

            List<Level> targetLevels = new List<Level>();
            if (ctx.LegacyReg.BeamClearHeightLevels != null && ctx.LegacyReg.BeamClearHeightLevels.Count > 0)
            {
                HashSet<string> wanted = new HashSet<string>(ctx.LegacyReg.BeamClearHeightLevels, StringComparer.OrdinalIgnoreCase);
                targetLevels = ctx.Levels.Where(l => wanted.Contains(l.Name)).ToList();
            }
            if (targetLevels.Count == 0 && ctx.Levels.Count > 0)
            {
                targetLevels = ctx.Levels.Where(l => l.Elevation < -0.1).Take(2).ToList();
                Level firstAbove = ctx.Levels.FirstOrDefault(l => l.Elevation >= -0.1);
                if (firstAbove != null) targetLevels.Add(firstAbove);
                if (targetLevels.Count == 0) targetLevels.Add(ctx.Levels[0]);
            }

            List<Tuple<string, double, double>> levelBands = new List<Tuple<string, double, double>>();
            foreach (Level tl in targetLevels)
            {
                int idx = ctx.Levels.FindIndex(l => l.Id == tl.Id);
                double upperZ = (idx >= 0 && idx + 1 < ctx.Levels.Count) ? ctx.Levels[idx + 1].Elevation + 1.0 : tl.Elevation + 18.0;
                levelBands.Add(Tuple.Create(tl.Name, tl.Elevation + 0.5, upperZ));
            }

            List<Tuple<long, string, XYZ, XYZ, string>> candidateBeams = new List<Tuple<long, string, XYZ, XYZ, string>>();
            CollectBeamsFromDoc(ctx.Doc, Transform.Identity, "主模型", levelBands, candidateBeams);
            foreach (RevitLinkInstance lnk in ctx.LoadedLinks)
            {
                Document lDoc = lnk.GetLinkDocument();
                if (lDoc == null) continue;
                CollectBeamsFromDoc(lDoc, lnk.GetTotalTransform() ?? Transform.Identity, lnk.Name, levelBands, candidateBeams);
            }

            if (candidateBeams.Count == 0)
            {
                record("建技規 §62·§32", "結構與空間淨高", "梁下淨高檢討 (3D 射線)", "MANUAL", 0, 0,
                    string.Format(CultureInfo.InvariantCulture, "≥ {0:0} mm", reqMm),
                    "目標樓層 (" + string.Join("、", targetLevels.Select(l => l.Name)) + ") 未檢出結構梁",
                    "確認結構梁模型是否已建立或連結並載入。", null);
                return;
            }

            ElementMulticategoryFilter floorFilter = new ElementMulticategoryFilter(new[] { BuiltInCategory.OST_Floors });
            ReferenceIntersector floorRay = new ReferenceIntersector(floorFilter, FindReferenceTarget.Element, ctx.RaycastView3D)
            {
                FindReferencesInRevitLinks = true
            };

            int checkedCount = 0;
            int fails = 0;
            double globalMinMm = double.MaxValue;
            List<long> failIds = new List<long>();
            List<string> beamSampleLocs = new List<string>();

            foreach (var beam in candidateBeams.Take(250))
            {
                checkedCount++;
                double beamMinMm = double.MaxValue;
                foreach (double t in new[] { 0.25, 0.5, 0.75 })
                {
                    XYZ p = beam.Item3 + (beam.Item4 - beam.Item3) * t;
                    IList<ReferenceWithContext> refs = floorRay.Find(p, -XYZ.BasisZ);
                    if (refs == null) continue;
                    foreach (ReferenceWithContext rc in refs)
                    {
                        double mm = RevitCompat.FeetToMm(rc.Proximity);
                        if (mm > 150.0 && mm < 9000.0)
                        {
                            if (mm < beamMinMm) beamMinMm = mm;
                            break;
                        }
                    }
                }
                if (beamMinMm < double.MaxValue && beamMinMm < globalMinMm) globalMinMm = beamMinMm;
                if (beamMinMm < reqMm - 1.0)
                {
                    fails++;
                    if (beam.Item5 == "主模型") failIds.Add(beam.Item1);
                    XYZ midPt = 0.5 * (beam.Item3 + beam.Item4);
                    SpatialResolution bLoc = ctx.Spatial != null ? ctx.Spatial.ResolvePoint(midPt) : new SpatialResolution();
                    string locDisplay = !string.IsNullOrEmpty(bLoc.Location) ? bLoc.Location : ("來源：" + beam.Item5);
                    if (beamSampleLocs.Count < 6 && !string.IsNullOrEmpty(bLoc.Location) && !beamSampleLocs.Contains(bLoc.Location))
                    {
                        beamSampleLocs.Add(bLoc.Location);
                    }
                    if (fails <= 30)
                    {
                        sink.Add("WARNING", LAYER_L5, "CODE-62-BEAM-CLEAR", "MODEL",
                            string.Format(CultureInfo.InvariantCulture, "[§62/§32] 梁下淨高不足 {0:0} mm（實測 {1:F0} mm）：{2}", reqMm, beamMinMm, beam.Item2),
                            string.Format(CultureInfo.InvariantCulture, "來源：{0} ｜ 位置：{1}", beam.Item5, locDisplay),
                            "確認該處是否屬設備夾層、非通道上方或需調整結構梁深與高程。",
                            elementIds: beam.Item5 == "主模型" ? new[] { beam.Item1 } : null,
                            location: locDisplay,
                            level: bLoc.Level,
                            roomName: bLoc.RoomName,
                            gridRef: bLoc.GridRef,
                            elementDesc: beam.Item2,
                            worldPoint: midPt);
                    }
                }
            }

            if (fails > 0) regFailures++;
            record("建技規 §62·§32", "結構與空間淨高", "梁下淨高檢討 (3D 射線)", fails > 0 ? "WARNING" : "PASS",
                checkedCount, fails,
                string.Format(CultureInfo.InvariantCulture, "≥ {0:0} mm", reqMm),
                fails > 0
                    ? string.Format(CultureInfo.InvariantCulture, "檢查 {0} 支梁，{1} 支低於 {2:0} mm（最小 {3:F0} mm）", checkedCount, fails, reqMm, globalMinMm < double.MaxValue ? globalMinMm : 0)
                    : string.Format(CultureInfo.InvariantCulture, "檢查 {0} 支梁（最小 {1:F0} mm），全數合格", checkedCount, globalMinMm < double.MaxValue ? globalMinMm : 0),
                "掃描樓層：" + string.Join("、", targetLevels.Select(l => l.Name)) + "（含已載入連結結構梁與樓板）。",
                failIds,
                beamSampleLocs);
        }

        private static void CollectBeamsFromDoc(
            Document srcDoc,
            Transform tr,
            string sourceLabel,
            List<Tuple<string, double, double>> bands,
            List<Tuple<long, string, XYZ, XYZ, string>> outList)
        {
            IEnumerable<FamilyInstance> beams = new FilteredElementCollector(srcDoc)
                .OfCategory(BuiltInCategory.OST_StructuralFraming)
                .WhereElementIsNotElementType()
                .OfType<FamilyInstance>();

            foreach (FamilyInstance b in beams)
            {
                if (outList.Count >= 500) break;
                BoundingBoxXYZ bb = b.get_BoundingBox(null);
                if (bb == null) continue;
                XYZ bMin = tr.OfPoint(bb.Min);
                XYZ bMax = tr.OfPoint(bb.Max);
                double zBot = Math.Min(bMin.Z, bMax.Z);

                bool inBand = bands.Any(bd => zBot >= bd.Item2 && zBot <= bd.Item3);
                if (!inBand) continue;

                XYZ p0, p1;
                if (b.Location is LocationCurve lc && lc.Curve != null)
                {
                    XYZ s = tr.OfPoint(lc.Curve.GetEndPoint(0));
                    XYZ e = tr.OfPoint(lc.Curve.GetEndPoint(1));
                    p0 = new XYZ(s.X, s.Y, zBot);
                    p1 = new XYZ(e.X, e.Y, zBot);
                }
                else
                {
                    double yMid = 0.5 * (bMin.Y + bMax.Y);
                    p0 = new XYZ(bMin.X, yMid, zBot);
                    p1 = new XYZ(bMax.X, yMid, zBot);
                }
                outList.Add(Tuple.Create(b.Id.GetIdVal(), b.Name ?? "Beam", p0, p1, sourceLabel));
            }
        }

        // =========================================================================
        // 11. §92 / §95 走廊淨寬與直通樓梯數量檢討
        // =========================================================================
        private static void CheckCorridorAndEgressStairs(
            ModelContext ctx,
            ref int regFailures,
            RecordCodeCheckFn record,
            FourLayerAuditEngine.IssueSink sink)
        {
            string defaultSeries = string.IsNullOrWhiteSpace(ctx.Rules.DefaultPlanSeries) ? "PLAN" : ctx.Rules.DefaultPlanSeries;
            List<Room> corridors = ctx.PlacedRooms.Where(r => MatchesAny(r.Name, ctx.Cfg.CorridorKeywords)).ToList();

            int fails = 0;
            List<long> failIds = new List<long>();
            List<string> extraLocs = new List<string>();
            double minFoundMm = double.MaxValue;
            double reqSingleMm = ctx.Cfg.CorridorSingleSidedMinWidthMm;
            double reqDoubleMm = ctx.Cfg.CorridorDoubleSidedMinWidthMm;

            SpatialElementBoundaryOptions bOpts = new SpatialElementBoundaryOptions();
            foreach (Room cor in corridors)
            {
                long cid = cor.Id.GetIdVal();
                string lvlName = GetLevelName(ctx, cor.LevelId.GetIdVal());
                string cLabel = GetRoomLabel(cor);

                double widthMm = ComputeCorridorMinWidthMm(cor, bOpts, out string method);
                if (widthMm > 10.0 && widthMm < minFoundMm) minFoundMm = widthMm;

                if (widthMm > 10.0 && widthMm < reqSingleMm - 2.0)
                {
                    fails++;
                    failIds.Add(cid);
                    sink.Add("WARNING", LAYER_L5, "CODE-92-CORRIDOR-WIDTH", defaultSeries,
                        string.Format(CultureInfo.InvariantCulture, "[§92] 走廊淨寬不足 {0:0} mm（實測 {1:F0} mm）：{2} {3}", reqSingleMm, widthMm, lvlName, cLabel),
                        string.Format(CultureInfo.InvariantCulture, "計算方式：{0}（若為兩側有居室走廊，基準需達 {1:0} mm）", method, reqDoubleMm),
                        "調整隔間牆位置以符合 §92 走廊寬度規範。",
                        elementIds: new[] { cid });
                }
                else if (widthMm >= reqSingleMm - 2.0 && widthMm < reqDoubleMm - 2.0)
                {
                    // Flag advisory if below double-sided corridor width
                    sink.Add("INFO", LAYER_L5, "CODE-92-CORRIDOR-WIDTH", defaultSeries,
                        string.Format(CultureInfo.InvariantCulture, "[§92 提醒] 走廊寬 {0:F0} mm（介於單側 {1:0} 與雙側 {2:0} mm 間）：{3} {4}", widthMm, reqSingleMm, reqDoubleMm, lvlName, cLabel),
                        "請確認該走廊是否僅單側設居室；若兩側皆設居室須 ≥ " + reqDoubleMm + " mm。",
                        "依實際兩側居室配置覆核走廊寬度。",
                        elementIds: new[] { cid });
                }
            }

            // §95 Two direct stairs check per above-ground floor
            int aboveGroundLevels = ctx.Levels.Count(l => l.Elevation >= -0.05);
            int stairCountFails = 0;
            double floorAreaTrigM2 = string.Equals(ctx.Cfg.OccupancyProfile, "residential", StringComparison.OrdinalIgnoreCase) ? 400.0 : 200.0;
            foreach (Level lvl in ctx.Levels.Where(l => l.Elevation >= -0.05))
            {
                long lid = lvl.Id.GetIdVal();
                double habArea = ctx.PlacedRooms
                    .Where(r => r.LevelId.GetIdVal() == lid && !MatchesAny(r.Name, ctx.Cfg.NonHabitableRoomKeywords))
                    .Sum(r => RevitCompat.SqFeetToSqMeters(r.Area));

                int touchingStairs = ctx.StairsList.Count(st =>
                {
                    BoundingBoxXYZ sbb = st.get_BoundingBox(null);
                    return sbb != null && sbb.Min.Z <= lvl.Elevation + 1.5 && sbb.Max.Z >= lvl.Elevation - 1.5;
                });

                if ((habArea > floorAreaTrigM2 || aboveGroundLevels >= 8) && habArea > 10.0 && touchingStairs < 2)
                {
                    stairCountFails++;
                    fails++;
                    string sLoc = lvl.Name + "（直通梯不足）";
                    extraLocs.Add(sLoc);
                    sink.Add("WARNING", LAYER_L5, "CODE-95-STAIR-COUNT", defaultSeries,
                        string.Format(CultureInfo.InvariantCulture, "[§95] {0} 直通樓梯僅 {1} 座（應設 ≥ 2 座）：居室面積 {2:F0} m²", lvl.Name, touchingStairs, habArea),
                        string.Format(CultureInfo.InvariantCulture, "地上總層數約 {0} 層，依 §95 檢核雙向逃生條件。", aboveGroundLevels),
                        "確認連結模型樓梯或補設第二座直通安全梯。", null, location: sLoc);
                }
            }

            if (fails > 0) regFailures++;
            List<string> mergedLocs = ctx.Spatial != null && failIds.Count > 0
                ? ctx.Spatial.DescribeSampleElements(failIds, 5)
                : new List<string>();
            foreach (string el in extraLocs)
            {
                if (mergedLocs.Count < 6 && !mergedLocs.Contains(el)) mergedLocs.Add(el);
            }
            string status = fails > 0 ? "WARNING" : (corridors.Count == 0 && stairCountFails == 0 ? "MANUAL" : "PASS");
            record("建技規 §92·§95", "避難與動線", "走廊淨寬與直通樓梯數量", status,
                corridors.Count, fails,
                string.Format(CultureInfo.InvariantCulture, "走廊 單側≥{0:0}／雙側≥{1:0} mm；§95 兩座直通梯", reqSingleMm, reqDoubleMm),
                corridors.Count > 0
                    ? string.Format(CultureInfo.InvariantCulture, "分析 {0} 處走廊（最小 {1:F0} mm）；直通梯檢討異常 {2} 層", corridors.Count, minFoundMm < double.MaxValue ? minFoundMm : 0, stairCountFails)
                    : ("模型未標示含走廊關鍵字之 Room；直通梯異常 " + stairCountFails + " 層"),
                "採 Segment-First 平行牆線段配對算法量測走廊淨寬。",
                failIds,
                mergedLocs.Count > 0 ? mergedLocs : null);
        }

        private static double ComputeCorridorMinWidthMm(Room cor, SpatialElementBoundaryOptions bOpts, out string method)
        {
            List<Tuple<XYZ, XYZ, double>> segs = new List<Tuple<XYZ, XYZ, double>>();
            try
            {
                IList<IList<BoundarySegment>> loops = cor.GetBoundarySegments(bOpts);
                if (loops != null)
                {
                    foreach (IList<BoundarySegment> loop in loops)
                    {
                        foreach (BoundarySegment s in loop)
                        {
                            Curve c = s.GetCurve();
                            if (c == null) continue;
                            XYZ a = new XYZ(c.GetEndPoint(0).X, c.GetEndPoint(0).Y, 0);
                            XYZ b = new XYZ(c.GetEndPoint(1).X, c.GetEndPoint(1).Y, 0);
                            double len = a.DistanceTo(b);
                            if (len >= 0.8) segs.Add(Tuple.Create(a, b, len));
                        }
                    }
                }
            }
            catch { }

            double cos5 = Math.Cos(5.0 * Math.PI / 180.0);
            double minWidthFt = double.MaxValue;
            for (int i = 0; i < segs.Count; i++)
            {
                XYZ a1 = segs[i].Item1, b1 = segs[i].Item2;
                double len1 = segs[i].Item3;
                XYZ dir1 = (b1 - a1) / len1;
                for (int j = i + 1; j < segs.Count; j++)
                {
                    XYZ a2 = segs[j].Item1, b2 = segs[j].Item2;
                    double len2 = segs[j].Item3;
                    XYZ dir2 = (b2 - a2) / len2;
                    if (Math.Abs(dir1.DotProduct(dir2)) < cos5) continue;

                    XYZ mid2 = 0.5 * (a2 + b2);
                    XYZ v = mid2 - a1;
                    double proj = v.DotProduct(dir1);
                    double perpFt = Math.Sqrt(Math.Max(0.0, v.GetLength() * v.GetLength() - proj * proj));
                    double perpMm = RevitCompat.FeetToMm(perpFt);
                    if (perpMm <= 100.0 || perpMm > 15000.0) continue;

                    double p2a = (a2 - a1).DotProduct(dir1);
                    double p2b = (b2 - a1).DotProduct(dir1);
                    double ovMin = Math.Max(0.0, Math.Min(p2a, p2b));
                    double ovMax = Math.Min(len1, Math.Max(p2a, p2b));
                    if (ovMax - ovMin <= 0.3) continue;

                    double avgLen = 0.5 * (len1 + len2);
                    if (avgLen / perpFt < 0.8) continue;

                    if (perpFt < minWidthFt) minWidthFt = perpFt;
                }
            }

            if (minWidthFt < double.MaxValue)
            {
                method = "boundary_accurate (平行牆線段)";
                return RevitCompat.FeetToMm(minWidthFt);
            }

            BoundingBoxXYZ bb = cor.get_BoundingBox(null);
            method = "bbox_estimate (外框估算)";
            if (bb != null)
            {
                return RevitCompat.FeetToMm(Math.Min(bb.Max.X - bb.Min.X, bb.Max.Y - bb.Min.Y));
            }
            return 0.0;
        }

        // =========================================================================
        // 12. §100 / §101 + 消防 §4 / §28 / §188 排煙窗有效面積與無開口樓層
        // =========================================================================
        private static void CheckSmokeAndFloorOpenings(
            ModelContext ctx,
            ref int regFailures,
            RecordCodeCheckFn record,
            FourLayerAuditEngine.IssueSink sink)
        {
            string defaultSeries = string.IsNullOrWhiteSpace(ctx.Rules.DefaultPlanSeries) ? "PLAN" : ctx.Rules.DefaultPlanSeries;
            List<Level> targetLevels = new List<Level>();
            if (ctx.LegacyReg.SmokeExhaustLevels != null && ctx.LegacyReg.SmokeExhaustLevels.Count > 0)
            {
                HashSet<string> wanted = new HashSet<string>(ctx.LegacyReg.SmokeExhaustLevels, StringComparer.OrdinalIgnoreCase);
                targetLevels = ctx.Levels.Where(l => wanted.Contains(l.Name)).ToList();
            }
            if (targetLevels.Count == 0)
            {
                HashSet<long> lvlIds = new HashSet<long>(ctx.PlacedRooms
                    .Where(r => !MatchesAny(r.Name, ctx.Cfg.NonHabitableRoomKeywords) && RevitCompat.SqFeetToSqMeters(r.Area) > ctx.Cfg.SmokeWindowRoomAreaThresholdM2)
                    .Select(r => r.LevelId.GetIdVal()));
                targetLevels = ctx.Levels.Where(l => lvlIds.Contains(l.Id.GetIdVal())).Take(8).ToList();
            }

            HashSet<long> targetLvlIds = new HashSet<long>(targetLevels.Select(l => l.Id.GetIdVal()));
            List<Room> largeRooms = ctx.PlacedRooms
                .Where(r => (targetLvlIds.Count == 0 || targetLvlIds.Contains(r.LevelId.GetIdVal()))
                         && !MatchesAny(r.Name, ctx.Cfg.NonHabitableRoomKeywords)
                         && RevitCompat.SqFeetToSqMeters(r.Area) > ctx.Cfg.SmokeWindowRoomAreaThresholdM2)
                .ToList();

            SpatialElementBoundaryOptions bOpts = new SpatialElementBoundaryOptions();
            int smokeFails = 0;
            int zoneFails = 0;
            int windowlessFails = 0;
            List<long> failIds = new List<long>();

            foreach (Room r in largeRooms)
            {
                long rid = r.Id.GetIdVal();
                double areaM2 = RevitCompat.SqFeetToSqMeters(r.Area);
                string rLabel = GetRoomLabel(r);
                string lvlName = GetLevelName(ctx, r.LevelId.GetIdVal());

                if (areaM2 > ctx.Cfg.SmokeZoneMaxAreaM2)
                {
                    zoneFails++;
                    failIds.Add(rid);
                    sink.Add("WARNING", LAYER_L5, "CODE-101-SMOKE-ZONE", defaultSeries,
                        string.Format(CultureInfo.InvariantCulture, "[§101/消防§188] 單室面積 {0:F0} m² > {1:0} m²，須以防煙壁區劃：{2} {3}", areaM2, ctx.Cfg.SmokeZoneMaxAreaM2, lvlName, rLabel),
                        "須自天花板下垂 50 cm 以上不燃材料防煙壁分割為每 500 m² 以內區劃。",
                        "檢視防火/防煙區劃分隔圖。", elementIds: new[] { rid });
                }

                double ceilCm = GetRoomParamHeightCm(ctx, r);
                if (ceilCm <= 50.0) ceilCm = 300.0;
                double bandBottomCm = Math.Max(0.0, ceilCm - ctx.Cfg.SmokeZoneBandHeightCm);

                HashSet<long> wallIds = new HashSet<long>();
                try
                {
                    IList<IList<BoundarySegment>> loops = r.GetBoundarySegments(bOpts);
                    if (loops != null)
                        foreach (var lp in loops)
                            foreach (var s in lp)
                                if (s.ElementId != null && s.ElementId.GetIdVal() > 0) wallIds.Add(s.ElementId.GetIdVal());
                }
                catch { }

                HashSet<long> seenWin = new HashSet<long>();
                double effSmokeM2 = 0.0;
                foreach (long wId in wallIds)
                {
                    if (!ctx.OpeningsByWallId.TryGetValue(wId, out List<OpeningRecord> ops)) continue;
                    foreach (OpeningRecord op in ops)
                    {
                        if (!op.IsExteriorWall || !op.IsGlassOrWindow || !seenWin.Add(op.Id)) continue;
                        double topCm = Math.Min(op.SillCm + op.HeightCm, ceilCm);
                        double botCm = Math.Max(op.SillCm, bandBottomCm);
                        double inBandH = Math.Max(0.0, topCm - botCm);
                        double factor = ResolveSmokeWindowFactor(op.TypeAndFamilyName);
                        effSmokeM2 += ((op.WidthCm * inBandH) / 10000.0) * factor;
                    }
                }

                double reqSmokeM2 = areaM2 * ctx.Cfg.SmokeWindowMinAreaRatio;
                if (effSmokeM2 < reqSmokeM2 - 0.01)
                {
                    smokeFails++;
                    failIds.Add(rid);
                    sink.Add("WARNING", LAYER_L5, "CODE-101-SMOKE-WINDOW", defaultSeries,
                        string.Format(CultureInfo.InvariantCulture, "[§101/無窗居室] 天花下 {0:0}cm 排煙窗有效面積不足 {1:P0}（{2} {3}）", ctx.Cfg.SmokeZoneBandHeightCm, ctx.Cfg.SmokeWindowMinAreaRatio, lvlName, rLabel),
                        string.Format(CultureInfo.InvariantCulture, "有效排煙 {0:F2} m² / 需求 {1:F2} m²（房間 {2:F1} m²，若已設機械排煙請確認免計）", effSmokeM2, reqSmokeM2, areaM2),
                        "改用推射/平開窗、抬高窗頂至天花下80cm內，或確認機械排煙系統（≥120 m³/min）。",
                        elementIds: new[] { rid });
                }
            }

            // 消防 §4 無開口樓層檢核（全層面積 >= 1000 m²）
            List<string> windowlessLocs = new List<string>();
            foreach (Level lvl in ctx.Levels)
            {
                long lid = lvl.Id.GetIdVal();
                double floorAreaM2 = ctx.PlacedRooms.Where(r => r.LevelId.GetIdVal() == lid).Sum(r => RevitCompat.SqFeetToSqMeters(r.Area));
                if (floorAreaM2 < ctx.Cfg.WindowlessFloorAreaThresholdM2) continue;

                double effOpenM2 = 0.0;
                foreach (OpeningRecord w in ctx.Windows)
                {
                    if (w.LevelId != lid || !w.IsExteriorWall) continue;
                    if (w.WidthCm >= 50.0 && w.HeightCm >= 50.0 && w.SillCm <= 120.0 && ResolveSmokeWindowFactor(w.TypeAndFamilyName) > 0.0)
                    {
                        effOpenM2 += (w.WidthCm * w.HeightCm) / 10000.0;
                    }
                }
                double reqFloorOpenM2 = floorAreaM2 * ctx.Cfg.WindowlessFloorOpeningRatio;
                if (effOpenM2 < reqFloorOpenM2 - 0.05)
                {
                    windowlessFails++;
                    string wLoc = lvl.Name + "（全層外牆開口）";
                    windowlessLocs.Add(wLoc);
                    sink.Add("WARNING", LAYER_L5, "CODE-FIRE4-WINDOWLESS-FLOOR", defaultSeries,
                        string.Format(CultureInfo.InvariantCulture, "[消防§4+§28③] 疑似無開口樓層：{0}（有效開口 {1:F2} m² < 1/30 樓地板 {2:F2} m²）", lvl.Name, effOpenM2, reqFloorOpenM2),
                        string.Format(CultureInfo.InvariantCulture, "該層房間面積 {0:F0} m²（≥ {1:0} m²），達消防設置標準無開口樓層排煙義務門檻。", floorAreaM2, ctx.Cfg.WindowlessFloorAreaThresholdM2),
                        "核對大型搶救開口(直徑≥1m或75×120cm)與機械排煙設備配置。", null, location: wLoc);
                }
            }

            int totalFails = smokeFails + zoneFails + windowlessFails;
            if (totalFails > 0) regFailures++;
            List<string> mergedSmokeLocs = ctx.Spatial != null && failIds.Count > 0
                ? ctx.Spatial.DescribeSampleElements(failIds, 5)
                : new List<string>();
            foreach (string wl in windowlessLocs)
            {
                if (mergedSmokeLocs.Count < 6 && !mergedSmokeLocs.Contains(wl)) mergedSmokeLocs.Add(wl);
            }
            string status = totalFails > 0 ? "WARNING" : (largeRooms.Count == 0 ? "MANUAL" : "PASS");
            record("建技規 §100·§101／消防 §4·§28", "防煙與排煙", "排煙窗有效面積與無開口樓層", status,
                largeRooms.Count, totalFails,
                string.Format(CultureInfo.InvariantCulture, ">50m² 天花下{0:0}cm≥2%／區劃≤{1:0}m²／無開口<1/30", ctx.Cfg.SmokeZoneBandHeightCm, ctx.Cfg.SmokeZoneMaxAreaM2),
                largeRooms.Count > 0
                    ? string.Format(CultureInfo.InvariantCulture, "檢討 {0} 間大於 50 m² 居室：排煙不足 {1}、區劃超限 {2}、無開口層 {3}", largeRooms.Count, smokeFails, zoneFails, windowlessFails)
                    : "未檢出大於 50 m² 居室 Room",
                "窗型係數：推射/平開=1.0、橫拉/百葉=0.5、固定=0（無機械排煙假設；採機械排煙者請人工豁免）。",
                failIds,
                mergedSmokeLocs.Count > 0 ? mergedSmokeLocs : null);
        }

        private static double ResolveSmokeWindowFactor(string name)
        {
            if (MatchesAny(name, new[] { "固定", "景觀", "Fixed", "Picture" })) return 0.0;
            if (MatchesAny(name, new[] { "橫拉", "推拉", "百葉", "Sliding", "Hung", "Louver" })) return 0.5;
            return 1.0;
        }

        // =========================================================================
        // 13. §167 / §167-1 無障礙門扇淨寬與坡道檢討
        // =========================================================================
        private static void CheckAccessibleDoorsAndRamps(
            ModelContext ctx,
            ref int regFailures,
            RecordCodeCheckFn record,
            FourLayerAuditEngine.IssueSink sink)
        {
            string defaultSeries = string.IsNullOrWhiteSpace(ctx.Rules.DefaultPlanSeries) ? "PLAN" : ctx.Rules.DefaultPlanSeries;
            List<OpeningRecord> validDoors = ctx.Doors
                .Where(d => d.WidthCm > 10.0 && !MatchesAny(d.TypeAndFamilyName, ctx.Cfg.ServiceDoorExcludeKeywords))
                .ToList();

            int doorFails = 0;
            int rampFails = 0;
            List<long> failIds = new List<long>();

            foreach (OpeningRecord d in validDoors)
            {
                bool isEntranceOrAcc = MatchesAny(d.TypeAndFamilyName, ctx.Cfg.AccessibleDoorKeywords) || d.IsExteriorWall;
                double reqCm = isEntranceOrAcc ? ctx.Cfg.AccessibleEntranceDoorMinWidthCm : ctx.Cfg.AccessibleInteriorDoorMinWidthCm;
                if (d.WidthCm < reqCm - 0.5)
                {
                    doorFails++;
                    failIds.Add(d.Id);
                    if (doorFails <= 30)
                    {
                        sink.Add("WARNING", LAYER_L5, "CODE-167-DOOR-WIDTH", defaultSeries,
                            string.Format(CultureInfo.InvariantCulture, "[§167/無障礙] 門扇寬度不足 {0:0} cm（實測 {1:F1} cm）：{2}", reqCm, d.WidthCm, d.TypeAndFamilyName),
                            "已排除機房／管道檢修門（扣門框後須確認實際通行淨寬）",
                            "確認該門扣除門框與門扇厚度後實際通行淨寬是否符合無障礙規範（出入口≥90cm、室內≥80cm）。",
                            elementIds: new[] { d.Id });
                    }
                }
            }

            List<Element> ramps = new FilteredElementCollector(ctx.Doc)
                .OfCategory(BuiltInCategory.OST_Ramps)
                .WhereElementIsNotElementType()
                .ToList();

            double reqMaxInvSlope = ctx.Cfg.RampMaxSlopeRatio > 1e-4 ? (1.0 / ctx.Cfg.RampMaxSlopeRatio) : 12.0;
            foreach (Element r in ramps)
            {
                long rid = r.Id.GetIdVal();
                ElementType rt = ctx.Doc.GetElement(r.GetTypeId()) as ElementType;
                string rTypeName = (rt != null ? rt.Name : r.Name) ?? "斜坡道";
                Parameter slopeP = rt != null ? rt.get_Parameter(BuiltInParameter.RAMP_ATTR_MIN_INV_SLOPE) : null;
                if (slopeP != null && slopeP.StorageType == StorageType.Double)
                {
                    double invSlope = slopeP.AsDouble();
                    if (invSlope > 0.1 && invSlope < reqMaxInvSlope - 0.1)
                    {
                        rampFails++;
                        failIds.Add(rid);
                        sink.Add("WARNING", LAYER_L5, "CODE-167-RAMP-SLOPE", defaultSeries,
                            string.Format(CultureInfo.InvariantCulture, "[§167-1/無障礙] 坡道坡度過陡 1/{0:F1}（應 ≤ 1/{1:0}）：{2}", invSlope, reqMaxInvSlope, rTypeName),
                            "坡道類型：" + rTypeName,
                            "確認是否為車道或調整無障礙坡道坡度至 ≤ 1/12（高差≤20cm者得放寬）。",
                            elementIds: new[] { rid });
                    }
                }
                double rampW = ReadLengthCm(r, rt, new[] { BuiltInParameter.STAIRS_ATTR_TREAD_WIDTH, BuiltInParameter.GENERIC_WIDTH }, new[] { "寬度", "Width" });
                if (rampW > 1.0 && rampW < ctx.Cfg.RampMinWidthCm - 0.5)
                {
                    rampFails++;
                    failIds.Add(rid);
                    sink.Add("WARNING", LAYER_L5, "CODE-167-RAMP-WIDTH", defaultSeries,
                        string.Format(CultureInfo.InvariantCulture, "[§167-1/無障礙] 坡道淨寬不足 {0:0} cm（實測 {1:F1} cm）：{2}", ctx.Cfg.RampMinWidthCm, rampW, rTypeName),
                        "坡道類型：" + rTypeName, "加寬無障礙坡道淨寬至 ≥ 90 cm。",
                        elementIds: new[] { rid });
                }
            }

            int totalChecked = validDoors.Count + ramps.Count;
            int totalFails = doorFails + rampFails;
            if (totalFails > 0) regFailures++;
            string status = totalFails > 0 ? "WARNING" : (totalChecked == 0 ? "MANUAL" : "PASS");
            record("建技規 §167·§167-1", "無障礙設施", "無障礙門扇淨寬與坡道檢討", status, totalChecked, totalFails,
                string.Format(CultureInfo.InvariantCulture, "出入口≥{0:0}／室內≥{1:0} cm；坡道≤1/{2:0}·寬≥{3:0} cm", ctx.Cfg.AccessibleEntranceDoorMinWidthCm, ctx.Cfg.AccessibleInteriorDoorMinWidthCm, reqMaxInvSlope, ctx.Cfg.RampMinWidthCm),
                string.Format(CultureInfo.InvariantCulture, "檢查 {0} 樘門(異常 {1})、{2} 座坡道(異常 {3})", validDoors.Count, doorFails, ramps.Count, rampFails),
                "已排除管道／機房檢修門關鍵字。", failIds);
        }
    }
}
