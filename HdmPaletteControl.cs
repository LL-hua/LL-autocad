using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.Windows;
using hengduanmian;

namespace LLAcad;

public sealed class HdmPaletteControl : UserControl
{
    private static PaletteSet? _ps;
    private HdmPlotConfig _cfg = HdmPlotConfig.Load();
    private ProjectData? _proj;

    private readonly TextBox _txtPath = new() { ReadOnly = true };
    private readonly ComboBox _cmbRoad = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _txtStartK = new();
    private readonly TextBox _txtEndK = new();
    private readonly TextBox _txtShx = new();
    private readonly TextBox _txtBig = new();
    private readonly NumericUpDown _numWidthFactor = new() { DecimalPlaces = 2, Minimum = 0.2M, Maximum = 2.0M, Increment = 0.05M };
    private readonly NumericUpDown _numScale = new() { DecimalPlaces = 0, Minimum = 50, Maximum = 2000, Increment = 50 };
    private readonly NumericUpDown _numTitleH = new() { DecimalPlaces = 1, Minimum = 1.0M, Maximum = 20.0M, Increment = 0.5M };
    private readonly NumericUpDown _numDetailH = new() { DecimalPlaces = 1, Minimum = 1.0M, Maximum = 15.0M, Increment = 0.2M };
    private readonly NumericUpDown _numGridX = new() { DecimalPlaces = 1, Minimum = 0.5M, Maximum = 20.0M, Increment = 0.5M };
    private readonly NumericUpDown _numGridY = new() { DecimalPlaces = 1, Minimum = 0.2M, Maximum = 10.0M, Increment = 0.2M };
    private readonly NumericUpDown _numGapY = new() { DecimalPlaces = 1, Minimum = 0.5M, Maximum = 50.0M, Increment = 0.5M };
    private readonly NumericUpDown _numGapFrame = new() { DecimalPlaces = 1, Minimum = 1.0M, Maximum = 200.0M, Increment = 2.0M };
    private readonly ComboBox _cmbFrame = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _cmbElevDir = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _cmbSample = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox _chkGrid = new() { Text = "绘制背景网格", AutoSize = true };
    private readonly CheckBox _chkTicks = new() { Text = "网格刻度标尺", AutoSize = true };
    private readonly CheckBox _chkSlope = new() { Text = "标注边坡坡率", AutoSize = true };
    private readonly CheckBox _chkCross = new() { Text = "标注路面横坡", AutoSize = true };
    private readonly CheckBox _chkLayers = new() { Text = "标注结构层面积", AutoSize = true };
    private readonly CheckBox _chkMultiCol = new() { Text = "图框内多列排布", AutoSize = true };
    private readonly Label _lblStatus = new() { AutoSize = false, Height = 36, ForeColor = Color.DarkBlue };

    [CommandMethod("LL_HDM", CommandFlags.Modal | CommandFlags.Session)]
    public static void ShowHdmPalette()
    {
        if (_ps == null)
        {
            _ps = new PaletteSet("LL-autocad 横断面出图", new Guid("8F91D2C4-4A7B-49E1-9C3D-123456789ABC"))
            {
                Style = PaletteSetStyles.ShowAutoHideButton | PaletteSetStyles.ShowCloseButton | PaletteSetStyles.Snappable,
                MinimumSize = new Size(310, 520)
            };
            _ps.Add("横断面参数", new HdmPaletteControl());
        }
        _ps.Visible = true;
    }

    public HdmPaletteControl()
    {
        AutoScroll = true;
        Padding = new Padding(8);
        Font = new Font("Microsoft YaHei UI", 9F);

        var root = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42F));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58F));


if (doc == null) return;
try
{
SaveUiToConfig();
string road = _cmbRoad.SelectedItem?.ToString() ?? "主线";
var calc = _proj.GetCalculatorForRoad(road);
double k1 = double.TryParse(_txtStartK.Text, out double v1) ? v1 : double.MinValue;
double k2 = double.TryParse(_txtEndK.Text, out double v2) ? v2 : double.MaxValue;
var results = _proj.Stations()
.Where(k => k >= k1 - 1e-4 && k <= k2 + 1e-4)
.Select(k => calc.CalculateSection(k))
.ToList();
if (results.Count == 0) { _lblStatus.Text = "指定桩号范围内没有断面数据！"; return; }
_lblStatus.Text = $"正在绘制 {results.Count} 个横断面...";
System.Windows.Forms.Application.DoEvents();
using (var canvas = new AcadHdmCanvas(doc, _cfg))
{
HdmSheetRenderer.RenderAll(canvas, results, _cfg);
}
doc.SendStringToExecute("_ZOOM _E ", true, false, false);
_lblStatus.Text = $"绘制完成！共生成 {results.Count} 个横断面（{road}）。";
}
catch (System.Exception ex)
{
_lblStatus.Text = "绘制出错: " + ex.Message;
}
}
}
