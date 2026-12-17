using System.Collections.Generic;

namespace LLAcad;

public interface IHdmCanvas
{
    bool IsCadSyntax { get; }
    double CurrentStation { get; set; }
    void EnsureLayer(string name, int aciColor, bool dashed = false);
    void BeginDocument(int totalPages, double frameW, double frameH, double frameGap, bool useFrame);
    void BeginPage(int pageIndex);
    void AddBookmark(string title, int pageIndex = -1);
    void AddLine(double x1, double y1, double x2, double y2, string layer);
    void AddPolyline(double[][] pts, string layer, bool closed = false);
    void AddText(string text, double x, double y, double height, string layer, double rotDeg = 0.0, int align = 0); (double minX, double minY, double maxX, double maxY) AddTextBox(string text, double x, double y, double height, string layer, double rotDeg = 0.0, int align = 0);
    void AddTable(double topLeftX, double topLeftY, string title, List<string[]> rows, double[] colWidths, double rowHeight, double textHeight, string layer);
    (double w, double h) MeasureText(string text, double height, double rotDeg);
    void SetLastEntityAnchor(double station, double centerX, double y0, double minX, double minY, double maxX, double maxY);
    void SaveOrFinish(string? outputPath);
}


