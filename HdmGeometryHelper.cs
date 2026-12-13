using System;
using System.Collections.Generic;
using System.Linq;
using hengduanmian;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace LLAcad;

public static class HdmGeometryHelper
{
    public static double[][] BuildTrueRoadTop(SectionResult r)
    {
        var pts = new List<double[]>();
        double lx = 0.0, ly = r.CenterY;
        var leftPts = new List<double[]>();
        if (r.LeftSlabs != null)
        {
            for (int i = r.LeftSlabs.Length - 1; i >= 0; i--)
            {
                double w = r.LeftSlabs[i][0];
                double slopePct = r.LeftSlabs[i][1];
                lx -= w;
                ly += w * (slopePct / 100.0);
                leftPts.Add(new[] { lx, ly });
            }
            leftPts.Reverse();
            pts.AddRange(leftPts);
        }
        pts.Add(new[] { 0.0, r.CenterY });
        double rx = 0.0, ry = r.CenterY;
        if (r.RightSlabs != null)
        {
            for (int i = 0; i < r.RightSlabs.Length; i++)
            {
                double w = r.RightSlabs[i][0];
                double slopePct = r.RightSlabs[i][1];
                rx += w;
                ry += w * (slopePct / 100.0);
                pts.Add(new[] { rx, ry });
            }
        }
        return pts.ToArray();
    }

    public static List<(double midX, double midY, double slopePct, double angleRad)> GetRoadSlabSlopes(SectionResult r)
    {
        var list = new List<(double, double, double, double)>();
        double lx = 0.0, ly = r.CenterY;
        if (r.LeftSlabs != null)
        {
            for (int i = r.LeftSlabs.Length - 1; i >= 0; i--)
            {
                double w = r.LeftSlabs[i][0];
                double slopePct = r.LeftSlabs[i][1];
                double nx = lx - w, ny = ly + w * (slopePct / 100.0);
                if (w >= 0.8)
                {
                    double ang = Math.Atan2(ly - ny, lx - nx);
                    list.Add(((lx + nx) * 0.5, (ly + ny) * 0.5, slopePct, ang));
                }
                lx = nx; ly = ny;
            }
        }
        double rx = 0.0, ry = r.CenterY;
        if (r.RightSlabs != null)
        {
            for (int i = 0; i < r.RightSlabs.Length; i++)
            {
                double w = r.RightSlabs[i][0];
                double slopePct = r.RightSlabs[i][1];
                double nx = rx + w, ny = ry + w * (slopePct / 100.0);
                if (w >= 0.8)
                {
                    double ang = Math.Atan2(ny - ry, nx - rx);
                    list.Add(((rx + nx) * 0.5, (ry + ny) * 0.5, slopePct, ang));
                }
                rx = nx; ry = ny;
            }
        }
        return list;
    }

    public static List<double> GetDesignFeatureXs(SectionResult r, double[][] roadTop, double minGap)
    {
        var raw = new List<double> { 0.0 };
        foreach (var p in roadTop) raw.Add(p[0]);
        foreach (var p in r.LeftSlopeTrimmed) raw.Add(p[0]);
        foreach (var p in r.RightSlopeTrimmed) raw.Add(p[0]);
        if (r.LToe.Length >= 2) raw.Add(r.LToe[0]);
        if (r.RToe.Length >= 2) raw.Add(r.RToe[0]);

        raw.Sort();
        var filtered = new List<double>();
        foreach (double x in raw)
        {
            if (filtered.Count == 0 || Math.Abs(x - filtered[^1]) >= minGap) filtered.Add(x);
            else if (Math.Abs(x) < 1e-4) filtered[^1] = 0.0;
        }
        return filtered;
    }

