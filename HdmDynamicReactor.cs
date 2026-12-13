using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using hengduanmian;

namespace LLAcad;

public sealed class SectionTerritory
{
    public double Station { get; set; }
    public double CenterX { get; set; }
    public double Y0Base { get; set; }
    public double MinX { get; set; }
    public double MinY { get; set; }
    public double MaxX { get; set; }
    public double MaxY { get; set; }
    public bool Contains(double x, double y) => x >= MinX && x <= MaxX && y >= MinY && y <= MaxY;
}

public static class HdmDynamicReactor
{
    public static bool Suppress = false;

    private static double? GetStampedStation(Entity ent) {
        using var rb = ent.GetXDataForApplication(AcadHdmCanvas.AnchorRegAppName);
        if (rb == null) return null;
        var vals = rb.AsArray();
        return vals.Length >= 2 ? Convert.ToDouble(vals[1].Value) : null;
    }
    private static SectionTerritory? MatchTerritory(Entity ent, List<SectionTerritory> all) {
        double? st = GetStampedStation(ent);
        if (st.HasValue) return all.FirstOrDefault(t => Math.Abs(t.Station - st.Value) < 1e-4);
        double cx, cy;
        if (ent is DBText tx) { cx = tx.Position.X; cy = tx.Position.Y; }
        else if (ent is Curve cv) { try { var ext = cv.GeometricExtents; cx = (ext.MinPoint.X + ext.MaxPoint.X) * 0.5; cy = (ext.MinPoint.Y + ext.MaxPoint.Y) * 0.5; } catch { return null; } }
        else return null;
        return all.Where(t => cx >= t.MinX - 15.0 && cx <= t.MaxX + 15.0).OrderBy(t => Math.Abs(cy - (t.MinY + t.MaxY) * 0.5)).FirstOrDefault();
    }
    private static List<SectionTerritory> LoadTerritoriesFromDb(Database db, Transaction tr)
    {
        var list = new List<SectionTerritory>();
        var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
        foreach (ObjectId id in ms)
        {
            if (id.IsErased || tr.GetObject(id, OpenMode.ForRead) is not Line ln) continue;
            if (!ln.Layer.Equals("HDM_中桩中心线", StringComparison.OrdinalIgnoreCase)) continue;
            using var rb = ln.GetXDataForApplication(AcadHdmCanvas.AnchorRegAppName);
            if (rb == null) continue;
            var vals = rb.AsArray();
            if (vals.Length >= 8)
                list.Add(new SectionTerritory { Station = Convert.ToDouble(vals[1].Value), CenterX = Convert.ToDouble(vals[2].Value), Y0Base = Convert.ToDouble(vals[3].Value), MinX = Convert.ToDouble(vals[4].Value), MinY = Convert.ToDouble(vals[5].Value), MaxX = Convert.ToDouble(vals[6].Value), MaxY = Convert.ToDouble(vals[7].Value) });
        }
        return list;
    }

