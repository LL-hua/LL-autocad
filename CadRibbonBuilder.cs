using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.Windows;
using hengduanmian;

namespace LLAcad;

public static class CadRibbonBuilder
{
    private const string TabId = "LL_ACAD_HDM_TAB";
    private static ProjectData? _ribProj;
    private static readonly System.Collections.Generic.List<string> _ribInterim = new();
    private static RibbonButton? _rbInterim;
    private static RibbonPanel? _rpStyle, _rpFont, _rpDraw;
    private static RibbonTextBox? _rtWf, _rtTh, _rtDh, _rtDec, _rtGrid, _rtGapY, _rtGapF;
    private static RibbonTextBox? _rtDistPre, _rtElevPre;
    private static RibbonCombo? _rcIntLbl, _rcRoad, _rcFrame, _rcDes, _rcGnd, _rcDir;
    private static RibbonTextBox? _rtStart, _rtEnd, _rtScale, _rtStep;
    private static RibbonCheckBox? _rkArea, _rkGrid, _rkTick, _rkSlope, _rkCross, _rkMulti;

    public static void Build()
    {
        var ribbon = ComponentManager.Ribbon;
        if (ribbon == null) return;
        foreach (var t in ribbon.Tabs) if (t.Id == TabId) return;

        bool en = HdmPlotConfig.UseEn;
        var cfg = HdmPlotConfig.Load();
        var tab = new RibbonTab { Title = en ? "LL Section" : "LL横断面", Id = TabId };

        // 1. 项目与范围面板
        var pProj = new RibbonPanelSource { Title = en ? "Project & Range" : "项目与桩号" };
        pProj.Items.Add(MakeActionBtn(en ? "Open\nXLSX" : "选择\n项目", "folder", en ? "Load .xlsx project file" : "选择 .xlsx 项目文件", PickProjectForRibbon));
        var colP1 = new RibbonRowPanel();
        _rcRoad = MakeCombo("路线:", 95, new[] { "主线" }, 0);
        _rtStart = MakeText("起点:", 95, "");
        _rtEnd = MakeText("终点:", 95, "");
        colP1.Items.Add(_rcRoad); colP1.Items.Add(new RibbonRowBreak());
        colP1.Items.Add(_rtStart); colP1.Items.Add(new RibbonRowBreak());
        colP1.Items.Add(_rtEnd);
        pProj.Items.Add(colP1);
        pProj.Items.Add(MakeActionBtn(en ? "Plot\nNow" : "一键\n绘制", "section", en ? "Draw cross-sections directly from Ribbon settings" : "按顶部 Ribbon 参数直接绘制横断面到当前图纸", DrawFromRibbon));
        pProj.Items.Add(MakeActionBtn(en ? "More\nSettings" : "参数\n设置", "fold", en ? "Expand / collapse style & element panels horizontally" : "横向展开或收起样式标注与要素面板", ToggleParamPanels));
        tab.Panels.Add(new RibbonPanel { Source = pProj });

        // 2. 样式与标注面板
        var pStyle = new RibbonPanelSource { Title = en ? "Style & Annotations" : "样式与标注" };
        var colS1 = new RibbonRowPanel();
        _rcFrame = MakeCombo("图框:", 92, new[] { "连续竖排", "A3横框", "A4横框" }, Math.Max(0, Math.Min(2, (int)cfg.FrameMode)));
        _rtScale = MakeText("比例:", 92, cfg.ScaleDenominator.ToString("0"));
        _rtStep = MakeText("步距:", 92, cfg.GroundSampleStep.ToString("0.##"));
        colS1.Items.Add(_rcFrame); colS1.Items.Add(new RibbonRowBreak());
        colS1.Items.Add(_rtScale); colS1.Items.Add(new RibbonRowBreak());
        colS1.Items.Add(_rtStep);

        var colS2 = new RibbonRowPanel();
        _rcDes = MakeCombo("设计:", 96, new[] { "不标注", "底部资料栏", "原位双行" }, Math.Max(0, Math.Min(2, cfg.DesignAnnoMode)));
        int gIdx = cfg.GroundAnnoMode == 0 ? 0 : (cfg.GroundSampleMode == GroundBandSampleMode.SurveyPoints ? 2 : 1);
        _rcGnd = MakeCombo("地面:", 96, new[] { "不标注", "底栏等距", "底栏实测" }, gIdx);
        _rcDir = MakeCombo("方向:", 96, new[] { "竖排文字", "横排文字" }, Math.Max(0, Math.Min(1, (int)cfg.ElevOrientation)));
        colS2.Items.Add(_rcDes); colS2.Items.Add(new RibbonRowBreak());
        colS2.Items.Add(_rcGnd); colS2.Items.Add(new RibbonRowBreak());
        colS2.Items.Add(_rcDir);

        pStyle.Items.Add(colS1);
        var colS3 = new RibbonRowPanel(); _rtDistPre = MakeText("宽前缀:", 84, cfg.InPlaceDistPrefix); _rtElevPre = MakeText("高前缀:", 84, cfg.InPlaceElevPrefix); _rcIntLbl = MakeCombo("计量:", 84, new[]{"精简汇总","全期明细"}, (int)cfg.InterimLabelStyle); colS3.Items.Add(_rtDistPre); colS3.Items.Add(new RibbonRowBreak()); colS3.Items.Add(_rtElevPre); colS3.Items.Add(new RibbonRowBreak()); colS3.Items.Add(_rcIntLbl);
        pStyle.Items.Add(colS2); pStyle.Items.Add(colS3);
        _rpStyle = new RibbonPanel { Source = pStyle, IsVisible = false }; tab.Panels.Add(_rpStyle);

        var pFont = new RibbonPanelSource { Title = "字高、小数与间距" };
        var cf1 = new RibbonRowPanel(); _rtWf = MakeText("字宽:", 82, cfg.TextWidthFactor.ToString("0.##")); _rtTh = MakeText("标题高:", 82, cfg.TitlePaperHeightMm.ToString("0.#")); _rtDh = MakeText("明细高:", 82, cfg.DetailPaperHeightMm.ToString("0.#"));
        cf1.Items.Add(_rtWf); cf1.Items.Add(new RibbonRowBreak()); cf1.Items.Add(_rtTh); cf1.Items.Add(new RibbonRowBreak()); cf1.Items.Add(_rtDh);
        var cf2 = new RibbonRowPanel(); _rtDec = MakeText("小数位:", 84, cfg.ElevDecimals.ToString()); _rtGrid = MakeText("网格XY:", 84, $"{cfg.GridStepX:0.#}/{cfg.GridStepY:0.#}"); _rtGapY = MakeText("断面距:", 84, cfg.VerticalGapMeters.ToString("0.#"));
        cf2.Items.Add(_rtDec); cf2.Items.Add(new RibbonRowBreak()); cf2.Items.Add(_rtGrid); cf2.Items.Add(new RibbonRowBreak()); cf2.Items.Add(_rtGapY);
        pFont.Items.Add(cf1); pFont.Items.Add(cf2);
        _rpFont = new RibbonPanel { Source = pFont, IsVisible = false }; tab.Panels.Add(_rpFont);
        // 3. 要素与出图面板
        var pDraw = new RibbonPanelSource { Title = en ? "Elements & Plot" : "要素与出图" };
        var colC1 = new RibbonRowPanel();
        _rkArea = MakeCheck("面积统计表", cfg.ShowStationAndArea);
        _rkGrid = MakeCheck("背景网格", cfg.DrawGrid);
        _rkTick = MakeCheck("网格标尺", cfg.DrawGridTicks);
        colC1.Items.Add(_rkArea); colC1.Items.Add(new RibbonRowBreak());
        colC1.Items.Add(_rkGrid); colC1.Items.Add(new RibbonRowBreak());
        colC1.Items.Add(_rkTick);

        var colC2 = new RibbonRowPanel();
        _rkSlope = MakeCheck("边坡坡率", cfg.ShowSlopeRatio);
        _rkCross = MakeCheck("路面横坡", cfg.ShowCrossSlope);
        _rkMulti = MakeCheck("多列排布", cfg.MultiColumnInFrame);
        colC2.Items.Add(_rkSlope); colC2.Items.Add(new RibbonRowBreak());
        colC2.Items.Add(_rkCross); colC2.Items.Add(new RibbonRowBreak());
        colC2.Items.Add(_rkMulti);

        pDraw.Items.Add(colC1);
        _ribInterim.Clear(); if (cfg.InterimSurveyFiles != null) _ribInterim.AddRange(cfg.InterimSurveyFiles.Where(File.Exists));
        _rbInterim = MakeActionBtn($"收方\n管理({_ribInterim.Count})", "interim", "管理中间计量收方 (.txt 多选与期数排序)", ManageInterimDialog);
        pDraw.Items.Add(colC2); pDraw.Items.Add(_rbInterim);
        _rpDraw = new RibbonPanel { Source = pDraw, IsVisible = false }; tab.Panels.Add(_rpDraw);

        // 4. 快捷工具面板（保留原有全部按钮 + 侧边栏入口）
        var pMain = new RibbonPanelSource { Title = en ? "Tools & Palette" : "快捷工具" };
        pMain.Items.Add(MakeCmdBtn(en ? "Section\nProps" : "断面\n特性", "LL_INSPECT", "panel", "打开原生WPF断面特性面板，点选断面图元实时查看工程量与计量台账"));
        pMain.Items.Add(MakeCmdBtn(en ? "Draw\nInterim" : "手绘\n收方", "LL_DRAW_INTERIM", "draw", en ? "Auto-create interim layer and draw polyline" : "自动创建 HDM_实测_期号_名称 图层并启动多段线绘制"));
        pMain.Items.Add(MakeCmdBtn(en ? "Recalc\nArea" : "框选\n重算", "LL_RECALC", "recalc", en ? "Recalculate areas after modifying lines" : "修改地面线、边坡或收方线后框选重算面积"));
        pMain.Items.Add(MakeCmdBtn(en ? "Adopt\nDWG" : "接管\n旧图", "LL_ADOPT", "adopt", en ? "Adopt external DWG cross-sections" : "点选样本图层并批量识别外部设计横断面"));
        pMain.Items.Add(MakeCmdBtn(en ? "Batch\nPlot" : "批量\n打印", "LL_BATCH_PLOT", "plot", en ? "Batch plot selected frames using current page setup" : "按当前页面设置批量打印选中图框"));
        pMain.Items.Add(MakeCmdBtn(en ? "Export\nSummary" : "导出\n汇总", "LL_EXPORT_SUMMARY", "excel", en ? "Export earthwork summary CSV" : "框选或导出全线断面面积与体积汇总CSV表"));
        pMain.Items.Add(MakeCmdBtn(en ? "Export\nAnchors" : "导出\n锚点", "LL_EXPORT_ANCHORS", "anchor", en ? "Export anchor coordinates CSV" : "导出各断面桩号与基准坐标CSV"));
        pMain.Items.Add(MakeCmdBtn(en ? "中 / EN\nSwitch" : "中 / EN\n切换", "LL_TOGGLE_LANG", "lang", "Switch Chinese / English UI & Annotations / 切换中英文界面与标注"));
        tab.Panels.Add(new RibbonPanel { Source = pMain });

        var pJs = new RibbonPanelSource { Title = en ? "Extensions" : "脚本扩展" };
        pJs.Items.Add(MakeCmdBtn(en ? "Run\nScript" : "运行\n脚本", "LL_JS", "js", en ? "Run custom JS script" : "执行自定义JS绘图脚本"));
        pJs.Items.Add(MakeCmdBtn(en ? "Reload\nScripts" : "刷新\n脚本", "LL_RELOAD", "reload", en ? "Reload JS scripts" : "热重载LL_CadScripts目录下的JS命令"));
        tab.Panels.Add(new RibbonPanel { Source = pJs });

        ribbon.Tabs.Add(tab);

        if (!string.IsNullOrEmpty(cfg.LastProjectName) && File.Exists(cfg.LastProjectName))
            TryLoadProject(cfg.LastProjectName, silent: true);
    }

