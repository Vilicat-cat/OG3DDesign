// I18n — textos bilingües EN/ES en un único sitio (fase 1.5)
//
// Regla de oro desde esta fase: ningún literal de UI en la vista ni en el
// ViewModel; todo pasa por I18n.T("clave"). Los códigos de OG3D (GRD, PER,
// mb_4g, fix) y las magnitudes (ha, m, °, %) no se traducen; los números
// usan siempre cultura invariante (punto decimal), igual que OG3D y .ags.
//
// Elección de idioma: ajuste persistido; si no existe, se autodetecta de la
// cultura del sistema (es* → español, resto → inglés).
namespace OG3DDesign.Core;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

public static class I18n
{
    // la vista (y cualquier futuro panel) se refresca al cambiar el idioma
    public static event Action LanguageChanged = delegate { };

    public static string Lang { get; private set; } = "en";

    static Dictionary<string, string> _dict;

    static readonly Dictionary<string, string> Es = new()
    {
        ["windowTitle"]   = "OG3D Design",
        ["openFolder"]    = "Abrir carpeta de campo…",
        ["pickFolderTitle"] = "Abrir carpeta de campo OG3D",
        ["statusEmpty"]   = "Sin campo cargado",
        ["importing"]     = "Importando…",
        ["importedFmt"]   = "Importado: {0} puntos ({1} .ags + autosave)",
        ["importErrorFmt"] = "Error al importar: {0}",
        ["fieldPlaceholder"] = "— parcela —",
        ["originLabel"]   = "Origen de la parcela (Field.txt)",
        ["boundaryLabel"] = "Límite (puntos PER)",
        ["pointsLabel"]   = "Puntos de survey",
        ["extentsLabel"]  = "Extensión y desnivel",
        ["drainageLabel"] = "Desagüe natural (ajuste libre)",
        ["boundaryFmt"]   = "{0} · {1} puntos PER",
        ["noBoundary"]    = "sin límite (puntos PER ausentes)",
        ["planeFmt"]      = "caída {0:F1}° · pendiente {1:F3} % · cota media {2}",
        ["exportBtn"]     = "Exportar diseño (.agd)…",
        // fase 2: modos del mapa, leyenda, tooltip, perfil y estados
        ["hintEmpty"]     = "Abre una carpeta de campo OG3D (Field.txt + .ags + SurveyAutoSave)",
        ["modeNormal"]    = "Explorar",
        ["modeBoundaryNew"] = "Límite: crear",
        ["modeBoundaryEdit"] = "Límite: editar",
        ["modeDeletePts"] = "Borrar puntos",
        ["modeProfile"]   = "Perfil",
        ["modeDirection"] = "Dirección",
        ["modeTransversal"] = "Transversal",
        ["viewSurvey"]    = "Survey",
        ["viewProposed"]  = "Propuesto",
        ["viewCutFill"]   = "Corte/Relleno",
        ["hintDirection"] = "clic: inicio de la caída · 2.º clic: fin (rellena los grados) · clic dcho.: quitar",
        ["hintTransversal"] = "1.er clic en la parte ALTA, 2.º en la baja — la flecha nace del eje de la principal y solo fija el signo (+/−) · clic dcho.: quitar",
        ["statusDirectionFmt"] = "Caída fijada a {0:F1}° — pulsa Calcular diseño",
        ["statusCrossFmt"] = "Transversal {0:+0.0;-0.0} % — ajústala en Transv. % si quieres",
        ["statusCrossNeedValue"] = "Trazo hecho: escribe la pendiente en Transv. % (el lado ya lo fija tu trazo)",
        ["statusCrossNeedMain"] = "Traza primero la dirección principal (modo Dirección)",
        ["statusCrossParallel"] = "La línea es casi paralela a la principal: trázala más perpendicular",
        ["designAzHint"] = "o trázala en el mapa: modo Dirección, 2 clics (la flecha marca la caída)",
        ["legendDesignTitle"] = "Cota diseñada ({0})",
        ["undo"]          = "Deshacer",
        ["hintNormal"]    = "rueda: zoom · arrastrar: mover mapa",
        ["hintBoundaryNew"] = "clic: añadir vértice · clic en el 1.º: cerrar · clic dcho.: cancelar",
        ["hintBoundaryEdit"] = "arrastrar vértice: mover · clic en lado: insertar · clic dcho. en vértice: borrar",
        ["hintDeletePts"] = "clic: vértice del polígono · clic en el 1.º: cerrar y confirmar · clic dcho.: cancelar",
        ["hintProfile"]   = "clic en dos puntos: trazar perfil · clic dcho.: quitar",
        ["tooltipAltFmt"] = "altitud {0}",
        ["tooltipCutFmt"] = "corte {0}",
        ["tooltipFillFmt"] = "relleno {0}",
        ["tooltipProposedFmt"] = "propuesta {0}",
        ["legendTitle"]   = "Cota ({0})",
        ["profileTitle"]  = "Perfil del terreno",
        ["profileLenFmt"] = "longitud {0}",
        ["profileGapsFmt"] = "{0} huecos",
        ["statusDeletedFmt"] = "Borrados {0} puntos",
        ["statusUndone"]  = "Deshecho",
        ["statusBoundaryFmt"] = "Límite: {0} vértices · {1}",
        ["confirmDeleteTitle"] = "Borrar puntos",
        ["confirmDeleteMsgFmt"] = "¿Borrar {0} puntos de dentro del polígono?",
        ["confirmDeleteOk"] = "Borrar",
        ["dialogOk"]      = "Aceptar",
        ["cancelBtn"]     = "Cancelar",
        // fase 3: panel del solucionador, mapa de corte/relleno y avisos
        ["designTitle"]   = "Diseño",
        ["designModeLbl"] = "Modo",
        ["designAzLbl"]   = "Caída °",
        ["designSlopeLbl"] = "Pend. %",
        ["designCrossLbl"] = "Transv. %",
        ["designCrossHint"] = "traza en el mapa (alta→baja) o escribe ±%; el signo elige el lado",
        ["fieldBand"] = "Franja ({0})",
        ["fieldBandHint"] = "ancho de la franja plana centrada en la línea de dirección (ahí va la tubería); la Transv. % es la caída a ambos lados de la franja (perfil / - \\); vacío o 0 = sin franja",
        ["zoneBandFmt"] = " · franja {0}",
        ["warnBandNoDirFmt"] = "franja plana pedida sin línea de dirección trazada: no se aplica",
        ["warnBandNoCrossFmt"] = "franja plana sin Transv. %: la franja queda plana pero sin caída a los lados; pon Transv. % para el perfil / - \\",
        ["warnZeroSlopeFmt"] = "pendiente 0 %: superficie plana, sin desagüe",
        ["statusBandFmt"] = "Franja plana de {0} centrada en la línea de dirección",
        ["statusBandNoCrossFmt"] = "Franja de {0} sin Transv. %: pon también Transv. % para que caiga a ambos lados",
        ["designRatioLbl"] = "Ratio",
        ["designRangeLbl"] = "Pend. mín–máx %",
        ["designAnchorLbl"] = "Anclar cota en el centroide ({0})",
        ["designFitRealLbl"] = "Ajustar a cotas reales del campo",
        ["designRealMarginLbl"] = "Margen ({0})",
        ["designFitRealHint"] = "la pendiente y la cota del plano salen del rango real del terreno (máx−margen → mín+margen); el anclaje y el ratio no se aplican",
        ["designCalcBtn"] = "Calcular diseño",
        ["designClearBtn"] = "Quitar",
        ["modeFree"]      = "Libre (el terreno decide)",
        ["modeDir"]       = "Dirección fija",
        ["modeDirSlope"]  = "Dirección + pendiente",
        ["designSummaryModeFmt"] = "modo: {0}",
        ["designSummaryPlaneFmt"] = "caída {0:F1}° · pendiente {1:F2} %",
        ["designSummaryCrossFmt"] = "transversal {0:+0.0;-0.0} % sobre la principal",
        ["designSummaryCentroidFmt"] = "anclaje: centroide · cota media {0}",
        ["designSummaryAnchorFmt"] = "anclaje fijo: {0} en el centroide",
        ["designSummaryRealFmt"] = "ajustado a cotas reales: {0} → {1} (margen {2})",
        ["designSummaryRealZonesFmt"] = "cotas de cada zona ajustadas al rango real de sus puntos",
        ["designSummaryVolFmt"] = "{0} celdas de {1} · corte {2} · relleno {3}",
        ["designSummaryRatioFmt"] = "ratio {0:F2} (objetivo {1:F2}) · δ {2}",
        ["designSummaryRatioOnlyFmt"] = "ratio {0:F2} (sin desplazamiento)",
        ["warnNegSlopeFmt"] = "Pendiente negativa: el plano SUBE hacia donde pides la caída (desagüe natural a {0:F0}°)",
        ["warnOppositeFmt"] = "La dirección pedida se opone al desagüe natural ({0:F0}°): la obra se multiplica",
        ["warnSlopeClampedFmt"] = "Pendiente limitada a {0:F2} % (rango {1:F1}–{2:F1} %)",
        ["warnCrossSteepFmt"] = "Con la transversal, la pendiente combinada ({0:F1} %) supera el máximo de trabajo ({1:F1} %)",
        ["warnRatioFmt"] = "No se alcanzó el ratio {0:F2} ni desplazando el plano ±2 m",
        ["warnRealFitSlopeFmt"] = "Pendiente por cotas reales {0:F2} % fuera del rango de trabajo {1:F1}–{2:F1} %: se respeta el ajuste a cotas",
        ["warnRealFitFlatFmt"] = "Relieve del terreno menor que 2·margen: superficie plana en la cota media del rango real",
        ["warnRealFitRatioFmt"] = "Ratio ignorado: el ajuste a cotas reales fija el intercepto del plano",
        ["warnRealFitNoDirFmt"] = "No se pudo ajustar a cotas reales: los puntos no se extienden en la dirección de caída",
        ["statusDesignFmt"] = "Diseño: corte {0} · relleno {1} · ratio {2:F2}",
        ["statusDesignNoBoundary"] = "Necesitas un límite (polígono) antes de calcular el diseño",
        ["statusDesignNoData"] = "Puntos insuficientes dentro del límite para calcular el diseño",
        ["statusDesignNeedSlope"] = "Escribe la pendiente fija (%) para este modo",
        ["computingDesign"] = "Calculando diseño…",
        ["cutfillLegend"] = "Corte / Relleno ({0})",
        ["designChartTag"] = "diseño",
        // fase 4a: zonas de diseño (campo tejado, petición del usuario)
        ["modeZoneNew"]   = "Zonas: crear",
        ["hintZoneNew"]   = "clic: añadir vértice · clic en el 1.º: cerrar la zona (Z1, Z2…) · clic dcho.: cancelar",
        ["zonesTitle"]    = "Zonas",
        ["zoneActiveLbl"] = "Activa",
        ["zoneNoneChoice"] = "— todo el campo —",
        ["zoneDeleteBtn"] = "Quitar zona",
        ["zoneSmoothLbl"] = "Suavizado ({0})",
        ["zonesHint"]     = "las trazas de Dirección y Transversal se aplican a la zona activa; el suavizado suaviza la costilla donde se unen dos zonas",
        ["zoneAzNone"]    = "libre",
        ["zonesInfoFmt"]  = "{0} · {1} · caída {2} · pend {3} · suav {4}",
        ["statusZoneCreatedFmt"] = "Zona {0} creada ({1}) — trázale su caída con el modo Dirección",
        ["statusZoneDeletedFmt"] = "Zona {0} eliminada",
        ["statusZoneDirFmt"] = "Zona {0}: caída fijada a {1:F1}°",
        ["statusZoneCrossFmt"] = "Zona {0}: transversal {1:+0.0;-0.0} % — ajústala en Transv. % si quieres",
        ["statusZoneCrossNeedValueFmt"] = "Zona {0}: escribe la pendiente en Transv. % (el lado ya lo fija tu trazo)",
        ["designSummaryZonesHdrFmt"] = "{0} zonas (suavizado en las uniones)",
        ["zoneSummaryFmt"] = "{0}: caída {1:F1}° · pendiente {2:F2} % · corte {3} · relleno {4}",
        ["warnZonesGapFmt"] = "{0:F0} % de las celdas del campo no cae en ninguna zona: sin diseño allí",
        // fase 5: proyecto .og3d y exportación .agd
        ["saveProjectBtn"] = "Guardar proyecto (.og3d)…",
        ["openProjectBtn"] = "Abrir proyecto (.og3d)…",
        ["saveProjectTitle"] = "Guardar proyecto OG3D",
        ["openProjectTitle"] = "Abrir proyecto OG3D",
        ["saveAgdTitle"]  = "Exportar diseño a .agd",
        ["og3dFileType"]  = "Proyecto OG3D (.og3d)",
        ["agdFileType"]   = "Diseño .agd (OpenGrade3D)",
        ["statusProjectSavedFmt"] = "Proyecto guardado: {0}",
        ["statusProjectOpenedFmt"] = "Proyecto abierto: {0} puntos, {1} zonas — recalcula el diseño",
        ["statusProjectFailFmt"] = "Error del proyecto: {0}",
        ["statusAgdFmt"] = "Exportados {0} puntos de diseño a {1} — guarda el proyecto .og3d para conservar zonas y trazas",
        ["statusAgdNoDesign"] = "Calcula el diseño antes de exportar el .agd",
        ["statusDesignFailFmt"] = "Error al calcular el diseño: {0}",
        ["statusNoField"] = "Abre primero una carpeta de survey o un proyecto .og3d",
        ["statusAgdEmpty"] = "El .agd salió sin puntos: el diseño no cubre ningún punto de survey dentro del límite",
        ["agdOkTitle"] = "Exportación .agd completada",
        ["agdFailTitle"] = "No se ha creado el .agd",
        ["projNoJson"] = "El archivo no es un proyecto .og3d válido (falta proyecto.json)",
        ["projNewerVersion"] = "El proyecto es de una versión más nueva de la app",
        // fase 8: barra superior agrupada con iconos y mapa corte/relleno por escalones
        ["groupFiles"]    = "Archivos",
        ["groupDraw"]     = "Dibujo",
        ["groupTools"]    = "Herramientas",
        ["groupLayers"]   = "Capas",
        ["helpBtn"]       = "Ayuda",
        ["helpTitle"]     = "Ayuda rápida",
        // cuerpo de la ayuda: {0} = párrafo del corte/relleno, que sigue al
        // sistema de unidades (helpCutfillMet / helpCutfillImp)
        ["helpBody"]      = "Barra superior:\n· Archivos — abrir carpeta · guardar/abrir proyecto .og3d · exportar .agd\n· Explorar — rueda: zoom · arrastrar: mover el mapa\n· Dibujo — Límite crear/editar · Zonas crear · Perfil · Borrar puntos\n· Herramientas — Dirección (2 clics, alta→baja) · Transversal (alta→baja)\n· Capas — Survey · Propuesto · Corte/Relleno\n· Deshacer — o Ctrl+Z · Esc cancela el trazo en curso\n\n{0}\nPasa el cursor sobre el mapa para ver el valor de cada celda.",
        ["helpCutfillMet"] = "Mapa corte/relleno: escalones de 10 cm (±0.02/0.10/0.20/0.30 m); gris = en cota (±2 cm).",
        ["helpCutfillImp"] = "Mapa corte/relleno: escalones de ±{0}/{1}/{2}/{3} ft; gris = en cota (±{0} ft).",
        ["cutfillAtGrade"] = "en cota",
        ["designSummaryMaxFmt"] = "máx corte −{0} · máx relleno +{1}",
        // fase 9: unidades de la interfaz
        ["unitsLbl"]      = "Unidades",
        ["unitsMetric"]   = "Métrico (m · ha · m³)",
        ["unitsImperial"] = "Imperial (ft · ac · yd³)",
    };

