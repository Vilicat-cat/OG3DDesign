// DesignSolver — solucionador del plano de diseño y volúmenes (fase 3).
// Puerto de la matemática validada del prototipo CutFillSolver (fase 0 y
// tabla 2 del plan): mínimos cuadrados con 3/2/1 incógnitas según el modo,
// anclaje implícito en el centroide, malla regular de 1 m recortada por el
// límite, volúmenes de corte y relleno y desplazamiento del intercepto por
// bisección hasta el ratio objetivo (encogimiento del suelo).
namespace OG3DDesign.Core;

// plano de diseño z(E,N) = a + b·E + c·N (misma convención que el prototipo)
public readonly record struct DesignPlane(double A, double B, double C)
{
    public double At(double e, double n) => A + B * e + C * n;

    public double SlopePct => Math.Sqrt(B * B + C * C) * 100.0;

    // acimut de caída (0=N, 90=E): el gradiente (b,c) apunta hacia ascenso,
    // la caída es la dirección contraria
    public double FallAzimuth
    {
        get
        {
            double az = Math.Atan2(-B, -C) * 180.0 / Math.PI;
            return az < 0 ? az + 360.0 : az;
        }
    }
}

// los tres modos del solucionador (apartado 4.4 del plan)
public enum DesignMode
{
    Free,           // mínimos cuadrados completos: dirección y pendiente salen del terreno
    Direction,      // acimut de caída fijado; pendiente e intercepto por LS
    DirectionSlope, // acimut y pendiente fijados; solo queda el intercepto (centroide)
}

public class DesignResult
{
    public DesignPlane Plane;                       // definitivo (incluye δ del ratio)
    public DesignPlane BasePlane;                   // antes del desplazamiento
    public DesignMode Mode;
    public double RequestedAzimuth = double.NaN;    // NaN en modo libre
    public double RequestedSlopePct = double.NaN;   // NaN salvo modo dir+pend
    public double DeltaApplied;                     // desplazamiento del intercepto
    public double TargetRatio = double.NaN;         // NaN si no se pidió ratio
    public double CutM3, FillM3;
    public double Ratio => FillM3 > 1e-9 ? CutM3 / FillM3 : double.PositiveInfinity;
    public int Cells;
    public double CellStep = 1.0;
    public int GridW, GridH;
    public double GridE0, GridN0;   // centro de la celda [i,j] = (E0+(i+.5)·step, N0+(j+.5)·step)
    public double[] Diff = Array.Empty<double>();   // diseño − existente (NaN: sin puntos cerca)
    public double MaxAbsDiff;                       // para la escala del mapa y la leyenda
    public double MaxCut, MaxFill;                  // profundidad/altura máximas (leyenda)
    public double CentroidE, CentroidN, MeanAlt;
    public bool AnchorUsed;
    public double AnchorAlt;
    public double SlopeMin, SlopeMax;
    public double SignedSlopePct;   // con signo: negativa = el plano sube hacia la caída pedida
    public double CrossSlopePct;    // transversal pedida (%; signo = lado; 0 = sin ella)
    public double MainSlopePct = double.NaN; // pendiente de la principal antes de añadir la transversal
    // ajuste a las cotas reales del campo (petición del usuario): true cuando
    // la pendiente y el intercepto salieron del rango real de cotas del
    // terreno; guarda el rango y el margen para el resumen del panel
    public bool FitToReal;
    public double RealMargin, RealZmax, RealZmin;
    // zonas (fase 4a): resultado por zona, superficies mezcladas y evaluación
    // puntual de la cota de diseño (mezcla en las uniones); ProposedAlt guarda
    // la cota por celda cuando no hay un único plano que la dé (null = usar Plane)
    public int ZoneId;                              // 0 = campo entero, 1+ = Zn
    public List<DesignResult> ZonesRuns = new();    // un resultado por zona
    public List<ZoneSurface> Surfaces;              // para ZoneBlend / ElevationAt
    public double ZonesGapPct;                      // % de celdas del campo sin zona
    public bool IsZones => Surfaces != null && ZonesRuns.Count > 0;
    public double[] ProposedAlt;
    public Func<double, double, double> ElevationAt;
    // avisos para la UI: claves i18n con sus argumentos
    public List<(string key, object[] args)> Warnings = new();
}

