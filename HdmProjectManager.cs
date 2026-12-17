using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows.Forms;
using System.Xml.Linq;

namespace hengduanmian;

public class ProjectData
{
    public string SourceKey { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public AppConfig Config { get; set; } = new();
    public double[][] Pqx { get; set; } = Array.Empty<double[]>();
    public double[][] Sqx { get; set; } = Array.Empty<double[]>();
    public double[][] Kzb { get; set; } = Array.Empty<double[]>();
    public double[][] Mesh { get; set; } = Array.Empty<double[]>();
    public List<DuanMianShuJu> LeftWidths { get; set; } = new();
    public List<DuanMianShuJu> RightWidths { get; set; } = new();
    public List<BianPoDuanLuo> SlopeData { get; set; } = new();
    public double[][] LeftCrossfalls { get; set; } = Array.Empty<double[]>();
    public double[][] RightCrossfalls { get; set; } = Array.Empty<double[]>();
    public List<LeftJiegoucengConfig> LeftStructures { get; set; } = new();
    public List<RightJiegoucengConfig> RightStructures { get; set; } = new();
    public SectionCalculator? Calculator { get; set; }
    public List<MapRoadData> ExtraRoads { get; set; } = new();

    public double[][] RawXyz { get; set; } = Array.Empty<double[]>();
    public double[][] CurrentPqx { get; set; } = Array.Empty<double[]>();
    public string CurrentRoadName { get; set; } = "主线";
    public SectionCalculator? CurrentCalculator { get; set; }

    private readonly ConcurrentDictionary<string, SectionCalculator> _roadCalcCache = new();

    public SectionCalculator GetCalculatorForRoad(string? roadName)
    {
        if (string.IsNullOrWhiteSpace(roadName) || roadName == "主线" || roadName == DisplayName)
            return Calculator!;

        return _roadCalcCache.GetOrAdd(roadName!, rName =>
        {
            var extra = ExtraRoads.FirstOrDefault(r => r.Name.Equals(rName, StringComparison.OrdinalIgnoreCase));
            if (extra == null)
                throw new Exception($"未找到支线: {rName}");

            double[][] newMesh = LL.hua_Fs_Batch(extra.Pqx, RawXyz);
            return new SectionCalculator(
                newMesh, extra.Pqx, Sqx,
                LeftWidths, RightWidths, SlopeData,
                LeftCrossfalls, RightCrossfalls,
                LeftStructures, RightStructures,
                Config.ClearDepth);
        });
    }

    public double[][] GetPqxForRoad(string? roadName)
    {
        if (string.IsNullOrWhiteSpace(roadName) || roadName == "主线" || roadName == DisplayName)
            return Pqx;
        var extra = ExtraRoads.FirstOrDefault(r => r.Name.Equals(roadName, StringComparison.OrdinalIgnoreCase));
        return extra != null ? extra.Pqx : Pqx;
    }

    public void SwitchRoad(double[][] targetPqx, string roadName = "主线")
    {
        CurrentRoadName = roadName;
        CurrentPqx = targetPqx;
        CurrentCalculator = GetCalculatorForRoad(roadName);
    }

    public double[] Stations()
    {
        double[] arr = new double[Kzb.Length];
        for (int i = 0; i < Kzb.Length; i++) arr[i] = Kzb[i][0];
        return arr;
    }
}

public static class HdmProjectManager
{
    private static readonly ConcurrentDictionary<string, ProjectData> _cache = new(StringComparer.OrdinalIgnoreCase);

    public static void ClearCache(string? key = null)
    {
        if (string.IsNullOrWhiteSpace(key)) _cache.Clear();
        else _cache.TryRemove(key!, out _);
    }

    public static List<string> GetAvailableProjectNames()
    {
        string? xllDir = Path.GetDirectoryName(typeof(HdmProjectManager).Assembly.Location);
        if (string.IsNullOrEmpty(xllDir) || !Directory.Exists(xllDir))
            return new List<string>();

        return Directory.GetFiles(xllDir, "*.xlsx", SearchOption.TopDirectoryOnly)
            .Where(f => !Path.GetFileName(f).StartsWith("~$"))
            .Select(f => Path.GetFileNameWithoutExtension(f)!)
            .OrderBy(n => n)
            .ToList();
    }

