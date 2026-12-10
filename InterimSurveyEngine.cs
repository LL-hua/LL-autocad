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
        if (items == null || items.Count == 0 || filePaths == null || filePaths.Count == 0)
            return;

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
                if (k < pm.minK - stationTolerance || k > pm.maxK + stationTolerance)
                    continue;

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
        // 1. 局部收方首尾平滑拼接（无垂直断崖跳变）
        double[][] spliced = SpliceWithPrevious(rawSlice, prevEffective);

        // 2. 注入设计轮廓特征角点（防止边坡平台、变坡点被稀疏测量点切角）
        double[][] withFeatures = InjectDesignFeatureXs(spliced, designEnvelope);

        // 3. 双向交点加密：同时插入与设计轮廓、清表原地面的精确交点
        double[][] densified = InsertSegmentIntersections(withFeatures, designEnvelope);
        densified = InsertSegmentIntersections(densified, baseGround);

        // 4. 超挖超填上下钳制（设计坡脚内严格钳制，坡脚外自然贴合原地面过渡）
        double[][] effective = ClampToDesignEnvelope(densified, baseGround, designEnvelope);

        // 5. 套用核心面积公式（传入 extendDist = 8.0 自动求交截断坡脚）
        double[] cfPeriod = LL.hua_CutAndFillArea(prevEffective, effective, 8.0);
        double pFill = Math.Abs(cfPeriod[0]);
        double pCut = Math.Abs(cfPeriod[1]);

        double[] cfCum = LL.hua_CutAndFillArea(baseGround, effective, 8.0);
        double cFill = Math.Abs(cfCum[0]);
        double cCut = Math.Abs(cfCum[1]);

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

    private static double[][] SpliceWithPrevious(double[][] current, double[][] prev)
    {
        if (prev == null || prev.Length < 2) return current;
        double curMinX = current[0][0], curMaxX = current[current.Length - 1][0];
        var merged = new List<double[]>();

        foreach (var p in prev)
            if (p[0] < curMinX - 1e-3) merged.Add(new[] { p[0], p[1] });

        foreach (var p in current)
            merged.Add(new[] { p[0], p[1] });

        foreach (var p in prev)
            if (p[0] > curMaxX + 1e-3) merged.Add(new[] { p[0], p[1] });

        return merged.ToArray();
    }

    private static double[][] InjectDesignFeatureXs(double[][] line, double[][] design)
    {
        if (line.Length < 2 || design.Length < 2) return line;
        double minX = line[0][0], maxX = line[line.Length - 1][0];
        var pts = line.Select(p => new[] { p[0], p[1] }).ToList();

        foreach (var dp in design)
        {
            if (dp[0] > minX + 1e-3 && dp[0] < maxX - 1e-3)
                pts.Add(new[] { dp[0], LL.FromXgetY(line, dp[0]) });
        }

        pts.Sort((a, b) => a[0].CompareTo(b[0]));
        var clean = new List<double[]> { pts[0] };
        for (int i = 1; i < pts.Count; i++)
            if (Math.Abs(pts[i][0] - clean[clean.Count - 1][0]) > 1e-4) clean.Add(pts[i]);
        return clean.ToArray();
    }

    private static double[][] InsertSegmentIntersections(double[][] lineA, double[][] lineB)
    {
        if (lineA.Length < 2 || lineB.Length < 2) return lineA;
        var pts = lineA.Select(p => new[] { p[0], p[1] }).ToList();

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
                    pts.Add(new[] { x1 + t * (x2 - x1), y1 + t * (y2 - y1) });
            }
        }

        pts.Sort((a, b) => a[0].CompareTo(b[0]));
        var clean = new List<double[]> { pts[0] };
        for (int i = 1; i < pts.Count; i++)
            if (Math.Abs(pts[i][0] - clean[clean.Count - 1][0]) > 1e-4) clean.Add(pts[i]);
        return clean.ToArray();
    }

    private static double[][] ClampToDesignEnvelope(double[][] pts, double[][] ground, double[][] design)
    {
        double dMinX = design[0][0], dMaxX = design[design.Length - 1][0];
        var res = new double[pts.Length][];

        for (int i = 0; i < pts.Length; i++)
        {
            double x = pts[i][0], y = pts[i][1];
            double yg = LL.FromXgetY(ground, x);

            if (x <= dMinX + 1e-4 || x >= dMaxX - 1e-4)
            {
                res[i] = new[] { x, yg };
                continue;
            }

            double yd = LL.FromXgetY(design, x);
            double clampedY = yd >= yg
                ? Math.Min(Math.Max(y, yg), yd)
                : Math.Max(Math.Min(y, yg), yd);
            res[i] = new[] { x, clampedY };
        }
        return res;
    }
}
