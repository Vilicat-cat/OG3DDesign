using CommunityToolkit.Mvvm.ComponentModel;
using OG3DDesign.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace OG3DDesign.App;

// ViewModel de la fase 3: además del informe de la fase 1, gestiona los
// modos del mapa, las mutaciones con Deshacer (snapshot de puntos + límite),
// el perfil de terreno y el solucionador de diseño (3 modos, mapa de corte
// y relleno, ratio). Bilingüe vía I18n (fase 1.5).
public partial class MainViewModel : ObservableObject
{
    // datos del campo
    [ObservableProperty] private string status = "";
    [ObservableProperty] private string fieldTitle = "";
    [ObservableProperty] private string origin = "—";
    [ObservableProperty] private string boundary = "—";
    [ObservableProperty] private string points = "—";
    [ObservableProperty] private string extents = "—";
    [ObservableProperty] private string plane = "—";
    [ObservableProperty] private SurveyField? field;

    // literales de la vista (el axaml se ata a estas)
    [ObservableProperty] private string windowTitle = "";
    [ObservableProperty] private string lblOpen = "";
    [ObservableProperty] private string lblSaveProject = "";
    [ObservableProperty] private string lblOpenProject = "";
    [ObservableProperty] private string lblExport = "";
    [ObservableProperty] private string lblOrigin = "";
    [ObservableProperty] private string lblBoundary = "";
    [ObservableProperty] private string lblPoints = "";
    [ObservableProperty] private string lblExtents = "";
    [ObservableProperty] private string lblDrainage = "";
    [ObservableProperty] private string lblUndo = "";
    [ObservableProperty] private string lblModeNormal = "";
    [ObservableProperty] private string lblModeBoundaryNew = "";
    [ObservableProperty] private string lblModeBoundaryEdit = "";
    [ObservableProperty] private string lblModeDeletePts = "";
    [ObservableProperty] private string lblModeProfile = "";
    [ObservableProperty] private string lblModeDirection = "";
    [ObservableProperty] private string lblModeTransversal = "";
    [ObservableProperty] private string lblModeZoneNew = "";
    [ObservableProperty] private string lblViewSurvey = "";
    [ObservableProperty] private string lblViewProposed = "";
    [ObservableProperty] private string lblViewCutFill = "";
    // fase 8: etiquetas de los grupos desplegables de la barra y la ayuda
    [ObservableProperty] private string lblGroupFiles = "";
    [ObservableProperty] private string lblGroupDraw = "";
    [ObservableProperty] private string lblGroupTools = "";
    [ObservableProperty] private string lblGroupLayers = "";
    [ObservableProperty] private string lblHelp = "";
    // fase 9: selector de unidades de la interfaz (métrico/imperial)
    [ObservableProperty] private string lblUnits = "";
    [ObservableProperty] private string[] unitsChoices = Array.Empty<string>();
    [ObservableProperty] private int unitsIndex;
    [ObservableProperty] private string hint = "";

    // diseño (fase 3): literales del panel del solucionador
    [ObservableProperty] private string lblDesign = "";
    [ObservableProperty] private string lblDesignMode = "";
    [ObservableProperty] private string lblDesignAz = "";
    [ObservableProperty] private string lblDesignSlope = "";
    [ObservableProperty] private string lblDesignRatio = "";
    [ObservableProperty] private string lblDesignRange = "";
    [ObservableProperty] private string lblDesignCross = "";
    [ObservableProperty] private string lblDesignAnchor = "";
    [ObservableProperty] private string lblDesignFitReal = "";
    [ObservableProperty] private string lblDesignRealMargin = "";
    [ObservableProperty] private string designFitRealHint = "";
    [ObservableProperty] private string lblDesignCalc = "";
    [ObservableProperty] private string lblDesignClear = "";
    [ObservableProperty] private string designAzHint = "";
    [ObservableProperty] private string designCrossHint = "";
    [ObservableProperty] private string designBandHint = "";
    [ObservableProperty] private string lblBand = "";
    [ObservableProperty] private string designSummary = "";
    [ObservableProperty] private string designWarnings = "";
    [ObservableProperty] private bool hasDesign;
    [ObservableProperty] private string[] designModeChoices = Array.Empty<string>();

    // selector de idioma: 0=English, 1=Español (cada uno en su propio idioma)
    public string[] LangChoices { get; } = { "English", "Español" };
    [ObservableProperty] private int langIndex;

    // modos (radio buttons <-> MapMode)
    [ObservableProperty] private MapMode mapMode = MapMode.Normal;
    [ObservableProperty] private bool isModeNormal = true;
    [ObservableProperty] private bool isModeBoundaryNew;
    [ObservableProperty] private bool isModeBoundaryEdit;
    [ObservableProperty] private bool isModeDeletePoly;
    [ObservableProperty] private bool isModeProfile;
    [ObservableProperty] private bool isModeDirection;
    [ObservableProperty] private bool isModeTransversal;
    [ObservableProperty] private bool isModeZoneNew;

    // vista del mapa (fase 3): survey con puntos, propuesto o corte/relleno;
    // las dos últimas solo tienen contenido con un diseño calculado
    [ObservableProperty] private MapView mapView = MapView.Survey;
    [ObservableProperty] private bool isViewSurvey = true;
    [ObservableProperty] private bool isViewProposed;
    [ObservableProperty] private bool isViewCutFill;

    // línea de dirección de caída trazada en el mapa (fase 3)
    [ObservableProperty] private ProfileLineData? directionLine;

    // transversal trazada (alta→baja) y acimut de la caída combinada para la
    // flecha blanca de vista previa del mapa (NaN = oculta)
    [ObservableProperty] private ProfileLineData? crossLine;
    [ObservableProperty] private double crossPreviewAz = double.NaN;

    partial void OnDirectionLineChanged(ProfileLineData? value) => UpdateCrossPreview();
    partial void OnCrossLineChanged(ProfileLineData? value) => UpdateCrossPreview();

    // el campo Transv. % guarda el valor firmado. El signo TECLEADO manda
    // (+/− delante del número) y pasa a fijar el lado; un número sin signo
    // hereda el lado de la traza; sin traza, el valor tal cual. Antes un
    // + tecleado se re-multiplicaba por el lado trazado y se perdía. Con
    // zona activa, Caída/Pend./Transv. y suavizado editan LA ZONA
    partial void OnDesignCrossChanged(string value)
    {
        if (_loadingZone) return;
        if (_applyingCross) { UpdateCrossPreview(); return; }
        string t = (value ?? "").Trim();
        bool typedSign = t.StartsWith("-") || t.StartsWith("+");
        double v = ParseD(t, 0);
        if (!typedSign && _crossSign != 0 && v > 1e-9)
            ApplyCrossSign(v);
        else
        {
            if (_activeZone != null) _activeZone.CrossPct = v;
            if (typedSign && Math.Abs(v) > 1e-9) _crossSign = Math.Sign(v);
            UpdateCrossPreview();
        }
    }

    partial void OnDesignAzChanged(string value)
    {
        if (!_loadingZone && _activeZone != null) _activeZone.FallAzimuth = ParseD(value, double.NaN);
    }

    partial void OnDesignSlopeChanged(string value)
    {
        if (!_loadingZone && _activeZone != null) _activeZone.SlopePct = ParseD(value, double.NaN);
    }

    // franja plana (m): con zona activa edita LA ZONA; sin zona es el valor
    // de todo el campo (texto, restaurado por RestoreGlobals al desactivar).
    // El sello (bandStamp) redibuja la banda del mapa al teclear, sin
    // esperar al cálculo
    partial void OnDesignBandChanged(string value)
    {
        if (_loadingZone) return;
        double v = Math.Max(0, Units.LenFromTxt(value, 0)); // franja tecleada en la unidad de pantalla → m
        if (_activeZone != null)
        {
            _activeZone.FlatBandM = v;
            RefreshZonesUi(); // la línea de info muestra la franja al momento
        }
        BandStamp++; // la banda del mapa se redibuja al teclear
        if (v > 1e-9)
        {
            // receta: la franja sola no cambia el terreno — necesita la
            // transversal para la caída a ambos lados (perfil / - \)
            bool noCross = ParseD(DesignCross, 0) <= 1e-9;
            _statusKey = noCross ? "statusBandNoCrossFmt" : "statusBandFmt";
            _statusArgs = new object[] { v }; // franja en metros (rota al refrescar)
            RefreshTexts();
        }
    }

