using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Internal;
using Autodesk.AutoCAD.Runtime;
using Jint;

[assembly: ExtensionApplication(typeof(LLAcad.CadPluginApp))]

namespace LLAcad;

public sealed class CadPluginApp : IExtensionApplication
{
    private static readonly HashSet<string> _cmds = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<CommandCallback> _keepAlive = new();

    public void Initialize() { AppDomain.CurrentDomain.AssemblyResolve += (_, a) => { var n = new System.Reflection.AssemblyName(a.Name).Name + ".dll"; using var s = typeof(CadPluginApp).Assembly.GetManifestResourceStream("Embedded." + n); if (s == null) return null; var b = new byte[s.Length]; s.Read(b, 0, b.Length); return System.Reflection.Assembly.Load(b); }; Application.Idle += OnFirstIdle;
         }
    public void Terminate() { }

    private static void OnFirstIdle(object? sender, EventArgs e)
    {
        Application.Idle -= OnFirstIdle;
        try
        {
            EnsureTemplates();
            CadRibbonBuilder.Build();
            Application.SystemVariableChanged += (_, sv) => { if (sv.Name.Equals("WSCURRENT", StringComparison.OrdinalIgnoreCase)) CadRibbonBuilder.Build(); };
            int n = RegisterAll();
            Application.DocumentManager.MdiActiveDocument?.Editor.WriteMessage(
                $"\n[LL-autocad] 已就绪，注册 {n} 个 JS 命令: {string.Join(", ", _cmds)}（输入 LL_RELOAD 热刷新）\n");
        }
        catch (System.Exception ex)
        {
            Application.DocumentManager.MdiActiveDocument?.Editor.WriteMessage($"\n[LL-autocad] 初始化警告: {ex.Message}\n");
        }
    }

    [CommandMethod("LL_RELOAD")]
    public static void Reload()
    {
        EnsureTemplates();
        int n = RegisterAll();
        Application.DocumentManager.MdiActiveDocument?.Editor.WriteMessage($"\n[LL-autocad] 已刷新 {n} 个命令: {string.Join(", ", _cmds)}\n");
    }

    [CommandMethod("LL_JS", CommandFlags.Modal | CommandFlags.Session)]
    public static void RunPrompt()
    {
        RegisterAll();
        var ed = Application.DocumentManager.MdiActiveDocument?.Editor;
        if (ed == null) return;
        var r = ed.GetString($"\n请输入 JS 命令 ({string.Join("/", _cmds)}): ");
        if (r.Status == PromptStatus.OK && !string.IsNullOrWhiteSpace(r.StringResult))
            Dispatch(r.StringResult.Trim());
    }

    private static string GetDir()
    {
        string d = Path.Combine(Path.GetDirectoryName(typeof(CadPluginApp).Assembly.Location) ?? "", "LL_CadScripts");
        if (!Directory.Exists(d)) Directory.CreateDirectory(d);
        return d;
    }

    private static int RegisterAll()
    {
        foreach (string f in Directory.GetFiles(GetDir(), "*.js"))
        {
            foreach (Match m in Regex.Matches(File.ReadAllText(f, Encoding.UTF8), @"//\s*@cad_cmd\s+([a-zA-Z_][a-zA-Z0-9_]*)"))
            {
                string cmd = m.Groups[1].Value.Trim().ToUpperInvariant();
                if (_cmds.Contains(cmd)) continue;
                CommandCallback cb = () => Dispatch(cmd);
                _keepAlive.Add(cb);
                Utils.AddCommand("LL_ACAD_JS", cmd, cmd, CommandFlags.Modal | CommandFlags.Session, cb);
                _cmds.Add(cmd);
            }
        }
        return _cmds.Count;
    }

