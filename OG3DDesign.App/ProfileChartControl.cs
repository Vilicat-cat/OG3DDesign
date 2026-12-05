using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OG3DDesign.Core;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace OG3DDesign.App;

// Gráfico del perfil de terreno (fase 2): sección altimétrica a lo largo de
// la línea marcada en el mapa. Los huecos (NaN = sin puntos cerca) rompen
// la línea en vez de inventar cota. Fase 3: si hay un diseño calculado, el
// plano se dibuja encima en ámbar discontinuo (Figura 1 del plan).
public class ProfileChartControl : Control
{
    public static readonly StyledProperty<ProfileData?> DataProperty =
        AvaloniaProperty.Register<ProfileChartControl, ProfileData?>(nameof(Data));

    public static readonly StyledProperty<OG3DDesign.Core.DesignResult?> DesignProperty =
        AvaloniaProperty.Register<ProfileChartControl, OG3DDesign.Core.DesignResult?>(nameof(Design));

    public ProfileData? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public OG3DDesign.Core.DesignResult? Design
    {
        get => GetValue(DesignProperty);
        set => SetValue(DesignProperty, value);
    }

    private static readonly IBrush BgBrush = new SolidColorBrush(Color.FromRgb(0x14, 0x18, 0x21));
    private static readonly IBrush GridBrush = new SolidColorBrush(Color.FromRgb(0x22, 0x29, 0x38));
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.FromRgb(0x8A, 0x93, 0xA5));
    private static readonly IBrush TitleBrush = new SolidColorBrush(Color.FromRgb(0xE7, 0xEC, 0xF3));
    private static readonly IBrush LineBrush = new SolidColorBrush(Color.FromRgb(0x33, 0xB4, 0xC9));
    private static readonly IBrush FillBrush = new SolidColorBrush(Color.FromArgb(52, 0x33, 0xB4, 0xC9));
    private static readonly IPen GridPen = new Pen(GridBrush, 1, dashStyle: DashStyle.Dash);
    private static readonly IPen LinePen = new Pen(LineBrush, 1.8);
    private static readonly IPen DesignPen = new Pen(
        new SolidColorBrush(Color.FromRgb(0xE8, 0xA0, 0x33)), 2, dashStyle: DashStyle.Dash);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == DataProperty || e.Property == DesignProperty) InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        dc.FillRectangle(BgBrush, Bounds);
        var d = Data;
        if (d == null || d.Alts.Count < 2) return;

        double L = 64, R = 18, T = 24, B = 24;
        double W = Bounds.Width - L - R, H = Bounds.Height - T - B;
        if (W < 40 || H < 20) return;

        // cotas del plano de diseño en cada muestra (línea continua: el plano
        // está definido en todo el terreno, también sobre los huecos). Con
        // zonas (fase 4a) la cota sale de la mezcla y puede ser NaN fuera de
        // ellas: la línea del diseño se parte igual que la del terreno
        var ds = Design;
        List<double>? designAlts = null;
        if (ds != null && d.Samples.Count == d.Alts.Count)
        {
            designAlts = new List<double>(d.Alts.Count);
            foreach (var (se, sn) in d.Samples)
                designAlts.Add(ds.ElevationAt != null
                    ? ds.ElevationAt(se, sn)
                    : ds.Plane.At(se, sn));
        }

        double lo = d.MinAlt, hi = d.MaxAlt;
        if (designAlts != null)
        {
            var okD = designAlts.Where(v => !double.IsNaN(v)).ToList();
            if (okD.Count > 0)
            {
                lo = Math.Min(lo, okD.Min());
                hi = Math.Max(hi, okD.Max());
            }
        }
        double pad = 0.05 * Math.Max(0.1, hi - lo);
        double a0 = lo - pad, a1 = hi + pad;
        double da = Math.Max(1e-6, a1 - a0);
        double baseY = T + H;

        // retícula horizontal con etiquetas de cota (en la unidad de pantalla)
        for (int k = 0; k <= 4; k++)
        {
            double t = k / 4.0;
            double y = T + H - t * H;
            dc.DrawLine(GridPen, new Point(L, y), new Point(L + W, y));
            DrawText(dc, Units.MToDisp(a0 + t * da).ToString("F2", CultureInfo.InvariantCulture),
                new Point(8, y - 7), 11, TextBrush);
        }

        double X(int i) => L + i / (double)(d.Alts.Count - 1) * W;
        double Y(double alt) => T + H - (alt - a0) / da * H;

        // relleno y línea por tramos contiguos (los NaN parten el perfil)
        var runs = new List<List<(double x, double y)>>();
        var cur = new List<(double x, double y)>();
        for (int i = 0; i < d.Alts.Count; i++)
        {
            double alt = d.Alts[i];
            if (double.IsNaN(alt))
            {
                if (cur.Count > 0) { runs.Add(cur); cur = new(); }
            }
            else cur.Add((X(i), Y(alt)));
        }
        if (cur.Count > 0) runs.Add(cur);

        var fillGeo = new StreamGeometry();
        var lineGeo = new StreamGeometry();
        using (var fc = fillGeo.Open())
        using (var lc = lineGeo.Open())
        {
            foreach (var run in runs)
            {
                if (run.Count < 2) continue;
                fc.BeginFigure(new Point(run[0].x, baseY), true);
                foreach (var (x, y) in run) fc.LineTo(new Point(x, y));
                fc.LineTo(new Point(run[^1].x, baseY));
                fc.EndFigure(true);

                lc.BeginFigure(new Point(run[0].x, run[0].y), false);
                foreach (var (x, y) in run) lc.LineTo(new Point(x, y));
                lc.EndFigure(false);
            }
        }
        dc.DrawGeometry(FillBrush, null, fillGeo);
        dc.DrawGeometry(null, LinePen, lineGeo);

        // plano de diseño encima, en ámbar discontinuo (fase 3; con zonas se
        // parte donde no hay zona: NaN)
        if (designAlts != null)
        {
            var dgeo = new StreamGeometry();
            using (var dctx = dgeo.Open())
            {
                bool open = false;
                for (int i = 0; i < designAlts.Count; i++)
                {
                    double v = designAlts[i];
                    if (double.IsNaN(v)) { open = false; continue; }
                    if (!open) { dctx.BeginFigure(new Point(X(i), Y(v)), false); open = true; }
                    else dctx.LineTo(new Point(X(i), Y(v)));
                }
                if (open) dctx.EndFigure(false);
            }
            dc.DrawGeometry(null, DesignPen, dgeo);
        }

        // distancias abajo: 0, mitad, longitud total (unidad de pantalla)
        string lenTxt = Units.MToDisp(d.LenM).ToString("F0", CultureInfo.InvariantCulture)
            + " " + Units.LenU;
        DrawText(dc, "0", new Point(L, baseY + 5), 11, TextBrush);
        DrawText(dc, Units.MToDisp(d.LenM / 2).ToString("F0", CultureInfo.InvariantCulture),
            new Point(L + W / 2 - 8, baseY + 5), 11, TextBrush);
        DrawText(dc, lenTxt, new Point(L + W - 46, baseY + 5), 11, TextBrush);

        // título: perfil · longitud · huecos · diseño
        string title = I18n.T("profileTitle") + " · " + I18n.TF("profileLenFmt", Units.LenText(d.LenM, "F0"))
            + (d.Gaps > 0 ? " · " + I18n.TF("profileGapsFmt", d.Gaps) : "")
            + (designAlts != null ? " · " + I18n.T("designChartTag") : "");
        DrawText(dc, title, new Point(10, 4), 12, TitleBrush);
    }

    private static FormattedText Fmt(string text, double size, IBrush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush);

    private void DrawText(DrawingContext dc, string text, Point at, double size, IBrush brush) =>
        dc.DrawText(Fmt(text, size, brush), at);
}
