using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace DrawingAudit.Engine
{
    internal sealed class SpatialLocationResolver
    {
        private readonly Document _doc;
        private readonly List<SpatialLevel> _levels = new List<SpatialLevel>();
        private readonly Dictionary<long, string> _levelNameById = new Dictionary<long, string>();
        private readonly List<SpatialGrid> _grids = new List<SpatialGrid>();
        private readonly List<SpatialRoom> _rooms = new List<SpatialRoom>();
        private readonly Dictionary<long, SpatialRoom> _roomById = new Dictionary<long, SpatialRoom>();
        private readonly Dictionary<string, string> _sheetNameByNumber = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<long, string> _sheetNumberById = new Dictionary<long, string>();
        private readonly Dictionary<long, string> _viewNameById = new Dictionary<long, string>();
        private readonly Dictionary<long, string> _viewSheetNumberById = new Dictionary<long, string>();

        public int LevelsCount => _levels.Count;
        public int GridsCount => _grids.Count;
        public int RoomsCount => _rooms.Count;

        public SpatialLocationResolver(Document doc)
        {
            _doc = doc ?? throw new ArgumentNullException(nameof(doc));
            IndexLevels();
            IndexGrids();
            IndexRooms();
            IndexSheetsAndViews();
        }

        private void IndexLevels()
        {
            foreach (Level lvl in new FilteredElementCollector(_doc).OfClass(typeof(Level)).Cast<Level>())
            {
                if (lvl == null) continue;
                long id = lvl.Id.GetIdVal();
                string name = (lvl.Name ?? "").Trim();
                if (string.IsNullOrEmpty(name)) continue;
                _levelNameById[id] = name;
                _levels.Add(new SpatialLevel
                {
                    Name = name,
                    ElevationMm = RevitCompat.FeetToMm(lvl.Elevation)
                });
            }
        }

        private void IndexGrids()
        {
            foreach (Grid g in new FilteredElementCollector(_doc).OfClass(typeof(Grid)).Cast<Grid>())
            {
                if (g == null) continue;
                string name = (g.Name ?? "").Trim();
                if (string.IsNullOrEmpty(name)) continue;
                try
                {
                    Curve c = g.Curve;
                    if (c == null || !c.IsBound) continue;
                    XYZ p0 = c.GetEndPoint(0);
                    XYZ p1 = c.GetEndPoint(1);
                    double sx = RevitCompat.FeetToMm(p0.X);
                    double sy = RevitCompat.FeetToMm(p0.Y);
                    double ex = RevitCompat.FeetToMm(p1.X);
                    double ey = RevitCompat.FeetToMm(p1.Y);
                    _grids.Add(new SpatialGrid
                    {
                        Name = name,
                        Direction = Math.Abs(ex - sx) < Math.Abs(ey - sy) ? "垂直" : "水平",
                        StartX = sx,
                        StartY = sy,
                        EndX = ex,
                        EndY = ey,
                        Theta = SpatialGrid.ComputeTheta(sx, sy, ex, ey)
                    });
                }
                catch
                {
                    // skip non-standard curve grids safely
                }
            }
        }

        private void IndexRooms()
        {
            foreach (Room r in new FilteredElementCollector(_doc)
                .OfCategory(BuiltInCategory.OST_Rooms)
                .WhereElementIsNotElementType()
                .OfType<Room>())
            {
                if (r == null || r.Location == null || r.Area <= 1e-6) continue;
                long id = r.Id.GetIdVal();
                string lvlName = r.LevelId != null && _levelNameById.TryGetValue(r.LevelId.GetIdVal(), out string ln) ? ln : "";

                Parameter nameParam = r.get_Parameter(BuiltInParameter.ROOM_NAME);
                string roomName = nameParam != null && !string.IsNullOrWhiteSpace(nameParam.AsString())
                    ? nameParam.AsString().Trim()
                    : (r.Name ?? "").Trim();
                string roomNum = (r.Number ?? "").Trim();

                BoundingBoxXYZ bb = null;
                try { bb = r.get_BoundingBox(null); } catch { }
                bool hasBbox = bb != null;
                double minX = hasBbox ? RevitCompat.FeetToMm(bb.Min.X) : 0;
                double minY = hasBbox ? RevitCompat.FeetToMm(bb.Min.Y) : 0;
                double maxX = hasBbox ? RevitCompat.FeetToMm(bb.Max.X) : 0;
                double maxY = hasBbox ? RevitCompat.FeetToMm(bb.Max.Y) : 0;

                bool hasCenter = false;
                double cx = 0, cy = 0;
                if (r.Location is LocationPoint lp && lp.Point != null)
                {
                    hasCenter = true;
                    cx = RevitCompat.FeetToMm(lp.Point.X);
                    cy = RevitCompat.FeetToMm(lp.Point.Y);
                }
                else if (hasBbox)
                {
                    hasCenter = true;
                    cx = 0.5 * (minX + maxX);
                    cy = 0.5 * (minY + maxY);
                }

                SpatialRoom sr = new SpatialRoom
                {
                    Id = id,
                    LevelName = lvlName,
                    Name = roomName,
                    Number = roomNum,
                    MinX = minX,
                    MinY = minY,
                    MaxX = maxX,
                    MaxY = maxY,
                    CenterX = cx,
                    CenterY = cy,
                    HasBbox = hasBbox,
                    HasCenter = hasCenter,
                    AreaMm2 = RevitCompat.SqFeetToSqMeters(r.Area) * 1e6
                };
                _rooms.Add(sr);
                _roomById[id] = sr;
            }
        }

        private void IndexSheetsAndViews()
        {
            foreach (ViewSheet sh in new FilteredElementCollector(_doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>())
            {
                if (sh == null || sh.IsPlaceholder) continue;
                long sid = sh.Id.GetIdVal();
                string snum = (sh.SheetNumber ?? "").Trim();
                string sname = (sh.Name ?? "").Trim();
                if (!string.IsNullOrEmpty(snum))
                {
                    _sheetNameByNumber[snum] = sname;
                    _sheetNumberById[sid] = snum;
                }
                foreach (ElementId vpId in sh.GetAllViewports())
                {
                    Viewport vp = _doc.GetElement(vpId) as Viewport;
                    if (vp == null) continue;
                    long vid = vp.ViewId.GetIdVal();
                    if (vid > 0 && !_viewSheetNumberById.ContainsKey(vid))
                    {
                        _viewSheetNumberById[vid] = snum;
                    }
                }
            }

            foreach (View v in new FilteredElementCollector(_doc).OfClass(typeof(View)).Cast<View>())
            {
                if (v == null || v.IsTemplate) continue;
                _viewNameById[v.Id.GetIdVal()] = (v.Name ?? "").Trim();
            }
        }

        public string GetSpatialStatsSummary()
        {
            return "樓層 " + _levels.Count + " / 軸網 " + _grids.Count + " / 房間 " + _rooms.Count;
        }

        public string GetSheetName(string sheetNumber)
        {
            if (string.IsNullOrWhiteSpace(sheetNumber)) return "";
            return _sheetNameByNumber.TryGetValue(sheetNumber.Trim(), out string n) ? n : "";
        }

        public string GetSheetNumberById(long sheetId)
        {
            if (sheetId <= 0) return "";
            return _sheetNumberById.TryGetValue(sheetId, out string n) ? n : "";
        }

        public string GetViewDisplayName(long viewId)
        {
            if (viewId <= 0) return "";
            if (_viewNameById.TryGetValue(viewId, out string n)) return n;
            Element el = _doc.GetElement(RevitCompat.ToElementId(viewId));
            return el != null ? (el.Name ?? "").Trim() : "";
        }

        public string GetSheetNumberForView(long viewId)
        {
            if (viewId <= 0) return "";
            return _viewSheetNumberById.TryGetValue(viewId, out string s) ? s : "";
        }

        public SpatialResolution ResolvePoint(XYZ ptFt, string explicitLevel = "", string explicitRoom = "", XYZ facing = null)
        {
            if (ptFt == null)
            {
                string lOnly = (explicitLevel ?? "").Trim();
                string rOnly = (explicitRoom ?? "").Trim();
                return new SpatialResolution
                {
                    Level = lOnly,
                    RoomName = rOnly,
                    Location = SpatialMath.ComposeLocation(lOnly, rOnly, ""),
                    Resolved = !string.IsNullOrEmpty(lOnly) || !string.IsNullOrEmpty(rOnly)
                };
            }

            double xMm = RevitCompat.FeetToMm(ptFt.X);
            double yMm = RevitCompat.FeetToMm(ptFt.Y);
            double zMm = RevitCompat.FeetToMm(ptFt.Z);

            string lvl = (explicitLevel ?? "").Trim();
            if (string.IsNullOrEmpty(lvl))
            {
                lvl = SpatialMath.ResolveLevelByZ(_levels, zMm);
            }

            string room = (explicitRoom ?? "").Trim();
            if (string.IsNullOrEmpty(room))
            {
                double? fx = facing != null ? (double?)facing.X : null;
                double? fy = facing != null ? (double?)facing.Y : null;
                room = SpatialMath.ResolveRoomAtPoint(_rooms, _levels, xMm, yMm, zMm, lvl, fx, fy);
            }

            string gridRef = SpatialMath.ResolveNearestGrid(_grids, xMm, yMm);
            string loc = SpatialMath.ComposeLocation(lvl, room, gridRef);
            return new SpatialResolution
            {
                Level = lvl,
                RoomName = room,
                GridRef = gridRef,
                Location = loc,
                Resolved = !string.IsNullOrEmpty(loc)
            };
        }

        public SpatialResolution ResolveElementId(long elementId)
        {
            if (elementId <= 0) return new SpatialResolution();
            Element el = _doc.GetElement(RevitCompat.ToElementId(elementId));
            return ResolveElement(el);
        }

        public SpatialResolution ResolveElement(Element el)
        {
            if (el == null) return new SpatialResolution();

            if (el is Room r)
            {
                return ResolveRoomElement(r);
            }
            if (el is ViewSheet sh)
            {
                string snum = (sh.SheetNumber ?? "").Trim();
                string sname = (sh.Name ?? "").Trim();
                return new SpatialResolution
                {
                    SheetNumber = snum,
                    SheetName = sname,
                    Location = ("圖紙 " + snum + " " + sname).Trim(),
                    ElementDesc = sname,
                    Resolved = true
                };
            }
            if (el is Viewport vp)
            {
                string vname = GetViewDisplayName(vp.ViewId.GetIdVal());
                string snum = GetSheetNumberById(vp.SheetId.GetIdVal());
                string sname = GetSheetName(snum);
                string loc = string.IsNullOrEmpty(snum)
                    ? ("視圖「" + vname + "」")
                    : ("圖紙 " + snum + (string.IsNullOrEmpty(sname) ? "" : " " + sname) + "｜視圖「" + vname + "」");
                return new SpatialResolution
                {
                    SheetNumber = snum,
                    SheetName = sname,
                    ViewName = vname,
                    Location = loc,
                    ElementDesc = vname,
                    Resolved = true
                };
            }
            if (el is View vw)
            {
                string vname = (vw.Name ?? "").Trim();
                string snum = GetSheetNumberForView(vw.Id.GetIdVal());
                string sname = GetSheetName(snum);
                string loc = string.IsNullOrEmpty(snum)
                    ? ("視圖「" + vname + "」")
                    : ("圖紙 " + snum + (string.IsNullOrEmpty(sname) ? "" : " " + sname) + "｜視圖「" + vname + "」");
                return new SpatialResolution
                {
                    SheetNumber = snum,
                    SheetName = sname,
                    ViewName = vname,
                    Location = loc,
                    ElementDesc = vname,
                    Resolved = true
                };
            }
            if (el is RevitLinkInstance lnk)
            {
                RevitLinkType lt = _doc.GetElement(lnk.GetTypeId()) as RevitLinkType;
                string nm = lt != null ? lt.Name : lnk.Name;
                return new SpatialResolution
                {
                    Location = "連結模型｜" + nm,
                    ElementDesc = nm,
                    Resolved = true
                };
            }
            if (el is IndependentTag tag)
            {
                return ResolveTagElement(tag);
            }
            if (el is Stairs st)
            {
                return ResolveStairElement(st);
            }
            if (el is Railing rail)
            {
                if (rail.HostId != null && rail.HostId != ElementId.InvalidElementId)
                {
                    Element host = _doc.GetElement(rail.HostId);
                    if (host is Stairs hostStair)
                    {
                        SpatialResolution sr = ResolveStairElement(hostStair);
                        sr.ElementDesc = BuildElementDesc(rail);
                        return sr;
                    }
                }
            }

            // Generic / FamilyInstance / Wall / Floor / Ceiling / Ramp
            string lvl = ResolveElementLevel(el);
            string roomStr = "";
            XYZ facing = null;

            if (el is FamilyInstance fi)
            {
                try
                {
                    Room fromR = fi.FromRoom;
                    Room toR = fi.ToRoom;
                    if (fromR != null && toR != null && fromR.Id != toR.Id)
                    {
                        roomStr = FormatRevitRoom(fromR) + " ↔ " + FormatRevitRoom(toR);
                    }
                    else if (fromR != null || toR != null)
                    {
                        roomStr = FormatRevitRoom(fromR ?? toR);
                    }
                }
                catch { }
                try { facing = fi.FacingOrientation; } catch { }
            }

            XYZ pt = GetElementCenterPoint(el);
            SpatialResolution ptRes = ResolvePoint(pt, lvl, roomStr, facing);
            string desc = BuildElementDesc(el);
            if (string.IsNullOrEmpty(ptRes.Location) && !string.IsNullOrEmpty(desc))
            {
                ptRes.Location = desc;
                ptRes.Resolved = true;
            }
            ptRes.ElementDesc = desc;
            return ptRes;
        }

        private SpatialResolution ResolveRoomElement(Room r)
        {
            long id = r.Id.GetIdVal();
            string lvlName = r.LevelId != null && _levelNameById.TryGetValue(r.LevelId.GetIdVal(), out string ln) ? ln : "";
            string label = _roomById.TryGetValue(id, out SpatialRoom cached)
                ? SpatialMath.FormatRoomLabel(cached.Name, cached.Number)
                : FormatRevitRoom(r);

            XYZ pt = GetElementCenterPoint(r);
            string gridRef = pt != null ? SpatialMath.ResolveNearestGrid(_grids, RevitCompat.FeetToMm(pt.X), RevitCompat.FeetToMm(pt.Y)) : "";
            string statusSuffix = (r.Location == null) ? "（未放置）" : (r.Area <= 1e-6 ? "（未閉合／冗餘）" : "");
            string roomDisplay = label + statusSuffix;
            string loc = SpatialMath.ComposeLocation(lvlName, roomDisplay, gridRef);

            return new SpatialResolution
            {
                Level = lvlName,
                RoomName = roomDisplay,
                GridRef = gridRef,
                Location = string.IsNullOrEmpty(loc) ? roomDisplay : loc,
                ElementDesc = "房間 " + label,
                Resolved = true
            };
        }

        private SpatialResolution ResolveStairElement(Stairs st)
        {
            string baseLvl = ReadLevelParam(st, BuiltInParameter.STAIRS_BASE_LEVEL_PARAM);
            string topLvl = ReadLevelParam(st, BuiltInParameter.STAIRS_TOP_LEVEL_PARAM);
            BoundingBoxXYZ bb = null;
            try { bb = st.get_BoundingBox(null); } catch { }

            if (string.IsNullOrEmpty(baseLvl) && bb != null)
                baseLvl = SpatialMath.ResolveLevelByZ(_levels, RevitCompat.FeetToMm(bb.Min.Z));
            if (string.IsNullOrEmpty(topLvl) && bb != null)
                topLvl = SpatialMath.ResolveLevelByZ(_levels, RevitCompat.FeetToMm(bb.Max.Z));

            string levelRange = (!string.IsNullOrEmpty(baseLvl) && !string.IsNullOrEmpty(topLvl) && baseLvl != topLvl)
                ? (baseLvl + "→" + topLvl)
                : (!string.IsNullOrEmpty(baseLvl) ? baseLvl : topLvl);

            XYZ center = bb != null ? 0.5 * (bb.Min + bb.Max) : GetElementCenterPoint(st);
            string queryLvl = !string.IsNullOrEmpty(baseLvl) ? baseLvl : "";
            SpatialResolution ptRes = ResolvePoint(center, queryLvl, "");

            string finalLoc = SpatialMath.ComposeLocation(levelRange, ptRes.RoomName, ptRes.GridRef);
            string desc = BuildElementDesc(st);
            if (string.IsNullOrEmpty(finalLoc)) finalLoc = desc;

            return new SpatialResolution
            {
                Level = levelRange,
                RoomName = ptRes.RoomName,
                GridRef = ptRes.GridRef,
                Location = finalLoc,
                ElementDesc = desc,
                Resolved = true
            };
        }

        private SpatialResolution ResolveTagElement(IndependentTag tag)
        {
            long vid = tag.OwnerViewId != null ? tag.OwnerViewId.GetIdVal() : 0;
            string vname = GetViewDisplayName(vid);
            string snum = GetSheetNumberForView(vid);
            string sname = GetSheetName(snum);

            XYZ head = null;
            try { head = tag.TagHeadPosition; } catch { }
            SpatialResolution ptRes = head != null ? ResolvePoint(head) : new SpatialResolution();

            string viewPrefix = !string.IsNullOrEmpty(snum)
                ? ("圖紙 " + snum + (string.IsNullOrEmpty(sname) ? "" : " " + sname) + "｜視圖「" + vname + "」")
                : ("視圖「" + vname + "」");
            string loc = string.IsNullOrEmpty(ptRes.Location) ? viewPrefix : (viewPrefix + "｜" + ptRes.Location);

            return new SpatialResolution
            {
                SheetNumber = snum,
                SheetName = sname,
                ViewName = vname,
                Level = ptRes.Level,
                RoomName = ptRes.RoomName,
                GridRef = ptRes.GridRef,
                Location = loc,
                ElementDesc = BuildElementDesc(tag),
                Resolved = true
            };
        }

        public List<string> DescribeSampleElements(IEnumerable<long> elementIds, int maxCount = 5)
        {
            List<string> results = new List<string>();
            if (elementIds == null) return results;
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (long id in elementIds)
            {
                if (results.Count >= maxCount) break;
                SpatialResolution r = ResolveElementId(id);
                if (!r.Resolved || string.IsNullOrEmpty(r.Location)) continue;
                string label = !string.IsNullOrEmpty(r.ElementDesc) && r.Location.IndexOf(r.ElementDesc, StringComparison.Ordinal) < 0
                    ? (r.Location + " [" + r.ElementDesc + "]")
                    : r.Location;
                if (seen.Add(label)) results.Add(label);
            }
            return results;
        }

        private string FormatRevitRoom(Room r)
        {
            if (r == null) return "";
            Parameter p = r.get_Parameter(BuiltInParameter.ROOM_NAME);
            string nm = p != null && !string.IsNullOrWhiteSpace(p.AsString()) ? p.AsString().Trim() : (r.Name ?? "").Trim();
            return SpatialMath.FormatRoomLabel(nm, r.Number);
        }

        private string ReadLevelParam(Element el, BuiltInParameter bip)
        {
            try
            {
                Parameter p = el.get_Parameter(bip);
                if (p != null && p.StorageType == StorageType.ElementId)
                {
                    long lid = p.AsElementId().GetIdVal();
                    if (_levelNameById.TryGetValue(lid, out string ln)) return ln;
                }
            }
            catch { }
            return "";
        }

        private string ResolveElementLevel(Element el)
        {
            if (el.LevelId != null && _levelNameById.TryGetValue(el.LevelId.GetIdVal(), out string direct))
                return direct;

            BuiltInParameter[] candidates = new[]
            {
                BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM,
                BuiltInParameter.FAMILY_LEVEL_PARAM,
                BuiltInParameter.SCHEDULE_LEVEL_PARAM,
                BuiltInParameter.WALL_BASE_CONSTRAINT,
                BuiltInParameter.STAIRS_BASE_LEVEL_PARAM
            };
            foreach (BuiltInParameter bip in candidates)
            {
                string val = ReadLevelParam(el, bip);
                if (!string.IsNullOrEmpty(val)) return val;
            }
            return "";
        }

        private static XYZ GetElementCenterPoint(Element el)
        {
            try
            {
                if (el.Location is LocationPoint lp && lp.Point != null)
                    return lp.Point;
                if (el.Location is LocationCurve lc && lc.Curve != null)
                    return lc.Curve.Evaluate(0.5, true);
                BoundingBoxXYZ bb = el.get_BoundingBox(null);
                if (bb != null)
                    return 0.5 * (bb.Min + bb.Max);
            }
            catch { }
            return null;
        }

        public string BuildElementDesc(Element el)
        {
            if (el == null) return "";
            string cat = el.Category != null ? (el.Category.Name ?? "").Trim() : "";
            string typeName = "";
            string mark = "";
            try
            {
                ElementType et = _doc.GetElement(el.GetTypeId()) as ElementType;
                if (et != null) typeName = (et.Name ?? "").Trim();
                Parameter mp = el.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                if (mp != null && !string.IsNullOrWhiteSpace(mp.AsString()))
                    mark = mp.AsString().Trim();
                if (string.IsNullOrEmpty(mark) && et != null)
                {
                    Parameter tmp = et.get_Parameter(BuiltInParameter.ALL_MODEL_TYPE_MARK);
                    if (tmp != null && !string.IsNullOrWhiteSpace(tmp.AsString()))
                        mark = tmp.AsString().Trim();
                }
            }
            catch { }

            List<string> parts = new List<string>();
            if (!string.IsNullOrEmpty(cat)) parts.Add(cat);
            if (!string.IsNullOrEmpty(mark)) parts.Add("標記 " + mark);
            string label = !string.IsNullOrEmpty(typeName) ? typeName : (el.Name ?? "").Trim();
            if (!string.IsNullOrEmpty(label) && label != cat) parts.Add(label);
            return string.Join(" ", parts).Trim();
        }
    }
}
