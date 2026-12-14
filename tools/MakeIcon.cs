using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

/// <summary>畫出 Sound Finder 的圖示（深色圓角方塊＋喇叭），輸出多尺寸 .ico。用法：MakeIcon.exe 輸出路徑</summary>
static class MakeIcon
{
    static int Main(string[] args)
    {
        string path = args.Length > 0 ? args[0] : "app.ico";
        int[] sizes = { 16, 24, 32, 48, 64, 256 };
        var pngs = new List<byte[]>();
        foreach (int s in sizes) pngs.Add(Draw(s));

        using (var fs = File.Create(path))
        using (var w = new BinaryWriter(fs))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)0); w.Write((byte)0);
                w.Write((short)1); w.Write((short)32);
                w.Write(pngs[i].Length);
                w.Write(offset);
                offset += pngs[i].Length;
            }
            foreach (byte[] p in pngs) w.Write(p);
        }
        return 0;
    }

    static byte[] Draw(int s)
    {
        using (var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                float r = s * 0.22f;
                using (GraphicsPath box = Rounded(0.5f, 0.5f, s - 1f, s - 1f, r))
                using (var bg = new LinearGradientBrush(new PointF(0, 0), new PointF(0, s), Color.FromArgb(52, 44, 88), Color.FromArgb(18, 16, 32)))
                    g.FillPath(bg, box);
                // 喇叭
                using (var br = new SolidBrush(Color.FromArgb(255, 196, 77)))
                {
                    PointF[] sp = {
                        new PointF(0.16f*s,0.40f*s), new PointF(0.30f*s,0.40f*s), new PointF(0.48f*s,0.24f*s),
                        new PointF(0.48f*s,0.76f*s), new PointF(0.30f*s,0.60f*s), new PointF(0.16f*s,0.60f*s) };
                    g.FillPolygon(br, sp);
                }
                using (var pen = new Pen(Color.FromArgb(255, 196, 77), Math.Max(1.3f, s * 0.07f)))
                {
                    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                    g.DrawArc(pen, 0.40f*s, 0.34f*s, 0.32f*s, 0.32f*s, -50, 100);
                    if (s >= 24) g.DrawArc(pen, 0.34f*s, 0.20f*s, 0.60f*s, 0.60f*s, -48, 96);
                }
            }
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }
    }

    static GraphicsPath Rounded(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        float d = r * 2;
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