    /// <summary>
    /// 解析 "项目名称" 或 "项目名称-路线名称"（仅在 xll 根目录查找，不扫子目录）
    /// </summary>
    public static (ProjectData project, string? roadName) ResolveProjectAndRoad(string name, bool forceReload = false)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new Exception(BuildAvailableTip("请传入项目名称！"));

        string trimmed = name.Trim();
        if (trimmed.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^5];

        string? xllDir = Path.GetDirectoryName(typeof(HdmProjectManager).Assembly.Location);
        if (string.IsNullOrEmpty(xllDir) || !Directory.Exists(xllDir))
            throw new Exception("无法定位插件所在目录。");

        // 1. 优先匹配完整文件名（兼容文件名本身含 '-' 的项目，如 ccecc-73.xlsx）
        string exactFile = Path.Combine(xllDir, trimmed + ".xlsx");
        if (File.Exists(exactFile))
        {
            return (LoadCachedFile(exactFile, forceReload), null);
        }

        // 2. 尝试按最后一个 '-' 拆分为 "项目名称" + "路线名称"
        int dashIdx = trimmed.LastIndexOf('-');
        if (dashIdx > 0 && dashIdx < trimmed.Length - 1)
        {
            string projPart = trimmed[..dashIdx].Trim();
            string roadPart = trimmed[(dashIdx + 1)..].Trim();
            string projFile = Path.Combine(xllDir, projPart + ".xlsx");
            if (File.Exists(projFile))
            {
                var pd = LoadCachedFile(projFile, forceReload);
                if (!pd.ExtraRoads.Any(r => r.Name.Equals(roadPart, StringComparison.OrdinalIgnoreCase)))
                {
                    string roads = pd.ExtraRoads.Count > 0
                        ? string.Join(" | ", pd.ExtraRoads.Select(r => r.Name))
                        : "无支线";
                    throw new Exception($"项目 [{projPart}] 中找不到支线 [{roadPart}]（可用支线: {roads}）");
                }
                return (pd, roadPart);
            }
        }

        throw new Exception(BuildAvailableTip($"找不到项目 [{name}]！"));
    }

    private static ProjectData LoadCachedFile(string fullPath, bool forceReload)
    {
        fullPath = Path.GetFullPath(fullPath);
        if (forceReload) _cache.TryRemove(fullPath, out _);
        return _cache.GetOrAdd(fullPath, LoadFromXlsxFile);
    }

    private static string BuildAvailableTip(string prefix)
    {
        var names = GetAvailableProjectNames();
        return names.Count > 0
            ? $"{prefix} 当前可用项目: {string.Join(" | ", names)}"
            : $"{prefix} 请将 .xlsx 项目文件放入插件所在根目录。";
    }

    private static ProjectData LoadFromXlsxFile(string xlsxPath)
    {
        using var xlsx = new XlsxReader(xlsxPath);
        return BuildProjectData(xlsx.ReadSheet,
            xlsx.HasSheet("其它线路") ? xlsx.ReadSheet("其它线路") : null,
            xlsx.HasSheet("配置") ? xlsx.ReadSheet("配置") : null,
            xlsxPath, Path.GetFileNameWithoutExtension(xlsxPath)!);
    }

