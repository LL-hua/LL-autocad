using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;

namespace hengduanmian;

internal static class LuJiYaoSuYinQing
{
    public static LuJiCheDaoJieGuoBao GetCrosectonXy(
        double muBiaoZhuangHao, double zhongZhuangGaoCheng,
        List<DuanMianShuJu> suoYouZuoData, List<DuanMianShuJu> suoYouYouData)
    {
        var jieGuoBao = new LuJiCheDaoJieGuoBao();

        if (suoYouZuoData != null && suoYouZuoData.Count > 0)
        {
            double stBefore = suoYouZuoData[0].ZhuangHao, stAfter = suoYouZuoData[^1].ZhuangHao;
            var dmBefore = suoYouZuoData[0]; var dmAfter = suoYouZuoData[^1];
            if (muBiaoZhuangHao <= stBefore) { dmAfter = dmBefore; stAfter = stBefore; }
            else if (muBiaoZhuangHao >= stAfter) { dmBefore = dmAfter; stBefore = stAfter; }
            else
            {
                for (int i = 1; i < suoYouZuoData.Count; i++)
                {
                    if (suoYouZuoData[i].ZhuangHao >= muBiaoZhuangHao)
                    {
                        stAfter = suoYouZuoData[i].ZhuangHao; dmAfter = suoYouZuoData[i];
                        stBefore = suoYouZuoData[i - 1].ZhuangHao; dmBefore = suoYouZuoData[i - 1];
                        break;
                    }
                }
            }
            double ratio = (stBefore == stAfter) ? 0 : (muBiaoZhuangHao - stBefore) / (stAfter - stBefore);
            double curZuoX = 0.0, curZuoY = zhongZhuangGaoCheng;
            var dianList = new List<double[]>(); var banKuaiList = new List<double[]>();
            for (int k = 0; k < dmBefore.BanKuaiJiHe.Count && k < dmAfter.BanKuaiJiHe.Count; k++)
            {
                double curWidth = dmBefore.BanKuaiJiHe[k][0] + ratio * (dmAfter.BanKuaiJiHe[k][0] - dmBefore.BanKuaiJiHe[k][0]);
                double curSlopePercent = dmBefore.BanKuaiJiHe[k][1] + ratio * (dmAfter.BanKuaiJiHe[k][1] - dmBefore.BanKuaiJiHe[k][1]);
                curZuoX -= curWidth; curZuoY += curWidth * (curSlopePercent / 100.0);
                dianList.Add(new double[] { curZuoX, curZuoY });
                banKuaiList.Add(new double[] { curWidth, curSlopePercent });
            }
            dianList.Reverse(); banKuaiList.Reverse();
            jieGuoBao.ZuoCeCheDaoJueDui = dianList.ToArray(); jieGuoBao.ZuoBanKuai = banKuaiList.ToArray();
        }

        if (suoYouYouData != null && suoYouYouData.Count > 0)
        {
            double stBefore = suoYouYouData[0].ZhuangHao, stAfter = suoYouYouData[^1].ZhuangHao;
            var dmBefore = suoYouYouData[0]; var dmAfter = suoYouYouData[^1];
            if (muBiaoZhuangHao <= stBefore) { dmAfter = dmBefore; stAfter = stBefore; }
            else if (muBiaoZhuangHao >= stAfter) { dmBefore = dmAfter; stBefore = stAfter; }
            else
            {
                for (int i = 1; i < suoYouYouData.Count; i++)
                {
                    if (suoYouYouData[i].ZhuangHao >= muBiaoZhuangHao)
                    {
                        stAfter = suoYouYouData[i].ZhuangHao; dmAfter = suoYouYouData[i];
                        stBefore = suoYouYouData[i - 1].ZhuangHao; dmBefore = suoYouYouData[i - 1];
                        break;
                    }
                }
            }
            double ratio = (stBefore == stAfter) ? 0 : (muBiaoZhuangHao - stBefore) / (stAfter - stBefore);
            double curYouX = 0.0, curYouY = zhongZhuangGaoCheng;
            var dianList = new List<double[]>(); var banKuaiList = new List<double[]>();
            for (int k = 0; k < dmBefore.BanKuaiJiHe.Count && k < dmAfter.BanKuaiJiHe.Count; k++)
            {
                double curWidth = dmBefore.BanKuaiJiHe[k][0] + ratio * (dmAfter.BanKuaiJiHe[k][0] - dmBefore.BanKuaiJiHe[k][0]);
                double curSlopePercent = dmBefore.BanKuaiJiHe[k][1] + ratio * (dmAfter.BanKuaiJiHe[k][1] - dmBefore.BanKuaiJiHe[k][1]);
                curYouX += curWidth; curYouY += curWidth * (curSlopePercent / 100.0);
                dianList.Add(new double[] { curYouX, curYouY });
                banKuaiList.Add(new double[] { curWidth, curSlopePercent });
            }
            jieGuoBao.YouCeCheDaoJueDui = dianList.ToArray(); jieGuoBao.YouBanKuai = banKuaiList.ToArray();
        }
        return jieGuoBao;
    }
}