public static class DesignSolver
{
    // radios crecientes del muestreo vecino-más-próximo por celda (igual que
    // el perfil: donde no hay puntos la celda queda a NaN, no se inventa cota)
    static readonly double[] Radii = { 2, 4, 8, 16, 32 };

    // ---- álgebra (puerto del prototipo) ------------------------------------

    static double[] Solve3(double[,] A, double[] b)
    {
        double[][] m = new double[3][];
        for (int i = 0; i < 3; i++)
        {
            m[i] = new double[4];
            for (int j = 0; j < 3; j++) m[i][j] = A[i, j];
            m[i][3] = b[i];
        }
        for (int col = 0; col < 3; col++)
        {
            int piv = col;
            for (int r = col + 1; r < 3; r++)
                if (Math.Abs(m[r][col]) > Math.Abs(m[piv][col])) piv = r;
            (m[col], m[piv]) = (m[piv], m[col]);
            for (int r = col + 1; r < 3; r++)
            {
                double f = m[r][col] / m[col][col];
                for (int c2 = col; c2 <= 3; c2++) m[r][c2] -= f * m[col][c2];
            }
        }
        double[] x = new double[3];
        for (int r = 2; r >= 0; r--)
        {
            double sum = m[r][3];
            for (int c2 = r + 1; c2 < 3; c2++) sum -= m[r][c2] * x[c2];
            x[r] = sum / m[r][r];
        }
        return x;
    }

    sealed class XYZ { public double E, N, Z; }

    // modo libre: LS de z = a + b·E + c·N (3 incógnitas)
    static DesignPlane FitFree(List<XYZ> pts)
    {
        double n = pts.Count, sE = 0, sN = 0, sZ = 0, sEE = 0, sEN = 0, sNN = 0, sEZ = 0, sNZ = 0;
        foreach (var p in pts)
        {
            sE += p.E; sN += p.N; sZ += p.Z;
            sEE += p.E * p.E; sEN += p.E * p.N; sNN += p.N * p.N;
            sEZ += p.E * p.Z; sNZ += p.N * p.Z;
        }
        var x = Solve3(new double[,] { { n, sE, sN }, { sE, sEE, sEN }, { sN, sEN, sNN } },
                       new[] { sZ, sEZ, sNZ });
        return new DesignPlane(x[0], x[1], x[2]);
    }

    // dirección fijada (acimut de caída θ): z = a − s·u con u = E·sinθ + N·cosθ;
    // quedan dos incógnitas (a, s) y el ajuste las resuelve por Cramer. El
    // anclaje NO se pregunta: sale solo y cae en el centroide.
    static (DesignPlane pl, double slopePct) FitDirectionLocked(List<XYZ> pts, double azDeg)
    {
        double th = azDeg * Math.PI / 180.0;
        double fe = Math.Sin(th), fn = Math.Cos(th);
        double n = pts.Count, su = 0, suu = 0, sz = 0, suz = 0;
        foreach (var p in pts)
        {
            double u = p.E * fe + p.N * fn;
            su += u; suu += u * u; sz += p.Z; suz += u * p.Z;
        }
        // z = a − s·u → [n −su; −su suu]·[a;s] = [sz; −suz]
        double det = n * suu - su * su;
        double a = (sz * suu - su * suz) / det;
        double s = (su * sz - n * suz) / det;
        return (new DesignPlane(a, -s * fe, -s * fn), s * 100.0);
    }

    // dirección y pendiente fijadas: solo queda el intercepto, y el LS lo
    // coloca exactamente en el centroide (media de cotas) del survey
    static DesignPlane FitDirectionSlopeLocked(List<XYZ> pts, double azDeg, double slopePct)
    {
        double th = azDeg * Math.PI / 180.0;
        double fe = Math.Sin(th), fn = Math.Cos(th);
        double s = slopePct / 100.0;
        double sum = 0;
        foreach (var p in pts) sum += p.Z + s * (p.E * fe + p.N * fn);
        return new DesignPlane(sum / pts.Count, -s * fe, -s * fn);
    }

