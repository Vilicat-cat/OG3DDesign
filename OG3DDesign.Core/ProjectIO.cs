// ProjectIO — proyecto propio .og3d y exportación .agd (fase 5).
//
// El .og3d es el proyecto de trabajo: un ZIP autosuficiente con un único
// proyecto.json que lleva todo el estado (puntos de survey con su código,
// límite editable, zonas de diseño con sus parámetros y el origen WGS84 de
// la parcela). Al abrirlo no hace falta nada más: RecomputeStats reconstruye
// las estadísticas y el diseño se recalcula con un Calcular.
//
// El .agd es la exportación para la máquina: el formato CSV exacto que el
// lector de OG3D (SaveOpen.Designer, "agd files (*.agd)") acepta. Allí se
// ignora la cabecera, se parte cada fila por comas y solo entran en la
// lista de diseño las filas con código en la lista blanca:
//   0MB        → límite principal (boundaryList)
//   2PER       → perímetro   (boundaryList)
//   3GRD       → punto de diseño (ptList, guía de cuchilla con la columna
//                "Elevation Proposed")
//   2SUBZONE1..9 → subzonas (boundaryList; OptiSurface las usa para pintar)
// Cualquier otro código se descarta silenciosamente, así que la exportación
// solo usa esos tres. La columna CutFill es informativa (OG3D no la copia a
// ptList): seguimos la convención del script Land Leveling del usuario,
// corte = existente − propuesta (positivo = quitar tierra).
//
// Las coordenadas van en WGS84 (lat/lon en grados): OG3D las reconvertirá
// con su ConvertWGS84ToLocal, que es la misma proyección local que replica
// LocalProjection (validada con los cuatro campos reales en it14.3), así
// que la ida y vuelta E/N → lat/lon → E/N cae exactamente donde debe.
namespace OG3DDesign.Core;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;

public static class ProjectIO
{
    // versión del formato: si algún día cambia el JSON, Version sirve para
    // migrar proyectos antiguos en lugar de rechazarlos
    // v2 (it15.7): añade Design (parámetros del solucionador) para poder
    // recalcular el diseño al reabrir el proyecto y exportar el .agd sin
    // perder la configuración
    public const int Version = 2;

    // ---- proyecto .og3d ------------------------------------------------------

    // DTO serializable: los puntos van en arrays paralelos (más compacto
    // que una lista de objetos para campos con decenas de miles de puntos)
    public sealed class ProjectData
    {
        public int Version { get; set; } = ProjectIO.Version;
        public string Name { get; set; } = "";
        public double OriginLat { get; set; }
        public double OriginLon { get; set; }
        public double[] PtE { get; set; } = Array.Empty<double>();
        public double[] PtN { get; set; } = Array.Empty<double>();
        public double[] PtAlt { get; set; } = Array.Empty<double>();
        public int[] PtCode { get; set; } = Array.Empty<int>();
        public string[] PtTag { get; set; } = Array.Empty<string>();
        public int[] PtFix { get; set; } = Array.Empty<int>();
        public double[][] Boundary { get; set; } = Array.Empty<double[]>();
        public ZoneData[] Zones { get; set; } = Array.Empty<ZoneData>();
        public DesignParamsData Design { get; set; }   // null en proyectos v1
    }

    // parámetros del panel del solucionador tal como están en la UI (los
    // literales se conservan como texto: vacío = «natural», que es un
    // significado que un número redondeado perdería)
    public sealed class DesignParamsData
    {
        public int ModeIndex { get; set; }              // 0 libre · 1 dirección · 2 dirección+pendiente
        public string Az { get; set; } = "";
        public string Slope { get; set; } = "";
        public string Ratio { get; set; } = "";
        public string SlopeMin { get; set; } = "";
        public string SlopeMax { get; set; } = "";
        public string Cross { get; set; } = "";
        public string Band { get; set; } = "";
        public bool AnchorOn { get; set; }
        public string AnchorAlt { get; set; } = "";
        public bool FitReal { get; set; }               // ajustar a cotas reales del campo
        public string RealMargin { get; set; } = "";    // margen dentro del rango real (m)
        public double[] DirSeg { get; set; }            // eje global de dirección (traza), null si no hay
    }

