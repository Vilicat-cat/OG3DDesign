// Units — sistema de unidades de la interfaz (fase 9): métrico (m · ha · m³)
// o imperial (ft · ac · yd³). El motor (solucionador, .agd, proyecto .og3d,
// malla de 1 m) sigue SIEMPRE en metros; aquí solo vive la conversión de lo
// que se muestra y se teclea, y el ajuste persistido junto al idioma en
// settings.json. Pendientes (%), acimuts (°) y ratios no dependen de unidades.
namespace OG3DDesign.Core;

using System;
using System.Globalization;
using System.IO;
using System.Text.Json;

public static class Units
{
    public static bool Imperial { get; private set; }
    public static event Action Changed = delegate { };

    public const double MPerFt = 0.3048;
    public const double AcresPerHa = 2.4710538;
    public const double M3PerYd3 = 0.7645549; // 1 yd³ = 0.7646 m³

    // números (invariantes): metros → unidad de pantalla y al revés
    public static double MToDisp(double m) => Imperial ? m / MPerFt : m;
    public static double DispToM(double v) => Imperial ? v * MPerFt : v;
    public static double M3ToDisp(double m3) => Imperial ? m3 / M3PerYd3 : m3;
    public static double HaToDisp(double ha) => Imperial ? ha * AcresPerHa : ha;

    // sufijos de unidad para leyendas y etiquetas
    public static string LenU => Imperial ? "ft" : "m";
    public static string AreaU => Imperial ? "ac" : "ha";
    public static string VolU => Imperial ? "yd³" : "m³";
    public static string ElevU => Imperial ? "ft" : "m";

    // textos de magnitud: número invariante + unidad, listos para la UI
    public static string LenText(double m, string fmt = "F1") =>
        MToDisp(m).ToString(fmt, CultureInfo.InvariantCulture) + " " + LenU;
    public static string ElevText(double m, string fmt = "F2") =>
        MToDisp(m).ToString(fmt, CultureInfo.InvariantCulture) + " " + ElevU;
    public static string AreaText(double ha, string fmt = "F2") =>
        HaToDisp(ha).ToString(fmt, CultureInfo.InvariantCulture) + " " + AreaU;
    public static string VolText(double m3, string fmt = "F1") =>
        M3ToDisp(m3).ToString(fmt, CultureInfo.InvariantCulture) + " " + VolU;

    // tamaño de celda de la malla: «1 m» en métrico, «3.28 ft» en imperial
    public static string CellText() => Imperial
        ? (1.0 / MPerFt).ToString("F2", CultureInfo.InvariantCulture) + " ft"
        : "1 m";

    // valor de una celda de corte/relleno: cm en métrico, pies en imperial
    // (como OptiSurface y AgEarth) — la profundidad comparte la unidad de las
    // cotas, así que leyenda, tooltip y ayuda quedan siempre en la misma
    public static string CutFillText(double diffM) => Imperial
        ? MToDisp(Math.Abs(diffM)).ToString("F2", CultureInfo.InvariantCulture) + " ft"
        : (Math.Abs(diffM) * 100.0).ToString("F1", CultureInfo.InvariantCulture) + " cm";

    // rótulo de un ESCALÓN de corte/relleno (leyenda y ayuda, sin sufijo):
    // la misma unidad de pantalla que el tooltip CutFillText
    public static string CutFillDepthNum(double m) =>
        MToDisp(m).ToString("F2", CultureInfo.InvariantCulture);

    // desplazamiento firmado del plano (δ): «+0.000 m» / «-0.007 ft». No vale
    // el formato por secciones «+F3;-F3»: dentro de un formato personalizado
    // la F se copia literal, así que el signo se compone a mano
    public static string DeltaText(double m, string fmt = "F3") =>
        (MToDisp(m) >= 0 ? "+" : "") + MToDisp(m).ToString(fmt, CultureInfo.InvariantCulture)
        + " " + ElevU;

    // campos de entrada: número tecleado en unidad de pantalla → metros
    public static double LenFromTxt(string txt, double defM) =>
        double.TryParse((txt ?? "").Trim(), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var v) ? DispToM(v) : defM;
    public static double ElevFromTxt(string txt, double defM) => LenFromTxt(txt, defM);

    // campo a partir de metros, con el formato «0.##» de la UI actual
    public static string LenToTxt(double m) =>
        MToDisp(m).ToString("0.##", CultureInfo.InvariantCulture);
    public static string ElevToTxt(double m) => LenToTxt(m);

    // carga y guarda del ajuste (settings.json compartido con el idioma)
    public static void Load()
    {
        try
        {
            var p = I18n.SettingsPath();
            if (!File.Exists(p)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(p));
            Imperial = doc.RootElement.TryGetProperty("imperial", out var el)
                && el.ValueKind == JsonValueKind.True;
        }
        catch { /* ajuste corrupto: métrico */ }
    }

    public static void SetImperial(bool imp)
    {
        if (imp == Imperial) return;
        Imperial = imp;
        I18n.PersistSettings(I18n.Lang, imp);
        Changed?.Invoke();
    }
}