    partial void OnZoneSmoothChanged(string value)
    {
        if (_loadingZone || _activeZone == null) return;
        _activeZone.SmoothM = Math.Clamp(Units.LenFromTxt(value, 5), 0, 50);
    }

    // lado fijado por la traza (±1; 0 = sin traza) y bandera de escritura
    // programática del campo para no re-aplicar el signo en bucle
    private double _crossSign;
    private bool _applyingCross;

    void ApplyCrossSign(double mag)
    {
        _applyingCross = true;
        // 0.0## conserva la precisión tecleada (0.03 → "-0.03", no "-0.0")
        DesignCross = (mag * _crossSign).ToString("+0.0##;-0.0##", CultureInfo.InvariantCulture);
        _applyingCross = false;
        if (_activeZone != null) _activeZone.CrossPct = mag * _crossSign;
        UpdateCrossPreview();
    }

    // deshacer
    [ObservableProperty] private bool canUndo;

    // zonas (fase 4a): literales y estado de la sección del panel
    [ObservableProperty] private string lblZones = "";
    [ObservableProperty] private string lblZoneActive = "";
    [ObservableProperty] private string lblZoneDelete = "";
    [ObservableProperty] private string lblZoneSmooth = "";
    [ObservableProperty] private string zonesHint = "";
    [ObservableProperty] private string zonesInfo = "";
    [ObservableProperty] private string[] zoneChoices = Array.Empty<string>();
    [ObservableProperty] private int zoneIndex;              // 0 = todo el campo
    [ObservableProperty] private bool hasZones;
    [ObservableProperty] private bool hasActiveZone;
    [ObservableProperty] private int activeZoneIdUi;         // para resaltar en el mapa
    [ObservableProperty] private string zoneSmooth = "5";    // suavizado de la activa (m)

    // perfil (fase 2): línea sobre el mapa + datos del gráfico
    [ObservableProperty] private ProfileLineData? profileLine;
    [ObservableProperty] private ProfileData? profileData;
    public bool HasProfile => ProfileData != null;

    // resultado del solucionador (fase 3): alimenta el mapa y el gráfico
    [ObservableProperty] private OG3DDesign.Core.DesignResult? design;

    // parámetros de entrada del solucionador
    [ObservableProperty] private int designModeIndex;             // 0 libre · 1 dirección · 2 dirección+pendiente
    [ObservableProperty] private string designAz = "";            // acimut de caída (°); vacío = desagüe natural
    [ObservableProperty] private string designSlope = "";         // pendiente fija (%)
    [ObservableProperty] private string designRatio = "1,2";      // ratio corte/relleno objetivo
    [ObservableProperty] private string designSlopeMin = "0,1";   // pendiente mínima (desagüe)
    [ObservableProperty] private string designSlopeMax = "10";    // pendiente máxima (trabajo)
    [ObservableProperty] private bool designAnchor;               // anclar el plano a una cota fija
    [ObservableProperty] private string designAnchorAlt = "";     // cota de anclaje (m); vacío = cota media
    // ajustar a las cotas reales del campo (petición del usuario): la
    // pendiente y el intercepto salen del rango real de cotas del terreno;
    // el margen deja el diseño dentro de [mín+margen, máx−margen]
    [ObservableProperty] private bool designFitReal;
    [ObservableProperty] private string designRealMargin = "0,10";
    [ObservableProperty] private string designCross = "";         // pendiente transversal (%); vacío/0 = sin ella
    [ObservableProperty] private string designBand = "";          // franja plana (m); vacío/0 = sin ella
    [ObservableProperty] private int bandStamp;                   // sello: redibujar la banda del mapa al teclear

    // el mapa se repinta tras cada mutación (el Field no cambia de instancia)
    public event Action? FieldChanged;

    // estado suficiente para reconstruir todos los textos al cambiar idioma
    private SurveyField? _loaded;
    private string _folder = "";
    private string? _unitsChoicesLang; // idioma de la lista vigente (fase 9)
    private bool _failed;
    private string _errorMsg = "";
    private bool _busy;
    private string _statusKey = "";
    private object[] _statusArgs = Array.Empty<object>();

    // snapshot de una mutación (copia de puntos + límite + zonas); tope 100 por memoria
    private sealed record FieldSnap(SurveyPoint[] Pts, (double E, double N)[] Poly,
        DesignZone[] Zones);
    private readonly Stack<FieldSnap> _undo = new();

    // ---- zonas (fase 4a) -----------------------------------------------------

    // estado de interfaz por zona: trazas visuales y lado de la transversal
    // (los datos de diseño viven en DesignZone; esto solo pinta y aplica signo)
    private sealed record ZoneUiState(ProfileLineData? Dir, ProfileLineData? Cross, double Sign);
    private readonly Dictionary<int, ZoneUiState> _zoneUi = new();
    private DesignZone? _activeZone;   // null = los campos del panel son del campo entero
    private bool _loadingZone;         // evita realimentación al cargar campos programáticamente
    // valores del campo entero mientras una zona está activa
    private double _globalAz = double.NaN, _globalSlope = double.NaN, _globalCross, _globalBand;
    private double _globalCrossSign;
    private ProfileLineData? _globalDirLine, _globalCrossLine;

    ZoneUiState Ui(DesignZone z)
    {
        if (!_zoneUi.TryGetValue(z.Id, out var s)) { s = new ZoneUiState(null, null, 0); _zoneUi[z.Id] = s; }
        return s;
    }

    // los campos del panel muestran SIEMPRE el contexto activo: con zona
    // activa editan la zona (Caída/Pend./Transv. y el suavizado); sin ella,
    // el campo entero como hasta ahora. Al cambiar de contexto se guardan y
    // se restauran los valores de cada lado.
    partial void OnZoneIndexChanged(int value) => SwitchZoneParams(value);

    void SwitchZoneParams(int idx)
    {
        var f = _loaded;
        if (_loadingZone || f == null) return;
        if (_activeZone != null) SaveFieldsToZone(_activeZone);
        else SaveGlobals();
        // idx < 0 ocurre cuando el ComboBox suelta −1 al re-crear la lista de
        // opciones (cambio de idioma, alta/baja de zonas): no indexar con él
        if (idx < 0 || idx == 0 || idx - 1 >= f.Zones.Count)
        {
            _activeZone = null;
            RestoreGlobals();
            // reponer "— todo el campo —" en el desplegable si vino un −1
            if (idx != 0) { _loadingZone = true; ZoneIndex = 0; _loadingZone = false; }
        }
        else
        {
            _activeZone = f.Zones[idx - 1];
            LoadFieldsFromZone(_activeZone);
        }
        ActiveZoneIdUi = _activeZone?.Id ?? 0;
        HasActiveZone = _activeZone != null;
        DirectionLine = _activeZone != null ? Ui(_activeZone).Dir : _globalDirLine;
        CrossLine = _activeZone != null ? Ui(_activeZone).Cross : _globalCrossLine;
        _crossSign = _activeZone != null ? Ui(_activeZone).Sign : _globalCrossSign;
        UpdateCrossPreview();
    }

    void SaveGlobals()
    {
        _globalAz = ParseD(DesignAz, double.NaN);
        _globalSlope = ParseD(DesignSlope, double.NaN);
        _globalCross = ParseD(DesignCross, 0);
        _globalBand = Math.Max(0, Units.LenFromTxt(DesignBand, 0));
        _globalCrossSign = _crossSign;
    }

