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
    private static bool _enabled = true;
    private static bool _isUpdating = false;
    private static readonly HashSet<Database> _hookedDbs = new();
    private static readonly HashSet<ObjectId> _dirtyIds = new();
    private static readonly HashSet<string> _watchLayers = new(StringComparer.OrdinalIgnoreCase)
        { "HDM_原地面线", "HDM_设计路面线", "HDM_设计边坡线" };

    public static void Start()
    {
        Application.DocumentManager.DocumentCreated += (_, e) => HookDb(e.Document?.Database);
        foreach (Document doc in Application.DocumentManager) HookDb(doc.Database);
        Application.Idle += OnIdle;
    }

    public static void DetachAll()
    {
        foreach (var db in _hookedDbs) { db.ObjectModified -= OnDbChanged; db.ObjectAppended -= OnDbChanged; }
    }

    public static void AttachAll()
    {
        foreach (var db in _hookedDbs) { db.ObjectModified -= OnDbChanged; db.ObjectAppended -= OnDbChanged; db.ObjectModified += OnDbChanged; db.ObjectAppended += OnDbChanged; }
    }

    private static void HookDb(Database? db)
    {
        if (db == null || !_hookedDbs.Add(db)) return;
        db.ObjectModified += OnDbChanged;
        db.ObjectAppended += OnDbChanged;
    }

    private static bool IsWatchedLayer(string layer)
        => _watchLayers.Contains(layer) || layer.StartsWith("HDM_计量_", StringComparison.OrdinalIgnoreCase);

    private static void OnDbChanged(object sender, ObjectEventArgs e)
    {
        if (!_enabled || _isUpdating || Suppress) return;
        if (e.DBObject is Curve cv && !cv.ObjectId.IsNull && IsWatchedLayer(cv.Layer)) _dirtyIds.Add(cv.ObjectId);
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

    private static void OnIdle(object? sender, EventArgs e)
    {
        if (_dirtyIds.Count == 0 || _isUpdating) return;
        var ids = _dirtyIds.ToList(); _dirtyIds.Clear();
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        _isUpdating = true;
        try
        {
            using (doc.LockDocument())
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                var territories = LoadTerritoriesFromDb(doc.Database, tr);
                if (territories.Count == 0) { tr.Commit(); return; }
                var hitTerritories = new HashSet<SectionTerritory>();
                foreach (var id in ids)
                {
                    if (id.IsErased || tr.GetObject(id, OpenMode.ForRead) is not Curve cv || !IsWatchedLayer(cv.Layer)) continue;
                    try { var ext = cv.GeometricExtents; var hit = territories.FirstOrDefault(t => t.Contains((ext.MinPoint.X + ext.MaxPoint.X) * 0.5, (ext.MinPoint.Y + ext.MaxPoint.Y) * 0.5)); if (hit != null) hitTerritories.Add(hit); } catch { }
                }
                if (hitTerritories.Count > 0)
                {
                    var cfg = HdmPlotConfig.Load();
                    double cd = cfg.ClearDepth > 0 ? cfg.ClearDepth : 0.30;
                    foreach (var ter in hitTerritories) RecalcTerritory(doc, tr, ter, cd, cfg, silent: false);
                }
                tr.Commit();
            }
        }
        catch (System.Exception ex) { doc.Editor.WriteMessage($"\n[LL-autocad] 动态重算异常: {ex.Message}\n"); }
        finally { _isUpdating = false; }
    }

    [CommandMethod("LL_AUTO_AREA")]
    public static void ToggleAutoArea() { _enabled = !_enabled; Application.DocumentManager.MdiActiveDocument?.Editor.WriteMessage($"\n[LL-autocad] 断面修改自动重算面积已{(_enabled ? "开启" : "关闭")}\n"); }

    [CommandMethod("LL_RECALC", CommandFlags.Modal | CommandFlags.Session)]
    public static void RecalcSelected()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var sel = doc.Editor.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n请框选要重算面积的横断面: " });
        if (sel.Status != PromptStatus.OK) return;
        _isUpdating = true;
        try
        {
            using (doc.LockDocument())
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                var territories = LoadTerritoriesFromDb(doc.Database, tr);
                var hitTerritories = new HashSet<SectionTerritory>();
                foreach (SelectedObject so in sel.Value)
                {
                    if (so == null || so.ObjectId.IsErased || tr.GetObject(so.ObjectId, OpenMode.ForRead) is not Entity ent) continue;
                    try { var ext = ent.GeometricExtents; var hit = territories.FirstOrDefault(t => t.Contains((ext.MinPoint.X + ext.MaxPoint.X) * 0.5, (ext.MinPoint.Y + ext.MaxPoint.Y) * 0.5)); if (hit != null) hitTerritories.Add(hit); } catch { }
                }
                var cfg = HdmPlotConfig.Load();
                double cd = cfg.ClearDepth > 0 ? cfg.ClearDepth : 0.30;
                foreach (var ter in hitTerritories) RecalcTerritory(doc, tr, ter, cd, cfg, silent: false);
                tr.Commit();
            }
        }
        catch (System.Exception ex) { doc.Editor.WriteMessage($"\n[LL-autocad] 批量重算异常: {ex.Message}\n"); }
        finally { _isUpdating = false; }
    }

    private static List<double[]> ExtractCurvePts(Curve cv)
    {
        var list = new List<double[]>();
        if (cv is Polyline pl) for (int i = 0; i < pl.NumberOfVertices; i++) { var p = pl.GetPoint2dAt(i); list.Add(new[] { p.X, p.Y }); }
        else if (cv is Line ln) { list.Add(new[] { ln.StartPoint.X, ln.StartPoint.Y }); list.Add(new[] { ln.EndPoint.X, ln.EndPoint.Y }); }
        return list;
    }

    private static void RecalcTerritory(Document doc, Transaction tr, SectionTerritory ter, double clearDepth, HdmPlotConfig cfg, bool silent)
    {
        var bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
        var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
        var groundChains = new List<List<double[]>>(); var designChains = new List<List<double[]>>();
        var areaTexts = new List<DBText>(); var interimCurves = new List<(int idx, string name, Polyline pl)>();
        Polyline? clearPl = null;

        foreach (ObjectId id in ms)
        {
            if (id.IsErased || tr.GetObject(id, OpenMode.ForRead) is not Entity ent || !ent.Layer.StartsWith("HDM_", StringComparison.OrdinalIgnoreCase)) continue;
            double cx, cy;
            if (ent is DBText tx) { cx = tx.Position.X; cy = tx.Position.Y; }
            else if (ent is Curve cv) { try { var ext = cv.GeometricExtents; cx = (ext.MinPoint.X + ext.MaxPoint.X) * 0.5; cy = (ext.MinPoint.Y + ext.MaxPoint.Y) * 0.5; } catch { continue; } }
            else continue;
            if (!ter.Contains(cx, cy)) continue;

            string ly = ent.Layer;
            if (ly.Equals("HDM_原地面线", StringComparison.OrdinalIgnoreCase) && ent is Curve gc) groundChains.Add(ExtractCurvePts(gc));
            else if ((ly.Equals("HDM_设计路面线", StringComparison.OrdinalIgnoreCase) || ly.Equals("HDM_设计边坡线", StringComparison.OrdinalIgnoreCase)) && ent is Curve dc) designChains.Add(ExtractCurvePts(dc));
            else if (ly.Equals("HDM_清表线", StringComparison.OrdinalIgnoreCase) && ent is Polyline cpl) clearPl = cpl;
            else if (ly.Equals("HDM_标注_桩号面积", StringComparison.OrdinalIgnoreCase) && ent is DBText areaTx) areaTexts.Add(areaTx);
            else if (ly.StartsWith("HDM_计量_", StringComparison.OrdinalIgnoreCase) && ent is Polyline ipl)
            {
                var mLayer = Regex.Match(ly, @"^HDM_计量_(\d+)_(.+)$");
                if (mLayer.Success) interimCurves.Add((int.Parse(mLayer.Groups[1].Value), mLayer.Groups[2].Value, ipl));
            }
        }
        if (areaTexts.Count == 0 || groundChains.Count == 0 || designChains.Count == 0) return;

        areaTexts = areaTexts.OrderByDescending(t => t.Position.Y).ToList();
        var mainText = areaTexts[0];
        var dmx = groundChains.SelectMany(x => x).OrderBy(p => p[0]).ToArray();
        var sjx = designChains.SelectMany(x => x).OrderBy(p => p[0]).GroupBy(p => Math.Round(p[0], 4)).Select(g => g.First()).ToArray();
        if (dmx.Length < 2 || sjx.Length < 2) return;

        double[] cf = LL.hua_CutAndFillArea(dmx, sjx, 8.0);
        double fill = Math.Abs(cf[0]), cut = Math.Abs(cf[1]), minX = cf[2], maxX = cf[3];
        var qbx = LL.hua_OffsetPolyline(dmx, -clearDepth);
        double clear = (qbx.Length >= 2 && maxX > minX) ? LL.hua_PolygonArea(LL.BuildClearPolygon(dmx, qbx, minX, maxX)) : 0.0;

        if (clearPl != null && qbx.Length >= 2)
        {
            clearPl.UpgradeOpen();
            while (clearPl.NumberOfVertices > 0) clearPl.RemoveVertexAt(0);
            for (int i = 0; i < qbx.Length; i++) clearPl.AddVertexAt(i, new Point2d(qbx[i][0], qbx[i][1]), 0, 0, 0);
        }

        string kStr = LL.hua_Num2K(ter.Station);
        string unitStr = cfg.AreaUnit.Replace("㎡", "m%%178").Replace("²", "%%178");
        string FmtP(string p) => string.IsNullOrEmpty(p) ? "" : (p.EndsWith("=") || p.EndsWith(":") || p.EndsWith("：") ? p : p + ":");
        mainText.UpgradeOpen();
        mainText.TextString = $"{kStr} {FmtP(cfg.FillPrefix)}{fill:F3}{unitStr} {FmtP(cfg.CutPrefix)}{cut:F3}{unitStr} {FmtP(cfg.ClearPrefix)}{clear:F3}{unitStr}";

        if (interimCurves.Count > 0 && areaTexts.Count > 1)
        {
            var designEnv = new List<double[]> { new[] { minX, LL.FromXgetY(sjx, minX) } };
            foreach (var p in sjx) if (p[0] > minX && p[0] < maxX) designEnv.Add(p);
            designEnv.Add(new[] { maxX, LL.FromXgetY(sjx, maxX) });
            var designEnvArr = designEnv.ToArray();
            var baseGround = qbx.Length >= 2 ? qbx : dmx;

            interimCurves = interimCurves.OrderBy(x => x.idx).ToList();
            var periodResults = new List<InterimPeriodResult>();
            var prevEff = baseGround;
            foreach (var (idx, pName, ipl) in interimCurves)
            {
                var curPts = ExtractCurvePts(ipl).OrderBy(p => p[0]).ToArray();
                if (curPts.Length < 2) continue;
                var pRes = InterimSurveyEngine.ComputeSinglePeriod(idx, pName, curPts, prevEff, baseGround, designEnvArr);
                periodResults.Add(pRes);
                prevEff = pRes.EffectivePoints;
            }
            if (periodResults.Count > 0)
            {
                var last = periodResults[periodResults.Count - 1];
                double fPct = fill > 1e-4 ? Math.Min(100.0, last.CumFillArea / fill * 100.0) : 100.0;
                double cPct = cut > 1e-4 ? Math.Min(100.0, last.CumCutArea / cut * 100.0) : 100.0;
                if (cfg.InterimLabelStyle == InterimLabelMode.DetailedAllPeriods && areaTexts.Count >= periodResults.Count + 2)
                {
                    for (int i = 0; i < periodResults.Count; i++)
                    {
                        var pr = periodResults[i];
                        areaTexts[i + 1].UpgradeOpen();
                        areaTexts[i + 1].TextString = $"[{pr.PeriodName}] 本期: 填={pr.PeriodFillArea:F3}{unitStr} 挖={pr.PeriodCutArea:F3}{unitStr}";
                    }
                    var cumTx = areaTexts[periodResults.Count + 1];
                    cumTx.UpgradeOpen();
                    cumTx.TextString = $"[累计计量] 填={last.CumFillArea:F3}{unitStr}({fPct:F1}%) 挖={last.CumCutArea:F3}{unitStr}({cPct:F1}%)";
                }
                else
                {
                    var subTx = areaTexts[1];
                    subTx.UpgradeOpen();
                    subTx.TextString = $"本期({last.PeriodName}): 填={last.PeriodFillArea:F3} 挖={last.PeriodCutArea:F3} | 累计: 填={last.CumFillArea:F3}({fPct:F1}%) 挖={last.CumCutArea:F3}({cPct:F1}%)";
                }
            }
        }
        if (!silent) doc.Editor.WriteMessage($"\n[LL-autocad] {kStr} 领地重算完成: 填={fill:F3}㎡, 挖={cut:F3}㎡, 清={clear:F3}㎡\n");
    }
}
