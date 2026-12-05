// DesignZone — zonas de diseño independientes (fase 4a, petición del usuario).
// El caso "campo tejado" (dos vertientes, una que cae al este y otra al oeste)
// se resuelve como en AgEarth: zonas numeradas Z1, Z2… creadas con una
// herramienta igual que la del límite, cada una con su propia caída y
// pendiente, y unos metros de suavizado que se aplican donde se unen dos
// zonas (la costilla): en el borde la mezcla es 50/50 (continua por ambos
// lados) y a la distancia de suavizado manda el plano propio.
//
// Este fichero vive en Core junto al solucionador: la mezcla (ZoneBlend) la
// usan la malla combinada, el perfil y los benchmarks; las trazas visuales
// (líneas de dirección/transversal por zona) son estado de interfaz y
// permanecen en la App.
namespace OG3DDesign.Core;

using System;
using System.Collections.Generic;

// una zona: polígono + parámetros propios (NaN = ajuste libre de la zona)
public class DesignZone
{
    public int Id;                              // 1, 2, … → etiqueta Z1, Z2
    public List<(double E, double N)> Poly = new();
    public double AreaHa;                       // fórmula del polígono
    public double FallAzimuth = double.NaN;     // caída de la zona (°)
    public double SlopePct = double.NaN;        // pendiente fija (%) si se teclea
    public double CrossPct;                     // transversal de la zona (%; 0 = sin)
    public double SmoothM = 5;                  // suavizado en sus bordes (m)
    // franja plana (petición del usuario: tubería de riego en la loma del
    // tejado): ancho total en m con transversal 0, centrado en la línea de
    // dirección trazada; a ambos lados cae con la transversal (perfil / - \)
    public double FlatBandM;                    // 0 = sin franja
    public (double E0, double N0, double E1, double N1)? DirSeg; // traza de dirección (eje de la franja)

    public string Label => "Z" + Id;

    public void RecomputeArea()
    {
        double area = 0;
        for (int i = 0; i < Poly.Count; i++)
        {
            var a = Poly[i]; var b = Poly[(i + 1) % Poly.Count];
            area += a.E * b.N - b.E * a.N;
        }
        AreaHa = Math.Abs(area) / 2.0 / 10000.0;
    }

    // copia profunda para el snapshot de Deshacer
    public DesignZone Clone() => new()
    {
        Id = Id,
        Poly = new List<(double E, double N)>(Poly),
        AreaHa = AreaHa,
        FallAzimuth = FallAzimuth,
        SlopePct = SlopePct,
        CrossPct = CrossPct,
        SmoothM = SmoothM,
        FlatBandM = FlatBandM,
        DirSeg = DirSeg,
    };
}

// superficie resuelta de una zona: polígono + suavizado + plano definitivo
// (con el δ del ratio ya aplicado); la mezcla la evalúa ZoneBlend
public sealed class ZoneSurface
{
    public int ZoneId;
    public List<(double E, double N)> Poly = new();
    public double SmoothM;
    public DesignPlane Plane;

    // parámetros de la franja plana de esta superficie (los mismos que usó
    // el solver para la malla): término 0 salvo franja activa
    public double FoldSlope;                    // magnitud transversal (%)
    public double FoldHalfM;                    // semiancho de la franja (m)
    public double FoldE0, FoldN0;               // origen del eje (traza de dirección)
    public double FoldPx, FoldPy;               // perpendicular unitaria al eje
}

public static class ZoneBlend
{
    // término de la franja plana: 0 dentro del semiancho y −transversal·
    // (distancia sobrante) fuera, simétrico a ambos lados del eje (tejado
    // con la loma achatada donde va la tubería)
    public static double FoldTerm(ZoneSurface z, double e, double n)
    {
        if (z.FoldHalfM <= 0 || z.FoldSlope == 0) return 0;
        double d = Math.Abs((e - z.FoldE0) * z.FoldPx + (n - z.FoldN0) * z.FoldPy) - z.FoldHalfM;
        return d > 0 ? -z.FoldSlope / 100.0 * d : 0;
    }
    // distancia de un punto a un segmento (para medir hasta el borde propio)
    public static double SegDist(double px, double py, double ax, double ay, double bx, double by)
    {
        double vx = bx - ax, vy = by - ay;
        double len2 = vx * vx + vy * vy;
        double t = len2 > 1e-12
            ? Math.Clamp(((px - ax) * vx + (py - ay) * vy) / len2, 0, 1)
            : 0;
        double qx = ax + vx * t, qy = ay + vy * t;
        double dx = px - qx, dy = py - qy;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    // zona vecina al otro lado del borde k del polígono propio: el punto
    // medio del borde se desplaza 0.5 m hacia fuera y se busca la primera
    // zona que lo contenga; −1 si el borde da al exterior (fin de obra)
    static int NeighborAcross(ZoneSurface z, List<ZoneSurface> zs, int self, int edge)
    {
        var a = z.Poly[edge]; var b = z.Poly[(edge + 1) % z.Poly.Count];
        double mx = (a.E + b.E) / 2, my = (a.N + b.N) / 2;
        double nx = -(b.N - a.N), ny = b.E - a.E;   // normal al borde
        double nl = Math.Sqrt(nx * nx + ny * ny);
        if (nl < 1e-12) return -1;
        nx /= nl; ny /= nl;
        double p1x = mx + nx * 0.5, p1y = my + ny * 0.5;
        double p2x = mx - nx * 0.5, p2y = my - ny * 0.5;
        bool in1 = SurveyField.PointInPoly(p1x, p1y, z.Poly);
        double ox = in1 ? p2x : p1x, oy = in1 ? p2y : p1y;
        if (SurveyField.PointInPoly(ox, oy, z.Poly)) return -1; // polígono degenerado
        for (int j = 0; j < zs.Count; j++)
            if (j != self && SurveyField.PointInPoly(ox, oy, zs[j].Poly)) return j;
        return -1;
    }

    // cota de diseño con zonas en un punto: plano de la zona propietaria
    // mezclado con el de la vecina dentro de la franja de suavizado (anchura
    // = media de los suavizados de ambas). NaN fuera de todas las zonas.
    public static double ElevationAt(double e, double n, List<ZoneSurface> zs)
    {
        for (int i = 0; i < zs.Count; i++)
        {
            var z = zs[i];
            if (!SurveyField.PointInPoly(e, n, z.Poly)) continue;
            double zi = z.Plane.At(e, n) + FoldTerm(z, e, n);
            double dBest = double.MaxValue;
            int nb = -1;
            for (int k = 0; k < z.Poly.Count; k++)
            {
                var a = z.Poly[k]; var b = z.Poly[(k + 1) % z.Poly.Count];
                double d = SegDist(e, n, a.E, a.N, b.E, b.N);
                if (d < dBest)
                {
                    int j = NeighborAcross(z, zs, i, k);
                    if (j >= 0) { dBest = d; nb = j; }
                }
            }
            if (nb < 0) return zi; // sin vecina: borde de la obra, sin mezcla
            double w = (z.SmoothM + zs[nb].SmoothM) / 2;
            if (w < 1e-9 || dBest >= w) return zi;
            double t = dBest / w;    // 0 en la costilla → 1 a fondo de franja
            double zj = zs[nb].Plane.At(e, n) + FoldTerm(zs[nb], e, n);
            return zi * (0.5 + 0.5 * t) + zj * (0.5 - 0.5 * t);
        }
        return double.NaN;
    }
}