    void RestoreGlobals()
    {
        _loadingZone = true;
        DesignAz = double.IsNaN(_globalAz) ? "" : _globalAz.ToString("F1", CultureInfo.InvariantCulture);
        DesignSlope = double.IsNaN(_globalSlope) ? "" : _globalSlope.ToString("F2", CultureInfo.InvariantCulture);
        DesignCross = _globalCross != 0 ? _globalCross.ToString("+0.0;-0.0", CultureInfo.InvariantCulture) : "";
        DesignBand = _globalBand > 1e-9 ? Units.LenToTxt(_globalBand) : "";
        _loadingZone = false;
        _crossSign = _globalCrossSign;
    }

    void SaveFieldsToZone(DesignZone z)
    {
        z.FallAzimuth = ParseD(DesignAz, double.NaN);
        z.SlopePct = ParseD(DesignSlope, double.NaN);
        z.CrossPct = ParseD(DesignCross, 0);
        z.FlatBandM = Math.Max(0, Units.LenFromTxt(DesignBand, 0));
        _zoneUi[z.Id] = Ui(z) with { Sign = _crossSign };
    }

    void LoadFieldsFromZone(DesignZone z)
    {
        _loadingZone = true;
        DesignAz = double.IsNaN(z.FallAzimuth) ? "" : z.FallAzimuth.ToString("F1", CultureInfo.InvariantCulture);
        DesignSlope = double.IsNaN(z.SlopePct) ? "" : z.SlopePct.ToString("F2", CultureInfo.InvariantCulture);
        DesignCross = z.CrossPct != 0 ? z.CrossPct.ToString("+0.0;-0.0", CultureInfo.InvariantCulture) : "";
        DesignBand = z.FlatBandM > 1e-9 ? Units.LenToTxt(z.FlatBandM) : "";
        ZoneSmooth = Units.LenToTxt(z.SmoothM);
        _loadingZone = false;
        _crossSign = Ui(z).Sign;
    }

    // zona nueva cerrada con el modo "Zonas: crear": se numera Zn, se añade
    // y queda ACTIVA para trazarle su caída con los modos de siempre
    public void AddZone(IList<(double E, double N)> poly)
    {
        if (_loaded == null || poly.Count < 3) return;
        PushUndo();
        int id = _loaded.Zones.Count > 0 ? _loaded.Zones[^1].Id + 1 : 1;
        var z = new DesignZone { Id = id, Poly = poly.ToList(), SmoothM = 5 };
        z.RecomputeArea();
        _loaded.Zones.Add(z);
        RefreshZonesUi();
        ZoneIndex = _loaded.Zones.Count; // activa la zona nueva (carga sus campos)
        _statusKey = "statusZoneCreatedFmt";
        _statusArgs = new object[] { z.Label, z.AreaHa };
        AfterMutation();
    }

    public void DeleteActiveZone()
    {
        if (_loaded == null || _activeZone == null) return;
        PushUndo();
        var label = _activeZone.Label;
        _loaded.Zones.Remove(_activeZone);
        _zoneUi.Remove(_activeZone.Id);
        _activeZone = null;
        // sin guardar los campos de la zona como si fueran del campo entero
        _loadingZone = true;
        ZoneIndex = 0;
        _loadingZone = false;
        RestoreGlobals();
        RefreshZonesUi();
        _statusKey = "statusZoneDeletedFmt";
        _statusArgs = new object[] { label };
        AfterMutation();
    }

    // lista de zonas del panel: "— / Z1 / Z2…" y una línea de información por zona
    void RefreshZonesUi()
    {
        var f = _loaded;
        HasZones = f != null && f.Zones.Count > 0;
        var choices = new List<string> { I18n.T("zoneNoneChoice") };
        var sb = new StringBuilder();
        if (f != null)
            foreach (var z in f.Zones)
            {
                choices.Add(z.Label);
                string az = double.IsNaN(z.FallAzimuth)
                    ? I18n.T("zoneAzNone")
                    : string.Format(CultureInfo.InvariantCulture, "{0:F1}°", z.FallAzimuth);
                string sl = double.IsNaN(z.SlopePct)
                    ? I18n.T("zoneAzNone")
                    : string.Format(CultureInfo.InvariantCulture, "{0:F2} %", z.SlopePct);
                sb.Append(I18n.TF("zonesInfoFmt", z.Label, Units.AreaText(z.AreaHa), az, sl,
                    Units.LenText(z.SmoothM, "F0")));
                if (z.FlatBandM > 1e-9) sb.Append(I18n.TF("zoneBandFmt", Units.LenText(z.FlatBandM, "0.##")));
                sb.AppendLine();
            }
        ZoneChoices = choices.ToArray();
        // re-crear la lista puede hacer que el ComboBox suelte SelectedIndex
        // = −1 (y de ahí venía el ArgumentOutOfRangeException): repone aquí el
        // índice de la zona activa, con la guarda puesta para no disparar el
        // cambio de contexto por el camino
        int want = 0;
        if (_activeZone != null && f != null)
        {
            int i = f.Zones.IndexOf(_activeZone);
            if (i >= 0) want = i + 1;
        }
        if (ZoneIndex != want) { _loadingZone = true; ZoneIndex = want; _loadingZone = false; }
        ZonesInfo = sb.ToString().TrimEnd();
        ActiveZoneIdUi = _activeZone?.Id ?? 0;
    }

    // quitar la línea de dirección (clic dcho. en el modo Dirección): en la
    // zona activa además borra su acimut (la zona vuelve al ajuste libre)
    public void ClearDirection()
    {
        if (_activeZone != null)
        {
            _zoneUi[_activeZone.Id] = Ui(_activeZone) with { Dir = null };
            _activeZone.DirSeg = null; // sin eje, la franja queda inactiva
            _activeZone.FallAzimuth = double.NaN;
            DirectionLine = null;
            DesignAz = "";
            RefreshZonesUi();
        }
        else
        {
            _globalDirLine = null;
            DirectionLine = null;
        }
        RefreshTexts();
    }

    public MainViewModel()
    {
        I18n.LanguageChanged += RefreshTexts;
        // fase 9: cambio de unidades → reescribir textos, estados y campos
        Units.Changed += RefreshTexts;
        langIndex = I18n.Lang == "es" ? 1 : 0; // si coincide con el cargado, SetLanguage no dispara nada
        unitsIndex = Units.Imperial ? 1 : 0;
        RefreshTexts();
    }

    // fase 9: selector métrico/imperial. Los campos de entrada guardan texto
    // en la unidad de pantalla: se congelan en metros ANTES de cambiar
    // (después el parse interpretaría con la unidad nueva) y se reescriben
    partial void OnUnitsIndexChanged(int value)
    {
        // el ComboBox suelta −1 cuando RefreshTexts re-crea la lista de
        // opciones (como el combo de zonas en fase 4a): repone el índice de
        // la unidad vigente sin tocar nada más
        if (value != 0 && value != 1)
        {
            UnitsIndex = Units.Imperial ? 1 : 0;
            return;
        }
        bool imp = value == 1;
        if (imp == Units.Imperial) return;
        double bandM = Units.LenFromTxt(DesignBand, 0);
        double marginM = Units.LenFromTxt(DesignRealMargin, 0.10);
        double anchorM = Units.ElevFromTxt(DesignAnchorAlt, double.NaN);
        double smoothM = Units.LenFromTxt(ZoneSmooth, 5);
        Units.SetImperial(imp); // dispara Changed → RefreshTexts (textos/estados)
        _loadingZone = true;
        DesignBand = bandM > 1e-9 ? Units.LenToTxt(bandM) : "";
        DesignRealMargin = Units.LenToTxt(marginM);
        DesignAnchorAlt = double.IsNaN(anchorM) ? "" : Units.ElevToTxt(anchorM);
        ZoneSmooth = Units.LenToTxt(smoothM);
        _loadingZone = false;
    }

    partial void OnLangIndexChanged(int value) =>
        I18n.SetLanguage(value == 1 ? "es" : "en");

    // ---- modos ------------------------------------------------------------

