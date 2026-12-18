using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DrawingAudit.UI
{
    internal static class IconFactory
    {
        public static BitmapSource CreateAuditIcon(int size)
        {
            DrawingVisual dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                double s = size;
                Brush navy = new SolidColorBrush(Color.FromRgb(15, 23, 42));
                Brush slate = new SolidColorBrush(Color.FromRgb(30, 58, 138));
                Brush white = Brushes.White;
                Brush green = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                Pen borderPen = new Pen(slate, s * 0.06);

                // Document sheet card
                Rect docRect = new Rect(s * 0.14, s * 0.10, s * 0.56, s * 0.74);
                dc.DrawRoundedRectangle(white, borderPen, docRect, s * 0.08, s * 0.08);

                // Header stripe
                dc.DrawRoundedRectangle(navy, null, new Rect(s * 0.14, s * 0.10, s * 0.56, s * 0.18), s * 0.06, s * 0.06);

                // Checklist lines
                Pen linePen = new Pen(new SolidColorBrush(Color.FromRgb(148, 163, 184)), Math.Max(1.0, s * 0.055));
                dc.DrawLine(linePen, new Point(s * 0.24, s * 0.40), new Point(s * 0.56, s * 0.40));
                dc.DrawLine(linePen, new Point(s * 0.24, s * 0.54), new Point(s * 0.52, s * 0.54));
                dc.DrawLine(linePen, new Point(s * 0.24, s * 0.68), new Point(s * 0.44, s * 0.68));

                // Green badge circle bottom-right
                Point center = new Point(s * 0.68, s * 0.70);
                double r = s * 0.24;
                dc.DrawEllipse(green, new Pen(white, Math.Max(1.0, s * 0.06)), center, r, r);

                // Checkmark inside badge
                Pen checkPen = new Pen(white, Math.Max(1.2, s * 0.075))
                {
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round,
                    LineJoin = PenLineJoin.Round
                };
                StreamGeometry geom = new StreamGeometry();
                using (StreamGeometryContext ctx = geom.Open())
                {
                    ctx.BeginFigure(new Point(center.X - r * 0.48, center.Y + r * 0.02), false, false);
                    ctx.LineTo(new Point(center.X - r * 0.10, center.Y + r * 0.40), true, false);
                    ctx.LineTo(new Point(center.X + r * 0.50, center.Y - r * 0.34), true, false);
                }
                geom.Freeze();
                dc.DrawGeometry(null, checkPen, geom);
            }

            RenderTargetBitmap bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(dv);
            bmp.Freeze();
            return bmp;
        }

        public static BitmapSource CreateRulesFolderIcon(int size)
        {
            DrawingVisual dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                double s = size;
                Brush amber = new SolidColorBrush(Color.FromRgb(245, 158, 11));
                Brush amberDark = new SolidColorBrush(Color.FromRgb(180, 83, 9));
                Brush slate = new SolidColorBrush(Color.FromRgb(30, 41, 59));

                // Folder tab + body
                dc.DrawRoundedRectangle(amberDark, null, new Rect(s * 0.12, s * 0.18, s * 0.34, s * 0.18), s * 0.06, s * 0.06);
                dc.DrawRoundedRectangle(amber, new Pen(amberDark, Math.Max(1.0, s * 0.05)), new Rect(s * 0.12, s * 0.28, s * 0.76, s * 0.54), s * 0.08, s * 0.08);

                // "{}" badge
                dc.DrawRoundedRectangle(slate, new Pen(Brushes.White, Math.Max(1.0, s * 0.05)), new Rect(s * 0.42, s * 0.42, s * 0.44, s * 0.34), s * 0.06, s * 0.06);
                Pen bracePen = new Pen(Brushes.White, Math.Max(1.0, s * 0.055));
                dc.DrawLine(bracePen, new Point(s * 0.52, s * 0.53), new Point(s * 0.76, s * 0.53));
                dc.DrawLine(bracePen, new Point(s * 0.52, s * 0.65), new Point(s * 0.70, s * 0.65));
            }

            RenderTargetBitmap bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(dv);
            bmp.Freeze();
            return bmp;
        }

        public static BitmapSource CreateReportIcon(int size)
        {
            DrawingVisual dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                double s = size;
                Brush blue = new SolidColorBrush(Color.FromRgb(37, 99, 235));
                Brush navy = new SolidColorBrush(Color.FromRgb(30, 41, 59));
                Brush light = new SolidColorBrush(Color.FromRgb(239, 246, 255));

                dc.DrawRoundedRectangle(light, new Pen(blue, Math.Max(1.0, s * 0.06)), new Rect(s * 0.12, s * 0.14, s * 0.76, s * 0.72), s * 0.08, s * 0.08);
                dc.DrawRoundedRectangle(navy, null, new Rect(s * 0.12, s * 0.14, s * 0.76, s * 0.18), s * 0.06, s * 0.06);

                // Bar chart columns
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(239, 68, 68)), null, new Rect(s * 0.24, s * 0.46, s * 0.12, s * 0.30));
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(245, 158, 11)), null, new Rect(s * 0.44, s * 0.38, s * 0.12, s * 0.38));
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(16, 185, 129)), null, new Rect(s * 0.64, s * 0.54, s * 0.12, s * 0.22));
            }

            RenderTargetBitmap bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(dv);
            bmp.Freeze();
            return bmp;
        }

        public static BitmapSource CreateBuildingCodeIcon(int size)
        {
            DrawingVisual dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                double s = size;
                Brush indigo = new SolidColorBrush(Color.FromRgb(79, 70, 229));
                Brush indigoDark = new SolidColorBrush(Color.FromRgb(49, 46, 129));
                Brush gold = new SolidColorBrush(Color.FromRgb(245, 158, 11));
                Brush white = Brushes.White;

                // Law code shield badge
                StreamGeometry shield = new StreamGeometry();
                using (StreamGeometryContext ctx = shield.Open())
                {
                    ctx.BeginFigure(new Point(s * 0.50, s * 0.10), true, true);
                    ctx.LineTo(new Point(s * 0.86, s * 0.22), true, true);
                    ctx.LineTo(new Point(s * 0.82, s * 0.60), true, true);
                    ctx.LineTo(new Point(s * 0.50, s * 0.88), true, true);
                    ctx.LineTo(new Point(s * 0.18, s * 0.60), true, true);
                    ctx.LineTo(new Point(s * 0.14, s * 0.22), true, true);
                }
                shield.Freeze();
                dc.DrawGeometry(indigo, new Pen(indigoDark, Math.Max(1.0, s * 0.055)), shield);

                // Section § / rule bars inside shield
                Pen goldPen = new Pen(gold, Math.Max(1.1, s * 0.065))
                {
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round
                };
                dc.DrawLine(goldPen, new Point(s * 0.32, s * 0.34), new Point(s * 0.68, s * 0.34));
                dc.DrawLine(goldPen, new Point(s * 0.32, s * 0.48), new Point(s * 0.58, s * 0.48));

                // White checkmark lower right
                Pen checkPen = new Pen(white, Math.Max(1.2, s * 0.075))
                {
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round,
                    LineJoin = PenLineJoin.Round
                };
                StreamGeometry chk = new StreamGeometry();
                using (StreamGeometryContext ctx = chk.Open())
                {
                    ctx.BeginFigure(new Point(s * 0.35, s * 0.63), false, false);
                    ctx.LineTo(new Point(s * 0.47, s * 0.74), true, false);
                    ctx.LineTo(new Point(s * 0.68, s * 0.52), true, false);
                }
                chk.Freeze();
                dc.DrawGeometry(null, checkPen, chk);
            }

            RenderTargetBitmap bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(dv);
            bmp.Freeze();
            return bmp;
        }
    }
}
