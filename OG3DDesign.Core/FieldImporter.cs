// FieldImporter — importación de una carpeta de campo OG3D (fase 1, it15.1)
//
// Fusiona las tres fuentes que OG3D deja en la carpeta del campo, tal como
// enseñan los cuatro campos reales (it14.3):
//   1) Field.txt            → origen de la parcela ($Start Coordinates)
//   2) Survey_*.ags         → lat, lon, alt, código (0mb_4g / 2PER / 3GRD);
//                             puede haber varios (terreno y boundary en sesiones distintas)
//   3) SurveyAutoSave.txt   → este, norte, lat, lon, alt, código, fixQuality;
//                             contiene sesiones que nunca se exportaron a .ags
//                             (el boundary de SanfFous y SantFous Hort está solo aquí)
namespace OG3DDesign.Core;

using System.Globalization;

public static class FieldImporter
{
    public static SurveyField ImportFolder(string folder)
    {
        var field = new SurveyField
        {
            Folder = folder,
            Name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar)),
        };
        ReadOrigin(field);

        var agsPoints = new List<SurveyPoint>();
        foreach (var ags in Directory.GetFiles(folder, "*.ags").OrderBy(f => f))
            agsPoints.AddRange(ParseAgs(ags, field));
        field.Points.AddRange(agsPoints);

        // el autosave solo aporta puntos que no están ya en los .ags
        // (dedupe por proximidad de 2 cm, tolerancia de grabación en campo)
        foreach (var ap in ParseAutoSave(Path.Combine(folder, "SurveyAutoSave.txt")))
            if (!agsPoints.Any(q =>
                    Math.Abs(q.E - ap.E) < 0.02 && Math.Abs(q.N - ap.N) < 0.02))
                field.Points.Add(ap);

        // el límite editable arranca como el polígono de los PER en orden de
        // grabación (validado en it14.3 con los cuatro campos reales)
        field.BoundaryPoly = agsPoints.Where(p => p.Code == 2)
            .Select(p => (p.E, p.N)).ToList();

        // cotas imposibles fuera (mb_4g sin fix con centinela 100 m, it15.5)
        field.Sanitize();
        field.RecomputeStats();
        return field;
    }

    // Field.txt: líneas "…$Start Coordinates" seguidas de "lat,lon"
    private static void ReadOrigin(SurveyField field)
    {
        var path = Path.Combine(field.Folder, "Field.txt");
        if (!File.Exists(path)) return;
        var lines = File.ReadAllLines(path);
        for (int i = 0; i < lines.Length - 1; i++)
            if (lines[i].Trim() == "$Start Coordinates")
            {
                var p = lines[i + 1].Split(',');
                field.OriginLat = double.Parse(p[0].Trim(), CultureInfo.InvariantCulture);
                field.OriginLon = double.Parse(p[1].Trim(), CultureInfo.InvariantCulture);
                return;
            }
    }

    // .ags: "lat, lon, alt, código+sufijo" con coma-espacio (SaveOpen.cs, it13.27)
    private static IEnumerable<SurveyPoint> ParseAgs(string path, SurveyField field)
    {
        foreach (var line in File.ReadAllLines(path))
        {
            var p = line.Split(',');
            if (p.Length < 4) continue;
            SurveyPoint pt;
            double lat, lon;
            try
            {
                lat = double.Parse(p[0].Trim(), CultureInfo.InvariantCulture);
                lon = double.Parse(p[1].Trim(), CultureInfo.InvariantCulture);
                pt = new SurveyPoint
                {
                    Alt = double.Parse(p[2].Trim(), CultureInfo.InvariantCulture),
                    Fix = 4, // el .ags no guarda fixQuality; OG3D solo graba puntos fijos
                };
                string tok = p[3].Trim();
                pt.Code = tok[0] - '0';
                pt.Tag = tok[1..];
            }
            catch (FormatException) { continue; }
            pt.E = LocalProjection.ToEast(field.OriginLat, field.OriginLon, lat, lon);
            pt.N = LocalProjection.ToNorth(field.OriginLat, field.OriginLon, lat, lon);
            yield return pt;
        }
    }

    // SurveyAutoSave.txt: cabecera + "easting, northing, lat, lon, alt, code, fixQuality"
    private static IEnumerable<SurveyPoint> ParseAutoSave(string path)
    {
        if (!File.Exists(path)) yield break;
        var lines = File.ReadAllLines(path);
        foreach (var line in lines.Skip(1))
        {
            var p = line.Split(',');
            if (p.Length < 7) continue;
            SurveyPoint pt;
            try
            {
                pt = new SurveyPoint
                {
                    E = double.Parse(p[0].Trim(), CultureInfo.InvariantCulture),
                    N = double.Parse(p[1].Trim(), CultureInfo.InvariantCulture),
                    Alt = double.Parse(p[4].Trim(), CultureInfo.InvariantCulture),
                    Code = int.Parse(p[5].Trim(), CultureInfo.InvariantCulture),
                    Tag = "auto",
                    Fix = int.Parse(p[6].Trim(), CultureInfo.InvariantCulture),
                };
            }
            catch (FormatException) { continue; }
            yield return pt;
        }
    }
}
