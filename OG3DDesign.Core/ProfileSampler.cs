// ProfileSampler — muestreo de un perfil de terreno sobre una línea del mapa
// (fase 2, petición del usuario: "marcar una línea y mostrar el perfil").
//
// Para cada paso a lo largo de la línea se toma la altitud del punto de
// survey más próximo dentro de un radio creciente (2→32 m); si no hay
// ninguno, la muestra queda a NaN (hueco): el gráfico rompe la línea allí
// en lugar de inventar cota.
namespace OG3DDesign.Core;

public static class ProfileSampler
{
    static readonly double[] Radii = { 2, 4, 8, 16, 32 };

    public static (double lenM, double stepM, List<double> alts, List<(double e, double n)> samples) Sample(
        SurveyField f, double e0, double n0, double e1, double n1)
    {
        double dx = e1 - e0, dy = n1 - n0;
        double len = Math.Sqrt(dx * dx + dy * dy);
        int steps = Math.Clamp((int)Math.Ceiling(len / 0.5), 2, 500);
        double step = len / steps;
        double ux = dx / steps, uy = dy / steps;

        var alts = new List<double>(steps + 1);
        var samples = new List<(double e, double n)>(steps + 1);
        for (int i = 0; i <= steps; i++)
        {
            double e = e0 + ux * i, n = n0 + uy * i;
            double best = double.NaN;
            foreach (double r in Radii)
            {
                double r2 = r * r, dmin = r2;
                foreach (var p in f.Points)
                {
                    double d = (p.E - e) * (p.E - e) + (p.N - n) * (p.N - n);
                    if (d <= dmin) { dmin = d; best = p.Alt; }
                }
                if (!double.IsNaN(best)) break;
            }
            alts.Add(best);
            samples.Add((e, n));
        }
        return (len, step, alts, samples);
    }
}