    static readonly Dictionary<string, string> En = new()
    {
        ["windowTitle"]   = "OG3D Design",
        ["openFolder"]    = "Open field folder…",
        ["pickFolderTitle"] = "Open OG3D field folder",
        ["statusEmpty"]   = "No field loaded",
        ["importing"]     = "Importing…",
        ["importedFmt"]   = "Imported: {0} points ({1} .ags + autosave)",
        ["importErrorFmt"] = "Import error: {0}",
        ["fieldPlaceholder"] = "— field —",
        ["originLabel"]   = "Field origin (Field.txt)",
        ["boundaryLabel"] = "Boundary (PER points)",
        ["pointsLabel"]   = "Survey points",
        ["extentsLabel"]  = "Extent and relief",
        ["drainageLabel"] = "Natural drainage (free fit)",
        ["boundaryFmt"]   = "{0} · {1} PER points",
        ["noBoundary"]    = "no boundary (no PER points)",
        ["planeFmt"]      = "fall {0:F1}° · slope {1:F3} % · mean elevation {2}",
        ["exportBtn"]     = "Export design (.agd)…",
        // phase 2: map modes, legend, tooltip, profile and mutation statuses
        ["hintEmpty"]     = "Open an OG3D field folder (Field.txt + .ags + SurveyAutoSave)",
        ["modeNormal"]    = "Explore",
        ["modeBoundaryNew"] = "Boundary: create",
        ["modeBoundaryEdit"] = "Boundary: edit",
        ["modeDeletePts"] = "Delete points",
        ["modeProfile"]   = "Profile",
        ["modeDirection"] = "Direction",
        ["modeTransversal"] = "Cross tilt",
        ["viewSurvey"]    = "Survey",
        ["viewProposed"]  = "Proposed",
        ["viewCutFill"]   = "Cut/Fill",
        ["hintDirection"] = "click: start of fall · 2nd click: end (fills the degrees) · right-click: remove",
        ["hintTransversal"] = "1st click on the HIGH side, 2nd on the low one — the arrow starts on the main axis and only sets the sign (+/−) · right-click: remove",
        ["statusDirectionFmt"] = "Fall set to {0:F1}° — press Compute design",
        ["statusCrossFmt"] = "Cross tilt {0:+0.0;-0.0} % — fine-tune it in Cross % if needed",
        ["statusCrossNeedValue"] = "Trace done: type the tilt in Cross % (the side comes from your trace)",
        ["statusCrossNeedMain"] = "Trace the main fall direction first (Direction mode)",
        ["statusCrossParallel"] = "The line is almost parallel to the main one: trace it more perpendicular",
        ["designAzHint"] = "or draw it on the map: Direction mode, 2 clicks (the arrow marks the fall)",
        ["legendDesignTitle"] = "Design elevation ({0})",
        ["undo"]          = "Undo",
        ["hintNormal"]    = "wheel: zoom · drag: pan map",
        ["hintBoundaryNew"] = "click: add vertex · click on 1st: close · right-click: cancel",
        ["hintBoundaryEdit"] = "drag vertex: move · click on edge: insert · right-click vertex: delete",
        ["hintDeletePts"] = "click: polygon vertex · click on 1st: close and confirm · right-click: cancel",
        ["hintProfile"]   = "click two points: draw profile · right-click: clear",
        ["tooltipAltFmt"] = "altitude {0}",
        ["tooltipCutFmt"] = "cut {0}",
        ["tooltipFillFmt"] = "fill {0}",
        ["tooltipProposedFmt"] = "proposed {0}",
        ["legendTitle"]   = "Elevation ({0})",
        ["profileTitle"]  = "Terrain profile",
        ["profileLenFmt"] = "length {0}",
        ["profileGapsFmt"] = "{0} gaps",
        ["statusDeletedFmt"] = "Deleted {0} points",
        ["statusUndone"]  = "Undone",
        ["statusBoundaryFmt"] = "Boundary: {0} vertices · {1}",
        ["confirmDeleteTitle"] = "Delete points",
        ["confirmDeleteMsgFmt"] = "Delete {0} points inside the polygon?",
        ["confirmDeleteOk"] = "Delete",
        ["dialogOk"]      = "Done",
        ["cancelBtn"]     = "Cancel",
        // phase 3: solver panel, cut/fill map and warnings
        ["designTitle"]   = "Design",
        ["designModeLbl"] = "Mode",
        ["designAzLbl"]   = "Fall °",
        ["designSlopeLbl"] = "Slope %",
        ["designCrossLbl"] = "Cross %",
        ["designCrossHint"] = "trace it on the map (high→low) or type ±%; the sign picks the side",
        ["fieldBand"] = "Flat strip ({0})",
        ["fieldBandHint"] = "width of the flat strip centred on the direction line (the pipe goes there); Cross % is the fall on both sides of the strip (/ - \\ profile); empty or 0 = no strip",
        ["zoneBandFmt"] = " · strip {0}",
        ["warnBandNoDirFmt"] = "flat strip requested without a traced direction line: ignored",
        ["warnBandNoCrossFmt"] = "flat strip without Cross %: the strip stays flat but has no side falls; set Cross % for the / - \\ profile",
        ["warnZeroSlopeFmt"] = "0 % slope: flat surface, no drainage",
        ["statusBandFmt"] = "Flat strip of {0} centred on the direction line",
        ["statusBandNoCrossFmt"] = "Strip of {0} without Cross %: also set Cross % so it falls to both sides",
        ["designRatioLbl"] = "Ratio",
        ["designRangeLbl"] = "Slope min–max %",
        ["designAnchorLbl"] = "Anchor elevation at centroid ({0})",
        ["designFitRealLbl"] = "Fit to real field elevations",
        ["designRealMarginLbl"] = "Margin ({0})",
        ["designFitRealHint"] = "the plane slope and elevation come from the real terrain range (max−margin → min+margin); anchor and ratio are not applied",
        ["designCalcBtn"] = "Compute design",
        ["designClearBtn"] = "Clear",
        ["modeFree"]      = "Free (terrain decides)",
        ["modeDir"]       = "Fixed direction",
        ["modeDirSlope"]  = "Direction + slope",
        ["designSummaryModeFmt"] = "mode: {0}",
        ["designSummaryPlaneFmt"] = "fall {0:F1}° · slope {1:F2} %",
        ["designSummaryCrossFmt"] = "cross-slope {0:+0.0;-0.0} % on top of the main",
        ["designSummaryCentroidFmt"] = "anchor: centroid · mean elevation {0}",
        ["designSummaryAnchorFmt"] = "fixed anchor: {0} at centroid",
        ["designSummaryRealFmt"] = "fitted to real elevations: {0} → {1} (margin {2})",
        ["designSummaryRealZonesFmt"] = "each zone's elevations fitted to the real range of its own points",
        ["designSummaryVolFmt"] = "{0} cells of {1} · cut {2} · fill {3}",
        ["designSummaryRatioFmt"] = "ratio {0:F2} (target {1:F2}) · δ {2}",
        ["designSummaryRatioOnlyFmt"] = "ratio {0:F2} (no shift)",
        ["warnNegSlopeFmt"] = "Negative slope: the plane RISES where you ask it to fall (natural drainage at {0:F0}°)",
        ["warnOppositeFmt"] = "The requested direction opposes natural drainage ({0:F0}°): earthworks multiply",
        ["warnSlopeClampedFmt"] = "Slope clamped to {0:F2} % (range {1:F1}–{2:F1} %)",
        ["warnCrossSteepFmt"] = "With the cross tilt, the combined slope ({0:F1} %) exceeds the {1:F1} % working maximum",
        ["warnRatioFmt"] = "Ratio {0:F2} not reached even shifting the plane ±2 m",
        ["warnRealFitSlopeFmt"] = "Real-elevation slope {0:F2} % outside the {1:F1}–{2:F1} % working range: the elevation fit takes precedence",
        ["warnRealFitFlatFmt"] = "Terrain relief below 2×margin: flat surface at the mean real elevation",
        ["warnRealFitRatioFmt"] = "Ratio ignored: the real-elevation fit fixes the plane intercept",
        ["warnRealFitNoDirFmt"] = "Could not fit to real elevations: the points do not extend along the fall direction",
        ["statusDesignFmt"] = "Design: cut {0} · fill {1} · ratio {2:F2}",
        ["statusDesignNoBoundary"] = "You need a boundary (polygon) before computing the design",
        ["statusDesignNoData"] = "Not enough points inside the boundary to compute the design",
        ["statusDesignNeedSlope"] = "Enter the fixed slope (%) for this mode",
        ["computingDesign"] = "Computing design…",
        ["cutfillLegend"] = "Cut / Fill ({0})",
        ["designChartTag"] = "design",
        // phase 4a: design zones (roof-shaped field, user request)
        ["modeZoneNew"]   = "Zones: create",
        ["hintZoneNew"]   = "click: add vertex · click on 1st: close the zone (Z1, Z2…) · right-click: cancel",
        ["zonesTitle"]    = "Zones",
        ["zoneActiveLbl"] = "Active",
        ["zoneNoneChoice"] = "— whole field —",
        ["zoneDeleteBtn"] = "Remove zone",
        ["zoneSmoothLbl"] = "Smoothing ({0})",
        ["zonesHint"]     = "Direction and Cross tilt traces apply to the active zone; smoothing softens the ridge where two zones meet",
        ["zoneAzNone"]    = "free",
        ["zonesInfoFmt"]  = "{0} · {1} · fall {2} · slope {3} · smooth {4}",
        ["statusZoneCreatedFmt"] = "Zone {0} created ({1}) — trace its fall with the Direction mode",
        ["statusZoneDeletedFmt"] = "Zone {0} removed",
        ["statusZoneDirFmt"] = "Zone {0}: fall set to {1:F1}°",
        ["statusZoneCrossFmt"] = "Zone {0}: cross tilt {1:+0.0;-0.0} % — fine-tune it in Cross % if needed",
        ["statusZoneCrossNeedValueFmt"] = "Zone {0}: type the tilt in Cross % (the side comes from your trace)",
        ["designSummaryZonesHdrFmt"] = "{0} zones (smoothing at the joins)",
        ["zoneSummaryFmt"] = "{0}: fall {1:F1}° · slope {2:F2} % · cut {3} · fill {4}",
        ["warnZonesGapFmt"] = "{0:F0} % of the field cells fall outside every zone: no design there",
        // phase 5: .og3d project and .agd export
        ["saveProjectBtn"] = "Save project (.og3d)…",
        ["openProjectBtn"] = "Open project (.og3d)…",
        ["saveProjectTitle"] = "Save OG3D project",
        ["openProjectTitle"] = "Open OG3D project",
        ["saveAgdTitle"]  = "Export design to .agd",
        ["og3dFileType"]  = "OG3D project (.og3d)",
        ["agdFileType"]   = ".agd design (OpenGrade3D)",
        ["statusProjectSavedFmt"] = "Project saved: {0}",
        ["statusProjectOpenedFmt"] = "Project opened: {0} points, {1} zones — recompute the design",
        ["statusProjectFailFmt"] = "Project error: {0}",
        ["statusAgdFmt"] = "Exported {0} design points to {1} — save the .og3d project to keep zones and traces",
        ["statusAgdNoDesign"] = "Compute the design before exporting the .agd",
        ["statusDesignFailFmt"] = "Design computation failed: {0}",
        ["statusNoField"] = "Open a survey folder or an .og3d project first",
        ["statusAgdEmpty"] = "The .agd came out empty: the design covers no survey points inside the boundary",
        ["agdOkTitle"] = ".agd export completed",
        ["agdFailTitle"] = "The .agd was not created",
        ["projNoJson"] = "The file is not a valid .og3d project (proyecto.json missing)",
        ["projNewerVersion"] = "The project was made by a newer version of the app",
        // phase 8: grouped icon toolbar and stepped cut/fill map
        ["groupFiles"]    = "Files",
        ["groupDraw"]     = "Draw",
        ["groupTools"]    = "Tools",
        ["groupLayers"]   = "Layers",
        ["helpBtn"]       = "Help",
        ["helpTitle"]     = "Quick help",
        // help body: {0} = the cut/fill paragraph, which follows the UI unit
        // system (helpCutfillMet / helpCutfillImp)
        ["helpBody"]      = "Top bar:\n· Files — open folder · save/open .og3d project · export .agd\n· Explore — wheel: zoom · drag: pan the map\n· Draw — Boundary create/edit · Zones create · Profile · Delete points\n· Tools — Direction (2 clicks, high→low) · Cross tilt (high→low)\n· Layers — Survey · Proposed · Cut/Fill\n· Undo — or Ctrl+Z · Esc cancels the trace in progress\n\n{0}\nHover the map to see each cell's value.",
        ["helpCutfillMet"] = "Cut/fill map: 10 cm steps (±0.02/0.10/0.20/0.30 m); gray = at grade (±2 cm).",
        ["helpCutfillImp"] = "Cut/fill map: ±{0}/{1}/{2}/{3} ft steps; gray = at grade (±{0} ft).",
        ["cutfillAtGrade"] = "at grade",
        ["designSummaryMaxFmt"] = "max cut −{0} · max fill +{1}",
        // phase 9: UI units
        ["unitsLbl"]      = "Units",
        ["unitsMetric"]   = "Metric (m · ha · m³)",
        ["unitsImperial"] = "Imperial (ft · ac · yd³)",
    };