    public static List<double> GetGroundSampleXs(SectionResult r, List<double> designXs, HdmPlotConfig cfg, double minGap)
    {
        if (cfg.GroundSampleMode == GroundBandSampleMode.MatchDesignPoints)
            return designXs;

        var raw = new List<double> { 0.0 };
        double minX = r.Bounds[0], maxX = r.Bounds[2];
        if (cfg.GroundSampleMode == GroundBandSampleMode.EqualInterval)
        {
            double step = Math.Max(0.5, cfg.GroundEqualStepMeters);
            for (double x = -step; x >= minX - 1e-4; x -= step) raw.Add(x);
            for (double x = step; x <= maxX + 1e-4; x += step) raw.Add(x);
        }
        else
        {
            foreach (var gp in r.Ground)
                if (gp[0] >= minX - 0.5 && gp[0] <= maxX + 0.5) raw.Add(gp[0]);
        }

        raw.Sort();
        var filtered = new List<double>();
        foreach (double x in raw)
        {
            if (filtered.Count == 0 || Math.Abs(x - filtered[^1]) >= minGap) filtered.Add(x);
            else if (Math.Abs(x) < 1e-4) filtered[^1] = 0.0;
        }
        return filtered;
    }
}

public class HdmPreviewPanel : Panel
{
    public ComputeResult? CurrentResult { get; set; }
    public HdmPlotConfig Config { get; set; } = new();
    public bool DarkBackground { get; set; } = true;

    private float _zoom = 1.0f;
    private PointF _pan = PointF.Empty;
    private bool _dragging = false;
    private Point _lastMouse;
    private string _hoverCoordText = "";
    private double _lastScalePx = 1.0, _lastCenterWorldX = 0.0, _lastCenterWorldY = 0.0;

    public HdmPreviewPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        Cursor = Cursors.Hand;

