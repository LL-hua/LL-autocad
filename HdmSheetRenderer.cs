using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using hengduanmian;

namespace LLAcad;

public static class HdmSheetRenderer
{
    private static readonly int[] PeriodColors = { 2, 6, 3, 4, 30, 210 };

    public static void Render(IHdmCanvas canvas, List<(double k, ComputeResult res)> items, HdmPlotConfig cfg, string calcTitle, CancellationToken token = default, Action<int, int>? onProgress = null)
    {
        const string L_GRID = "HDM_网格", L_GTICK = "HDM_网格标尺", L_GROUND = "HDM_原地面线";
        const string L_CLEAR = "HDM_清表线", L_ROAD = "HDM_设计路面线", L_SLOPE = "HDM_设计边坡线";
        const string L_LAYER = "HDM_路面结构层", L_CENTER = "HDM_中桩中心线", L_SLOPE_T = "HDM_标注_横坡";
        const string L_RATIO_T = "HDM_标注_边坡坡比", L_BAND = "HDM_资料栏", L_T_AREA = "HDM_标注_桩号面积";
        const string L_T_INPL = "HDM_标注_原位高程", L_FRAME = "HDM_图框", L_CALC = "HDM_土方计算书";

        canvas.EnsureLayer(L_GRID, 252); canvas.EnsureLayer(L_GTICK, 9); canvas.EnsureLayer(L_GROUND, 8);
        canvas.EnsureLayer(L_CLEAR, 6); canvas.EnsureLayer(L_ROAD, 3); canvas.EnsureLayer(L_SLOPE, 4);
        canvas.EnsureLayer(L_LAYER, 5); canvas.EnsureLayer(L_CENTER, 1); canvas.EnsureLayer(L_SLOPE_T, 92);
        canvas.EnsureLayer(L_RATIO_T, 140); canvas.EnsureLayer(L_BAND, 7); canvas.EnsureLayer(L_T_AREA, 2);
        canvas.EnsureLayer(L_T_INPL, 3); canvas.EnsureLayer(L_FRAME, 7); canvas.EnsureLayer(L_CALC, 7);

        var validResults = items.Where(x => x.res.Success && x.res.Result != null).Select(x => x.res.Result!).ToList();

        var allPeriods = validResults
            .SelectMany(r => r.InterimPeriods)
            .GroupBy(p => p.PeriodIndex)
            .OrderBy(g => g.Key)
            .Select(g => g.First())
            .ToList();

        foreach (var p in allPeriods)
        {
            int col = PeriodColors[(p.PeriodIndex - 1) % PeriodColors.Length];
            string effLayer = $"HDM_计量_{p.PeriodIndex:D2}_{p.PeriodName}";
            string rawLayer = $"HDM_实测_{p.PeriodIndex:D2}_{p.PeriodName}";
            canvas.EnsureLayer(effLayer, col, dashed: false);
            canvas.EnsureLayer(rawLayer, col, dashed: true);
        }

        double titleH = cfg.ModelTitleTextHeight, detailH = cfg.ModelDetailTextHeight;
        double pad2mm = 2.0 * (cfg.ScaleDenominator / 1000.0);
        double wf = Math.Max(0.4, Math.Min(1.5, cfg.TextWidthFactor)); double hText = detailH * 0.9; double maxElev = validResults.Count > 0 ? validResults.Max(r => Math.Max(Math.Abs(r.Bounds[1]), Math.Abs(r.Bounds[3]))) : 999.0; int elevChars = $"{maxElev:F3}".Length + 1; double vertElevH = Math.Max(4.0 * hText, elevChars * hText * wf * 0.72);
        double bandRowH = vertElevH + pad2mm * 2.0;
        double maxHeaderW = (detailH * 0.9) * 1.2 + pad2mm * 2.0;

        int bandRows = cfg.StyleMode == AnnotationStyleMode.DataBandBottom
            ? (cfg.ShowBandDesign ? 1 : 0) + (cfg.ShowBandDesignWidth ? 1 : 0) + (cfg.ShowBandGround ? 1 : 0) + (cfg.ShowBandOffset ? 1 : 0) : 0;
        double bandTotalH = bandRows * bandRowH;

        int maxInterimCount = Math.Max(cfg.InterimSurveyFiles?.Count ?? 0, validResults.Count > 0 ? validResults.Max(r => r.InterimPeriods.Count) : 0);
        int extraTextLines = 0;
        if (cfg.ShowStationAndArea && maxInterimCount > 0)
        {
            extraTextLines = cfg.InterimLabelStyle == InterimLabelMode.DetailedAllPeriods
                ? maxInterimCount + 1
                : 1;
        }
        double subLineStep = detailH * 1.45;
        double titleBlockH = cfg.ShowStationAndArea
            ? (pad2mm * 2.0 + titleH * 0.85 + extraTextLines * subLineStep)
            : 0.0;

        bool useFrame = cfg.FrameMode != FrameLayoutMode.Continuous;
        var (frameW, frameH) = cfg.GetFrameModelSize();
        double margin = useFrame ? Math.Max(2.0, frameH * 0.05) : 0.0;

        double maxSecWidth = validResults.Count > 0 ? validResults.Max(r => r.Bounds[2] - r.Bounds[0]) + maxHeaderW + 4.0 : 26.0;
        int colsPerPage = (useFrame && cfg.MultiColumnInFrame)
            ? Math.Max(1, (int)Math.Floor((frameW - margin * 2 + cfg.FrameGapMeters * 0.5) / (maxSecWidth + cfg.FrameGapMeters * 0.5)))
            : 1;
        double colPitch = maxSecWidth + cfg.FrameGapMeters * 0.5;

        var slots = new List<(int idx, int page, int col, double topOffset, double blockH)>();
        int curPage = 1, curCol = 0;
        double curY = 0.0, availColH = useFrame ? (frameH - margin * 2) : double.MaxValue;

        for (int i = 0; i < items.Count; i++)
        {
            var cr = items[i].res;
            if (!cr.Success || cr.Result == null) continue;
            double boxH = Math.Max(1.0, cr.Result.Bounds[3] - cr.Result.Bounds[1]);
            double blkH = boxH + bandTotalH + titleBlockH + detailH * 2.0;
            if (useFrame && curY > 0 && (curY + blkH > availColH))
            {
                curCol++; curY = 0.0;
                if (curCol >= colsPerPage) { curCol = 0; curPage++; }
            }
            slots.Add((i, curPage, curCol, curY, blkH));
            curY += blkH + cfg.VerticalGapMeters;
        }

        int totalPages = slots.Count > 0 ? slots.Max(s => s.page) : 0;
        double maxRightGlobalX = useFrame ? (totalPages * frameW + Math.Max(0, totalPages - 1) * cfg.FrameGapMeters) : maxSecWidth;
        canvas.BeginDocument(totalPages, frameW, frameH, cfg.FrameGapMeters, useFrame);

        if (useFrame)
        {
            for (int pIdx = 1; pIdx <= totalPages; pIdx++)
            {
                canvas.BeginPage(pIdx);
                double fx = (pIdx - 1) * (frameW + cfg.FrameGapMeters);
                double x0 = fx, y0 = 0.0, x1 = fx + frameW, y1 = -frameH, m2 = margin * 0.45;
                canvas.AddPolyline(new[] { new[] { x0, y0 }, new[] { x1, y0 }, new[] { x1, y1 }, new[] { x0, y1 } }, L_FRAME, true);
                canvas.AddPolyline(new[] { new[] { x0 + m2, y0 - m2 }, new[] { x1 - m2, y0 - m2 }, new[] { x1 - m2, y1 + m2 }, new[] { x0 + m2, y1 + m2 } }, L_FRAME, true);
                canvas.AddText($"第 {pIdx} 页 / 共 {totalPages} 页", x1 - m2 - titleH * 1.2, y1 + m2 + titleH * 0.4, titleH * 0.8, L_FRAME, 0, 2);
            }
        }
        var calcRecords = new List<(double k, double fill, double cut, double clear)>();
        for (int i = 0; i < items.Count; i++)
            calcRecords.Add((items[i].k, items[i].res.Result?.FillArea ?? 0, items[i].res.Result?.CutArea ?? 0, items[i].res.Result?.ClearArea ?? 0));

        string unitStr = canvas.IsCadSyntax ? cfg.AreaUnit.Replace("㎡", "m%%178").Replace("²", "%%178") : cfg.AreaUnit;
        int done = 0;

        foreach (var slot in slots)
        {
            if (token.IsCancellationRequested) return;
            canvas.BeginPage(slot.page);
            var (st, cr) = items[slot.idx];
            canvas.CurrentStation = st;
            var r = cr.Result!;
            string kStr = LL.hua_Num2K(st);
            canvas.AddBookmark(kStr, slot.page);
            double minX = r.Bounds[0], minY = r.Bounds[1], maxX = r.Bounds[2], maxY = r.Bounds[3];

            double centerX = 0.0, currentTopY = -slot.topOffset;
            if (useFrame)
            {
                double fx = (slot.page - 1) * (frameW + cfg.FrameGapMeters);
                int colsOnThisPage = slots.Where(s => s.page == slot.page).Max(s => s.col) + 1;
                double totalUsedW = (colsOnThisPage - 1) * colPitch;
                centerX = fx + frameW * 0.5 - totalUsedW * 0.5 + maxHeaderW * 0.35 + slot.col * colPitch;
                if (cfg.BottomToTop)
                {
                    double colUsedH = slots.Where(s => s.page == slot.page && s.col == slot.col).Max(s => s.topOffset + s.blockH);
                    currentTopY = -frameH + margin + Math.Max(0, (availColH - colUsedH) * 0.5) + slot.topOffset + slot.blockH;
                }
                else currentTopY = -margin - slot.topOffset;
            }
            else if (cfg.BottomToTop) currentTopY = slot.topOffset + slot.blockH;

            double topAnchorY = currentTopY - detailH * 1.6;
            double y0Base = topAnchorY - maxY;
            double MapX(double x) => centerX + x;
            double MapY(double y) => y0Base + y;
            double[][] MapPts(double[][] pts) => pts.Select(pt => new[] { MapX(pt[0]), MapY(pt[1]) }).ToArray();

            var roadTop = HdmGeometryHelper.BuildTrueRoadTop(r);
            var designXs = HdmGeometryHelper.GetDesignFeatureXs(r, roadTop, detailH * 1.35);
            var groundXs = HdmGeometryHelper.GetGroundSampleXs(r, designXs, cfg, detailH * 1.35);
            double splitX = Math.Min(minX - 1.0, Math.Min(designXs.First(), groundXs.First()) - detailH * 0.8);
            double rightX = Math.Max(maxX + 1.0, Math.Max(designXs.Last(), groundXs.Last()) + detailH * 1.5);
            double leftBoxX = MapX(splitX) - maxHeaderW, splitGlobalX = MapX(splitX), rightBoxX = MapX(rightX);

            double gridBotWorldY = minY;
            if (cfg.DrawGrid)
            {
                double gxStep = Math.Max(0.5, cfg.GridStepX), gyStep = Math.Max(0.5, cfg.GridStepY);
                double gMinX = Math.Floor(splitX / gxStep) * gxStep, gMaxX = Math.Ceiling(rightX / gxStep) * gxStep;
                double gMinY = Math.Floor((minY - 0.5) / gyStep) * gyStep, gMaxY = Math.Ceiling((maxY + 0.5) / gyStep) * gyStep;
                gridBotWorldY = gMinY;
                for (double gx = gMinX; gx <= gMaxX + 1e-6; gx += gxStep)
                {
                    canvas.AddLine(MapX(gx), MapY(gMinY), MapX(gx), MapY(gMaxY), L_GRID);
                    if (cfg.DrawGridTicks && gx > gMinX + gxStep * 0.4) canvas.AddText($"{gx:F0}", MapX(gx), MapY(gMaxY) + detailH * 0.35, detailH * 0.75, L_GTICK, 0, 1);
                }
                for (double gy = gMinY; gy <= gMaxY + 1e-6; gy += gyStep)
                {
                    canvas.AddLine(MapX(gMinX), MapY(gy), MapX(gMaxX), MapY(gy), L_GRID);
                    if (cfg.DrawGridTicks) canvas.AddText($"{gy:F1}", MapX(gMinX) - detailH * 0.35, MapY(gy), detailH * 0.75, L_GTICK, 0, 2);
                }
            }

            canvas.AddPolyline(MapPts(r.Ground), L_GROUND);
            canvas.AddPolyline(MapPts(r.Cleared), L_CLEAR);
            canvas.AddPolyline(MapPts(roadTop), L_ROAD);
            canvas.AddPolyline(MapPts(r.LeftSlopeTrimmed), L_SLOPE);
            canvas.AddPolyline(MapPts(r.RightSlopeTrimmed), L_SLOPE);
            foreach (var poly in r.Layers) canvas.AddPolyline(MapPts(poly), L_LAYER, true);

            foreach (var p in r.InterimPeriods)
            {
                string effLayer = $"HDM_计量_{p.PeriodIndex:D2}_{p.PeriodName}";
                string rawLayer = $"HDM_实测_{p.PeriodIndex:D2}_{p.PeriodName}";
                if (p.RawPoints.Length >= 2) canvas.AddPolyline(MapPts(p.RawPoints), rawLayer);
                if (p.EffectivePoints.Length >= 2) canvas.AddPolyline(MapPts(p.EffectivePoints), effLayer);
            }

            double cTopY = MapY(maxY) + detailH * 0.8, cBotY = MapY(Math.Min(minY, gridBotWorldY)) - detailH * 0.8;
            canvas.AddLine(MapX(0), cTopY, MapX(0), cBotY, L_CENTER);
            canvas.SetLastEntityAnchor(st, centerX, y0Base, leftBoxX - 3.0, currentTopY - slot.blockH - 3.0, rightBoxX + 3.0, currentTopY + 3.0);

            if (cfg.ShowCrossSlope)
                foreach (var (mx, my, sp, ang) in HdmGeometryHelper.GetRoadSlabSlopes(r))
                    canvas.AddText($"{sp:F1}%", MapX(mx), MapY(my) + detailH * 0.45, detailH * 0.85, L_SLOPE_T, ang * 180.0 / Math.PI, 1);

            if (cfg.ShowSlopeRatio)
            {
                void AddRatio(double[][] sPts)
                {
                    for (int k = 0; k < sPts.Length - 1; k++)
                    {
                        double dx = sPts[k + 1][0] - sPts[k][0], dy = sPts[k + 1][1] - sPts[k][1];
                        if (Math.Sqrt(dx * dx + dy * dy) < 0.6 || Math.Abs(dy) < 0.15) continue;
                        double m = Math.Abs(dx / dy); if (m > 8.0) continue;
                        double ang = Math.Atan2(dy, dx); if (ang > Math.PI * 0.5) ang -= Math.PI; if (ang < -Math.PI * 0.5) ang += Math.PI;
                        string mStr = Math.Abs(m - Math.Round(m, 1)) < 0.02 ? $"{m:F1}" : $"{m:F2}";
                        canvas.AddText($"1:{mStr}", MapX((sPts[k][0] + sPts[k + 1][0]) * 0.5), MapY((sPts[k][1] + sPts[k + 1][1]) * 0.5) + detailH * 0.55, detailH * 0.85, L_RATIO_T, ang * 180.0 / Math.PI, 1);
                    }
                }
                AddRatio(r.LeftSlopeTrimmed); AddRatio(r.RightSlopeTrimmed);
            }

            double bandTopY = cBotY - detailH * 0.3, bandBotY = bandTopY - bandTotalH;
            double rotDeg = cfg.ElevOrientation == ElevationTextOrientation.Vertical ? 90.0 : 0.0;
            if (bandRows > 0)
            {
                for (int rowIdx = 0; rowIdx <= bandRows; rowIdx++) canvas.AddLine(leftBoxX, bandTopY - rowIdx * bandRowH, rightBoxX, bandTopY - rowIdx * bandRowH, L_BAND);
                canvas.AddLine(leftBoxX, bandTopY, leftBoxX, bandBotY, L_BAND);
                canvas.AddLine(splitGlobalX, bandTopY, splitGlobalX, bandBotY, L_BAND);
                canvas.AddLine(rightBoxX, bandTopY, rightBoxX, bandBotY, L_BAND);
                int rowCursor = 0; double headCx = (leftBoxX + splitGlobalX) * 0.5;
                if (cfg.ShowBandDesign) { canvas.AddText(cfg.BandDesignHeader, headCx, bandTopY - (rowCursor + 0.5) * bandRowH, detailH * 0.9, L_BAND, 90.0, 4); foreach (double fx in designXs) { double de = LL.FromXgetY(roadTop, fx); if (!double.IsNaN(de)) canvas.AddText($"{de:F3}", MapX(fx), bandTopY - (rowCursor + 0.5) * bandRowH, detailH * 0.9, L_BAND, rotDeg, 4); } rowCursor++; }
                if (cfg.ShowBandDesignWidth) { canvas.AddText(cfg.BandWidthHeader, headCx, bandTopY - (rowCursor + 0.5) * bandRowH, detailH * 0.9, L_BAND, 90.0, 4); foreach (double fx in designXs) canvas.AddText($"{fx:F2}", MapX(fx), bandTopY - (rowCursor + 0.5) * bandRowH, detailH * 0.9, L_BAND, rotDeg, 4); rowCursor++; }
                if (cfg.ShowBandGround) { canvas.AddText(cfg.BandGroundHeader, headCx, bandTopY - (rowCursor + 0.5) * bandRowH, detailH * 0.9, L_BAND, 90.0, 4); foreach (double fx in groundXs) { double ge = LL.FromXgetY(r.Ground, fx); if (!double.IsNaN(ge)) canvas.AddText($"{ge:F3}", MapX(fx), bandTopY - (rowCursor + 0.5) * bandRowH, detailH * 0.9, L_BAND, rotDeg, 4); } rowCursor++; }
                if (cfg.ShowBandOffset) { canvas.AddText(cfg.BandOffsetHeader, headCx, bandTopY - (rowCursor + 0.5) * bandRowH, detailH * 0.9, L_BAND, 90.0, 4); foreach (double fx in groundXs) canvas.AddText($"{fx:F2}", MapX(fx), bandTopY - (rowCursor + 0.5) * bandRowH, detailH * 0.9, L_BAND, rotDeg, 4); }
            }
            else
            {
                foreach (double fx in designXs) { double de = LL.FromXgetY(roadTop, fx); if (!double.IsNaN(de)) canvas.AddText($"{de:F3}", MapX(fx), MapY(de) + detailH * 0.4, detailH * 0.85, L_T_INPL, 90, 0); }
                foreach (double fx in groundXs) { double ge = LL.FromXgetY(r.Ground, fx); if (!double.IsNaN(ge)) canvas.AddText($"{ge:F3}", MapX(fx), MapY(ge) - detailH * 0.4, detailH * 0.85, L_T_INPL, 90, 2); }
            }

            if (cfg.ShowStationAndArea)
            {
                string FmtP(string p) => string.IsNullOrEmpty(p) ? "" : (p.EndsWith("=") || p.EndsWith(":") || p.EndsWith("：") ? p : p + ":");
                double titleY = bandBotY - pad2mm - titleH * 0.75;
                string titleStr = $"{kStr} {FmtP(cfg.FillPrefix)}{r.FillArea:F3}{unitStr} {FmtP(cfg.CutPrefix)}{r.CutArea:F3}{unitStr} {FmtP(cfg.ClearPrefix)}{r.ClearArea:F3}{unitStr}";
                canvas.AddText(titleStr, MapX(0), titleY, titleH * 0.88, L_T_AREA, 0, 1);

                if (r.InterimPeriods.Count > 0)
                {
                    double curTextY = titleY - subLineStep;
                    if (cfg.InterimLabelStyle == InterimLabelMode.DetailedAllPeriods)
                    {
                        foreach (var p in r.InterimPeriods)
                        {

string pLine = $"[{p.PeriodName}] 本期: 填={p.PeriodFillArea:F3}{unitStr} 挖={p.PeriodCutArea:F3}{unitStr}";
canvas.AddText(pLine, MapX(0), curTextY, detailH * 0.88, L_T_AREA, 0, 1);
curTextY -= subLineStep;
}
var last = r.InterimPeriods[r.InterimPeriods.Count - 1];
double fPct = r.FillArea > 1e-4 ? Math.Min(100.0, last.CumFillArea / r.FillArea * 100.0) : 100.0;
double cPct = r.CutArea > 1e-4 ? Math.Min(100.0, last.CumCutArea / r.CutArea * 100.0) : 100.0;
string cumLine = $"[累计计量] 填={last.CumFillArea:F3}{unitStr}({fPct:F1}%) 挖={last.CumCutArea:F3}{unitStr}({cPct:F1}%)";
canvas.AddText(cumLine, MapX(0), curTextY, detailH * 0.88, L_T_AREA, 0, 1);
}
else
{
var last = r.InterimPeriods[r.InterimPeriods.Count - 1];
double fPct = r.FillArea > 1e-4 ? Math.Min(100.0, last.CumFillArea / r.FillArea * 100.0) : 100.0;
double cPct = r.CutArea > 1e-4 ? Math.Min(100.0, last.CumCutArea / r.CutArea * 100.0) : 100.0;
string compactLine = $"本期({last.PeriodName}): 填={last.PeriodFillArea:F3} 挖={last.PeriodCutArea:F3} | 累计: 填={last.CumFillArea:F3}({fPct:F1}%) 挖={last.CumCutArea:F3}({cPct:F1}%)";
canvas.AddText(compactLine, MapX(0), curTextY, detailH * 0.88, L_T_AREA, 0, 1);
}
}
}
done++; onProgress?.Invoke(done, slots.Count);
}
if (cfg.DrawCalcSheet && calcRecords.Count > 0)
{
var rows = new List<string[]> { new[] { "序号", "桩号", "填方面积", "挖方面积", "清表面积", "间距(m)", "填方体积", "挖方体积", "清表体积" } };
double totDist = 0, totFill = 0, totCut = 0, totClear = 0;
for (int i = 0; i < calcRecords.Count; i++)
{
var rec = calcRecords[i];
if (i == 0) rows.Add(new[] { "1", LL.hua_Num2K(rec.k), $"{rec.fill:F3}", $"{rec.cut:F3}", $"{rec.clear:F3}", "-", "0.000", "0.000", "0.000" });
else
{
double dist = rec.k - calcRecords[i - 1].k;
double vF = (rec.fill + calcRecords[i - 1].fill) * 0.5 * dist, vC = (rec.cut + calcRecords[i - 1].cut) * 0.5 * dist, vCl = (rec.clear + calcRecords[i - 1].clear) * 0.5 * dist;
totDist += dist; totFill += vF; totCut += vC; totClear += vCl;
rows.Add(new[] { (i + 1).ToString(), LL.hua_Num2K(rec.k), $"{rec.fill:F3}", $"{rec.cut:F3}", $"{rec.clear:F3}", $"{dist:F3}", $"{vF:F3}", $"{vC:F3}", $"{vCl:F3}" });
}
}
rows.Add(new[] { "合计", "-", "-", "-", "-", $"{totDist:F3}", $"{totFill:F3}", $"{totCut:F3}", $"{totClear:F3}" });
double[] colW = { detailH * 4.5, detailH * 9.5, detailH * 7.5, detailH * 7.5, detailH * 7.5, detailH * 6.5, detailH * 8.5, detailH * 8.5, detailH * 8.5 };
canvas.AddTable(maxRightGlobalX + cfg.FrameGapMeters * 1.5, 0.0, calcTitle, rows, colW, detailH * 2.6, detailH, L_CALC);
}
}
public static void RunExport(IHdmCanvas canvas, List<(double k, ComputeResult res)> items, HdmPlotConfig cfg, string calcTitle, string? outPath = null)
{
Render(canvas, items, cfg, calcTitle);
canvas.SaveOrFinish(outPath);
}
}
