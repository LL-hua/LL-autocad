using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

public class DxfWriter
{
    private readonly StringBuilder _entities = new();
    private readonly Dictionary<string, int> _layers = new();

    public void AddLayer(string name, int color = 7) => _layers[name] = color;

    public void AddLine(double x1, double y1, double x2, double y2, string layer = "0")
    {
        _entities.AppendLine("0\nLINE\n8\n" + layer);
        _entities.AppendLine($"10\n{x1:0.###}\n20\n{y1:0.###}\n30\n0.0");
        _entities.AppendLine($"11\n{x2:0.###}\n21\n{y2:0.###}\n31\n0.0");
    }

    // align: 0=左下, 1=底居中, 2=右下, 4=正中心(水平+垂直居中)
    public void AddText(string text, double x, double y, double h, string layer = "0", double rotDeg = 0, int align = 0, double widthFactor = 0.65)
    {
        int hAlign = align == 1 || align == 4 ? 1 : (align == 2 ? 2 : 0);
        int vAlign = align == 4 ? 2 : 0;
        _entities.AppendLine("0\nTEXT\n8\n" + layer);
        _entities.AppendLine($"10\n{x:0.###}\n20\n{y:0.###}\n30\n0.0");
        _entities.AppendLine($"40\n{h:0.###}\n41\n{widthFactor:0.###}\n1\n{text}");
        if (Math.Abs(rotDeg) > 1e-6) _entities.AppendLine($"50\n{rotDeg:0.###}");
        if (hAlign != 0 || vAlign != 0)
        {
            _entities.AppendLine($"72\n{hAlign}\n73\n{vAlign}");
            _entities.AppendLine($"11\n{x:0.###}\n21\n{y:0.###}\n31\n0.0");
        }
    }


    public void AddPolyline(double[][] pts, string layer = "0", bool closed = false)
    {
        if (pts == null || pts.Length < 2) return;
        _entities.AppendLine("0\nPOLYLINE\n8\n" + layer + "\n66\n1");
        if (closed) _entities.AppendLine("70\n1");
        foreach (var p in pts)
            _entities.AppendLine($"0\nVERTEX\n8\n{layer}\n10\n{p[0]:0.###}\n20\n{p[1]:0.###}\n30\n0.0");
        _entities.AppendLine("0\nSEQEND\n8\n" + layer);
    }

    public void AddTable(double startX, double startY, string title, List<string[]> rows, double[] colWidths, double rowH, double textH, string layer = "0")
    {
        if (rows == null || rows.Count == 0) return;
        double totalW = 0;
        foreach (double w in colWidths) totalW += w;
        double titleH = rowH * 1.4;
        double totalH = titleH + rows.Count * rowH;

        // 外框与标题底线
        AddLine(startX, startY, startX + totalW, startY, layer);
        AddLine(startX, startY - titleH, startX + totalW, startY - titleH, layer);
        AddLine(startX, startY, startX, startY - totalH, layer);
        AddLine(startX + totalW, startY, startX + totalW, startY - totalH, layer);
        AddText(title, startX + totalW * 0.5, startY - titleH * 0.5, textH * 1.3, layer, 0, 4);

        // 竖向列分隔线
        double cx = startX;
        for (int c = 0; c < colWidths.Length - 1; c++)
        {
            cx += colWidths[c];
            AddLine(cx, startY - titleH, cx, startY - totalH, layer);
        }

        // 逐行横线与正中心文字
        for (int r = 0; r < rows.Count; r++)
        {
            double topY = startY - titleH - r * rowH;
            double botY = topY - rowH;
            AddLine(startX, botY, startX + totalW, botY, layer);
            double cellX = startX;
            for (int c = 0; c < colWidths.Length; c++)
            {
                string val = c < rows[r].Length ? rows[r][c] : "";
                AddText(val, cellX + colWidths[c] * 0.5, (topY + botY) * 0.5, textH, layer, 0, 4);
                cellX += colWidths[c];
            }
        }
    }

    public void Save(string path, string shxFont = "romans.shx", string bigFont = "gbcbig.shx", double widthFactor = 0.75)
    {
        var sb = new StringBuilder();
        sb.AppendLine("0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1009\n0\nENDSEC");
        sb.AppendLine("0\nSECTION\n2\nTABLES");
        sb.AppendLine($"0\nTABLE\n2\nSTYLE\n70\n1\n0\nSTYLE\n2\nSTANDARD\n70\n0\n40\n0.0\n41\n{widthFactor:0.##}\n50\n0.0\n71\n0\n42\n1.0\n3\n{shxFont}\n4\n{bigFont}\n0\nENDTAB");
        sb.AppendLine($"0\nTABLE\n2\nLAYER\n70\n{_layers.Count}");
        foreach (var kv in _layers)
            sb.AppendLine($"0\nLAYER\n2\n{kv.Key}\n70\n0\n62\n{kv.Value}\n6\nCONTINUOUS");
        sb.AppendLine("0\nENDTAB\n0\nENDSEC");
        sb.AppendLine("0\nSECTION\n2\nENTITIES");
        sb.Append(_entities);
        sb.AppendLine("0\nENDSEC\n0\nEOF");
        File.WriteAllText(path, sb.ToString(), Encoding.GetEncoding(936)); // GBK编码完美兼容CAD中文大字体
    }
}