    partial void OnMapModeChanged(MapMode value)
    {
        IsModeNormal = value == MapMode.Normal;
        IsModeBoundaryNew = value == MapMode.BoundaryNew;
        IsModeBoundaryEdit = value == MapMode.BoundaryEdit;
        IsModeDeletePoly = value == MapMode.DeletePoly;
        IsModeProfile = value == MapMode.Profile;
        IsModeDirection = value == MapMode.Direction;
        IsModeTransversal = value == MapMode.Transversal;
        IsModeZoneNew = value == MapMode.ZoneNew;
        Hint = I18n.T(value switch
        {
            MapMode.BoundaryNew => "hintBoundaryNew",
            MapMode.BoundaryEdit => "hintBoundaryEdit",
            MapMode.DeletePoly => "hintDeletePts",
            MapMode.Profile => "hintProfile",
            MapMode.Direction => "hintDirection",
            MapMode.Transversal => "hintTransversal",
            MapMode.ZoneNew => "hintZoneNew",
            _ => "hintNormal",
        });
    }

    partial void OnIsModeNormalChanged(bool value) { if (value) MapMode = MapMode.Normal; }
    partial void OnIsModeBoundaryNewChanged(bool value) { if (value) MapMode = MapMode.BoundaryNew; }
    partial void OnIsModeBoundaryEditChanged(bool value) { if (value) MapMode = MapMode.BoundaryEdit; }
    partial void OnIsModeDeletePolyChanged(bool value) { if (value) MapMode = MapMode.DeletePoly; }
    partial void OnIsModeProfileChanged(bool value) { if (value) MapMode = MapMode.Profile; }
    partial void OnIsModeDirectionChanged(bool value) { if (value) MapMode = MapMode.Direction; }
    partial void OnIsModeTransversalChanged(bool value) { if (value) MapMode = MapMode.Transversal; }
    partial void OnIsModeZoneNewChanged(bool value) { if (value) MapMode = MapMode.ZoneNew; }

    partial void OnMapViewChanged(MapView value)
    {
        IsViewSurvey = value == MapView.Survey;
        IsViewProposed = value == MapView.Proposed;
        IsViewCutFill = value == MapView.CutFill;
    }

    partial void OnIsViewSurveyChanged(bool value) { if (value) MapView = MapView.Survey; }
    partial void OnIsViewProposedChanged(bool value) { if (value) MapView = MapView.Proposed; }
    partial void OnIsViewCutFillChanged(bool value) { if (value) MapView = MapView.CutFill; }

    partial void OnProfileDataChanged(ProfileData? value) =>
        OnPropertyChanged(nameof(HasProfile));

    partial void OnDesignChanged(OG3DDesign.Core.DesignResult? value)
    {
        HasDesign = value != null;
        // sin diseño, las vistas de gradiente no tienen nada que pintar
        if (value == null && MapView != MapView.Survey) MapView = MapView.Survey;
    }

    // ---- importación ------------------------------------------------------

    public async Task ImportAsync(string folder)
    {
        _busy = true;
        _failed = false;
        _statusKey = "";
        _undo.Clear();
        CanUndo = false;
        // reset del contexto de zonas (el campo nuevo viene sin ellas)
        _loadingZone = true;
        _activeZone = null;
        ZoneIndex = 0;
        HasActiveZone = false;
        ActiveZoneIdUi = 0;
        _loadingZone = false;
        _zoneUi.Clear();
        _globalDirLine = null;
        _globalCrossLine = null;
        _globalAz = double.NaN;
        _globalSlope = double.NaN;
        _globalCross = 0;
        _globalBand = 0;
        _globalCrossSign = 0;
        ZoneSmooth = Units.LenToTxt(5);
        ClearProfile();
        DirectionLine = null;
        CrossLine = null;
        DesignCross = "";
        DesignBand = "";
        _crossSign = 0;
        Design = null;
        Status = I18n.T("importing");
        try
        {
            var f = await Task.Run(() => FieldImporter.ImportFolder(folder));
            _loaded = f;
            _folder = folder;
        }
        catch (Exception ex)
        {
            _loaded = null;
            _failed = true;
            _errorMsg = ex.Message;
        }
        finally
        {
            _busy = false;
            RefreshTexts();
            FieldChanged?.Invoke();
        }
    }

    // ---- proyecto .og3d y exportación .agd (fase 5) ------------------------

    // nombre sugerido para los diálogos de guardar/exportar
    public string ProjectName =>
        _loaded == null || string.IsNullOrWhiteSpace(_loaded.Name) ? "proyecto" : _loaded.Name;

    public async Task SaveProjectAsync(string path)
    {
        if (_loaded == null) return;
        try
        {
            // it15.7: el proyecto lleva los parámetros del solucionador para
            // poder recalcular el diseño al reabrirlo
            var dp = CollectDesignParams();
            await Task.Run(() => ProjectIO.SaveProject(path, _loaded, dp));
            _statusKey = "statusProjectSavedFmt";
            _statusArgs = new object[] { Path.GetFileName(path) };
        }
        catch (Exception ex)
        {
            _statusKey = "statusProjectFailFmt";
            _statusArgs = new object[] { ex.Message };
        }
        RefreshTexts();
    }

    // abrir proyecto: mismo reset de contexto que ImportAsync (el proyecto
    // trae puntos, límite y zonas propios; el panel empieza en "todo el campo")
    public async Task OpenProjectAsync(string path)
    {
        _busy = true;
        _failed = false;
        _statusKey = "";
        _undo.Clear();
        CanUndo = false;
        _loadingZone = true;
        _activeZone = null;
        ZoneIndex = 0;
        HasActiveZone = false;
        ActiveZoneIdUi = 0;
        _loadingZone = false;
        _zoneUi.Clear();
        _globalDirLine = null;
        _globalCrossLine = null;
        _globalAz = double.NaN;
        _globalSlope = double.NaN;
        _globalCross = 0;
        _globalBand = 0;
        _globalCrossSign = 0;
        ZoneSmooth = Units.LenToTxt(5);
        ClearProfile();
        DirectionLine = null;
        CrossLine = null;
        DesignCross = "";
        DesignBand = "";
        _crossSign = 0;
        Design = null;
        Status = I18n.T("importing");
        try
        {
            var f = await Task.Run(() => ProjectIO.LoadProject(path));
            _loaded = f;
            _folder = "";
            if (f.SavedDesign != null)
                ApplyDesignParams(f.SavedDesign); // it15.7: panel tal como se guardó
            _statusKey = "statusProjectOpenedFmt";
            _statusArgs = new object[] { f.Points.Count, f.Zones.Count };
        }
        catch (Exception ex)
        {
            _loaded = null;
            _failed = true;
            _errorMsg = ex.Message;
        }
        finally
        {
            _busy = false;
            RefreshTexts();
            FieldChanged?.Invoke();
        }
    }

    // exportar el diseño calculado a .agd para OpenGrade3D (it15.7): sin
    // diseño se intenta recalcular una vez con los parámetros del panel
    // (restaurados del proyecto si viene de un .og3d); el desenlace vuelve
    // en el resultado y la ventana lo muestra en un diálogo — la exportación
    // ya no puede terminar en silencio
    public sealed class AgdExportResult
    {
        public bool Ok;
        public string StatusKey = "";
        public object[] StatusArgs = Array.Empty<object>();
        public int Rows;                 // filas 3GRD escritas
        public string Path = "";         // ruta completa del .agd creado
    }

