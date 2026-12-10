using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.Windows;
using hengduanmian;

namespace LLAcad;

public sealed class HdmPaletteControl : UserControl
{
    private static PaletteSet? _ps;
    private readonly HdmPlotConfig _cfg = HdmPlotConfig.Load();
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

    // 新增：中间计量收方管理控件
    private readonly ListBox _lstInterimFiles = new() { Height = 68, IntegralHeight = false };
    private readonly List<string> _interimPaths = new();
    private readonly ComboBox _cmbInterimLabel = new() { DropDownStyle = ComboBoxStyle.DropDownList };

    private readonly CheckBox _chkGrid = new() { Text = "绘制背景网格", AutoSize = true };
    private readonly CheckBox _chkTicks = new() { Text = "网格刻度标尺", AutoSize = true };
    private readonly CheckBox _chkSlope = new() { Text = "标注边坡坡率", AutoSize = true };
    private readonly CheckBox _chkCross = new() { Text = "标注路面横坡", AutoSize = true };
    private readonly CheckBox _chkLayers = new() { Text = "标注结构层面积", AutoSize = true };
    private readonly CheckBox _chkMultiCol = new() { Text = "图框内多列排布", AutoSize = true };
    private readonly Label _lblStatus = new() { AutoSize = false, Height = 38, ForeColor = Color.DarkBlue };

    [CommandMethod("LL_HDM", CommandFlags.Modal | CommandFlags.Session)]
    public static void ShowHdmPalette()
    {
        if (_ps == null)
        {
            _ps = new PaletteSet("LL-autocad 横断面出图", new Guid("8F91D2C4-4A7B-49E1-9C3D-123456789ABC"))
            {
                Style = PaletteSetStyles.ShowAutoHideButton | PaletteSetStyles.ShowCloseButton | PaletteSetStyles.Snappable,
                MinimumSize = new Size(320, 560)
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

        void AddRow(string label, Control ctrl)
        {
            int r = root.RowCount++;
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 4, 4) }, 0, r);
            ctrl.Dock = DockStyle.Fill;
            ctrl.Margin = new Padding(0, 3, 0, 3);
            root.Controls.Add(ctrl, 1, r);
        }

        var btnPick = new Button { Text = "选择 .xlsx 项目文件...", Height = 28 };
        btnPick.Click += (_, _) => PickExcelFile();
        root.RowCount++;
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(btnPick, 0, 0);
        root.SetColumnSpan(btnPick, 2);

        AddRow("当前文件:", _txtPath);
        AddRow("选择路线:", _cmbRoad);
        AddRow("起始桩号:", _txtStartK);
        AddRow("结束桩号:", _txtEndK);

