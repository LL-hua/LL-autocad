using System.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace LLAcad;

public static class CadDrawHelper
{
    public static void WithTx(Document doc, Action<Transaction, BlockTableRecord, LayerTable> act)
    {
        using (doc.LockDocument())
        using (var tr = doc.Database.TransactionManager.StartTransaction())
        {
            var bt = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
            var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
            var lt = (LayerTable)tr.GetObject(doc.Database.LayerTableId, OpenMode.ForRead);
            act(tr, ms, lt);
            tr.Commit();
        }
    }

    public static ObjectId GetLayer(Transaction tr, LayerTable lt, string name, short col = 7)
    {
        string n = string.IsNullOrWhiteSpace(name) ? "0" : name;
        if (lt.Has(n)) return lt[n];
        if (!lt.IsWriteEnabled) lt.UpgradeOpen();
        var ltr = new LayerTableRecord { Name = n, Color = Color.FromColorIndex(ColorMethod.ByAci, col) };
        var id = lt.Add(ltr); tr.AddNewlyCreatedDBObject(ltr, true);
        return id;
    }

    public static object[] SelectEntities(Document doc)
    {
        var ed = doc.Editor;
        var sel = ed.SelectImplied();
        if (sel.Status != PromptStatus.OK) sel = ed.GetSelection();
        var list = new List<object>();
        if (sel.Status != PromptStatus.OK) return list.ToArray();

        using (var tr = doc.Database.TransactionManager.StartTransaction())
        {
            foreach (SelectedObject so in sel.Value)
            {
                if (so == null) continue;
                var ent = tr.GetObject(so.ObjectId, OpenMode.ForRead) as Entity;
                if (ent is Line ln)
                    list.Add(new { type = "line", layer = ln.Layer, x1 = ln.StartPoint.X, y1 = ln.StartPoint.Y, x2 = ln.EndPoint.X, y2 = ln.EndPoint.Y, length = ln.Length });
                else if (ent is Polyline pl)
                {
                    var pts = new double[pl.NumberOfVertices][];
                    for (int i = 0; i < pl.NumberOfVertices; i++) { var p = pl.GetPoint2dAt(i); pts[i] = new[] { p.X, p.Y }; }
                    list.Add(new { type = "pline", layer = pl.Layer, closed = pl.Closed, pts, length = pl.Length, area = pl.Closed ? pl.Area : 0.0 });
                }
                else if (ent is Circle c)
                    list.Add(new { type = "circle", layer = c.Layer, x = c.Center.X, y = c.Center.Y, r = c.Radius, area = c.Area });
                else if (ent is DBPoint pt)
                    list.Add(new { type = "point", layer = pt.Layer, x = pt.Position.X, y = pt.Position.Y, z = pt.Position.Z });
                else if (ent is DBText tx)
                    list.Add(new { type = "text", layer = tx.Layer, x = tx.Position.X, y = tx.Position.Y, text = tx.TextString, height = tx.Height });
            }
            tr.Commit();
        }
        return list.ToArray();
    }

    public static string? PickOpenFile(string filter)
    {
        using var dlg = new OpenFileDialog { Filter = string.IsNullOrWhiteSpace(filter) ? "所有文件|*.*|CSV/文本|*.csv;*.txt;*.dat" : filter };
        return dlg.ShowDialog() == DialogResult.OK ? dlg.FileName : null;
    }

    public static string? PickSaveFile(string filter)
    {
        using var dlg = new SaveFileDialog { Filter = string.IsNullOrWhiteSpace(filter) ? "CSV 文件|*.csv|文本文件|*.txt" : filter };
        return dlg.ShowDialog() == DialogResult.OK ? dlg.FileName : null;
    }
}