    public async Task<AgdExportResult> ExportAgdAsync(string path)
    {
        var r = new AgdExportResult { Path = path };
        if (_loaded == null)
        {
            r.StatusKey = "statusNoField";
            ReturnStatus(r);
            return r;
        }
        if (Design?.ElevationAt == null)
        {
            await ComputeDesignAsync(); // un clic menos: calcular y exportar
            if (Design?.ElevationAt == null)
            {
                // el motivo real quedó en el estado del último intento
                // (sin límite, sin datos, sin pendiente…) o el genérico
                r.StatusKey = string.IsNullOrEmpty(_statusKey) ? "statusAgdNoDesign" : _statusKey;
                r.StatusArgs = _statusArgs;
                ReturnStatus(r);
                return r;
            }
        }
        try
        {
            var elev = Design.ElevationAt;
            int n = await Task.Run(() => ProjectIO.ExportAgd(path, _loaded, elev));
            r.Rows = n;
            r.Ok = n > 0;
            r.StatusKey = n > 0 ? "statusAgdFmt" : "statusAgdEmpty";
            r.StatusArgs = n > 0 ? new object[] { n, Path.GetFileName(path) } : Array.Empty<object>();
        }
        catch (Exception ex)
        {
            r.StatusKey = "statusProjectFailFmt";
            r.StatusArgs = new object[] { ex.Message };
        }
        _statusKey = r.StatusKey;
        _statusArgs = r.StatusArgs;
        RefreshTexts();
        return r;
    }

    void ReturnStatus(AgdExportResult r)
    {
        _statusKey = r.StatusKey;
        _statusArgs = r.StatusArgs;
        RefreshTexts();
    }

    // it15.7: volcado del panel del solucionador ↔ proyecto .og3d
    ProjectIO.DesignParamsData CollectDesignParams() => new()
    {
        ModeIndex = DesignModeIndex,
        Az = DesignAz,
        Slope = DesignSlope,
        Ratio = DesignRatio,
        SlopeMin = DesignSlopeMin,
        SlopeMax = DesignSlopeMax,
        Cross = DesignCross,
        Band = NormLenTxt(DesignBand),
        AnchorOn = DesignAnchor,
        AnchorAlt = NormLenTxt(DesignAnchorAlt),
        FitReal = DesignFitReal,
        RealMargin = NormLenTxt(DesignRealMargin),
        DirSeg = _globalDirLine is { } g ? new[] { g.E0, g.N0, g.E1, g.N1 } : null,
    };

    // fase 9: el proyecto .og3d guarda SIEMPRE en metros (el texto de la UI
    // va en la unidad de pantalla); vacío se conserva vacío
    static string NormLenTxt(string? s) => string.IsNullOrWhiteSpace(s) ? ""
        : Units.LenToTxt(Units.LenFromTxt(s, 0));

    void ApplyDesignParams(ProjectIO.DesignParamsData dp)
    {
        // mismo blindaje que OpenProjectAsync: los On*Changed tocan los
        // globales de zona; sin zona activa es inocuo, pero no cuesta nada
        _loadingZone = true;
        DesignModeIndex = dp.ModeIndex;
        DesignAz = dp.Az ?? "";
        DesignSlope = dp.Slope ?? "";
        DesignRatio = string.IsNullOrWhiteSpace(dp.Ratio) ? "1,2" : dp.Ratio;
        DesignSlopeMin = string.IsNullOrWhiteSpace(dp.SlopeMin) ? "0,1" : dp.SlopeMin;
        DesignSlopeMax = string.IsNullOrWhiteSpace(dp.SlopeMax) ? "10" : dp.SlopeMax;
        DesignCross = dp.Cross ?? "";
        DesignBand = dp.Band == null ? "" : Units.LenToTxt(Units.LenFromTxt(dp.Band, 0));
        DesignAnchor = dp.AnchorOn;
        DesignAnchorAlt = dp.AnchorAlt == null ? "" : Units.ElevToTxt(Units.ElevFromTxt(dp.AnchorAlt, 0));
        DesignFitReal = dp.FitReal;
        DesignRealMargin = string.IsNullOrWhiteSpace(dp.RealMargin)
            ? Units.LenToTxt(0.10)
            : Units.LenToTxt(Units.LenFromTxt(dp.RealMargin, 0.10));
        _globalDirLine = dp.DirSeg is { Length: 4 } s
            ? new ProfileLineData { E0 = s[0], N0 = s[1], E1 = s[2], N1 = s[3] }
            : null;
        DirectionLine = _activeZone != null ? Ui(_activeZone).Dir : _globalDirLine;
        _loadingZone = false;
    }

    // ---- refresco de textos ----------------------------------------------

    void RefreshTexts()
    {
        WindowTitle = I18n.T("windowTitle");
        LblOpen = I18n.T("openFolder");
        LblSaveProject = I18n.T("saveProjectBtn");
        LblOpenProject = I18n.T("openProjectBtn");
        LblExport = I18n.T("exportBtn");
        LblUndo = I18n.T("undo");
        LblModeNormal = I18n.T("modeNormal");
        LblModeBoundaryNew = I18n.T("modeBoundaryNew");
        LblModeBoundaryEdit = I18n.T("modeBoundaryEdit");
        LblModeDeletePts = I18n.T("modeDeletePts");
        LblModeProfile = I18n.T("modeProfile");
        LblModeDirection = I18n.T("modeDirection");
        LblModeTransversal = I18n.T("modeTransversal");
        LblModeZoneNew = I18n.T("modeZoneNew");
        LblViewSurvey = I18n.T("viewSurvey");
        LblViewProposed = I18n.T("viewProposed");
        LblViewCutFill = I18n.T("viewCutFill");
        LblGroupFiles = I18n.T("groupFiles");
        LblGroupDraw = I18n.T("groupDraw");
        LblGroupTools = I18n.T("groupTools");
        LblGroupLayers = I18n.T("groupLayers");
        LblHelp = I18n.T("helpBtn");
        // opciones del selector de unidades: solo se re-crean al cambiar de
        // idioma (re-crearlas en cada refresco haría que el ComboBox soltara
        // SelectedIndex = −1 y re-disparara el cambio de unidades)
        LblUnits = I18n.T("unitsLbl");
        if (_unitsChoicesLang != I18n.Lang)
        {
            UnitsChoices = new[] { I18n.T("unitsMetric"), I18n.T("unitsImperial") };
            _unitsChoicesLang = I18n.Lang;
        }
        LblDesign = I18n.T("designTitle");
        LblDesignMode = I18n.T("designModeLbl");
        LblDesignAz = I18n.T("designAzLbl");
        LblDesignSlope = I18n.T("designSlopeLbl");
        LblDesignRatio = I18n.T("designRatioLbl");
        LblDesignRange = I18n.T("designRangeLbl");
        LblDesignCross = I18n.T("designCrossLbl");
        LblBand = I18n.TF("fieldBand", Units.LenU);
        LblDesignAnchor = I18n.TF("designAnchorLbl", Units.ElevU);
        LblDesignFitReal = I18n.T("designFitRealLbl");
        LblDesignRealMargin = I18n.TF("designRealMarginLbl", Units.LenU);
        DesignFitRealHint = I18n.T("designFitRealHint");
        LblDesignCalc = I18n.T("designCalcBtn");
        LblDesignClear = I18n.T("designClearBtn");
        LblZones = I18n.T("zonesTitle");
        LblZoneActive = I18n.T("zoneActiveLbl");
        LblZoneDelete = I18n.T("zoneDeleteBtn");
        LblZoneSmooth = I18n.TF("zoneSmoothLbl", Units.LenU);
        ZonesHint = I18n.T("zonesHint");
        DesignAzHint = I18n.T("designAzHint");
        DesignCrossHint = I18n.T("designCrossHint");
        DesignBandHint = I18n.T("fieldBandHint");
        DesignModeChoices = new[] { I18n.T("modeFree"), I18n.T("modeDir"), I18n.T("modeDirSlope") };
        LblOrigin = I18n.T("originLabel");
        LblBoundary = I18n.T("boundaryLabel");
        LblPoints = I18n.T("pointsLabel");
        LblExtents = I18n.T("extentsLabel");
        LblDrainage = I18n.T("drainageLabel");
        Hint = I18n.T(MapMode switch
        {
            MapMode.BoundaryNew => "hintBoundaryNew",
            MapMode.BoundaryEdit => "hintBoundaryEdit",
            MapMode.DeletePoly => "hintDeletePts",
            MapMode.Profile => "hintProfile",
            MapMode.Direction => "hintDirection",
            MapMode.Transversal => "hintTransversal",
            MapMode.ZoneNew => "hintZoneNew",
            _ => "hintNormal",
        });

        if (_busy) Status = I18n.T("importing");
        else if (_statusKey.Length > 0) Status = StatusOf(_statusKey, _statusArgs);
        else if (_failed) Status = I18n.TF("importErrorFmt", _errorMsg);
        else if (_loaded is SurveyField lf)
            Status = I18n.TF("importedFmt", lf.Points.Count, Path.GetFileName(_folder));
        else Status = I18n.T("statusEmpty");

        if (_loaded is SurveyField f)
        {
            Field = f;
            FieldTitle = f.Name;
            Origin = string.Format(CultureInfo.InvariantCulture, "{0:F6}, {1:F6}", f.OriginLat, f.OriginLon);
            Boundary = f.HasBoundary
                ? I18n.TF("boundaryFmt", Units.AreaText(f.BoundaryAreaHa), f.BoundaryPoly.Count)
                : I18n.T("noBoundary");
            Points = string.Format(CultureInfo.InvariantCulture, "{0} GRD · {1} PER · {2} mb_4g", f.CountGrd, f.CountPer, f.CountMb)
                     + (f.CountLowFix > 0 ? string.Format(CultureInfo.InvariantCulture, " · fix<4: {0}", f.CountLowFix) : "");
            Extents = string.Format(CultureInfo.InvariantCulture, "{0:F0} {2} × {1:F0} {2} · dZ {3}",
                Units.MToDisp(f.MaxE - f.MinE), Units.MToDisp(f.MaxN - f.MinN), Units.LenU,
                Units.ElevText(f.MaxAlt - f.MinAlt, "F3"));
            Plane = I18n.TF("planeFmt", f.NaturalFallAzimuth, f.NaturalSlopePercent,
                Units.ElevText(f.MeanAlt, "F3"));
        }
        else
        {
            FieldTitle = I18n.T("fieldPlaceholder");
        }

        // resumen y avisos del diseño dependen del idioma
        BuildDesignTexts();
        RefreshZonesUi();
    }

