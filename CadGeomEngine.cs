using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace LLAcad;

public static class CadGeomEngine
{
    private static Polyline BuildPl(double[][] pts, bool closed = false)
    {
        var pl = new Polyline { Closed = closed };
        for (int i = 0; i < pts.Length; i++)
            pl.AddVertexAt(i, new Point2d(pts[i][0], pts[i][1]), 0, 0, 0);
        return pl;
    }

    private static double[][] ExtractPts(Polyline pl)
    {
        int n = pl.NumberOfVertices;
        var res = new double[n][];
        for (int i = 0; i < n; i++) { var p = pl.GetPoint2dAt(i); res[i] = new[] { p.X, p.Y }; }
        return res;
    }

    public static double[][][] Offset(double[][] pts, double dist, bool closed = false)
    {
        using var pl = BuildPl(pts, closed);
        using var objs = pl.GetOffsetCurves(dist);
        var list = new List<double[][]>();
        foreach (DBObject obj in objs) using (obj) if (obj is Polyline offPl) list.Add(ExtractPts(offPl));
        return list.ToArray();
    }

    public static double[][] Intersect(double[][] pts1, double[][] pts2, int mode = 0)
    {
        using var pl1 = BuildPl(pts1);
        using var pl2 = BuildPl(pts2);
        using var intPts = new Point3dCollection();
        var flag = mode switch { 1 => Autodesk.AutoCAD.DatabaseServices.Intersect.ExtendThis, 2 => Autodesk.AutoCAD.DatabaseServices.Intersect.ExtendArgument, 3 => Autodesk.AutoCAD.DatabaseServices.Intersect.ExtendBoth, _ => Autodesk.AutoCAD.DatabaseServices.Intersect.OnBothOperands };
        pl1.IntersectWith(pl2, flag, intPts, IntPtr.Zero, IntPtr.Zero);
        var res = new double[intPts.Count][];
        for (int i = 0; i < intPts.Count; i++) res[i] = new[] { intPts[i].X, intPts[i].Y };
        return res;
    }

    public static object Closest(double[][] pts, double x, double y, bool extend = false)
    {
        using var pl = BuildPl(pts);
        var target = new Point3d(x, y, 0);
        var cp = pl.GetClosestPointTo(target, extend);
        return new { x = cp.X, y = cp.Y, dist = cp.DistanceTo(target), station = extend ? 0.0 : pl.GetDistAtPoint(cp) };
    }

    public static object PointAt(double[][] pts, double station)
    {
        using var pl = BuildPl(pts);
        double s = Math.Max(0, Math.Min(pl.Length, station));
        var pt = pl.GetPointAtDist(s);
        var d = pl.GetFirstDerivative(pt);
        return new { x = pt.X, y = pt.Y, angle = Math.Atan2(d.Y, d.X) * 180.0 / Math.PI };
    }

    public static double[][][] Split(double[][] pts, double[][] splitPts)
    {
        using var pl = BuildPl(pts);
        var ordered = splitPts.Select(p => pl.GetClosestPointTo(new Point3d(p[0], p[1], 0), false))
            .Select(cp => (pt: cp, d: pl.GetDistAtPoint(cp)))
            .Where(t => t.d > 1e-6 && t.d < pl.Length - 1e-6)
            .OrderBy(t => t.d).Select(t => t.pt).ToArray();
        if (ordered.Length == 0) return new[] { pts };
        using var col = new Point3dCollection(ordered);
        using var pieces = pl.GetSplitCurves(col);
        var res = new List<double[][]>();
        foreach (DBObject obj in pieces) using (obj) if (obj is Polyline sub) res.Add(ExtractPts(sub));
        return res.ToArray();
    }

    public static double BoolArea(double[][] poly1, double[][] poly2, string op = "intersect")
    {
        using var pl1 = BuildPl(poly1, true);
        using var pl2 = BuildPl(poly2, true);
        using var c1 = new DBObjectCollection { pl1 };
        using var c2 = new DBObjectCollection { pl2 };
        using var r1Col = Region.CreateFromCurves(c1);
        using var r2Col = Region.CreateFromCurves(c2);
        if (r1Col.Count == 0 || r2Col.Count == 0) return 0.0;
        using var r1 = (Region)r1Col[0];
        using var r2 = (Region)r2Col[0];
        var bop = op.ToLowerInvariant() switch { "union" => BooleanOperationType.BoolUnite, "subtract" => BooleanOperationType.BoolSubtract, _ => BooleanOperationType.BoolIntersect };
        r1.BooleanOperation(bop, r2);
        return r1.Area;
    }
}