    private static ProjectData BuildProjectData(
        Func<string, List<Dictionary<int, string>>> getSheet,
        List<Dictionary<int, string>>? extraRows,
        List<Dictionary<int, string>>? cfgRows,
        string sourceKey, string displayName)
    {
        var data = new ProjectData { SourceKey = sourceKey, DisplayName = displayName, Config = ReadConfig(cfgRows) };
        data.Pqx = ReadMatrix(getSheet("平曲线"), 8);
        data.Sqx = ReadMatrix(getSheet("竖曲线"), 3);
        data.Kzb = ReadMatrix(getSheet("桩号"), 1);
        double[][] xyz = ReadMatrix(getSheet("原地面"), 3);
        data.LeftWidths = ReadWidths(getSheet("左板块"));
        data.RightWidths = ReadWidths(getSheet("右板块"));
        data.SlopeData = ReadSlope(getSheet("边坡"));
        data.LeftStructures = ReadLeftStructures(getSheet("左结构层"));
        data.RightStructures = ReadRightStructures(getSheet("右结构层"));
        data.LeftCrossfalls = ReadMatrix(getSheet("左结构层横坡"), 2);
        data.RightCrossfalls = ReadMatrix(getSheet("右结构层横坡"), 2);
        data.ExtraRoads = ReadExtraRoads(extraRows);

        data.Mesh = LL.hua_Fs_Batch(data.Pqx, xyz);
        data.Calculator = new SectionCalculator(
            data.Mesh, data.Pqx, data.Sqx,
            data.LeftWidths, data.RightWidths, data.SlopeData,
            data.LeftCrossfalls, data.RightCrossfalls,
            data.LeftStructures, data.RightStructures, data.Config.ClearDepth);

        data.RawXyz = xyz;
        data.SwitchRoad(data.Pqx, "主线");
        return data;
    }

    private static List<MapRoadData> ReadExtraRoads(List<Dictionary<int, string>>? rows)
    {
        var result = new List<MapRoadData>();
        if (rows == null) return result;
        string? curName = null;
        var curPqx = new List<double[]>();
        foreach (var row in rows)
        {
            if (IsEmptyRow(row)) continue;
            string name = GetString(row, 0).Trim();
            if (!string.IsNullOrEmpty(name))
            {
                if (curName != null && curPqx.Count > 0) result.Add(new MapRoadData(curName, curPqx.ToArray()));
                curName = name; curPqx.Clear();
            }
            if (curName == null) continue;
            double[] d = new double[8];
            bool ok = true;
            for (int j = 0; j < 8; j++)
            {
                if (!row.TryGetValue(j + 1, out string? v) || !double.TryParse(v?.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out d[j]))
                { ok = false; break; }
            }
            if (ok && !(d[0] == 0 && d[1] == 0 && d[2] == 0)) curPqx.Add(d);
        }
        if (curName != null && curPqx.Count > 0) result.Add(new MapRoadData(curName, curPqx.ToArray()));
        return result;
    }

    private static double[][] ReadMatrix(List<Dictionary<int, string>> rows, int cols)
    {
        var list = new List<double[]>();
        foreach (var row in rows)
        {
            if (IsEmptyRow(row)) continue;
            double[] d = new double[cols];
            for (int j = 0; j < cols; j++) d[j] = GetDouble(row, j);
            list.Add(d);
        }
        return list.ToArray();
    }

    private static List<DuanMianShuJu> ReadWidths(List<Dictionary<int, string>> rows)
    {
        var list = new List<DuanMianShuJu>();
        foreach (var row in rows)
        {
            if (IsEmptyRow(row)) continue;
            var d = new DuanMianShuJu { ZhuangHao = GetDouble(row, 0) };
            int maxKey = row.Keys.Count > 0 ? row.Keys.Max() : 0;
            for (int j = 1; j + 1 <= maxKey; j += 2)
            {
                if (IsCellEmpty(row, j) && IsCellEmpty(row, j + 1)) break;
                d.BanKuaiJiHe.Add(new[] { GetDouble(row, j), GetDouble(row, j + 1) });
            }
            list.Add(d);
        }
        return list;
    }

    private static List<BianPoDuanLuo> ReadSlope(List<Dictionary<int, string>> rows)
    {
        var result = new List<BianPoDuanLuo>();
        BianPoDuanLuo? cur = null;
        foreach (var row in rows)
        {
            if (IsEmptyRow(row)) continue;
            double? k1 = TryGetDouble(row, 0), k2 = TryGetDouble(row, 1);
            string type = GetString(row, 2).Trim().ToLowerInvariant(), dispStr = GetString(row, 3);
            if (k1.HasValue && k2.HasValue) { cur = new BianPoDuanLuo { QiShiZhuangHao = k1.Value, JieShuZhuangHao = k2.Value }; result.Add(cur); }
            if (cur == null) continue;
            double[][] disp = ParseDisp(dispStr);
            if (type == "leftfill") cur.ZuoTian = disp;
            else if (type == "leftcut") cur.ZuoWa = disp;
            else if (type == "rightfill") cur.YouTian = disp;
            else if (type == "rightcut") cur.YouWa = disp;
        }
        return result;
    }

