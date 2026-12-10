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
    CompactLatestAndTotal = 0, // 精简模式：仅显示最新一期 + 累计完成量
    DetailedAllPeriods = 1     // 明细模式：所有历史月份逐行罗列
}

public class InterimPeriodResult
{
    public int PeriodIndex { get; set; }          // 期数序号 (1, 2, 3...)
    public string PeriodName { get; set; } = "";  // 期数名称 (如 "2026-08收方")
    public double[][] RawPoints { get; set; } = Array.Empty<double[]>();       // 原始实测折线(用于画虚线)
    public double[][] EffectivePoints { get; set; } = Array.Empty<double[]>(); // 扣减超挖超填后的有效计量折线(用于画实线)
    public double PeriodFillArea { get; set; }    // 本期完成填方面积
    public double PeriodCutArea { get; set; }     // 本期完成挖方面积
    public double CumFillArea { get; set; }       // 截至本期累计填方面积
    public double CumCutArea { get; set; }        // 截至本期累计挖方面积
}

public static class InterimSurveyEngine
{
    private static readonly char[] Separators = { ',', '，', ' ', '\t', ';' };

    /// <summary>
    /// 自适应读取测量文本文件：自动兼容 3列(X,Y,Z) 和 4列(点名,X,Y,Z)
    /// </summary>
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

            // 优先尝试按 4 列 [点名, X, Y, Z] 解析
            if (tokens.Length >= 4 &&
                TryParseD(tokens[1], out double x4) &&
                TryParseD(tokens[2], out double y4) &&
                TryParseD(tokens[3], out double z4))
            {
                list.Add(new[] { x4, y4, z4 });
            }
            // 回退按 3 列 [X, Y, Z] 解析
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

    /// <summary>
    /// 批量加载多期收方文件，按平曲线反算桩号偏距，并归并到对应的断面计算结果中
    /// </summary>
    public static void AttachInterimPeriods(
        List<(double k, ComputeResult res)> items,
        double[][] pqx,
        IReadOnlyList<string> filePaths,
        double stationTolerance = 3.0)
    {
        if (items == null || items.Count == 0 || filePaths == null || filePaths.Count == 0)
            return;

        // 1. 批量反算每期文件的测量点为 (桩号, 偏距, 高程)
        var periodMeshes = new List<(int idx, string name, double[][] mesh, double minK, double maxK)>();
        for (int p = 0; p < filePaths.Count; p++)
        {
            string path = filePaths[p];
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) continue;

            double[][] rawXyz = LoadSurveyPointsFromFile(path);
            if (rawXyz.Length == 0) continue;

            double[][] mesh = LL.hua_Fs_Batch(pqx, rawXyz);
            // 过滤掉不在平曲线范围内的无效点 (k < 0)
            var validPts = mesh.Where(pt => pt[0] >= 0).ToArray();
            if (validPts.Length == 0) continue;

            string name = Path.GetFileNameWithoutExtension(path);
            periodMeshes.Add((p + 1, name, validPts, validPts[0][0], validPts[^1][0]));
        }

        if (periodMeshes.Count == 0) return;