    [CommandMethod("LL_EXPORT_ANCHORS", CommandFlags.Modal)]
    public static void ExportAnchorsCsv()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        string? outPath = CadDrawHelper.PickSaveFile("CSV 锚点表 (*.csv)|*.csv");
        if (string.IsNullOrEmpty(outPath)) return;
        using var tr = doc.Database.TransactionManager.StartTransaction();
        var ters = LoadTerritoriesFromDb(doc.Database, tr).OrderBy(t => t.Station).ToList();
        var bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
        var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
        var roadLines = new List<Curve>();
        foreach (ObjectId id in ms)
            if (!id.IsErased && tr.GetObject(id, OpenMode.ForRead) is Curve cv && cv.Layer.Equals("HDM_设计路面线", StringComparison.OrdinalIgnoreCase))
                roadLines.Add(cv);
        var lines = new List<string> { "桩号,数字桩号,中心绝对X,零高程基准Y,设计中桩高程,设计中桩绝对Y" };
        foreach (var t in ters)
        {
            double desAbsY = t.Y0Base;
            foreach (var rl in roadLines)
            {
                Extents3d ext; try { ext = rl.GeometricExtents; } catch { continue; }
                if (MatchTerritory(rl, ters) == t)
                {
                    var pts = ExtractCurvePts(rl).ToArray();
                    if (pts.Length >= 2) { desAbsY = LL.FromXgetY(pts, t.CenterX); break; }
                }
            }
            lines.Add($"{LL.hua_Num2K(t.Station)},{t.Station:F3},{t.CenterX:F4},{t.Y0Base:F4},{(desAbsY - t.Y0Base):F3},{desAbsY:F4}");
        }
        System.IO.File.WriteAllLines(outPath, lines, new System.Text.UTF8Encoding(true));
        doc.Editor.WriteMessage($"\n[LL-autocad] 已导出 {ters.Count} 个断面锚点至: {outPath}\n");
        tr.Commit();
    }

    [CommandMethod("LL_RECALC", CommandFlags.Modal)]
    public static void RecalcSelected()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var sel = doc.Editor.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n请框选要重算面积的横断面: " });
        if (sel.Status != PromptStatus.OK) return;

        try
        {
            using var tr = doc.Database.TransactionManager.StartTransaction();
            var territories = LoadTerritoriesFromDb(doc.Database, tr);
            if (territories.Count == 0) { doc.Editor.WriteMessage("\n[LL-autocad] 未找到有效的横断面中桩锚点。\n"); tr.Commit(); return; }

            var hitTerritories = new HashSet<SectionTerritory>();
            foreach (SelectedObject so in sel.Value)
            {
                if (so == null || so.ObjectId.IsErased || tr.GetObject(so.ObjectId, OpenMode.ForRead) is not Entity ent) continue;
                if (ent.Layer.Equals("HDM_图框", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var ext = ent.GeometricExtents;
                    double mx = (ext.MinPoint.X + ext.MaxPoint.X) * 0.5, my = (ext.MinPoint.Y + ext.MaxPoint.Y) * 0.5;
                    var hit = territories.Where(t => mx >= t.MinX - 15.0 && mx <= t.MaxX + 15.0).OrderBy(t => Math.Abs(my - (t.MinY + t.MaxY) * 0.5)).FirstOrDefault();
                    if (hit != null) hitTerritories.Add(hit);
                }
                catch { }
            }

            var cfg = HdmPlotConfig.Load();
            double cd = cfg.ClearDepth > 0 ? cfg.ClearDepth : 0.30;
            foreach (var ter in hitTerritories) RecalcTerritory(doc, tr, ter, territories, cd, cfg);

            doc.Editor.WriteMessage($"\n[LL-autocad] 已完成 {hitTerritories.Count} 个横断面的面积重算更新。\n");
            tr.Commit();
        }
        catch (System.Exception ex) { doc.Editor.WriteMessage($"\n[LL-autocad] 重算异常: {ex.Message}\n"); }
    }

    private static List<double[]> ExtractCurvePts(Curve cv)
    {
        var list = new List<double[]>();
        if (cv is Polyline pl) for (int i = 0; i < pl.NumberOfVertices; i++) { var p = pl.GetPoint2dAt(i); list.Add(new[] { p.X, p.Y }); }
        else if (cv is Line ln) { list.Add(new[] { ln.StartPoint.X, ln.StartPoint.Y }); list.Add(new[] { ln.EndPoint.X, ln.EndPoint.Y }); }
        if (list.Count >= 2 && list[0][0] > list[list.Count - 1][0]) list.Reverse();
        return list;
    }

    private static void ReplacePolylinePts(Polyline pl, double[][] pts)
    {
        pl.UpgradeOpen();
        int oldCnt = pl.NumberOfVertices;
        for (int i = 0; i < pts.Length; i++) pl.AddVertexAt(oldCnt + i, new Point2d(pts[i][0], pts[i][1]), 0, 0, 0);
        for (int i = 0; i < oldCnt; i++) pl.RemoveVertexAt(0);
        pl.RecordGraphicsModified(true);
    }
    private static void RecalcTerritory(Document doc, Transaction tr, SectionTerritory ter, List<SectionTerritory> allTers, double clearDepth, HdmPlotConfig cfg)
    {
        var bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
        var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
        var lt = (LayerTable)tr.GetObject(doc.Database.LayerTableId, OpenMode.ForRead);

        var groundChains = new List<List<double[]>>();
        var designChains = new List<List<double[]>>();
        var layerPolys = new List<double[][]>();
        var areaTexts = new List<DBText>();
        var rawInterimCurves = new Dictionary<int, (string name, Curve cv)>();
        var effInterimCurves = new Dictionary<int, Polyline>();
        Polyline? clearPl = null;

        foreach (ObjectId id in ms)
        {
            if (id.IsErased || tr.GetObject(id, OpenMode.ForRead) is not Entity ent || !ent.Layer.StartsWith("HDM_", StringComparison.OrdinalIgnoreCase)) continue;
            double cx, cy;
            if (ent is DBText tx) { cx = tx.Position.X; cy = tx.Position.Y; }
            else if (ent is Curve cv) { try { var ext = cv.GeometricExtents; cx = (ext.MinPoint.X + ext.MaxPoint.X) * 0.5; cy = (ext.MinPoint.Y + ext.MaxPoint.Y) * 0.5; } catch { continue; } }
            else continue;

            var owner = allTers.Where(t => cx >= t.MinX - 15.0 && cx <= t.MaxX + 15.0).OrderBy(t => Math.Abs(cy - (t.MinY + t.MaxY) * 0.5)).FirstOrDefault();
            if (owner != ter) continue;

            string ly = ent.Layer;
            if (ly.StartsWith("HDM_复核_", StringComparison.OrdinalIgnoreCase)) { ent.UpgradeOpen(); ent.Erase(); continue; }
            if (ly.Equals("HDM_原地面线", StringComparison.OrdinalIgnoreCase) && ent is Curve gc) groundChains.Add(ExtractCurvePts(gc));
            else if ((ly.Equals("HDM_设计路面线", StringComparison.OrdinalIgnoreCase) || ly.Equals("HDM_设计边坡线", StringComparison.OrdinalIgnoreCase)) && ent is Curve dc) designChains.Add(ExtractCurvePts(dc));
            else if (ly.Equals("HDM_路面结构层", StringComparison.OrdinalIgnoreCase) && ent is Polyline lpl && lpl.NumberOfVertices >= 4) { var pts = new double[lpl.NumberOfVertices][]; for (int vi = 0; vi < lpl.NumberOfVertices; vi++) { var pt = lpl.GetPoint2dAt(vi); pts[vi] = new[] { pt.X, pt.Y }; } layerPolys.Add(pts); } else if (ly.Equals("HDM_清表线", StringComparison.OrdinalIgnoreCase) && ent is Polyline cpl) clearPl = cpl;
            else if (ly.Equals("HDM_标注_桩号面积", StringComparison.OrdinalIgnoreCase) && ent is DBText areaTx) areaTexts.Add(areaTx);
            else if (ly.StartsWith("HDM_实测_", StringComparison.OrdinalIgnoreCase) && ent is Curve rcv)
            {
                var m = Regex.Match(ly, @"^HDM_实测_(\d+)_(.+)$");
                if (m.Success) rawInterimCurves[int.Parse(m.Groups[1].Value)] = (m.Groups[2].Value, rcv);
            }
            else if (ly.StartsWith("HDM_计量_", StringComparison.OrdinalIgnoreCase) && ent is Polyline epl)
            {
                var m = Regex.Match(ly, @"^HDM_计量_(\d+)_(.+)$");
                if (m.Success) effInterimCurves[int.Parse(m.Groups[1].Value)] = epl;
            }
        }

        if (groundChains.Count == 0 || designChains.Count == 0) return;

        var dmx = groundChains.Where(c => c.Count >= 2).OrderBy(c => c[0][0]).SelectMany(c => c).ToArray();
        var rawSjx = designChains.Where(c => c.Count >= 2).OrderBy(c => c[0][0]).SelectMany(c => c).ToList();
        double[][] BuildSub(IEnumerable<double[][]> sidePolys, bool isLeft) {
            var ord = sidePolys.OrderByDescending(poly => (poly[0][1] + poly[1][1]) * 0.5).ToList();
            if (ord.Count == 0) return Array.Empty<double[]>();
            var sub = new List<double[]>();
            if (isLeft) {
                foreach (var pl in ord) { sub.Add(pl[0]); sub.Add(pl[1]); }
                for (int i = ord.Count - 1; i >= 0; i--) { sub.Add(ord[i][2]); sub.Add(ord[i][3]); }
            } else {
                foreach (var pl in ord) { sub.Add(pl[3]); sub.Add(pl[2]); }
                for (int i = ord.Count - 1; i >= 0; i--) { sub.Add(ord[i][1]); sub.Add(ord[i][0]); }
            }
            return sub.ToArray();
        }
        var lSub = BuildSub(layerPolys.Where(pl => pl.Average(pt => pt[0]) < ter.CenterX), true);
        var rSub = BuildSub(layerPolys.Where(pl => pl.Average(pt => pt[0]) > ter.CenterX), false);
        var sjxList = new List<double[]>();
        double lOutX = lSub.Length > 0 ? lSub[0][0] : double.MinValue, lInX = lSub.Length > 0 ? lSub[^1][0] : double.MinValue;
        double rInX = rSub.Length > 0 ? rSub[0][0] : double.MaxValue, rOutX = rSub.Length > 0 ? rSub[^1][0] : double.MaxValue;
        foreach (var pt in rawSjx) if (pt[0] < lOutX - 1e-4) sjxList.Add(pt);
        sjxList.AddRange(lSub);
        foreach (var pt in rawSjx) if (pt[0] >= lInX - 1e-4 && pt[0] <= rInX + 1e-4) sjxList.Add(pt);
        sjxList.AddRange(rSub);
        foreach (var pt in rawSjx) if (pt[0] > rOutX + 1e-4) sjxList.Add(pt);
        var sjx = (sjxList.Count >= 2 ? sjxList : rawSjx).ToArray();
        if (dmx.Length < 2 || sjx.Length < 2) return;

        var qbx = LL.hua_OffsetPolyline(dmx, -clearDepth);
        var calcBase = (qbx.Length >= 2 ? qbx : dmx).Select(p => new[] { p[0], p[1] }).ToArray();
        var calcSjx = sjx.Select(p => new[] { p[0], p[1] }).ToArray();
        if (calcSjx.Length >= 2) {
            double dx0 = calcSjx[0][0] - calcSjx[1][0], dy0 = calcSjx[0][1] - calcSjx[1][1], l0 = Math.Sqrt(dx0 * dx0 + dy0 * dy0);
            if (l0 > 1e-6) { calcSjx[0][0] += dx0 / l0 * 0.5; calcSjx[0][1] += dy0 / l0 * 0.5; }
            int last = calcSjx.Length - 1;
            double dx1 = calcSjx[last][0] - calcSjx[last - 1][0], dy1 = calcSjx[last][1] - calcSjx[last - 1][1], l1 = Math.Sqrt(dx1 * dx1 + dy1 * dy1);
            if (l1 > 1e-6) { calcSjx[last][0] += dx1 / l1 * 0.5; calcSjx[last][1] += dy1 / l1 * 0.5; }
        }
        double[] cf = LL.hua_CutAndFillArea(calcBase, calcSjx, 8.0);
        
        double fill = Math.Abs(cf[0]), cut = Math.Abs(cf[1]), minX = cf[2], maxX = cf[3];
        double clear = (qbx.Length >= 2 && maxX > minX) ? LL.hua_PolygonArea(LL.BuildClearPolygon(dmx, qbx, minX, maxX)) : 0.0;

        if (clearPl != null && qbx.Length >= 2 && maxX > minX)
        {
            var cLine = new List<double[]> { new[] { minX, LL.FromXgetY(qbx, minX) } };
            foreach (var p in qbx) if (p[0] > minX && p[0] < maxX) cLine.Add(p);
            cLine.Add(new[] { maxX, LL.FromXgetY(qbx, maxX) });
            ReplacePolylinePts(clearPl, cLine.ToArray());
        }

        var lyVFill = CadDrawHelper.GetLayer(tr, lt, "HDM_复核_填方", 3);
        var lyVCut = CadDrawHelper.GetLayer(tr, lt, "HDM_复核_挖方", 2);
        var lyVClear = CadDrawHelper.GetLayer(tr, lt, "HDM_复核_清表框", 6);
        var extB = calcBase.Select(pt => new[] { pt[0], pt[1] }).ToArray();
        if (extB.Length >= 2) {
            int bn = extB.Length;
            double dx = extB[0][0] - extB[1][0], dy = extB[0][1] - extB[1][1], l = Math.Sqrt(dx * dx + dy * dy);
            if (l > 1e-12) { extB[0][0] += dx / l * 8.0; extB[0][1] += dy / l * 8.0; }
            dx = extB[bn - 1][0] - extB[bn - 2][0]; dy = extB[bn - 1][1] - extB[bn - 2][1]; l = Math.Sqrt(dx * dx + dy * dy);
            if (l > 1e-12) { extB[bn - 1][0] += dx / l * 8.0; extB[bn - 1][1] += dy / l * 8.0; }
        }
        var ixList = new List<(double x, double y, int i, int j)>();
        for (int i = 0; i < calcSjx.Length - 1; i++)
            for (int j = 0; j < extB.Length - 1; j++) {
                double x1 = calcSjx[i][0], y1 = calcSjx[i][1], x2 = calcSjx[i + 1][0], y2 = calcSjx[i + 1][1];
                double x3 = extB[j][0], y3 = extB[j][1], x4 = extB[j + 1][0], y4 = extB[j + 1][1];
                double dn = (x1 - x2) * (y3 - y4) - (y1 - y2) * (x3 - x4);
                if (Math.Abs(dn) > 1e-12) {
                    double t = ((x1 - x3) * (y3 - y4) - (y1 - y3) * (x3 - x4)) / dn;
                    double u = ((x1 - x3) * (y1 - y2) - (y1 - y3) * (x1 - x2)) / dn;
                    if (t >= 0 && t <= 1 && u >= 0 && u <= 1) ixList.Add((x1 + t * (x2 - x1), y1 + t * (y2 - y1), i, j));
                }
            }
        for (int idx = 0; idx < ixList.Count - 1; idx++) {
            var a = ixList[idx]; var b = ixList[idx + 1];
            var poly = new List<double[]> { new[] { a.x, a.y } };
            for (int k = a.i + 1; k <= b.i; k++) poly.Add(calcSjx[k]);
            poly.Add(new[] { b.x, b.y });
            for (int k = b.j; k > a.j; k--) poly.Add(extB[k]);
            double sa = 0;
            for (int k = 0; k < poly.Count; k++) { var p1 = poly[k]; var p2 = poly[(k + 1) % poly.Count]; sa += p1[0] * p2[1] - p1[1] * p2[0]; }
            if (Math.Abs(sa) > 1e-4) {
                var vpl = new Polyline(poly.Count) { Closed = true, LayerId = sa > 0 ? lyVCut : lyVFill };
                for (int vi = 0; vi < poly.Count; vi++) vpl.AddVertexAt(vi, new Point2d(poly[vi][0], poly[vi][1]), 0, 0, 0);
                ms.AppendEntity(vpl); tr.AddNewlyCreatedDBObject(vpl, true);
            }
        }

        if (qbx.Length >= 2 && maxX > minX)
        {
            var cp = LL.BuildClearPolygon(dmx, qbx, minX, maxX);
            var vpl = new Polyline(cp.Length) { Closed = true, LayerId = lyVClear };
            for (int i = 0; i < cp.Length; i++) vpl.AddVertexAt(i, new Point2d(cp[i][0], cp[i][1]), 0, 0, 0);
            ms.AppendEntity(vpl); tr.AddNewlyCreatedDBObject(vpl, true);
        }

        string kStr = LL.hua_Num2K(ter.Station);
        var matched = areaTexts.Where(t => t.TextString.TrimStart().StartsWith(kStr, StringComparison.OrdinalIgnoreCase)).ToList();
        areaTexts = (matched.Count > 0 ? matched : areaTexts).OrderByDescending(t => t.Position.Y).ToList();

        if (areaTexts.Count == 0)
        {
            var nt = new DBText { LayerId = CadDrawHelper.GetLayer(tr, lt, "HDM_标注_桩号面积", 2), Height = cfg.ModelTitleTextHeight * 0.88, HorizontalMode = TextHorizontalMode.TextCenter, Position = new Point3d(ter.CenterX, ter.MinY + 1.0, 0), AlignmentPoint = new Point3d(ter.CenterX, ter.MinY + 1.0, 0) };
            nt.AdjustAlignment(doc.Database); ms.AppendEntity(nt); tr.AddNewlyCreatedDBObject(nt, true); areaTexts.Add(nt);
        }

        var mainText = areaTexts[0];
        string unitStr = cfg.AreaUnit.Replace("㎡", "m%%178").Replace("²", "%%178");
        string FmtP(string p) => string.IsNullOrEmpty(p) ? "" : (p.EndsWith("=") || p.EndsWith(":") || p.EndsWith("：") ? p : p + ":");
        mainText.UpgradeOpen();
        mainText.TextString = $"{kStr} {FmtP(cfg.FillPrefix)}{fill:F3}{unitStr} {FmtP(cfg.CutPrefix)}{cut:F3}{unitStr} {FmtP(cfg.ClearPrefix)}{clear:F3}{unitStr}";
        if (mainText.HorizontalMode != TextHorizontalMode.TextLeft) mainText.AdjustAlignment(doc.Database);
        mainText.RecordGraphicsModified(true);

        if (rawInterimCurves.Count == 0 && areaTexts.Count > 1)
        {
            for (int i = 1; i < areaTexts.Count; i++) { areaTexts[i].UpgradeOpen(); areaTexts[i].Erase(); }
        }
        else if (rawInterimCurves.Count > 0)
        {
            if (areaTexts.Count == 1)
            {
                var stx = (DBText)mainText.Clone();
                stx.Position = new Point3d(mainText.Position.X, mainText.Position.Y - mainText.Height * 1.65, 0);
                if (stx.HorizontalMode != TextHorizontalMode.TextLeft) { stx.AlignmentPoint = stx.Position; stx.AdjustAlignment(doc.Database); }
                ms.AppendEntity(stx); tr.AddNewlyCreatedDBObject(stx, true); areaTexts.Add(stx);
            }
            int trimmedCount = (int)cf[6];
            double[][] designEnvArr = trimmedCount >= 2 ? Enumerable.Range(0, trimmedCount).Select(i => new[] { cf[7 + i * 2], cf[8 + i * 2] }).ToArray() : sjx;
            var periodResults = new List<InterimPeriodResult>();
            var prevEff = calcBase;
            foreach (var kv in rawInterimCurves.OrderBy(x => x.Key))
            {
                var curPts = ExtractCurvePts(kv.Value.cv).ToArray();
                if (curPts.Length < 2) continue;
                var pRes = InterimSurveyEngine.ComputeSinglePeriod(kv.Key, kv.Value.name, curPts, prevEff, calcBase, designEnvArr);
                periodResults.Add(pRes);
                prevEff = pRes.EffectivePoints;
                if (effInterimCurves.TryGetValue(kv.Key, out var epl) && pRes.EffectivePoints.Length >= 2) ReplacePolylinePts(epl, pRes.EffectivePoints);
            }
            if (periodResults.Count > 0)
            {
                var last = periodResults[periodResults.Count - 1];
                double fPct = fill > 1e-4 ? Math.Min(100.0, last.CumFillArea / fill * 100.0) : 100.0;
                double cPct = cut > 1e-4 ? Math.Min(100.0, last.CumCutArea / cut * 100.0) : 100.0;
                var subTx = areaTexts[1];
                subTx.UpgradeOpen();
                subTx.TextString = $"本期({last.PeriodName}): 填={last.PeriodFillArea:F3} 挖={last.PeriodCutArea:F3} | 累计: 填={last.CumFillArea:F3}({fPct:F1}%) 挖={last.CumCutArea:F3}({cPct:F1}%)";
                if (subTx.HorizontalMode != TextHorizontalMode.TextLeft) subTx.AdjustAlignment(doc.Database);
                subTx.RecordGraphicsModified(true);
            }
        }
    }
}