    // fase 9: los estados con magnitudes guardan el valor CRUDO (m, ha, m³) y
    // se formatean al refrescar; así el cambio de idioma y de unidades
    // reescribe el texto pendiente sin dejar estados obsoletos
    string StatusOf(string key, object[] a) => key switch
    {
        "statusBoundaryFmt" when a.Length == 2 && a[1] is double hA
            => I18n.TF(key, a[0], Units.AreaText(hA)),
        "statusZoneCreatedFmt" when a.Length == 2 && a[1] is double zA
            => I18n.TF(key, a[0], Units.AreaText(zA)),
        "statusBandFmt" or "statusBandNoCrossFmt" when a.Length == 1 && a[0] is double bM
            => I18n.TF(key, Units.LenText(bM, "0.##")),
        "statusDesignFmt" when a.Length == 3 && a[0] is double c3 && a[1] is double f3
            => I18n.TF(key, Units.VolText(c3), Units.VolText(f3), a[2]),
        _ => I18n.TF(key, a),
    };

    // ---- mutaciones con deshacer ------------------------------------------

    void PushUndo()
    {
        if (_loaded == null) return;
        var pts = new SurveyPoint[_loaded.Points.Count];
        for (int i = 0; i < pts.Length; i++)
        {
            var p = _loaded.Points[i];
            pts[i] = new SurveyPoint { E = p.E, N = p.N, Alt = p.Alt, Code = p.Code, Tag = p.Tag, Fix = p.Fix };
        }
        _undo.Push(new FieldSnap(pts, _loaded.BoundaryPoly.ToArray(),
            _loaded.Zones.Select(z => z.Clone()).ToArray()));
        if (_undo.Count > 100) // conserva los 100 más recientes
        {
            var all = _undo.ToArray(); // newest first
            _undo.Clear();
            for (int i = Math.Min(99, all.Length - 1); i >= 0; i--) _undo.Push(all[i]);
        }
        CanUndo = true;
    }

    void AfterMutation()
    {
        CanUndo = _undo.Count > 0;
        FieldChanged?.Invoke();
        RefreshTexts();
    }

    // puntos que caerían dentro del polígono de borrado (para el diálogo)
    public int CountInsidePoly(List<(double E, double N)> poly) =>
        _loaded?.CountInsidePoly(poly) ?? 0;

    // borrar los puntos dentro del polígono cerrado por el usuario
    // (la confirmación se pide antes de llegar aquí)
    public void DeletePointsInPoly(List<(double E, double N)> poly)
    {
        if (_loaded == null || poly.Count < 3) return;
        PushUndo();
        int removed = _loaded.RemoveInsidePoly(poly);
        _loaded.RecomputeStats();
        _statusKey = "statusDeletedFmt";
        _statusArgs = new object[] { removed };
        AfterMutation();
    }

    // límite nuevo dibujado con el modo "crear"
    public void ReplaceBoundary(IList<(double E, double N)> poly)
    {
        if (_loaded == null || poly.Count < 3) return;
        PushUndo();
        _loaded.BoundaryPoly = poly.ToList();
        _loaded.RecomputeStats();
        _statusKey = "statusBoundaryFmt";
        _statusArgs = new object[] { _loaded.BoundaryPoly.Count, _loaded.BoundaryAreaHa };
        AfterMutation();
    }

    public void InsertBoundaryVertex(int idx, double e, double n)
    {
        if (_loaded == null) return;
        idx = Math.Clamp(idx, 0, _loaded.BoundaryPoly.Count);
        PushUndo();
        _loaded.BoundaryPoly.Insert(idx, (e, n));
        _loaded.RecomputeStats();
        _statusKey = "statusBoundaryFmt";
        _statusArgs = new object[] { _loaded.BoundaryPoly.Count, _loaded.BoundaryAreaHa };
        AfterMutation();
    }

    public void DeleteBoundaryVertex(int idx)
    {
        if (_loaded == null || idx < 0 || idx >= _loaded.BoundaryPoly.Count) return;
        PushUndo();
        _loaded.BoundaryPoly.RemoveAt(idx);
        _loaded.RecomputeStats();
        _statusKey = "statusBoundaryFmt";
        _statusArgs = new object[] { _loaded.BoundaryPoly.Count, _loaded.BoundaryAreaHa };
        AfterMutation();
    }

    // arrastre de un vértice: snapshot al empezar, recompute al soltar
    public void BeginBoundaryDrag() => PushUndo();

    public void MoveBoundaryVertex(int idx, double e, double n)
    {
        if (_loaded == null || idx < 0 || idx >= _loaded.BoundaryPoly.Count) return;
        _loaded.BoundaryPoly[idx] = (e, n);
        FieldChanged?.Invoke(); // sin recompute: se hace al soltar
    }

    public void EndBoundaryDrag()
    {
        if (_loaded == null) return;
        _loaded.RecomputeStats();
        _statusKey = "statusBoundaryFmt";
        _statusArgs = new object[] { _loaded.BoundaryPoly.Count, _loaded.BoundaryAreaHa };
        AfterMutation();
    }