        // 2. 逐断面匹配各期收方折线并执行“拼接 + 超挖超填扣减 + 分期算量”
        foreach (var (k, cr) in items)
        {
            if (!cr.Success || cr.Result == null) continue;
            var r = cr.Result;

            // 上一期有效底面线（第 1 期默认为清表后原地面线）
            double[][] prevEffective = r.Cleared.Length >= 2 ? r.Cleared : r.Ground;
            double[][] designEnvelope = r.Design; // 已按交点截断的完整设计包络线(路面+边坡)
            double[][] baseGround = r.Cleared.Length >= 2 ? r.Cleared : r.Ground;

            var secPeriods = new List<InterimPeriodResult>();

            foreach (var pm in periodMeshes)
            {
                // 局部收方快速区间剪枝：如果当前桩号不在本期收方覆盖范围内，直接跳过
                if (k < pm.minK - stationTolerance || k > pm.maxK + stationTolerance)
                    continue;

                double[][] rawSlice = LL.GetMatchedBZ(pm.mesh, k, stationTolerance);
                if (rawSlice.Length < 2) continue;

                // 计算单期有效计量线与填挖面积
                var periodRes = ComputeSinglePeriod(
                    pm.idx, pm.name, rawSlice, prevEffective, baseGround, designEnvelope);

                secPeriods.Add(periodRes);
                prevEffective = periodRes.EffectivePoints; // 递推作为下一期的基准底面
            }

            r.InterimPeriods = secPeriods;
        }
    }

    /// <summary>
    /// 核心单期计量计算：局部首尾拼接 + 设计包络线交点加密 + 超挖超填上下钳制 + 面积计算
    /// </summary>
    public static InterimPeriodResult ComputeSinglePeriod(
        int periodIndex,
        string periodName,
        double[][] rawSlice,
        double[][] prevEffective,
        double[][] baseGround,
        double[][] designEnvelope)
    {
        // 1. 局部收方首尾拼接（如果本期只测了中间部分，左右外侧自动继承上一期有效线）
        double[][] spliced = SpliceWithPrevious(rawSlice, prevEffective);

        // 2. 在收方线与设计包络线的交点处插入精确顶点，防止斜坡边界产生台阶误差
        double[][] densified = InsertSegmentIntersections(spliced, designEnvelope);

        // 3. 超挖超填自动扣减（上下钳制在 [清表原地面, 设计包络线] 区间内）
        double[][] effective = ClampToDesignEnvelope(densified, baseGround, designEnvelope);

        // 4. 计算本期完成量（上一期有效线 vs 本期有效线）
        double[] cfPeriod = LL.hua_CutAndFillArea(prevEffective, effective, 0.0);
        double pFill = Math.Abs(cfPeriod[0]);
        double pCut = Math.Abs(cfPeriod[1]);

        // 5. 计算累计完成量（清表原地面 vs 本期有效线）
        double[] cfCum = LL.hua_CutAndFillArea(baseGround, effective, 0.0);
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

    /// <summary>
    /// 局部收方拼接：补齐左右未测区域
    /// </summary>
    private static double[][] SpliceWithPrevious(double[][] current, double[][] prev)
    {
        if (prev == null || prev.Length < 2) return current;
        double curMinX = current[0][0], curMaxX = current[^1][0];
        var merged = new List<double[]>();

        // 左侧继承上一期
        foreach (var p in prev)
            if (p[0] < curMinX - 1e-3) merged.Add(new[] { p[0], p[1] });

        // 衔接交界点（按上一期在 curMinX 处的高程过渡，防止悬空跳变）
        double prevLeftY = LL.FromXgetY(prev, curMinX);
        if (Math.Abs(prevLeftY - current[0][1]) > 1e-3 && curMinX > prev[0][0])
            merged.Add(new[] { curMinX - 1e-3, prevLeftY });

        // 中间为本期实测点
        foreach (var p in current)
            merged.Add(new[] { p[0], p[1] });

        // 右侧衔接与继承
        double prevRightY = LL.FromXgetY(prev, curMaxX);
        if (Math.Abs(prevRightY - current[^1][1]) > 1e-3 && curMaxX < prev[^1][0])
            merged.Add(new[] { curMaxX + 1e-3, prevRightY });

        foreach (var p in prev)
            if (p[0] > curMaxX + 1e-3) merged.Add(new[] { p[0], p[1] });

        return merged.ToArray();
    }

    /// <summary>
    /// 求出折线 A 与折线 B 的所有线段交点并按 X 顺序插入，确保超挖超填削平点精确落在边界交点上
    /// </summary>
    private static double[][] InsertSegmentIntersections(double[][] lineA, double[][] lineB)
    {
        if (lineA.Length < 2 || lineB.Length < 2) return lineA;
        var pts = lineA.Select(p => new[] { p[0], p[1] }).ToList();

        for (int i = 0; i < lineA.Length - 1; i++)
        {
            double x1 = lineA[i][0], y1 = lineA[i][1];
            double x2 = lineA[i + 1][0], y2 = lineA[i + 1][1];

            for (int j = 0; j < lineB.Length - 1; j++)
            {
                double x3 = lineB[j][0], y3 = lineB[j][1];
                double x4 = lineB[j + 1][0], y4 = lineB[j + 1][1];

                double denom = (x1 - x2) * (y3 - y4) - (y1 - y2) * (x3 - x4);
                if (Math.Abs(denom) < 1e-12) continue;

                double t = ((x1 - x3) * (y3 - y4) - (y1 - y3) * (x3 - x4)) / denom;
                double u = ((x1 - x3) * (y1 - y2) - (y1 - y3) * (x1 - x2)) / denom;

                if (t > 1e-5 && t < 1.0 - 1e-5 && u >= 0.0 && u <= 1.0)
                {
                    pts.Add(new[] { x1 + t * (x2 - x1), y1 + t * (y2 - y1) });
                }
            }
        }

        // 按 X 坐标排序并去重极近点
        pts.Sort((a, b) => a[0].CompareTo(b[0]));
        var clean = new List<double[]> { pts[0] };
        for (int i = 1; i < pts.Count; i++)
        {
            if (Math.Abs(pts[i][0] - clean[^1][0]) > 1e-4)
                clean.Add(pts[i]);
        }
        return clean.ToArray();
    }

    /// <summary>
    /// 超挖超填上下钳制：将有效计量高程严格限制在 [清表地面, 设计线] 之间
    /// </summary>
    private static double[][] ClampToDesignEnvelope(double[][] pts, double[][] ground, double[][] design)
    {
        double dMinX = design[0][0], dMaxX = design[^1][0];
        var res = new double[pts.Length][];

        for (int i = 0; i < pts.Length; i++)
        {
            double x = pts[i][0], y = pts[i][1];
            double yg = LL.FromXgetY(ground, x);

            // 设计范围外（坡脚外侧），高程严格贴合原地面，不允许计入填挖方
            if (x <= dMinX + 1e-4 || x >= dMaxX - 1e-4)
            {
                res[i] = new[] { x, yg };
                continue;
            }

double yd = LL.FromXgetY(design, x);
double clampedY;
if (yd >= yg)
{
// 填方段：不能高于设计标高(扣超填)，也不能低于原地面
clampedY = Math.Min(Math.Max(y, yg), yd);
}
else
{
// 挖方段：不能低于设计标高(扣超挖)，也不能高于原地面
clampedY = Math.Max(Math.Min(y, yg), yd);
}
res[i] = new[] { x, clampedY };
}
return res;
}
}