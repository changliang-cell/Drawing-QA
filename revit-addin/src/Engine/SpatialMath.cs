using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DrawingAudit.Engine
{
    public sealed class SpatialLevel
    {
        public string Name { get; set; } = "";
        public double ElevationMm { get; set; }
    }

    public sealed class SpatialGrid
    {
        public string Name { get; set; } = "";
        public string Direction { get; set; } = "";
        public double StartX { get; set; }
        public double StartY { get; set; }
        public double EndX { get; set; }
        public double EndY { get; set; }
        public double Theta { get; set; }

        public static double ComputeTheta(double x1, double y1, double x2, double y2)
        {
            double t = Math.Atan2(y2 - y1, x2 - x1);
            while (t < 0) t += Math.PI;
            while (t >= Math.PI) t -= Math.PI;
            return t;
        }
    }

    public sealed class SpatialRoom
    {
        public long Id { get; set; }
        public string LevelName { get; set; } = "";
        public string Name { get; set; } = "";
        public string Number { get; set; } = "";
        public double MinX { get; set; }
        public double MinY { get; set; }
        public double MaxX { get; set; }
        public double MaxY { get; set; }
        public double CenterX { get; set; }
        public double CenterY { get; set; }
        public bool HasBbox { get; set; }
        public bool HasCenter { get; set; }
        public double AreaMm2 { get; set; }
    }

    public sealed class SpatialResolution
    {
        public string Level { get; set; } = "";
        public string RoomName { get; set; } = "";
        public string GridRef { get; set; } = "";
        public string Location { get; set; } = "";
        public string ElementDesc { get; set; } = "";
        public string SheetNumber { get; set; } = "";
        public string SheetName { get; set; } = "";
        public string ViewName { get; set; } = "";
        public bool Resolved { get; set; }
    }

    public static class SpatialMath
    {
        private static double Clamp(double val, double min, double max)
        {
            if (val < min) return min;
            if (val > max) return max;
            return val;
        }

        public static int CompareNatural(string a, string b)
        {
            string[] pa = Regex.Split(a ?? "", @"(\d+)");
            string[] pb = Regex.Split(b ?? "", @"(\d+)");
            int len = Math.Min(pa.Length, pb.Length);
            for (int i = 0; i < len; i++)
            {
                if (int.TryParse(pa[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int na) &&
                    int.TryParse(pb[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int nb))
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

        public static string ResolveLevelByZ(IList<SpatialLevel> levels, double zMm)
        {
            if (levels == null || levels.Count == 0 || double.IsNaN(zMm) || double.IsInfinity(zMm))
                return "";

            List<SpatialLevel> floorLike = new List<SpatialLevel>();
            foreach (SpatialLevel l in levels)
            {
                if (l == null || string.IsNullOrWhiteSpace(l.Name)) continue;
                string n = l.Name.Trim();
                if (n.IndexOf("梁底", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("梁頂", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.EndsWith("TOP", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, "GL", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                floorLike.Add(l);
            }

            List<SpatialLevel> candidates = floorLike.Count > 0 ? floorLike : new List<SpatialLevel>(levels);
            candidates.Sort((a, b) => a.ElevationMm.CompareTo(b.ElevationMm));

            SpatialLevel chosen = candidates[0];
            foreach (SpatialLevel l in candidates)
            {
                if (l.ElevationMm <= zMm + 300.0)
                    chosen = l;
                else
                    break;
            }
            return chosen.Name ?? "";
        }

        public static double PointToSegmentDist(double px, double py, double x1, double y1, double x2, double y2)
        {
            double dx = x2 - x1;
            double dy = y2 - y1;
            double lenSq = dx * dx + dy * dy;
            if (lenSq < 1e-9)
                return Math.Sqrt((px - x1) * (px - x1) + (py - y1) * (py - y1));
            double t = Clamp(((px - x1) * dx + (py - y1) * dy) / lenSq, 0.0, 1.0);
            double projX = x1 + t * dx;
            double projY = y1 + t * dy;
            return Math.Sqrt((px - projX) * (px - projX) + (py - projY) * (py - projY));
        }

        private static bool IsVerticalGrid(SpatialGrid g)
        {
            if (g.Direction == "垂直" || string.Equals(g.Direction, "vertical", StringComparison.OrdinalIgnoreCase))
                return true;
            if (g.Direction == "水平" || string.Equals(g.Direction, "horizontal", StringComparison.OrdinalIgnoreCase))
                return false;
            return Math.Abs(g.EndX - g.StartX) < Math.Abs(g.EndY - g.StartY);
        }

        private static bool IsHorizontalGrid(SpatialGrid g)
        {
            if (g.Direction == "水平" || string.Equals(g.Direction, "horizontal", StringComparison.OrdinalIgnoreCase))
                return true;
            if (g.Direction == "垂直" || string.Equals(g.Direction, "vertical", StringComparison.OrdinalIgnoreCase))
                return false;
            return Math.Abs(g.EndX - g.StartX) >= Math.Abs(g.EndY - g.StartY);
        }

        public static string ResolveNearestGrid(IList<SpatialGrid> grids, double xMm, double yMm)
        {
            if (grids == null || grids.Count == 0 ||
                double.IsNaN(xMm) || double.IsInfinity(xMm) ||
                double.IsNaN(yMm) || double.IsInfinity(yMm))
            {
                return "";
            }

            const double MaxDistMm = 30000.0;
            List<KeyValuePair<SpatialGrid, double>> withDist = new List<KeyValuePair<SpatialGrid, double>>();
            foreach (SpatialGrid g in grids)
            {
                if (g == null || string.IsNullOrWhiteSpace(g.Name)) continue;
                double d = PointToSegmentDist(xMm, yMm, g.StartX, g.StartY, g.EndX, g.EndY);
                if (d <= MaxDistMm)
                {
                    withDist.Add(new KeyValuePair<SpatialGrid, double>(g, d));
                }
            }
            if (withDist.Count == 0) return "";

            withDist.Sort((a, b) => a.Value.CompareTo(b.Value));
            var g1 = withDist[0];

            double minAngleRad = 25.0 * Math.PI / 180.0;
            KeyValuePair<SpatialGrid, double>? g2 = null;
            for (int i = 1; i < withDist.Count; i++)
            {
                var cand = withDist[i];
                double diff = Math.Abs(g1.Key.Theta - cand.Key.Theta);
                if (diff > Math.PI / 2.0) diff = Math.PI - diff;
                if (diff >= minAngleRad)
                {
                    g2 = cand;
                    break;
                }
            }

            if (g2.HasValue)
            {
                SpatialGrid first = g1.Key;
                SpatialGrid second = g2.Value.Key;
                bool g1Vert = IsVerticalGrid(first);
                bool g2Vert = IsVerticalGrid(second);
                bool g1Horz = IsHorizontalGrid(first);
                bool g2Horz = IsHorizontalGrid(second);
                if (g2Vert && g1Horz)
                {
                    first = g2.Value.Key;
                    second = g1.Key;
                }
                else if (!(g1Vert && g2Horz))
                {
                    if (CompareNatural(first.Name, second.Name) > 0)
                    {
                        SpatialGrid tmp = first;
                        first = second;
                        second = tmp;
                    }
                }
                string suffix = (g1.Value <= 500.0 && g2.Value.Value <= 500.0) ? "交點" : "附近";
                return "軸網 " + first.Name + "-" + second.Name + " " + suffix;
            }

            return "軸網 " + g1.Key.Name + " 附近";
        }

        public static string FormatRoomLabel(string name, string number)
        {
            string rawName = (name ?? "").Trim();
            string num = (number ?? "").Trim();
            bool isGeneric = string.IsNullOrEmpty(rawName) || rawName == "Room" || rawName == "房間" || rawName == "-";
            string displayName = isGeneric ? "未命名空間" : rawName;
            if (!string.IsNullOrEmpty(num))
            {
                if (displayName.IndexOf(num, StringComparison.OrdinalIgnoreCase) >= 0)
                    return displayName;
                return displayName + " (" + num + ")";
            }
            return displayName;
        }

        private static double DistToBbox(double px, double py, SpatialRoom r)
        {
            double dx = px < r.MinX ? (r.MinX - px) : (px > r.MaxX ? (px - r.MaxX) : 0.0);
            double dy = py < r.MinY ? (r.MinY - py) : (py > r.MaxY ? (py - r.MaxY) : 0.0);
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static double DistToBboxEdge(double px, double py, SpatialRoom r)
        {
            if (px < r.MinX || px > r.MaxX || py < r.MinY || py > r.MaxY)
                return DistToBbox(px, py, r);
            return Math.Min(Math.Min(px - r.MinX, r.MaxX - px), Math.Min(py - r.MinY, r.MaxY - py));
        }

        public static string ResolveRoomAtPoint(
            IList<SpatialRoom> rooms,
            IList<SpatialLevel> levels,
            double xMm,
            double yMm,
            double? zMm,
            string levelName,
            double? facingX = null,
            double? facingY = null)
        {
            if (rooms == null || rooms.Count == 0 ||
                double.IsNaN(xMm) || double.IsInfinity(xMm) ||
                double.IsNaN(yMm) || double.IsInfinity(yMm))
            {
                return "";
            }

            string lvl = (levelName ?? "").Trim();
            if (string.IsNullOrEmpty(lvl) && zMm.HasValue)
            {
                lvl = ResolveLevelByZ(levels, zMm.Value);
            }

            List<SpatialRoom> candidates = new List<SpatialRoom>();
            bool anyRoomHasLevel = false;
            foreach (SpatialRoom r in rooms)
            {
                if (r == null || (!r.HasBbox && !r.HasCenter)) continue;
                if (!string.IsNullOrEmpty(r.LevelName)) anyRoomHasLevel = true;
                if (!string.IsNullOrEmpty(lvl))
                {
                    if (string.Equals(r.LevelName, lvl, StringComparison.OrdinalIgnoreCase))
                        candidates.Add(r);
                }
                else
                {
                    candidates.Add(r);
                }
            }
            if (candidates.Count == 0 && !string.IsNullOrEmpty(lvl) && !anyRoomHasLevel)
            {
                foreach (SpatialRoom r in rooms)
                {
                    if (r != null && (r.HasBbox || r.HasCenter)) candidates.Add(r);
                }
            }
            if (candidates.Count == 0) return "";

            List<SpatialRoom> FindContaining(double qx, double qy, double padMm)
            {
                List<SpatialRoom> hits = new List<SpatialRoom>();
                foreach (SpatialRoom r in candidates)
                {
                    if (!r.HasBbox) continue;
                    if (qx >= r.MinX - padMm && qx <= r.MaxX + padMm &&
                        qy >= r.MinY - padMm && qy <= r.MaxY + padMm)
                    {
                        hits.Add(r);
                    }
                }
                hits.Sort((a, b) =>
                {
                    double aa = (a.MaxX - a.MinX) * (a.MaxY - a.MinY);
                    double ab = (b.MaxX - b.MinX) * (b.MaxY - b.MinY);
                    return aa.CompareTo(ab);
                });
                return hits;
            }

            if (facingX.HasValue && facingY.HasValue)
            {
                double fx = facingX.Value;
                double fy = facingY.Value;
                double len = Math.Sqrt(fx * fx + fy * fy);
                if (len > 1e-6)
                {
                    fx /= len;
                    fy /= len;
                    List<SpatialRoom> hBack = FindContaining(xMm - 600.0 * fx, yMm - 600.0 * fy, 150.0);
                    List<SpatialRoom> hFront = FindContaining(xMm + 600.0 * fx, yMm + 600.0 * fy, 150.0);
                    SpatialRoom r1 = hBack.Count > 0 ? hBack[0] : null;
                    SpatialRoom r2 = hFront.Count > 0 ? hFront[0] : null;
                    if (r1 != null && r2 != null)
                    {
                        string l1 = FormatRoomLabel(r1.Name, r1.Number);
                        string l2 = FormatRoomLabel(r2.Name, r2.Number);
                        if ((r1.Id > 0 && r2.Id > 0 && r1.Id != r2.Id) || l1 != l2)
                            return l1 + " ↔ " + l2;
                        return l1;
                    }
                    if (r1 != null || r2 != null)
                    {
                        SpatialRoom sole = r1 ?? r2;
                        return FormatRoomLabel(sole.Name, sole.Number);
                    }
                }
            }

            List<SpatialRoom> ptHits = FindContaining(xMm, yMm, 200.0);
            if (ptHits.Count == 1)
            {
                return FormatRoomLabel(ptHits[0].Name, ptHits[0].Number);
            }
            if (ptHits.Count >= 2)
            {
                SpatialRoom r1 = ptHits[0];
                SpatialRoom r2 = ptHits[1];
                string l1 = FormatRoomLabel(r1.Name, r1.Number);
                string l2 = FormatRoomLabel(r2.Name, r2.Number);
                bool distinct = (r1.Id > 0 && r2.Id > 0 && r1.Id != r2.Id) || l1 != l2;
                if (distinct && DistToBboxEdge(xMm, yMm, r1) <= 250.0 && DistToBboxEdge(xMm, yMm, r2) <= 250.0)
                {
                    return l1 + "／" + l2 + " 交界";
                }
                return l1;
            }

            SpatialRoom bestRoom = null;
            double bestDist = 3000.0;
            foreach (SpatialRoom r in candidates)
            {
                double d = r.HasBbox
                    ? DistToBbox(xMm, yMm, r)
                    : (r.HasCenter ? Math.Sqrt((xMm - r.CenterX) * (xMm - r.CenterX) + (yMm - r.CenterY) * (yMm - r.CenterY)) : double.MaxValue);
                if (d <= bestDist)
                {
                    bestDist = d;
                    bestRoom = r;
                }
            }
            if (bestRoom != null)
            {
                return FormatRoomLabel(bestRoom.Name, bestRoom.Number) + " 附近";
            }
            return "";
        }

        public static string ComposeLocation(string level, string roomName, string gridRef)
        {
            List<string> parts = new List<string>(3);
            if (!string.IsNullOrWhiteSpace(level)) parts.Add(level.Trim());
            if (!string.IsNullOrWhiteSpace(roomName)) parts.Add(roomName.Trim());
            if (!string.IsNullOrWhiteSpace(gridRef)) parts.Add(gridRef.Trim());
            return string.Join("｜", parts);
        }
    }
}
