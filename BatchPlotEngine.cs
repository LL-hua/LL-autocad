using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.PlottingServices;
using Autodesk.AutoCAD.Runtime;

namespace LLAcad;

public static class BatchPlotEngine
{
    [CommandMethod("LL_BATCH_PLOT", CommandFlags.Modal)]
    public static void BatchPlotCurrentSetup()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var ed = doc.Editor;
        var db = doc.Database;

        var pso = new PromptSelectionOptions { MessageForAdding = "\n请框选要批量打印的闭合图框 (直接回车自动识别全部 HDM_图框): " };
        var sel = ed.GetSelection(pso);
        if (sel.Status == PromptStatus.Cancel) return;

        var boxes = new List<Extents2d>();
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

            IEnumerable<ObjectId> ids = sel.Status == PromptStatus.OK
                ? sel.Value.GetObjectIds()
                : ms.Cast<ObjectId>();

            foreach (ObjectId id in ids)
            {
                if (id.IsErased || tr.GetObject(id, OpenMode.ForRead) is not Polyline pl) continue;
                if (!pl.Closed || pl.NumberOfVertices < 4) continue;
                if (!pl.Layer.Equals("HDM_图框", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var ext = pl.GeometricExtents;
                    if (ext.MaxPoint.X - ext.MinPoint.X > 1e-3 && ext.MaxPoint.Y - ext.MinPoint.Y > 1e-3)
                        boxes.Add(new Extents2d(ext.MinPoint.X, ext.MinPoint.Y, ext.MaxPoint.X, ext.MaxPoint.Y));
                }
                catch { }
            }
            tr.Commit();
        }

        if (boxes.Count == 0)
        {
            ed.WriteMessage("\n[LL-autocad] 未找到有效的闭合多段线图框。\n");
            return;
        }

        // 按施工图阅读顺序排序：从上到下按行分组，同排从左到右
        double avgH = boxes.Average(b => b.MaxPoint.Y - b.MinPoint.Y);
        var sorted = new List<Extents2d>();
        var remaining = boxes.OrderByDescending(b => b.MaxPoint.Y).ToList();
        while (remaining.Count > 0)
        {
            double topY = remaining[0].MaxPoint.Y;
            var row = remaining.Where(b => Math.Abs(b.MaxPoint.Y - topY) < avgH * 0.45).OrderBy(b => b.MinPoint.X).ToList();
            sorted.AddRange(row);
            foreach (var item in row) remaining.Remove(item);
        }

        string deviceName = "";
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var lm = LayoutManager.Current;
            var layout = (Layout)tr.GetObject(lm.GetLayoutId(lm.CurrentLayout), OpenMode.ForRead);
            deviceName = layout.PlotConfigurationName ?? "";
            tr.Commit();
        }

        bool isPdf = deviceName.IndexOf("PDF", StringComparison.OrdinalIgnoreCase) >= 0;
        string? outPdfPath = null;
        if (isPdf)
        {
            outPdfPath = CadDrawHelper.PickSaveFile("PDF 多页合并文件 (*.pdf)|*.pdf");
            if (string.IsNullOrEmpty(outPdfPath)) return;
            if (File.Exists(outPdfPath)) try { File.Delete(outPdfPath); } catch { }
        }

        short oldBgPlot = 0;
        try { oldBgPlot = Convert.ToInt16(Application.GetSystemVariable("BACKGROUNDPLOT")); Application.SetSystemVariable("BACKGROUNDPLOT", 0); } catch { }

        try
        {
            if (PlotFactory.ProcessPlotState != ProcessPlotState.NotPlotting)
            {
                ed.WriteMessage("\n[LL-autocad] 当前有正在进行的打印任务，请稍后再试。\n");
                return;
            }

            using var pe = PlotFactory.CreatePublishEngine();
            using var prog = new PlotProgressDialog(false, sorted.Count, true);
            prog.set_PlotMsgString(PlotMessageIndex.DialogTitle, "LL-autocad 批量打印");
            prog.set_PlotMsgString(PlotMessageIndex.CancelJobButtonMessage, "取消打印");
            prog.LowerPlotProgressRange = 0;
            prog.UpperPlotProgressRange = 100;
            prog.PlotProgressPos = 0;
            prog.OnBeginPlot();
            prog.IsVisible = true;

            pe.BeginPlot(prog, null);

            for (int i = 0; i < sorted.Count; i++)
            {
                if (prog.IsPlotCancelled) break;
                var box = sorted[i];

                using var tr = db.TransactionManager.StartTransaction();
                var lm = LayoutManager.Current;
                var layout = (Layout)tr.GetObject(lm.GetLayoutId(lm.CurrentLayout), OpenMode.ForRead);

                using var ps = new PlotSettings(layout.ModelType);
                ps.CopyFrom(layout);
                var psv = PlotSettingsValidator.Current;
                psv.RefreshLists(ps);
                psv.SetPlotCentered(ps, true);
                psv.SetUseStandardScale(ps, true);
                psv.SetStdScaleType(ps, StdScaleType.ScaleToFit);
                psv.SetPlotWindowArea(ps, box);
                psv.SetPlotType(ps, Autodesk.AutoCAD.DatabaseServices.PlotType.Window);
                using var pi = new PlotInfo { Layout = layout.ObjectId, OverrideSettings = ps };
                var piv = new PlotInfoValidator { MediaMatchingPolicy = MatchingPolicy.MatchEnabled };
                piv.Validate(pi);

                if (i == 0)
                    pe.BeginDocument(pi, doc.Name, null, 1, isPdf, isPdf ? outPdfPath : null);

                prog.OnBeginSheet();
                prog.LowerSheetProgressRange = 0;
                prog.UpperSheetProgressRange = 100;
                prog.SheetProgressPos = 0;

                using var ppi = new PlotPageInfo();
                pe.BeginPage(ppi, pi, i == sorted.Count - 1, null);
                pe.BeginGenerateGraphics(null);
                pe.EndGenerateGraphics(null);
                pe.EndPage(null);

                prog.SheetProgressPos = 100;
                prog.OnEndSheet();
                prog.PlotProgressPos = (i + 1) * 100 / sorted.Count;
                tr.Commit();
            }

            pe.EndDocument(null);
            pe.EndPlot(null);
            prog.OnEndPlot();

            ed.WriteMessage(isPdf
                ? $"\n[LL-autocad] 批量打印完成！已合并 {sorted.Count} 页至 PDF: {outPdfPath}\n"
                : $"\n[LL-autocad] 批量打印完成！已发送 {sorted.Count} 页至打印机 ({deviceName})。\n");
        }
        catch (System.Exception ex)
        {
            ed.WriteMessage($"\n[LL-autocad] 批量打印异常: {ex.Message}\n");
        }
        finally
        {
            try { Application.SetSystemVariable("BACKGROUNDPLOT", oldBgPlot); } catch { }
        }
    }
}

