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
    private static bool _recalcDetailedAll = false;
    private static string _recalcClearMode = "0.30";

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
        return all.Where(t => cx >= t.MinX - 15.0 && cx <= t.MaxX + 35.0).OrderBy(t => Math.Abs(cy - (t.MinY + t.MaxY) * 0.5)).FirstOrDefault();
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

    [CommandMethod("LL_TOGGLE_LANG", CommandFlags.Modal)]
    public static void ToggleLanguage()
    {
        var cfg = HdmPlotConfig.Load();
        cfg.IsEnglish = !cfg.IsEnglish;
        cfg.Save();
        var doc = Application.DocumentManager.MdiActiveDocument;
        doc?.Editor.WriteMessage(cfg.IsEnglish ? "\n[LL-autocad] Switched to English Mode (reload DLL or reopen Ribbon to refresh button labels).\n" : "\n[LL-autocad] 已切换为中文模式。\n");
    }

    [CommandMethod("LL_ADOPT", CommandFlags.Modal)]
    public static void AdoptExternalSections()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var ed = doc.Editor;
        string? PickLayer(string msg) {
            var r = ed.GetEntity(new PromptEntityOptions(msg));
            if (r.Status != PromptStatus.OK) return null;
            using var dlock = doc.LockDocument();
            using var tr = doc.Database.TransactionManager.StartTransaction();
            var ly = (tr.GetObject(r.ObjectId, OpenMode.ForRead) as Entity)?.Layer;
            tr.Commit();
            return ly;
        }
        string? lyCenter = PickLayer("\n[1/4] 请点选样本【中桩垂直线】: ");
        if (string.IsNullOrEmpty(lyCenter)) return;
        string? lyStation = PickLayer("\n[2/4] 请点选样本【桩号文字】(如 K1+000): ");
        if (string.IsNullOrEmpty(lyStation)) return;
        string? lyGround = PickLayer("\n[3/4] 请点选样本【原地面线】: ");
        if (string.IsNullOrEmpty(lyGround)) return;

        var desLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var selDes = ed.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n[4/4] 请点选样本【设计路面/边坡线】(可多选，回车确认): " });
        if (selDes.Status != PromptStatus.OK) return;
        using (var tr0 = doc.Database.TransactionManager.StartTransaction()) {
            foreach (SelectedObject so in selDes.Value)
                if (so != null && tr0.GetObject(so.ObjectId, OpenMode.ForRead) is Entity e) desLayers.Add(e.Layer);
            tr0.Commit();
        }

        var selAll = ed.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n请框选要批量接管的全部横断面: " });
        if (selAll.Status != PromptStatus.OK) return;

        using var dlock = doc.LockDocument();
            using var tr = doc.Database.TransactionManager.StartTransaction();
        var lt = (LayerTable)tr.GetObject(doc.Database.LayerTableId, OpenMode.ForRead);
        var regTbl = (RegAppTable)tr.GetObject(doc.Database.RegAppTableId, OpenMode.ForRead);
        if (!regTbl.Has(AcadHdmCanvas.AnchorRegAppName)) {
            regTbl.UpgradeOpen();
            var rec = new RegAppTableRecord { Name = AcadHdmCanvas.AnchorRegAppName };
            regTbl.Add(rec); tr.AddNewlyCreatedDBObject(rec, true);
        }
        var idCenter = CadDrawHelper.GetLayer(tr, lt, "HDM_中桩中心线", 1);
        var idGround = CadDrawHelper.GetLayer(tr, lt, "HDM_原地面线", 8);
        var idRoad = CadDrawHelper.GetLayer(tr, lt, "HDM_设计路面线", 3);

        var cLines = new List<(Line ln, double cx, double minY, double maxY)>();
        var stTexts = new List<(double st, double x, double y)>();
        var curves = new List<(Curve cv, string origLy, double mx, double my)>();

        foreach (SelectedObject so in selAll.Value) {
            if (so == null || so.ObjectId.IsErased || tr.GetObject(so.ObjectId, OpenMode.ForRead) is not Entity ent) continue;
            if (ent.Layer.Equals(lyCenter, StringComparison.OrdinalIgnoreCase) && ent is Line ln) {
                cLines.Add((ln, (ln.StartPoint.X + ln.EndPoint.X) * 0.5, Math.Min(ln.StartPoint.Y, ln.EndPoint.Y), Math.Max(ln.StartPoint.Y, ln.EndPoint.Y)));
            } else if (ent.Layer.Equals(lyStation, StringComparison.OrdinalIgnoreCase) && (ent is DBText || ent is MText)) {
                string raw = ent is DBText dt ? dt.TextString : ((MText)ent).Text;
                var m = Regex.Match(raw, @"[Kk](\d+)\+(\d+(?:\.\d+)?)");
                if (m.Success) {
                    double k = double.Parse(m.Groups[1].Value) * 1000.0 + double.Parse(m.Groups[2].Value);
                    var pos = ent is DBText dt2 ? dt2.Position : ((MText)ent).Location;
                    stTexts.Add((k, pos.X, pos.Y));
                }
            } else if (ent is Curve cv && (ent.Layer.Equals(lyGround, StringComparison.OrdinalIgnoreCase) || desLayers.Contains(ent.Layer))) {
                try { var ext = cv.GeometricExtents; curves.Add((cv, ent.Layer, (ext.MinPoint.X + ext.MaxPoint.X) * 0.5, (ext.MinPoint.Y + ext.MaxPoint.Y) * 0.5)); } catch { }
            }
        }

        int adopted = 0;
        foreach (var (ln, cx, minY, maxY) in cLines) {
            var nearSt = stTexts.Where(t => Math.Abs(t.x - cx) < 25.0).OrderBy(t => Math.Abs(t.y - (minY + maxY) * 0.5)).FirstOrDefault();
            if (nearSt == default) continue;
            double st = nearSt.st, midY = (minY + maxY) * 0.5;
            var myCvs = curves.Where(c => Math.Abs(c.mx - cx) < 35.0 && Math.Abs(c.my - midY) < (maxY - minY) * 0.85 + 8.0).ToList();
            if (myCvs.Count == 0) continue;

            double bMinX = cx - 25.0, bMaxX = cx + 25.0, bMinY = minY - 5.0, bMaxY = maxY + 3.0;
            ln.UpgradeOpen(); ln.LayerId = idCenter;
            using (var rb = new ResultBuffer(
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, AcadHdmCanvas.AnchorRegAppName),
                new TypedValue((int)DxfCode.ExtendedDataReal, st),
                new TypedValue((int)DxfCode.ExtendedDataReal, cx),
                new TypedValue((int)DxfCode.ExtendedDataReal, minY),
                new TypedValue((int)DxfCode.ExtendedDataReal, bMinX),
                new TypedValue((int)DxfCode.ExtendedDataReal, bMinY),
                new TypedValue((int)DxfCode.ExtendedDataReal, bMaxX),
                new TypedValue((int)DxfCode.ExtendedDataReal, bMaxY))) ln.XData = rb;

            foreach (var (cv, origLy, _, _) in myCvs) {
                cv.UpgradeOpen();
                cv.LayerId = origLy.Equals(lyGround, StringComparison.OrdinalIgnoreCase) ? idGround : idRoad;
                using var rb = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, AcadHdmCanvas.AnchorRegAppName), new TypedValue((int)DxfCode.ExtendedDataReal, st));
                cv.XData = rb;
            }
            adopted++;
        }
        tr.Commit();
        ed.WriteMessage($"\n[LL-autocad] 已批量接管 {adopted} 个外部设计横断面，现在可直接框选执行 LL_RECALC 重算或绘制收方线！\n");
    }

    [CommandMethod("LL_EXPORT_SUMMARY", CommandFlags.Modal)]
    public static void ExportSummaryCsv()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var ed = doc.Editor;
        var sel = ed.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n请框选要导出汇总的横断面 (直接回车导出全图): " });
        if (sel.Status == PromptStatus.Cancel) return;

        using var dlock = doc.LockDocument();
            using var tr = doc.Database.TransactionManager.StartTransaction();
        var allTers = LoadTerritoriesFromDb(doc.Database, tr).OrderBy(t => t.Station).ToList();
        if (allTers.Count == 0) { ed.WriteMessage("\n[LL-autocad] 未找到横断面锚点。\n"); tr.Commit(); return; }

        var targetTers = new List<SectionTerritory>();
        if (sel.Status == PromptStatus.OK)
        {
            var hit = new HashSet<SectionTerritory>();
            foreach (SelectedObject so in sel.Value)
            {
                if (so == null || so.ObjectId.IsErased || tr.GetObject(so.ObjectId, OpenMode.ForRead) is not Entity ent || ent.Layer.Equals("HDM_图框", StringComparison.OrdinalIgnoreCase)) continue;
                var m = MatchTerritory(ent, allTers);
                if (m != null) hit.Add(m);
            }
            targetTers = hit.OrderBy(t => t.Station).ToList();
        }
        else targetTers = allTers;

        if (targetTers.Count == 0) { ed.WriteMessage("\n[LL-autocad] 未选中有效横断面。\n"); tr.Commit(); return; }

        string? outPath = CadDrawHelper.PickSaveFile("CSV 工程量汇总表 (*.csv)|*.csv");
        if (string.IsNullOrEmpty(outPath)) { tr.Commit(); return; }

        var bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
        var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
        var textsByTer = targetTers.ToDictionary(t => t, _ => new List<DBText>());
        foreach (ObjectId id in ms)
        {
            if (id.IsErased || tr.GetObject(id, OpenMode.ForRead) is not DBText tx || !tx.Layer.Equals("HDM_标注_桩号面积", StringComparison.OrdinalIgnoreCase)) continue;
            var owner = MatchTerritory(tx, targetTers);
            if (owner != null) textsByTer[owner].Add(tx);
        }

        double ParseNum(string s) { var m = Regex.Match(s, @"-?\d+(?:\.\d+)?"); return m.Success ? double.Parse(m.Value) : 0.0; }
        var secData = new List<(double k, string kStr, double dF, double dC, double clr, double bf, Dictionary<string, (double f, double c)> periods, double cumF, double cumC)>();
        var allPeriodNames = new SortedSet<string>();

        foreach (var t in targetTers)
        {
            var rows = textsByTer[t].GroupBy(tx => Math.Round(tx.Position.Y, 2)).OrderByDescending(g => g.Key).Select(g => g.OrderBy(tx => tx.Position.X).Select(tx => tx.TextString.Trim()).ToList()).ToList();
            double dF = 0, dC = 0, clr = 0, bf = 0, cumF = 0, cumC = 0;
            var pDict = new Dictionary<string, (double f, double c)>();
            foreach (var r in rows)
            {
                if (r.Count < 3) continue;
                string label = r[0];
                if ((label == "设计总量" || label == "Design Total")) { dF = ParseNum(r[1]); dC = ParseNum(r[2]); }
                else if ((label == "清表数量" || label == "Clearing")) { clr = ParseNum(r[1]); }
                else if ((label == "累计完成" || label == "Cumulative")) { cumF = ParseNum(r[1]); cumC = ParseNum(r[2]); }
                else if (Regex.IsMatch(label, @"^(?:第\d+期|Period \d+)$")) { pDict[label] = (ParseNum(r[1]), ParseNum(r[2])); allPeriodNames.Add(label); }
            }
            secData.Add((t.Station, LL.hua_Num2K(t.Station), dF, dC, clr, bf, pDict, cumF, cumC));
        }

        var pNames = allPeriodNames.ToList();
        var header = HdmPlotConfig.UseEn ? new List<string> { "No.", "Station", "RawStation", "Dist(m)", "DesFillArea", "DesCutArea", "ClearArea", "BackfillArea" } : new List<string> { "序号", "桩号", "数字桩号", "间距(m)", "设计填面积", "设计挖面积", "清表面积", "换填面积" };
        foreach (var pn in pNames) { header.Add(HdmPlotConfig.UseEn ? $"{pn} FillArea" : $"{pn}填面积"); header.Add(HdmPlotConfig.UseEn ? $"{pn} CutArea" : $"{pn}挖面积"); }
        if (pNames.Count > 0) { if (HdmPlotConfig.UseEn) { header.Add("CumFillArea"); header.Add("CumCutArea"); } else { header.Add("累计填面积"); header.Add("累计挖面积"); } }
        header.AddRange(HdmPlotConfig.UseEn ? new[] { "DesFillVol", "DesCutVol", "ClearVol", "BackfillVol" } : new[] { "设计填体积", "设计挖体积", "清表体积", "换填体积" });
        foreach (var pn in pNames) { header.Add(HdmPlotConfig.UseEn ? $"{pn} FillVol" : $"{pn}填体积"); header.Add(HdmPlotConfig.UseEn ? $"{pn} CutVol" : $"{pn}挖体积"); }
        if (pNames.Count > 0) { if (HdmPlotConfig.UseEn) { header.Add("CumFillVol"); header.Add("CumCutVol"); } else { header.Add("累计填体积"); header.Add("累计挖体积"); } }

        var csv = new List<string> { string.Join(",", header) };
        double totDist = 0, totDF = 0, totDC = 0, totClr = 0, totBf = 0, totCumF = 0, totCumC = 0;
        var totPF = new double[pNames.Count]; var totPC = new double[pNames.Count];

        for (int i = 0; i < secData.Count; i++)
        {
            var cur = secData[i];
            double dist = i == 0 ? 0.0 : cur.k - secData[i - 1].k;
            double vDF = i == 0 ? 0.0 : (cur.dF + secData[i - 1].dF) * 0.5 * dist;
            double vDC = i == 0 ? 0.0 : (cur.dC + secData[i - 1].dC) * 0.5 * dist;
            double vClr = i == 0 ? 0.0 : (cur.clr + secData[i - 1].clr) * 0.5 * dist; double vBf = i == 0 ? 0.0 : (cur.bf + secData[i - 1].bf) * 0.5 * dist;
            double vCumF = i == 0 ? 0.0 : (cur.cumF + secData[i - 1].cumF) * 0.5 * dist;
            double vCumC = i == 0 ? 0.0 : (cur.cumC + secData[i - 1].cumC) * 0.5 * dist;
            totDist += dist; totDF += vDF; totDC += vDC; totClr += vClr; totBf += vBf; totCumF += vCumF; totCumC += vCumC;

            var row = new List<string> { (i + 1).ToString(), cur.kStr, $"{cur.k:F3}", i == 0 ? "-" : $"{dist:F3}", $"{cur.dF:F3}", $"{cur.dC:F3}", $"{cur.clr:F3}", $"{cur.bf:F3}" };
            foreach (var pn in pNames) { var v = cur.periods.TryGetValue(pn, out var pv) ? pv : (0.0, 0.0); row.Add($"{v.Item1:F3}"); row.Add($"{v.Item2:F3}"); }
            if (pNames.Count > 0) { row.Add($"{cur.cumF:F3}"); row.Add($"{cur.cumC:F3}"); }
            row.AddRange(new[] { $"{vDF:F3}", $"{vDC:F3}", $"{vClr:F3}", $"{vBf:F3}" });
            for (int pi = 0; pi < pNames.Count; pi++)
            {
                var c1 = cur.periods.TryGetValue(pNames[pi], out var v1) ? v1 : (0.0, 0.0);
                var c0 = i == 0 ? (0.0, 0.0) : (secData[i - 1].periods.TryGetValue(pNames[pi], out var v0) ? v0 : (0.0, 0.0));
                double vpF = i == 0 ? 0.0 : (c1.Item1 + c0.Item1) * 0.5 * dist, vpC = i == 0 ? 0.0 : (c1.Item2 + c0.Item2) * 0.5 * dist;
                totPF[pi] += vpF; totPC[pi] += vpC;
                row.Add($"{vpF:F3}"); row.Add($"{vpC:F3}");
            }
            if (pNames.Count > 0) { row.Add($"{vCumF:F3}"); row.Add($"{vCumC:F3}"); }
            csv.Add(string.Join(",", row));
        }

        var sumRow = new List<string> { HdmPlotConfig.UseEn ? "Total" : "合计", "-", "-", $"{totDist:F3}", "-", "-", "-" };
        foreach (var _ in pNames) { sumRow.Add("-"); sumRow.Add("-"); }
        if (pNames.Count > 0) { sumRow.Add("-"); sumRow.Add("-"); }
        sumRow.AddRange(new[] { $"{totDF:F3}", $"{totDC:F3}", $"{totClr:F3}", $"{totBf:F3}" });
        for (int pi = 0; pi < pNames.Count; pi++) { sumRow.Add($"{totPF[pi]:F3}"); sumRow.Add($"{totPC[pi]:F3}"); }
        if (pNames.Count > 0) { sumRow.Add($"{totCumF:F3}"); sumRow.Add($"{totCumC:F3}"); }
        csv.Add(string.Join(",", sumRow));

        System.IO.File.WriteAllLines(outPath, csv, new System.Text.UTF8Encoding(true));
        ed.WriteMessage($"\n[LL-autocad] 已导出 {secData.Count} 个断面的工程量汇总表至: {outPath}\n");
        tr.Commit();
    }
    [CommandMethod("LL_EXPORT_ANCHORS", CommandFlags.Modal)]
    public static void ExportAnchorsCsv()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var kw = new PromptKeywordOptions("\n是否同时导出设计线/地面线/清表线坐标? [是(Y)/否(N)]", "Y N");
        kw.Keywords.Default = "N";
        var kr = doc.Editor.GetKeywords(kw);
        if (kr.Status != PromptStatus.OK) return;
        bool exportLines = kr.StringResult == "Y";

        string? outPath = CadDrawHelper.PickSaveFile("CSV 断面坐标表 (*.csv)|*.csv");
        if (string.IsNullOrEmpty(outPath)) return;
        using var dlock = doc.LockDocument();
            using var tr = doc.Database.TransactionManager.StartTransaction();
        var ters = LoadTerritoriesFromDb(doc.Database, tr).OrderBy(t => t.Station).ToList();
        var bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
        var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

        var curves = new List<Curve>();
        foreach (ObjectId id in ms)
            if (!id.IsErased && tr.GetObject(id, OpenMode.ForRead) is Curve cv && cv.Layer.StartsWith("HDM_", StringComparison.OrdinalIgnoreCase))
                curves.Add(cv);

        var lines = new List<string> { "桩号,数字桩号,类型,点序号,偏距B,真实高程Z,CAD绝对X,CAD绝对Y" };
        foreach (var t in ters)
        {
            string kStr = LL.hua_Num2K(t.Station);
            var myCurves = curves.Where(c => MatchTerritory(c, ters) == t).ToList();
            var roadPts = myCurves.Where(c => c.Layer.Equals("HDM_设计路面线", StringComparison.OrdinalIgnoreCase)).SelectMany(ExtractCurvePts).OrderBy(p => p[0]).ToArray();
            double desAbsY = roadPts.Length >= 2 ? LL.FromXgetY(roadPts, t.CenterX) : t.Y0Base;
            lines.Add($"{kStr},{t.Station:F3},锚点,0,0.000,{(desAbsY - t.Y0Base):F3},{t.CenterX:F4},{desAbsY:F4}");

            if (!exportLines) continue;
            void DumpChain(string typeName, IEnumerable<double[]> pts)
            {
                int idx = 1;
                foreach (var pt in pts)
                    lines.Add($"{kStr},{t.Station:F3},{typeName},{idx++},{(pt[0] - t.CenterX):F3},{(pt[1] - t.Y0Base):F3},{pt[0]:F4},{pt[1]:F4}");
            }
            var desPts = myCurves.Where(c => c.Layer.Equals("HDM_设计路面线", StringComparison.OrdinalIgnoreCase) || c.Layer.Equals("HDM_设计边坡线", StringComparison.OrdinalIgnoreCase)).Select(ExtractCurvePts).Where(c => c.Count >= 2).OrderBy(c => c[0][0]).SelectMany(c => c);
            var gndPts = myCurves.Where(c => c.Layer.Equals("HDM_原地面线", StringComparison.OrdinalIgnoreCase)).Select(ExtractCurvePts).Where(c => c.Count >= 2).OrderBy(c => c[0][0]).SelectMany(c => c);
            var clrPts = myCurves.Where(c => c.Layer.Equals("HDM_清表线", StringComparison.OrdinalIgnoreCase)).Select(ExtractCurvePts).Where(c => c.Count >= 2).OrderBy(c => c[0][0]).SelectMany(c => c);
            DumpChain("设计线", desPts);
            DumpChain("地面线", gndPts);
            DumpChain("清表线", clrPts);
        }
        System.IO.File.WriteAllLines(outPath, lines, new System.Text.UTF8Encoding(true));
        doc.Editor.WriteMessage($"\n[LL-autocad] 已导出 {ters.Count} 个断面数据至: {outPath}\n");
        tr.Commit();
    }

    [CommandMethod("LL_DRAW_INTERIM", CommandFlags.Modal)]
    public static void DrawInterimLine()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var ed = doc.Editor;
        int nextIdx = 1;
        using (doc.LockDocument()) using (var tr = doc.Database.TransactionManager.StartTransaction()) {
            var lt = (LayerTable)tr.GetObject(doc.Database.LayerTableId, OpenMode.ForRead);
            foreach (ObjectId id in lt) {
                var ltr = (LayerTableRecord)tr.GetObject(id, OpenMode.ForRead);
                var m = Regex.Match(ltr.Name, @"^HDM_实测_(\d+)_");
                if (m.Success) nextIdx = Math.Max(nextIdx, int.Parse(m.Groups[1].Value) + 1);
            }
            tr.Commit();
        }
        var pInt = new PromptIntegerOptions($"\n请输入收方期号 <{nextIdx}>: ") { AllowNone = true, DefaultValue = nextIdx, LowerLimit = 1, UpperLimit = 99 };
        var rInt = ed.GetInteger(pInt);
        if (rInt.Status == PromptStatus.Cancel) return;
        int idx = rInt.Status == PromptStatus.None ? nextIdx : rInt.Value;

        var pStr = new PromptStringOptions($"\n请输入本期名称/日期 <第{idx}期>: ") { AllowSpaces = false };
        var rStr = ed.GetString(pStr);
        if (rStr.Status == PromptStatus.Cancel) return;
        string name = string.IsNullOrWhiteSpace(rStr.StringResult) ? $"第{idx}期" : rStr.StringResult.Trim();

        string layerName = $"HDM_实测_{idx:D2}_{name}";
        using (doc.LockDocument()) using (var tr = doc.Database.TransactionManager.StartTransaction()) {
            var lt = (LayerTable)tr.GetObject(doc.Database.LayerTableId, OpenMode.ForRead);
            var lId = CadDrawHelper.GetLayer(tr, lt, layerName, 2);
            doc.Database.Clayer = lId;
            tr.Commit();
        }
        ed.WriteMessage($"\n[LL-autocad] 已自动切换至虚线图层【{layerName}】，请直接绘制收方多段线，画完后点击【框选重算】即可！\n");
        doc.SendStringToExecute("_.PLINE ", true, false, false);
    }

    public static void RecalcSingleFromInspector(double station, double clearDepth, double deltaDesignY = 0.0, double? leftM = null, double? rightM = null)
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        using var dlock = doc.LockDocument();
        using var tr = doc.Database.TransactionManager.StartTransaction();
        var territories = LoadTerritoriesFromDb(doc.Database, tr);
        var ter = territories.FirstOrDefault(t => Math.Abs(t.Station - station) < 1e-3);
        if (ter == null) { tr.Commit(); return; }
        var bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
        var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

        if (Math.Abs(deltaDesignY) > 1e-6)
        {
            var mat = Autodesk.AutoCAD.Geometry.Matrix3d.Displacement(new Autodesk.AutoCAD.Geometry.Vector3d(0, deltaDesignY, 0));
            foreach (ObjectId id in ms)
                if (tr.GetObject(id, OpenMode.ForRead) is Entity ent && (ent.Layer == "HDM_设计路面线" || ent.Layer == "HDM_设计边坡线" || ent.Layer == "HDM_路面结构层"))
                    if (MatchTerritory(ent, territories) is { } h && Math.Abs(h.Station - station) < 1e-3) { ent.UpgradeOpen(); ent.TransformBy(mat); }
        }

        if (leftM.HasValue || rightM.HasValue)
        {
            var gndPts = new List<double[]>();
            var roadPts = new List<double[]>();
            var oldSlopes = new List<Entity>();
            foreach (ObjectId id in ms)
            {
                if (tr.GetObject(id, OpenMode.ForRead) is not Entity ent) continue;
                if (MatchTerritory(ent, territories) is not { } h || Math.Abs(h.Station - station) >= 1e-3) continue;
                if (ent.Layer == "HDM_原地面线" && ent is Curve cg) gndPts.AddRange(ExtractCurvePts(cg));
                else if (ent.Layer == "HDM_设计路面线" && ent is Curve cr) roadPts.AddRange(ExtractCurvePts(cr));
                else if (ent.Layer == "HDM_设计边坡线" || ent.Layer == "HDM_标注_边坡坡比") oldSlopes.Add(ent);
            }
            var gArr = gndPts.OrderBy(pt => pt[0]).ToArray();
            var rArr = roadPts.OrderBy(pt => pt[0]).ToArray();
            if (gArr.Length >= 2 && rArr.Length >= 2)
            {
                foreach (var e in oldSlopes) { e.UpgradeOpen(); e.Erase(); }
                double[][] Shoot(double[] p0, int dir, double m)
                {
                    double gy = hengduanmian.LL.FromXgetY(gArr, p0[0]);
                    double sgn = (!double.IsNaN(gy) && p0[1] < gy) ? 1.0 : -1.0;
                    double[] pFar = new[] { p0[0] + dir * 200.0, p0[1] + sgn * (200.0 / m) };
                    for (int k = 0; k < gArr.Length - 1; k++)
                    {
                        double[]? hit = null; { double x1=p0[0],y1=p0[1],x2=pFar[0],y2=pFar[1],x3=gArr[k][0],y3=gArr[k][1],x4=gArr[k+1][0],y4=gArr[k+1][1],dn=(x1-x2)*(y3-y4)-(y1-y2)*(x3-x4); if(Math.Abs(dn)>1e-12){ double t=((x1-x3)*(y3-y4)-(y1-y3)*(x3-x4))/dn, u=((x1-x3)*(y1-y2)-(y1-y3)*(x1-x2))/dn; if(t>=0&&t<=1&&u>=0&&u<=1) hit=new[]{x1+t*(x2-x1),y1+t*(y2-y1)}; } }
                        if (hit != null && (hit[0] - p0[0]) * dir > 1e-3) return new[] { p0, hit };
                    }
                    return new[] { p0, new[] { p0[0] + dir * 3.0, p0[1] + sgn * (3.0 / m) } };
                }
                void AddSlopePl(double[][] pts)
                {
                    var pl = new Polyline(pts.Length) { Layer = "HDM_设计边坡线" };
                    for (int k = 0; k < pts.Length; k++) pl.AddVertexAt(k, new Point2d(pts[k][0], pts[k][1]), 0, 0, 0);
                    ms.AppendEntity(pl); tr.AddNewlyCreatedDBObject(pl, true);
                }
                AddSlopePl(Shoot(rArr[0], -1, leftM ?? 1.5));
                AddSlopePl(Shoot(rArr[^1], 1, rightM ?? 1.5));
            }
        }

        var cfg = HdmPlotConfig.Load();
        RecalcTerritory(doc, tr, ter, territories, clearDepth, cfg);
        tr.Commit();
        doc.Editor.Regen();
    }

    [CommandMethod("LL_RECALC", CommandFlags.Modal)]
    public static void RecalcSelected()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var kw = new PromptKeywordOptions("\n是否展开列出所有历史收方期? [是(Y)/否(N)]", "Y N"); kw.Keywords.Default = _recalcDetailedAll ? "Y" : "N"; var kr = doc.Editor.GetKeywords(kw); if (kr.Status != PromptStatus.OK) return; _recalcDetailedAll = kr.StringResult == "Y"; var sel = doc.Editor.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n请框选要重算面积的横断面: " });
        if (sel.Status != PromptStatus.OK) return;

        try
        {
            using var dlock = doc.LockDocument();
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
            double cd = _recalcClearMode == "A" ? -1.0 : double.Parse(_recalcClearMode);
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
        string aFmt = "F" + cfg.AreaDecimals;
        var bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
        var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
        var lt = (LayerTable)tr.GetObject(doc.Database.LayerTableId, OpenMode.ForRead);

        var groundChains = new List<List<double[]>>();
        var designChains = new List<List<double[]>>();
        var layerPolys = new List<double[][]>();
        var areaTexts = new List<DBText>();
        var areaLines = new List<Line>();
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

            var owner = allTers.Where(t => cx >= t.MinX - 15.0 && cx <= t.MaxX + 35.0).OrderBy(t => Math.Abs(cy - (t.MinY + t.MaxY) * 0.5)).FirstOrDefault();
            if (owner != ter) continue;

            string ly = ent.Layer;
            if (ly.StartsWith("HDM_复核_", StringComparison.OrdinalIgnoreCase)) { ent.UpgradeOpen(); ent.Erase(); continue; }
            if (ly.Equals("HDM_原地面线", StringComparison.OrdinalIgnoreCase) && ent is Curve gc) groundChains.Add(ExtractCurvePts(gc));
            else if ((ly.Equals("HDM_设计路面线", StringComparison.OrdinalIgnoreCase) || ly.Equals("HDM_设计边坡线", StringComparison.OrdinalIgnoreCase)) && ent is Curve dc) designChains.Add(ExtractCurvePts(dc));
            else if (ly.Equals("HDM_路面结构层", StringComparison.OrdinalIgnoreCase) && ent is Polyline lpl && lpl.NumberOfVertices >= 4) { var pts = new double[lpl.NumberOfVertices][]; for (int vi = 0; vi < lpl.NumberOfVertices; vi++) { var pt = lpl.GetPoint2dAt(vi); pts[vi] = new[] { pt.X, pt.Y }; } layerPolys.Add(pts); } else if (ly.Equals("HDM_清表线", StringComparison.OrdinalIgnoreCase) && ent is Polyline cpl) clearPl = cpl;
            else if (ly.Equals("HDM_标注_桩号面积", StringComparison.OrdinalIgnoreCase)) { if (ent is DBText areaTx) areaTexts.Add(areaTx); else if (ent is Line areaLn) areaLines.Add(areaLn); }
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

        double stdCd = clearDepth < 0 ? (cfg.ClearDepth > 0 ? cfg.ClearDepth : 0.30) : clearDepth;
        var stdQbx = LL.hua_OffsetPolyline(dmx, -stdCd);
        var actualQbx = clearPl != null ? ExtractCurvePts(clearPl).ToArray() : Array.Empty<double[]>();
        bool hasActual = actualQbx.Length >= 2 && (clearDepth < 0 || GetStampedStation(clearPl!) == null);
        var qbx = hasActual ? actualQbx : stdQbx;
        var effBaseLine = qbx;
        if (hasActual && stdQbx.Length >= 2)
        {
            var xs = new SortedSet<double>();
            foreach (var pt in stdQbx) xs.Add(Math.Round(pt[0], 5));
            foreach (var pt in actualQbx) xs.Add(Math.Round(pt[0], 5));
            effBaseLine = xs.Select(x => new[] { x, Math.Max(LL.FromXgetY(stdQbx, x), LL.FromXgetY(actualQbx, x)) }).ToArray();
        }
        var calcBase = (effBaseLine.Length >= 2 ? effBaseLine : dmx).Select(p => new[] { p[0], p[1] }).ToArray();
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
        double clear = (effBaseLine.Length >= 2 && maxX > minX) ? LL.hua_PolygonArea(LL.BuildClearPolygon(dmx, effBaseLine, minX, maxX)) : 0.0;
        double backfill = 0.0;
        double[][] backfillPoly = Array.Empty<double[]>();
        if (hasActual && stdQbx.Length >= 2 && maxX > minX)
        {
            var upperB = new List<double[]> { new[] { minX, LL.FromXgetY(stdQbx, minX) } };
            foreach (var pt in stdQbx) if (pt[0] > minX && pt[0] < maxX) upperB.Add(pt);
            upperB.Add(new[] { maxX, LL.FromXgetY(stdQbx, maxX) });
            var lowerB = new List<double[]> { new[] { minX, LL.FromXgetY(effBaseLine, minX) } };
            foreach (var pt in effBaseLine) if (pt[0] > minX && pt[0] < maxX) lowerB.Add(pt);
            lowerB.Add(new[] { maxX, LL.FromXgetY(effBaseLine, maxX) });
            var bfPts = new List<double[]>(upperB);
            for (int bi = lowerB.Count - 1; bi >= 0; bi--) bfPts.Add(lowerB[bi]);
            backfillPoly = bfPts.ToArray();
            backfill = LL.hua_PolygonArea(backfillPoly);
            if (backfill > 1e-4)
            {
                var lyVBf = CadDrawHelper.GetLayer(tr, lt, "HDM_复核_换填框", 30);
                var bpl = new Polyline(backfillPoly.Length) { Closed = true, LayerId = lyVBf };
                for (int bi = 0; bi < backfillPoly.Length; bi++) bpl.AddVertexAt(bi, new Point2d(backfillPoly[bi][0], backfillPoly[bi][1]), 0, 0, 0);
                ms.AppendEntity(bpl); tr.AddNewlyCreatedDBObject(bpl, true);
            }
        }

        if (!hasActual && clearPl != null && qbx.Length >= 2 && maxX > minX)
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
        var rowsByY = areaTexts.GroupBy(t => Math.Round(t.Position.Y, 2)).OrderByDescending(g => g.Key).Select(g => g.OrderBy(t => t.Position.X).ToList()).ToList();
        void SetRowVals(int rIdx, string c0, string c1, string c2)
        {
            if (rIdx >= rowsByY.Count) return;
            var rCells = rowsByY[rIdx];
            if (rCells.Count >= 1 && c0 != null) { rCells[0].UpgradeOpen(); rCells[0].TextString = c0; rCells[0].AdjustAlignment(doc.Database); rCells[0].RecordGraphicsModified(true); }
            if (rCells.Count >= 2) { rCells[1].UpgradeOpen(); rCells[1].TextString = c1; rCells[1].AdjustAlignment(doc.Database); rCells[1].RecordGraphicsModified(true); }
            if (rCells.Count >= 3) { rCells[2].UpgradeOpen(); rCells[2].TextString = c2; rCells[2].AdjustAlignment(doc.Database); rCells[2].RecordGraphicsModified(true); }
        }
        SetRowVals(1, null!, fill.ToString(aFmt), cut.ToString(aFmt));
        SetRowVals(2, null!, clear.ToString(aFmt), backfill > 1e-4 ? (cfg.IsEnglish ? $"Backfill:{backfill:F3}" : $"换填:{backfill:F3}") : "-");

        if (rawInterimCurves.Count > 0)
        {
            int[] pColors = { 4, 3, 6, 30, 5, 1 };
            var envPts = new List<double[]> { new[] { minX, LL.FromXgetY(rawSjx.ToArray(), minX) } }; foreach (var pt in rawSjx) if (pt[0] > minX && pt[0] < maxX) envPts.Add(pt); envPts.Add(new[] { maxX, LL.FromXgetY(rawSjx.ToArray(), maxX) }); double[][] designEnvArr = envPts.ToArray();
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
                else if (pRes.EffectivePoints.Length >= 2)
                {
                    var lyEff = CadDrawHelper.GetLayer(tr, lt, $"HDM_计量_{kv.Key:D2}_{kv.Value.name}", 6);
                    var npl = new Polyline(pRes.EffectivePoints.Length) { LayerId = lyEff };
                    for (int vi = 0; vi < pRes.EffectivePoints.Length; vi++) npl.AddVertexAt(vi, new Point2d(pRes.EffectivePoints[vi][0], pRes.EffectivePoints[vi][1]), 0, 0, 0);
                    ms.AppendEntity(npl); tr.AddNewlyCreatedDBObject(npl, true);
                }
                string vTag = $"HDM_复核_{kv.Key:D2}_{kv.Value.name}";
                short fCol = (short)pColors[(kv.Key - 1) % pColors.Length];
                if (pRes.FillPolygons.Count > 0) { var lyF = CadDrawHelper.GetLayer(tr, lt, vTag + "_填方", fCol); foreach (var fp in pRes.FillPolygons) if (fp.Length >= 3) { var pl = new Polyline(fp.Length) { Closed = true, LayerId = lyF }; for (int vi = 0; vi < fp.Length; vi++) pl.AddVertexAt(vi, new Point2d(fp[vi][0], fp[vi][1]), 0, 0, 0); ms.AppendEntity(pl); tr.AddNewlyCreatedDBObject(pl, true); } }
                if (pRes.CutPolygons.Count > 0) { var lyC = CadDrawHelper.GetLayer(tr, lt, vTag + "_挖方", 2); foreach (var cp in pRes.CutPolygons) if (cp.Length >= 3) { var pl = new Polyline(cp.Length) { Closed = true, LayerId = lyC }; for (int vi = 0; vi < cp.Length; vi++) pl.AddVertexAt(vi, new Point2d(cp[vi][0], cp[vi][1]), 0, 0, 0); ms.AppendEntity(pl); tr.AddNewlyCreatedDBObject(pl, true); } }
            }
            if (periodResults.Count > 0)
            {
                var lp = periodResults[^1];
                SetRowVals(3, cfg.IsEnglish ? $"Period {lp.PeriodIndex:D2}" : $"第{lp.PeriodIndex:D2}期", $"{lp.PeriodFillArea.ToString(aFmt)}", $"{lp.PeriodCutArea.ToString(aFmt)}");
                double fPct = fill > 1e-4 ? Math.Min(100.0, lp.CumFillArea / fill * 100.0) : 100.0;
                double cPct = cut > 1e-4 ? Math.Min(100.0, lp.CumCutArea / cut * 100.0) : 100.0;
                int needRows = 3 + (_recalcDetailedAll ? periodResults.Count : 1) + 1; if (areaLines.Count >= 6 && rowsByY.Count != needRows) { double detailH = cfg.ModelDetailTextHeight, rowH = detailH * 2.1; double tblX = areaLines.Min(l => Math.Min(l.StartPoint.X, l.EndPoint.X)), tblY = areaLines.Max(l => Math.Max(l.StartPoint.Y, l.EndPoint.Y)); var vXs = areaLines.Where(l => Math.Abs(l.StartPoint.X - l.EndPoint.X) < 1e-4).Select(l => l.StartPoint.X).OrderBy(x => x).ToList(); double[] cW = vXs.Count >= 4 ? new[] { vXs[1] - vXs[0], vXs[2] - vXs[1], vXs[3] - vXs[2] } : new[] { detailH * 7.8, detailH * 7.6, detailH * 7.6 }; string unitStr = cfg.AreaUnit.Replace("㎡", "m%%178").Replace("²", "%%178"); foreach (var tx in areaTexts) { tx.UpgradeOpen(); tx.Erase(); } foreach (var ln in areaLines) { ln.UpgradeOpen(); ln.Erase(); } var tRows = new List<string[]> { cfg.IsEnglish ? new[] { kStr, $"Fill({unitStr})", $"Cut({unitStr})" } : new[] { kStr, $"填方({unitStr})", $"挖方({unitStr})" }, new[] { cfg.IsEnglish ? "Design Total" : "设计总量", fill.ToString(aFmt), cut.ToString(aFmt) }, new[] { cfg.IsEnglish ? "Clearing" : "清表数量", clear.ToString(aFmt), backfill > 1e-4 ? (cfg.IsEnglish ? $"Backfill:{backfill:F3}" : $"换填:{backfill:F3}") : "-" } }; if (_recalcDetailedAll) foreach (var pr in periodResults) tRows.Add(new[] { cfg.IsEnglish ? $"Period {pr.PeriodIndex:D2}" : $"第{pr.PeriodIndex:D2}期", $"{pr.PeriodFillArea.ToString(aFmt)}", $"{pr.PeriodCutArea.ToString(aFmt)}" }); else tRows.Add(new[] { cfg.IsEnglish ? $"Period {lp.PeriodIndex:D2}" : $"第{lp.PeriodIndex:D2}期", $"{lp.PeriodFillArea.ToString(aFmt)}", $"{lp.PeriodCutArea.ToString(aFmt)}" }); tRows.Add(new[] { "累计完成", $"{lp.CumFillArea.ToString(aFmt)}({fPct:F0}%)", $"{lp.CumCutArea.ToString(aFmt)}({cPct:F0}%)" }); var lyArea = CadDrawHelper.GetLayer(tr, lt, "HDM_标注_桩号面积", 2); var tst = (TextStyleTable)tr.GetObject(doc.Database.TextStyleTableId, OpenMode.ForRead); var stId = tst.Has("LL_HDM_STYLE") ? tst["LL_HDM_STYLE"] : doc.Database.Textstyle; void Stamp(Entity e) { using var rb = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, AcadHdmCanvas.AnchorRegAppName), new TypedValue((int)DxfCode.ExtendedDataReal, ter.Station)); e.XData = rb; } double totW = cW.Sum(), totH = tRows.Count * rowH; for (int ri = 0; ri <= tRows.Count; ri++) { var hl = new Line(new Point3d(tblX, tblY - ri * rowH, 0), new Point3d(tblX + totW, tblY - ri * rowH, 0)) { LayerId = lyArea }; ms.AppendEntity(hl); tr.AddNewlyCreatedDBObject(hl, true); Stamp(hl); } double cx = tblX; for (int ci = 0; ci <= cW.Length; ci++) { var vl = new Line(new Point3d(cx, tblY, 0), new Point3d(cx, tblY - totH, 0)) { LayerId = lyArea }; ms.AppendEntity(vl); tr.AddNewlyCreatedDBObject(vl, true); Stamp(vl); if (ci < cW.Length) cx += cW[ci]; } for (int ri = 0; ri < tRows.Count; ri++) { cx = tblX; for (int ci = 0; ci < 3; ci++) { var pt = new Point3d(cx + cW[ci] * 0.5, tblY - (ri + 0.5) * rowH, 0); var ntx = new DBText { LayerId = lyArea, TextStyleId = stId, TextString = tRows[ri][ci], Height = detailH * 0.85, WidthFactor = cfg.TextWidthFactor > 0.05 ? cfg.TextWidthFactor : 0.75, HorizontalMode = TextHorizontalMode.TextCenter, VerticalMode = TextVerticalMode.TextVerticalMid, Position = pt, AlignmentPoint = pt }; ntx.AdjustAlignment(doc.Database); ms.AppendEntity(ntx); tr.AddNewlyCreatedDBObject(ntx, true); Stamp(ntx); cx += cW[ci]; } } } else if (rowsByY.Count >= 5) SetRowVals(rowsByY.Count - 1, cfg.IsEnglish ? "Cumulative" : "累计完成", $"{lp.CumFillArea.ToString(aFmt)}({fPct:F0}%)", $"{lp.CumCutArea.ToString(aFmt)}({cPct:F0}%)");
            }
        }
    }
}








