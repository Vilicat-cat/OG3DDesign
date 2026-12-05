// LocalProjection — conversión WGS84 → coordenadas locales en metros.
// Réplica exacta de la conversión local de OG3D, validada con el este/norte
// que OG3D guarda en SurveyAutoSave.txt de los cuatro campos reales:
// arco de meridiano y arco de paralelo en el origen de la parcela,
// con residuo nulo en todos los campos (informe AgsInspector, it14.3).
namespace OG3DDesign.Core;

public static class LocalProjection
{
    // metros por grado según la latitud del origen (series estándar)
    public static double MetrosPorGradoLat(double latDeg) =>
        111132.92 - 559.82 * Math.Cos(2 * latDeg * Math.PI / 180.0)
                  + 1.175 * Math.Cos(4 * latDeg * Math.PI / 180.0);

    public static double MetrosPorGradoLon(double latDeg) =>
        111412.84 * Math.Cos(latDeg * Math.PI / 180.0)
                  - 93.5 * Math.Cos(3 * latDeg * Math.PI / 180.0);

    public static double ToEast(double lat0, double lon0, double lat, double lon) =>
        (lon - lon0) * MetrosPorGradoLon(lat0);

    public static double ToNorth(double lat0, double lon0, double lat, double lon) =>
        (lat - lat0) * MetrosPorGradoLat(lat0);
}