    public void Undo()
    {
        if (_undo.Count == 0 || _loaded == null) return;
        var s = _undo.Pop();
        int zonesBefore = _loaded.Zones.Count;
        _loaded.Points = s.Pts.ToList();
        _loaded.BoundaryPoly = s.Poly.ToList();
        _loaded.Zones = s.Zones.Select(z => z.Clone()).ToList();
        _loaded.RecomputeStats();
        _statusKey = "statusUndone";
        _statusArgs = Array.Empty<object>();
        // la zona activa apuntaba a una instancia del snapshot: reengancha
        if (_activeZone != null)
        {
            int id = _activeZone.Id;
            _activeZone = _loaded.Zones.FirstOrDefault(z => z.Id == id);
            if (_activeZone == null)
            {
                _loadingZone = true;
                ZoneIndex = 0;
                _loadingZone = false;
                RestoreGlobals();
            }
            else LoadFieldsFromZone(_activeZone); // el clon restaurado puede diferir
        }
        // si el deshacer recuperó zonas borradas, vuelve a quedar activa la
        // última recuperada (el borrador espera seguir trabajando con ella)
        if (_activeZone == null && _loaded.Zones.Count > zonesBefore)
        {
            _activeZone = _loaded.Zones.OrderByDescending(z => z.Id).First();
            _loadingZone = true;
            ZoneIndex = _loaded.Zones.IndexOf(_activeZone) + 1;
            _loadingZone = false;
            LoadFieldsFromZone(_activeZone);
        }
        if (_activeZone != null)
        {
            ActiveZoneIdUi = _activeZone.Id;
            HasActiveZone = true;
            DirectionLine = Ui(_activeZone).Dir;
            CrossLine = Ui(_activeZone).Cross;
            _crossSign = Ui(_activeZone).Sign;
        }
        RefreshZonesUi();
        UpdateCrossPreview();
        AfterMutation();
    }

    // ---- perfil ------------------------------------------------------------

    public void SetProfileLine(double e0, double n0, double e1, double n1)
    {
        if (_loaded == null) return;
        ProfileLine = new ProfileLineData { E0 = e0, N0 = n0, E1 = e1, N1 = n1 };
        var (len, step, alts, samples) = ProfileSampler.Sample(_loaded, e0, n0, e1, n1);
        var ok = alts.Where(a => !double.IsNaN(a)).ToList();
        ProfileData = new ProfileData
        {
            LenM = len,
            StepM = step,
            Alts = alts,
            Samples = samples,
            MinAlt = ok.Count > 0 ? ok.Min() : 0,
            MaxAlt = ok.Count > 0 ? ok.Max() : 1,
            Gaps = alts.Count(double.IsNaN),
        };
    }

    public void ClearProfile()
    {
        ProfileLine = null;
        ProfileData = null;
    }

    // ---- diseño (fase 3) ----------------------------------------------------

    // acepta coma o punto decimal en los TextBox (cultura del usuario)
    static double ParseD(string? s, double def)
    {
        s = (s ?? "").Trim().Replace(',', '.');
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : def;
    }

    public async Task ComputeDesignAsync()
    {
        var f = _loaded;
        if (f == null) return;
        if (!f.HasBoundary)
        {
            Status = I18n.T("statusDesignNoBoundary");
            return;
        }

        DesignMode mode = DesignModeIndex switch
        {
            1 => DesignMode.Direction,
            2 => DesignMode.DirectionSlope,
            _ => DesignMode.Free,
        };
        // en los modos con dirección, vacío = acimut del desagüe natural
        double az = ParseD(DesignAz, mode == DesignMode.Free ? 0 : f.NaturalFallAzimuth);
        double slope = ParseD(DesignSlope, double.NaN);
        double ratio = ParseD(DesignRatio, 1.2);
        double smin = ParseD(DesignSlopeMin, 0.1);
        double smax = Math.Max(ParseD(DesignSlopeMax, 10), 0.2);
        double cross = ParseD(DesignCross, 0); // transversal con signo; 0 = sin ella
        double bandHalf = Math.Max(0, Units.LenFromTxt(DesignBand, 0)) / 2.0; // franja plana (semiancho)
        if (mode == DesignMode.DirectionSlope && double.IsNaN(slope))
        {
            Status = I18n.T("statusDesignNeedSlope");
            return;
        }
        double anchorAlt = Units.ElevFromTxt(DesignAnchorAlt, f.MeanAlt);
        double realMargin = Units.LenFromTxt(DesignRealMargin, 0.10); // margen del ajuste a cotas reales

        Status = I18n.T("computingDesign");
        try
        {
            if (f.Zones.Count > 0)
            {
                // anclaje con zonas: la cota escrita vale para todas; vacío →
                // la media de cada zona (el checkbox vale por zona)
                double? typedAnchor = DesignAnchor && DesignAnchorAlt.Trim().Length > 0
                    ? Units.ElevFromTxt(DesignAnchorAlt, f.MeanAlt)
                    : (double?)null;
                var zres = await Task.Run(() => DesignSolver.SolveZones(f, f.Zones, mode,
                    az, slope, smin, smax, ratio > 0, ratio, DesignAnchor, typedAnchor,
                    DesignFitReal, realMargin));
                if (zres == null)
                {
                    Status = I18n.T("statusDesignNoData");
                    return;
                }
                Design = zres;
                UpdateCrossPreview();
                _statusKey = "statusDesignFmt";
                _statusArgs = new object[] { zres.CutM3, zres.FillM3, zres.Ratio };
            }
            else
            {
                var gseg = DirectionLine != null && bandHalf > 0
                    ? ((double, double, double, double)?)(DirectionLine.E0, DirectionLine.N0,
                        DirectionLine.E1, DirectionLine.N1)
                    : null;
                var res = await Task.Run(() => DesignSolver.Solve(f, mode, az, slope, smin, smax,
                    ratio > 0, ratio, DesignAnchor, anchorAlt, cross, null, bandHalf, gseg,
                    DesignFitReal, realMargin));
                if (res == null)
                {
                    Status = I18n.T("statusDesignNoData");
                    return;
                }
                Design = res;
                UpdateCrossPreview(); // flecha blanca con la caída combinada real
                _statusKey = "statusDesignFmt";
                _statusArgs = new object[] { res.CutM3, res.FillM3, res.Ratio };
            }
        }
        catch (Exception ex)
        {
            // it15.7: un fallo del solver no puede morir como excepción de
            // tarea sin observar (crash de la app) — queda en el estado y
            // la exportación lo mostrará en su diálogo si venía de ella
            _statusKey = "statusDesignFailFmt";
            _statusArgs = new object[] { ex.Message };
        }
        finally
        {
            RefreshTexts(); // status + resumen y avisos en el idioma activo
        }
    }

    public void ClearDesign()
    {
        Design = null;
        UpdateCrossPreview();
        _statusKey = "";
        _statusArgs = Array.Empty<object>();
        RefreshTexts();
    }

    // dirección de caída trazada en el mapa (2 clics en el modo Dirección):
    // rellena el acimut del panel y activa el modo "Dirección fija". Con
    // zona activa, el acimut lo recibe LA ZONA (no el campo entero)
    public void SetDesignDirection(double e0, double n0, double e1, double n1)
    {
        double az = Math.Atan2(e1 - e0, n1 - n0) * 180.0 / Math.PI;
        if (az < 0) az += 360.0;
        var line = new ProfileLineData { E0 = e0, N0 = n0, E1 = e1, N1 = n1 };
        DesignModeIndex = 1; // trazar una dirección implica fijarla
        if (_activeZone != null)
        {
            _zoneUi[_activeZone.Id] = Ui(_activeZone) with { Dir = line };
            _activeZone.DirSeg = (e0, n0, e1, n1); // eje de la franja plana
            DirectionLine = line;
            DesignAz = az.ToString("F1", CultureInfo.InvariantCulture); // propaga a la zona
            _statusKey = "statusZoneDirFmt";
            _statusArgs = new object[] { _activeZone.Label, az };
        }
        else
        {
            _globalDirLine = line;
            DirectionLine = line;
            DesignAz = az.ToString("F1", CultureInfo.InvariantCulture);
            _statusKey = "statusDirectionFmt";
            _statusArgs = new object[] { az };
        }
        RefreshTexts();
    }

