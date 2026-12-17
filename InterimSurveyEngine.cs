using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using hengduanmian;

namespace LLAcad;

public enum InterimLabelMode
{
    CompactLatestAndTotal = 0,
    DetailedAllPeriods = 1
}

public class InterimPeriodResult
{
    public int PeriodIndex { get; set; }
    public string PeriodName { get; set; } = "";
    public double[][] RawPoints { get; set; } = Array.Empty<double[]>();
    public double[][] EffectivePoints { get; set; } = Array.Empty<double[]>();
    public double PeriodFillArea { get; set; }
    public double PeriodCutArea { get; set; }
    public double CumFillArea { get; set; }
    public double CumCutArea { get; set; }
    public List<double[][]> FillPolygons { get; set; } = new();
    public List<double[][]> CutPolygons { get; set; } = new();
}

public static class InterimSurveyEngine
{
    private static readonly char[] Separators = { ',', '，', ' ', '\t', ';' };

    public static double[][] LoadSurveyPointsFromFile(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("找不到收方测量文件: " + filePath);

        var list = new List<double[]>();
        foreach (string rawLine in File.ReadLines(filePath, Encoding.UTF8))
        {
            string line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith("#") || line.StartsWith("//"))
                continue;

            string[] tokens = line.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 3) continue;