        MouseWheel += (s, e) =>
        {
            float factor = e.Delta > 0 ? 1.18f : 0.85f;
            _zoom = Math.Max(0.2f, Math.Min(15.0f, _zoom * factor));
            Invalidate();
        };
        MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) { _dragging = true; _lastMouse = e.Location; } };
        MouseUp += (s, e) => { _dragging = false; };
        MouseMove += OnPanelMouseMove;
        DoubleClick += (s, e) => ResetView();
    }

    public void ResetView()
    {
        _zoom = 1.0f;
        _pan = PointF.Empty;
        Invalidate();
    }

    private void OnPanelMouseMove(object? sender, MouseEventArgs e)
    {
        if (_dragging)
        {
            _pan.X += e.X - _lastMouse.X;
            _pan.Y += e.Y - _lastMouse.Y;
            _lastMouse = e.Location;
            Invalidate();
            return;
        }
        if (_lastScalePx > 1e-6 && CurrentResult?.Result != null)
        {
            double wx = _lastCenterWorldX + (e.X - Width * 0.5 - _pan.X) / _lastScalePx;
            double wy = _lastCenterWorldY - (e.Y - Height * 0.5 - _pan.Y) / _lastScalePx;
            _hoverCoordText = $"偏距: {wx:F2}m   高程: {wy:F3}m";
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        Color bg = DarkBackground ? Color.FromArgb(24, 28, 34) : Color.White;
        Color fg = DarkBackground ? Color.Gainsboro : Color.Black;
        g.Clear(bg);

        if (CurrentResult == null || !CurrentResult.Success || CurrentResult.Result == null)
        {
            using var f = new Font("Microsoft YaHei UI", 10F);
            using var br = new SolidBrush(Color.OrangeRed);
            g.DrawString(CurrentResult?.ErrorMessage ?? "暂无断面数据", f, br, 20, 20);
            return;
        }

        var r = CurrentResult.Result;
        var roadTop = HdmGeometryHelper.BuildTrueRoadTop(r);
        double minX = r.Bounds[0], minY = r.Bounds[1], maxX = r.Bounds[2], maxY = r.Bounds[3];
        foreach (var p in roadTop) { minX = Math.Min(minX, p[0]); maxX = Math.Max(maxX, p[0]); minY = Math.Min(minY, p[1]); maxY = Math.Max(maxY, p[1]); }

        double detailH = Config.ModelDetailTextHeight, titleH = Config.ModelTitleTextHeight;
        int bandRows = Config.StyleMode == AnnotationStyleMode.DataBandBottom
            ? (Config.ShowBandDesign ? 1 : 0) + (Config.ShowBandDesignWidth ? 1 : 0) + (Config.ShowBandGround ? 1 : 0) + (Config.ShowBandOffset ? 1 : 0) : 0;
        double wf0 = Math.Max(0.4, Math.Min(1.5, Config.TextWidthFactor));
        double estRowH = Math.Max(detailH * 5.8, detailH * 10.5 * wf0 + detailH * 1.8);
        double extraBot = bandRows * estRowH + titleH * 2.5 + 1.5;

        double worldW = Math.Max(6.0, (maxX - minX) + 6.0);
        double worldH = Math.Max(4.0, (maxY - minY) + extraBot + 2.5);
        _lastCenterWorldX = (minX + maxX) * 0.5;
        _lastCenterWorldY = (maxY + (minY - extraBot)) * 0.5;

        double baseScale = Math.Min((Width - 40) / worldW, (Height - 50) / worldH);
        _lastScalePx = baseScale * _zoom;

        PointF ToPx(double wx, double wy) => new(
            (float)(Width * 0.5 + _pan.X + (wx - _lastCenterWorldX) * _lastScalePx),
            (float)(Height * 0.5 + _pan.Y - (wy - _lastCenterWorldY) * _lastScalePx));

        float pxTitleH = Math.Max(7f, (float)(titleH * _lastScalePx));
        float pxDetailH = Math.Max(6f, (float)(detailH * _lastScalePx));
        using var fontTitle = new Font("Microsoft YaHei UI", pxTitleH * 0.72f, FontStyle.Bold);
        using var fontDetail = new Font("Microsoft YaHei UI", pxDetailH * 0.72f);

        double gxStep = Math.Max(0.5, Config.GridStepX), gyStep = Math.Max(0.5, Config.GridStepY);
        double gMinX = Math.Floor((minX - 1.0) / gxStep) * gxStep, gMaxX = Math.Ceiling((maxX + 1.0) / gxStep) * gxStep;
        double gMinY = Math.Floor((minY - 0.5) / gyStep) * gyStep, gMaxY = Math.Ceiling((maxY + 0.5) / gyStep) * gyStep;
        if (Config.DrawGrid)
        {
            using var penGrid = new Pen(DarkBackground ? Color.FromArgb(48, 54, 64) : Color.FromArgb(228, 232, 238), 1f);
            using var brTick = new SolidBrush(Color.Gray);
            for (double gx = gMinX; gx <= gMaxX + 1e-6; gx += gxStep)
            {
                g.DrawLine(penGrid, ToPx(gx, gMinY), ToPx(gx, gMaxY));
                if (Config.DrawGridTicks && Math.Abs(gx) > 1e-4)
                    g.DrawString($"{gx:F0}", fontDetail, brTick, ToPx(gx, gMaxY).X - 8, ToPx(gx, gMaxY).Y - pxDetailH);
            }
            for (double gy = gMinY; gy <= gMaxY + 1e-6; gy += gyStep)
            {
                g.DrawLine(penGrid, ToPx(gMinX, gy), ToPx(gMaxX, gy));
                if (Config.DrawGridTicks)
                    g.DrawString($"{gy:F1}", fontDetail, brTick, ToPx(gMinX, gy).X - 34, ToPx(gMinX, gy).Y - 6);
            }
        }
        void DrawPoly(double[][] pts, Pen pen, bool closed = false)
        {
            if (pts == null || pts.Length < 2) return;
            var arr = pts.Select(p => ToPx(p[0], p[1])).ToArray();
            if (closed) g.DrawPolygon(pen, arr); else g.DrawLines(pen, arr);
        }
        using (var pGround = new Pen(Color.FromArgb(150, 155, 165), 1.5f)) DrawPoly(r.Ground, pGround);
        using (var pClear = new Pen(Color.Magenta, 1.3f) { DashStyle = DashStyle.Dash }) DrawPoly(r.Cleared, pClear);
        using (var pRoad = new Pen(Color.LimeGreen, 2.2f)) DrawPoly(roadTop, pRoad);
        using (var pSlope = new Pen(Color.Cyan, 1.8f)) { DrawPoly(r.LeftSlopeTrimmed, pSlope); DrawPoly(r.RightSlopeTrimmed, pSlope); }
        using (var pLayer = new Pen(Color.DodgerBlue, 1.2f)) foreach (var poly in r.Layers) DrawPoly(poly, pLayer, true);
        using (var pCenter = new Pen(Color.Red, 1.3f)) g.DrawLine(pCenter, ToPx(0, maxY + 0.5), ToPx(0, minY - 0.5));
        void DrawAngledLabel(string txt, Brush br, double wx, double wy, double angRad)
        {
            var pt = ToPx(wx, wy);
            float deg = (float)(-angRad * 180.0 / Math.PI);
            if (deg > 90f) deg -= 180f;
            if (deg < -90f) deg += 180f;
            var st = g.Save();
            g.TranslateTransform(pt.X, pt.Y);
            g.RotateTransform(deg);
            var sz = g.MeasureString(txt, fontDetail);
            g.DrawString(txt, fontDetail, br, -sz.Width * 0.5f, -sz.Height - 2f);
            g.Restore(st);
        }
        if (Config.ShowCrossSlope)
        {
            using var brSlope = new SolidBrush(Color.LightGreen);
            foreach (var (mx, my, sp, ang) in HdmGeometryHelper.GetRoadSlabSlopes(r))
                DrawAngledLabel($"{sp:F1}%", brSlope, mx, my, ang);
        }
        if (Config.ShowSlopeRatio)
        {
            using var brRatio = new SolidBrush(Color.DeepSkyBlue);
            void DrawRatios(double[][] sPts)
            {
                for (int i = 0; i < sPts.Length - 1; i++)
                {
                    double dx = sPts[i + 1][0] - sPts[i][0], dy = sPts[i + 1][1] - sPts[i][1];
                    if (Math.Sqrt(dx * dx + dy * dy) < 0.6 || Math.Abs(dy) < 0.15) continue;
                    double m = Math.Abs(dx / dy);
                    if (m > 8.0) continue;
                    string mStr = Math.Abs(m - Math.Round(m, 1)) < 0.02 ? $"{m:F1}" : $"{m:F2}";
                    DrawAngledLabel($"1:{mStr}", brRatio, (sPts[i][0] + sPts[i + 1][0]) * 0.5, (sPts[i][1] + sPts[i + 1][1]) * 0.5, Math.Atan2(dy, dx));
                }
            }
            DrawRatios(r.LeftSlopeTrimmed);
            DrawRatios(r.RightSlopeTrimmed);
        }
        double botY = (Config.DrawGrid ? Math.Min(minY, gMinY) : minY) - detailH * 0.8;
        if (Config.StyleMode == AnnotationStyleMode.DataBandBottom && bandRows > 0)
        {
            double minGap = detailH * 1.35;
            var designXs = HdmGeometryHelper.GetDesignFeatureXs(r, roadTop, minGap);
            var groundXs = HdmGeometryHelper.GetGroundSampleXs(r, designXs, Config, minGap);
            double wf = Math.Max(0.4, Math.Min(1.5, Config.TextWidthFactor));
            string[] headers = { Config.BandDesignHeader, Config.BandWidthHeader, Config.BandGroundHeader, Config.BandOffsetHeader };
            double maxHeadW = headers.Max(h => h.Sum(ch => ch > 127 ? 1.05 : 0.6)) * detailH * wf + detailH * 1.4;
            double headSplitX = Math.Min(gMinX, Math.Min(designXs.First(), groundXs.First()) - detailH * 0.8);
            double leftX = headSplitX - Math.Max(detailH * 4.5, maxHeadW);
            double rightX = Math.Max(gMaxX, Math.Max(designXs.Last(), groundXs.Last()) + detailH * 1.2);
            double rowH = Math.Max(detailH * 5.8, detailH * 10.5 * wf + detailH * 1.8);
            double bandTop = botY - detailH * 0.2;
            botY = bandTop - bandRows * rowH;
            using var penBand = new Pen(fg, 1.1f);
            using var brBand = new SolidBrush(fg);
            for (int i = 0; i <= bandRows; i++) g.DrawLine(penBand, ToPx(leftX, bandTop - i * rowH), ToPx(rightX, bandTop - i * rowH));
            g.DrawLine(penBand, ToPx(leftX, bandTop), ToPx(leftX, botY));
            g.DrawLine(penBand, ToPx(headSplitX, bandTop), ToPx(headSplitX, botY));
            g.DrawLine(penBand, ToPx(rightX, bandTop), ToPx(rightX, botY));
            void DrawVertText(string txt, double wx, double wy)
            {
                var p = ToPx(wx, wy);
                var st = g.Save();
                g.TranslateTransform(p.X, p.Y);
                g.RotateTransform(-90f);
                var sz = g.MeasureString(txt, fontDetail);
                g.DrawString(txt, fontDetail, brBand, -sz.Width * 0.5f, -sz.Height * 0.5f);
                g.Restore(st);
            }
            void DrawHorizText(string txt, double wx, double wy)
            {
                var p = ToPx(wx, wy);
                var sz = g.MeasureString(txt, fontDetail);
                g.DrawString(txt, fontDetail, brBand, p.X - sz.Width * 0.5f, p.Y - sz.Height * 0.5f);
            }
            int rIdx = 0;
            double hMidX = (leftX + headSplitX) * 0.5;
            if (Config.ShowBandDesign)
            {
                DrawHorizText(Config.BandDesignHeader, hMidX, bandTop - (rIdx + 0.5) * rowH);
                foreach (double x in designXs)
                {
                    double dy = LL.FromXgetY(roadTop, x);
                    if (double.IsNaN(dy)) dy = LL.FromXgetY(r.Design, x);
                    if (!double.IsNaN(dy)) DrawVertText($"{dy:F3}", x, bandTop - (rIdx + 0.5) * rowH);
                }
                rIdx++;
            }
            if (Config.ShowBandDesignWidth)
            {
                DrawHorizText(Config.BandWidthHeader, hMidX, bandTop - (rIdx + 0.5) * rowH);
                foreach (double x in designXs)
                    DrawVertText($"{x:F2}", x, bandTop - (rIdx + 0.5) * rowH);
                rIdx++;
            }

            if (Config.ShowBandGround)
            {
                DrawHorizText(Config.BandGroundHeader, hMidX, bandTop - (rIdx + 0.5) * rowH);
                foreach (double x in groundXs)
                {
                    double gy = LL.FromXgetY(r.Ground, x);
                    if (!double.IsNaN(gy)) DrawVertText($"{gy:F3}", x, bandTop - (rIdx + 0.5) * rowH);
                }
                rIdx++;
            }
            if (Config.ShowBandOffset)
            {
                DrawHorizText(Config.BandOffsetHeader, hMidX, bandTop - (rIdx + 0.5) * rowH);
                var offXs = Config.ShowBandGround ? groundXs : designXs;
                foreach (double x in offXs) DrawVertText($"{x:F2}", x, bandTop - (rIdx + 0.5) * rowH);
            }
        }
        else
        {
            using var brIn = new SolidBrush(Color.LightGreen);
            double gElev = LL.FromXgetY(r.Ground, 0.0);
            if (Config.ShowBandDesign) g.DrawString($"设:{r.CenterY:F3}", fontDetail, brIn, ToPx(0, r.CenterY).X - 20, ToPx(0, r.CenterY).Y - pxDetailH * 1.4f);
            if (Config.ShowBandGround && !double.IsNaN(gElev)) g.DrawString($"地:{gElev:F3}", fontDetail, brIn, ToPx(0, gElev).X - 20, ToPx(0, gElev).Y + 4);
        }
        if (Config.ShowStationAndArea)
        {
            var parts = new List<string> { LL.hua_Num2K(r.Station) };

            if (!string.IsNullOrEmpty(Config.FillPrefix)) parts.Add($"{Config.FillPrefix}{r.FillArea:F3}{Config.AreaUnit}");
            if (!string.IsNullOrEmpty(Config.CutPrefix)) parts.Add($"{Config.CutPrefix}{r.CutArea:F3}{Config.AreaUnit}");
            if (!string.IsNullOrEmpty(Config.ClearPrefix)) parts.Add($"{Config.ClearPrefix}{r.ClearArea:F3}{Config.AreaUnit}");
            using var brArea = new SolidBrush(DarkBackground ? Color.Gold : Color.DarkBlue);
            string titleLine = string.Join("  ", parts);
            var sz = g.MeasureString(titleLine, fontTitle);
            var pt = ToPx(0, botY - titleH * 1.1);
            g.DrawString(titleLine, fontTitle, brArea, pt.X - sz.Width * 0.5f, pt.Y);
        }
        using var brHud = new SolidBrush(DarkBackground ? Color.Silver : Color.DimGray);
        using var fHud = new Font("Microsoft YaHei UI", 8.5F);
        g.DrawString("滚轮缩放 | 左键拖拽 | 双击复位", fHud, brHud, 10, 8);
        if (!string.IsNullOrEmpty(_hoverCoordText))
            g.DrawString(_hoverCoordText, fHud, brHud, Width - 185, 8);
    }
}
