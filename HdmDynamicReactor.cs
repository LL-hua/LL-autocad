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

    private static void OnDbChanged(object sender, ObjectEventArgs e)
    {
        if (!_enabled || _isUpdating || Suppress) return;
        if (e.DBObject is Curve cv && !cv.ObjectId.IsNull && _watchLayers.Contains(cv.Layer))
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
        double cd = HdmPlotConfig.Load().ClearDepth;
        foreach (var box in merged) RecalcInBox(doc, box, cd > 0 ? cd : 0.30, silent: false);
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
        double cd = HdmPlotConfig.Load().ClearDepth;
        foreach (var b in boxes) RecalcInBox(doc, b, cd > 0 ? cd : 0.30, silent: false);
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

    private static void RecalcInBox(Document doc, Extents3d box, double clearDepth, bool silent)
    {
        _isUpdating = true;
        try
        {
            var p1 = new Point3d(box.MinPoint.X - 18.0, box.MinPoint.Y - 22.0, 0);
            var p2 = new Point3d(box.MaxPoint.X + 18.0, box.MaxPoint.Y + 8.0, 0);
            var filter = new SelectionFilter(new[] { new TypedValue((int)DxfCode.LayerName, "HDM_原地面线,HDM_设计路面线,HDM_设计边坡线,HDM_清表线,HDM_标注_桩号面积") });
            var sel = doc.Editor.SelectCrossingWindow(p1, p2, filter);
            if (sel.Status != PromptStatus.OK) return;

            using (doc.LockDocument())
            using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
            {
                var groundChains = new List<List<double[]>>();
                var designChains = new List<List<double[]>>();
                DBText? areaText = null;
                Polyline? clearPl = null;
                double cxMid = (box.MinPoint.X + box.MaxPoint.X) * 0.5;
                double bestDx = double.MaxValue;

                foreach (SelectedObject so in sel.Value)
                {
                    if (so == null || tr.GetObject(so.ObjectId, OpenMode.ForRead) is not Entity ent) continue;
                    string ly = ent.Layer;
                    if (ly == "HDM_原地面线" && ent is Curve gc) groundChains.Add(ExtractCurvePts(gc));
                    else if ((ly == "HDM_设计路面线" || ly == "HDM_设计边坡线") && ent is Curve dc) designChains.Add(ExtractCurvePts(dc));
                    else if (ly == "HDM_清表线" && ent is Polyline cpl) clearPl = cpl;
                    else if (ly == "HDM_标注_桩号面积" && ent is DBText tx && tx.Position.Y <= box.MaxPoint.Y)
                    {
                        double dx = Math.Abs(tx.Position.X - cxMid);
                        if (dx < bestDx) { bestDx = dx; areaText = tx; }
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
                if (!silent) doc.Editor.WriteMessage($"\n[LL-autocad] {kPrefix.Trim()} 自动重算: 填={fill:F3}㎡, 挖={cut:F3}㎡, 清={clear:F3}㎡\n");
            }
        }
        catch { }
        finally { _isUpdating = false; }
    }
}