    // ---- survey -------------------------------------------------------------

    // puntos de terreno (no PER) dentro del límite y, si se da, dentro del
    // polígono de zona: con zonas cada ajuste solo ve sus propios puntos
    public static List<SurveyPoint> TerrainInside(SurveyField f,
        List<(double E, double N)> boundary = null)
    {
        var list = new List<SurveyPoint>();
        foreach (var p in f.Points)
            if (p.Code != 2 && SurveyField.PointInPoly(p.E, p.N, f.BoundaryPoly)
                && (boundary == null || SurveyField.PointInPoly(p.E, p.N, boundary)))
                list.Add(p);
        return list;
    }

    // ---- orquestación -------------------------------------------------------

    // (el proyecto Core no usa anotaciones nullable: un resultado null indica
    // que no hubo datos suficientes)
    public static DesignResult Solve(SurveyField f, DesignMode mode,
        double azDeg, double slopePct, double slopeMin, double slopeMax,
        bool applyRatio, double targetRatio, bool anchorToElev, double anchorAlt,
        double crossPct = 0, List<(double E, double N)> boundary = null,
        double bandHalfM = 0, (double E0, double N0, double E1, double N1)? bandSeg = null,
        bool fitToReal = false, double realMargin = 0.10)
    {
        var inside = TerrainInside(f, boundary);
        if (inside.Count < 10 || !f.HasBoundary) return null;

        var res = new DesignResult
        {
            Mode = mode,
            SlopeMin = slopeMin,
            SlopeMax = slopeMax,
        };
        foreach (var p in inside)
        {
            res.CentroidE += p.E; res.CentroidN += p.N; res.MeanAlt += p.Alt;
        }
        res.CentroidE /= inside.Count; res.CentroidN /= inside.Count;
        res.MeanAlt /= inside.Count;

        var pts = new List<XYZ>(inside.Count);
        foreach (var p in inside)
            pts.Add(new XYZ { E = p.E, N = p.N, Z = p.Alt });

        // anclaje opcional (sustituye al centroide): trasladar el origen a
        // (centroide, cota fija) fuerza el plano a pasar por ese punto; sin
        // anclaje el LS lo coloca solo en el centroide (cota media). El
        // ajuste a cotas reales lo deja sin efecto: él solo fija pendiente
        // e intercepto a partir del rango real
        if (anchorToElev && !fitToReal)
        {
            foreach (var p in pts) { p.E -= res.CentroidE; p.N -= res.CentroidN; p.Z -= anchorAlt; }
            res.AnchorUsed = true;
            res.AnchorAlt = anchorAlt;
        }

        // limitar la pendiente al rango pedido (mín. de desagüe / máx. de
        // trabajo). Pendiente 0 tecleada = superficie plana buscada (franja
        // de la tubería, zona de recogida): se respeta y se avisa; entre 0
        // y el mínimo sigue el clamp de desagüe. El ajuste a cotas reales
        // calcula su propia pendiente y se salta estos límites (avisa si
        // cae fuera del rango)
        if (!fitToReal && mode == DesignMode.DirectionSlope && slopePct < slopeMin)
        {
            if (Math.Abs(slopePct) <= 1e-9)
            {
                res.Warnings.Add(("warnZeroSlopeFmt", Array.Empty<object>()));
            }
            else
            {
                slopePct = slopeMin;
                res.Warnings.Add(("warnSlopeClampedFmt", new object[] { slopeMin, slopeMin, slopeMax }));
            }
        }
        else if (!fitToReal && mode == DesignMode.DirectionSlope && slopePct > slopeMax)
        {
            slopePct = slopeMax;
            res.Warnings.Add(("warnSlopeClampedFmt", new object[] { slopeMax, slopeMin, slopeMax }));
        }

        DesignPlane base0;
        switch (mode)
        {
            case DesignMode.Free:
                base0 = FitFree(pts);
                res.SignedSlopePct = base0.SlopePct;
                break;
            case DesignMode.Direction:
                (base0, double sDir) = FitDirectionLocked(pts, azDeg);
                res.RequestedAzimuth = azDeg;
                res.SignedSlopePct = sDir;
                if (sDir < 0)
                    res.Warnings.Add(("warnNegSlopeFmt", new object[] { f.NaturalFallAzimuth }));
                break;
            default: // DirectionSlope
                base0 = FitDirectionSlopeLocked(pts, azDeg, slopePct);
                res.RequestedAzimuth = azDeg;
                res.RequestedSlopePct = slopePct;
                res.SignedSlopePct = slopePct;
                break;
        }

        // en modo libre o dirección: si la pendiente sale fuera del rango se
        // reajusta fijándola al valor limitado con la dirección del ajuste
        if (!fitToReal && mode != DesignMode.DirectionSlope)
        {
            double s = base0.SlopePct;
            if (s < slopeMin || s > slopeMax)
            {
                double clamped = Math.Clamp(s, slopeMin, slopeMax);
                base0 = FitDirectionSlopeLocked(pts, base0.FallAzimuth, clamped);
                res.Warnings.Add(("warnSlopeClampedFmt", new object[] { clamped, slopeMin, slopeMax }));
            }
        }

        // ajustar a las cotas reales del campo (petición del usuario): la
        // pendiente y el intercepto no salen del ajuste por mínimos cuadrados
        // sino del rango real de cotas del terreno a lo largo de la caída:
        // el plano queda dentro de [mín+margen, máx−margen] y los corte y
        // relleno se quedan cerca del margen en los extremos. Gana al
        // anclaje y a los límites de pendiente (avisa si se sale del rango
        // de trabajo). Con zonas, cada zona usa el rango real de SUS puntos
        if (fitToReal)
        {
            double zmax = double.MinValue, zmin = double.MaxValue;
            foreach (var p in pts)
            {
                zmax = Math.Max(zmax, p.Z);
                zmin = Math.Min(zmin, p.Z);
            }
            // dirección: la pedida en los modos con dirección; en el libre,
            // la que sale del ajuste (base0 ya la lleva)
            double th = (mode == DesignMode.Free ? base0.FallAzimuth : azDeg)
                * Math.PI / 180.0;
            double fe = Math.Sin(th), fn = Math.Cos(th);
            double umin = double.MaxValue, umax = double.MinValue;
            foreach (var p in pts)
            {
                double u = p.E * fe + p.N * fn;
                umin = Math.Min(umin, u);
                umax = Math.Max(umax, u);
            }
            double m = Math.Max(0, realMargin);
            double span = zmax - zmin - 2 * m;
            double du = umax - umin;
            if (du < 1e-6)
            {
                // puntos en una línea perpendicular a la caída: sin datos
                // para derivar una pendiente del rango
                res.Warnings.Add(("warnRealFitNoDirFmt", Array.Empty<object>()));
            }
            else if (span <= 1e-9)
            {
                // relieve menor que 2·margen: superficie plana en la cota
                // media del rango real (misma convención que la franja)
                base0 = new DesignPlane((zmax + zmin) / 2, 0, 0);
                res.SignedSlopePct = 0;
                res.FitToReal = true;
                res.RealMargin = m; res.RealZmax = zmax; res.RealZmin = zmin;
                res.Warnings.Add(("warnRealFitFlatFmt", Array.Empty<object>()));
            }
            else
            {
                double s = span / du;
                // el intercepto deja el techo del plano en zmax−m: cae en el
                // extremo de aguas arriba (u mínimo); aguas abajo queda en
                // zmin+m por construcción
                base0 = new DesignPlane(zmax - m + s * umin, -s * fe, -s * fn);
                res.SignedSlopePct = s * 100.0;
                res.FitToReal = true;
                res.RealMargin = m; res.RealZmax = zmax; res.RealZmin = zmin;
                if (res.SignedSlopePct < slopeMin || res.SignedSlopePct > slopeMax)
                    res.Warnings.Add(("warnRealFitSlopeFmt",
                        new object[] { res.SignedSlopePct, slopeMin, slopeMax }));
            }
        }

        // dirección fijada que lucha contra el desagüe natural multiplica la obra:
        // avisar cuando el acimut pedido se opone (>90°) al del ajuste libre
        if (mode != DesignMode.Free)
        {
            double diff = Math.Abs(azDeg - f.NaturalFallAzimuth) % 360.0;
            if (diff > 90.0 && diff < 270.0)
                res.Warnings.Add(("warnOppositeFmt", new object[] { f.NaturalFallAzimuth }));
        }

        if (res.AnchorUsed)
            base0 = new DesignPlane(base0.A + res.AnchorAlt, base0.B, base0.C);

        // pendiente transversal (petición del usuario): inclinar el plano en
        // la perpendicular a la caída principal. La principal tiene
        // preferencia: conserva su acimut y su pendiente (ya limitada al
        // rango); la transversal solo añade componente y el intercepto no se
        // toca, así el plano sigue pasando por el anclaje (o la cota media).
        // Signo positivo = cae hacia θ+90° (a la derecha de la caída pedida).
        res.CrossSlopePct = crossPct;
        Func<double, double, double> at = (e, n) => base0.At(e, n);
        // franja pedida sin eje o sin transversal: no cambia la superficie;
        // avisar en vez de ignorarla en silencio
        if (bandHalfM > 1e-9)
        {
            if (!bandSeg.HasValue)
                res.Warnings.Add(("warnBandNoDirFmt", Array.Empty<object>()));
            else if (Math.Abs(crossPct) <= 1e-9)
                res.Warnings.Add(("warnBandNoCrossFmt", Array.Empty<object>()));
        }
        if (Math.Abs(crossPct) > 1e-9)
        {
            res.MainSlopePct = base0.SlopePct; // la principal antes de la ⟂
            // acimut de la inclinación ⟂: el trazado/tecleado cuando existe
            // (modos con dirección); el derivado del plano degenera a 0° con
            // pendiente 0 exacta — atan2(±0, ±0) — y aplicaría la transversal
            // sobre el eje de caída en vez de perpendicular (invisible)
            double th = (mode == DesignMode.Direction || mode == DesignMode.DirectionSlope
                ? azDeg : base0.FallAzimuth) * Math.PI / 180.0;
            double s = base0.SlopePct / 100.0;
            double sx = crossPct / 100.0;
            if (bandHalfM > 1e-9 && bandSeg.HasValue)
            {
                // franja plana (tejado con la loma achatada): transversal 0
                // dentro de la franja, centrada en la línea de dirección
                // trazada (ahí va la tubería de riego), y caída simétrica a
                // ambos lados fuera de ella (perfil / - \). Manda la
                // magnitud: el signo de la traza no cambia el perfil.
                var sg = bandSeg.Value;
                double tth = Math.Atan2(sg.E1 - sg.E0, sg.N1 - sg.N0);
                double px = Math.Cos(tth), py = -Math.Sin(tth);
                double mag = Math.Abs(sx);
                at = (e, n) =>
                {
                    double d = Math.Abs((e - sg.E0) * px + (n - sg.N0) * py) - bandHalfM;
                    return d > 0 ? base0.At(e, n) - mag * d : base0.At(e, n);
                };
                res.ElevationAt = at; // perfil y gráfico usan la superficie real
            }
            else
            {
                base0 = new DesignPlane(base0.A,
                    -(s * Math.Sin(th) + sx * Math.Cos(th)),
                    -(s * Math.Cos(th) - sx * Math.Sin(th)));
            }
            double total = Math.Sqrt(s * s + sx * sx) * 100.0;
            if (total > slopeMax)
                res.Warnings.Add(("warnCrossSteepFmt", new object[] { total, slopeMax }));
        }

        // malla de 1 m recortada por el límite (diseño − existente por celda)
        // (it15.7) la superficie de muestreo también en diseños sin zonas:
        // antes solo se asignaba con franja+transversal y ExportAgd abortaba
        // en silencio (Design.ElevationAt == null) justo con un diseño
        // calculado; BuildGrid usa la misma `at`, así que la superficie
        // coincide exactamente con los corte/relleno mostrados
        res.ElevationAt = at;
        BuildGrid(f, boundary, at, res);
        res.BasePlane = base0;
        res.Plane = base0;

        var (cut0, fill0, cells0) = VolumesOf(res, 0);
        res.CutM3 = cut0; res.FillM3 = fill0; res.Cells = cells0;

        // ratio objetivo: desplazar el intercepto por bisección (δ monótono).
        // Con el ajuste a cotas reales el intercepto ya lo fija el rango
        // real y un desplazamiento lo rompería: se omite con aviso
        if (applyRatio && targetRatio > 0 && res.FitToReal)
        {
            res.Warnings.Add(("warnRealFitRatioFmt", Array.Empty<object>()));
        }
        else if (applyRatio && targetRatio > 0)
        {
            res.TargetRatio = targetRatio;
            var (delta, cut1, fill1) = ShiftForRatio(res, targetRatio);
            if (double.IsNaN(delta))
            {
                res.Warnings.Add(("warnRatioFmt", new object[] { targetRatio }));
            }
            else
            {
                res.DeltaApplied = delta;
                res.Plane = new DesignPlane(base0.A + delta, base0.B, base0.C);
                res.CutM3 = cut1; res.FillM3 = fill1;
                // la cota por celda también se desplaza (vista propuesto)
                if (res.ProposedAlt != null)
                    for (int k = 0; k < res.ProposedAlt.Length; k++)
                        if (!double.IsNaN(res.ProposedAlt[k])) res.ProposedAlt[k] += delta;
            }
        }
        return res;
    }

