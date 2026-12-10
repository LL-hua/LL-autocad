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
        using var dlg = new System.Windows.Forms.OpenFileDialog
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

    private void MoveInterimFile(int delta)
    {
        int idx = _lstInterimFiles.SelectedIndex;
        if (idx < 0) return;
        int target = idx + delta;
        if (target < 0 || target >= _interimPaths.Count) return;
        string tmp = _interimPaths[idx];
        _interimPaths[idx] = _interimPaths[target];
        _interimPaths[target] = tmp;
        RefreshInterimList();
        _lstInterimFiles.SelectedIndex = target;
    }

    private void RefreshInterimList()
    {
        _lstInterimFiles.Items.Clear();
        for (int i = 0; i < _interimPaths.Count; i++)
            _lstInterimFiles.Items.Add($"第{i + 1:D2}期: {Path.GetFileName(_interimPaths[i])}");
    }

    private void LoadConfigToUi()
    {
        _txtShx.Text = _cfg.ShxFontName; _txtBig.Text = _cfg.BigFontName;
        _numWidthFactor.Value = (decimal)Math.Max(0.2, Math.Min(2.0, _cfg.TextWidthFactor));
        _numScale.Value = (decimal)Math.Max(50, Math.Min(2000, _cfg.ScaleDenominator));
        _numTitleH.Value = (decimal)Math.Max(1.0, Math.Min(20.0, _cfg.TitlePaperHeightMm));
        _numDetailH.Value = (decimal)Math.Max(1.0, Math.Min(15.0, _cfg.DetailPaperHeightMm));
        _numGridX.Value = (decimal)Math.Max(0.5, Math.Min(20.0, _cfg.GridStepX));
        _numGridY.Value = (decimal)Math.Max(0.2, Math.Min(10.0, _cfg.GridStepY));
        _numGapY.Value = (decimal)Math.Max(0.5, Math.Min(50.0, _cfg.VerticalGapMeters));
        _numGapFrame.Value = (decimal)Math.Max(1.0, Math.Min(200.0, _cfg.FrameGapMeters));
        _cmbFrame.SelectedIndex = (int)_cfg.FrameMode;
        _cmbElevDir.SelectedIndex = (int)_cfg.ElevOrientation;
        _cmbSample.SelectedIndex = (int)_cfg.GroundSampleMode;
        _cmbInterimLabel.SelectedIndex = (int)_cfg.InterimLabelStyle;
        _chkGrid.Checked = _cfg.DrawGrid; _chkTicks.Checked = _cfg.DrawGridTicks;
        _chkSlope.Checked = _cfg.ShowSlopeRatio; _chkCross.Checked = _cfg.ShowCrossSlope;
        _chkLayers.Checked = _cfg.ShowLayerAreas; _chkMultiCol.Checked = _cfg.MultiColumnInFrame;

        _interimPaths.Clear();
        if (_cfg.InterimSurveyFiles != null)
            _interimPaths.AddRange(_cfg.InterimSurveyFiles.Where(File.Exists));
        RefreshInterimList();
    }

    private void SaveUiToConfig()
    {
        _cfg.ShxFontName = _txtShx.Text.Trim(); _cfg.BigFontName = _txtBig.Text.Trim();
        _cfg.TextWidthFactor = (double)_numWidthFactor.Value; _cfg.ScaleDenominator = (double)_numScale.Value;
        _cfg.TitlePaperHeightMm = (double)_numTitleH.Value; _cfg.DetailPaperHeightMm = (double)_numDetailH.Value;
        _cfg.GridStepX = (double)_numGridX.Value; _cfg.GridStepY = (double)_numGridY.Value;
        _cfg.VerticalGapMeters = (double)_numGapY.Value; _cfg.FrameGapMeters = (double)_numGapFrame.Value;
        _cfg.FrameMode = (FrameLayoutMode)Math.Max(0, _cmbFrame.SelectedIndex);
        _cfg.ElevOrientation = (ElevationTextOrientation)Math.Max(0, _cmbElevDir.SelectedIndex);
        _cfg.GroundSampleMode = (GroundBandSampleMode)Math.Max(0, _cmbSample.SelectedIndex);
        _cfg.InterimLabelStyle = (InterimLabelMode)Math.Max(0, _cmbInterimLabel.SelectedIndex);
        _cfg.InterimSurveyFiles = new List<string>(_interimPaths);
        _cfg.DrawGrid = _chkGrid.Checked; _cfg.DrawGridTicks = _chkTicks.Checked;
        _cfg.ShowSlopeRatio = _chkSlope.Checked; _cfg.ShowCrossSlope = _chkCross.Checked;
        _cfg.ShowLayerAreas = _chkLayers.Checked; _cfg.MultiColumnInFrame = _chkMultiCol.Checked;
        _cfg.Save();
    }

    private void PickExcelFile()
    {
        using var dlg = new System.Windows.Forms.OpenFileDialog { Filter = "LL-dna 项目文件 (*.xlsx)|*.xlsx|所有文件|*.*" };
        if (dlg.ShowDialog() == DialogResult.OK) LoadProject(dlg.FileName);
    }

    private void LoadProject(string path)
    {
        try
        {
            var m = typeof(HdmProjectManager).GetMethod("LoadFromXlsxFile", BindingFlags.NonPublic | BindingFlags.Static);
            _proj = (ProjectData)m!.Invoke(null, new object[] { path })!;
            _cfg.LastProjectName = path; _cfg.Save(); _txtPath.Text = Path.GetFileName(path);
            _cmbRoad.Items.Clear(); _cmbRoad.Items.Add("主线");
            foreach (var r in _proj.ExtraRoads) _cmbRoad.Items.Add(r.Name);
            _cmbRoad.SelectedIndex = 0;
            var sts = _proj.Stations();
            if (sts.Length > 0) { _txtStartK.Text = sts.First().ToString("0.###"); _txtEndK.Text = sts.Last().ToString("0.###"); }
            _lblStatus.Text = $"已加载 {_txtPath.Text}（共 {sts.Length} 个断面）";
        }
        catch (System.Exception ex) { _lblStatus.Text = "加载失败: " + (ex.InnerException?.Message ?? ex.Message); }
    }

    private void DrawToCurrentCad()
    {
        if (_proj == null) { _lblStatus.Text = "请先选择 .xlsx 项目文件！"; return; }
        var doc = Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        try
        {
            SaveUiToConfig();
            string road = _cmbRoad.SelectedItem?.ToString() ?? "主线";
            var calc = _proj.GetCalculatorForRoad(road);
            double k1 = double.TryParse(_txtStartK.Text, out double v1) ? v1 : double.MinValue;
            double k2 = double.TryParse(_txtEndK.Text, out double v2) ? v2 : double.MaxValue;
            var targetStations = _proj.Stations().Where(k => k >= k1 - 1e-4 && k <= k2 + 1e-4).ToArray();
            if (targetStations.Length == 0) { _lblStatus.Text = "指定桩号范围内没有断面数据！"; return; }

            _lblStatus.Text = $"正在计算并绘制 {targetStations.Length} 个横断面...";
            _lblStatus.Refresh();

            var items = targetStations
                .AsParallel()
                .AsOrdered()
                .Select(k => (k, calc.Compute(k)))
                .ToList();

            if (_interimPaths.Count > 0)
            {
                double[][] pqx = _proj.GetPqxForRoad(road);
                InterimSurveyEngine.AttachInterimPeriods(items, pqx, _interimPaths, 3.0);
            }

            HdmDynamicReactor.Suppress = true;
            try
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