    static I18n() => _dict = En;

    // ---- API ------------------------------------------------------------

    public static string T(string key) =>
        _dict.TryGetValue(key, out var s) ? s
        : (Es.TryGetValue(key, out var f) ? f : key); // nunca romper la UI

    public static string TF(string key, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, T(key), args);

    // llamada una vez al arranque, antes de crear la ventana
    public static void Load()
    {
        var saved = TryReadSavedLang();
        Lang = saved ?? DetectSystemLang();
        _dict = Lang == "es" ? Es : En;
    }

    public static void SetLanguage(string lang)
    {
        lang = (lang == "es") ? "es" : "en";
        if (lang == Lang) return; // evita refrescos en el arranque
        Lang = lang;
        _dict = lang == "es" ? Es : En;
        PersistSettings(lang, Units.Imperial);
        LanguageChanged?.Invoke();
    }

    // ---- persistencia ----------------------------------------------------

    // ajuste persistido: idioma + unidades (fase 9) en el mismo settings.json
    // ruta del ajuste: variable de entorno (pruebas/sandbox) → %APPDATA% →
    // carpeta del exe (último recurso, portátil)
    public static string SettingsPath()
    {
        var env = Environment.GetEnvironmentVariable("OG3DDESIGN_SETTINGS");
        if (!string.IsNullOrEmpty(env)) return env;
        try
        {
            var appdata = Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrEmpty(appdata))
                return Path.Combine(appdata, "OG3DDesign", "settings.json");
        }
        catch { /* sin perfil de usuario: caer al exe */ }
        return Path.Combine(AppContext.BaseDirectory, "og3ddesign.settings.json");
    }

    static string TryReadSavedLang()
    {
        try
        {
            var p = SettingsPath();
            if (!File.Exists(p)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(p));
            var lang = doc.RootElement.GetProperty("lang").GetString();
            return lang == "es" || lang == "en" ? lang : null;
        }
        catch { return null; }
    }

    public static void PersistSettings(string lang, bool imperial)
    {
        try
        {
            var p = SettingsPath();
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p,
                JsonSerializer.Serialize(new { lang, imperial },
                    new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* sin permisos de escritura: el ajuste no persiste */ }
    }

    static string DetectSystemLang()
    {
        try
        {
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es"
                ? "es" : "en";
        }
        catch { return "en"; }
    }
}
