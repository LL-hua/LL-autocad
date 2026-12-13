using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;

namespace hengduanmian;

public class AppConfig
{
    public const double DEFAULT_CLEAR_DEPTH = -0.3;
    public const int DEFAULT_XYZ_ROWS = 35;
    public const int DEFAULT_XYZ_COLS = 60;

    public double ClearDepth { get; set; } = DEFAULT_CLEAR_DEPTH;
    public int XyzRows { get; set; } = DEFAULT_XYZ_ROWS;
    public int XyzCols { get; set; } = DEFAULT_XYZ_COLS;
}

public class DuanMianShuJu
{
    public double ZhuangHao { get; set; }
    public List<double[]> BanKuaiJiHe { get; set; } = new();
}

public class LuJiCheDaoJieGuoBao
{
    public double[][] ZuoCeCheDaoJueDui { get; set; } = Array.Empty<double[]>();
    public double[][] YouCeCheDaoJueDui { get; set; } = Array.Empty<double[]>();
    public double[][] ZuoBanKuai { get; set; } = Array.Empty<double[]>();
    public double[][] YouBanKuai { get; set; } = Array.Empty<double[]>();
}

public class BianPoDuanLuo
{
    public double QiShiZhuangHao { get; set; }
    public double JieShuZhuangHao { get; set; }
    public double[][] ZuoTian { get; set; } = Array.Empty<double[]>();
    public double[][] ZuoWa { get; set; } = Array.Empty<double[]>();
    public double[][] YouTian { get; set; } = Array.Empty<double[]>();
    public double[][] YouWa { get; set; } = Array.Empty<double[]>();
}

public class BianPoHouXuanBao
{
    public double[][] ZuoTianJueDui { get; set; } = Array.Empty<double[]>();
    public double[][] ZuoWaJueDui { get; set; } = Array.Empty<double[]>();
    public double[][] YouTianJueDui { get; set; } = Array.Empty<double[]>();
    public double[][] YouWaJueDui { get; set; } = Array.Empty<double[]>();
}

public class LeftJiegoucengConfig
{
    public double StartStation { get; set; }
    public double EndStation { get; set; }
    public int LayerIndex { get; set; }
    public string LayerName { get; set; } = "";
    public double Thickness { get; set; }
    public double InnerStepWidth { get; set; }
    public double InnerSlope { get; set; }
    public double OuterStepWidth { get; set; }
    public double OuterSlope { get; set; }
}

public class RightJiegoucengConfig
{
    public double StartStation { get; set; }
    public double EndStation { get; set; }
    public int LayerIndex { get; set; }
    public string LayerName { get; set; } = "";
    public double Thickness { get; set; }
    public double InnerStepWidth { get; set; }
    public double InnerSlope { get; set; }
    public double OuterStepWidth { get; set; }
    public double OuterSlope { get; set; }
}

public class SectionResult
{
    public double Station { get; set; }
    public double CenterY { get; set; }

    public double[] LOuter { get; set; } = Array.Empty<double>();
    public double[] ROuter { get; set; } = Array.Empty<double>();
    public double[] LToe { get; set; } = Array.Empty<double>();
    public double[] RToe { get; set; } = Array.Empty<double>();

    public double[][] Ground { get; set; } = Array.Empty<double[]>();
    public double[][] Cleared { get; set; } = Array.Empty<double[]>();
    public double[][] Design { get; set; } = Array.Empty<double[]>();
    public double[][] LeftSubgrade { get; set; } = Array.Empty<double[]>();
    public double[][] RightSubgrade { get; set; } = Array.Empty<double[]>();
    public List<double[][]> Layers { get; set; } = new();

    public double[][] LeftSlabs { get; set; } = Array.Empty<double[]>();
    public double[][] RightSlabs { get; set; } = Array.Empty<double[]>();

    public double[][] LeftSlopeRaw { get; set; } = Array.Empty<double[]>();
    public double[][] LeftSlopeTrimmed { get; set; } = Array.Empty<double[]>();
    public double[][] RightSlopeRaw { get; set; } = Array.Empty<double[]>();
    public double[][] RightSlopeTrimmed { get; set; } = Array.Empty<double[]>();

    public double FillArea { get; set; }
    public double CutArea { get; set; }
    public double ClearArea { get; set; }
    public List<string> LayerAreas { get; set; } = new();

    public double[] Bounds { get; set; } = Array.Empty<double>();
    public List<LLAcad.InterimPeriodResult> InterimPeriods { get; set; } = new();
}

public class ComputeResult
{
    public bool Success { get; set; }
    public SectionResult? Result { get; set; }
    public string ErrorMessage { get; set; } = "";
}

public class MapRoadData
{
    public string Name { get; set; }
    public double[][] Pqx { get; set; }

    public MapRoadData(string name, double[][] pqx)
    {
        Name = name;
        Pqx = pqx;
    }
}