    private static double[][] ParseDisp(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return Array.Empty<double[]>();
        var nums = s.Split(',').Select(p => p.Trim()).Where(t => t.Length > 0).Select(t => double.Parse(t, CultureInfo.InvariantCulture)).ToList();
        double[][] m = new double[nums.Count / 2][];
        for (int i = 0; i < m.Length; i++) m[i] = new[] { nums[i * 2], nums[i * 2 + 1] };
        return m;
    }

    private static List<LeftJiegoucengConfig> ReadLeftStructures(List<Dictionary<int, string>> rows)
        => rows.Where(r => !IsEmptyRow(r)).Select(r => new LeftJiegoucengConfig {
            StartStation = GetDouble(r, 0), EndStation = GetDouble(r, 1), LayerIndex = (int)GetDouble(r, 2),
            LayerName = GetString(r, 3).Trim(), Thickness = GetDouble(r, 4), InnerStepWidth = GetDouble(r, 5),
            InnerSlope = GetDouble(r, 6), OuterStepWidth = GetDouble(r, 7), OuterSlope = GetDouble(r, 8)
        }).ToList();

    private static List<RightJiegoucengConfig> ReadRightStructures(List<Dictionary<int, string>> rows)
        => rows.Where(r => !IsEmptyRow(r)).Select(r => new RightJiegoucengConfig {
            StartStation = GetDouble(r, 0), EndStation = GetDouble(r, 1), LayerIndex = (int)GetDouble(r, 2),
            LayerName = GetString(r, 3).Trim(), Thickness = GetDouble(r, 4), InnerStepWidth = GetDouble(r, 5),
            InnerSlope = GetDouble(r, 6), OuterStepWidth = GetDouble(r, 7), OuterSlope = GetDouble(r, 8)
        }).ToList();

    private static AppConfig ReadConfig(List<Dictionary<int, string>>? rows)
    {
        var cfg = new AppConfig();
        if (rows == null) return cfg;
        foreach (var r in rows)
        {
            string k = GetString(r, 0).Trim(), v = GetString(r, 1).Trim();
            if (k == "ClearDepth" && double.TryParse(v, NumberStyles.Any, CultureInfo.InvariantCulture, out double cd)) cfg.ClearDepth = cd;
            else if (k == "XyzRows" && int.TryParse(v, out int xr)) cfg.XyzRows = xr;
            else if (k == "XyzCols" && int.TryParse(v, out int xc)) cfg.XyzCols = xc;
        }
        return cfg;
    }

    private static bool IsEmptyRow(Dictionary<int, string> r) => r == null || r.Count == 0 || r.Values.All(string.IsNullOrWhiteSpace);
    private static bool IsCellEmpty(Dictionary<int, string> r, int i) => !r.TryGetValue(i, out string? v) || string.IsNullOrWhiteSpace(v);
    private static double GetDouble(Dictionary<int, string> r, int i) => r.TryGetValue(i, out string? v) && double.TryParse(v.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out double d) ? d : 0;
    private static double? TryGetDouble(Dictionary<int, string> r, int i) => r.TryGetValue(i, out string? v) && double.TryParse(v.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out double d) ? d : null;
    private static string GetString(Dictionary<int, string> r, int i) => r.TryGetValue(i, out string? v) ? v : "";
}

internal sealed class XlsxReader : IDisposable
{
    private readonly ZipArchive _zip;
    private readonly Dictionary<string, string> _sheetNameToPath = new();
    private readonly List<string> _sharedStrings = new();