internal static class BianPoYinQing
{
    public static BianPoDuanLuo? K2BianPo(List<BianPoDuanLuo> suoYouBianPo, double muBiaoZhuangHao)
        => suoYouBianPo.FirstOrDefault(d => muBiaoZhuangHao >= d.QiShiZhuangHao && muBiaoZhuangHao < d.JieShuZhuangHao);

    public static BianPoHouXuanBao GetAbsolute(BianPoDuanLuo? cfg, double zuoX, double zuoY, double youX, double youY)
    {
        var h = new BianPoHouXuanBao();
        if (cfg == null) return h;
        h.ZuoTianJueDui = Accumulate(cfg.ZuoTian, zuoX, zuoY, true);
        h.ZuoWaJueDui = Accumulate(cfg.ZuoWa, zuoX, zuoY, true);
        h.YouTianJueDui = Accumulate(cfg.YouTian, youX, youY, false);
        h.YouWaJueDui = Accumulate(cfg.YouWa, youX, youY, false);
        return h;
    }

    private static double[][] Accumulate(double[][] steps, double sx, double sy, bool rev)
    {
        if (steps == null || steps.Length == 0) return Array.Empty<double[]>();
        var res = new double[steps.Length][];
        double x = sx, y = sy;
        for (int i = 0; i < steps.Length; i++) { x += steps[i][0]; y += steps[i][1]; res[i] = new double[] { x, y }; }
        if (rev) Array.Reverse(res);
        return res;
    }
}

internal static class LumianSlopeManager
{
    public static double InterpolateCrossfall(double[][] records, double st)
    {
        if (records == null || records.Length == 0) return 0.0;
        int n = records.Length;
        if (n == 1 || st <= records[0][0]) return records[0][1];
        if (st >= records[^1][0]) return records[^1][1];
        int low = 0, high = n - 1;
        while (low <= high)
        {
            int mid = low + ((high - low) >>> 1);
            if (Math.Abs(records[mid][0] - st) < 0.00001) return records[mid][1];
            if (records[mid][0] < st) low = mid + 1; else high = mid - 1;
        }
        double s1 = records[high][0], v1 = records[high][1], s2 = records[low][0], v2 = records[low][1];
        return Math.Abs(s2 - s1) < 0.00001 ? v1 : v1 + (v2 - v1) * (st - s1) / (s2 - s1);
    }
}

internal static class LeftJiegoucengManager
{
    public static List<double[][]> ComputeCoordinates(double st, double[] cp, double cf, List<LeftJiegoucengConfig> cfgs, out double[][] subOut)
    {
        var polys = new List<double[][]>();
        var act = cfgs.Where(c => st >= c.StartStation && st <= c.EndStation).OrderBy(c => c.LayerIndex).ToList();
        if (act.Count == 0) { subOut = Array.Empty<double[]>(); return polys; }
        int cnt = act.Count; double k = -cf / 100.0;
        double[] tOX = new double[cnt], tOY = new double[cnt], bOX = new double[cnt], bOY = new double[cnt];
        double[] tIX = new double[cnt], tIY = new double[cnt], bIX = new double[cnt], bIY = new double[cnt];
        double cTIX = cp[0] + act[0].InnerStepWidth, cTIY = cp[1];
        double cTOX = cTIX + act[0].OuterStepWidth, cTOY = cTIY + (cTOX - cTIX) * k;
        for (int i = 0; i < cnt; i++)
        {
            var c = act[i];
            if (i > 0)
            {
                cTOX = bOX[i - 1] + c.OuterStepWidth; cTOY = bOY[i - 1] + (cTOX - bOX[i - 1]) * k;
                cTIX = bIX[i - 1] + c.InnerStepWidth; cTIY = bIY[i - 1] + (cTIX - bIX[i - 1]) * k;
            }
            tOX[i] = cTOX; tOY[i] = cTOY; tIX[i] = cTIX; tIY[i] = cTIY;
            double outN = Math.Abs(c.OuterSlope), dx = -(outN * c.Thickness) / (1.0 - outN * k);
            bOX[i] = cTOX + dx; bOY[i] = cTOY - c.Thickness + dx * k;
            bIX[i] = cTIX; bIY[i] = cTIY - c.Thickness;
            polys.Add(new double[][] { new[] { tOX[i], tOY[i] }, new[] { bOX[i], bOY[i] }, new[] { bIX[i], bIY[i] }, new[] { tIX[i], tIY[i] } });
        }
        var comb = new List<double[]>();
        for (int i = 0; i < cnt; i++) { comb.Add(new[] { tOX[i], tOY[i] }); comb.Add(new[] { bOX[i], bOY[i] }); }
        var inner = new List<double[]> { new[] { tIX[0], cp[1] } };
        for (int i = 0; i < cnt; i++) { inner.Add(new[] { tIX[i], tIY[i] }); inner.Add(new[] { bIX[i], bIY[i] }); }
        inner.Reverse(); comb.AddRange(inner); subOut = comb.ToArray();
        return polys;
    }
}