            if (tokens.Length >= 4 &&
                TryParseD(tokens[1], out double x4) &&
                TryParseD(tokens[2], out double y4) &&
                TryParseD(tokens[3], out double z4))
            {
                list.Add(new[] { x4, y4, z4 });
            }
            else if (TryParseD(tokens[0], out double x3) &&
                     TryParseD(tokens[1], out double y3) &&
                     TryParseD(tokens[2], out double z3))
            {
                list.Add(new[] { x3, y3, z3 });
            }
        }
        return list.ToArray();
    }

    private static bool TryParseD(string s, out double val)
        => double.TryParse(s.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out val);

    public static void AttachInterimPeriods(
        List<(double k, ComputeResult res)> items,
        double[][] pqx,
        IReadOnlyList<string> filePaths,
        double stationTolerance = 3.0)
    {
        if (items == null || items.Count == 0 || filePaths == null || filePaths.Count == 0) return;

        var periodMeshes = new List<(int idx, string name, double[][] mesh, double minK, double maxK)>();
        for (int p = 0; p < filePaths.Count; p++)
        {
            string path = filePaths[p];
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) continue;
            double[][] rawXyz = LoadSurveyPointsFromFile(path);
            if (rawXyz.Length == 0) continue;

            double[][] mesh = LL.hua_Fs_Batch(pqx, rawXyz);
            var validPts = mesh.Where(pt => pt[0] >= 0).ToArray();
            if (validPts.Length == 0) continue;

            string name = Path.GetFileNameWithoutExtension(path);
            periodMeshes.Add((p + 1, name, validPts, validPts[0][0], validPts[validPts.Length - 1][0]));
        }
        if (periodMeshes.Count == 0) return;

        foreach (var (k, cr) in items)
        {
            if (!cr.Success || cr.Result == null) continue;
            var r = cr.Result;
            double[][] baseGround = r.Cleared.Length >= 2 ? r.Cleared : r.Ground;
            double[][] prevEffective = baseGround;
            double[][] designEnvelope = r.Design;
            var secPeriods = new List<InterimPeriodResult>();

            foreach (var pm in periodMeshes)
            {
                if (k < pm.minK - stationTolerance || k > pm.maxK + stationTolerance) continue;
                double[][] rawSlice = LL.GetMatchedBZ(pm.mesh, k, stationTolerance);
                if (rawSlice.Length < 2) continue;

                var periodRes = ComputeSinglePeriod(pm.idx, pm.name, rawSlice, prevEffective, baseGround, designEnvelope);
                secPeriods.Add(periodRes);
                prevEffective = periodRes.EffectivePoints;
            }
            r.InterimPeriods = secPeriods;
        }
    }

    public static InterimPeriodResult ComputeSinglePeriod(
        int periodIndex,
        string periodName,
        double[][] rawSlice,
        double[][] prevEffective,
        double[][] baseGround,
        double[][] designEnvelope)
    {
        double[][] effective = BuildEnclosedEffectiveLine(rawSlice, prevEffective, baseGround, designEnvelope);
        var (pFill, pCut, fPolys, cPolys) = CalcDeltaAreaWithPolys(prevEffective, effective);
        var (cFill, cCut) = CalcDeltaArea(baseGround, effective);

        return new InterimPeriodResult
        {
            PeriodIndex = periodIndex,
            PeriodName = periodName,
            RawPoints = rawSlice,
            EffectivePoints = effective,
            PeriodFillArea = pFill,
            PeriodCutArea = pCut,
            CumFillArea = cFill,
            CumCutArea = cCut,
            FillPolygons = fPolys,
            CutPolygons = cPolys
        };
    }

    /// <summary>
    /// 三线直接围合：仅在设计轮廓与清表原地面围成的封闭包络区内有效，两侧自然顺接设计边坡与平台
    /// </summary>
    private static double[][] BuildEnclosedEffectiveLine(double[][] rawSlice, double[][] prevEff, double[][] ground, double[][] design)
    {
        if (design.Length < 2 || ground.Length < 2 || rawSlice.Length < 2) return rawSlice;
        double dMinX = design[0][0], dMaxX = design[design.Length - 1][0];
        double rMinX = rawSlice[0][0], rMaxX = rawSlice[rawSlice.Length - 1][0];
        int nRaw = rawSlice.Length;
        double lSlope = Math.Abs(rawSlice[1][0] - rawSlice[0][0]) > 1e-6 ? (rawSlice[1][1] - rawSlice[0][1]) / (rawSlice[1][0] - rawSlice[0][0]) : 0.0;
        double rSlope = Math.Abs(rawSlice[nRaw - 1][0] - rawSlice[nRaw - 2][0]) > 1e-6 ? (rawSlice[nRaw - 1][1] - rawSlice[nRaw - 2][1]) / (rawSlice[nRaw - 1][0] - rawSlice[nRaw - 2][0]) : 0.0;

        // 构造真实计算收方线：V模式在端点直接垂直跌落/拉升回prevEff；S模式沿末端自身斜率直线延长至设计边坡/上期面
        var extRaw = new List<double[]>();
        double lx = Math.Max(dMinX, rMinX - 30.0);
        double rx = Math.Min(dMaxX, rMaxX + 30.0);
        if (lx < rMinX - 1e-4) extRaw.Add(new[] { lx, rawSlice[0][1] + lSlope * (lx - rMinX) });
        extRaw.AddRange(rawSlice);
        if (rx > rMaxX + 1e-4) extRaw.Add(new[] { rx, rawSlice[nRaw - 1][1] + rSlope * (rx - rMaxX) });
        var workSlice = extRaw.ToArray();
        double wMinX = workSlice[0][0], wMaxX = workSlice[workSlice.Length - 1][0];

        var xSet = new SortedSet<double>();
        void AddX(double x) { foreach (double ex in xSet) if (Math.Abs(ex - x) < 1e-5) return; xSet.Add(x); }
        foreach (var p in prevEff) AddX(p[0]);
        foreach (var p in ground) AddX(p[0]);
        foreach (var p in design) AddX(p[0]);
        foreach (var p in workSlice) AddX(p[0]);
        foreach (var ix in GetAllIntersectionXs(workSlice, design)) AddX(ix);
        foreach (var ix in GetAllIntersectionXs(workSlice, ground)) AddX(ix);
        foreach (var ix in GetAllIntersectionXs(workSlice, prevEff)) AddX(ix);

        var res = new List<double[]>();
        foreach (double x in xSet)
        {
            double yg = LL.FromXgetY(ground, x);
            double yp = LL.FromXgetY(prevEff, x);
            if (x <= dMinX + 1e-4 || x >= dMaxX - 1e-4 || x < wMinX - 1e-4 || x > wMaxX + 1e-4)
            {
                res.Add(new[] { x, yp });
                continue;
            }
            double yd = LL.FromXgetY(design, x);
            double yr = LL.FromXgetY(workSlice, x);
            // 严格约束在 [上期有效面 yp, 设计轮廓 yd] 之间：超出设计边坡自动顺坡裁剪，低于上期面自动收口
            double effY = yd >= yg
                ? Math.Max(yp, Math.Min(yr, yd))
                : Math.Min(yp, Math.Max(yr, yd));
            res.Add(new[] { x, effY });
        }
        return res.ToArray();
    }
    private static IEnumerable<double> GetAllIntersectionXs(double[][] lineA, double[][] lineB)
    {
        for (int i = 0; i < lineA.Length - 1; i++)
        {
            double x1 = lineA[i][0], y1 = lineA[i][1], x2 = lineA[i + 1][0], y2 = lineA[i + 1][1];
            for (int j = 0; j < lineB.Length - 1; j++)
            {
                double x3 = lineB[j][0], y3 = lineB[j][1], x4 = lineB[j + 1][0], y4 = lineB[j + 1][1];
                double denom = (x1 - x2) * (y3 - y4) - (y1 - y2) * (x3 - x4);
                if (Math.Abs(denom) < 1e-12) continue;

                double t = ((x1 - x3) * (y3 - y4) - (y1 - y3) * (x3 - x4)) / denom;
                double u = ((x1 - x3) * (y1 - y2) - (y1 - y3) * (x1 - x2)) / denom;
                if (t > 1e-5 && t < 1.0 - 1e-5 && u >= 0.0 && u <= 1.0)
                    yield return x1 + t * (x2 - x1);
            }
        }
    }

    /// <summary>
    /// 公共节点无盲区面积积分（通吃平行线、多级边坡平台、局部重合及交叉）
    /// </summary>
    private static (double fill, double cut) CalcDeltaArea(double[][] baseLine, double[][] topLine) { var r = CalcDeltaAreaWithPolys(baseLine, topLine); return (r.fill, r.cut); }
    private static (double fill, double cut, List<double[][]> fPolys, List<double[][]> cPolys) CalcDeltaAreaWithPolys(double[][] baseLine, double[][] topLine)
    {
        if (baseLine == null || topLine == null || baseLine.Length < 2 || topLine.Length < 2) return (0.0, 0.0, new List<double[][]>(), new List<double[][]>());
        int lenA = topLine.Length, lenB = baseLine.Length;
        var xys = new List<(double x, double y, int iSeg, int jSeg)>();
        for (int i = 0; i < lenA - 1; i++)
        {
            double x1 = topLine[i][0], y1 = topLine[i][1], x2 = topLine[i + 1][0], y2 = topLine[i + 1][1];
            for (int j = 0; j < lenB - 1; j++)
            {
                double x3 = baseLine[j][0], y3 = baseLine[j][1], x4 = baseLine[j + 1][0], y4 = baseLine[j + 1][1];
                double denom = (x1 - x2) * (y3 - y4) - (y1 - y2) * (x3 - x4);
                if (Math.Abs(denom) < 1e-12)
                {
                    if (Math.Abs(x1 - x3) < 1e-5 && Math.Abs(y1 - y3) < 1e-5) xys.Add((x1, y1, i, j));
                    if (i == lenA - 2 && j == lenB - 2 && Math.Abs(x2 - x4) < 1e-5 && Math.Abs(y2 - y4) < 1e-5) xys.Add((x2, y2, i, j));
                    continue;
                }
                double t = ((x1 - x3) * (y3 - y4) - (y1 - y3) * (x3 - x4)) / denom;
                double u = ((x1 - x3) * (y1 - y2) - (y1 - y3) * (x1 - x2)) / denom;
                if (t >= -1e-3 && t <= 1.0 + 1e-3 && u >= -1e-3 && u <= 1.0 + 1e-3)
                {
                    t = Math.Max(0.0, Math.Min(1.0, t));
                    xys.Add((x1 + t * (x2 - x1), y1 + t * (y2 - y1), i, j));
                }
            }
        }
        xys.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.iSeg.CompareTo(b.iSeg));
        var dedup = new List<(double x, double y, int iSeg, int jSeg)>();
        foreach (var pt in xys)
            if (dedup.Count == 0 || Math.Abs(pt.x - dedup[^1].x) > 1e-5 || Math.Abs(pt.y - dedup[^1].y) > 1e-5) dedup.Add(pt);
        double fill = 0.0, cut = 0.0; var fPolys = new List<double[][]>(); var cPolys = new List<double[][]>();
        for (int idx = 0; idx < dedup.Count - 1; idx++)
        {
            var xy0 = dedup[idx]; var xy1 = dedup[idx + 1];
            var ring = new List<double[]> { new[] { xy0.x, xy0.y } };
            for (int k = xy0.iSeg + 1; k <= xy1.iSeg; k++) ring.Add(topLine[k]);
            ring.Add(new[] { xy1.x, xy1.y });
            for (int k = xy1.jSeg; k > xy0.jSeg; k--) ring.Add(baseLine[k]);
            double px = xy0.x, py = xy0.y, sa = 0.0;
            for (int k = xy0.iSeg + 1; k <= xy1.iSeg; k++) { sa += px * topLine[k][1] - py * topLine[k][0]; px = topLine[k][0]; py = topLine[k][1]; }
            sa += px * xy1.y - py * xy1.x; px = xy1.x; py = xy1.y;
            for (int k = xy1.jSeg; k > xy0.jSeg; k--) { sa += px * baseLine[k][1] - py * baseLine[k][0]; px = baseLine[k][0]; py = baseLine[k][1]; }
            sa += px * xy0.y - py * xy0.x;
            if (sa < -1e-6) { fill += -sa * 0.5; fPolys.Add(ring.ToArray()); } else if (sa > 1e-6) { cut += sa * 0.5; cPolys.Add(ring.ToArray()); }
        }
        return (Math.Round(fill, 4), Math.Round(cut, 4), fPolys, cPolys);
    }
}