    // transversal trazada (2 clics alta→baja en el modo Transversal): la
    // traza fija el LADO (hacia qué lado de la principal cae, contando solo
    // su componente perpendicular); la magnitud se teclea en Transv. % y se
    // le aplica el signo automáticamente. Si ya había magnitud, el campo
    // queda reescrito firmado en el acto.
    public void SetDesignCross(double e0, double n0, double e1, double n1)
    {
        var d = DirectionLine; // espejo del contexto activo (global o zona)
        if (d == null)
        {
            _statusKey = "statusCrossNeedMain";
            _statusArgs = Array.Empty<object>();
            RefreshTexts();
            return;
        }
        double len = Math.Sqrt((e1 - e0) * (e1 - e0) + (n1 - n0) * (n1 - n0));
        double th = Math.Atan2(d.E1 - d.E0, d.N1 - d.N0);
        // componente perpendicular de la traza: r(θ+90°) = (cosθ, −sinθ)
        double dperp = ((e1 - e0) * Math.Cos(th) - (n1 - n0) * Math.Sin(th)) / Math.Max(1e-9, len);
        if (Math.Abs(dperp) < 0.25)
        {
            _statusKey = "statusCrossParallel";
            _statusArgs = Array.Empty<object>();
            RefreshTexts();
            return;
        }
        var line = new ProfileLineData { E0 = e0, N0 = n0, E1 = e1, N1 = n1 };
        CrossLine = line;
        _crossSign = dperp > 0 ? 1 : -1;
        double mag = Math.Abs(ParseD(DesignCross, 0));
        if (_activeZone != null)
        {
            _zoneUi[_activeZone.Id] = Ui(_activeZone) with { Cross = line, Sign = _crossSign };
            _activeZone.CrossPct = mag * _crossSign;
        }
        else _globalCrossLine = line;
        if (mag > 1e-9)
        {
            ApplyCrossSign(mag); // reescribe el campo firmado (propaga a la zona)
            _statusKey = _activeZone != null ? "statusZoneCrossFmt" : "statusCrossFmt";
            _statusArgs = _activeZone != null
                ? new object[] { _activeZone.Label, mag * _crossSign }
                : new object[] { mag * _crossSign };
        }
        else
        {
            _statusKey = _activeZone != null ? "statusZoneCrossNeedValueFmt" : "statusCrossNeedValue";
            _statusArgs = _activeZone != null
                ? new object[] { _activeZone.Label }
                : Array.Empty<object>();
        }
        RefreshTexts();
    }

    public void ClearCross()
    {
        CrossLine = null;
        DesignCross = "";
        DesignBand = ""; // la franja pertenece al perfil transversal
        _crossSign = 0;
        CrossPreviewAz = double.NaN;
        if (_activeZone != null)
        {
            _zoneUi[_activeZone.Id] = Ui(_activeZone) with { Cross = null, Sign = 0 };
            _activeZone.CrossPct = 0;
            _activeZone.FlatBandM = 0;
            RefreshZonesUi();
        }
        else
        {
            _globalCrossLine = null;
            _globalCrossSign = 0;
            _globalCross = 0;
            _globalBand = 0;
        }
        RefreshTexts();
    }

    // flecha blanca de vista previa: acimut de la caída combinada (principal
    // + transversal). La pendiente principal sale del diseño calculado si
    // existe; si no, del campo Pend. % — en el modo con pendiente por
    // mínimos cuadrados sin calcular no hay valor y la flecha se oculta
    void UpdateCrossPreview()
    {
        var dl = DirectionLine;
        double sx = ParseD(DesignCross, 0);
        if (dl == null || CrossLine == null || Math.Abs(sx) < 1e-9)
        {
            CrossPreviewAz = double.NaN;
            return;
        }
        double s = ParseD(DesignSlope, double.NaN);
        var d = Design;
        if (d != null && !double.IsNaN(d.MainSlopePct)) s = d.MainSlopePct;
        if (double.IsNaN(s)) { CrossPreviewAz = double.NaN; return; }
        s /= 100.0; sx /= 100.0;
        double th = Math.Atan2(dl.E1 - dl.E0, dl.N1 - dl.N0);
        double fe = Math.Sin(th) * s + Math.Cos(th) * sx;
        double fn = Math.Cos(th) * s - Math.Sin(th) * sx;
        double az = Math.Atan2(fe, fn) * 180.0 / Math.PI;
        if (az < 0) az += 360.0;
        CrossPreviewAz = az;
    }

    // resumen multilínea del panel y avisos en el idioma activo
    void BuildDesignTexts()
    {
        var d = Design;
        if (d == null)
        {
            DesignSummary = "";
            DesignWarnings = "";
            return;
        }
        var warns = new List<string>();
        var sb = new StringBuilder();
        if (d.IsZones)
        {
            // una línea por zona (resultado propio, antes de mezclar) + totales
            // de la malla combinada con el suavizado aplicado
            sb.AppendLine(I18n.TF("designSummaryZonesHdrFmt", d.ZonesRuns.Count));
            if (d.ZonesRuns.Any(r => r.FitToReal))
                sb.AppendLine(I18n.T("designSummaryRealZonesFmt"));
            foreach (var run in d.ZonesRuns)
            {
                sb.AppendLine(I18n.TF("zoneSummaryFmt",
                    "Z" + run.ZoneId.ToString(CultureInfo.InvariantCulture),
                    run.Plane.FallAzimuth, run.Plane.SlopePct,
                    Units.VolText(run.CutM3), Units.VolText(run.FillM3)));
                foreach (var w in run.Warnings)
                    warns.Add("Z" + run.ZoneId.ToString(CultureInfo.InvariantCulture)
                        + ": " + I18n.TF(w.key, w.args));
            }
            sb.AppendLine(I18n.TF("designSummaryVolFmt", d.Cells, Units.CellText(),
                Units.VolText(d.CutM3), Units.VolText(d.FillM3)));
            // fase 8: máximos como el informe de AgEarth (salieron de la leyenda)
            sb.AppendLine(I18n.TF("designSummaryMaxFmt",
                Units.ElevText(d.MaxCut, "F2"), Units.ElevText(d.MaxFill, "F2")));
            sb.Append(I18n.TF("designSummaryRatioOnlyFmt", d.Ratio));
        }
        else
        {
            string modeLbl = I18n.T(d.Mode switch
            {
                DesignMode.Direction => "modeDir",
                DesignMode.DirectionSlope => "modeDirSlope",
                _ => "modeFree",
            });
            sb.AppendLine(I18n.TF("designSummaryModeFmt", modeLbl));
            sb.AppendLine(I18n.TF("designSummaryPlaneFmt", d.Plane.FallAzimuth, d.Plane.SlopePct));
            if (Math.Abs(d.CrossSlopePct) > 1e-9)
                sb.AppendLine(I18n.TF("designSummaryCrossFmt", d.CrossSlopePct));
            sb.AppendLine(d.AnchorUsed
                ? I18n.TF("designSummaryAnchorFmt", Units.ElevText(d.AnchorAlt, "F3"))
                : I18n.TF("designSummaryCentroidFmt", Units.ElevText(d.MeanAlt, "F3")));
            if (d.FitToReal)
                sb.AppendLine(I18n.TF("designSummaryRealFmt",
                    Units.ElevText(d.RealZmax - d.RealMargin),
                    Units.ElevText(d.RealZmin + d.RealMargin),
                    Units.LenText(d.RealMargin, "F2")));
            sb.AppendLine(I18n.TF("designSummaryVolFmt", d.Cells, Units.CellText(),
                Units.VolText(d.CutM3), Units.VolText(d.FillM3)));
            // fase 8: máximos como el informe de AgEarth (salieron de la leyenda)
            sb.AppendLine(I18n.TF("designSummaryMaxFmt",
                Units.ElevText(d.MaxCut, "F2"), Units.ElevText(d.MaxFill, "F2")));
            sb.Append(!double.IsNaN(d.TargetRatio)
                ? I18n.TF("designSummaryRatioFmt", d.Ratio, d.TargetRatio, Units.DeltaText(d.DeltaApplied))
                : I18n.TF("designSummaryRatioOnlyFmt", d.Ratio));
        }
        foreach (var w in d.Warnings) warns.Add(I18n.TF(w.key, w.args));
        DesignSummary = sb.ToString();
        DesignWarnings = string.Join("\n", warns);
    }
}