        // 中间计量收方区
        var grpInterim = new GroupBox { Text = "中间计量收方 (.txt 按期顺序)", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        var interimLayout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4 };
        interimLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
        interimLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
        interimLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
        interimLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));

        _lstInterimFiles.Dock = DockStyle.Fill;
        interimLayout.RowCount++;
        interimLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        interimLayout.Controls.Add(_lstInterimFiles, 0, 0);
        interimLayout.SetColumnSpan(_lstInterimFiles, 4);

        var btnAddInterim = new Button { Text = "+添加", Height = 24, Dock = DockStyle.Fill };
        var btnUpInterim = new Button { Text = "上移", Height = 24, Dock = DockStyle.Fill };
        var btnDownInterim = new Button { Text = "下移", Height = 24, Dock = DockStyle.Fill };
        var btnClearInterim = new Button { Text = "清空", Height = 24, Dock = DockStyle.Fill };

        btnAddInterim.Click += (_, _) => AddInterimFiles();
        btnUpInterim.Click += (_, _) => MoveInterimFile(-1);
        btnDownInterim.Click += (_, _) => MoveInterimFile(1);
        btnClearInterim.Click += (_, _) => { _interimPaths.Clear(); RefreshInterimList(); };

        interimLayout.RowCount++;
        interimLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        interimLayout.Controls.Add(btnAddInterim, 0, 1);
        interimLayout.Controls.Add(btnUpInterim, 1, 1);
        interimLayout.Controls.Add(btnDownInterim, 2, 1);
        interimLayout.Controls.Add(btnClearInterim, 3, 1);

        _cmbInterimLabel.Items.AddRange(new object[] { "精简(最新一期+累计)", "明细(所有历史期罗列)" });
        _cmbInterimLabel.Dock = DockStyle.Fill;
        interimLayout.RowCount++;
        interimLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        interimLayout.Controls.Add(new Label { Text = "计量标注:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 0, 2) }, 0, 2);
        interimLayout.Controls.Add(_cmbInterimLabel, 1, 2);
        interimLayout.SetColumnSpan(_cmbInterimLabel, 3);

        grpInterim.Controls.Add(interimLayout);
        int ir = root.RowCount++;
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(grpInterim, 0, ir);
        root.SetColumnSpan(grpInterim, 2);

        _cmbFrame.Items.AddRange(new object[] { "连续竖排(无框)", "A3 横向图框", "A4 横向图框" });
        _cmbElevDir.Items.AddRange(new object[] { "竖排文字(工程标准)", "横排文字" });
        _cmbSample.Items.AddRange(new object[] { "对齐设计控制点", "等间距加密采样", "实测地面点" });
        AddRow("图框排版:", _cmbFrame);
        AddRow("出图比例 1:", _numScale);
        AddRow("西文字体:", _txtShx);
        AddRow("大字体:", _txtBig);
        AddRow("字宽因子:", _numWidthFactor);
        AddRow("标题字高(mm):", _numTitleH);
        AddRow("明细字高(mm):", _numDetailH);
        AddRow("网格水平步距:", _numGridX);
        AddRow("网格垂直步距:", _numGridY);
        AddRow("断面垂直间距:", _numGapY);
        AddRow("图框水平间距:", _numGapFrame);
        AddRow("高程文字方向:", _cmbElevDir);
        AddRow("地面高程采样:", _cmbSample);

        var chkPanel = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        chkPanel.Controls.AddRange(new Control[] { _chkGrid, _chkTicks, _chkSlope, _chkCross, _chkLayers, _chkMultiCol });
        int cr = root.RowCount++;
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(chkPanel, 0, cr);
        root.SetColumnSpan(chkPanel, 2);

        var btnDraw = new Button { Text = "一键绘制到当前 CAD 图纸", Height = 34, BackColor = Color.FromArgb(0, 120, 215), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        btnDraw.Click += (_, _) => DrawToCurrentCad();
        int br = root.RowCount++;
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(btnDraw, 0, br);
        root.SetColumnSpan(btnDraw, 2);

        int sr = root.RowCount++;
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(_lblStatus, 0, sr);
        root.SetColumnSpan(_lblStatus, 2);

        Controls.Add(root);
        LoadConfigToUi();
        if (!string.IsNullOrEmpty(_cfg.LastProjectName) && File.Exists(_cfg.LastProjectName)) LoadProject(_cfg.LastProjectName);
    }

    private void AddInterimFiles()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "选择收方测量文本文件 (支持多选，按顺序作为第1、2...期)",
            Filter = "测量文本 (*.txt;*.csv;*.dat)|*.txt;*.csv;*.dat|所有文件|*.*",
            Multiselect = true
        };
        if (dlg.ShowDialog() != DialogResult.OK) return;
        foreach (string f in dlg.FileNames)
        {
            if (!_interimPaths.Contains(f, StringComparer.OrdinalIgnoreCase))
                _interimPaths.Add(f);
        }
        RefreshInterimList();
    }

{
using (var canvas = new AcadHdmCanvas(doc, _cfg))
HdmSheetRenderer.RunExport(canvas, items, _cfg, $"{_proj.DisplayName} - {road}");
}
finally
{
HdmDynamicReactor.Suppress = false;
}
doc.SendStringToExecute("_ZOOM _E ", true, false, false);
_lblStatus.Text = $"绘制完成！共生成 {items.Count} 个横断面（含 {_interimPaths.Count} 期收方）。";
}
catch (System.Exception ex) { _lblStatus.Text = "绘制出错: " + ex.Message; }
}
}