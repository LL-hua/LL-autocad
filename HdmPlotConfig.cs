using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
#if NET48
using System.Web.Script.Serialization;
#else
using System.Text.Json;
#endif

namespace LLAcad;

public enum AnnotationStyleMode
{
    DataBandBottom = 0,
    InPlaceSmart = 1
}

public enum GroundBandSampleMode
{
    MatchDesignPoints = 0,
    EqualInterval = 1,
    SurveyPoints = 2
}

public enum ElevationTextOrientation
{
    Vertical = 0,
    Horizontal = 1
}

public enum FrameLayoutMode
{
    Continuous = 0,
    A3Landscape = 1,
    A4Landscape = 2
}

public class HdmPlotConfig
{
    public string LastProjectName { get; set; } = "";
    public List<string> InterimSurveyFiles { get; set; } = new();
    public InterimLabelMode InterimLabelStyle { get; set; } = InterimLabelMode.CompactLatestAndTotal;
public double ClearDepth { get; set; } = 0.30;

    public double TitlePaperHeightMm { get; set; } = 5.0;
    public double DetailPaperHeightMm { get; set; } = 2.8;
    public double ScaleDenominator { get; set; } = 200.0;

    public string ShxFontName { get; set; } = "romans.shx";
    public string BigFontName { get; set; } = "gbcbig.shx";
    public double TextWidthFactor { get; set; } = 0.75;

    public AnnotationStyleMode StyleMode { get; set; } = AnnotationStyleMode.DataBandBottom;
    public GroundBandSampleMode GroundSampleMode { get; set; } = GroundBandSampleMode.EqualInterval;
    public double GroundEqualStepMeters { get; set; } = 2.0;

    public ElevationTextOrientation ElevOrientation { get; set; } = ElevationTextOrientation.Vertical;
    public FrameLayoutMode FrameMode { get; set; } = FrameLayoutMode.A3Landscape;
    public bool MultiColumnInFrame { get; set; } = true;
    public bool BottomToTop { get; set; } = true;

    public string FillPrefix { get; set; } = "填=";
    public string CutPrefix { get; set; } = "挖=";
    public string ClearPrefix { get; set; } = "清=";
    public string AreaUnit { get; set; } = "㎡";

    public string BandDesignHeader { get; set; } = "设计高程";
    public string BandWidthHeader { get; set; } = "设计宽度";
    public string BandGroundHeader { get; set; } = "地面高程";
    public string BandOffsetHeader { get; set; } = "偏距";

    public bool ShowStationAndArea { get; set; } = true;
    public bool ShowLayerAreas { get; set; } = false;
    public bool ShowCrossSlope { get; set; } = true;
    public bool ShowSlopeRatio { get; set; } = true;
    public bool ShowBandDesign { get; set; } = true;
    public bool ShowBandDesignWidth { get; set; } = true; // 新增：设计宽度行（可选）
    public bool ShowBandGround { get; set; } = true;
    public bool ShowBandOffset { get; set; } = true;
    public bool DrawGrid { get; set; } = true;
    public bool DrawGridTicks { get; set; } = true;
    public bool DrawCalcSheet { get; set; } = false;

    public double GridStepX { get; set; } = 2.0;
    public double GridStepY { get; set; } = 1.0;
    public double VerticalGapMeters { get; set; } = 3.5;
    public double FrameGapMeters { get; set; } = 12.0;

    public double ModelTitleTextHeight => Math.Max(0.05, TitlePaperHeightMm * ScaleDenominator / 1000.0);
    public double ModelDetailTextHeight => Math.Max(0.05, DetailPaperHeightMm * ScaleDenominator / 1000.0);

    public (double widthM, double heightM) GetFrameModelSize()
    {
        double k = ScaleDenominator / 1000.0;
        return FrameMode switch
        {
            FrameLayoutMode.A3Landscape => (420.0 * k, 297.0 * k),
            FrameLayoutMode.A4Landscape => (297.0 * k, 210.0 * k),
            _ => (0, 0)
        };
    }

    private static string GetConfigFilePath()
    {
        string dir = Path.GetDirectoryName(typeof(HdmPlotConfig).Assembly.Location) ?? AppContext.BaseDirectory;
        return Path.Combine(dir, "hdm_plot_config.json");
    }

    public static HdmPlotConfig Load()
    {
        try
        {
            string path = GetConfigFilePath();
            if (File.Exists(path))
            {
                string json = File.ReadAllText(path);
                #if NET48
                return new JavaScriptSerializer().Deserialize<HdmPlotConfig>(json) ?? new HdmPlotConfig();
#else
                return JsonSerializer.Deserialize<HdmPlotConfig>(json) ?? new HdmPlotConfig();
#endif
            }
        }
        catch { }
        return new HdmPlotConfig();
    }

    public void Save()
    {
        try
        {
            string path = GetConfigFilePath();
            #if NET48
            string json = new JavaScriptSerializer().Serialize(this);
#else
            string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
#endif
            File.WriteAllText(path, json);
        }
        catch { }
    }
}