    private static void Dispatch(string cmd)
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        try { RunJint(doc, GetDir(), cmd); }
        catch (System.Exception ex) { doc.Editor.WriteMessage($"\n[LL-autocad] {cmd} 出错: {ex.Message}\n"); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunJint(Document doc, string dir, string cmd)
    {
        var ed = doc.Editor;
        var eng = new Engine(o => o.TimeoutInterval(TimeSpan.FromSeconds(30)).LimitRecursion(128));

        eng.SetValue("LL", new
        {
            log = new Action<object>(m => ed.WriteMessage("\n" + (m?.ToString() ?? "") + "\n")),
            cad = new
            {
                layer = new Action<string, int>((n, c) => CadDrawHelper.WithTx(doc, (tr, _, lt) => CadDrawHelper.GetLayer(tr, lt, n, (short)(c == 0 ? 7 : c)))),
                line = new Action<double, double, double, double, string>((x1, y1, x2, y2, l) => CadDrawHelper.WithTx(doc, (tr, ms, lt) => { var e = new Line(new Point3d(x1, y1, 0), new Point3d(x2, y2, 0)) { LayerId = CadDrawHelper.GetLayer(tr, lt, l) }; ms.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true); })),
                pline = new Action<double[][], string, bool>((pts, l, cl) => CadDrawHelper.WithTx(doc, (tr, ms, lt) => { var e = new Polyline { Closed = cl, LayerId = CadDrawHelper.GetLayer(tr, lt, l) }; for (int i = 0; i < pts.Length; i++) e.AddVertexAt(i, new Point2d(pts[i][0], pts[i][1]), 0, 0, 0); ms.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true); })),
                circle = new Action<double, double, double, string>((x, y, r, l) => CadDrawHelper.WithTx(doc, (tr, ms, lt) => { var e = new Circle(new Point3d(x, y, 0), Vector3d.ZAxis, r) { LayerId = CadDrawHelper.GetLayer(tr, lt, l) }; ms.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true); })),
                point = new Action<double, double, double, string>((x, y, z, l) => CadDrawHelper.WithTx(doc, (tr, ms, lt) => { var e = new DBPoint(new Point3d(x, y, z)) { LayerId = CadDrawHelper.GetLayer(tr, lt, l) }; ms.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true); })),
                text = new Action<string, double, double, double, string, double, int>((t, x, y, h, l, rot, al) => CadDrawHelper.WithTx(doc, (tr, ms, lt) => { var tx = new DBText { TextString = t, Height = h <= 0 ? 2.5 : h, Rotation = rot * Math.PI / 180.0, Position = new Point3d(x, y, 0), LayerId = CadDrawHelper.GetLayer(tr, lt, l) }; if (al != 0) { tx.HorizontalMode = (al == 1 || al == 4) ? TextHorizontalMode.TextCenter : (al == 2 ? TextHorizontalMode.TextRight : TextHorizontalMode.TextLeft); tx.VerticalMode = al == 4 ? TextVerticalMode.TextVerticalMid : TextVerticalMode.TextBase; tx.AlignmentPoint = new Point3d(x, y, 0); } ms.AppendEntity(tx); tr.AddNewlyCreatedDBObject(tx, true); })),
                pickPoint = new Func<string, object?>(pr => { var r = ed.GetPoint(string.IsNullOrWhiteSpace(pr) ? "\n请指定点: " : "\n" + pr + " "); return r.Status == PromptStatus.OK ? new { x = r.Value.X, y = r.Value.Y, z = r.Value.Z } : null; }),
                pickString = new Func<string, string?>(pr => { var r = ed.GetString(string.IsNullOrWhiteSpace(pr) ? "\n请输入: " : "\n" + pr + " "); return r.Status == PromptStatus.OK ? r.StringResult : null; }),
                pickNumber = new Func<string, double>(pr => { var r = ed.GetDouble(string.IsNullOrWhiteSpace(pr) ? "\n请输入数字: " : "\n" + pr + " "); return r.Status == PromptStatus.OK ? r.Value : double.NaN; }),
                select = new Func<object[]>(() => CadDrawHelper.SelectEntities(doc)),
                zoomExtents = new Action(() => doc.SendStringToExecute("_ZOOM _E ", true, false, false)),
                cmd = new Action<string>(s => doc.SendStringToExecute(s.EndsWith(" ") ? s : s + " ", true, false, false))
            },
            geom = new
            {
                offset = new Func<double[][], double, bool, double[][][]>(CadGeomEngine.Offset),
                intersect = new Func<double[][], double[][], int, double[][]>(CadGeomEngine.Intersect),
                closest = new Func<double[][], double, double, bool, object>(CadGeomEngine.Closest),
                pointAt = new Func<double[][], double, object>(CadGeomEngine.PointAt),
                split = new Func<double[][], double[][], double[][][]>(CadGeomEngine.Split),
                boolArea = new Func<double[][], double[][], string, double>(CadGeomEngine.BoolArea)
            },
            survey = new
            {
                k2str = new Func<double, string>(hengduanmian.LL.hua_Num2K),
                str2k = new Func<string, double>(s => double.Parse(Regex.Replace(s, "^[A-Za-z]+", "").Replace("+", ""))),
                polyArea = new Func<double[][], double>(hengduanmian.LL.hua_PolygonArea),
                offsetPline = new Func<double[][], double, double[][]>(hengduanmian.LL.hua_OffsetPolyline)
            },
            file = new
            {
                pickOpen = new Func<string, string?>(CadDrawHelper.PickOpenFile),
                pickSave = new Func<string, string?>(CadDrawHelper.PickSaveFile),
                readLines = new Func<string, string[]>(p => File.ReadAllLines(p, Encoding.UTF8)),
                writeText = new Action<string, string>((p, c) => File.WriteAllText(p, c, new UTF8Encoding(false)))
            }
        });

        foreach (string f in Directory.GetFiles(dir, "*.js"))
            eng.Execute(File.ReadAllText(f, Encoding.UTF8));
        eng.Invoke(cmd);
    }

    private static void EnsureTemplates()
    {
        string dir = GetDir();
        string jsCfg = Path.Combine(dir, "jsconfig.json");
        if (!File.Exists(jsCfg))
            File.WriteAllText(jsCfg, "{\"compilerOptions\":{\"target\":\"ES6\",\"checkJs\":false},\"include\":[\"*.js\",\"*.d.ts\"]}", new UTF8Encoding(false));

        string dts = Path.Combine(dir, "ll-cad.d.ts");
        if (!File.Exists(dts))
            File.WriteAllText(dts, @"declare namespace LL {
  function log(msg: any): void;
  namespace cad {
    function layer(name: string, color?: number): void;
    function line(x1: number, y1: number, x2: number, y2: number, layer?: string): void;
    function pline(pts: number[][], layer?: string, closed?: boolean): void;
    function circle(x: number, y: number, r: number, layer?: string): void;
    function point(x: number, y: number, z?: number, layer?: string): void;
    function text(txt: string, x: number, y: number, h?: number, layer?: string, rot?: number, align?: number): void;
    function pickPoint(prompt?: string): { x: number; y: number; z: number } | null;
    function pickString(prompt?: string): string | null;
    function pickNumber(prompt?: string): number;
    function select(): any[];
    function zoomExtents(): void;
    function cmd(command: string): void;
  }
  namespace geom {

function offset(pts: number[][], dist: number, closed?: boolean): number[][][];
function intersect(pts1: number[][], pts2: number[][], mode?: number): number[][];
function closest(pts: number[][], x: number, y: number, extend?: boolean): { x: number; y: number; dist: number; station: number };
function pointAt(pts: number[][], station: number): { x: number; y: number; angle: number };
function split(pts: number[][], splitPts: number[][]): number[][][];
function boolArea(poly1: number[][], poly2: number[][], op?: string): number;
}
namespace survey {
function k2str(k: number): string;
function str2k(s: string): number;
function polyArea(pts: number[][]): number;
function offsetPline(pts: number[][], offset: number): number[][];
}
namespace file {
function pickOpen(filter?: string): string | null;
function pickSave(filter?: string): string | null;
function readLines(path: string): string[];
function writeText(path: string, content: string): void;
}
}", new UTF8Encoding(false));
string sample = Path.Combine(dir, "cad_tools.js");
if (!File.Exists(sample))
File.WriteAllText(sample, @"/// <reference path=""./ll-cad.d.ts"" />
// @cad_cmd LL_ZB 连续点选屏幕标注测量坐标(X北/Y东)
function LL_ZB() {
while (true) {
var pt = LL.cad.pickPoint(""请点击标注点 (按ESC结束):"");
if (!pt) break;
LL.cad.text(""X="" + pt.y.toFixed(3) + "" Y="" + pt.x.toFixed(3), pt.x, pt.y, 2.5, ""坐标标注"", 0, 0);
}
}
", new UTF8Encoding(false));
}
}
