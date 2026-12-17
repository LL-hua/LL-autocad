using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.Windows;
using hengduanmian;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace LLAcad;

public static class SectionInspectorPalette
{
    public sealed class SectionSnapshot { public double Station; public string RoadName = ""; public ComputeResult Cr = null!; public int ElevDec, AreaDec; }

    private static readonly ConcurrentDictionary<double, SectionSnapshot> _cache = new();
    private static PaletteSet? _ps;
    private static StackPanel? _root;
    private static TextBlock? _header;
    private static bool _hooked;

    public static void RecordBatch(IEnumerable<(double k, ComputeResult res)> items, string road, HdmPlotConfig cfg)
    {
        foreach (var (k, cr) in items)
            if (cr.Success && cr.Result != null)
                _cache[Math.Round(k, 4)] = new SectionSnapshot { Station = k, RoadName = road, Cr = cr, ElevDec = cfg.ElevDecimals, AreaDec = cfg.AreaDecimals };
    }

    [CommandMethod("LL_INSPECT", CommandFlags.Modal | CommandFlags.Session)]
    public static void ShowInspector()
    {
        if (_ps == null)
        {
            _ps = new PaletteSet("断面特性", new Guid("3B7A9E12-6C4D-48B1-A5E9-9876543210FE"))
            {
                Style = PaletteSetStyles.ShowAutoHideButton | PaletteSetStyles.ShowCloseButton | PaletteSetStyles.Snappable,
                Size = new System.Drawing.Size(270, 520),
                MinimumSize = new System.Drawing.Size(230, 320)
            };
            _ps.AddVisual("断面特性", BuildWpfView());
        }
        EnsureHooked();
        _ps.Visible = true;
        RefreshFromSelection();
    }

