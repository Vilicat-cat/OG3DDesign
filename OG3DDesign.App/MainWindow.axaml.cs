using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using OG3DDesign.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;

namespace OG3DDesign.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();

    public static void Log(string m) => Program.Log(m);

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        BtnUndo.Click += (_, _) => _vm.Undo();
        // fase 8: la ayuda abre la chuleta de modos y atajos en un diálogo;
        // el párrafo del corte/relleno sigue al sistema de unidades (fase 9)
        BtnHelp.Click += async (_, _) => await ShowInfoAsync(I18n.T("helpTitle"), HelpBody());
        BtnDesignCalc.Click += async (_, _) => await _vm.ComputeDesignAsync();
        BtnDesignClear.Click += (_, _) => _vm.ClearDesign();
        BtnZoneDelete.Click += (_, _) => _vm.DeleteActiveZone();

        // mutaciones del mapa → ViewModel (el Deshacer vive allí)
        Map.BoundaryCreatedHappened += poly => _vm.ReplaceBoundary(poly);
        Map.ZoneCreatedHappened += poly => _vm.AddZone(poly);
        Map.VertexInsertedHappened += (i, e, n) => _vm.InsertBoundaryVertex(i, e, n);
        Map.VertexDeletedHappened += i => _vm.DeleteBoundaryVertex(i);
        Map.VertexDragBegan += () => _vm.BeginBoundaryDrag();
        Map.VertexMovedLive += (i, e, n) => _vm.MoveBoundaryVertex(i, e, n);
        Map.VertexDragEnded += () => _vm.EndBoundaryDrag();
        Map.DeletePolyClosedHappened += poly => _ = ConfirmDeletePolyAsync(poly);
        Map.ProfileDrawnHappened += (e0, n0, e1, n1) => _vm.SetProfileLine(e0, n0, e1, n1);
        Map.ProfileCancelHappened += () => _vm.ClearProfile();
        Map.DirectionDrawnHappened += (e0, n0, e1, n1) => _vm.SetDesignDirection(e0, n0, e1, n1);
        Map.DirectionCancelHappened += () => _vm.ClearDirection();
        Map.CrossDrawnHappened += (e0, n0, e1, n1) => _vm.SetDesignCross(e0, n0, e1, n1);
        Map.CrossCancelHappened += () => _vm.ClearCross();

        // el Field no cambia de instancia al mutar: repintar a mano
        _vm.FieldChanged += () => Map.InvalidateVisual();

        // fase 9: cambio de unidades → repintar mapa y gráfico de perfil
        // (las leyendas, tooltips y escalas se componen al dibujar)
        Units.Changed += () =>
        {
            Map.InvalidateVisual();
            ProfileBox.InvalidateVisual();
        };

        // fase 8: el botón del grupo con el modo/capa activo se marca con
        // fondo claro; el refresco cuelga del cambio de MapMode/MapView
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.MapMode) or nameof(MainViewModel.MapView))
                UpdateGroupChecks();
        };
        UpdateGroupChecks();
    }

    // fase 8: modos y capas del menú desplegable — el Tag lleva el nombre del
    // enum y el ViewModel reparte IsMode*/IsView* para desmarcar los demás.
    // Re-pulsar el modo ya activo: el toggle local lo apaga pero el VM no
    // cambia, así que el estado se vuelve a fijar a mano
    private void OnModeClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is string s && Enum.TryParse(s, out MapMode m))
        {
            _vm.MapMode = m;
            mi.IsChecked = _vm.MapMode == m;
        }
    }

    private void OnViewClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is string s && Enum.TryParse(s, out MapView v))
        {
            _vm.MapView = v;
            mi.IsChecked = _vm.MapView == v;
        }
    }

    // marca el grupo cuya familia de modos (o capas) está activa
    private void UpdateGroupChecks()
    {
        SetActive(BtnGroupDraw, _vm.IsModeBoundaryNew || _vm.IsModeBoundaryEdit
                             || _vm.IsModeZoneNew || _vm.IsModeProfile || _vm.IsModeDeletePoly);
        SetActive(BtnGroupTools, _vm.IsModeDirection || _vm.IsModeTransversal);
        SetActive(BtnGroupLayers, _vm.IsViewSurvey || _vm.IsViewProposed || _vm.IsViewCutFill);
        SetActive(RbExplore, _vm.IsModeNormal);
    }

    private static void SetActive(Control c, bool on)
    {
        if (on) c.Classes.Add("active"); else c.Classes.Remove("active");
    }

    // teclado: ESC cancela lo que esté a medio hacer; Ctrl+Z deshace
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
        {
            Map.CancelDraft();
            _vm.ClearProfile();
            e.Handled = true;
        }
        else if (e.Key == Key.Z && e.KeyModifiers == KeyModifiers.Control)
        {
            _vm.Undo();
            e.Handled = true;
        }
    }

    // grupo Archivos de la barra superior: los mismos flujos que antes vivían
    // en el panel derecho, ahora como entradas del menú desplegable
    private void OnOpenFolderClick(object? sender, RoutedEventArgs e) => _ = OpenFolderAsync();
    private void OnSaveProjectClick(object? sender, RoutedEventArgs e) => _ = SaveProjectAsync();
    private void OnOpenProjectClick(object? sender, RoutedEventArgs e) => _ = OpenProjectAsync();
    private void OnExportClick(object? sender, RoutedEventArgs e) => _ = ExportAgdAsync();

    // cuerpo de la ayuda (fase 9): el párrafo de los escalones del corte/relleno
    // se elige por sistema de unidades — imperial en pies, como OptiSurface y
    // AgEarth, la misma unidad que pintan la leyenda del mapa y el tooltip.
    // El párrafo se formatea ANTES de insertarlo: string.Format no re-expande
    // los {0} de un argumento ya sustituido
    private static string HelpBody()
    {
        string para = Units.Imperial
            ? I18n.TF("helpCutfillImp",
                Units.CutFillDepthNum(FieldMapControl.CutFillDead),
                Units.CutFillDepthNum(FieldMapControl.CutFillMid),
                Units.CutFillDepthNum(FieldMapControl.CutFillDeep),
                Units.CutFillDepthNum(FieldMapControl.CutFillVDeep))
            : I18n.T("helpCutfillMet");
        return I18n.TF("helpBody", para);
    }

    private async Task OpenFolderAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = I18n.T("pickFolderTitle"),
            AllowMultiple = false,
        });
        if (folders.Count > 0)
            await _vm.ImportAsync(folders[0].Path.LocalPath);
    }

    // fase 5: proyecto .og3d (guardar/abrir) y exportación .agd — los tres
    // diálogos usan el nombre del campo como sugerencia
    private async Task SaveProjectAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = I18n.T("saveProjectTitle"),
            SuggestedFileName = _vm.ProjectName,
            FileTypeChoices = new[] { new FilePickerFileType("og3d") { Patterns = new[] { "*.og3d" } } },
        });
        if (file != null) await _vm.SaveProjectAsync(file.Path.LocalPath);
    }

    private async Task OpenProjectAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = I18n.T("openProjectTitle"),
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("og3d") { Patterns = new[] { "*.og3d" } } },
        });
        if (files.Count > 0) await _vm.OpenProjectAsync(files[0].Path.LocalPath);
    }

    private async Task ExportAgdAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = I18n.T("saveAgdTitle"),
            SuggestedFileName = _vm.ProjectName,
            FileTypeChoices = new[] { new FilePickerFileType("agd") { Patterns = new[] { "*.agd" } } },
        });
        if (file == null) return;
        var r = await _vm.ExportAgdAsync(file.Path.LocalPath);
        // it15.7: el desenlace en un diálogo — el usuario ya no tiene que
        // ir a la carpeta a adivinar si el .agd se creó; el fallo (sin
        // diseño, sin datos, ruta bloqueada…) queda dicho aquí dentro
        await ShowInfoAsync(
            I18n.T(r.Ok ? "agdOkTitle" : "agdFailTitle"),
            I18n.TF(r.StatusKey, r.StatusArgs) + (r.Ok ? "\n" + r.Path : ""));
    }

    // it15.7: diálogo informativo (exportación .agd y avisos); mismo estilo
    // que la confirmación de borrado, con un botón único Aceptar/Done
    private async Task ShowInfoAsync(string title, string message)
    {
        var okBtn = new Button { Content = I18n.T("dialogOk"), MinWidth = 96, Height = 30 };
        var dlg = new Window
        {
            Title = title,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            ShowInTaskbar = false,
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 12,
                Children =
                {
                    new TextBlock
                    {
                        Text = message,
                        TextWrapping = TextWrapping.Wrap,
                        MaxWidth = 460,
                    },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Children = { okBtn },
                    },
                },
            },
        };
        okBtn.Click += (_, _) => dlg.Close();
        await dlg.ShowDialog(this);
    }

    // confirmación del borrado por polígono: cuenta los puntos de dentro y
    // pregunta antes de tocar nada; Cancelar no muta (y no gasta un Deshacer)
    private async Task ConfirmDeletePolyAsync(List<(double E, double N)> poly)
    {
        int n = _vm.CountInsidePoly(poly);
        if (n == 0) return; // polígono en zona vacía: nada que hacer

        var okBtn = new Button { Content = I18n.T("confirmDeleteOk"), MinWidth = 96, Height = 30 };
        var cancelBtn = new Button { Content = I18n.T("cancelBtn"), MinWidth = 96, Height = 30 };
        var dlg = new Window
        {
            Title = I18n.T("confirmDeleteTitle"),
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            ShowInTaskbar = false,
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 16,
                Children =
                {
                    new TextBlock
                    {
                        Text = I18n.TF("confirmDeleteMsgFmt", n),
                        FontSize = 13,
                        MaxWidth = 380,
                        TextWrapping = TextWrapping.Wrap,
                    },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { cancelBtn, okBtn },
                    },
                },
            },
        };
        okBtn.Click += (_, _) => { _vm.DeletePointsInPoly(poly); dlg.Close(); };
        cancelBtn.Click += (_, _) => dlg.Close();
        await dlg.ShowDialog(this);
    }

    protected override async void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        // en el modo captura headless la carga la guía LoadAndScreenshotAsync
        if (Program.ScreenshotPath.Length > 0) return;
        // modo prueba automatizada: cargar carpeta y capturar pantalla
        Log("OnOpened: autoload=" + Program.AutoLoadFolder);
        if (Program.AutoLoadFolder.Length > 0)
        {
            await _vm.ImportAsync(Program.AutoLoadFolder);
            Log("OnOpened: importado, status=" + _vm.Status);
        }
    }

    // flujo de la prueba headless: importar campo, esperar layout y capturar
    public async Task LoadAndScreenshotAsync(string folder, string path)
    {
        await _vm.ImportAsync(folder);
        Log("LoadAndScreenshot: importado, status=" + _vm.Status);
        await Task.Delay(500);
        try
        {
            SaveScreenshot(path);
            Log("LoadAndScreenshot: captura guardada en " + path);
        }
        catch (Exception ex)
        {
            Log("LoadAndScreenshot: fallo captura: " + ex);
        }

        // autoprueba de mutaciones (fase 2): perfil, borrado, drag de vértice
        // y doble deshacer; capturas + log para verificar sin pantalla
        var st = Environment.GetEnvironmentVariable("OG3DDESIGN_SELFTEST");
        if (!string.IsNullOrEmpty(st))
            await RunSelfTestAsync(st);
    }

    private async Task RunSelfTestAsync(string dir)
    {
        var f = _vm.Field;
        if (f == null) { Log("selftest: sin campo"); return; }
        int pts0 = f.Points.Count, v0 = f.BoundaryPoly.Count;
        double area0 = f.BoundaryAreaHa;
        Log($"selftest: inicio puntos={pts0} vértices={v0} área={area0:F3} ha");

        // 1) perfil por la diagonal del campo
        _vm.MapMode = MapMode.Profile;
        _vm.SetProfileLine(f.MinE, f.MinN, f.MaxE, f.MaxN);
        await Task.Delay(250);
        SaveScreenshot(System.IO.Path.Combine(dir, "selftest_profile.png"));
        var pd = _vm.ProfileData;
        Log($"selftest: perfil len={(pd?.LenM ?? -1):F1} m muestras={pd?.Alts.Count} huecos={pd?.Gaps} dAlt={(pd == null ? -1 : pd.MaxAlt - pd.MinAlt):F3}");

        // 2) borrado por polígono: rectángulo (como polígono de 4 vértices)
        // que cubre el cuarto suroeste del campo
        double eMid = (f.MinE + f.MaxE) / 2, nMid = (f.MinN + f.MaxN) / 2;
        var delPoly = new List<(double E, double N)>
        {
            (f.MinE - 5, f.MinN - 5), (eMid, f.MinN - 5), (eMid, nMid), (f.MinE - 5, nMid),
        };
        _vm.MapMode = MapMode.DeletePoly;
        Log($"selftest: dentro del polígono={_vm.CountInsidePoly(delPoly)}");
        _vm.DeletePointsInPoly(delPoly);
        Log($"selftest: borrados {pts0 - f.Points.Count} (de {pts0}); canUndo={_vm.CanUndo}");
        await Task.Delay(200);
        SaveScreenshot(System.IO.Path.Combine(dir, "selftest_delete.png"));

        // 3) arrastre completo de un vértice del límite (+3 m al este/norte)
        if (f.BoundaryPoly.Count > 0)
        {
            _vm.MapMode = MapMode.BoundaryEdit;
            _vm.BeginBoundaryDrag();
            _vm.MoveBoundaryVertex(0, f.BoundaryPoly[0].E + 3, f.BoundaryPoly[0].N + 3);
            _vm.EndBoundaryDrag();
            Log($"selftest: área tras mover vértice {area0:F3}→{f.BoundaryAreaHa:F3} ha");
        }

        // 4) doble deshacer: vértice y borrado → estado original
        _vm.MapMode = MapMode.Normal;
        _vm.Undo();
        Log($"selftest: undo1 → puntos={f.Points.Count} vértices={f.BoundaryPoly.Count} (esperado {pts0}/{v0})");
        _vm.Undo();
        Log($"selftest: undo2 → puntos={f.Points.Count} área={f.BoundaryAreaHa:F3} (esperado {pts0}/{area0:F3})");
        await Task.Delay(200);
        SaveScreenshot(System.IO.Path.Combine(dir, "selftest_undo.png"));

        // ---- fase 3: solucionador de diseño -----------------------------------
        Log("selftest: --- fase 3: diseño ---");

        // 5) calibración contra el prototipo (tabla 2 del plan): survey
        //    sintético 120×80 con zanja y ruido (semilla 42) → la app debe
        //    reproducir los números del CutFillSolver con la misma matemática
        var syn = BuildPrototypeSurvey();
        var dFree = DesignSolver.Solve(syn, DesignMode.Free, 0, double.NaN, 0.1, 10,
            false, 0, false, 0)!;
        Log($"selftest f3 [libre]     caída={dFree.Plane.FallAzimuth:F1}° (proto 111.8) " +
            $"pend={dFree.Plane.SlopePct:F3}% (proto 1.612) " +
            $"→ {(Math.Abs(dFree.Plane.FallAzimuth - 111.8) < 0.1 ? "OK" : "FALLO")}");
        var d270 = DesignSolver.Solve(syn, DesignMode.Direction, 270, double.NaN, 0.1, 10,
            false, 0, false, 0)!;
        Log($"selftest f3 [dir 270°]  pend firmada={d270.SignedSlopePct:F3}% (proto -1.496) " +
            $"avisos={d270.Warnings.Count} (esperados 2) " +
            $"→ {(Math.Abs(d270.SignedSlopePct + 1.496) < 0.005 && d270.Warnings.Count == 2 ? "OK" : "FALLO")}");
        var d112 = DesignSolver.Solve(syn, DesignMode.Direction, dFree.Plane.FallAzimuth, double.NaN, 0.1, 10,
            false, 0, false, 0)!;
        Log($"selftest f3 [dir {dFree.Plane.FallAzimuth:F0}°] pend={d112.Plane.SlopePct:F3}% (≈ libre 1.612) " +
            $"→ {(Math.Abs(d112.Plane.SlopePct - dFree.Plane.SlopePct) < 0.01 ? "OK" : "FALLO")}");
        var d15 = DesignSolver.Solve(syn, DesignMode.DirectionSlope, 270, 1.5, 0.1, 10,
            false, 0, false, 0)!;
        double anch = Math.Abs(d15.Plane.At(dFree.CentroidE, dFree.CentroidN) - dFree.MeanAlt);
        Log($"selftest f3 [dir+1.5%]  centroide dif={anch:E1} m (proto ~1e-15) " +
            $"→ {(anch < 1e-9 ? "OK" : "FALLO")}");
        Log($"selftest f3 [volúmenes] corte={dFree.CutM3:F3} m³ (proto 137.2) " +
            $"relleno={dFree.FillM3:F3} m³ (proto 130.2) ratio={dFree.Ratio:F3} (proto 1.054) " +
            $"celdas={dFree.Cells}");
        var dRatio = DesignSolver.Solve(syn, DesignMode.Direction, dFree.Plane.FallAzimuth, double.NaN, 0.1, 10,
            true, 1.2, false, 0)!;
        Log($"selftest f3 [ratio 1.2] δ={dRatio.DeltaApplied:+0.000;-0.000} m ratio={dRatio.Ratio:F3} " +
            $"→ {(Math.Abs(dRatio.Ratio - 1.2) < 0.001 ? "OK" : "FALLO")}");

        // 6) diseño sobre el survey real: dirección del desagüe natural +
        //    ratio 1.2; el mapa pinta el corte/relleno y el perfil la línea
        _vm.DesignModeIndex = 1;
        _vm.DesignAz = "";
        _vm.DesignSlope = "";
        _vm.DesignRatio = "1,2";
        _vm.DesignSlopeMin = "0,1";
        _vm.DesignSlopeMax = "10";
        await _vm.ComputeDesignAsync();
        var rd = _vm.Design;
        Log($"selftest f3 real: celdas={rd?.Cells} corte={rd?.CutM3:F1} relleno={rd?.FillM3:F1} " +
            $"ratio={rd?.Ratio:F2} δ={rd?.DeltaApplied:+0.000;-0.000} " +
            $"caída={rd?.Plane.FallAzimuth:F1}° (natural {f.NaturalFallAzimuth:F1}°)");
        Log($"selftest f3 avisos: {string.Join(" | ", rd?.Warnings.Select(w => w.key) ?? Array.Empty<string>())}");
        await Task.Delay(250);
        SaveScreenshot(System.IO.Path.Combine(dir, "selftest_design.png"));

        // 7) dirección de caída trazada en el mapa (petición del usuario):
        //    dos clics rellenan el acimut y activan el modo "Dirección fija".
        //    Se simula con el punto más alto → más bajo del survey
        var hi = f.Points.OrderByDescending(p => p.Alt).First();
        var lo = f.Points.OrderBy(p => p.Alt).First();
        _vm.MapMode = MapMode.Direction;
        _vm.SetDesignDirection(hi.E, hi.N, lo.E, lo.N);
        double azExp = Math.Atan2(lo.E - hi.E, lo.N - hi.N) * 180.0 / Math.PI;
        if (azExp < 0) azExp += 360.0;
        double azGot = double.Parse(_vm.DesignAz.Replace(',', '.'), CultureInfo.InvariantCulture);
        Log($"selftest dir: trazado {_vm.DesignAz}° (esperado {azExp:F1}°) modo={_vm.DesignModeIndex} " +
            $"→ {(Math.Abs(azGot - azExp) < 0.06 && _vm.DesignModeIndex == 1 ? "OK" : "FALLO")}");
        await _vm.ComputeDesignAsync();
        await Task.Delay(250);
        SaveScreenshot(System.IO.Path.Combine(dir, "selftest_direction.png"));

        // 8) vistas del mapa (petición del usuario): corte/relleno y propuesto
        //    como gradiente continuo, sin puntos
        _vm.MapView = MapView.CutFill;
        await Task.Delay(250);
        SaveScreenshot(System.IO.Path.Combine(dir, "selftest_view_cutfill.png"));
        _vm.MapView = MapView.Proposed;
        await Task.Delay(250);
        SaveScreenshot(System.IO.Path.Combine(dir, "selftest_view_proposed.png"));
        _vm.MapView = MapView.Survey;
        Log("selftest: vistas capturadas (corte-relleno y propuesto)");

        // 9) tooltip de corte/relleno en cm (petición del usuario): primera
        //    celda con un corte/relleno ≥ 1 cm; se verifica la conversión
        //    EN→celda y se fuerza el hover para capturar el tooltip
        var d0 = _vm.Design;
        if (d0 != null)
        {
            _vm.MapView = MapView.CutFill;
            double? found = null;
            double fe = 0, fn = 0;
            for (int k = 0; k < d0.Diff.Length && found == null; k++)
            {
                if (double.IsNaN(d0.Diff[k]) || Math.Abs(d0.Diff[k]) < 0.01) continue;
                fe = d0.GridE0 + (k % d0.GridW + 0.5) * d0.CellStep;
                fn = d0.GridN0 + (k / d0.GridW + 0.5) * d0.CellStep;
                found = d0.Diff[k];
            }
            if (found.HasValue)
            {
                double? viaMap = Map.CutFillValueAt(fe, fn);
                Log($"selftest tooltip: celda ({fe:F1}, {fn:F1}) diff={found * 100:F1} cm " +
                    $"mapa={(viaMap * 100):F1} cm → " +
                    $"{(viaMap.HasValue && Math.Abs(viaMap.Value - found.Value) < 1e-9 ? "OK" : "FALLO")}");
                Map.ShowCutFillHoverForTest(fe, fn);
                await Task.Delay(200);
                SaveScreenshot(System.IO.Path.Combine(dir, "selftest_tooltip_cutfill.png"));
                Map.ShowCutFillHoverForTest(d0.GridE0 - 50, d0.GridN0 - 50); // fuera: sin hover
            }
        }

        // 10) punto de referencia BM (petición del usuario): código 0 del .ags
        //     (mb_4g en Verges) con etiqueta visible; el zoom fuerte sobre él
        //     verifica además que el mapa no se sale de su marco (ClipToBounds)
        var bm = f.Points.FirstOrDefault(p => p.Code == 0);
        if (bm != null)
        {
            Log($"selftest bm: {bm.Tag} en ({bm.E:F1}, {bm.N:F1}) alt={bm.Alt:F3}");
            _vm.MapView = MapView.Survey;
            Map.ZoomForTest(bm.E, bm.N, 4);
            await Task.Delay(200);
            SaveScreenshot(System.IO.Path.Combine(dir, "selftest_bm_zoom.png"));
            Map.FitField(); // restaurar el encuadre completo
            await Task.Delay(100);
        }
        else
        {
            Log("selftest bm: sin puntos de código 0 en este campo");
        }

        // 11) pendiente transversal (petición del usuario): comprobación
        //     analítica — principal 2 % de caída al este + transversal +1.5 %
        //     → B = −0.02, C = +0.015, total 2.5 %, caída efectiva 126.9°
        var dxc = DesignSolver.Solve(syn, DesignMode.DirectionSlope, 90, 2.0, 0.1, 10,
            false, 0, false, 0, 1.5)!;
        bool xcOk = Math.Abs(dxc.Plane.B - (-0.02)) < 1e-12 &&
                    Math.Abs(dxc.Plane.C - 0.015) < 1e-12 &&
                    Math.Abs(dxc.Plane.SlopePct - 2.5) < 1e-9 &&
                    Math.Abs(dxc.MainSlopePct - 2.0) < 1e-9;
        Log($"selftest transv: B={dxc.Plane.B:F4} C={dxc.Plane.C:F4} " +
            $"total={dxc.Plane.SlopePct:F2}% caída={dxc.Plane.FallAzimuth:F1}° " +
            $"→ {(xcOk ? "OK" : "FALLO")}");
        // la principal manda: 0.05 % < mín 0.1 % se limita a 0.1 % y la
        // transversal se aplica sobre la pendiente YA limitada
        var dxc2 = DesignSolver.Solve(syn, DesignMode.DirectionSlope, 90, 0.05, 0.1, 10,
            false, 0, false, 0, 1.5)!;
        bool xcOk2 = Math.Abs(dxc2.Plane.B - (-0.001)) < 1e-12 &&
                     Math.Abs(dxc2.Plane.C - 0.015) < 1e-12 &&
                     dxc2.Warnings.Any(w => w.key == "warnSlopeClampedFmt");
        Log($"selftest transv prioridad: B={dxc2.Plane.B:F4} C={dxc2.Plane.C:F4} " +
            $"avisos=[{string.Join(",", dxc2.Warnings.Select(w => w.key))}] → {(xcOk2 ? "OK" : "FALLO")}");

        // demo sobre el survey real: trazar la transversal con el modo nuevo.
        // La principal (sección 7) va del punto alto al bajo; desde su punto
        // medio, la traza hacia θ+90° fija el lado + y la inversa el −. La
        // magnitud se teclea después y el signo lo aplica la app sola
        var dmain = _vm.DirectionLine!;
        double mE = (dmain.E0 + dmain.E1) / 2, mN = (dmain.N0 + dmain.N1) / 2;
        double thM = Math.Atan2(dmain.E1 - dmain.E0, dmain.N1 - dmain.N0);
        double xE = mE + Math.Cos(thM) * 20, xN = mN - Math.Sin(thM) * 20; // θ+90°
        _vm.MapMode = MapMode.Transversal;
        _vm.DesignCross = "";
        _vm.SetDesignCross(mE, mN, xE, xN); // traza: fija el lado +
        bool trazaOk = _vm.CrossLine != null;
        _vm.DesignCross = "1,2"; // teclear la magnitud → el signo lo pone la app
        double gotX = double.Parse(_vm.DesignCross.Replace(',', '.'), CultureInfo.InvariantCulture);
        Log($"selftest transv traza: lado θ+90° → campo={_vm.DesignCross} " +
            $"→ {(trazaOk && Math.Abs(gotX - 1.2) < 0.05 ? "OK" : "FALLO")}");
        _vm.SetDesignCross(xE, xN, mE, mN); // traza inversa: el lado cambia
        double gotX2 = double.Parse(_vm.DesignCross.Replace(',', '.'), CultureInfo.InvariantCulture);
        Log($"selftest transv inversa: campo={_vm.DesignCross} " +
            $"→ {(gotX2 < 0 && Math.Abs(gotX2 + 1.2) < 0.05 ? "OK" : "FALLO")}");
        // magnitud para la captura (conserva el lado −) + flecha combinada
        _vm.DesignCross = "1,5";
        await _vm.ComputeDesignAsync();
        Log($"selftest transv preview: campo={_vm.DesignCross} " +
            $"caída combinada={_vm.CrossPreviewAz:F1}°");
        _vm.MapView = MapView.CutFill;
        await Task.Delay(250);
        SaveScreenshot(System.IO.Path.Combine(dir, "selftest_transv_cutfill.png"));
        _vm.MapView = MapView.Survey;
        _vm.MapMode = MapMode.Direction;
        _vm.ClearCross(); // dejar el panel limpio
        Log("selftest: captura con transversal 1.5 %");

        // 12) zonas de diseño (fase 4a, petición del usuario): campo tejado
        //     sintético → Z1 oeste (cae al oeste) y Z2 este (cae al este),
        //     solver por zonas, mezcla continua en la costilla y capturas
        Log("selftest: --- fase 4a: zonas ---");
        var roof = BuildRoofSurvey();
        var zWest = new DesignZone
        {
            Id = 1,
            Poly = { (0, 0), (60, 0), (60, 80), (0, 80) },
            FallAzimuth = 270,
            SmoothM = 5,
        };
        var zEast = new DesignZone
        {
            Id = 2,
            Poly = { (60, 0), (120, 0), (120, 80), (60, 80) },
            FallAzimuth = 90,
            SmoothM = 5,
        };
        roof.Zones.Add(zWest);
        roof.Zones.Add(zEast);
        var zres = DesignSolver.SolveZones(roof, roof.Zones, DesignMode.DirectionSlope,
            0, 2.0, 0.1, 10, false, 0, false, null)!;
        double bW = zres.ZonesRuns[0].Plane.B, bE = zres.ZonesRuns[1].Plane.B;
        Log($"selftest zonas: B oeste={bW:F4} (esperado +0.02) B este={bE:F4} (esperado -0.02) " +
            $"→ {(Math.Abs(bW - 0.02) < 0.002 && Math.Abs(bE + 0.02) < 0.002 ? "OK" : "FALLO")}");
        // continuidad en la costilla (x=60): la mezcla 50/50 es continua
        double vW = ZoneBlend.ElevationAt(60 - 1e-4, 40, zres.Surfaces!);
        double vE = ZoneBlend.ElevationAt(60 + 1e-4, 40, zres.Surfaces!);
        Log($"selftest zonas costilla: Δz borde={Math.Abs(vW - vE) * 1000:F3} mm " +
            $"→ {(Math.Abs(vW - vE) < 1e-3 ? "OK" : "FALLO")}");
        // a 7 m de la costilla (franja de 5 m acabada) manda el plano propio
        double planeW7 = zres.ZonesRuns[0].Plane.At(53, 40);
        double blendW7 = ZoneBlend.ElevationAt(53, 40, zres.Surfaces!);
        Log($"selftest zonas franja: a 7 m dif={Math.Abs(planeW7 - blendW7):E1} m " +
            $"→ {(Math.Abs(planeW7 - blendW7) < 1e-9 ? "OK" : "FALLO")}");
        // dentro de la franja hay mezcla real: la cota queda ENTRE el plano
        // propio y el del vecino (el vecino extrapola más alto en este lado)
        double planeW2 = zres.ZonesRuns[0].Plane.At(58, 40);
        double planeE2 = zres.ZonesRuns[1].Plane.At(58, 40);
        double blendW2 = ZoneBlend.ElevationAt(58, 40, zres.Surfaces!);
        bool mixed = blendW2 > Math.Min(planeW2, planeE2) + 1e-9 &&
                     blendW2 < Math.Max(planeW2, planeE2) - 1e-9;
        Log($"selftest zonas mezcla: a 2 m blend={blendW2:F3} entre {Math.Min(planeW2, planeE2):F3} " +
            $"y {Math.Max(planeW2, planeE2):F3} → {(mixed ? "OK" : "FALLO")}");
        Log($"selftest zonas volúmenes: corte={zres.CutM3:F1} m³ relleno={zres.FillM3:F1} m³ " +
            $"hueco={zres.ZonesGapPct:F1} % celdas={zres.Cells}");

        // demo sobre el campo real: dos zonas (mitades por el centro), caída
        // trazada por zona hacia FUERA (tejado) con pendiente tecleada por
        // zona ("Dirección + pendiente": el ajuste libre invertiría la mitad
        // que se opone al desagüe natural) y cálculo con capturas del mapa
        _vm.MapMode = MapMode.ZoneNew;
        double cE2 = (f.MinE + f.MaxE) / 2, cN2 = (f.MinN + f.MaxN) / 2;
        _vm.AddZone(new List<(double E, double N)>
        {
            (f.MinE - 10, f.MinN - 10), (cE2, f.MinN - 10),
            (cE2, f.MaxN + 10), (f.MinE - 10, f.MaxN + 10),
        });
        _vm.MapMode = MapMode.Direction;
        _vm.SetDesignDirection(cE2, cN2, f.MinE, cN2); // Z1 (oeste) cae al oeste
        _vm.DesignModeIndex = 2;
        _vm.DesignSlope = "2"; // se propaga a la zona activa (Z1)
        double az1 = double.Parse(_vm.DesignAz.Replace(',', '.'), CultureInfo.InvariantCulture);
        bool z1Ok = _vm.ActiveZoneIdUi == 1 && Math.Abs(az1 - 270) < 1.0;
        _vm.MapMode = MapMode.ZoneNew;
        _vm.AddZone(new List<(double E, double N)>
        {
            (cE2, f.MinN - 10), (f.MaxE + 10, f.MinN - 10),
            (f.MaxE + 10, f.MaxN + 10), (cE2, f.MaxN + 10),
        });
        _vm.MapMode = MapMode.Direction;
        _vm.SetDesignDirection(cE2, cN2, f.MaxE, cN2); // Z2 (este) cae al este
        _vm.DesignModeIndex = 2;
        _vm.DesignSlope = "2"; // se propaga a la zona activa (Z2)
        double az2 = double.Parse(_vm.DesignAz.Replace(',', '.'), CultureInfo.InvariantCulture);
        Log($"selftest zonas app: Z1 dir={az1:F1}° (esperado 270) Z2 dir={az2:F1}° (esperado 90) " +
            $"activa={_vm.ActiveZoneIdUi} → " +
            $"{(z1Ok && _vm.ActiveZoneIdUi == 2 && Math.Abs(az2 - 90) < 1.0 ? "OK" : "FALLO")}");
        await _vm.ComputeDesignAsync();
        var zr = _vm.Design;
        Log($"selftest zonas app: zonas={_vm.Field!.Zones.Count} isZones={zr?.IsZones} " +
            $"corte={zr?.CutM3:F1} relleno={zr?.FillM3:F1} ratio={zr?.Ratio:F2} hueco={zr?.ZonesGapPct:F1} %");
        _vm.MapView = MapView.Proposed;
        await Task.Delay(250);
        SaveScreenshot(System.IO.Path.Combine(dir, "selftest_zones_proposed.png"));
        _vm.MapView = MapView.CutFill;
        await Task.Delay(250);
        SaveScreenshot(System.IO.Path.Combine(dir, "selftest_zones_cutfill.png"));
        _vm.MapView = MapView.Survey;

        // franja plana (tejado con la loma achatada: tubería de riego): Z2
        // con pendiente 0 tecleada (se respeta, no se lleva al mínimo),
        // transversal 5 % y franja de 8 m centrada en su línea de dirección
        // → transversal 0 dentro de ±4 m y caída simétrica a ambos lados
        // fuera (perfil / - \)
        _vm.DesignCross = "5";
        _vm.DesignBand = "8";
        _vm.DesignSlope = "0"; // pendiente 0 tecleada = zona plana buscada
        await _vm.ComputeDesignAsync();
        var zband = _vm.Design!;
        var run2 = zband.ZonesRuns.First(r => r.ZoneId == 2);
        bool zeroOk = Math.Abs(run2.Plane.SlopePct) < 1e-9
                   && run2.Warnings.Any(w => w.Item1 == "warnZeroSlopeFmt");
        double refE = f.MaxE - 20; // dentro de Z2, lejos de bordes y costilla
        double bOn = zband.ElevationAt!(refE, cN2);          // sobre la línea
        double bInA = zband.ElevationAt!(refE, cN2 + 3);     // d = 3 < 4
        double bInB = zband.ElevationAt!(refE, cN2 - 3);     // d = −3
        double bOutA = zband.ElevationAt!(refE, cN2 + 6);    // d = 6 (2 m fuera)
        double bOutB = zband.ElevationAt!(refE, cN2 - 6);    // d = −6
        bool bandFlat = Math.Abs(bOn - bInA) < 0.005 && Math.Abs(bOn - bInB) < 0.005
                     && Math.Abs(bInA - bInB) < 0.005;
        // a 2 m del borde de la franja la caída es 5 % · 2 m = 0.10 m
        bool bandRoof = Math.Abs((bOn - bOutA) - 0.10) < 0.01
                     && Math.Abs((bOn - bOutB) - 0.10) < 0.01;
        Log($"selftest franja: pend0={run2.Plane.SlopePct:F3} aviso0={run2.Warnings.Any(w => w.Item1 == "warnZeroSlopeFmt")} " +
            $"dentro d=0/±3 → {bOn:F3}/{bInA:F3}/{bInB:F3} fuera d=±6 → " +
            $"{bOutA:F3}/{bOutB:F3} (esperado −0.10 m) → {(zeroOk && bandFlat && bandRoof ? "OK" : "FALLO")}");
        _vm.MapView = MapView.Proposed;
        await Task.Delay(250);
        SaveScreenshot(System.IO.Path.Combine(dir, "selftest_band_proposed.png"));
        _vm.MapView = MapView.Survey;

        // franja sin transversal (el caso que confundió en la prueba real):
        // aviso en el resumen y superficie sin plegado (plana si pend 0)
        _vm.DesignCross = "";
        await _vm.ComputeDesignAsync();
        var znc = _vm.Design!;
        var run2nc = znc.ZonesRuns.First(r => r.ZoneId == 2);
        double ncMid = znc.ElevationAt!(refE, cN2);
        bool ncWarn = run2nc.Warnings.Any(w => w.Item1 == "warnBandNoCrossFmt");
        bool ncFlat = Math.Abs(znc.ElevationAt!(refE, cN2 + 6) - ncMid) < 1e-9
                   && Math.Abs(znc.ElevationAt!(refE, cN2 - 6) - ncMid) < 1e-9;
        Log($"selftest franja sin transv: aviso={ncWarn} plano d=±6 → {(ncWarn && ncFlat ? "OK" : "FALLO")}");

        // el signo tecleado manda (bug real: un + tecleado se convertía al
        // lado trazado y no computaba): +5 y −5 inclinan a lados opuestos
        // (espejo) y la flecha blanca de la caída combinada gira con ellos
        _vm.DesignBand = "";
        _vm.DesignCross = "+5";
        await _vm.ComputeDesignAsync();
        var zpos = _vm.Design!;
        double runPos = zpos.ZonesRuns.First(r => r.ZoneId == 2).CrossSlopePct;
        double dPos = zpos.ElevationAt!(refE, cN2 + 6) - zpos.ElevationAt!(refE, cN2 - 6);
        _vm.DirectionLine = new ProfileLineData { E0 = cE2, N0 = cN2, E1 = cE2 + 100, N1 = cN2 };
        _vm.CrossLine = new ProfileLineData { E0 = refE, N0 = cN2, E1 = refE, N1 = cN2 + 60 };
        double azPos = _vm.CrossPreviewAz;
        // número sin signo hereda el lado del + tecleado
        _vm.DesignCross = "4";
        await _vm.ComputeDesignAsync();
        double runBare = _vm.Design!.ZonesRuns.First(r => r.ZoneId == 2).CrossSlopePct;
        _vm.DesignCross = "-5";
        // la flecha se lee antes de calcular: el cálculo restablece el
        // espejo de la traza (y la oculta hasta que haya traza de nuevo),
        // así que se vuelven a poner las líneas de vista previa
        _vm.DirectionLine = new ProfileLineData { E0 = cE2, N0 = cN2, E1 = cE2 + 100, N1 = cN2 };
        _vm.CrossLine = new ProfileLineData { E0 = refE, N0 = cN2, E1 = refE, N1 = cN2 + 60 };
        double azNeg = _vm.CrossPreviewAz;
        await _vm.ComputeDesignAsync();
        var zneg = _vm.Design!;
        double runNeg = zneg.ZonesRuns.First(r => r.ZoneId == 2).CrossSlopePct;
        double dNeg = zneg.ElevationAt!(refE, cN2 + 6) - zneg.ElevationAt!(refE, cN2 - 6);
        bool signOk = Math.Abs(runPos - 5) < 1e-6 && Math.Abs(runNeg + 5) < 1e-6
                   && Math.Abs(dPos + dNeg) < 0.01 && Math.Abs(dPos) > 0.3
                   && !double.IsNaN(azPos) && !double.IsNaN(azNeg)
                   && Math.Abs(azPos - azNeg) > 1
                   && Math.Abs(runBare - 4) < 1e-6;
        Log($"selftest transv signo: +5 → {runPos:F1} (ΔN = {dPos:F2} m), −5 → {runNeg:F1} ({dNeg:F2} m), " +
            $"flecha {azPos:F0}°/{azNeg:F0}°, sin signo → {runBare:F1} → {(signOk ? "OK" : "FALLO")}");

        // fase 5: proyecto .og3d — guardar y reabrir conserva puntos, límite,
        // origen WGS84 y los parámetros de las zonas (incl. la transversal)
        string projPath = Path.Combine(Path.GetTempPath(), "og3d_selftest.og3d");
        ProjectIO.SaveProject(projPath, _vm.Field!);
        var f2 = ProjectIO.LoadProject(projPath);
        var z1o = _vm.Field!.Zones[0];
        var z1n = f2.Zones.FirstOrDefault(z => z.Id == z1o.Id);
        bool projOk = f2.Points.Count == _vm.Field!.Points.Count
                   && f2.BoundaryPoly.Count == _vm.Field!.BoundaryPoly.Count
                   && Math.Abs(f2.OriginLat - _vm.Field!.OriginLat) < 1e-12
                   && Math.Abs(f2.OriginLon - _vm.Field!.OriginLon) < 1e-12
                   && z1n != null
                   && Math.Abs(z1n.CrossPct - z1o.CrossPct) < 1e-9
                   && Math.Abs(z1n.SlopePct - z1o.SlopePct) < 1e-9
                   && Math.Abs(z1n.FallAzimuth - z1o.FallAzimuth) < 1e-9
                   && Math.Abs(z1n.SmoothM - z1o.SmoothM) < 1e-9
                   && Math.Abs(z1n.FlatBandM - z1o.FlatBandM) < 1e-9
                   && z1n.Poly.Count == z1o.Poly.Count
                   && z1n.DirSeg.HasValue == z1o.DirSeg.HasValue;
        Log($"selftest og3d roundtrip: pts={f2.Points.Count} zonas={f2.Zones.Count} límite={f2.BoundaryPoly.Count} → {(projOk ? "OK" : "FALLO")}");

        // fase 5: exportación .agd — solo códigos de la lista blanca del
        // lector de OG3D (0MB/2PER/3GRD), lat/lon reconvertidas dentro del
        // campo y cutfill = existente − propuesta en cada fila 3GRD
        string agdPath = Path.Combine(Path.GetTempPath(), "og3d_selftest.agd");
        int nGrd = ProjectIO.ExportAgd(agdPath, _vm.Field!, _vm.Design!.ElevationAt!);
        var agdLines = File.ReadAllLines(agdPath).Skip(1).Where(l => l.Trim().Length > 0).ToArray();
        double mLat = LocalProjection.MetrosPorGradoLat(_vm.Field!.OriginLat);
        double mLon = LocalProjection.MetrosPorGradoLon(_vm.Field!.OriginLat);
        int nMb = 0;
        // el bbox del chequeo lleva margen holgado: los vértices del límite
        // (PER) pueden quedar fuera del bbox de los puntos GRD/mb
        double minE = _vm.Field!.Points.Min(p => p.E) - 25;
        double maxE = _vm.Field!.Points.Max(p => p.E) + 25;
        double minN = _vm.Field!.Points.Min(p => p.N) - 25;
        double maxN = _vm.Field!.Points.Max(p => p.N) + 25;
        bool agdOk = nGrd > 0 && nMb == 0;
        foreach (var l in agdLines)
        {
            var w = l.Split(',');
            if (w.Length < 6) { agdOk = false; break; }
            string code = w[5].Trim();
            if (code != "0MB" && code != "2PER" && code != "3GRD") { agdOk = false; break; }
            if (!double.TryParse(w[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double laRow)
                || !double.TryParse(w[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double loRow))
            { agdOk = false; break; }
            double eBack = (loRow - _vm.Field!.OriginLon) * mLon;
            double nBack = (laRow - _vm.Field!.OriginLat) * mLat;
            if (eBack < minE || eBack > maxE || nBack < minN || nBack > maxN)
            { agdOk = false; break; }
            if (code == "0MB") nMb++;
            if (code == "3GRD"
                && double.TryParse(w[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double ex)
                && double.TryParse(w[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double pr)
                && double.TryParse(w[4], NumberStyles.Float, CultureInfo.InvariantCulture, out double cf)
                && Math.Abs(cf - (ex - pr)) > 0.0015)
            { agdOk = false; break; }
        }
        agdOk = agdOk && nMb == _vm.Field!.BoundaryPoly.Count;
        Log($"selftest agd export: filas={agdLines.Length} (0MB={nMb}/{_vm.Field!.BoundaryPoly.Count} límite, 3GRD={nGrd}) → {(agdOk ? "OK" : "FALLO")}");

        // quitar la Z2 de demo y deshacer (las zonas entran en el snapshot)
        _vm.MapMode = MapMode.Normal;
        _vm.DeleteActiveZone();
        int nAfterDel = _vm.Field!.Zones.Count;
        _vm.Undo();
        bool undoOk = _vm.Field!.Zones.Count == 2 && _vm.ActiveZoneIdUi == 2;
        Log($"selftest zonas undo: tras quitar zonas={nAfterDel} tras deshacer={_vm.Field!.Zones.Count} " +
            $"activa={_vm.ActiveZoneIdUi} → {(undoOk ? "OK" : "FALLO")}");
        _vm.DeleteActiveZone(); // limpiar la Z2
        _vm.DeleteActiveZone(); // limpiar la Z1
        // robustez (bug visto en el uso real): el ComboBox de zonas puede
        // soltar SelectedIndex = −1 al re-crear la lista (p. ej. al cambiar
        // de idioma); el cambio de contexto no debe lanzar ni romperse
        _vm.ZoneIndex = -1;
        Log($"selftest zonas idx−1: zona={_vm.ZoneIndex} activa={_vm.ActiveZoneIdUi} → " +
            $"{(_vm.ZoneIndex == 0 && _vm.ActiveZoneIdUi == 0 ? "OK" : "FALLO")}");
        // 13) ajuste a las cotas reales del campo (petición del usuario): la
        //     pendiente y el intercepto salen del rango real de cotas a lo
        //     largo de la caída, con margen; el ratio y el anclaje no aplican.
        //     Caída a 90°: u = E, así que el techo del plano cae en el E
        //     menor (aguas arriba) y el suelo en el E mayor
        Log("selftest: --- cotas reales ---");
        var real = syn.Points.Where(p => p.Code != 2).ToList();
        double zmaxR = real.Max(p => p.Alt), zminR = real.Min(p => p.Alt);
        var dReal = DesignSolver.Solve(syn, DesignMode.Direction, 90, double.NaN, 0.1, 10,
            true, 1.2, false, 0, 0, null, 0, null, true, 0.10)!;
        double eTop = real.Min(p => p.E), eBot = real.Max(p => p.E);
        bool realOk = dReal.FitToReal
                   && Math.Abs(dReal.Plane.At(eTop, 40) - (zmaxR - 0.10)) < 1e-9
                   && Math.Abs(dReal.Plane.At(eBot, 40) - (zminR + 0.10)) < 1e-9
                   && Math.Abs(dReal.DeltaApplied) < 1e-12
                   && double.IsNaN(dReal.TargetRatio)
                   && dReal.Warnings.Any(w => w.key == "warnRealFitRatioFmt");
        Log($"selftest cotas reales: techo={dReal.Plane.At(eTop, 40):F3} (esperado {zmaxR - 0.10:F3}) " +
            $"suelo={dReal.Plane.At(eBot, 40):F3} (esperado {zminR + 0.10:F3}) " +
            $"pend={dReal.Plane.SlopePct:F3} % δ={dReal.DeltaApplied} → {(realOk ? "OK" : "FALLO")}");
        // el anclaje queda sin efecto con el ajuste a cotas reales
        var dRealA = DesignSolver.Solve(syn, DesignMode.Direction, 90, double.NaN, 0.1, 10,
            false, 0, true, 5.0, 0, null, 0, null, true, 0.10)!;
        bool realAnchorOk = Math.Abs(dRealA.Plane.A - dReal.Plane.A) < 1e-9;
        Log($"selftest cotas reales + anclaje: ΔA={dRealA.Plane.A - dReal.Plane.A:E1} → " +
            $"{(realAnchorOk ? "OK" : "FALLO")}");

        // tooltip de la cota propuesta (vista propuesto) + resumen con el
        // rango logrado del plano. Se quitan las zonas de la demo anterior:
        // el caso del usuario es el campo entero (línea numérica del resumen)
        while (_vm.Field!.Zones.Count > 0)
        {
            _vm.ZoneIndex = _vm.Field.Zones.Count; // activar la última
            _vm.DeleteActiveZone();
        }
        _vm.DesignFitReal = true;
        _vm.DesignModeIndex = 1;
        _vm.DesignAz = "";
        _vm.DesignSlope = "";
        await _vm.ComputeDesignAsync();
        var dprop = _vm.Design;
        bool sumOk = dprop != null && dprop.FitToReal && _vm.DesignSummary.Contains(
            (dprop.RealZmax - dprop.RealMargin).ToString("F2", CultureInfo.InvariantCulture));
        if (dprop != null)
        {
            _vm.MapView = MapView.Proposed;
            int k0 = Enumerable.Range(0, dprop.Diff.Length).First(k => !double.IsNaN(dprop.Diff[k]));
            double ce = dprop.GridE0 + (k0 % dprop.GridW + 0.5) * dprop.CellStep;
            double cn = dprop.GridN0 + (k0 / dprop.GridW + 0.5) * dprop.CellStep;
            double? viaMap = Map.ProposedValueAt(ce, cn);
            double want = dprop.ProposedAlt[k0];
            Log($"selftest tooltip propuesto: cota={viaMap:F3} (esperado {want:F3}) → " +
                $"{(viaMap.HasValue && Math.Abs(viaMap.Value - want) < 1e-9 ? "OK" : "FALLO")}");
            Map.ShowCutFillHoverForTest(ce, cn);
            await Task.Delay(200);
            SaveScreenshot(System.IO.Path.Combine(dir, "selftest_tooltip_proposed.png"));
            Map.ShowCutFillHoverForTest(dprop.GridE0 - 50, dprop.GridN0 - 50);
        }
        Log($"selftest resumen cotas reales: [{_vm.DesignSummary.Replace("\n", " | ")}] → " +
            $"{(sumOk ? "OK" : "FALLO")}");
        _vm.DesignFitReal = false;
        _vm.MapView = MapView.Survey;

        // 14) bandas del corte/relleno (fase 8): escalones de 10 cm estilo
        //     AgEarth — índices de la paleta de 9 colores (0-3 corte, 4 gris,
        //     5-8 relleno)
        bool bandsOk = FieldMapControl.CutFillBand(0.01) == 4 && FieldMapControl.CutFillBand(-0.02) == 4
                    && FieldMapControl.CutFillBand(0.05) == 5 && FieldMapControl.CutFillBand(-0.05) == 3
                    && FieldMapControl.CutFillBand(0.15) == 6 && FieldMapControl.CutFillBand(-0.15) == 2
                    && FieldMapControl.CutFillBand(0.25) == 7 && FieldMapControl.CutFillBand(-0.25) == 1
                    && FieldMapControl.CutFillBand(0.40) == 8 && FieldMapControl.CutFillBand(-0.40) == 0
                    && FieldMapControl.CutFillBrushes.Length == 9;
        Log($"selftest bandas cutfill: 9 escalones ±2/10/20/30 cm → {(bandsOk ? "OK" : "FALLO")}");

        // 15) unidades métrico/imperial (fase 9): conversiones del Core, el
        //     reformato de la UI al cambiar, captura del mapa en imperial y
        //     la rotación del estado con magnitud (franja tecleada en pies)
        _vm.DesignBand = "";
        _vm.UnitsIndex = 1; // imperial
        await Task.Delay(250);
        bool unitsOk = Units.Imperial
            && Math.Abs(Units.MToDisp(1.0) - 3.28083989501312) < 1e-8
            && Math.Abs(Units.DispToM(3.28083989501312) - 1.0) < 1e-9
            && Math.Abs(Units.HaToDisp(1.0) - 2.4710538) < 1e-9
            && Math.Abs(Units.M3ToDisp(0.7645549) - 1.0) < 1e-9
            && Units.LenText(0.3048) == "1.0 ft"
            && Units.ElevText(0.3048, "F3") == "1.000 ft"
            && Units.AreaText(1.0, "F3") == "2.471 ac"
            && Units.VolText(0.7645549) == "1.0 yd³"
            && Units.CellText() == "3.28 ft"
            && Units.CutFillText(0.127) == "5.0 in"
            && Units.DeltaText(-0.002) == "-0.007 ft";
        Log($"selftest unidades (imperial): LenText/ElevText/AreaText/VolText/" +
            $"CellText/CutFillText/DeltaText → {(unitsOk ? "OK" : "FALLO")}");
        bool impUiOk = _vm.Boundary.Contains("ac") && _vm.Extents.Contains("ft")
            && _vm.Plane.Contains("ft") && _vm.LblBand.Contains("ft")
            && _vm.LblZoneSmooth.Contains("ft") && _vm.LblDesignRealMargin.Contains("ft");
        Log($"selftest unidades (imperial UI): Boundary='{_vm.Boundary}' " +
            $"Extents='{_vm.Extents}' → {(impUiOk ? "OK" : "FALLO")}");
        // captura en imperial: mapa de corte/relleno con su leyenda en pies
        _vm.MapView = MapView.CutFill;
        await Task.Delay(150);
        SaveScreenshot(System.IO.Path.Combine(dir, "selftest_units_imperial.png"));
        // la franja tecleada en pies aterriza en metros (1.64 ft ≈ 0.5 m) y
        // el estado con magnitud se re-rota al volver a métrico
        _vm.DesignBand = "1.64";
        await Task.Delay(100);
        string bandImp = _vm.Status;
        _vm.UnitsIndex = 0; // métrico de nuevo
        await Task.Delay(250);
        bool bandOk = !Units.Imperial && _vm.Boundary.Contains("ha")
            && bandImp.Contains("1.64 ft") && _vm.Status.Contains("0.5 m");
        Log($"selftest unidades (franja/estado): imp='{bandImp}' met='{_vm.Status}' → " +
            $"{(bandOk ? "OK" : "FALLO")}");
        _vm.MapView = MapView.Survey;
        _vm.DesignBand = "";

        _vm.ClearDesign();
        _vm.ClearProfile();
        Log("selftest: fin");
    }

    // survey sintético "campo tejado" (fase 4a, petición del usuario): 120×80
    // con la cumbrera en x=60 y dos vertientes al 2 % (la oeste cae al oeste,
    // la este al este): z = 10 − 0.02·|x−60| + ruido GPS
    static SurveyField BuildRoofSurvey()
    {
        var rnd = new Random(7);
        var f = new SurveyField { Name = "sintetico-tejado" };
        for (double x = 2.5; x < 120; x += 5)
            for (double y = 2.5; y < 80; y += 5)
                f.Points.Add(new SurveyPoint
                {
                    E = x, N = y,
                    Alt = 10.0 - 0.02 * Math.Abs(x - 60)
                          + 0.001 * (y - 40)
                          + (rnd.NextDouble() - 0.5) * 0.04,
                    Code = 0, Tag = "mb_4g", Fix = 4,
                });
        f.BoundaryPoly = new List<(double E, double N)>
        {
            (0, 0), (120, 0), (120, 80), (0, 80),
        };
        f.RecomputeStats();
        return f;
    }

    // survey sintético idéntico al del prototipo CutFillSolver (fase 0):
    // parcela 120×80 m, puntos cada 5 m, plano suave + zanja + ruido GPS
    static SurveyField BuildPrototypeSurvey()
    {
        double ExistingAt(double x, double y) =>
            10.0 - 0.015 * x + 0.006 * y
            - 0.30 * Math.Exp(-((x - 60) * (x - 60) + (y - 40) * (y - 40)) / 180.0);
        var rnd = new Random(42);
        var f = new SurveyField { Name = "sintetico-prototipo" };
        for (double x = 2.5; x < 120; x += 5)
            for (double y = 2.5; y < 80; y += 5)
                f.Points.Add(new SurveyPoint
                {
                    E = x, N = y,
                    Alt = ExistingAt(x, y) + (rnd.NextDouble() - 0.5) * 0.04,
                    Code = 0, Tag = "mb_4g", Fix = 4,
                });
        f.BoundaryPoly = new List<(double E, double N)>
        {
            (0, 0), (120, 0), (120, 80), (0, 80),
        };
        f.RecomputeStats();
        return f;
    }

    private void SaveScreenshot(string path)
    {
        var b = Bounds;
        Program.Log($"SaveScreenshot: ventana {b.Width:F0}x{b.Height:F0}");
        if (b.Width < 1 || b.Height < 1) return;
        using var rtb = new RenderTargetBitmap(
            new Avalonia.PixelSize((int)b.Width, (int)b.Height), new Avalonia.Vector(96, 96));
        rtb.Render(this);
        using var fs = System.IO.File.Create(path);
        rtb.Save(fs);
        Program.Log("SaveScreenshot: " + new System.IO.FileInfo(path).Length + " bytes");
    }
}