    private static void ToggleParamPanels()
    {
        bool next = !(_rpStyle?.IsVisible ?? false);
        if (_rpStyle != null) _rpStyle.IsVisible = next;
        if (_rpFont != null) _rpFont.IsVisible = next;
        if (_rpDraw != null) _rpDraw.IsVisible = next;
    }

    private static void ManageInterimDialog()
    {
        using var frm = new System.Windows.Forms.Form { Text = "中间计量收方 (.txt 按期顺序)", Size = new System.Drawing.Size(330, 260), StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen, FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, BackColor = System.Drawing.Color.FromArgb(43, 43, 43), ForeColor = System.Drawing.Color.White };
        var lst = new System.Windows.Forms.ListBox { Dock = System.Windows.Forms.DockStyle.Top, Height = 170, BackColor = System.Drawing.Color.FromArgb(60, 60, 60), ForeColor = System.Drawing.Color.White, BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle };
        void Ref() { lst.Items.Clear(); for (int i = 0; i < _ribInterim.Count; i++) lst.Items.Add($"第{i + 1:D2}期: {Path.GetFileNameWithoutExtension(_ribInterim[i])}"); if (_rbInterim != null) _rbInterim.Text = $"收方\n管理({_ribInterim.Count})"; }
        Ref();
        var pnl = new System.Windows.Forms.FlowLayoutPanel { Dock = System.Windows.Forms.DockStyle.Bottom, Height = 40, Padding = new System.Windows.Forms.Padding(8, 5, 8, 5) };
        System.Windows.Forms.Button Mk(string t) => new() { Text = t, Width = 66, Height = 26, BackColor = System.Drawing.Color.FromArgb(68, 68, 68), ForeColor = System.Drawing.Color.White, FlatStyle = System.Windows.Forms.FlatStyle.Flat };
        var b1 = Mk("+添加"); var b2 = Mk("上移"); var b3 = Mk("下移"); var b4 = Mk("清空");
        b1.Click += (_, _) => { using var d = new System.Windows.Forms.OpenFileDialog { Multiselect = true, Filter = "收方坐标 (*.txt;*.csv)|*.txt;*.csv|所有文件|*.*" }; if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK) { foreach (var f in d.FileNames) if (!_ribInterim.Contains(f, StringComparer.OrdinalIgnoreCase)) _ribInterim.Add(f); Ref(); } };
        b2.Click += (_, _) => { int i = lst.SelectedIndex; if (i > 0) { (_ribInterim[i], _ribInterim[i - 1]) = (_ribInterim[i - 1], _ribInterim[i]); Ref(); lst.SelectedIndex = i - 1; } };
        b3.Click += (_, _) => { int i = lst.SelectedIndex; if (i >= 0 && i < _ribInterim.Count - 1) { (_ribInterim[i], _ribInterim[i + 1]) = (_ribInterim[i + 1], _ribInterim[i]); Ref(); lst.SelectedIndex = i + 1; } };
        b4.Click += (_, _) => { _ribInterim.Clear(); Ref(); };
        pnl.Controls.AddRange(new System.Windows.Forms.Control[] { b1, b2, b3, b4 });
        frm.Controls.Add(lst); frm.Controls.Add(pnl); frm.ShowDialog();
    }

    private static void PickProjectForRibbon()
    {
        using var dlg = new System.Windows.Forms.OpenFileDialog { Filter = "LL-dna 项目文件 (*.xlsx)|*.xlsx|所有文件|*.*" };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            TryLoadProject(dlg.FileName, silent: false);
    }

    private static void TryLoadProject(string path, bool silent)
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        try
        {
            var m = typeof(HdmProjectManager).GetMethod("LoadFromXlsxFile", BindingFlags.NonPublic | BindingFlags.Static);
            _ribProj = (ProjectData)m!.Invoke(null, new object[] { path })!;
            var cfg = HdmPlotConfig.Load();
            cfg.LastProjectName = path;
            if (_rtDistPre != null) cfg.InPlaceDistPrefix = _rtDistPre.TextValue;
            if (_rtElevPre != null) cfg.InPlaceElevPrefix = _rtElevPre.TextValue;
            if (_rcIntLbl != null) cfg.InterimLabelStyle = (InterimLabelMode)Math.Max(0, _rcIntLbl.Items.IndexOf(_rcIntLbl.Current));
            if (_rtWf != null && double.TryParse(_rtWf.TextValue, out double wf) && wf > 0) cfg.TextWidthFactor = wf;
            if (_rtTh != null && double.TryParse(_rtTh.TextValue, out double th) && th > 0) cfg.TitlePaperHeightMm = th;
            if (_rtDh != null && double.TryParse(_rtDh.TextValue, out double dh) && dh > 0) cfg.DetailPaperHeightMm = dh;
            if (_rtDec != null) { var dp = _rtDec.TextValue.Split('/'); if (dp.Length == 1 && int.TryParse(dp[0], out int d0)) { cfg.ElevDecimals = cfg.OffsetDecimals = cfg.AreaDecimals = Math.Max(0, Math.Min(6, d0)); } else if (dp.Length == 3 && int.TryParse(dp[0], out int d1) && int.TryParse(dp[1], out int d2) && int.TryParse(dp[2], out int d3)) { cfg.ElevDecimals = d1; cfg.OffsetDecimals = d2; cfg.AreaDecimals = d3; } }
            if (_rtGrid != null) { var gp = _rtGrid.TextValue.Split('/'); if (gp.Length == 2 && double.TryParse(gp[0], out double gx) && double.TryParse(gp[1], out double gy) && gx > 0 && gy > 0) { cfg.GridStepX = gx; cfg.GridStepY = gy; } }
            if (_rtGapY != null && double.TryParse(_rtGapY.TextValue, out double gy2) && gy2 > 0) cfg.VerticalGapMeters = gy2;
            cfg.Save();

            if (_rcRoad != null)
            {
                _rcRoad.Items.Clear();
                _rcRoad.Items.Add(new RibbonLabel { Text = "主线" });
                foreach (var r in _ribProj.ExtraRoads) _rcRoad.Items.Add(new RibbonLabel { Text = r.Name });
                _rcRoad.Current = _rcRoad.Items[0];
            }
            var sts = _ribProj.Stations();
            if (sts.Length > 0 && _rtStart != null && _rtEnd != null)
            {
                _rtStart.TextValue = sts.First().ToString("0.###");
                _rtEnd.TextValue = sts.Last().ToString("0.###");
            }
            if (!silent) doc?.Editor.WriteMessage($"\n[LL-Ribbon] 已加载项目: {Path.GetFileName(path)} (共 {sts.Length} 个断面)\n");
        }
        catch (Exception ex)
        {
            if (!silent) doc?.Editor.WriteMessage($"\n[LL-Ribbon] 加载失败: {ex.InnerException?.Message ?? ex.Message}\n");
        }
    }

    private static void DrawFromRibbon()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        if (_ribProj == null)
        {
            PickProjectForRibbon();
            if (_ribProj == null) return;
        }
        try
        {
            var cfg = HdmPlotConfig.Load();
            if (_rcFrame != null) cfg.FrameMode = (FrameLayoutMode)Math.Max(0, _rcFrame.Items.IndexOf(_rcFrame.Current));
            if (_rtScale != null && double.TryParse(_rtScale.TextValue, out double sc) && sc > 0) cfg.ScaleDenominator = sc;
            if (_rtStep != null && double.TryParse(_rtStep.TextValue, out double st) && st > 0) cfg.GroundSampleStep = st;
            if (_rcDes != null) cfg.DesignAnnoMode = Math.Max(0, _rcDes.Items.IndexOf(_rcDes.Current));
            if (_rcGnd != null)
            {
                int g = _rcGnd.Items.IndexOf(_rcGnd.Current);
                cfg.GroundAnnoMode = g <= 0 ? 0 : 1;
                if (g > 0) cfg.GroundSampleMode = g == 2 ? GroundBandSampleMode.SurveyPoints : GroundBandSampleMode.EqualInterval;
            }
            if (_rcDir != null) cfg.ElevOrientation = (ElevationTextOrientation)Math.Max(0, _rcDir.Items.IndexOf(_rcDir.Current));
            if (_rkArea != null) cfg.ShowStationAndArea = _rkArea.IsChecked ?? cfg.ShowStationAndArea;
            if (_rkGrid != null) cfg.DrawGrid = _rkGrid.IsChecked ?? cfg.DrawGrid;
            if (_rkTick != null) cfg.DrawGridTicks = _rkTick.IsChecked ?? cfg.DrawGridTicks;
            if (_rkSlope != null) cfg.ShowSlopeRatio = _rkSlope.IsChecked ?? cfg.ShowSlopeRatio;
            if (_rkCross != null) cfg.ShowCrossSlope = _rkCross.IsChecked ?? cfg.ShowCrossSlope;
            if (_rkMulti != null) cfg.MultiColumnInFrame = _rkMulti.IsChecked ?? cfg.MultiColumnInFrame;
            if (_rtDistPre != null) cfg.InPlaceDistPrefix = _rtDistPre.TextValue;
            if (_rtElevPre != null) cfg.InPlaceElevPrefix = _rtElevPre.TextValue;
            if (_rcIntLbl != null) cfg.InterimLabelStyle = (InterimLabelMode)Math.Max(0, _rcIntLbl.Items.IndexOf(_rcIntLbl.Current));
            if (_rtWf != null && double.TryParse(_rtWf.TextValue, out double wf) && wf > 0) cfg.TextWidthFactor = wf;
            if (_rtTh != null && double.TryParse(_rtTh.TextValue, out double th) && th > 0) cfg.TitlePaperHeightMm = th;
            if (_rtDh != null && double.TryParse(_rtDh.TextValue, out double dh) && dh > 0) cfg.DetailPaperHeightMm = dh;
            if (_rtDec != null) { var dp = _rtDec.TextValue.Split('/'); if (dp.Length == 1 && int.TryParse(dp[0], out int d0)) { cfg.ElevDecimals = cfg.OffsetDecimals = cfg.AreaDecimals = Math.Max(0, Math.Min(6, d0)); } else if (dp.Length == 3 && int.TryParse(dp[0], out int d1) && int.TryParse(dp[1], out int d2) && int.TryParse(dp[2], out int d3)) { cfg.ElevDecimals = d1; cfg.OffsetDecimals = d2; cfg.AreaDecimals = d3; } }
            if (_rtGrid != null) { var gp = _rtGrid.TextValue.Split('/'); if (gp.Length == 2 && double.TryParse(gp[0], out double gx) && double.TryParse(gp[1], out double gy) && gx > 0 && gy > 0) { cfg.GridStepX = gx; cfg.GridStepY = gy; } }
            if (_rtGapY != null && double.TryParse(_rtGapY.TextValue, out double gy2) && gy2 > 0) cfg.VerticalGapMeters = gy2;
            cfg.Save();

            string road = (_rcRoad?.Current as RibbonLabel)?.Text ?? "主线";
            var calc = _ribProj.GetCalculatorForRoad(road);
            double k1 = (_rtStart != null && double.TryParse(_rtStart.TextValue, out double v1)) ? v1 : double.MinValue;
            double k2 = (_rtEnd != null && double.TryParse(_rtEnd.TextValue, out double v2)) ? v2 : double.MaxValue;
            var targetStations = _ribProj.Stations().Where(k => k >= k1 - 1e-4 && k <= k2 + 1e-4).ToArray();
            if (targetStations.Length == 0) { doc.Editor.WriteMessage("\n[LL-Ribbon] 指定桩号范围内没有断面数据。\n"); return; }

            cfg.InterimSurveyFiles = new System.Collections.Generic.List<string>(_ribInterim);
            var items = targetStations.AsParallel().AsOrdered().Select(k => (k, calc.Compute(k))).ToList();
            if (_ribInterim.Count > 0) InterimSurveyEngine.AttachInterimPeriods(items, _ribProj.GetPqxForRoad(road), _ribInterim);
            HdmDynamicReactor.Suppress = true;
            try
            {
                using var canvas = new AcadHdmCanvas(doc, cfg);
                HdmSheetRenderer.RunExport(canvas, items, cfg, $"{_ribProj.DisplayName} - {road}");
            }
            finally { HdmDynamicReactor.Suppress = false; }

            doc.SendStringToExecute("_ZOOM _E ", true, false, false);
            doc.Editor.WriteMessage($"\n[LL-Ribbon] 绘制完成！共生成 {items.Count} 个横断面。\n");
        }
        catch (Exception ex) { doc.Editor.WriteMessage($"\n[LL-Ribbon] 绘制出错: {ex.Message}\n"); }
    }

    private static RibbonCombo MakeCombo(string label, double width, string[] items, int selIdx)
    {
        var cb = new RibbonCombo { Text = label, ShowText = true, Width = width, IsEditable = false };
        foreach (var it in items) cb.Items.Add(new RibbonLabel { Text = it });
        if (cb.Items.Count > 0) cb.Current = cb.Items[Math.Max(0, Math.Min(cb.Items.Count - 1, selIdx))];
        return cb;
    }

    private static RibbonTextBox MakeText(string label, double width, string val)
        => new() { Text = label, ShowText = true, Width = width, TextValue = val, InvokesCommand = false };

    private static RibbonCheckBox MakeCheck(string text, bool isChecked)
        => new() { Text = text, IsChecked = isChecked };

    private static RibbonButton MakeCmdBtn(string text, string cmd, string kind, string tip)
        => new() { Text = text, ShowText = true, ShowImage = true, Size = RibbonItemSize.Large, Orientation = System.Windows.Controls.Orientation.Vertical, CommandParameter = "\x1b\x1b" + cmd + " ", CommandHandler = new RelayCmd(), LargeImage = DrawVectorIcon(32, kind), ToolTip = $"{tip} ({cmd})" };

    private static RibbonButton MakeActionBtn(string text, string kind, string tip, Action action)
        => new() { Text = text, ShowText = true, ShowImage = true, Size = RibbonItemSize.Large, Orientation = System.Windows.Controls.Orientation.Vertical, CommandHandler = new ActionCmd(action), LargeImage = DrawVectorIcon(32, kind), ToolTip = tip };

    private static BitmapImage DrawVectorIcon(int sz, string kind)
    {
        using var bmp = new Bitmap(sz, sz);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            float s = sz / 32f;
            using var pCyan = new Pen(Color.FromArgb(56, 189, 248), 2.0f * s) { LineJoin = LineJoin.Round };
            using var pGreen = new Pen(Color.FromArgb(74, 222, 128), 2.0f * s) { LineJoin = LineJoin.Round };
            using var pAmber = new Pen(Color.FromArgb(251, 191, 36), 2.0f * s) { LineJoin = LineJoin.Round };
            using var pRed = new Pen(Color.FromArgb(248, 113, 113), 1.6f * s);
            using var pLight = new Pen(Color.FromArgb(226, 232, 240), 1.8f * s) { LineJoin = LineJoin.Round };
            switch (kind)
            {
                case "interim": g.DrawRectangle(pAmber, 5*s, 5*s, 22*s, 22*s); g.DrawLine(pCyan, 9*s, 11*s, 23*s, 11*s); g.DrawLine(pGreen, 9*s, 16*s, 23*s, 16*s); g.DrawLine(pLight, 9*s, 21*s, 19*s, 21*s); break;
                case "fold":
                    g.DrawRectangle(pLight, 4 * s, 6 * s, 10 * s, 20 * s);
                    g.DrawLines(pCyan, new[] { new PointF(18 * s, 10 * s), new PointF(26 * s, 16 * s), new PointF(18 * s, 22 * s) });
                    g.DrawLine(pCyan, 15 * s, 16 * s, 25 * s, 16 * s);
                    break;
                case "folder": g.DrawLines(pAmber, new[] { new PointF(4*s,9*s), new PointF(12*s,9*s), new PointF(15*s,12*s), new PointF(28*s,12*s), new PointF(28*s,25*s), new PointF(4*s,25*s), new PointF(4*s,9*s) }); break;
                case "panel": g.DrawRectangle(pLight, 4*s, 5*s, 24*s, 22*s); g.DrawLine(pCyan, 13*s, 5*s, 13*s, 27*s); g.DrawLine(pGreen, 16*s, 11*s, 25*s, 11*s); g.DrawLine(pGreen, 16*s, 16*s, 25*s, 16*s); g.DrawLine(pGreen, 16*s, 21*s, 25*s, 21*s); break;
                case "section": g.DrawLines(pGreen, new[] { new PointF(3*s,22*s), new PointF(11*s,24*s), new PointF(21*s,21*s), new PointF(29*s,23*s) }); g.DrawLines(pCyan, new[] { new PointF(5*s,22*s), new PointF(10*s,12*s), new PointF(22*s,12*s), new PointF(27*s,22*s) }); g.DrawLine(pRed, 16*s, 7*s, 16*s, 27*s); break;
                case "draw": pAmber.DashStyle = DashStyle.Dash; g.DrawLines(pAmber, new[] { new PointF(4*s,22*s), new PointF(12*s,14*s), new PointF(20*s,16*s), new PointF(26*s,10*s) }); g.DrawLine(pCyan, 24*s, 19*s, 24*s, 29*s); g.DrawLine(pCyan, 19*s, 24*s, 29*s, 24*s); break;
                case "recalc": pLight.DashStyle = DashStyle.Dot; g.DrawRectangle(pLight, 4*s, 4*s, 18*s, 18*s); g.DrawArc(pGreen, 12*s, 12*s, 16*s, 16*s, 200, 250); g.DrawLines(pGreen, new[] { new PointF(24*s,12*s), new PointF(28*s,16*s), new PointF(22*s,17*s) }); break;
                case "plot": g.DrawRectangle(pLight, 8*s, 4*s, 16*s, 7*s); g.DrawRectangle(pCyan, 4*s, 11*s, 24*s, 11*s); using (var br = new SolidBrush(Color.FromArgb(241, 245, 249))) g.FillRectangle(br, 9*s, 18*s, 14*s, 10*s); g.DrawRectangle(pLight, 9*s, 18*s, 14*s, 10*s); break;
                case "excel": g.DrawRectangle(pGreen, 4*s, 5*s, 18*s, 22*s); g.DrawLine(pGreen, 4*s, 12*s, 22*s, 12*s); g.DrawLine(pGreen, 4*s, 19*s, 22*s, 19*s); g.DrawLine(pGreen, 12*s, 5*s, 12*s, 27*s); g.DrawLine(pAmber, 18*s, 16*s, 29*s, 16*s); g.DrawLines(pAmber, new[] { new PointF(25*s,12*s), new PointF(29*s,16*s), new PointF(25*s,20*s) }); break;
                case "adopt": g.DrawLines(pCyan, new[] { new PointF(4*s,20*s), new PointF(11*s,10*s), new PointF(21*s,10*s), new PointF(28*s,20*s) }); g.DrawLines(pGreen, new[] { new PointF(11*s,21*s), new PointF(15*s,26*s), new PointF(25*s,15*s) }); break;
                case "anchor": g.DrawEllipse(pRed, 8*s, 8*s, 16*s, 16*s); g.DrawLine(pLight, 16*s, 3*s, 16*s, 29*s); g.DrawLine(pLight, 3*s, 16*s, 29*s, 16*s); break;
                case "lang": g.DrawRectangle(pCyan, 4*s, 5*s, 15*s, 14*s); g.DrawRectangle(pAmber, 13*s, 13*s, 15*s, 14*s); break;
                default: g.DrawPolygon(pAmber, new[] { new PointF(17*s,4*s), new PointF(8*s,18*s), new PointF(16*s,18*s), new PointF(14*s,28*s), new PointF(24*s,14*s), new PointF(16*s,14*s) }); break;
            }
        }
        using var ms = new MemoryStream();
        bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        ms.Position = 0;
        var bi = new BitmapImage();
        bi.BeginInit(); bi.StreamSource = ms; bi.CacheOption = BitmapCacheOption.OnLoad; bi.EndInit();
        return bi;
    }

    private sealed class RelayCmd : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter)
        {
            if (parameter is RibbonCommandItem rci && rci.CommandParameter is string cmd)
            {
                var doc = Application.DocumentManager.MdiActiveDocument;
                if (doc != null) { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); doc.SendStringToExecute(cmd, true, false, true); }
            }
        }
    }

    private sealed class ActionCmd : System.Windows.Input.ICommand
    {
        private readonly Action _act;
        public ActionCmd(Action act) => _act = act;
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); _act(); }
    }
}

