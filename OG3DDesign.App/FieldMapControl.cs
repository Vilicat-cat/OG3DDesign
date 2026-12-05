using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using OG3DDesign.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace OG3DDesign.App;

// Mapa de survey (fase 1) ampliado en la fase 2 con:
//   · leyenda de cotas arriba a la derecha
//   · tooltip de altitud al pasar el puntero sobre un punto
//   · modos: crear límite, editar vértices del límite, borrar puntos por
//     polígono (con vista previa y confirmación) y trazar línea de perfil
// y en la fase 3 con: mapa de corte y relleno del plano de diseño, vista del
// diseño propuesto como gradiente continuo, selector de vista (survey /
// propuesto / corte-relleno, petición del usuario: en las vistas con
// gradiente no se pintan puntos) y el modo Dirección: dos clics trazan la
// línea de caída y rellenan el acimut en el panel de diseño.
// La vista solo dibuja y traduce pantalla ↔ este/norte; las mutaciones
// (con Deshacer) viven en MainViewModel y llegan por los eventos *Happened.
public class FieldMapControl : Control
{
    public static readonly StyledProperty<SurveyField?> FieldProperty =
        AvaloniaProperty.Register<FieldMapControl, SurveyField?>(nameof(Field));

    public static readonly StyledProperty<MapMode> ModeProperty =
        AvaloniaProperty.Register<FieldMapControl, MapMode>(nameof(Mode), MapMode.Normal);

    public static readonly StyledProperty<ProfileLineData?> ProfileLineProperty =
        AvaloniaProperty.Register<FieldMapControl, ProfileLineData?>(nameof(ProfileLine));

    public static readonly StyledProperty<OG3DDesign.Core.DesignResult?> DesignProperty =
        AvaloniaProperty.Register<FieldMapControl, OG3DDesign.Core.DesignResult?>(nameof(Design));

    public static readonly StyledProperty<MapView> ViewProperty =
        AvaloniaProperty.Register<FieldMapControl, MapView>(nameof(View), MapView.Survey);

    public static readonly StyledProperty<ProfileLineData?> DirectionLineProperty =
        AvaloniaProperty.Register<FieldMapControl, ProfileLineData?>(nameof(DirectionLine));

    // transversal trazada (alta→baja) y acimut de la caída combinada para la
    // flecha blanca de vista previa (NaN = no se dibuja)
    public static readonly StyledProperty<ProfileLineData?> CrossLineProperty =
        AvaloniaProperty.Register<FieldMapControl, ProfileLineData?>(nameof(CrossLine));
    public static readonly StyledProperty<double> CrossAzProperty =
        AvaloniaProperty.Register<FieldMapControl, double>(nameof(CrossAz), double.NaN);

    // id de la zona activa (0 = ninguna): se resalta en el mapa (fase 4a);
    // las zonas en sí llegan por Field.Zones (la instancia de Field no cambia)
    public static readonly StyledProperty<int> ActiveZoneIdProperty =
        AvaloniaProperty.Register<FieldMapControl, int>(nameof(ActiveZoneId), 0);

    // sello de la franja plana: incrementa al teclear/quitar la franja para
    // redibujar la banda en el mapa sin esperar al cálculo
    public static readonly StyledProperty<int> BandStampProperty =
        AvaloniaProperty.Register<FieldMapControl, int>(nameof(BandStamp), 0);

    public SurveyField? Field
    {
        get => GetValue(FieldProperty);
        set => SetValue(FieldProperty, value);
    }

