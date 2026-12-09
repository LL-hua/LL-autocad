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
    private static readonly HashSet<Point3d> _dirtyCenters = new();
    private static readonly HashSet<string> _watchLayers = new(StringComparer.OrdinalIgnoreCase)
        { "HDM_原地面线", "HDM_设计路面线", "HDM_设计边坡线" };

    public static void Start()
    {
        Application.DocumentManager.DocumentCreated += (_, e) => HookDb(e.Document?.Database);
        foreach (Document doc in Application.DocumentManager) HookDb(doc.Database);
        Application.Idle += OnIdle;
    }

    private static void HookDb(Database? db)
    {
        if (db == null || !_hookedDbs.Add(db)) return;
        db.ObjectModified += OnDbChanged;
        db.ObjectAppended += OnDbChanged;
    }

    private static void OnDbChanged(object sender, ObjectEventArgs e)
    {
        if (!_enabled || _isUpdating || Suppress) return;
        if (e.DBObject is Curve cv && _watchLayers.Contains(cv.Layer))
        {
            try
            {
                var ext = cv.GeometricExtents;
                _dirtyCenters.Add(new Point3d(Math.Round((ext.MinPoint.X + ext.MaxPoint.X) * 0.05) * 10.0, Math.Round((ext.MinPoint.Y + ext.MaxPoint.Y) * 0.05) * 10.0, 0));
            }
            catch { }
        }
    }

    private static void OnIdle(object? sender, EventArgs e)
    {
        if (_dirtyCenters.Count == 0 || _isUpdating) return;
        var pts = _dirtyCenters.ToList();
        _dirtyCenters.Clear();
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        foreach (var pt in pts) RecalcNearPoint(doc, pt, 0.30, silent: true);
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

        var centers = new List<Point3d>();
        using (var tr = doc.Database.TransactionManager.StartTransaction())
        {
            foreach (SelectedObject so in sel.Value)
            {
                if (so == null) continue;
                if (tr.GetObject(so.ObjectId, OpenMode.ForRead) is DBText tx && tx.Layer == "HDM_标注_桩号面积")
                    centers.Add(new Point3d(tx.Position.X, tx.Position.Y + 4.0, 0));
            }
            tr.Commit();
        }
        foreach (var c in centers) RecalcNearPoint(doc, c, 0.30, silent: false);
        doc.Editor.WriteMessage($"\n[LL-autocad] 已批量重算更新 {centers.Count} 个横断面。\n");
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

    private static void RecalcNearPoint(Document doc, Point3d center, double clearDepth, bool silent)
    {
        _isUpdating = true;
        try
        {
            using (doc.LockDocument())
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                var bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
                var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                var groundChains = new List<List<double[]>>();
                var designChains = new List<List<double[]>>();
                DBText? areaText = null;
                Polyline? clearPl = null;
                double bestDist = 35.0;

                foreach (ObjectId id in ms)
                {
                    if (tr.GetObject(id, OpenMode.ForRead) is not Entity ent) continue;
                    string ly = ent.Layer;
                    if (ly != "HDM_原地面线" && ly != "HDM_设计路面线" && ly != "HDM_设计边坡线" && ly != "HDM_标注_桩号面积" && ly != "HDM_清表线")
                        continue;

                    Extents3d ext;
                    try { ext = ent.GeometricExtents; } catch { continue; }
                    double cx = (ext.MinPoint.X + ext.MaxPoint.X) * 0.5;
                    double cy = (ext.MinPoint.Y + ext.MaxPoint.Y) * 0.5;
                    if (Math.Abs(cx - center.X) > 28.0 || Math.Abs(cy - center.Y) > 18.0) continue;

                    if (ly == "HDM_原地面线" && ent is Curve gc) groundChains.Add(ExtractCurvePts(gc));
                    else if ((ly == "HDM_设计路面线" || ly == "HDM_设计边坡线") && ent is Curve dc) designChains.Add(ExtractCurvePts(dc));
                    else if (ly == "HDM_清表线" && ent is Polyline cpl) clearPl = cpl;
                    else if (ly == "HDM_标注_桩号面积" && ent is DBText tx && cy <= center.Y + 4.0)
                    {
                        double d = Math.Sqrt((cx - center.X) * (cx - center.X) + (cy - center.Y) * (cy - center.Y));
                        if (d < bestDist) { bestDist = d; areaText = tx; }
                    }
                }

                if (areaText == null || groundChains.Count == 0 || designChains.Count == 0) { tr.Commit(); return; }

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

                string oldStr = areaText.TextString;
                var m = Regex.Match(oldStr, @"^(K\d+\+\d+(?:\.\d+)?)");
                string kPrefix = m.Success ? m.Groups[1].Value + " " : "";
                areaText.UpgradeOpen();
                areaText.TextString = $"{kPrefix}填={fill:F3}m%%178 挖={cut:F3}m%%178 清={clear:F3}m%%178";

                tr.Commit();
                if (!silent) doc.Editor.WriteMessage($"\n[LL-autocad] {kPrefix.Trim()} 已自动重算: 填={fill:F3}㎡, 挖={cut:F3}㎡, 清={clear:F3}㎡\n");
            }
        }
        catch { }
        finally { _isUpdating = false; }
    }
}