internal static class RightJiegoucengManager
{
    public static List<double[][]> ComputeCoordinates(double st, double[] cp, double cf, List<RightJiegoucengConfig> cfgs, out double[][] subOut)
    {
        var polys = new List<double[][]>();
        var act = cfgs.Where(c => st >= c.StartStation && st <= c.EndStation).OrderBy(c => c.LayerIndex).ToList();
        if (act.Count == 0) { subOut = Array.Empty<double[]>(); return polys; }
        int cnt = act.Count; double k = cf / 100.0;
        double[] tOX = new double[cnt], tOY = new double[cnt], bOX = new double[cnt], bOY = new double[cnt];
        double[] tIX = new double[cnt], tIY = new double[cnt], bIX = new double[cnt], bIY = new double[cnt];
        double cTIX = cp[0] + act[0].InnerStepWidth, cTIY = cp[1];
        double cTOX = cTIX + act[0].OuterStepWidth, cTOY = cTIY + (cTOX - cTIX) * k;
        for (int i = 0; i < cnt; i++)
        {
            var c = act[i];
            if (i > 0)
            {
                cTOX = bOX[i - 1] + c.OuterStepWidth; cTOY = bOY[i - 1] + (cTOX - bOX[i - 1]) * k;
                cTIX = bIX[i - 1] + c.InnerStepWidth; cTIY = bIY[i - 1] + (cTIX - bIX[i - 1]) * k;
            }
            tOX[i] = cTOX; tOY[i] = cTOY; tIX[i] = cTIX; tIY[i] = cTIY;
            double outN = Math.Abs(c.OuterSlope), dx = (outN * c.Thickness) / (1.0 + outN * k);
            bOX[i] = cTOX + dx; bOY[i] = cTOY - c.Thickness + dx * k;
            bIX[i] = cTIX; bIY[i] = cTIY - c.Thickness;
            polys.Add(new double[][] { new[] { tOX[i], tOY[i] }, new[] { bOX[i], bOY[i] }, new[] { bIX[i], bIY[i] }, new[] { tIX[i], tIY[i] } });
        }
        var comb = new List<double[]> { new[] { tIX[0], cp[1] } };
        for (int i = 0; i < cnt; i++) { comb.Add(new[] { tIX[i], tIY[i] }); comb.Add(new[] { bIX[i], bIY[i] }); }
        var outer = new List<double[]>();
        for (int i = 0; i < cnt; i++) { outer.Add(new[] { tOX[i], tOY[i] }); outer.Add(new[] { bOX[i], bOY[i] }); }
        outer.Reverse(); comb.AddRange(outer); subOut = comb.ToArray();
        return polys;
    }
}

public class SectionCalculator
{
    public double[][] Mesh { get; }
    public double[][] Pqx { get; }
    public double[][] Sqx { get; }
    public List<DuanMianShuJu> LeftWidths { get; }
    public List<DuanMianShuJu> RightWidths { get; }
    public List<BianPoDuanLuo> SlopeData { get; }
    public double[][] LeftCrossfalls { get; }
    public double[][] RightCrossfalls { get; }
    public List<LeftJiegoucengConfig> LeftStructures { get; }
    public List<RightJiegoucengConfig> RightStructures { get; }
    public double ClearDepth { get; }

    public SectionCalculator(
        double[][] mesh, double[][] pqx, double[][] sqx,
        List<DuanMianShuJu> leftWidths, List<DuanMianShuJu> rightWidths,
        List<BianPoDuanLuo> slopeData, double[][] leftCrossfalls, double[][] rightCrossfalls,
        List<LeftJiegoucengConfig> leftStructures, List<RightJiegoucengConfig> rightStructures, double clearDepth)
    {
        Mesh = mesh; Pqx = pqx; Sqx = sqx; LeftWidths = leftWidths; RightWidths = rightWidths;
        SlopeData = slopeData; LeftCrossfalls = leftCrossfalls; RightCrossfalls = rightCrossfalls;
        LeftStructures = leftStructures; RightStructures = rightStructures; ClearDepth = clearDepth;
    }