    private static FrameworkElement BuildWpfView()
    {
        bool dark = true;
        try { dark = Convert.ToInt32(AcadApp.GetSystemVariable("COLORTHEME")) == 0; } catch { }
        var bg = new SolidColorBrush(dark ? Color.FromRgb(43, 43, 43) : Color.FromRgb(242, 242, 242));
        var fg = new SolidColorBrush(dark ? Color.FromRgb(235, 235, 235) : Color.FromRgb(25, 25, 25));

        _header = new TextBlock { Text = "未选择横断面", FontWeight = FontWeights.SemiBold, FontSize = 12, Foreground = fg, Margin = new Thickness(8, 7, 8, 7) };
        _root = new StackPanel();
        var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _root, Background = bg };
        var dock = new DockPanel { Background = bg };
        DockPanel.SetDock(_header, Dock.Top);
        dock.Children.Add(_header);
        dock.Children.Add(sv);
        return dock;
    }

    private static void EnsureHooked()
    {
        if (_hooked) return;
        _hooked = true;
        AcadApp.DocumentManager.DocumentActivated += (_, e) => { if (e.Document != null) HookDoc(e.Document); RefreshFromSelection(); };
        if (AcadApp.DocumentManager.MdiActiveDocument != null) HookDoc(AcadApp.DocumentManager.MdiActiveDocument);
    }

    private static void HookDoc(Document doc)
    {
        doc.ImpliedSelectionChanged -= OnSelChanged;
        doc.ImpliedSelectionChanged += OnSelChanged;
    }

    private static void OnSelChanged(object? sender, EventArgs e) => RefreshFromSelection();

    private static void RefreshFromSelection()
    {
        if (_root == null || _header == null) return;
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return;

        double? hitK = null;
        var res = doc.Editor.SelectImplied();
        if (res.Status == Autodesk.AutoCAD.EditorInput.PromptStatus.OK && res.Value.Count > 0)
        {
            using var tr = doc.Database.TransactionManager.StartTransaction();
            foreach (ObjectId id in res.Value.GetObjectIds())
            {
                var ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                if (ent == null || !ent.Layer.StartsWith("HDM_", StringComparison.OrdinalIgnoreCase)) continue;
                hitK = ReadStationFromXData(ent);
                if (hitK.HasValue) break;
            }
            tr.Commit();
        }

        _root.Children.Clear();
        if (!hitK.HasValue) { _header.Text = "未选择横断面 (点选图元查看)"; return; }

        string kTitle = LL.hua_Num2K(hitK.Value);
        if (!_cache.TryGetValue(Math.Round(hitK.Value, 4), out var snap))
        {
            _header.Text = $"横断面 {kTitle} (当前会话无台账)";
            return;
        }

        _header.Text = $"横断面  {kTitle}  [{snap.RoadName}]";
        var r = snap.Cr.Result!;
        string eFmt = "F" + snap.ElevDec, aFmt = "F" + snap.AreaDec;
        double desH = LL.FromXgetY(HdmGeometryHelper.BuildTrueRoadTop(r), 0), gndH = LL.FromXgetY(r.Ground, 0);

        AddGroup("基本信息", new[] {
            ("桩号", kTitle),
            ("所属路线", snap.RoadName),
            ("中心设计高", double.IsNaN(desH) ? "-" : desH.ToString(eFmt) + " m"),
            ("中心地面高", double.IsNaN(gndH) ? "-" : gndH.ToString(eFmt) + " m"),
            ("中心填挖高", (double.IsNaN(desH) || double.IsNaN(gndH)) ? "-" : (desH - gndH).ToString("+0." + new string('0', snap.ElevDec) + ";-0." + new string('0', snap.ElevDec) + ";0") + " m")
        });

        AddGroup("设计工程量", new[] {
            ("填方面积", r.FillArea.ToString(aFmt) + " ㎡"),
            ("挖方面积", r.CutArea.ToString(aFmt) + " ㎡"),
            ("清表面积", r.ClearArea.ToString(aFmt) + " ㎡")
        });

        if (r.InterimPeriods.Count > 0)
        {
            var rows = new List<(string, string)>();
            foreach (var p in r.InterimPeriods)
                rows.Add(($"第{p.PeriodIndex:D2}期 ({p.PeriodName})", $"填 {p.PeriodFillArea.ToString(aFmt)} / 挖 {p.PeriodCutArea.ToString(aFmt)}"));
            var last = r.InterimPeriods[^1];
            double fPct = r.FillArea > 1e-4 ? Math.Min(100, last.CumFillArea / r.FillArea * 100) : 100;
            double cPct = r.CutArea > 1e-4 ? Math.Min(100, last.CumCutArea / r.CutArea * 100) : 100;
            rows.Add(("累计完成", $"填 {last.CumFillArea.ToString(aFmt)}({fPct:F0}%) / 挖 {last.CumCutArea.ToString(aFmt)}({cPct:F0}%)"));
            AddGroup("中间计量台账", rows);
        }
        var roadTop = HdmGeometryHelper.BuildTrueRoadTop(r);
        var slopes = HdmGeometryHelper.GetRoadSlabSlopes(r).ToList();
        var layerRows = new List<(string, string)>();
        for (int i = 0; i < slopes.Count; i++) layerRows.Add(($"路面横坡 {i + 1}", $"{slopes[i].slopePct:F2}% (偏距 {slopes[i].midX:F2}m)"));
        for (int i = 0; i < r.Layers.Count; i++) layerRows.Add(($"结构层 {i + 1:D2}", $"{Math.Abs(LL.hua_PolygonArea(r.Layers[i])).ToString(aFmt)} ㎡"));
        if (layerRows.Count > 0) AddGroup("横坡与结构层", layerRows);

        var slopeRows = new List<(string, string)>();
        void CollectSlope(string side, double[][] pts) {
            int idx = 1;
            for (int i = 0; i < pts.Length - 1; i++) {
                double dx = pts[i+1][0] - pts[i][0], dy = pts[i+1][1] - pts[i][1];
                if (Math.Sqrt(dx*dx + dy*dy) < 0.2 || Math.Abs(dy) < 0.05) continue;
                slopeRows.Add(($"{side}坡第{idx++}级", $"1:{Math.Abs(dx/dy):F2} (宽{Math.Abs(dx):F2}m / 高{Math.Abs(dy):F2}m)"));
            }
        }
        CollectSlope("左", r.LeftSlopeTrimmed); CollectSlope("右", r.RightSlopeTrimmed);
        if (slopeRows.Count > 0) AddGroup("边坡明细", slopeRows);

        AddGroup("设计线控制点", roadTop.Select(pt => ($"偏距 {pt[0]:F2}m", $"{pt[1].ToString(eFmt)} m")), expanded: false);
        AddGroup("地面线实测点", r.Ground.Select(pt => ($"偏距 {pt[0]:F2}m", $"{pt[1].ToString(eFmt)} m")), expanded: false);
        AddEditGroup(hitK.Value, snap.AreaDec);
    }

    private static void AddEditGroup(double station, int areaDec)
    {
        if (_root == null) return;
        bool dark = true; try { dark = Convert.ToInt32(AcadApp.GetSystemVariable("COLORTHEME")) == 0; } catch { }
        var hdrBg = new SolidColorBrush(dark ? Color.FromRgb(56, 60, 66) : Color.FromRgb(222, 226, 232));
        var cellBg = new SolidColorBrush(dark ? Color.FromRgb(37, 39, 43) : Colors.White);
        var line = new SolidColorBrush(dark ? Color.FromRgb(68, 72, 79) : Color.FromRgb(210, 214, 220));
        var fg = new SolidColorBrush(dark ? Color.FromRgb(230, 230, 230) : Color.FromRgb(30, 30, 30));

        TextBox MkBox(string v) => new() { Text = v, Background = cellBg, Foreground = fg, BorderThickness = new Thickness(0), FontSize = 11, Padding = new Thickness(4, 2, 4, 2) };
        var tbClear = MkBox(HdmPlotConfig.Load().ClearDepth.ToString("0.##"));
        var tbDelta = MkBox("0.00");
        var tbSlopeL = MkBox(""); tbSlopeL.ToolTip = "输入坡率分母(如 1.5 表示 1:1.5)，留空不改";
        var tbSlopeR = MkBox(""); tbSlopeR.ToolTip = "输入坡率分母(如 1.5 表示 1:1.5)，留空不改";
        var btnApply = new Button { Content = "应用图面修改并重算", Height = 24, Margin = new Thickness(6, 5, 6, 5), Background = new SolidColorBrush(Color.FromRgb(0, 120, 215)), Foreground = Brushes.White, BorderThickness = new Thickness(0), FontSize = 11 };

        btnApply.Click += (_, _) =>
        {
            if (!double.TryParse(tbClear.Text, out double cd)) { _header!.Text = "清表厚度格式无效"; return; }
            if (!double.TryParse(tbDelta.Text, out double dy)) { _header!.Text = "高程微调格式无效"; return; }
            double? lm = double.TryParse(tbSlopeL.Text, out double vL) && vL > 0 ? vL : null;
            double? rm = double.TryParse(tbSlopeR.Text, out double vR) && vR > 0 ? vR : null;
            HdmDynamicReactor.RecalcSingleFromInspector(station, cd, dy, lm, rm);
            _header!.Text = $"已更新 {LL.hua_Num2K(station)} 图面边坡与工程量";
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(95) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        void AddEditRow(int r, string lbl, UIElement ctrl)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var b1 = new Border { Background = cellBg, BorderBrush = line, BorderThickness = new Thickness(0, 0, 1, 1), Padding = new Thickness(6, 3, 4, 3), Child = new TextBlock { Text = lbl, Foreground = fg, FontSize = 11 } };
            var b2 = new Border { Background = cellBg, BorderBrush = line, BorderThickness = new Thickness(0, 0, 0, 1), Child = ctrl };
            Grid.SetRow(b1, r); Grid.SetColumn(b1, 0); Grid.SetRow(b2, r); Grid.SetColumn(b2, 1);
            grid.Children.Add(b1); grid.Children.Add(b2);
        }
        AddEditRow(0, "清表厚度(m)", tbClear);
        AddEditRow(1, "路面抬高ΔH", tbDelta);
        AddEditRow(2, "左侧坡比 1:", tbSlopeL);
        AddEditRow(3, "右侧坡比 1:", tbSlopeR);

        var sp = new StackPanel { Background = cellBg };
        sp.Children.Add(grid); sp.Children.Add(btnApply);
        _root.Children.Add(new Expander { Header = "图面局部修改", IsExpanded = true, Background = hdrBg, Foreground = fg, FontSize = 11, FontWeight = FontWeights.SemiBold, Content = sp });
    }

    private static double? ReadStationFromXData(DBObject obj)
    {
        using var rb = obj.GetXDataForApplication(AcadHdmCanvas.AnchorRegAppName);
        if (rb == null) return null;
        foreach (TypedValue tv in rb)
            if (tv.TypeCode == (int)DxfCode.ExtendedDataReal && tv.Value is double d) return d;
        return null;
    }

    private static void AddGroup(string title, IEnumerable<(string k, string v)> rows, bool expanded = true)
    {
        if (_root == null) return;
        bool dark = true;
        try { dark = Convert.ToInt32(AcadApp.GetSystemVariable("COLORTHEME")) == 0; } catch { }
        var hdrBg = new SolidColorBrush(dark ? Color.FromRgb(56, 60, 66) : Color.FromRgb(222, 226, 232));
        var cellBg = new SolidColorBrush(dark ? Color.FromRgb(37, 39, 43) : Colors.White);
        var line = new SolidColorBrush(dark ? Color.FromRgb(68, 72, 79) : Color.FromRgb(210, 214, 220));
        var fg = new SolidColorBrush(dark ? Color.FromRgb(230, 230, 230) : Color.FromRgb(30, 30, 30));

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(95) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        int rIdx = 0;
        foreach (var (k, v) in rows)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var b1 = new Border { Background = cellBg, BorderBrush = line, BorderThickness = new Thickness(0, 0, 1, 1), Padding = new Thickness(6, 3, 4, 3), Child = new TextBlock { Text = k, Foreground = fg, FontSize = 11 } };
            var b2 = new Border { Background = cellBg, BorderBrush = line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(6, 3, 4, 3), Child = new TextBlock { Text = v, Foreground = fg, FontSize = 11 } };
            Grid.SetRow(b1, rIdx); Grid.SetColumn(b1, 0);
            Grid.SetRow(b2, rIdx); Grid.SetColumn(b2, 1);
            grid.Children.Add(b1); grid.Children.Add(b2);
            rIdx++;
        }

        _root.Children.Add(new Expander { Header = title, IsExpanded = expanded, Background = hdrBg, Foreground = fg, FontSize = 11, FontWeight = FontWeights.SemiBold, Content = grid });
    }
}