    public sealed class ZoneData
    {
        public int Id { get; set; }
        public double[][] Poly { get; set; } = Array.Empty<double[]>();
        public double FallAzimuth { get; set; }
        public double SlopePct { get; set; }
        public double CrossPct { get; set; }
        public double SmoothM { get; set; }
        public double FlatBandM { get; set; }
        public double[] DirSeg { get; set; }   // null si no hay traza de dirección
    }

    static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static void SaveProject(string path, SurveyField f)
        => SaveProject(path, f, null); // compatibilidad: proyecto sin parámetros

    // dp = estado del panel del solucionador (it15.7); null = guardar sin él
    public static void SaveProject(string path, SurveyField f, DesignParamsData dp)
    {
        var d = new ProjectData
        {
            Name = f.Name,
            OriginLat = f.OriginLat,
            OriginLon = f.OriginLon,
            Design = dp,
            PtE = f.Points.Select(p => p.E).ToArray(),
            PtN = f.Points.Select(p => p.N).ToArray(),
            PtAlt = f.Points.Select(p => p.Alt).ToArray(),
            PtCode = f.Points.Select(p => p.Code).ToArray(),
            PtTag = f.Points.Select(p => p.Tag).ToArray(),
            PtFix = f.Points.Select(p => p.Fix).ToArray(),
            Boundary = f.BoundaryPoly.Select(p => new[] { p.E, p.N }).ToArray(),
            Zones = f.Zones.Select(z => new ZoneData
            {
                Id = z.Id,
                Poly = z.Poly.Select(p => new[] { p.E, p.N }).ToArray(),
                FallAzimuth = z.FallAzimuth,
                SlopePct = z.SlopePct,
                CrossPct = z.CrossPct,
                SmoothM = z.SmoothM,
                FlatBandM = z.FlatBandM,
                DirSeg = z.DirSeg.HasValue
                    ? new[] { z.DirSeg.Value.E0, z.DirSeg.Value.N0, z.DirSeg.Value.E1, z.DirSeg.Value.N1 }
                    : null,
            }).ToArray(),
        };
        // guardar sobre un proyecto existente es el caso normal: el modo
        // Create de ZipFile no sobreescribe, así que se elimina antes
        if (File.Exists(path)) File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var entry = zip.CreateEntry("proyecto.json", CompressionLevel.Optimal);
        using (var w = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
            w.Write(JsonSerializer.Serialize(d, JsonOpts));
    }

    public static SurveyField LoadProject(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry("proyecto.json")
            ?? throw new InvalidDataException(I18n.T("projNoJson"));
        string json;
        using (var r = new StreamReader(entry.Open(), Encoding.UTF8))
            json = r.ReadToEnd();
        var d = JsonSerializer.Deserialize<ProjectData>(json)
            ?? throw new InvalidDataException(I18n.T("projNoJson"));
        if (d.Version > Version)
            throw new InvalidDataException(I18n.T("projNewerVersion"));

        var f = new SurveyField { Name = d.Name, Folder = "", OriginLat = d.OriginLat, OriginLon = d.OriginLon };
        for (int i = 0; i < d.PtE.Length; i++)
        {
            f.Points.Add(new SurveyPoint
            {
                E = d.PtE[i],
                N = d.PtN[i],
                Alt = d.PtAlt[i],
                Code = i < d.PtCode.Length ? d.PtCode[i] : 3,
                Tag = i < d.PtTag.Length ? d.PtTag[i] : "",
                Fix = i < d.PtFix.Length ? d.PtFix[i] : 4,
            });
        }
        f.BoundaryPoly = d.Boundary.Select(p => (p[0], p[1])).ToList();
        foreach (var z in d.Zones)
        {
            var zn = new DesignZone
            {
                Id = z.Id,
                FallAzimuth = z.FallAzimuth,
                SlopePct = z.SlopePct,
                CrossPct = z.CrossPct,
                SmoothM = z.SmoothM,
                FlatBandM = z.FlatBandM,
            };
            zn.Poly = z.Poly.Select(p => (p[0], p[1])).ToList();
            zn.DirSeg = z.DirSeg is { Length: 4 }
                ? (z.DirSeg[0], z.DirSeg[1], z.DirSeg[2], z.DirSeg[3])
                : null;
            zn.RecomputeArea();
            f.Zones.Add(zn);
        }
        // los proyectos guardados antes del filtro pueden llevar el mb_4g
        // sin fix a 100 m (closa major): se sanea también al cargar
        f.Sanitize();
        f.RecomputeStats();
        f.SavedDesign = d.Design; // it15.7: parámetros para recalcular al abrir
        return f;
    }

    // ---- exportación .agd ------------------------------------------------------

    // Formato de fila (réplica de la muestra de OptiSurface y del lector de
    // OG3D): separador ", " (coma y espacio), campos vacíos como " ", lat/lon
    // con 8 decimales y cotas con 3. elevAt es la superficie de diseño
    // combinada (NaN fuera del área); devuelve los puntos 3GRD escritos.
    public static int ExportAgd(string path, SurveyField f, Func<double, double, double> elevAt)
    {
        double mLat = LocalProjection.MetrosPorGradoLat(f.OriginLat);
        double mLon = LocalProjection.MetrosPorGradoLon(f.OriginLat);
        string Lat(double n) => (f.OriginLat + n / mLat).ToString("F8", CultureInfo.InvariantCulture);
        string Lon(double e) => (f.OriginLon + e / mLon).ToString("F8", CultureInfo.InvariantCulture);
        static string F3(double v) => v.ToString("F3", CultureInfo.InvariantCulture);
        static string Sp(string s) => string.IsNullOrEmpty(s) ? " " : s;

        // cota del terreno en un punto: la del survey más cercano a 15 m o
        // menos (los vértices del límite editado no llevan cota propia);
        // se ignoran los puntos con cota imposible (mb_4g sin fix a 100 m,
        // it15.5) aunque el proyecto viejo los conserve
        var altOrd = f.Points.Select(p => p.Alt).OrderBy(a => a).ToList();
        double altMedian = altOrd.Count > 0 ? altOrd[altOrd.Count / 2] : 0;
        double TerrainAlt(double e, double n)
        {
            double best = double.MaxValue, alt = double.NaN;
            foreach (var p in f.Points)
            {
                if (Math.Abs(p.Alt - altMedian) > 25) continue; // centinela sin fix
                double d = (p.E - e) * (p.E - e) + (p.N - n) * (p.N - n);
                if (d < best) { best = d; alt = p.Alt; }
            }
            return best <= 15 * 15 ? alt : double.NaN;
        }

        var sb = new StringBuilder();
        // cabecera: la ignora el lector de OG3D, se copia la de la muestra
        sb.Append("Latitude (deg), Longitude (deg), Elevation Existing(m), Elevation Proposed(m), CutFill(m), Code, Comments \n");

        int nGrd = 0;
        // 1) límite editable como 0MB (el lector lo manda a boundaryList);
        //    los mb_4g originales quedan cubiertos por el polígono, que nació
        //    de los PER y recoge las ediciones del usuario
        foreach (var v in f.BoundaryPoly)
        {
            double alt = TerrainAlt(v.E, v.N);
            sb.Append(Lat(v.N)).Append(", ").Append(Lon(v.E)).Append(", ")
              .Append(Sp(double.IsNaN(alt) ? "" : F3(alt))).Append(",  ,  , 0MB, \n");
        }
        // 2) puntos de survey: PER como 2PER y GRD como 3GRD con diseño; los
        //    GRD fuera del área de diseño (elevAt NaN) no se exportan: sin
        //    propuesta no sirven de guía y el lector los trataría a -999
        foreach (var p in f.Points)
        {
            if (Math.Abs(p.Alt - altMedian) > 25) continue; // centinela sin fix
            if (p.Code == 2)
            {
                sb.Append(Lat(p.N)).Append(", ").Append(Lon(p.E)).Append(", ")
                  .Append(F3(p.Alt)).Append(",  ,  , 2PER, \n");
                continue;
            }
            if (p.Code != 3) continue; // mb_4g ya va con el límite
            double prop = elevAt(p.E, p.N);
            if (double.IsNaN(prop)) continue;
            double cut = p.Alt - prop; // corte positivo (script Land Leveling)
            sb.Append(Lat(p.N)).Append(", ").Append(Lon(p.E)).Append(", ")
              .Append(F3(p.Alt)).Append(", ").Append(F3(prop)).Append(", ")
              .Append(F3(cut)).Append(", 3GRD, \n");
            nGrd++;
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        return nGrd;
    }
}
