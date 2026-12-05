// SurveyField — modelo de una parcela importada (fase 1, it15.1)
// Un punto de survey en coordenadas locales (Este, Norte) ya proyectado,
// con su código clasificado y la calidad del fix si venía del autosave.
namespace OG3DDesign.Core;

public class SurveyPoint
{
    public double E;
    public double N;
    public double Alt;
    public int Code;      // 0 = mb_4g, 2 = PER, 3 = GRD
    public string Tag;    // sufijo original (mb_4g, PER, GRD, auto)
    public int Fix;       // fixQuality del autosave (4 = RTK fixed); 4 por defecto en .ags
}

public class SurveyField
{
    public string Name = "";
    public string Folder = "";
    public double OriginLat;
    public double OriginLon;
    public List<SurveyPoint> Points = new();

    // it15.7: parámetros del solucionador leídos del .og3d (null en campos
    // importados de survey o en proyectos v1); el VM los vuelca al panel al
    // abrir el proyecto para poder recalcular y exportar sin re-teclearlos
    public ProjectIO.DesignParamsData SavedDesign;

    // límite editable (fase 2): polígono en orden de grabación, separado de
    // los puntos PER (borrar puntos no rompe el límite; crear uno nuevo lo
    // sustituye). Se inicializa desde los PER al importar.
    public List<(double E, double N)> BoundaryPoly = new();

    // zonas de diseño (fase 4a): polígonos numerados Z1, Z2… cada una con su
    // propia caída/pendiente/suavizado; se resuelven con SolveZones y la
    // malla combinada mezcla los planos en las uniones (ZoneBlend)
    public List<DesignZone> Zones = new();

    public double BoundaryAreaHa;                 // fórmula del polígono sobre el límite
    public double MinE, MaxE, MinN, MaxN, MinAlt, MaxAlt;
    public int CountGrd, CountPer, CountMb, CountLowFix;

    // resultado del ajuste libre (desagüe natural)
    public double NaturalFallAzimuth;
    public double NaturalSlopePercent;
    public double MeanAlt;

    public bool HasBoundary => BoundaryPoly.Count > 2;

    // puntos descartados por Sanitize (cota imposible, p.ej. 100 m sin fix)
    public int DroppedBadAlt;

    // Sanitize — quita puntos con altura imposible (it15.5): el benchmark
    // automático mb_4g puede grabarse sin fix y el receptor entrega el
    // centinela 100.000 m (visto en closa major: 10 puntos a 100 m en una
    // parcela a ~16 m). Esos puntos envenenan la interpolación del terreno
    // en OG3D (cortes fantasma de metros junto al borde este). Regla: la
    // mediana de todas las cotas define lo plausible; se descarta todo punto
    // que se desvíe más de 25 m (ninguna parcela de nivelación varía tanto).
    public void Sanitize()
    {
        if (Points.Count < 4) return;
        var alts = Points.Select(p => p.Alt).OrderBy(a => a).ToList();
        double median = alts[alts.Count / 2];
        int before = Points.Count;
        Points.RemoveAll(p => Math.Abs(p.Alt - median) > 25);
        DroppedBadAlt = before - Points.Count;
        if (DroppedBadAlt > 0) RecomputeStats();
    }

    public (double e, double n) Centroid()
    {
        if (Points.Count == 0) return (0, 0);
        int n = 0; double se = 0, sn = 0;
        foreach (var p in Points)
            if (p.Code != 2) { se += p.E; sn += p.N; n++; }
        return n > 0 ? (se / n, sn / n) : (0, 0);
    }

    public void RecomputeStats()
    {
        var ter = Points.Where(p => p.Code != 2).ToList();
        var per = Points.Where(p => p.Code == 2).ToList();
        CountGrd = Points.Count(p => p.Code == 3);
        CountPer = per.Count;
        CountMb = Points.Count(p => p.Code == 0);
        CountLowFix = Points.Count(p => p.Fix > 0 && p.Fix < 4);
        if (ter.Count > 0)
        {
            MinE = ter.Min(p => p.E); MaxE = ter.Max(p => p.E);
            MinN = ter.Min(p => p.N); MaxN = ter.Max(p => p.N);
            MinAlt = ter.Min(p => p.Alt); MaxAlt = ter.Max(p => p.Alt);
        }
        if (BoundaryPoly.Count > 2)
        {
            double area = 0;
            for (int i = 0; i < BoundaryPoly.Count; i++)
            {
                var a = BoundaryPoly[i]; var b = BoundaryPoly[(i + 1) % BoundaryPoly.Count];
                area += a.E * b.N - b.E * a.N;
            }
            BoundaryAreaHa = Math.Abs(area) / 2.0 / 10000.0;
        }
        else BoundaryAreaHa = 0;
        var fit = PlaneSolver.FitFreePlane(ter);
        NaturalFallAzimuth = fit.fallAzimuth;
        NaturalSlopePercent = fit.slopePercent;
        MeanAlt = ter.Count > 0 ? ter.Average(p => p.Alt) : 0;
    }

    // --- dentro/fuera de polígono (borrado por área, fase 2.1) --------------

    // ray casting even-odd en coordenadas locales (Este, Norte)
    public static bool PointInPoly(double e, double n, List<(double E, double N)> poly)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var a = poly[i]; var b = poly[j];
            if ((a.N > n) != (b.N > n) &&
                e < (b.E - a.E) * (n - a.N) / (b.N - a.N) + a.E)
                inside = !inside;
        }
        return inside;
    }

    public int CountInsidePoly(List<(double E, double N)> poly) =>
        Points.Count(p => PointInPoly(p.E, p.N, poly));

    // borra los puntos dentro del polígono; devuelve cuántos cayeron dentro
    public int RemoveInsidePoly(List<(double E, double N)> poly)
    {
        int before = Points.Count;
        Points.RemoveAll(p => PointInPoly(p.E, p.N, poly));
        return before - Points.Count;
    }
}
