using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace LLAcad;

public interface IHdmCanvas
{
    bool IsCadSyntax { get; }
    void EnsureLayer(string name, int aciColor);
    void BeginDocument(int totalPages, double frameW, double frameH, double frameGap, bool useFrame);
    void BeginPage(int pageIndex);
    void AddBookmark(string title, int pageIndex = -1);
    void AddLine(double x1, double y1, double x2, double y2, string layer);
    void AddPolyline(double[][] pts, string layer, bool closed = false);
    void AddText(string text, double x, double y, double height, string layer, double rotDeg = 0.0, int align = 0);
    void AddTable(double topLeftX, double topLeftY, string title, List<string[]> rows, double[] colWidths, double rowHeight, double textHeight, string layer);
    (double w, double h) MeasureText(string text, double height, double rotDeg);
    void SaveOrFinish(string? outputPath);
}

public class DxfCanvas : IHdmCanvas
{
    private readonly DxfWriter _dxf = new();
    public bool IsCadSyntax => true;
    public void EnsureLayer(string name, int aciColor) => _dxf.AddLayer(name, aciColor);
    public void BeginDocument(int totalPages, double frameW, double frameH, double frameGap, bool useFrame) { }
    public void BeginPage(int pageIndex) { }
    public void AddBookmark(string title, int pageIndex = -1) { }
    public void AddLine(double x1, double y1, double x2, double y2, string layer) => _dxf.AddLine(x1, y1, x2, y2, layer);
    public void AddPolyline(double[][] pts, string layer, bool closed = false) => _dxf.AddPolyline(pts, layer, closed);
    public void AddText(string text, double x, double y, double height, string layer, double rotDeg = 0.0, int align = 0) => _dxf.AddText(text, x, y, height, layer, rotDeg, align);
    public void AddTable(double topLeftX, double topLeftY, string title, List<string[]> rows, double[] colWidths, double rowHeight, double textHeight, string layer) => _dxf.AddTable(topLeftX, topLeftY, title, rows, colWidths, rowHeight, textHeight, layer);
    public (double w, double h) MeasureText(string text, double height, double rotDeg) => Math.Abs(rotDeg) > 45 ? (height, text.Length * height * 0.65) : (text.Length * height * 0.65, height);
    public void SaveOrFinish(string? outputPath) { if (!string.IsNullOrEmpty(outputPath)) _dxf.Save(outputPath); }
}

public class SvgCanvas : IHdmCanvas
{
    private readonly StringBuilder _sb = new();
    private readonly Dictionary<string, string> _colors = new();
    private double _minX = 1e9, _minY = 1e9, _maxX = -1e9, _maxY = -1e9;
    public bool IsCadSyntax => false;

    private static string AciToHex(int aci) => aci switch
    {
        1 => "#E53935", 2 => "#D97706", 3 => "#16A34A", 4 => "#0891B2",
        5 => "#2563EB", 6 => "#C026D3", 8 => "#6B7280", 9 => "#9CA3AF",
        92 => "#0D9488", 140 => "#4F46E5", 252 => "#E5E7EB", _ => "#111827"
    };
    private void Track(double x, double y) { if (x < _minX) _minX = x; if (x > _maxX) _maxX = x; if (y < _minY) _minY = y; if (y > _maxY) _maxY = y; }
    private static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    public void EnsureLayer(string name, int aciColor) => _colors[name] = AciToHex(aciColor);
    public void BeginDocument(int totalPages, double frameW, double frameH, double frameGap, bool useFrame) { }
    public void BeginPage(int pageIndex) { }
    public void AddBookmark(string title, int pageIndex = -1) { }

    public void AddLine(double x1, double y1, double x2, double y2, string layer)
    {
        Track(x1, y1); Track(x2, y2);
        string c = _colors.GetValueOrDefault(layer, "#111827");
        _sb.AppendLine($"<line x1=\"{x1:F3}\" y1=\"{-y1:F3}\" x2=\"{x2:F3}\" y2=\"{-y2:F3}\" stroke=\"{c}\" stroke-width=\"0.06\" />");
    }

    public void AddPolyline(double[][] pts, string layer, bool closed = false)
    {
        if (pts.Length < 2) return;
        foreach (var p in pts) Track(p[0], p[1]);
        string c = _colors.GetValueOrDefault(layer, "#111827");
        string pStr = string.Join(" ", pts.Select(p => $"{p[0]:F3},{-p[1]:F3}"));
        _sb.AppendLine(closed
            ? $"<polygon points=\"{pStr}\" fill=\"none\" stroke=\"{c}\" stroke-width=\"0.08\" />"
            : $"<polyline points=\"{pStr}\" fill=\"none\" stroke=\"{c}\" stroke-width=\"0.08\" />");
    }

    public void AddText(string text, double x, double y, double height, string layer, double rotDeg = 0.0, int align = 0)
    {
        Track(x, y);
        string c = _colors.GetValueOrDefault(layer, "#111827");
        string anchor = (align == 1 || align == 4) ? "middle" : (align == 2 ? "end" : "start");
        string tr = Math.Abs(rotDeg) > 1e-4 ? $" transform=\"rotate({-rotDeg:F1} {x:F3} {-y:F3})\"" : "";
        _sb.AppendLine($"<text x=\"{x:F3}\" y=\"{-y:F3}\" font-size=\"{height:F3}\" fill=\"{c}\" text-anchor=\"{anchor}\" font-family=\"sans-serif\"{tr}>{Esc(text)}</text>");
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

    public (double w, double h) MeasureText(string text, double height, double rotDeg) => Math.Abs(rotDeg) > 45 ? (height, text.Length * height * 0.65) : (text.Length * height * 0.65, height);

    public void SaveOrFinish(string? outputPath)
    {
        if (string.IsNullOrEmpty(outputPath)) return;
        if (_minX > _maxX) { _minX = 0; _maxX = 100; _minY = -100; _maxY = 0; }
        double pad = 2.0, vx = _minX - pad, vy = -_maxY - pad, vw = (_maxX - _minX) + pad * 2, vh = (_maxY - _minY) + pad * 2;
        if (outputPath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
        {
            File.WriteAllText(outputPath, $"<svg xmlns=\"http://w3.org\" viewBox=\"{vx:F2} {vy:F2} {vw:F2} {vh:F2}\" style=\"background:#ffffff\">\n{_sb}</svg>\n", new UTF8Encoding(false));
            return;
        }
        File.WriteAllText(outputPath, $"<svg xmlns=\"http://w3.org\" viewBox=\"{vx:F2} {vy:F2} {vw:F2} {vh:F2}\" style=\"background:#ffffff\">\n{_sb}</svg>\n", new UTF8Encoding(false));
    }
}