    public ComputeResult Compute(double station)
    {
        double centerY = LL.hua_H(Sqx, station);
        var dao = LuJiYaoSuYinQing.GetCrosectonXy(station, centerY, LeftWidths, RightWidths);
        double[][] zuoDian = dao.ZuoCeCheDaoJueDui, youDian = dao.YouCeCheDaoJueDui;
        if (zuoDian == null || zuoDian.Length == 0 || youDian == null || youDian.Length == 0)
            return Err("路基宽度数据缺失");

        double lOuterX = zuoDian[0][0], lOuterY = zuoDian[0][1];
        double rOuterX = youDian[^1][0], rOuterY = youDian[^1][1];

        double[][] ground = LL.GetMatchedBZ(Mesh, station, 3.0);
        if (ground == null || ground.Length == 0) return Err("地面线为空");

        double[][] cleared = LL.hua_OffsetPolyline(ground, ClearDepth);
        var bpCfg = BianPoYinQing.K2BianPo(SlopeData, station);
        if (bpCfg == null) return Err("边坡段落为空");

        var cand = BianPoYinQing.GetAbsolute(bpCfg, lOuterX, lOuterY, rOuterX, rOuterY);
        double[][] finalLeft = (lOuterY > LL.FromXgetY(ground, lOuterX)) ? cand.ZuoTianJueDui : cand.ZuoWaJueDui;
        double[][] finalRight = (rOuterY > LL.FromXgetY(ground, rOuterX)) ? cand.YouTianJueDui : cand.YouWaJueDui;

        var rawDesign = new List<double[]>();
        if (finalLeft != null) foreach (var p in finalLeft) rawDesign.Add(new[] { p[0], p[1] });
        foreach (var p in zuoDian) rawDesign.Add(new[] { p[0], p[1] });
        rawDesign.Add(new[] { 0.0, centerY });
        foreach (var p in youDian) rawDesign.Add(new[] { p[0], p[1] });
        if (finalRight != null) foreach (var p in finalRight) rawDesign.Add(new[] { p[0], p[1] });
        double[][] designTop = rawDesign.ToArray();

        double lCf = LumianSlopeManager.InterpolateCrossfall(LeftCrossfalls, station);
        var lPolys = LeftJiegoucengManager.ComputeCoordinates(station, new[] { 0.0, centerY }, lCf, LeftStructures, out double[][] lSub);
        if (lPolys.Count == 0) return Err("左幅结构层段落为空");
        lPolys = LeftJiegoucengManager.ComputeCoordinates(station, new[] { 0.0, LL.FromXgetY(designTop, lSub[^1][0]) }, lCf, LeftStructures, out lSub);

        double rCf = LumianSlopeManager.InterpolateCrossfall(RightCrossfalls, station);
        var rPolys = RightJiegoucengManager.ComputeCoordinates(station, new[] { 0.0, centerY }, rCf, RightStructures, out double[][] rSub);
        if (rPolys.Count == 0) return Err("右幅结构层段落为空");
        rPolys = RightJiegoucengManager.ComputeCoordinates(station, new[] { 0.0, LL.FromXgetY(designTop, rSub[0][0]) }, rCf, RightStructures, out rSub);

        double lOutAnc = lSub.Length > 0 ? lSub[0][0] : lOuterX;
        double rOutAnc = rSub.Length > 0 ? rSub[^1][0] : rOuterX;

        var dList = new List<double[]>();
        AddOuterPart(rawDesign, dList, lOutAnc, -1);
        foreach (var p in lSub) dList.Add(new[] { p[0], p[1] });
        foreach (var p in rawDesign) if (p[0] >= lSub[^1][0] && p[0] <= rSub[0][0]) dList.Add(p);
        foreach (var p in rSub) dList.Add(new[] { p[0], p[1] });
        AddOuterPart(rawDesign, dList, rOutAnc, 1);

        double[] res = LL.hua_CutAndFillArea(cleared, dList.ToArray(), 8);
        double fill = Math.Abs(res[0]), cut = Math.Abs(res[1]), minX = res[2], maxX = res[3], minY = res[4];
        double clearArea = LL.hua_PolygonArea(LL.BuildClearPolygon(ground, cleared, minX, maxX));

        int count = (int)res[6];
        if (count == 0) return Err("设计线与地面线无有效交点");

        double[][] finalDesign = new double[count][];
        int idx = 7;
        for (int i = 0; i < count; i++) finalDesign[i] = new[] { res[idx++], res[idx++] };

        var layerTexts = new List<string>();
        var layerPolys = new List<double[][]>();
        var temp = cleared.Where(c => c[0] >= minX && c[0] <= maxX).Select(c => new[] { c[0], c[1] }).ToList();
        double[][] cleared1 = new double[temp.Count + 2][];
        cleared1[0] = new[] { finalDesign[0][0], finalDesign[0][1] };
        for (int i = 0; i < temp.Count; i++) cleared1[i + 1] = temp[i];
        cleared1[^1] = new[] { finalDesign[^1][0], finalDesign[^1][1] };

        for (int i = 0; i < lPolys.Count; i++)
        {
            double area = Math.Abs(LL.hua_PolygonArea(lPolys[i]));
            string name = (i < LeftStructures.Count && !string.IsNullOrEmpty(LeftStructures[i].LayerName)) ? LeftStructures[i].LayerName : $"L_Lay{i + 1}";
            layerTexts.Add($"L:{name}:{area:F3}"); layerPolys.Add(lPolys[i]);
        }
        for (int i = 0; i < rPolys.Count; i++)
        {
            double area = Math.Abs(LL.hua_PolygonArea(rPolys[i]));
            string name = (i < RightStructures.Count && !string.IsNullOrEmpty(RightStructures[i].LayerName)) ? RightStructures[i].LayerName : $"R_Lay{i + 1}";
            layerTexts.Add($"R:{name}:{area:F3}"); layerPolys.Add(rPolys[i]);
        }

        double lToeX = finalDesign[0][0], lToeY = finalDesign[0][1], rToeX = finalDesign[^1][0], rToeY = finalDesign[^1][1];
        var lTrim = new List<double[]> { new[] { lToeX, lToeY } };
        if (finalLeft != null) foreach (var p in finalLeft) if (p[0] >= lToeX) lTrim.Add(new[] { p[0], p[1] });
        lTrim.Add(new[] { lOuterX, lOuterY });

        var rTrim = new List<double[]> { new[] { rOuterX, rOuterY } };
        if (finalRight != null) foreach (var p in finalRight) if (p[0] <= rToeX) rTrim.Add(new[] { p[0], p[1] });
        rTrim.Add(new[] { rToeX, rToeY });

        double maxY = res[5];
        foreach (var line in new[] { ground, cleared1, finalDesign })
        {
            if (line == null) continue;
            foreach (var pt in line)
            {
                if (pt.Length < 2) continue;
                if (pt[0] < minX) minX = pt[0];
                if (pt[0] > maxX) maxX = pt[0];
                if (pt[1] < minY) minY = pt[1];
                if (pt[1] > maxY) maxY = pt[1];
            }
        }

        return new ComputeResult
        {
            Success = true,
            Result = new SectionResult
            {
                Station = station, CenterY = centerY,
                LOuter = new[] { lOuterX, lOuterY }, ROuter = new[] { rOuterX, rOuterY },
                LToe = new[] { lToeX, lToeY }, RToe = new[] { rToeX, rToeY },
                Ground = ground, Cleared = cleared1, Design = finalDesign,
                LeftSubgrade = lSub, RightSubgrade = rSub, Layers = layerPolys,
                LeftSlabs = dao.ZuoBanKuai, RightSlabs = dao.YouBanKuai,
                LeftSlopeRaw = finalLeft ?? Array.Empty<double[]>(), LeftSlopeTrimmed = lTrim.ToArray(),
                RightSlopeRaw = finalRight ?? Array.Empty<double[]>(), RightSlopeTrimmed = rTrim.ToArray(),
                FillArea = fill, CutArea = cut, ClearArea = clearArea,
                LayerAreas = layerTexts, Bounds = new[] { minX, minY, maxX, maxY }
            }
        };
    }

    private static void AddOuterPart(List<double[]> raw, List<double[]> design, double anchor, int side)
    {
        for (int i = 0; i < raw.Count; i++)
        {
            double[] p = raw[i];
            if (side < 0 ? p[0] <= anchor : p[0] >= anchor) design.Add(p);
            if (i > 0)
            {
                double[] prev = raw[i - 1];
                if ((side < 0 && prev[0] < anchor && p[0] > anchor) || (side > 0 && prev[0] > anchor && p[0] < anchor))
                    design.Add(new[] { anchor, prev[1] + (p[1] - prev[1]) * (anchor - prev[0]) / (p[0] - prev[0]) });
            }
        }
    }

    private static ComputeResult Err(string msg) => new() { Success = false, ErrorMessage = msg };
}