    // ---- diseño por zonas (fase 4a) -----------------------------------------

    // resuelve cada zona con el mismo pipeline que el campo entero (ajuste,
    // límites de pendiente y ratio por zona) y construye la malla combinada
    // con el suavizado en las uniones (ZoneBlend). Una zona sin caída propia
    // se ajusta libre. Fuera de las zonas no se diseña (aviso si es > 1 %).
    // anchorAlt: cota escrita por el usuario (compartida) o null → la media
    // de cada zona. Las cotas y volúmenes finales salen de la malla mezclada;
    // el resultado de cada zona queda en ZonesRuns para el resumen.
    // fitToReal: cada zona ajusta sus cotas al rango real de SUS puntos
    public static DesignResult SolveZones(SurveyField f, List<DesignZone> zones,
        DesignMode mode, double azDeg, double slopePct, double slopeMin, double slopeMax,
        bool applyRatio, double targetRatio, bool anchorToElev, double? anchorAlt,
        bool fitToReal = false, double realMargin = 0.10)
    {
        if (zones.Count == 0 || !f.HasBoundary) return null;
        var combined = new DesignResult
        {
            SlopeMin = slopeMin,
            SlopeMax = slopeMax,
            Surfaces = new List<ZoneSurface>(),
        };
        // el detalle (rango y margen de cada zona) vive en ZonesRuns; la
        // marca en el combinado solo informa al panel de que hubo ajuste
        combined.FitToReal = fitToReal;
        foreach (var z in zones)
        {
            if (z.Poly.Count < 3) continue;
            // modo efectivo: una zona sin dirección trazada se ajusta libre;
            // dirección+pendiente sin pendiente propia cae a solo dirección
            var zmode = double.IsNaN(z.FallAzimuth) ? DesignMode.Free : mode;
            double zAz = double.IsNaN(z.FallAzimuth) ? 0 : z.FallAzimuth;
            double zSlope = double.IsNaN(z.SlopePct) ? slopePct : z.SlopePct;
            if (zmode == DesignMode.DirectionSlope && double.IsNaN(zSlope))
                zmode = DesignMode.Direction;
            // anclaje: cota escrita para todas las zonas o la media de la suya
            double? zAnchor = null;
            if (anchorToElev)
            {
                var zPts = TerrainInside(f, z.Poly);
                zAnchor = anchorAlt ?? (zPts.Count > 0 ? zPts.Average(p => p.Alt) : 0);
            }
            double bandHalf = Math.Max(0, z.FlatBandM) / 2.0;
            var run = Solve(f, zmode, zAz, zSlope, slopeMin, slopeMax,
                applyRatio, targetRatio, zAnchor.HasValue, zAnchor ?? 0, z.CrossPct, z.Poly,
                bandHalf, z.DirSeg, fitToReal, realMargin);
            if (run == null) continue;
            run.ZoneId = z.Id;
            combined.ZonesRuns.Add(run);
            var sg = z.DirSeg ?? default;
            double tth = Math.Atan2(sg.E1 - sg.E0, sg.N1 - sg.N0);
            bool fold = bandHalf > 1e-9 && z.DirSeg.HasValue;
            combined.Surfaces.Add(new ZoneSurface
            {
                ZoneId = z.Id,
                Poly = z.Poly,
                SmoothM = Math.Max(0, z.SmoothM),
                Plane = run.Plane, // incluye el δ del ratio por zona
                // mismos parámetros de franja que usó Solve para la malla
                // (el término vale 0 si no hay traza o transversal)
                FoldSlope = fold ? Math.Abs(z.CrossPct) : 0,
                FoldHalfM = fold ? bandHalf : 0,
                FoldE0 = sg.E0, FoldN0 = sg.N0,
                FoldPx = Math.Cos(tth), FoldPy = -Math.Sin(tth),
            });
        }
        if (combined.ZonesRuns.Count == 0) return null;

        // malla combinada sobre el límite del campo: cota = mezcla de las
        // superficies de zona; fuera de toda zona la celda queda a NaN
        combined.ElevationAt = (e, n) => ZoneBlend.ElevationAt(e, n, combined.Surfaces!);
        BuildGrid(f, null, combined.ElevationAt, combined);
        var (cut, fill, cells) = VolumesOf(combined, 0); // δ ya aplicado por zona
        combined.CutM3 = cut; combined.FillM3 = fill; combined.Cells = cells;
        // con el ajuste a cotas reales no hay δ por zona (el ratio se omite)
        combined.TargetRatio = applyRatio && !fitToReal ? targetRatio : double.NaN;

        // celdas del campo (dentro del límite) que no caen en ninguna zona
        int total = 0, gap = 0;
        int w = combined.GridW, h = combined.GridH;
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                double e = combined.GridE0 + i * combined.CellStep;
                double n = combined.GridN0 + j * combined.CellStep;
                if (!SurveyField.PointInPoly(e, n, f.BoundaryPoly)) continue;
                total++;
                if (double.IsNaN(combined.Diff[j * w + i])) gap++;
            }
        combined.ZonesGapPct = total > 0 ? 100.0 * gap / total : 0;
        if (combined.ZonesGapPct > 1)
            combined.Warnings.Add(("warnZonesGapFmt", new object[] { combined.ZonesGapPct }));
        return combined;
    }

    // ---- malla de 1 m y volúmenes -------------------------------------------

    // superficie existente por celda: vecino más próximo con radio creciente
    // 2→32 m sobre los puntos de terreno dentro del límite. La cota de diseño
    // llega como función: Plane.At en el caso de un plano y la mezcla
    // ZoneBlend.ElevationAt en el diseño por zonas
    static void BuildGrid(SurveyField f, List<(double E, double N)> boundary,
        Func<double, double, double> designAt, DesignResult res)
    {
        double step = res.CellStep;
        // caja de la malla: la del propio límite (o la de la zona; la malla se
        // recorta después celda a celda)
        var box = boundary ?? f.BoundaryPoly;
        double minE = double.MaxValue, maxE = double.MinValue, minN = double.MaxValue, maxN = double.MinValue;
        foreach (var v in box)
        {
            minE = Math.Min(minE, v.E); maxE = Math.Max(maxE, v.E);
            minN = Math.Min(minN, v.N); maxN = Math.Max(maxN, v.N);
        }
        res.GridE0 = Math.Floor(minE / step) * step + step / 2;
        res.GridN0 = Math.Floor(minN / step) * step + step / 2;
        res.GridW = (int)Math.Ceiling((maxE - res.GridE0 + step / 2) / step);
        res.GridH = (int)Math.Ceiling((maxN - res.GridN0 + step / 2) / step);
        int w = res.GridW, h = res.GridH;
        res.Diff = new double[w * h];
        // cota de diseño por celda (la vista propuesto la usa directamente;
        // con zonas es la mezcla, con un plano coincide con Plane.At salvo δ)
        res.ProposedAlt = new double[w * h];

        var pts = TerrainInside(f, boundary);
        for (int j = 0; j < h; j++)
        {
            double n = res.GridN0 + j * step;
            for (int i = 0; i < w; i++)
            {
                double e = res.GridE0 + i * step;
                int idx = j * w + i;
                if (!SurveyField.PointInPoly(e, n, f.BoundaryPoly) ||
                    (boundary != null && !SurveyField.PointInPoly(e, n, boundary)))
                { res.Diff[idx] = double.NaN; res.ProposedAlt[idx] = double.NaN; continue; }

                double exist = double.NaN;
                foreach (double r in Radii)
                {
                    double r2 = r * r, dmin = r2;
                    foreach (var p in pts)
                    {
                        double d = (p.E - e) * (p.E - e) + (p.N - n) * (p.N - n);
                        if (d <= dmin) { dmin = d; exist = p.Alt; }
                    }
                    if (!double.IsNaN(exist)) break;
                }
                res.Diff[idx] = double.IsNaN(exist) ? double.NaN : designAt(e, n) - exist;
                res.ProposedAlt[idx] = designAt(e, n);
                if (!double.IsNaN(res.Diff[idx]))
                {
                    res.MaxAbsDiff = Math.Max(res.MaxAbsDiff, Math.Abs(res.Diff[idx]));
                    if (res.Diff[idx] < 0) res.MaxCut = Math.Max(res.MaxCut, -res.Diff[idx]);
                    else res.MaxFill = Math.Max(res.MaxFill, res.Diff[idx]);
                }
            }
        }
    }

    // volúmenes con un desplazamiento δ del intercepto sobre la malla cacheada
    public static (double cut, double fill, int cells) VolumesOf(DesignResult res, double delta)
    {
        double cut = 0, fill = 0; int cells = 0;
        double s2 = res.CellStep * res.CellStep;
        var d = res.Diff;
        for (int k = 0; k < d.Length; k++)
        {
            double v = d[k];
            if (double.IsNaN(v)) continue;
            v += delta;
            if (v > 0) fill += v * s2; else cut += -v * s2;
            cells++;
        }
        return (cut, fill, cells);
    }

    // desplaza el intercepto (bisección) hasta que corte/relleno alcance el
    // ratio objetivo; ratio(δ) es monótono decreciente → bisección segura
    static (double delta, double cut, double fill) ShiftForRatio(DesignResult res, double targetRatio)
    {
        double lo = -2.0, hi = 2.0;
        double RatioAt(double dlt)
        {
            var (c, f, _) = VolumesOf(res, dlt);
            return f < 1e-9 ? 999 : c / f;
        }
        if (RatioAt(lo) < targetRatio) return (double.NaN, 0, 0); // inalcanzable
        for (int i = 0; i < 60; i++)
        {
            double mid = (lo + hi) / 2;
            if (RatioAt(mid) > targetRatio) lo = mid; else hi = mid;
        }
        double delta = (lo + hi) / 2;
        var (cut, fill, _) = VolumesOf(res, delta);
        return (delta, cut, fill);
    }
}
