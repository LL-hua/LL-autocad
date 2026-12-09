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
    private readonly DocumentLock _docLock;
    private readonly Transaction _tr;
    private readonly BlockTableRecord _ms;
    private readonly LayerTable _lt;
    private readonly Dictionary<string, ObjectId> _layerCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ObjectId _styleId;
    private readonly double _widthFactor;
    private readonly double _ox;
    private readonly double _oy;

    public bool IsCadSyntax => true;

    public AcadHdmCanvas(Document doc, HdmPlotConfig cfg, double offsetX = 0.0, double offsetY = 0.0)
    {
        _doc = doc;
        _ox = offsetX;
        _oy = offsetY;
        _widthFactor = cfg.TextWidthFactor > 0.05 ? cfg.TextWidthFactor : 0.75;
        _docLock = doc.LockDocument();
        doc.Database.DisableUndoRecording(true);
        _tr = doc.Database.TransactionManager.StartTransaction();
        var bt = (BlockTable)_tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
        _ms = (BlockTableRecord)_tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
        _lt = (LayerTable)_tr.GetObject(doc.Database.LayerTableId, OpenMode.ForRead);

        var tst = (TextStyleTable)_tr.GetObject(doc.Database.TextStyleTableId, OpenMode.ForRead);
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

    public void EnsureLayer(string name, int aciColor)
    {
        string n = string.IsNullOrWhiteSpace(name) ? "0" : name;
        if (_layerCache.ContainsKey(n)) return;
        if (_lt.Has(n)) { _layerCache[n] = _lt[n]; return; }
        if (!_lt.IsWriteEnabled) _lt.UpgradeOpen();
        short col = (short)(aciColor <= 0 || aciColor > 255 ? 7 : aciColor);
        var ltr = new LayerTableRecord { Name = n, Color = Color.FromColorIndex(ColorMethod.ByAci, col) };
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

    public void BeginDocument(int totalPages, double frameW, double frameH, double frameGap, bool useFrame) { }
    public void BeginPage(int pageIndex) { }
    public void AddBookmark(string title, int pageIndex = -1) { }

    public void AddLine(double x1, double y1, double x2, double y2, string layer)
    {
        var ln = new Line(new Point3d(x1 + _ox, y1 + _oy, 0), new Point3d(x2 + _ox, y2 + _oy, 0)) { LayerId = GetLayerId(layer) };
        _ms.AppendEntity(ln);
        _tr.AddNewlyCreatedDBObject(ln, true);
    }

    public void AddPolyline(double[][] pts, string layer, bool closed = false)
    {
        if (pts == null || pts.Length < 2) return;
        var pl = new Polyline { Closed = closed, LayerId = GetLayerId(layer) };
        for (int i = 0; i < pts.Length; i++)
            pl.AddVertexAt(i, new Point2d(pts[i][0] + _ox, pts[i][1] + _oy), 0, 0, 0);
        _ms.AppendEntity(pl);
        _tr.AddNewlyCreatedDBObject(pl, true);
    }

    public void AddText(string text, double x, double y, double height, string layer, double rotDeg = 0.0, int align = 0)
    {
        if (string.IsNullOrEmpty(text)) return;
        double px = x + _ox, py = y + _oy;
        var tx = new DBText
        {
            TextString = text,
            TextStyleId = _styleId,
            Height = height <= 0 ? 0.35 : height,
            Rotation = rotDeg * Math.PI / 180.0,
            WidthFactor = _widthFactor,
            Position = new Point3d(px, py, 0),
            LayerId = GetLayerId(layer)
        };
        if (align != 0)
        {
            tx.HorizontalMode = (align == 1 || align == 4) ? TextHorizontalMode.TextCenter : (align == 2 ? TextHorizontalMode.TextRight : TextHorizontalMode.TextLeft);
            tx.VerticalMode = align == 4 ? TextVerticalMode.TextVerticalMid : TextVerticalMode.TextBase;
            tx.AlignmentPoint = new Point3d(px, py, 0);
        }
        _ms.AppendEntity(tx);
        _tr.AddNewlyCreatedDBObject(tx, true);
    }

    public void AddTable(double tlX, double tlY, string title, List<string[]> rows, double[] colW, double rowH, double textH, string layer)
    {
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

    public (double w, double h) MeasureText(string text, double height, double rotDeg)
        => Math.Abs(rotDeg) > 45 ? (height, text.Length * height * 0.65) : (text.Length * height * 0.65, height);

    public void SaveOrFinish(string? outputPath)
    {
        _tr.Commit();
    }

    public void Dispose()
    {
        _tr.Dispose();
        _doc.Database.DisableUndoRecording(false);
        _docLock.Dispose();
    }
}
