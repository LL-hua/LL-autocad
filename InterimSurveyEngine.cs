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
        var (pFill, pCut) = CalcDeltaArea(prevEffective, effective);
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
            CumCutArea = cCut
        };
    }

    /// <summary>
    /// 三线直接围合：仅在设计轮廓与清表原地面围成的封闭包络区内有效，两侧自然顺接设计边坡与平台
    /// </summary>
    private static double[][] BuildEnclosedEffectiveLine(double[][] rawSlice, double[][] prevEff, double[][] ground, double[][] design)
    {
        if (design.Length < 2 || ground.Length < 2) return rawSlice;
        double dMinX = design[0][0], dMaxX = design[design.Length - 1][0];
        double rMinX = rawSlice[0][0], rMaxX = rawSlice[rawSlice.Length - 1][0];

        var xSet = new SortedSet<double>();
        void AddX(double x)
        {
            foreach (double ex in xSet) if (Math.Abs(ex - x) < 1e-4) return;
            xSet.Add(x);
        }

        foreach (var p in prevEff) AddX(p[0]);
        foreach (var p in ground) AddX(p[0]);
        foreach (var p in design) AddX(p[0]);
        foreach (var p in rawSlice) AddX(p[0]);

        foreach (var ix in GetAllIntersectionXs(rawSlice, design)) AddX(ix);
        foreach (var ix in GetAllIntersectionXs(rawSlice, ground)) AddX(ix);
        foreach (var ix in GetAllIntersectionXs(rawSlice, prevEff)) AddX(ix);

        var res = new List<double[]>();
        foreach (double x in xSet)
        {
            double yg = LL.FromXgetY(ground, x);
            double yp = LL.FromXgetY(prevEff, x);

            // 1. 设计坡脚外侧：严格贴合原地面，不产生垂直断崖
            if (x <= dMinX + 1e-4 || x >= dMaxX - 1e-4)
            {
                res.Add(new[] { x, yg });
                continue;
            }

            double yd = LL.FromXgetY(design, x);

            // 2. 收方线未覆盖到的两侧边坡区域：顺着设计边坡/平台自然收坡至上次计量线
            if (x < rMinX - 1e-4 || x > rMaxX + 1e-4)
            {
                double slopeY = yd >= yg ? Math.Min(yp, yd) : Math.Max(yp, yd);
                res.Add(new[] { x, slopeY });
                continue;
            }

            // 3. 收方覆盖区内部：严格约束在 [清表地面, 设计轮廓(含边坡与平台)] 封闭框内
            double yr = LL.FromXgetY(rawSlice, x);
            double effY = yd >= yg
                ? Math.Min(Math.Max(yr, yg), yd)
                : Math.Max(Math.Min(yr, yg), yd);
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
    private static (double fill, double cut) CalcDeltaArea(double[][] bottomLine, double[][] topLine)
    {
        if (bottomLine.Length < 2 || topLine.Length < 2) return (0.0, 0.0);

        var xs = new SortedSet<double>();
        void AddX(double x)
        {
            foreach (double ex in xs) if (Math.Abs(ex - x) < 1e-4) return;
            xs.Add(x);
        }

        foreach (var p in bottomLine) AddX(p[0]);
        foreach (var p in topLine) AddX(p[0]);
        foreach (var ix in GetAllIntersectionXs(bottomLine, topLine)) AddX(ix);

        var xArr = xs.ToArray();
        double fill = 0.0, cut = 0.0;

        for (int i = 0; i < xArr.Length - 1; i++)
        {
            double x0 = xArr[i], x1 = xArr[i + 1];
            double dx = x1 - x0;
            if (dx <= 1e-6) continue;

            double dy0 = LL.FromXgetY(topLine, x0) - LL.FromXgetY(bottomLine, x0);
            double dy1 = LL.FromXgetY(topLine, x1) - LL.FromXgetY(bottomLine, x1);
            double area = (dy0 + dy1) * 0.5 * dx;

            if (area > 0) fill += area;
            else if (area < 0) cut += -area;
        }
        return (Math.Round(fill, 4), Math.Round(cut, 4));
    }
}
