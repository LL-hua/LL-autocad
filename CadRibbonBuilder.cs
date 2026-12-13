using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Media.Imaging;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.Windows;

namespace LLAcad;

public static class CadRibbonBuilder
{
    private const string TabId = "LL_ACAD_HDM_TAB";

    public static void Build()
    {
        var ribbon = ComponentManager.Ribbon;
        if (ribbon == null) return;
        foreach (var t in ribbon.Tabs) if (t.Id == TabId) return;

        var tab = new RibbonTab { Title = "LL横断面", Id = TabId };
        var pMain = new RibbonPanelSource { Title = "横断面算量" };
        pMain.Items.Add(MakeBtn("横断面\n出图", "LL_HDM", true, Color.FromArgb(0, 120, 215), "打开横断面出图与收方计算面板"));
        pMain.Items.Add(MakeBtn("框选\n重算", "LL_RECALC", true, Color.FromArgb(16, 137, 62), "修改地面线、边坡或收方线后框选重算面积"));
        pMain.Items.Add(MakeBtn("导出锚点", "LL_EXPORT_ANCHORS", false, Color.FromArgb(202, 80, 16), "导出各断面桩号与基准坐标CSV"));
        tab.Panels.Add(new RibbonPanel { Source = pMain });

        var pJs = new RibbonPanelSource { Title = "脚本扩展" };
        pJs.Items.Add(MakeBtn("运行JS命令", "LL_JS", false, Color.FromArgb(107, 105, 214), "执行自定义JS绘图脚本"));
        pJs.Items.Add(MakeBtn("刷新脚本", "LL_RELOAD", false, Color.FromArgb(92, 107, 115), "热重载LL_CadScripts目录下的JS命令"));
        tab.Panels.Add(new RibbonPanel { Source = pJs });

        ribbon.Tabs.Add(tab);
    }

    private static RibbonButton MakeBtn(string text, string cmd, bool large, Color badgeColor, string tip)
    {
        int sz = large ? 32 : 16;
        var btn = new RibbonButton
        {
            Text = text,
            ShowText = true,
            ShowImage = true,
            Size = large ? RibbonItemSize.Large : RibbonItemSize.Standard,
            Orientation = large ? System.Windows.Controls.Orientation.Vertical : System.Windows.Controls.Orientation.Horizontal,
            CommandParameter = "\x1b\x1b" + cmd + " ",
            CommandHandler = new RelayCmd(),
            ToolTip = $"{tip} ({cmd})"
        };
        var img = MakeIcon(sz, badgeColor, text[0].ToString());
        if (large) btn.LargeImage = img; else btn.Image = img;
        return btn;
    }

    private static BitmapImage MakeIcon(int size, Color bg, string letter)
    {
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var br = new SolidBrush(bg);
            g.FillRectangle(br, 1, 1, size - 2, size - 2);
            using var f = new Font("Microsoft YaHei UI", size * 0.45f, FontStyle.Bold);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(letter, f, Brushes.White, new RectangleF(0, 0, size, size), sf);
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
                if (doc != null)
                {
                    Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView();
                    doc.SendStringToExecute(cmd, true, false, true);
                }
            }
        }
    }
}