    public XlsxReader(string xlsxPath)
    {
        _zip = ZipFile.OpenRead(xlsxPath);
        LoadWorkbook();
        LoadSharedStrings();
    }

    private void LoadWorkbook()
    {
        var rIdToName = new Dictionary<string, string>();
        XDocument doc = ParseXml("xl/workbook.xml");
        XNamespace rNs = "http://openxmlformats.org";
        foreach (var el in doc.Descendants().Where(e => e.Name.LocalName == "sheet"))
        {
            string? name = el.Attribute("name")?.Value;
            string? rId = el.Attributes().FirstOrDefault(a => a.Name.LocalName == "id")?.Value;
            if (name != null && name.Length > 0 && rId != null && rId.Length > 0) rIdToName[rId] = name;
        }
        XDocument relDoc = ParseXml("xl/_rels/workbook.xml.rels");
        foreach (var el in relDoc.Descendants().Where(e => e.Name.LocalName == "Relationship"))
        {
            string? id = el.Attribute("Id")?.Value, target = el.Attribute("Target")?.Value;
            if (id != null && target != null && rIdToName.TryGetValue(id, out string? name))
            {
                target = target.TrimStart('/');
                if (!target.StartsWith("xl/")) target = "xl/" + target;
                _sheetNameToPath[name] = target;
            }
        }
    }

    private void LoadSharedStrings()
    {
        if (_zip.GetEntry("xl/sharedStrings.xml") == null) return;
        try
        {
            XDocument doc = ParseXml("xl/sharedStrings.xml");
            foreach (var si in doc.Descendants().Where(e => e.Name.LocalName == "si"))
                _sharedStrings.Add(string.Concat(si.Descendants().Where(e => e.Name.LocalName == "t").Select(t => t.Value)));
        }
        catch { }
    }

    public bool HasSheet(string sheetName) => _sheetNameToPath.ContainsKey(sheetName);
    public List<Dictionary<int, string>> ReadSheet(string sheetName)
    {
        if (!_sheetNameToPath.TryGetValue(sheetName, out string? path))
            throw new Exception("找不到 sheet: " + sheetName);
        var rows = new List<Dictionary<int, string>>();
        foreach (var row in ParseXml(path).Descendants().Where(e => e.Name.LocalName == "row"))
        {
            if (row.Attribute("r")?.Value == "1") continue;
            var map = new Dictionary<int, string>();
            foreach (var c in row.Elements().Where(e => e.Name.LocalName == "c"))
            {
                int colIdx = ColRefToIndex(c.Attribute("r")?.Value);
                string? val = ReadCellValue(c, c.Attribute("t")?.Value);
                if (!string.IsNullOrEmpty(val)) map[colIdx] = val ?? "";
            }
            rows.Add(map);
        }
        return rows;
    }

    private string? ReadCellValue(XElement c, string? type)
    {
        if (type == "inlineStr")
        {
            var isEl = c.Elements().FirstOrDefault(e => e.Name.LocalName == "is");
            return isEl != null ? string.Concat(isEl.Descendants().Where(e => e.Name.LocalName == "t").Select(t => t.Value)) : null;
        }
        var vEl = c.Elements().FirstOrDefault(e => e.Name.LocalName == "v");
        if (vEl == null) return null;
        string v = vEl!.Value;
        if (type == "s" && int.TryParse(v.Trim(), out int idx))
            return (idx >= 0 && idx < _sharedStrings.Count) ? _sharedStrings[idx] : "";
        return v!;
    }

    private static int ColRefToIndex(string? refStr)
    {
        if (string.IsNullOrEmpty(refStr)) return 0;
        int col = 0;
        foreach (char ch in refStr)
            if (ch >= 'A' && ch <= 'Z') col = col * 26 + (ch - 'A' + 1); else break;
        return col - 1;
    }

    private XDocument ParseXml(string path)
    {
        var entry = _zip.GetEntry(path) ?? throw new FileNotFoundException("找不到 zip 内文件: " + path);
        using Stream stream = entry.Open();
        return XDocument.Load(stream);
    }

    public void Dispose() => _zip.Dispose();
}