    public MapMode Mode
    {
        get => GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    public ProfileLineData? ProfileLine
    {
        get => GetValue(ProfileLineProperty);
        set => SetValue(ProfileLineProperty, value);
    }

    public OG3DDesign.Core.DesignResult? Design
    {
        get => GetValue(DesignProperty);
        set => SetValue(DesignProperty, value);
    }

    public MapView View
    {
        get => GetValue(ViewProperty);
        set => SetValue(ViewProperty, value);
    }

    public ProfileLineData? DirectionLine
    {
        get => GetValue(DirectionLineProperty);
        set => SetValue(DirectionLineProperty, value);
    }

    public ProfileLineData? CrossLine
    {
        get => GetValue(CrossLineProperty);
        set => SetValue(CrossLineProperty, value);
    }

    public double CrossAz
    {
        get => GetValue(CrossAzProperty);
        set => SetValue(CrossAzProperty, value);
    }

    public int ActiveZoneId
    {
        get => GetValue(ActiveZoneIdProperty);
        set => SetValue(ActiveZoneIdProperty, value);
    }

    public int BandStamp
    {
        get => GetValue(BandStampProperty);
        set => SetValue(BandStampProperty, value);
    }

    // --- eventos hacia el ViewModel (conexión en MainWindow.axaml.cs) ------

    public event Action<List<(double E, double N)>>? BoundaryCreatedHappened;
    public event Action<int, double, double>? VertexInsertedHappened;
    public event Action<int>? VertexDeletedHappened;
    public event Action? VertexDragBegan;            // snapshot para deshacer
    public event Action<int, double, double>? VertexMovedLive;
    public event Action? VertexDragEnded;            // recompute + refresco
    public event Action<List<(double E, double N)>>? DeletePolyClosedHappened;
    public event Action<double, double, double, double>? ProfileDrawnHappened;
    public event Action? ProfileCancelHappened;
    public event Action<double, double, double, double>? DirectionDrawnHappened;
    public event Action? DirectionCancelHappened;
    public event Action<double, double, double, double>? CrossDrawnHappened;
    public event Action? CrossCancelHappened;
    public event Action<List<(double E, double N)>>? ZoneCreatedHappened;

    private double _scale = 1;
    private Point _pan;                    // pantalla del origen local (E=0, N=0)

    // prensa genérica: click sin movimiento vs arrastre
    private bool _pressing;
    private Point _pressPos;
    private bool _moved;

    // paneo
    private bool _dragging;

    // borrado por polígono: vértices en curso + vista previa de los que caen
    private readonly List<(double e, double n)> _delDraft = new();

    // edición de vértice
    private int _dragV = -1;
    private bool _snapshotTaken;

    // límite en creación (EN para sobrevivir al zoom)
    private readonly List<(double e, double n)> _draft = new();
    private (double e, double n)? _cursorEN;

    // perfil: primer clic fijado, esperando el segundo
    private bool _profP1;
    private (double e, double n) _profA;

    // dirección de caída (fase 3): primer clic fijado, esperando el segundo
    private bool _dirP1;
    private (double e, double n) _dirA;

    // transversal (petición del usuario): ídem, del lado alto al bajo
    private bool _xtP1;
    private (double e, double n) _xtA;

    // geometrías del gradiente en coordenadas de terreno, cacheadas por
    // resultado: corte/relleno (2·GradBins) y propuesto (GradBins + rango)
    private sealed class GradGeos
    {
        public StreamGeometry[] CutFill = Array.Empty<StreamGeometry>();
        public StreamGeometry[] Proposed = Array.Empty<StreamGeometry>();
        public double PropMin, PropMax;
    }
    private readonly Dictionary<OG3DDesign.Core.DesignResult, GradGeos> _gradCache = new();

    // hover
    private SurveyPoint? _hover;

    // hover de celda en la vista de corte y relleno (petición del usuario):
    // celda de 1 m bajo el cursor y su valor de corte/relleno en cm
    private int _hoverCellIdx = -1;
    private DesignResult? _hoverCellDesign;
    // texto del tooltip de corte/relleno: naranja y azul cielo de la paleta OG3D
    private static readonly IBrush CutValBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xA5, 0x00));
    private static readonly IBrush FillValBrush = new SolidColorBrush(Color.FromRgb(0x00, 0xBF, 0xFF));
    // franja plana de una zona: banda translúcida azul a lo largo de su
    // línea de dirección (ahí va la tubería de riego)
    private static readonly IBrush ZoneBandBrush = new SolidColorBrush(Color.FromArgb(64, 0x42, 0xA5, 0xF5));

    private static readonly IBrush BgBrush = new SolidColorBrush(Color.FromRgb(0x10, 0x13, 0x1A));
    private static readonly IBrush GridBrush = new SolidColorBrush(Color.FromRgb(0x1C, 0x22, 0x30));
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.FromRgb(0x8A, 0x93, 0xA5));
    private static readonly IBrush PanelBg = new SolidColorBrush(Color.FromArgb(212, 0x17, 0x1B, 0x24));
    private static readonly IBrush PanelBorder = new SolidColorBrush(Color.FromRgb(0x2A, 0x31, 0x40));
    private static readonly IBrush TitleBrush = new SolidColorBrush(Color.FromRgb(0xE7, 0xEC, 0xF3));
    private static readonly IPen GridPen = new Pen(GridBrush, 1);
    private static readonly IPen BoundaryPen = new Pen(new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D)), 2);
    private static readonly IPen ScalePen = new Pen(TextBrush, 2);
    private static readonly IPen DraftPen = new Pen(new SolidColorBrush(Color.FromRgb(0xE8, 0xA0, 0x33)), 2);
    private static readonly IPen DraftDashPen = new Pen(new SolidColorBrush(Color.FromRgb(0xE8, 0xA0, 0x33)), 1.5,
        dashStyle: DashStyle.Dash);
    private static readonly IPen RubberPen = new Pen(new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D)), 1.5,
        dashStyle: DashStyle.Dash);
    private static readonly IPen DelRingPen = new Pen(new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D)), 1.8);
    private static readonly IBrush DelVtxBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D));
    private static readonly IPen ProfilePen = new Pen(new SolidColorBrush(Color.FromRgb(0xF2, 0xC1, 0x4E)), 2.5);
    private static readonly IPen ProfileRubberPen = new Pen(new SolidColorBrush(Color.FromRgb(0xF2, 0xC1, 0x4E)), 1.5,
        dashStyle: DashStyle.Dash);
    private static readonly IBrush VertexBrush = new SolidColorBrush(Colors.White);
    private static readonly IBrush VertexHotBrush = new SolidColorBrush(Color.FromRgb(0xE8, 0xA0, 0x33));
    private static readonly IPen VertexPen = new Pen(new SolidColorBrush(Color.FromRgb(0x10, 0x13, 0x1A)), 1.5);
    private static readonly IPen HoverPen = new Pen(TitleBrush, 1.5);
    private static readonly IBrush TooltipBg = new SolidColorBrush(Color.FromArgb(240, 0x0B, 0x0E, 0x14));

    // rampa de cota: azul → cian → verde → amarillo → naranja → rojo
    private static readonly IBrush[] AltBrushes = BuildRamp();

    // rampa del gradiente de cotas (fase 3): tramos finos para que la malla
    // de 1 m se vea como un degradado continuo (petición del usuario)
    internal const int GradBins = 32;
    private static readonly IBrush[] GradAltBrushes = BuildGradAlt();

    // paleta discreta del mapa de corte y relleno (fase 8): escalones de 10 cm
    // estilo AgEarth — la comparativa del campo real del usuario mostró que la
    // carta de 7 colores de OG3D (15/40 cm) lo mezcla casi todo en las dos
    // bandas leves, mientras que los escalones ±0.02/0.10/0.20/0.30 acotan
    // mejor las elevaciones que trabaja. Corte amarillo → naranja → rojo →
    // granate, relleno verde → cian → azul → violeta, y gris «en cota» en
    // medio (±2 cm). Umbrales fijos en cm, sea cual sea la profundidad máxima.
    internal const double CutFillDead = 0.02;  // ±2 cm: en cota (gris)
    internal const double CutFillMid = 0.10;   // 10 cm: primer escalón
    internal const double CutFillDeep = 0.20;  // 20 cm: segundo escalón
    internal const double CutFillVDeep = 0.30; // 30 cm: tercer escalón
    internal static readonly IBrush[] CutFillBrushes =
    {
        new SolidColorBrush(Color.FromRgb(0xB7, 0x1C, 0x1C)), // 0: corte > 30 cm (granate)
        new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35)), // 1: corte 20–30 cm (rojo)
        new SolidColorBrush(Color.FromRgb(0xFB, 0x8C, 0x00)), // 2: corte 10–20 cm (naranja)
        new SolidColorBrush(Color.FromRgb(0xFD, 0xD8, 0x35)), // 3: corte 2–10 cm (amarillo)
        new SolidColorBrush(Color.FromRgb(0xA8, 0xAE, 0xB8)), // 4: en cota ±2 cm (gris)
        new SolidColorBrush(Color.FromRgb(0x43, 0xA0, 0x47)), // 5: relleno 2–10 cm (verde)
        new SolidColorBrush(Color.FromRgb(0x00, 0xAC, 0xC1)), // 6: relleno 10–20 cm (cian)
        new SolidColorBrush(Color.FromRgb(0x1E, 0x88, 0xE5)), // 7: relleno 20–30 cm (azul)
        new SolidColorBrush(Color.FromRgb(0x7E, 0x57, 0xC2)), // 8: relleno > 30 cm (violeta)
    };

    // banda discreta de una celda según su corte/relleno (v < 0 = corte)
    internal static int CutFillBand(double v)
    {
        double a = Math.Abs(v);
        if (a <= CutFillDead) return 4;
        if (v < 0)
            return a <= CutFillMid ? 3 : (a <= CutFillDeep ? 2 : (a <= CutFillVDeep ? 1 : 0));
        return a <= CutFillMid ? 5 : (a <= CutFillDeep ? 6 : (a <= CutFillVDeep ? 7 : 8));
    }

    // dirección de caída en azul oscuro (petición del usuario: antes usaba el
    // ámbar del perfil y se confundían)
    private static readonly IPen DirPen = new Pen(new SolidColorBrush(Color.FromRgb(0x2E, 0x62, 0xCE)), 2.5);
    private static readonly IPen DirRubberPen = new Pen(new SolidColorBrush(Color.FromRgb(0x2E, 0x62, 0xCE)), 1.5,
        dashStyle: DashStyle.Dash);
    private static readonly IBrush DirHeadBrush = new SolidColorBrush(Color.FromRgb(0x2E, 0x62, 0xCE));

    // punto de referencia (código 0 en el .ags, p. ej. 0mb_4g): círculo blanco
    // grande y etiqueta "BM" ámbar sobre píldora oscura (petición del usuario)
    private static readonly IBrush BmBrush = new SolidColorBrush(Colors.White);
    private static readonly IPen BmPen = new Pen(new SolidColorBrush(Color.FromRgb(0x10, 0x13, 0x1A)), 1.6);
    private static readonly IBrush BmTextBrush = new SolidColorBrush(Color.FromRgb(0xF2, 0xC1, 0x4E));

    // transversal en naranja (petición del usuario) + guía perpendicular y
    // flecha blanca de la caída combinada
    private static readonly IPen XterPen = new Pen(new SolidColorBrush(Color.FromRgb(0xF2, 0x87, 0x2E)), 2.5);
    private static readonly IPen XterRubberPen = new Pen(new SolidColorBrush(Color.FromRgb(0xF2, 0x87, 0x2E)), 1.5,
        dashStyle: DashStyle.Dash);
    private static readonly IBrush XterHeadBrush = new SolidColorBrush(Color.FromRgb(0xF2, 0x87, 0x2E));
    private static readonly IPen GuidePen = new Pen(new SolidColorBrush(Color.FromArgb(150, 0xC9, 0xD4, 0xE3)), 1.2,
        dashStyle: DashStyle.Dash);
    private static readonly IPen PreviewPen = new Pen(new SolidColorBrush(Colors.White), 2.0,
        dashStyle: DashStyle.Dash);
    private static readonly IBrush PreviewHeadBrush = new SolidColorBrush(Colors.White);

    // zonas de diseño (fase 4a): turquesa; la activa sólida, el resto a guiones
    private static readonly IBrush ZoneBrush = new SolidColorBrush(Color.FromRgb(0x4D, 0xD0, 0xE1));
    private static readonly IPen ZonePen = new Pen(ZoneBrush, 2.2);
    private static readonly IPen ZoneDashPen = new Pen(ZoneBrush, 1.6, dashStyle: DashStyle.Dash);

    private static IBrush[] BuildGradAlt()
    {
        var arr = new IBrush[GradBins];
        for (int k = 0; k < GradBins; k++)
            arr[k] = AltBrushes[k * (AltBrushes.Length - 1) / (GradBins - 1)];
        return arr;
    }

    private static IBrush[] BuildRamp()
    {
        (double t, Color c)[] stops =
        {
            (0.00, Color.FromRgb(0x34, 0x57, 0xD5)),
            (0.25, Color.FromRgb(0x33, 0xB4, 0xC9)),
            (0.50, Color.FromRgb(0x4C, 0xAF, 0x50)),
            (0.70, Color.FromRgb(0xC8, 0xD9, 0x3B)),
            (0.85, Color.FromRgb(0xE8, 0xA0, 0x33)),
            (1.00, Color.FromRgb(0xD6, 0x45, 0x45)),
        };
        var brushes = new IBrush[256];
        for (int i = 0; i < 256; i++)
        {
            double t = i / 255.0;
            int k = 1;
            while (k < stops.Length - 1 && stops[k].t < t) k++;
            var (t0, c0) = stops[k - 1];
            var (t1, c1) = stops[k];
            double f = t1 > t0 ? (t - t0) / (t1 - t0) : 0;
            f = Math.Clamp(f, 0, 1);
            brushes[i] = new SolidColorBrush(Color.FromRgb(
                (byte)(c0.R + (c1.R - c0.R) * f),
                (byte)(c0.G + (c1.G - c0.G) * f),
                (byte)(c0.B + (c1.B - c0.B) * f)));
        }
        return brushes;
    }

    public FieldMapControl()
    {
        // sin clip, el dibujo con zoom fuerte se salía del mapa y pintaba
        // sobre la toolbar y el panel lateral (petición del usuario)
        ClipToBounds = true;
        SizeChanged += (_, _) => { if (Field != null) FitField(); };
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == FieldProperty)
        {
            _draft.Clear();
            _profP1 = false;
            _dirP1 = false;
            _xtP1 = false;
            _hoverCellIdx = -1;
            _hoverCellDesign = null;
            FitField();
        }
        else if (e.Property == ModeProperty)
        {
            // cambiar de modo cancela lo que estuviera a medio hacer
            _draft.Clear();
            _delDraft.Clear();
            _profP1 = false;
            _dirP1 = false;
            _xtP1 = false;
            _dragV = -1;
            _hover = null;
            _hoverCellIdx = -1;
            _hoverCellDesign = null;
        }
        else if (e.Property == DesignProperty)
        {
            // nuevo diseño: reconstruir las geometrías del gradiente
            _gradCache.Clear();
            _hoverCellIdx = -1;
            _hoverCellDesign = null;
        }
        else if (e.Property == ViewProperty)
        {
            _hover = null;
            _hoverCellIdx = -1;
            _hoverCellDesign = null;
        }
        InvalidateVisual();
    }

    // limpia lo que esté a medio hacer (ESC desde la ventana)
    public void CancelDraft()
    {
        bool dirty = _draft.Count > 0 || _delDraft.Count > 0 || _profP1 || _dirP1 || _xtP1 || _dragV >= 0;
        _draft.Clear();
        _delDraft.Clear();
        _profP1 = false;
        _dirP1 = false;
        _xtP1 = false;
        _dragV = -1;
        if (dirty) InvalidateVisual();
    }

    // encuadre inicial: bbox del terreno y del límite editable
    public void FitField()
    {
        var f = Field;
        if (f == null || Bounds.Width < 10 || f.Points.Count == 0) return;
        double minE = f.MinE, maxE = f.MaxE, minN = f.MinN, maxN = f.MaxN;
        foreach (var v in f.BoundaryPoly)
        {
            minE = Math.Min(minE, v.E); maxE = Math.Max(maxE, v.E);
            minN = Math.Min(minN, v.N); maxN = Math.Max(maxN, v.N);
        }
        double w = Math.Max(1, maxE - minE), h = Math.Max(1, maxN - minN);
        _scale = Math.Clamp(Math.Min((Bounds.Width - 90) / w, (Bounds.Height - 90) / h), 0.02, 200);
        double cx = (minE + maxE) / 2, cy = (minN + maxN) / 2;
        _pan = new Point(Bounds.Width / 2 - cx * _scale, Bounds.Height / 2 + cy * _scale);
    }

    private Point ToScreen(double e, double n) => new(_pan.X + e * _scale, _pan.Y - n * _scale);

    private (double e, double n) ToEN(Point p) =>
        ((p.X - _pan.X) / _scale, (_pan.Y - p.Y) / _scale);

    public override void Render(DrawingContext dc)
    {
        dc.FillRectangle(BgBrush, Bounds);
        var f = Field;
        if (f == null || f.Points.Count == 0)
        {
            DrawCenterHint(dc, I18n.T("hintEmpty"));
            return;
        }

        DrawGrid(dc, f);

        // puntos de terreno coloreados por cota: solo en la vista survey (o
        // mientras un modo de edición los necesita, aunque haya gradiente)
        double dA = Math.Max(1e-6, f.MaxAlt - f.MinAlt);
        var design = Design;
        bool gradView = View != MapView.Survey && design != null && design.MaxAbsDiff > 0;
        bool editing = Mode is MapMode.BoundaryNew or MapMode.BoundaryEdit or MapMode.DeletePoly;
        if (!gradView || editing)
        {
            foreach (var p in f.Points)
            {
                if (p.Code is 2 or 0) continue; // PER y BM se dibujan aparte
                dc.DrawEllipse(AltBrushes[Math.Clamp((int)((p.Alt - f.MinAlt) / dA * 255), 0, 255)],
                    null, ToScreen(p.E, p.N), 2.3, 2.3);
            }
        }

        // gradiente del diseño: propuesto (cota del plano) o corte y relleno
        if (gradView)
        {
            if (View == MapView.Proposed) DrawProposed(dc, design!);
            else DrawCutFill(dc, design!);
        }

        // límite editable cerrado en rojo
        var poly = f.BoundaryPoly;
        if (poly.Count > 1)
        {
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(ToScreen(poly[0].E, poly[0].N), false);
                for (int i = 1; i < poly.Count; i++)
                    ctx.LineTo(ToScreen(poly[i].E, poly[i].N));
                ctx.EndFigure(true);
            }
            dc.DrawGeometry(null, BoundaryPen, geo);
        }

        if (Mode == MapMode.BoundaryEdit) DrawEditHandles(dc, poly);
        if (Mode == MapMode.BoundaryNew) DrawDraft(dc, DraftPen, DraftDashPen);
        if (Mode == MapMode.DeletePoly) DrawDeleteDraft(dc, f);
        DrawZones(dc, f);
        if (Mode == MapMode.ZoneNew && _draft.Count > 0) DrawDraft(dc, ZonePen, ZoneDashPen);
        DrawProfileOverlays(dc);
        DrawDirectionOverlays(dc);
        DrawBenchmarks(dc, f);

        DrawScaleBar(dc);
        if (gradView && View == MapView.Proposed) DrawDesignLegend(dc, design!);
        else DrawLegend(dc, f, dA);
        if (gradView && View == MapView.CutFill) DrawCutFillLegend(dc, design!);
        // el norte va al final: encima de las leyendas (petición del usuario)
        DrawNorthArrow(dc);
        if (_hover != null && View == MapView.Survey) DrawTooltip(dc);
        if (_hoverCellIdx >= 0 && View == MapView.CutFill && _hoverCellDesign != null)
            DrawCutFillTooltip(dc);
        // vista propuesto: la cota de diseño de la celda bajo el cursor
        // (petición del usuario, igual que en los otros mapas)
        if (_hoverCellIdx >= 0 && View == MapView.Proposed && _hoverCellDesign != null)
            DrawProposedTooltip(dc);
    }

    private void DrawGrid(DrawingContext dc, SurveyField f)
    {
        const double step = 50; // retícula local cada 50 m
        double x0 = Math.Floor(f.MinE / step) * step, x1 = f.MaxE;
        double n0 = Math.Floor(f.MinN / step) * step, n1 = f.MaxN;
        for (double e = x0; e <= x1; e += step)
        {
            var a = ToScreen(e, n0); var b = ToScreen(e, n1);
            dc.DrawLine(GridPen, a, b);
        }
        for (double n = n0; n <= n1; n += step)
        {
            var a = ToScreen(x0, n); var b = ToScreen(x1, n);
            dc.DrawLine(GridPen, a, b);
        }
    }

    private void DrawEditHandles(DrawingContext dc, List<(double E, double N)> poly)
    {
        for (int i = 0; i < poly.Count; i++)
        {
            var p = ToScreen(poly[i].E, poly[i].N);
            var brush = i == _dragV ? VertexHotBrush : VertexBrush;
            dc.DrawRectangle(brush, VertexPen, new Rect(p.X - 4, p.Y - 4, 8, 8));
        }
    }

    private void DrawDraft(DrawingContext dc, IPen solid, IPen dash)
    {
        if (_draft.Count == 0) return;
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(ToScreen(_draft[0].e, _draft[0].n), false);
            for (int i = 1; i < _draft.Count; i++)
                ctx.LineTo(ToScreen(_draft[i].e, _draft[i].n));
            if (_cursorEN.HasValue && _draft.Count >= 3)
                ctx.LineTo(ToScreen(_draft[0].e, _draft[0].n)); // cierre sugerido
            ctx.EndFigure(false);
        }
        dc.DrawGeometry(null, dash, geo);

        if (_cursorEN.HasValue)
        {
            var last = ToScreen(_draft[^1].e, _draft[^1].n);
            var cur = ToScreen(_cursorEN.Value.e, _cursorEN.Value.n);
            dc.DrawLine(solid, last, cur);
        }
        for (int i = 0; i < _draft.Count; i++)
        {
            var p = ToScreen(_draft[i].e, _draft[i].n);
            dc.DrawRectangle(VertexBrush, VertexPen, new Rect(p.X - 4, p.Y - 4, 8, 8));
        }
    }

    // zonas de diseño (fase 4a, petición del usuario): contorno turquesa de
    // cada zona (sólido la activa, a guiones las demás) y etiqueta Zn en su
    // centroide; visibles en todas las vistas, también sobre los gradientes
    private void DrawZones(DrawingContext dc, SurveyField f)
    {
        if (f.Zones.Count == 0) return;
        foreach (var z in f.Zones)
        {
            if (z.Poly.Count < 2) continue;
            bool active = z.Id == ActiveZoneId;
            // franja plana: banda a lo largo de la línea de dirección de la
            // zona, extendida más allá del mapa y con su ancho pedido
            if (z.FlatBandM > 0.01 && z.DirSeg.HasValue)
            {
                var sg = z.DirSeg.Value;
                double th = Math.Atan2(sg.E1 - sg.E0, sg.N1 - sg.N0);
                double dx = Math.Sin(th), dy = Math.Cos(th);   // eje de la franja
                double px = Math.Cos(th), py = -Math.Sin(th);  // perpendicular
                double L = 3000, h = z.FlatBandM / 2.0;
                var band = new StreamGeometry();
                using (var bctx = band.Open())
                {
                    bctx.BeginFigure(ToScreen(sg.E0 - dx * L + px * h, sg.N0 - dy * L + py * h), false);
                    bctx.LineTo(ToScreen(sg.E1 + dx * L + px * h, sg.N1 + dy * L + py * h));
                    bctx.LineTo(ToScreen(sg.E1 + dx * L - px * h, sg.N1 + dy * L - py * h));
                    bctx.LineTo(ToScreen(sg.E0 - dx * L - px * h, sg.N0 - dy * L - py * h));
                    bctx.EndFigure(true);
                }
                dc.DrawGeometry(ZoneBandBrush, null, band);
            }
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(ToScreen(z.Poly[0].E, z.Poly[0].N), false);
                for (int i = 1; i < z.Poly.Count; i++)
                    ctx.LineTo(ToScreen(z.Poly[i].E, z.Poly[i].N));
                ctx.EndFigure(true);
            }
            dc.DrawGeometry(null, active ? ZonePen : ZoneDashPen, geo);

            double ce = 0, cn = 0;
            foreach (var v in z.Poly) { ce += v.E; cn += v.N; }
            var c = ToScreen(ce / z.Poly.Count, cn / z.Poly.Count);
            var ft = Fmt(z.Label, 12, ZoneBrush);
            double w = ft.Width + 10, hh = ft.Height + 6;
            dc.DrawRectangle(TooltipBg, new Pen(PanelBorder, 1),
                new Rect(c.X - w / 2, c.Y - hh / 2, w, hh));
            dc.DrawText(ft, new Point(c.X - w / 2 + 5, c.Y - hh / 2 + 3));
        }
    }

    // polígono de borrado en curso: contorno rojo, vértices y anillos en los
    // puntos que caerían dentro (vista previa antes de confirmar)
    private void DrawDeleteDraft(DrawingContext dc, SurveyField f)
    {
        if (_delDraft.Count == 0) return;
        foreach (var p in f.Points)
            if (SurveyField.PointInPoly(p.E, p.N, _delDraft))
            {
                var s = ToScreen(p.E, p.N);
                dc.DrawEllipse(null, DelRingPen, s, 4.5, 4.5);
            }

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(ToScreen(_delDraft[0].e, _delDraft[0].n), false);
            for (int i = 1; i < _delDraft.Count; i++)
                ctx.LineTo(ToScreen(_delDraft[i].e, _delDraft[i].n));
            if (_cursorEN.HasValue && _delDraft.Count >= 3)
                ctx.LineTo(ToScreen(_delDraft[0].e, _delDraft[0].n)); // cierre sugerido
            ctx.EndFigure(false);
        }
        dc.DrawGeometry(null, RubberPen, geo);

        if (_cursorEN.HasValue)
        {
            var last = ToScreen(_delDraft[^1].e, _delDraft[^1].n);
            var cur = ToScreen(_cursorEN.Value.e, _cursorEN.Value.n);
            dc.DrawLine(RubberPen, last, cur);
        }
        for (int i = 0; i < _delDraft.Count; i++)
        {
            var p = ToScreen(_delDraft[i].e, _delDraft[i].n);
            dc.DrawRectangle(DelVtxBrush, VertexPen, new Rect(p.X - 4, p.Y - 4, 8, 8));
        }
    }

    private void DrawProfileOverlays(DrawingContext dc)
    {
        var pl = ProfileLine;
        if (pl != null)
        {
            var a = ToScreen(pl.E0, pl.N0);
            var b = ToScreen(pl.E1, pl.N1);
            dc.DrawLine(ProfilePen, a, b);
            dc.DrawEllipse(null, ProfilePen, a, 4, 4);
            dc.DrawEllipse(null, ProfilePen, b, 4, 4);
        }
        if (_profP1 && _cursorEN.HasValue)
        {
            var a = ToScreen(_profA.e, _profA.n);
            var b = ToScreen(_cursorEN.Value.e, _cursorEN.Value.n);
            dc.DrawLine(ProfileRubberPen, a, b);
            dc.DrawEllipse(null, ProfilePen, a, 4, 4);
        }
    }

    // leyenda de cotas arriba a la derecha (petición fase 2, punto 1)
    private void DrawLegend(DrawingContext dc, SurveyField f, double dA)
    {
        const int rows = 6;
        double boxW = 132, rowH = 17;
        double x1 = Bounds.Width - 14, x0 = x1 - boxW;
        double y0 = 62, boxH = 10 + 16 + rows * rowH;
        dc.DrawRectangle(PanelBg, new Pen(PanelBorder, 1), new Rect(x0, y0, boxW, boxH));

        DrawText(dc, I18n.TF("legendTitle", Units.ElevU), new Point(x0 + 8, y0 + 5), 11, TitleBrush);

        for (int k = 0; k < rows; k++)
        {
            double t = 1.0 - k / (double)(rows - 1);
            double alt = f.MinAlt + t * dA;
            double y = y0 + 16 + 8 + k * rowH;
            dc.DrawRectangle(AltBrushes[Math.Clamp((int)Math.Round(t * 255), 0, 255)], null,
                new Rect(x0 + 10, y, 14, 12));
            DrawText(dc, Units.MToDisp(alt).ToString("F2", CultureInfo.InvariantCulture),
                new Point(x0 + 32, y + 1), 11, TextBrush);
        }
    }

    // --- gradiente del diseño (fase 3) ---------------------------------------

    // geometrías cacheadas por resultado: se construyen una vez en coordenadas
    // de terreno y se dibujan con una transformación EN→pantalla
    private GradGeos GetGradGeos(DesignResult d)
    {
        if (!_gradCache.TryGetValue(d, out var g))
        {
            g = new GradGeos { CutFill = BuildCutFillGeometry(d) };
            (g.Proposed, g.PropMin, g.PropMax) = BuildProposedGeometry(d);
            _gradCache[d] = g;
        }
        return g;
    }

    // vista del diseño propuesto: celdas de 1 m coloreadas por la cota del
    // plano con la misma rampa que el survey (gradiente continuo sin puntos)
    private void DrawProposed(DrawingContext dc, DesignResult d)
    {
        var g = GetGradGeos(d);
        var m = new Matrix(_scale, 0, 0, -_scale, _pan.X, _pan.Y);
        using (dc.PushTransform(m))
        {
            for (int k = 0; k < g.Proposed.Length; k++)
                dc.DrawGeometry(GradAltBrushes[k], null, g.Proposed[k]);
        }
    }

    private (StreamGeometry[] geos, double minA, double maxA) BuildProposedGeometry(DesignResult d)
    {
        double s = d.CellStep, half = s / 2;
        int w = d.GridW, h = d.GridH;
        double minA = double.MaxValue, maxA = double.MinValue;
        for (int k = 0; k < d.Diff.Length; k++)
        {
            if (double.IsNaN(d.Diff[k])) continue;
            // con zonas la cota viene de la mezcla (ProposedAlt); sin ellas,
            // del plano (mismo valor que ProposedAlt, se conserva por costumbre)
            double alt = d.ProposedAlt != null ? d.ProposedAlt[k]
                : d.Plane.At(d.GridE0 + k % w * s, d.GridN0 + k / w * s);
            if (alt < minA) minA = alt;
            if (alt > maxA) maxA = alt;
        }
        if (minA > maxA) { minA = 0; maxA = 1; }
        double range = Math.Max(1e-6, maxA - minA);

        var geos = new StreamGeometry[GradBins];
        var ctxs = new StreamGeometryContext[GradBins];
        for (int k = 0; k < GradBins; k++) { geos[k] = new StreamGeometry(); ctxs[k] = geos[k].Open(); }
        for (int j = 0; j < h; j++)
        {
            for (int i = 0; i < w; i++)
            {
                int idx = j * w + i;
                if (double.IsNaN(d.Diff[idx])) continue;
                double ex = d.GridE0 + i * s, nn = d.GridN0 + j * s;
                double alt = d.ProposedAlt != null ? d.ProposedAlt[idx] : d.Plane.At(ex, nn);
                double t = (alt - minA) / range;
                int bin = Math.Clamp((int)(t * GradBins), 0, GradBins - 1);
                ctxs[bin].BeginFigure(new Point(ex - half, nn - half), true);
                ctxs[bin].LineTo(new Point(ex + half, nn - half));
                ctxs[bin].LineTo(new Point(ex + half, nn + half));
                ctxs[bin].LineTo(new Point(ex - half, nn + half));
                ctxs[bin].EndFigure(true);
            }
        }
        foreach (var c in ctxs) c.Dispose();
        return (geos, minA, maxA);
    }

    // mapa de corte y relleno: celdas de 1 m pintadas con las bandas discretas
    // de la carta de OpenGrade3D (fase 6), umbrales fijos en cm
    private void DrawCutFill(DrawingContext dc, DesignResult d)
    {
        var g = GetGradGeos(d);
        var m = new Matrix(_scale, 0, 0, -_scale, _pan.X, _pan.Y);
        using (dc.PushTransform(m))
        {
            for (int k = 0; k < g.CutFill.Length; k++)
                dc.DrawGeometry(CutFillBrushes[k], null, g.CutFill[k]);
        }
    }

    private StreamGeometry[] BuildCutFillGeometry(DesignResult d)
    {
        var geos = new StreamGeometry[CutFillBrushes.Length];
        var ctxs = new StreamGeometryContext[geos.Length];
        for (int k = 0; k < geos.Length; k++) { geos[k] = new StreamGeometry(); ctxs[k] = geos[k].Open(); }

        double s = d.CellStep, half = s / 2;
        int w = d.GridW, h = d.GridH;
        for (int j = 0; j < h; j++)
        {
            for (int i = 0; i < w; i++)
            {
                double v = d.Diff[j * w + i];
                if (double.IsNaN(v)) continue;
                int gi = CutFillBand(v);
                double ex = d.GridE0 + i * s, nn = d.GridN0 + j * s;
                ctxs[gi].BeginFigure(new Point(ex - half, nn - half), true);
                ctxs[gi].LineTo(new Point(ex + half, nn - half));
                ctxs[gi].LineTo(new Point(ex + half, nn + half));
                ctxs[gi].LineTo(new Point(ex - half, nn + half));
                ctxs[gi].EndFigure(true);
            }
        }
        foreach (var c in ctxs) c.Dispose();
        return geos;
    }

    // leyenda del corte y relleno (fase 8): rejilla de dos columnas con el
    // rango rotulado de cada escalón — relleno a la izquierda y corte a la
    // derecha, como la leyenda de AgEarth; debajo, el gris «en cota» y la
    // línea del ratio con el desplazamiento aplicado
    private void DrawCutFillLegend(DrawingContext dc, DesignResult d)
    {
        const int rows = 6;
        double boxW = 204, rowH = 17;
        double x1 = Bounds.Width - 14, x0 = x1 - boxW;
        double y0 = 62 + 10 + 16 + 6 * 17 + 10; // borde inferior de la leyenda de cotas
        double boxH = 10 + 16 + rows * rowH;
        dc.DrawRectangle(PanelBg, new Pen(PanelBorder, 1), new Rect(x0, y0, boxW, boxH));

        DrawText(dc, I18n.TF("cutfillLegend", Units.ElevU), new Point(x0 + 8, y0 + 5), 11, TitleBrush);
        double y = y0 + 16 + 8;
        double swL = x0 + 8, txL = x0 + 27, swR = x0 + 106, txR = x0 + 125;
        // rango de cada escalón rotulado en la unidad de pantalla (fase 9):
        // los umbrales siguen en metros internos, el rótulo se convierte;
        // profundidad y cotas comparten unidad (m / ft), como OptiSurface
        string E(double m) => Units.CutFillDepthNum(m);
        (int band, string lbl)[] fillBins =
        {
            (8, "> +" + E(CutFillVDeep)), (7, E(CutFillDeep) + "…+" + E(CutFillVDeep)),
            (6, E(CutFillMid) + "…+" + E(CutFillDeep)), (5, E(CutFillDead) + "…+" + E(CutFillMid)),
        };
        (int band, string lbl)[] cutBins =
        {
            (0, "< −" + E(CutFillVDeep)), (1, "−" + E(CutFillDeep) + "…−" + E(CutFillVDeep)),
            (2, "−" + E(CutFillMid) + "…−" + E(CutFillDeep)), (3, "−" + E(CutFillDead) + "…−" + E(CutFillMid)),
        };
        for (int r = 0; r < fillBins.Length; r++)
        {
            dc.DrawRectangle(CutFillBrushes[fillBins[r].band], null, new Rect(swL, y, 14, 12));
            DrawText(dc, fillBins[r].lbl, new Point(txL, y + 1), 11, TextBrush);
            dc.DrawRectangle(CutFillBrushes[cutBins[r].band], null, new Rect(swR, y, 14, 12));
            DrawText(dc, cutBins[r].lbl, new Point(txR, y + 1), 11, TextBrush);
            y += rowH;
        }
        // en cota: gris ±2 cm
        dc.DrawRectangle(CutFillBrushes[4], null, new Rect(swL, y, 14, 12));
        DrawText(dc, "±" + E(CutFillDead) + " " + I18n.T("cutfillAtGrade"), new Point(txL, y + 1), 11, TextBrush);
        y += rowH;
        string ratioTxt = "ratio " + d.Ratio.ToString("F2", CultureInfo.InvariantCulture);
        if (!double.IsNaN(d.TargetRatio))
            ratioTxt += " · δ " + Units.DeltaText(d.DeltaApplied);
        DrawText(dc, ratioTxt, new Point(x0 + 10, y + 1), 11, TextBrush);
    }

    // leyenda de cotas para la vista del diseño propuesto: mismo aspecto que
    // la de terreno pero con el rango real del plano sobre la malla
    private void DrawDesignLegend(DrawingContext dc, DesignResult d)
    {
        var g = GetGradGeos(d);
        double minA = g.PropMin, dR = Math.Max(1e-6, g.PropMax - g.PropMin);
        const int rows = 6;
        double boxW = 132, rowH = 17;
        double x1 = Bounds.Width - 14, x0 = x1 - boxW;
        double y0 = 62, boxH = 10 + 16 + rows * rowH;
        dc.DrawRectangle(PanelBg, new Pen(PanelBorder, 1), new Rect(x0, y0, boxW, boxH));

        DrawText(dc, I18n.TF("legendDesignTitle", Units.ElevU), new Point(x0 + 8, y0 + 5), 11, TitleBrush);
        for (int k = 0; k < rows; k++)
        {
            double t = 1.0 - k / (double)(rows - 1);
            double alt = minA + t * dR;
            double y = y0 + 16 + 8 + k * rowH;
            dc.DrawRectangle(GradAltBrushes[Math.Clamp((int)Math.Round(t * (GradBins - 1)), 0, GradBins - 1)], null,
                new Rect(x0 + 10, y, 14, 12));
            DrawText(dc, Units.MToDisp(alt).ToString("F2", CultureInfo.InvariantCulture),
                new Point(x0 + 32, y + 1), 11, TextBrush);
        }
    }

    // dirección principal (azul oscuro) y transversal alta→baja (naranja);
    // en el modo Transversal se añade la guía perpendicular punteada y, si
    // hay transversal con % válido, la flecha blanca de la caída combinada
    private void DrawDirectionOverlays(DrawingContext dc)
    {
        var dl = DirectionLine;
        if (dl != null)
        {
            DrawFallArrow(dc, dl.E0, dl.N0, dl.E1, dl.N1, DirPen, DirHeadBrush);
            double midE = (dl.E0 + dl.E1) / 2, midN = (dl.N0 + dl.N1) / 2;
            if (Mode == MapMode.Transversal)
            {
                // guía perpendicular al centro de la principal, de su longitud
                double th = Math.Atan2(dl.E1 - dl.E0, dl.N1 - dl.N0);
                double L = Math.Sqrt((dl.E1 - dl.E0) * (dl.E1 - dl.E0) + (dl.N1 - dl.N0) * (dl.N1 - dl.N0)) / 2;
                double pe = Math.Cos(th), pn = -Math.Sin(th); // θ+90°
                dc.DrawLine(GuidePen, ToScreen(midE - pe * L, midN - pn * L),
                    ToScreen(midE + pe * L, midN + pn * L));
            }
            if (!double.IsNaN(CrossAz))
            {
                // vista previa de la caída combinada: flecha fija en pantalla
                var c = ToScreen(midE, midN);
                var t = c + new Vector(Math.Sin(CrossAz * Math.PI / 180.0),
                    -Math.Cos(CrossAz * Math.PI / 180.0)) * 95;
                DrawArrowScreen(dc, c, t, PreviewPen, PreviewHeadBrush);
            }
        }
        var xl = CrossLine;
        if (xl != null) DrawFallArrow(dc, xl.E0, xl.N0, xl.E1, xl.N1, XterPen, XterHeadBrush);
        if (_dirP1 && _cursorEN.HasValue)
            DrawFallArrow(dc, _dirA.e, _dirA.n, _cursorEN.Value.e, _cursorEN.Value.n, DirRubberPen, DirHeadBrush);
        if (_xtP1 && _cursorEN.HasValue)
            DrawFallArrow(dc, _xtA.e, _xtA.n, _cursorEN.Value.e, _cursorEN.Value.n, XterRubberPen, XterHeadBrush);
    }

    private void DrawFallArrow(DrawingContext dc, double e0, double n0, double e1, double n1, IPen pen, IBrush head)
    {
        DrawArrowScreen(dc, ToScreen(e0, n0), ToScreen(e1, n1), pen, head);
    }

    // flecha en coordenadas de pantalla (la vista previa va fija en pantalla)
    private void DrawArrowScreen(DrawingContext dc, Point a, Point b, IPen pen, IBrush head)
    {
        dc.DrawLine(pen, a, b);
        dc.DrawEllipse(null, pen, a, 4, 4);
        var dir = b - a;
        double len = Math.Sqrt(dir.X * dir.X + dir.Y * dir.Y);
        if (len < 10) return;
        var u = dir / len;
        var back = b - u * 12;
        var left = back + new Vector(-u.Y, u.X) * 5;
        var right = back + new Vector(u.Y, -u.X) * 5;
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(b, true);
            ctx.LineTo(left);
            ctx.LineTo(right);
            ctx.EndFigure(true);
        }
        dc.DrawGeometry(head, null, geo);
    }

    // puntos de referencia (código 0 en el .ags, p. ej. 0mb_4g): círculo
    // blanco grande y píldora oscura con el rótulo "BM" ámbar y SU COTA
    // debajo (el mojón siempre da el dato; se dibuja en todas las vistas
    // porque es la referencia del campo); cota en la unidad de pantalla (f9)
    private void DrawBenchmarks(DrawingContext dc, SurveyField f)
    {
        var ftBm = BmText();
        foreach (var p in f.Points)
        {
            if (p.Code != 0) continue;
            var s = ToScreen(p.E, p.N);
            if (s.X < -20 || s.Y < -20 || s.X > Bounds.Width + 20 || s.Y > Bounds.Height + 20)
                continue;
            dc.DrawEllipse(BmBrush, BmPen, s, 4.5, 4.5);

            var ftAlt = Fmt(Units.ElevText(p.Alt, "F3"), 11, TitleBrush);
            double w = Math.Max(ftBm.Width, ftAlt.Width) + 10;
            double hh = ftBm.Height + ftAlt.Height + 9;
            double x = s.X - w / 2, y = s.Y - 4.5 - hh - 3;
            dc.DrawRectangle(TooltipBg, new Pen(PanelBorder, 1), new Rect(x, y, w, hh));
            dc.DrawText(ftBm, new Point(x + (w - ftBm.Width) / 2, y + 3));
            dc.DrawText(ftAlt, new Point(x + (w - ftAlt.Width) / 2, y + 3 + ftBm.Height + 3));
        }
    }

    private static FormattedText BmText() =>
        new("BM", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(Typeface.Default.FontFamily, FontStyle.Normal, FontWeight.Bold),
            12, BmTextBrush);

    // gancho de la autoprueba: encuadre con zoom fuerte sobre un punto
    // (verifica el clip del mapa y los detalles ampliados)
    internal void ZoomForTest(double e, double n, double scale)
    {
        _scale = scale;
        _pan = new Point(Bounds.Width / 2 - e * _scale, Bounds.Height / 2 + n * _scale);
        InvalidateVisual();
    }

    private void DrawTooltip(DrawingContext dc)
    {
        var h = _hover!;
        var pt = ToScreen(h.E, h.N);
        dc.DrawEllipse(null, HoverPen, pt, 5, 5);

        string txt = I18n.TF("tooltipAltFmt", Units.ElevText(h.Alt, "F3")) + " · " + h.Tag;
        var ft = Fmt(txt, 11, TitleBrush);
        double w = ft.Width + 12, hh = ft.Height + 8;
        double x = pt.X + 14, y = pt.Y - hh - 8;
        if (x + w > Bounds.Width - 6) x = pt.X - w - 14;
        if (y < 6) y = pt.Y + 14;
        dc.DrawRectangle(TooltipBg, new Pen(PanelBorder, 1), new Rect(x, y, w, hh));
        dc.DrawText(ft, new Point(x + 6, y + 4));
    }

    // celda de corte/relleno en coordenadas de terreno: índice en la malla y
    // valor (negativo = corte, positivo = relleno; null si no hay dato)
    private (int idx, double v)? CutFillCellAtEN(double e, double n)
    {
        var d = Design;
        if (d == null || d.MaxAbsDiff <= 0) return null;
        int i = (int)Math.Floor((e - d.GridE0) / d.CellStep);
        int j = (int)Math.Floor((n - d.GridN0) / d.CellStep);
        if (i < 0 || j < 0 || i >= d.GridW || j >= d.GridH) return null;
        int idx = j * d.GridW + i;
        double v = d.Diff[idx];
        return double.IsNaN(v) ? null : (idx, v);
    }

    // valor de corte/relleno (m) en un punto del terreno, o null sin dato;
    // público para la autoprueba
    public double? CutFillValueAt(double e, double n) => CutFillCellAtEN(e, n)?.v;

    // cota de diseño (m) en un punto, o null fuera del área con dato; la
    // autoprueba la usa para verificar el tooltip de la vista propuesto
    public double? ProposedValueAt(double e, double n)
    {
        var d = Design;
        var hit = CutFillCellAtEN(e, n);
        if (d?.ProposedAlt == null || hit == null) return null;
        double a = d.ProposedAlt[hit.Value.idx];
        return double.IsNaN(a) ? null : a;
    }

    // gancho de la autoprueba: fija el hover de celda y repinta (para
    // verificar el tooltip sin ratón en el modo captura)
    internal void ShowCutFillHoverForTest(double e, double n)
    {
        var hit = CutFillCellAtEN(e, n);
        _hoverCellIdx = hit?.idx ?? -1;
        _hoverCellDesign = hit.HasValue ? Design : null;
        InvalidateVisual();
    }

    private void UpdateCutFillHover(Point pos)
    {
        int newIdx = HitCutFillCell(pos)?.idx ?? -1;
        if (newIdx != _hoverCellIdx)
        {
            _hoverCellIdx = newIdx;
            _hoverCellDesign = newIdx >= 0 ? Design : null;
            InvalidateVisual();
        }
    }

    private (int idx, double v)? HitCutFillCell(Point pos)
    {
        var (e, n) = ToEN(pos);
        return CutFillCellAtEN(e, n);
    }

    // tooltip de la celda bajo el cursor en la vista de corte y relleno:
    // resalta la celda de 1 m y muestra el valor en cm (petición del usuario)
    private void DrawCutFillTooltip(DrawingContext dc)
    {
        var d = _hoverCellDesign!;
        int idx = _hoverCellIdx;
        double v = d.Diff[idx];
        int i = idx % d.GridW, j = idx / d.GridW;
        double ex = d.GridE0 + (i + 0.5) * d.CellStep;
        double nn = d.GridN0 + (j + 0.5) * d.CellStep;
        var c = ToScreen(ex, nn);

        double side = Math.Max(3, d.CellStep * _scale);
        dc.DrawRectangle(null, HoverPen, new Rect(c.X - side / 2, c.Y - side / 2, side, side));

        bool cut = v < 0;
        string txt = I18n.TF(cut ? "tooltipCutFmt" : "tooltipFillFmt", Units.CutFillText(v));
        var ft = Fmt(txt, 12, cut ? CutValBrush : FillValBrush);
        double w = ft.Width + 12, hh = ft.Height + 8;
        double x = c.X + 12, y = c.Y - hh - 10;
        if (x + w > Bounds.Width - 6) x = c.X - w - 12;
        if (y < 6) y = c.Y + 12;
        dc.DrawRectangle(TooltipBg, new Pen(PanelBorder, 1), new Rect(x, y, w, hh));
        dc.DrawText(ft, new Point(x + 6, y + 4));
    }

    // tooltip de la celda bajo el cursor en la vista propuesto: la cota de
    // diseño de esa celda de 1 m (petición del usuario, mismo aspecto que el
    // tooltip de corte/relleno pero con el valor de la propuesta)
    private void DrawProposedTooltip(DrawingContext dc)
    {
        var d = _hoverCellDesign!;
        int idx = _hoverCellIdx;
        double a = d.ProposedAlt[idx];
        int i = idx % d.GridW, j = idx / d.GridW;
        double ex = d.GridE0 + (i + 0.5) * d.CellStep;
        double nn = d.GridN0 + (j + 0.5) * d.CellStep;
        var c = ToScreen(ex, nn);

        double side = Math.Max(3, d.CellStep * _scale);
        dc.DrawRectangle(null, HoverPen, new Rect(c.X - side / 2, c.Y - side / 2, side, side));

        string txt = I18n.TF("tooltipProposedFmt", Units.ElevText(a, "F2"));
        var ft = Fmt(txt, 12, TitleBrush);
        double w = ft.Width + 12, hh = ft.Height + 8;
        double x = c.X + 12, y = c.Y - hh - 10;
        if (x + w > Bounds.Width - 6) x = c.X - w - 12;
        if (y < 6) y = c.Y + 12;
        dc.DrawRectangle(TooltipBg, new Pen(PanelBorder, 1), new Rect(x, y, w, hh));
        dc.DrawText(ft, new Point(x + 6, y + 4));
    }

    private void DrawScaleBar(DrawingContext dc)
    {
        // con zoom cercano (editar vértices) ni 10 m caben: se añaden barras
        // pequeñas y, si aún así no cabe ninguna, no se dibuja la barra.
        // _scale son px por metro; en imperial la barra va en pies (fase 9)
        double[] candidates = { 1, 2, 5, 10, 20, 50, 100, 200, 500, 1000 };
        double pxPerUnit = Units.Imperial ? _scale / Units.MPerFt : _scale; // px por ft | m
        if (candidates[0] * pxPerUnit > 170) return;
        double len = candidates.Last(c => c * pxPerUnit <= 170);
        var p1 = new Point(24, Bounds.Height - 26);
        var p2 = new Point(24 + len * pxPerUnit, Bounds.Height - 26);
        dc.DrawLine(ScalePen, p1, p2);
        dc.DrawLine(ScalePen, new Point(p1.X, p1.Y - 5), new Point(p1.X, p1.Y + 5));
        dc.DrawLine(ScalePen, new Point(p2.X, p2.Y - 5), new Point(p2.X, p2.Y + 5));
        DrawText(dc, len + " " + Units.LenU, new Point(p2.X + 8, p2.Y - 8), 12, TextBrush);
    }

    private void DrawNorthArrow(DrawingContext dc)
    {
        var tip = new Point(Bounds.Width - 30, 40);
        var left = new Point(tip.X - 7, tip.Y + 16);
        var right = new Point(tip.X + 7, tip.Y + 16);
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(tip, true);
            ctx.LineTo(left);
            ctx.LineTo(right);
            ctx.EndFigure(true);
        }
        dc.DrawGeometry(TextBrush, null, geo);
        DrawText(dc, "N", new Point(tip.X - 4, tip.Y + 18), 12, TextBrush);
    }

    private void DrawCenterHint(DrawingContext dc, string msg)
    {
        var ft = Fmt(msg, 14, TextBrush);
        dc.DrawText(ft, new Point((Bounds.Width - ft.Width) / 2, Bounds.Height / 2));
    }

    private static FormattedText Fmt(string text, double size, IBrush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush);

    private void DrawText(DrawingContext dc, string text, Point at, double size, IBrush brush) =>
        dc.DrawText(Fmt(text, size, brush), at);

    // --- interacción -------------------------------------------------------

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Field == null) return;
        double k = e.Delta.Y > 0 ? 1.15 : 1.0 / 1.15;
        var pos = e.GetPosition(this);
        double ex = (pos.X - _pan.X) / _scale;
        double ny = (_pan.Y - pos.Y) / _scale;
        _scale = Math.Clamp(_scale * k, 0.02, 400);
        _pan = new Point(pos.X - ex * _scale, pos.Y + ny * _scale);
        _hover = null;
        _hoverCellIdx = -1;
        _hoverCellDesign = null;
        InvalidateVisual();
        e.Handled = true;
    }

    private int HitVertex(Point pos)
    {
        var poly = Field?.BoundaryPoly;
        if (poly == null) return -1;
        int best = -1; double bestD = 100;
        for (int i = 0; i < poly.Count; i++)
        {
            var p = ToScreen(poly[i].E, poly[i].N);
            double d = (p.X - pos.X) * (p.X - pos.X) + (p.Y - pos.Y) * (p.Y - pos.Y);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best; // umbral 10 px (bestD es distancia²)
    }

    // índice del lado i→i+1 más cercano dentro de 7 px, con el punto proyectado
    private (int seg, double e, double n)? HitSegment(Point pos)
    {
        var poly = Field?.BoundaryPoly;
        if (poly == null || poly.Count < 2) return null;
        int best = -1; double bestD = 49;
        (double e, double n) bestEN = default;
        for (int i = 0; i < poly.Count; i++)
        {
            var a = ToScreen(poly[i].E, poly[i].N);
            var b = ToScreen(poly[(i + 1) % poly.Count].E, poly[(i + 1) % poly.Count].N);
            var ab = b - a; var ap = pos - a;
            double len2 = ab.X * ab.X + ab.Y * ab.Y;
            double t = len2 > 0 ? Math.Clamp((ap.X * ab.X + ap.Y * ab.Y) / len2, 0, 1) : 0;
            var q = a + ab * t;
            double d = (q.X - pos.X) * (q.X - pos.X) + (q.Y - pos.Y) * (q.Y - pos.Y);
            if (d < bestD) { bestD = d; best = i; bestEN = ToEN(q); }
        }
        return best >= 0 ? (best, bestEN.e, bestEN.n) : null;
    }

    private SurveyPoint? HitPoint(Point pos)
    {
        var f = Field;
        if (f == null) return null;
        SurveyPoint? best = null; double bestD = 49; // 7 px
        foreach (var p in f.Points)
        {
            var s = ToScreen(p.E, p.N);
            double d = (s.X - pos.X) * (s.X - pos.X) + (s.Y - pos.Y) * (s.Y - pos.Y);
            if (d < bestD) { bestD = d; best = p; }
        }
        return best;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var pos = e.GetPosition(this);
        var props = e.GetCurrentPoint(this).Properties;

        if (props.IsRightButtonPressed)
        {
            // clic derecho: cancelar lo que esté a medio hacer
            if (Mode == MapMode.BoundaryNew && _draft.Count > 0)
            {
                _draft.Clear();
                InvalidateVisual();
                e.Handled = true;
            }
            else if (Mode == MapMode.ZoneNew && _draft.Count > 0)
            {
                _draft.Clear();
                InvalidateVisual();
                e.Handled = true;
            }
            else if (Mode == MapMode.DeletePoly && _delDraft.Count > 0)
            {
                _delDraft.Clear();
                InvalidateVisual();
                e.Handled = true;
            }
            else if (Mode == MapMode.Profile)
            {
                bool had = _profP1 || ProfileLine != null;
                _profP1 = false;
                ProfileCancelHappened?.Invoke();
                if (had) InvalidateVisual();
                e.Handled = true;
            }
            else if (Mode == MapMode.Direction)
            {
                bool had = _dirP1 || DirectionLine != null;
                _dirP1 = false;
                DirectionCancelHappened?.Invoke();
                if (had) InvalidateVisual();
                e.Handled = true;
            }
            else if (Mode == MapMode.Transversal)
            {
                bool had = _xtP1 || CrossLine != null;
                _xtP1 = false;
                CrossCancelHappened?.Invoke();
                if (had) InvalidateVisual();
                e.Handled = true;
            }
            else if (Mode == MapMode.BoundaryEdit)
            {
                int v = HitVertex(pos);
                if (v >= 0)
                {
                    VertexDeletedHappened?.Invoke(v);
                    e.Handled = true;
                }
            }
            return;
        }
        if (!props.IsLeftButtonPressed) return;

        _pressing = true;
        _pressPos = pos;
        _moved = false;
        e.Pointer.Capture(this);

        if (Mode == MapMode.BoundaryEdit && Field != null)
        {
            _dragV = HitVertex(pos);
            _snapshotTaken = false;
            if (_dragV >= 0) return; // arrastre de vértice; sin paneo
        }

        _dragging = true; // candidato a paneo (el incremental usa _pressPos)
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var pos = e.GetPosition(this);
        e.Pointer.Capture(null);

        if (_dragV >= 0)
        {
            if (_snapshotTaken) VertexDragEnded?.Invoke();
            _dragV = -1;
            _snapshotTaken = false;
            _pressing = false;
            InvalidateVisual();
            return;
        }

        if (_pressing && !_moved)
        {
            // clic limpio según el modo
            var (ce, cn) = ToEN(pos);
            if (Mode == MapMode.BoundaryNew)
            {
                // cerrar el polígono: clic sobre el primer vértice DEL BORRADOR
                // con ≥3 (antes miraba el límite existente y nunca cerraba)
                if (_draft.Count >= 3 && HitDraftVertex(_draft, pos) == 0)
                {
                    var poly = new List<(double E, double N)>(_draft);
                    _draft.Clear();
                    BoundaryCreatedHappened?.Invoke(poly);
                }
                else
                {
                    _draft.Add((ce, cn));
                }
                InvalidateVisual();
            }
            else if (Mode == MapMode.ZoneNew)
            {
                // cerrar la zona: clic sobre el primer vértice del borrador
                if (_draft.Count >= 3 && HitDraftVertex(_draft, pos) == 0)
                {
                    var poly = new List<(double E, double N)>(_draft);
                    _draft.Clear();
                    ZoneCreatedHappened?.Invoke(poly); // la VM la numera y la activa
                }
                else
                {
                    _draft.Add((ce, cn));
                }
                InvalidateVisual();
            }
            else if (Mode == MapMode.BoundaryEdit && Field != null)
            {
                var seg = HitSegment(pos);
                if (seg.HasValue)
                {
                    VertexInsertedHappened?.Invoke(seg.Value.seg + 1, seg.Value.e, seg.Value.n);
                    InvalidateVisual();
                }
            }
            else if (Mode == MapMode.DeletePoly)
            {
                // cerrar el polígono: clic sobre el primer vértice con ≥3
                if (_delDraft.Count >= 3 &&
                    HitDraftVertex(_delDraft, pos) == 0)
                {
                    var poly = new List<(double E, double N)>(_delDraft);
                    _delDraft.Clear();
                    DeletePolyClosedHappened?.Invoke(poly); // confirmación fuera
                }
                else
                {
                    _delDraft.Add((ce, cn));
                }
                InvalidateVisual();
            }
            else if (Mode == MapMode.Profile)
            {
                if (!_profP1)
                {
                    _profA = (ce, cn);
                    _profP1 = true;
                }
                else
                {
                    _profP1 = false;
                    ProfileDrawnHappened?.Invoke(_profA.e, _profA.n, ce, cn);
                }
                InvalidateVisual();
            }
            else if (Mode == MapMode.Direction)
            {
                if (!_dirP1)
                {
                    _dirA = (ce, cn);
                    _dirP1 = true;
                }
                else
                {
                    _dirP1 = false;
                    DirectionDrawnHappened?.Invoke(_dirA.e, _dirA.n, ce, cn);
                }
                InvalidateVisual();
            }
            else if (Mode == MapMode.Transversal)
            {
                if (!_xtP1)
                {
                    // el inicio se proyecta sobre el eje de la principal
                    // (petición del usuario): la flecha nace de ella y solo
                    // fija el signo; proyectar no cambia la componente ⟂
                    var dl = DirectionLine;
                    if (dl != null)
                    {
                        double ue = dl.E1 - dl.E0, un = dl.N1 - dl.N0;
                        double t = ((ce - dl.E0) * ue + (cn - dl.N0) * un) /
                            Math.Max(1e-9, ue * ue + un * un);
                        _xtA = (dl.E0 + ue * t, dl.N0 + un * t);
                    }
                    else _xtA = (ce, cn);
                    _xtP1 = true;
                }
                else
                {
                    _xtP1 = false;
                    CrossDrawnHappened?.Invoke(_xtA.e, _xtA.n, ce, cn);
                }
                InvalidateVisual();
            }
        }

        _pressing = false;
        _dragging = false;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pos = e.GetPosition(this);

        if (_pressing && !_moved &&
            (Math.Abs(pos.X - _pressPos.X) > 4 || Math.Abs(pos.Y - _pressPos.Y) > 4))
            _moved = true;

        // hover de puntos (survey) o de celda cut/relleno en cm y cota de
        // diseño en propuesto (petición del usuario), siempre fuera de arrastres
        if (!_pressing && View == MapView.Survey)
        {
            var h = HitPoint(pos);
            if (!ReferenceEquals(h, _hover))
            {
                _hover = h;
                InvalidateVisual();
            }
        }
        else if (!_pressing && (View == MapView.CutFill || View == MapView.Proposed))
        {
            UpdateCutFillHover(pos);
        }

        if (_dragV >= 0 && _moved && Field != null)
        {
            if (!_snapshotTaken) { VertexDragBegan?.Invoke(); _snapshotTaken = true; }
            var (ce, cn) = ToEN(pos);
            VertexMovedLive?.Invoke(_dragV, ce, cn);
            InvalidateVisual();
            return;
        }

        if (_dragging && _moved)
        {
            _pan += pos - _pressPos;
            _pressPos = pos;
            // el contenido se movió bajo el cursor: sin tooltip hasta el
            // siguiente movimiento del ratón
            _hover = null;
            _hoverCellIdx = -1;
            _hoverCellDesign = null;
            InvalidateVisual();
            return;
        }

        if (Mode == MapMode.BoundaryNew || Mode == MapMode.DeletePoly ||
            Mode == MapMode.ZoneNew ||
            (Mode == MapMode.Profile && _profP1) ||
            (Mode == MapMode.Direction && _dirP1) ||
            (Mode == MapMode.Transversal && _xtP1))
        {
            _cursorEN = ToEN(pos);
            InvalidateVisual();
        }
    }

    // el cursor sale del mapa: sin tooltips colgados de la última posición
    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hover != null || _hoverCellIdx >= 0)
        {
            _hover = null;
            _hoverCellIdx = -1;
            _hoverCellDesign = null;
            InvalidateVisual();
        }
    }

    // vértice más próximo de un polígono en curso (umbral 10 px)
    private int HitDraftVertex(List<(double e, double n)> draft, Point pos)
    {
        int best = -1; double bestD = 100;
        for (int i = 0; i < draft.Count; i++)
        {
            var p = ToScreen(draft[i].e, draft[i].n);
            double d = (p.X - pos.X) * (p.X - pos.X) + (p.Y - pos.Y) * (p.Y - pos.Y);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }
}
