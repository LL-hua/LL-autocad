using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace LLAcad;

public sealed class AcadHdmCanvas : IHdmCanvas, IDisposable
{
    private readonly Document _doc;
    private readonly Database _tempDb;
    private readonly Transaction _tr;
    private readonly BlockTableRecord _ms;
    private readonly LayerTable _lt;
    private readonly Dictionary<string, ObjectId> _layerCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ObjectId _styleId;
    private readonly ObjectId _dashedLinetypeId;
    private readonly double _widthFactor;
    private readonly double _ox;
    private readonly double _oy;

    private readonly List<Point2d> _gridBuffer = new(64);
    private string? _gridLayerName;
    private Entity? _lastAppendedEntity;

    public const string AnchorRegAppName = "LL_HDM_ANCHOR";
    public bool IsCadSyntax => true;
    public double CurrentStation { get; set; } = double.NaN;
    private void StampStation(Entity ent) {
        if (double.IsNaN(CurrentStation)) return;
        using var rb = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, AnchorRegAppName), new TypedValue((int)DxfCode.ExtendedDataReal, CurrentStation));
        ent.XData = rb;
    }

    public AcadHdmCanvas(Document doc, HdmPlotConfig cfg, double offsetX = 0.0, double offsetY = 0.0)
    {
        _doc = doc;
        _ox = offsetX;
        _oy = offsetY;
        if (cfg.TextWidthFactor <= 0) throw new ArgumentOutOfRangeException(nameof(cfg.TextWidthFactor)); _widthFactor = cfg.TextWidthFactor;

        _tempDb = new Database(true, true);
        _tr = _tempDb.TransactionManager.StartTransaction();

        var rat = (RegAppTable)_tr.GetObject(_tempDb.RegAppTableId, OpenMode.ForRead);
        if (!rat.Has(AnchorRegAppName))
        {
            rat.UpgradeOpen();
            var ratr = new RegAppTableRecord { Name = AnchorRegAppName };
            rat.Add(ratr);
            _tr.AddNewlyCreatedDBObject(ratr, true);
        }

        _dashedLinetypeId = EnsureDashedLinetype(_tempDb, _tr);

        var bt = (BlockTable)_tr.GetObject(_tempDb.BlockTableId, OpenMode.ForRead);
        _ms = (BlockTableRecord)_tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
        _lt = (LayerTable)_tr.GetObject(_tempDb.LayerTableId, OpenMode.ForRead);

        var tst = (TextStyleTable)_tr.GetObject(_tempDb.TextStyleTableId, OpenMode.ForRead);
        const string sn = "LL_HDM_STYLE";
        TextStyleTableRecord tsr;
        if (tst.Has(sn))
        {
            _styleId = tst[sn];
            tsr = (TextStyleTableRecord)_tr.GetObject(_styleId, OpenMode.ForWrite);
        }
        else
        {
            tst.UpgradeOpen();
            tsr = new TextStyleTableRecord { Name = sn };
            _styleId = tst.Add(tsr);
            _tr.AddNewlyCreatedDBObject(tsr, true);
        }
        if (!string.IsNullOrWhiteSpace(cfg.ShxFontName)) tsr.FileName = cfg.ShxFontName;
        tsr.BigFontFileName = cfg.BigFontName ?? "";
        tsr.XScale = _widthFactor;
    }

    private static ObjectId EnsureDashedLinetype(Database db, Transaction tr)
    {
        var ltt = (LinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);
        if (ltt.Has("DASHED")) return ltt["DASHED"];
        try
        {
            db.LoadLineTypeFile("DASHED", "acadiso.lin");
            if (ltt.Has("DASHED")) return ltt["DASHED"];
        }
        catch { }

        ltt.UpgradeOpen();
        var ltRec = new LinetypeTableRecord
        {
            Name = "DASHED",
            AsciiDescription = "Dashed __ __ __ __",
            PatternLength = 0.75,
            NumDashes = 2
        };
        ltRec.SetDashLengthAt(0, 0.5);
        ltRec.SetDashLengthAt(1, -0.25);
        var id = ltt.Add(ltRec);
        tr.AddNewlyCreatedDBObject(ltRec, true);
        return id;
    }
    public void EnsureLayer(string name, int aciColor, bool dashed = false)
    {
        string n = string.IsNullOrWhiteSpace(name) ? "0" : name;
        if (_layerCache.ContainsKey(n)) return;
        if (_lt.Has(n)) { _layerCache[n] = _lt[n]; return; }
        if (!_lt.IsWriteEnabled) _lt.UpgradeOpen();
        short col = (short)(aciColor <= 0 || aciColor > 255 ? 7 : aciColor);
        var ltr = new LayerTableRecord
        {
            Name = n,
            Color = Color.FromColorIndex(ColorMethod.ByAci, col)
        };
        if (dashed && !_dashedLinetypeId.IsNull)
            ltr.LinetypeObjectId = _dashedLinetypeId;

        var id = _lt.Add(ltr);
        _tr.AddNewlyCreatedDBObject(ltr, true);
        _layerCache[n] = id;
    }

    private ObjectId GetLayerId(string layer)
    {
        string n = string.IsNullOrWhiteSpace(layer) ? "0" : layer;
        if (!_layerCache.ContainsKey(n)) EnsureLayer(n, 7);
        return _layerCache[n];
    }

    private void FlushGridBuffer()
    {
        if (_gridBuffer.Count >= 2 && _gridLayerName != null)
        {
            var pl = new Polyline(_gridBuffer.Count) { LayerId = GetLayerId(_gridLayerName) };
            for (int i = 0; i < _gridBuffer.Count; i++)
                pl.AddVertexAt(i, _gridBuffer[i], 0, 0, 0);
            _ms.AppendEntity(pl);
            _tr.AddNewlyCreatedDBObject(pl, true);
            _lastAppendedEntity = pl; StampStation(pl);
        }
        _gridBuffer.Clear();
        _gridLayerName = null;
    }

    public void BeginDocument(int totalPages, double frameW, double frameH, double frameGap, bool useFrame) { }
    public void BeginPage(int pageIndex) => FlushGridBuffer();
    public void AddBookmark(string title, int pageIndex = -1) { }

    public void AddLine(double x1, double y1, double x2, double y2, string layer)
    {
        double ax1 = x1 + _ox, ay1 = y1 + _oy;
        double ax2 = x2 + _ox, ay2 = y2 + _oy;

        if (layer == "HDM_网格")
        {
            if (_gridLayerName != null && _gridLayerName != layer) FlushGridBuffer();
            _gridLayerName = layer;
            if (_gridBuffer.Count == 0)
            {
                _gridBuffer.Add(new Point2d(ax1, ay1));
                _gridBuffer.Add(new Point2d(ax2, ay2));
            }
            else
            {
                var last = _gridBuffer[_gridBuffer.Count - 1];
                double d1 = (last.X - ax1) * (last.X - ax1) + (last.Y - ay1) * (last.Y - ay1);
                double d2 = (last.X - ax2) * (last.X - ax2) + (last.Y - ay2) * (last.Y - ay2);
                if (d1 <= d2) { _gridBuffer.Add(new Point2d(ax1, ay1)); _gridBuffer.Add(new Point2d(ax2, ay2)); }
                else { _gridBuffer.Add(new Point2d(ax2, ay2)); _gridBuffer.Add(new Point2d(ax1, ay1)); }
            }
            return;
        }

        FlushGridBuffer();
        var ln = new Line(new Point3d(ax1, ay1, 0), new Point3d(ax2, ay2, 0)) { LayerId = GetLayerId(layer) };
        _ms.AppendEntity(ln);
        _tr.AddNewlyCreatedDBObject(ln, true);
        _lastAppendedEntity = ln; StampStation(ln);
    }

    public void AddPolyline(double[][] pts, string layer, bool closed = false)
    {
        if (pts == null || pts.Length < 2) return;
        FlushGridBuffer();
        var pl = new Polyline(pts.Length) { Closed = closed, LayerId = GetLayerId(layer) };
        for (int i = 0; i < pts.Length; i++)
            pl.AddVertexAt(i, new Point2d(pts[i][0] + _ox, pts[i][1] + _oy), 0, 0, 0);
        _ms.AppendEntity(pl);
        _tr.AddNewlyCreatedDBObject(pl, true);
        _lastAppendedEntity = pl; StampStation(pl);
    }

    public void AddText(string text, double x, double y, double height, string layer, double rotDeg = 0.0, int align = 0)
    {
        if (string.IsNullOrEmpty(text)) return;
        FlushGridBuffer();

        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height)); double h = height;
        double rad = rotDeg * Math.PI / 180.0;
        double px = x + _ox, py = y + _oy;

        var tx = new DBText
        {
            TextString = text,
            TextStyleId = _styleId,
            Height = h,
            WidthFactor = _widthFactor,
            Rotation = rad,
            Position = new Point3d(px, py, 0),
            LayerId = GetLayerId(layer)
        };
        if (align != 0)
        {
            tx.HorizontalMode = (align == 1 || align == 4) ? TextHorizontalMode.TextCenter : (align == 2 ? TextHorizontalMode.TextRight : TextHorizontalMode.TextLeft);
            tx.VerticalMode = align == 4 ? TextVerticalMode.TextVerticalMid : TextVerticalMode.TextBase;
            tx.AlignmentPoint = new Point3d(px, py, 0);
            tx.AdjustAlignment(_tempDb);
        }
        _ms.AppendEntity(tx);
        _tr.AddNewlyCreatedDBObject(tx, true);
        _lastAppendedEntity = tx; StampStation(tx);
    }

    public void SetLastEntityAnchor(double station, double centerX, double y0, double minX, double minY, double maxX, double maxY)
    {
        if (_lastAppendedEntity == null) return;
        using var rb = new ResultBuffer(
            new TypedValue((int)DxfCode.ExtendedDataRegAppName, AnchorRegAppName),
            new TypedValue((int)DxfCode.ExtendedDataReal, station),
            new TypedValue((int)DxfCode.ExtendedDataReal, centerX + _ox),
            new TypedValue((int)DxfCode.ExtendedDataReal, y0 + _oy),
            new TypedValue((int)DxfCode.ExtendedDataReal, minX + _ox),
            new TypedValue((int)DxfCode.ExtendedDataReal, minY + _oy),
            new TypedValue((int)DxfCode.ExtendedDataReal, maxX + _ox),
            new TypedValue((int)DxfCode.ExtendedDataReal, maxY + _oy)
        );
        _lastAppendedEntity.XData = rb;
    }

    public void AddTable(double tlX, double tlY, string title, List<string[]> rows, double[] colW, double rowH, double textH, string layer)
    {
        FlushGridBuffer();
        double totW = colW.Sum();
        AddText(title, tlX + totW * 0.5, tlY + rowH * 0.4, textH * 1.25, layer, 0, 1);
        for (int r = 0; r <= rows.Count; r++) AddLine(tlX, tlY - r * rowH, tlX + totW, tlY - r * rowH, layer);
        double cx = tlX;
        for (int c = 0; c <= colW.Length; c++) { AddLine(cx, tlY, cx, tlY - rows.Count * rowH, layer); if (c < colW.Length) cx += colW[c]; }
        for (int r = 0; r < rows.Count; r++)
        {
            cx = tlX;
            for (int c = 0; c < Math.Min(rows[r].Length, colW.Length); c++)
            {
                AddText(rows[r][c], cx + colW[c] * 0.5, tlY - (r + 0.65) * rowH, textH, layer, 0, 1);
                cx += colW[c];
            }
        }
    }

    public (double minX, double minY, double maxX, double maxY) AddTextBox(string text, double x, double y, double height, string layer, double rotDeg = 0.0, int align = 0)
    {
        AddText(text, x, y, height, layer, rotDeg, align);
        if (_lastAppendedEntity is DBText tx)
        {
            try { var ext = tx.GeometricExtents; return (ext.MinPoint.X - _ox, ext.MinPoint.Y - _oy, ext.MaxPoint.X - _ox, ext.MaxPoint.Y - _oy); }
            catch { }
        }
        return (x, y, x, y);
    }
    public (double w, double h) MeasureText(string text, double height, double rotDeg)
        => Math.Abs(rotDeg) > 45 ? (height, text.Length * height * 0.65) : (text.Length * height * 0.65, height);

    public void SaveOrFinish(string? outputPath)
    {
        FlushGridBuffer();
        _tr.Commit();

        using (_doc.LockDocument())
        {
            _doc.Database.DisableUndoRecording(true);
            try
            {
                using (var trClean = _doc.Database.TransactionManager.StartTransaction())
                {
                    var bt = (BlockTable)trClean.GetObject(_doc.Database.BlockTableId, OpenMode.ForRead);
                    var ms = (BlockTableRecord)trClean.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    foreach (ObjectId id in ms)
                    {
                        if (trClean.GetObject(id, OpenMode.ForRead) is Entity ent && ent.Layer.StartsWith("HDM_", StringComparison.OrdinalIgnoreCase))
                        {
                            ent.UpgradeOpen();
                            ent.Erase();
                        }
                    }
                    trClean.Commit();
                }
                _doc.Database.Insert(Matrix3d.Identity, _tempDb, false);
            }
            finally
            {
                _doc.Database.DisableUndoRecording(false);
            }
        }
    }

    public void Dispose()
    {
        _tr.Dispose();
        _tempDb.Dispose();
    }
}

