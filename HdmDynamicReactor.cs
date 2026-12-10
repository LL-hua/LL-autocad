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
        foreach (var db in _hookedDbs)
        {
            db.ObjectModified -= OnDbChanged;
            db.ObjectAppended -= OnDbChanged;
        }
    }

    public static void AttachAll()
    {
        foreach (var db in _hookedDbs)
        {
            db.ObjectModified -= OnDbChanged;
            db.ObjectAppended -= OnDbChanged;
            db.ObjectModified += OnDbChanged;
            db.ObjectAppended += OnDbChanged;
        }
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
        if (e.DBObject is Curve cv && !cv.ObjectId.IsNull && IsWatchedLayer(cv.Layer))
            _dirtyIds.Add(cv.ObjectId);
    }

    private static void OnIdle(object? sender, EventArgs e)
    {
        if (_dirtyIds.Count == 0 || _isUpdating) return;
        var ids = _dirtyIds.ToList();
        _dirtyIds.Clear();
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;

        var boxes = new List<Extents3d>();
        using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
        {
            foreach (var id in ids)
            {
                if (!id.IsErased && tr.GetObject(id, OpenMode.ForRead) is Curve cv)
                    try { boxes.Add(cv.GeometricExtents); } catch { }
            }
            tr.Commit();
        }
        if (boxes.Count == 0) return;

        var merged = new List<Extents3d>();
        foreach (var b in boxes)
        {
            int idx = merged.FindIndex(m => Math.Abs(m.MinPoint.X - b.MinPoint.X) < 15.0 && Math.Abs(m.MinPoint.Y - b.MinPoint.Y) < 12.0);
            if (idx >= 0) { var m = merged[idx]; m.AddExtents(b); merged[idx] = m; }
            else merged.Add(b);
        }
        var cfg = HdmPlotConfig.Load();
        double cd = cfg.ClearDepth > 0 ? cfg.ClearDepth : 0.30;
        foreach (var box in merged) RecalcInBox(doc, box, cd, cfg, silent: false);
    }

    [CommandMethod("LL_AUTO_AREA")]
    public static void ToggleAutoArea()
    {
        _enabled = !_enabled;
        Application.DocumentManager.MdiActiveDocument?.Editor.WriteMessage($"\n[LL-autocad] 断面修改自动重算面积已{(_enabled ? "开启" : "关闭")}\n");
    }

    [CommandMethod("LL_RECALC", CommandFlags.Modal | CommandFlags.Session)]
    public static void RecalcSelected()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var sel = doc.Editor.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n请框选要重算面积的横断面: " });
        if (sel.Status != PromptStatus.OK) return;

        var boxes = new List<Extents3d>();
        using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
        {
            foreach (SelectedObject so in sel.Value)
            {
                if (so == null) continue;
                if (tr.GetObject(so.ObjectId, OpenMode.ForRead) is DBText tx && tx.Layer == "HDM_标注_桩号面积")
                    boxes.Add(new Extents3d(new Point3d(tx.Position.X - 8, tx.Position.Y + 2, 0), new Point3d(tx.Position.X + 8, tx.Position.Y + 8, 0)));
            }
            tr.Commit();
        }
        var cfg = HdmPlotConfig.Load();
        double cd = cfg.ClearDepth > 0 ? cfg.ClearDepth : 0.30;
        foreach (var b in boxes) RecalcInBox(doc, b, cd, cfg, silent: false);
    }
    private static List<double[]> ExtractCurvePts(Curve cv)
    {
        var list = new List<double[]>();
        if (cv is Polyline pl)
            for (int i = 0; i < pl.NumberOfVertices; i++) { var p = pl.GetPoint2dAt(i); list.Add(new[] { p.X, p.Y }); }
        else if (cv is Line ln)
        { list.Add(new[] { ln.StartPoint.X, ln.StartPoint.Y }); list.Add(new[] { ln.EndPoint.X, ln.EndPoint.Y }); }
        return list;
    }

    private static void RecalcInBox(Document doc, Extents3d box, double clearDepth, HdmPlotConfig cfg, bool silent)
    {
        _isUpdating = true;
        try
        {
            var p1 = new Point3d(box.MinPoint.X - 18.0, box.MinPoint.Y - 26.0, 0);
            var p2 = new Point3d(box.MaxPoint.X + 18.0, box.MaxPoint.Y + 8.0, 0);
            var filter = new SelectionFilter(new[] { new TypedValue((int)DxfCode.LayerName, "HDM_原地面线,HDM_设计路面线,HDM_设计边坡线,HDM_清表线,HDM_标注_桩号面积,HDM_计量_*") });
            var sel = doc.Editor.SelectCrossingWindow(p1, p2, filter);
            if (sel.Status != PromptStatus.OK) return;

            using (doc.LockDocument())
            using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
            {
                var groundChains = new List<List<double[]>>();
                var designChains = new List<List<double[]>>();
                var areaTexts = new List<DBText>();
                var interimCurves = new List<(int idx, string name, Polyline pl)>();
                Polyline? clearPl = null;
                double cxMid = (box.MinPoint.X + box.MaxPoint.X) * 0.5;

                foreach (SelectedObject so in sel.Value)
                {
                    if (so == null || tr.GetObject(so.ObjectId, OpenMode.ForRead) is not Entity ent) continue;
                    string ly = ent.Layer;
                    if (ly == "HDM_原地面线" && ent is Curve gc) groundChains.Add(ExtractCurvePts(gc));
                    else if ((ly == "HDM_设计路面线" || ly == "HDM_设计边坡线") && ent is Curve dc) designChains.Add(ExtractCurvePts(dc));
                    else if (ly == "HDM_清表线" && ent is Polyline cpl) clearPl = cpl;
                    else if (ly == "HDM_标注_桩号面积" && ent is DBText tx && tx.Position.Y <= box.MaxPoint.Y && Math.Abs(tx.Position.X - cxMid) < 16.0)
                        areaTexts.Add(tx);
                    else if (ly.StartsWith("HDM_计量_", StringComparison.OrdinalIgnoreCase) && ent is Polyline ipl)
                    {
                        var mLayer = Regex.Match(ly, @"^HDM_计量_(\d+)_(.+)$");
                        if (mLayer.Success)
                            interimCurves.Add((int.Parse(mLayer.Groups[1].Value), mLayer.Groups[2].Value, ipl));
                    }
                }

                if (areaTexts.Count == 0 || groundChains.Count == 0 || designChains.Count == 0) { tr.Commit(); return; }

                areaTexts = areaTexts.OrderByDescending(t => t.Position.Y).ToList();
                var mainText = areaTexts[0];

                var dmx = groundChains.SelectMany(x => x).OrderBy(p => p[0]).ToArray();
                var sjx = designChains.SelectMany(x => x).OrderBy(p => p[0]).GroupBy(p => Math.Round(p[0], 4)).Select(g => g.First()).ToArray();
                if (dmx.Length < 2 || sjx.Length < 2) { tr.Commit(); return; }

                double[] cf = LL.hua_CutAndFillArea(dmx, sjx, 0.0);
                double fill = Math.Abs(cf[0]), cut = Math.Abs(cf[1]), minX = cf[2], maxX = cf[3];
                var qbx = LL.hua_OffsetPolyline(dmx, -clearDepth);
                double clear = (qbx.Length >= 2 && maxX > minX) ? LL.hua_PolygonArea(LL.BuildClearPolygon(dmx, qbx, minX, maxX)) : 0.0;

                if (clearPl != null && qbx.Length >= 2)
                {
                    clearPl.UpgradeOpen();
                    while (clearPl.NumberOfVertices > 0) clearPl.RemoveVertexAt(0);
                    for (int i = 0; i < qbx.Length; i++) clearPl.AddVertexAt(i, new Point2d(qbx[i][0], qbx[i][1]), 0, 0, 0);
                }

                var designEnv = new List<double[]> { new[] { minX, LL.FromXgetY(sjx, minX) } };
                foreach (var p in sjx) if (p[0] > minX && p[0] < maxX) designEnv.Add(p);
                designEnv.Add(new[] { maxX, LL.FromXgetY(sjx, maxX) });
                var designEnvArr = designEnv.ToArray();
                var baseGround = qbx.Length >= 2 ? qbx : dmx;

                string oldStr = mainText.TextString;
                var m = Regex.Match(oldStr, @"^(K\d+\+\d+(?:\.\d+)?)");
                string kPrefix = m.Success ? m.Groups[1].Value + " " : "";
                mainText.UpgradeOpen();
                mainText.TextString = $"{kPrefix}填={fill:F3}m%%178 挖={cut:F3}m%%178 清={clear:F3}m%%178";

                if (interimCurves.Count > 0 && areaTexts.Count > 1)
                {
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
                                areaTexts[i + 1].TextString = $"[{pr.PeriodName}] 本期: 填={pr.PeriodFillArea:F3}m%%178 挖={pr.PeriodCutArea:F3}m%%178";
                            }
                            var cumTx = areaTexts[periodResults.Count + 1];
                            cumTx.UpgradeOpen();
                            cumTx.TextString = $"[累计计量] 填={last.CumFillArea:F3}m%%178({fPct:F1}%) 挖={last.CumCutArea:F3}m%%178({cPct:F1}%)";
                        }
                        else
                        {
                            var subTx = areaTexts[1];
                            subTx.UpgradeOpen();
                            subTx.TextString = $"本期({last.PeriodName}): 填={last.PeriodFillArea:F3} 挖={last.PeriodCutArea:F3} | 累计: 填={last.CumFillArea:F3}({fPct:F1}%) 挖={last.CumCutArea:F3}({cPct:F1}%)";
                        }
                    }
                }

                tr.Commit();
                if (!silent) doc.Editor.WriteMessage($"\n[LL-autocad] {kPrefix.Trim()} 自动重算完成: 填={fill:F3}㎡, 挖={cut:F3}㎡, 清={clear:F3}㎡\n");
            }
        }
        catch { }
        finally { _isUpdating = false; }
    }
}
