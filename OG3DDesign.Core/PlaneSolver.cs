// PlaneSolver — ajuste de planos por mínimos cuadrados (puerto de CutFillSolver, fase 0).
// z = a + b·E + c·N: ajuste libre (3 incógnitas), dirección fijada (2) o
// dirección + pendiente fijas (1, intercepto en el centroide). Fase 1 solo
// expone el ajuste libre para mostrar el desagüe natural en el panel.
namespace OG3DDesign.Core;

public static class PlaneSolver
{
    public readonly record struct PlaneResult(
        double a, double b, double c,
        double fallAzimuth, double slopePercent, double meanAlt);

    private static double[] Solve3(double[,] A, double[] b)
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

    // plano libre sobre los puntos de terreno (excluye PER)
    public static PlaneResult FitFreePlane(List<SurveyPoint> terrain)
    {
        double sE = 0, sN = 0, sZ = 0, sEE = 0, sEN = 0, sNN = 0, sEZ = 0, sNZ = 0;
        foreach (var p in terrain)
        {
            sE += p.E; sN += p.N; sZ += p.Alt;
            sEE += p.E * p.E; sEN += p.E * p.N; sNN += p.N * p.N;
            sEZ += p.E * p.Alt; sNZ += p.N * p.Alt;
        }
        int n = terrain.Count;
        var x = Solve3(new double[,] { { n, sE, sN }, { sE, sEE, sEN }, { sN, sEN, sNN } },
                       new[] { sZ, sEZ, sNZ });
        double slope = Math.Sqrt(x[1] * x[1] + x[2] * x[2]) * 100.0;
        // el gradiente (b, c) apunta hacia ascenso; la caída es la contraria
        double fall = (Math.Atan2(x[1], x[2]) * 180.0 / Math.PI + 540.0) % 360.0;
        return new PlaneResult(x[0], x[1], x[2], fall, slope, sZ / Math.Max(1, n));
    }
}
