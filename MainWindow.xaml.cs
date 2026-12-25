using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AvisoTeams.Servicios;
using WinForms = System.Windows.Forms;

namespace AvisoTeams;

/// <summary>Una línea de "Últimos avisos". Solo vive en memoria: al salir se borra.</summary>
public class Aviso : INotifyPropertyChanged
{
    private string strTexto = "";
    public string strHora { get; init; } = "";
    public string strOrigen { get; init; } = "";
    /// <summary>Palabras que se buscaban entonces, para subrayarlas en la frase.</summary>
    public string strPalabras { get; init; } = "Víctor";
    public string strFrase
    {
        get => strTexto;
        set { strTexto = value; PropertyChanged?.Invoke(this, new(nameof(strFrase))); }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// El panel. Une las piezas: recoge los avisos de EscuchaAudio y LectorTranscripcion y hace sonar el Pitido.
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>Cada estado tiene su icono, su frase y su dibujo: no se distinguen solo por el color.</summary>
    private enum EstadoPanel { SinPintar, Preparando, Atenta, SinSonido, Pausa, Error, SinPalabra, Aviso }

    private readonly ModoDemo? demo;             // solo con --demo: entonces no hay escucha ni lector
    private readonly Configuracion config;
    private readonly EscuchaAudio? escucha;
    private readonly LectorTranscripcion? lector;
    private readonly WinForms.NotifyIcon iconoBandeja;
    private readonly ObservableCollection<Aviso> listaAnteriores = [];   // todos menos el último, que va en grande
    private Aviso? avisoUltimo;
    // relojPanel refresca el estado; relojGuardar espera a que se deje de tocar para guardar
    private readonly DispatcherTimer relojPanel = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly DispatcherTimer relojGuardar = new() { Interval = TimeSpan.FromMilliseconds(700) };

    private bool bCargando = true;      // mientras se rellena el panel no se guarda nada
    private bool bPausada;
    private bool bAvisadoBandeja;
    private DateTime dtUltimoAviso = DateTime.MinValue;
    private DateTime dtUltimoSonido = DateTime.Now;
    private DateTime dtUltimaEscucha = DateTime.Now;   // para no enseñar un error mientras se reabre el dispositivo
    private EstadoPanel estadoPintado = EstadoPanel.SinPintar;
    private bool bTemaOscuro;
    private DetectorPalabra detectorPanel = new("");   // se rehace solo si cambian las palabras
    private string strPalabrasDetector = "";
    private Aviso? avisoAudio;          // último aviso por audio, para completar su frase

    private static readonly int[] arrEsperas = [3, 5, 8, 15, 30, 60];

    public MainWindow(ModoDemo? demo)
    {
        this.demo = demo;
        config = demo == null ? Configuracion.FuncionCargar() : new Configuracion();
        FuncionPonerColores();
        InitializeComponent();
        FuncionRellenarPanel();

        if (demo == null)
        {
            escucha = new EscuchaAudio(config);
            lector = new LectorTranscripcion(config);
            escucha.FuncionAplicar(config.bEscucharAudio);
            lector.FuncionAplicar(config.bLeerTranscripcion);
            // Los avisos llegan desde otros hilos: se pasan al del panel
            escucha.AlDetectar += strFrase => Dispatcher.BeginInvoke(() => FuncionAvisar(strFrase, "Oído en el audio"));
            escucha.AlCompletarFrase += strFrase => Dispatcher.BeginInvoke(() =>
            {
                if (avisoAudio != null && strFrase != "") avisoAudio.strFrase = strFrase;
                avisoAudio = null;
            });
            lector.AlDetectar += strFrase => Dispatcher.BeginInvoke(() => FuncionAvisar(strFrase, "Leído en la transcripción"));
        }

        iconoBandeja = FuncionCrearIconoBandeja();
        relojPanel.Tick += (_, _) => FuncionPintarEstado();
        relojPanel.Start();
        relojGuardar.Tick += (_, _) => { relojGuardar.Stop(); FuncionAplicarCambios(); };
        Closing += FuncionAlCerrar;
        // Escondida o minimizada no se dibuja nada: solo se mira una vez por segundo si llega sonido
        IsVisibleChanged += (_, _) => FuncionAjustarRitmo();
        StateChanged += (_, _) => FuncionAjustarRitmo();
        SourceInitialized += (_, _) => FuncionPintarBarraTitulo();
        grdPalabra.SizeChanged += (_, _) => FuncionAjustarPalabra();
        // Si se cambia el tema en Windows, el panel lo sigue sin reiniciar
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            FuncionPonerColores();
            FuncionPintarBarraTitulo();
        });
        bCargando = false;
        if (demo != null) FuncionPrepararDemo();
        FuncionPintarEstado();
    }

    // ---------- Avisos ----------

    /// <summary>
    /// Punto único por el que pasan todos los avisos. El audio y la transcripción detectan la misma
    /// llamada con segundos de diferencia: el tiempo de espera evita que pite dos veces.
    /// </summary>
    private async void FuncionAvisar(string strFrase, string strOrigen)
    {
        if (bPausada || (DateTime.Now - dtUltimoAviso).TotalSeconds < config.iSegundosEspera) return;
        dtUltimoAviso = DateTime.Now;
        if (demo == null) Registro.FuncionEscribir("AVISO - " + strOrigen);   // sin la frase, a propósito

        Aviso aviso = new() { strHora = demo?.strCaptura is null or "" ? DateTime.Now.ToString("HH:mm") : "12:24", strOrigen = strOrigen, strFrase = strFrase, strPalabras = config.strPalabras };
        if (strOrigen.Contains("audio")) avisoAudio = aviso;
        FuncionApuntarAviso(aviso);
        barNivel.FuncionMarcar();
        FuncionPintarEstado();
        if (demo == null) await FuncionPitar();   // en la demo solo suena con "Probar"
    }

    /// <summary>El nuevo pasa a verse en grande y el que había baja a la lista. En total se guardan 15.</summary>
    private void FuncionApuntarAviso(Aviso aviso)
    {
        if (avisoUltimo != null) listaAnteriores.Insert(0, avisoUltimo);
        while (listaAnteriores.Count > 14) listaAnteriores.RemoveAt(14);
        avisoUltimo = aviso;
        grdUltimo.DataContext = aviso;
        grdUltimo.Visibility = Visibility.Visible;
        scrAvisos.Visibility = listaAnteriores.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        scrAvisos.ScrollToTop();
        txtSinAvisos.Visibility = Visibility.Collapsed;
    }

    /// <summary>Hace sonar el pitido y, si el dispositivo falla, lo dice en el panel.</summary>
    private async Task FuncionPitar()
    {
        try
        {
            // Los dispositivos de la demo son inventados: "Probar" suena por el de Windows
            await Pitido.FuncionSonar(demo == null ? config : new Configuracion { strSonido = config.strSonido, iVolumen = config.iVolumen, iRepeticiones = config.iRepeticiones });
            txtErrorPitido.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            Registro.FuncionEscribir("Pitido: " + ex.Message);
            txtErrorPitido.Text = "No ha podido sonar por ese dispositivo: " + ex.Message;
            txtErrorPitido.Visibility = Visibility.Visible;
            System.Media.SystemSounds.Exclamation.Play();   // que al menos suene algo
        }
    }

    // ---------- Panel ----------

    /// <summary>Pone en los controles lo que hay en la configuración.</summary>
    private void FuncionRellenarPanel()
    {
        txtPalabras.Text = config.strPalabras;
        chkAudio.IsChecked = config.bEscucharAudio;
        chkTranscripcion.IsChecked = config.bLeerTranscripcion;
        chkSubir.IsChecked = config.bSubirVolumen;
        chkSensible.IsChecked = config.bSensibilidadAlta;
        sldVolumen.Value = config.iVolumen;
        txtVolumen.Text = config.iVolumen + " %";
        cmbSonido.ItemsSource = Pitido.arrSonidos;
        cmbSonido.SelectedItem = Pitido.arrSonidos.Contains(config.strSonido) ? config.strSonido : Pitido.arrSonidos[0];
        cmbVeces.ItemsSource = Enumerable.Range(1, 6).Select(i => i == 1 ? "1 vez" : i + " veces").ToList();
        cmbVeces.SelectedIndex = Math.Clamp(config.iRepeticiones, 1, 6) - 1;
        cmbEspera.ItemsSource = arrEsperas.Select(i => i + " segundos").ToList();
        cmbEspera.SelectedIndex = Math.Max(0, Array.IndexOf(arrEsperas, config.iSegundosEspera));
        lstAvisos.ItemsSource = listaAnteriores;
        FuncionRellenarDispositivos();
    }

    /// <summary>Rellena los dos desplegables. Se repite al abrirlos, por si se han enchufado unos cascos.</summary>
    private void FuncionRellenarDispositivos()
    {
        bool bAntes = bCargando;
        bCargando = true;
        List<DispositivoAudio> listaDispositivos = demo == null ? Dispositivos.FuncionListar() : ModoDemo.FuncionDispositivos();
        FuncionElegir(cmbEscucha, config.strIdEscucha);
        FuncionElegir(cmbSalida, config.strIdSalida);
        bCargando = bAntes;

        void FuncionElegir(ComboBox combo, string strId)
        {
            List<DispositivoAudio> listaCombo = [.. listaDispositivos];
            // Si el elegido está desenchufado se deja a la vista, para no perder la elección
            if (listaCombo.All(d => d.strId != strId)) listaCombo.Add(new(strId, "Desconectado (el que elegiste)"));
            combo.ItemsSource = listaCombo;
            combo.SelectedItem = listaCombo.First(d => d.strId == strId);
        }
    }

    private void FuncionRecargarDispositivos(object? sender, EventArgs e) => FuncionRellenarDispositivos();

    private void FuncionCambio(object sender, RoutedEventArgs e) => FuncionProgramarGuardado();
    private void txtPalabras_TextChanged(object sender, TextChangedEventArgs e)
    {
        FuncionAjustarPalabra();
        FuncionProgramarGuardado();
    }

    /// <summary>Intro da la palabra por buena y sale de la caja.</summary>
    private void txtPalabras_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        txtPalabras.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        e.Handled = true;
    }

    private void sldVolumen_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (txtVolumen != null) txtVolumen.Text = (int)sldVolumen.Value + " %";
        FuncionProgramarGuardado();
    }

    /// <summary>Se guarda solo, un momento después del último cambio.</summary>
    private void FuncionProgramarGuardado()
    {
        if (bCargando) return;
        relojGuardar.Stop();
        relojGuardar.Start();
    }

    /// <summary>Guarda lo que hay en el panel y avisa a la escucha si le afecta.</summary>
    private void FuncionAplicarCambios()
    {
        string strAntes = FuncionHuella();
        FuncionLeerPanel();
        if (demo == null) config.FuncionGuardar();
        // Solo se reinicia la escucha si ha cambiado algo suyo (mover el volumen del pitido no la corta)
        if (FuncionHuella() == strAntes) return;
        escucha?.FuncionAplicar(config.bEscucharAudio && !bPausada);
        lector?.FuncionAplicar(config.bLeerTranscripcion && !bPausada);
    }

    /// <summary>Resumen de las opciones que obligan a reiniciar la escucha.</summary>
    private string FuncionHuella() =>
        $"{config.strPalabras}|{config.strIdEscucha}|{config.bEscucharAudio}|{config.bLeerTranscripcion}|{config.bSensibilidadAlta}";

    /// <summary>Lo contrario de FuncionRellenarPanel: pasa los controles a la configuración.</summary>
    private void FuncionLeerPanel()
    {
        config.strPalabras = txtPalabras.Text.Trim();
        config.bEscucharAudio = chkAudio.IsChecked == true;
        config.bLeerTranscripcion = chkTranscripcion.IsChecked == true;
        config.bSubirVolumen = chkSubir.IsChecked == true;
        config.bSensibilidadAlta = chkSensible.IsChecked == true;
        config.iVolumen = (int)sldVolumen.Value;
        config.strSonido = cmbSonido.SelectedItem as string ?? Pitido.arrSonidos[0];
        config.iRepeticiones = cmbVeces.SelectedIndex + 1;
        config.iSegundosEspera = arrEsperas[Math.Max(0, cmbEspera.SelectedIndex)];
        config.strIdEscucha = (cmbEscucha.SelectedItem as DispositivoAudio)?.strId ?? "";
        config.strIdSalida = (cmbSalida.SelectedItem as DispositivoAudio)?.strId ?? "";
    }

    // ---------- Estado, señal y colores ----------

    private bool bALaVista => IsVisible && WindowState != WindowState.Minimized;

    /// <summary>Seis veces por segundo si se está mirando; si no, una.</summary>
    private void FuncionAjustarRitmo()
    {
        relojPanel.Interval = TimeSpan.FromMilliseconds(bALaVista && !bPausada ? 150 : 1000);
        if (bALaVista) FuncionPintarEstado();
    }

    /// <summary>Mira cómo va la escucha y refresca señal, estado y mensajes.</summary>
    private void FuncionPintarEstado()
    {
        (float fNivel, bool bAudio, string strAudio) = demo == null
            ? (escucha!.fNivel, escucha.bFuncionando, escucha.strEstado) : FuncionAudioDemo();
        (bool bTexto, string strTexto) = demo == null ? (lector!.bFuncionando, lector.strEstado) : FuncionTextoDemo();

        if (fNivel > 0.0005f) dtUltimoSonido = DateTime.Now;
        if (bAudio || bTexto) dtUltimaEscucha = DateTime.Now;
        if (!bALaVista) return;

        // Raíz: así se ve moverse la señal aunque Teams esté muy bajito
        if (bAudio && !bPausada) barNivel.FuncionAnotar(Math.Sqrt(fNivel));

        TimeSpan tsSilencio = DateTime.Now - dtUltimoSonido;
        bool bSilencio = bAudio && tsSilencio.TotalSeconds > 30;
        txtAudio.Text = bPausada ? "Mientras está en pausa no se escucha nada."
            : bSilencio ? $"Sin sonido desde hace {(tsSilencio.TotalMinutes < 1 ? "medio minuto" : (int)tsSilencio.TotalMinutes + " min")}. Si estás en llamada, revisa que Teams suene por aquí y no esté a cero en el mezclador."
            : strAudio;
        txtTranscripcion.Text = strTexto;

        if (config.strPalabras != strPalabrasDetector)
            detectorPanel = new DetectorPalabra(strPalabrasDetector = config.strPalabras);
        string[] arrPalabras = detectorPanel.arrPalabras;
        string? strDesconocida = arrPalabras.FirstOrDefault(strP => !FuncionConocida(strP));
        txtAyudaPalabras.Text = strDesconocida != null
            ? $"El motor de voz no conoce «{strDesconocida}»: en el audio no la oirá, solo en la transcripción. Añade cómo suena con palabras corrientes."
            : "Haz clic en la palabra para cambiarla. Varias, con comas.";

        bool bAvisando = (DateTime.Now - dtUltimoAviso).TotalSeconds < 4;
        EstadoPanel estado = bPausada ? EstadoPanel.Pausa
            : arrPalabras.Length == 0 ? EstadoPanel.SinPalabra
            : bAvisando ? EstadoPanel.Aviso
            : bTexto && !bAudio ? EstadoPanel.Atenta
            : bSilencio ? EstadoPanel.SinSonido
            : bAudio ? EstadoPanel.Atenta
            : strAudio.StartsWith("Preparando") || (DateTime.Now - dtUltimaEscucha).TotalSeconds < 2 ? EstadoPanel.Preparando
            : EstadoPanel.Error;

        bool bVarias = arrPalabras.Length > 1;
        (txtEstado.Text, txtDetalle.Text) = estado switch
        {
            EstadoPanel.Pausa => ("En pausa", "No sonará nada aunque digan"),
            EstadoPanel.SinPalabra => ("Falta la palabra", "Escribe tu nombre o lo que quieras vigilar"),
            EstadoPanel.Aviso => ("¡Te han llamado!", avisoUltimo?.strOrigen ?? ""),
            EstadoPanel.Preparando => ("Un momento…", "Preparando la escucha de"),
            EstadoPanel.Error => ("No estoy escuchando", "Ahora mismo no me entero si dicen"),
            EstadoPanel.SinSonido => ("Atenta, pero no llega sonido", bVarias ? "Pitaré cuando digan alguna de estas" : "Pitaré cuando digan"),
            _ => (bAudio ? "Escuchando la llamada" : "Leyendo la transcripción", bVarias ? "Pitaré cuando digan alguna de estas" : "Pitaré cuando digan")
        };
        if (estado != estadoPintado) FuncionCambiarAspecto(estado);
    }

    /// <summary>Cambia iconos, colores y dibujo. Solo se llama cuando el estado es otro.</summary>
    private void FuncionCambiarAspecto(EstadoPanel estado)
    {
        bool bAntesAviso = estadoPintado == EstadoPanel.Aviso;
        bool bAviso = estado == EstadoPanel.Aviso;
        estadoPintado = estado;
        bool bAtenta = estado is EstadoPanel.Atenta or EstadoPanel.SinSonido or EstadoPanel.Aviso;
        bool bFallo = estado is EstadoPanel.Error or EstadoPanel.SinPalabra;

        txtIcono.Text = estado switch
        {
            EstadoPanel.Pausa => "\uE769",        // dos barras
            EstadoPanel.Aviso => "\uEA8F",        // campana
            EstadoPanel.SinSonido => "\uE74F",    // altavoz tachado
            EstadoPanel.Preparando => "\uE916",   // reloj
            EstadoPanel.Atenta => "\uE7F6",       // cascos
            _ => "\uE7BA"                         // triángulo
        };
        string strTinta = bAviso ? "SobreMarca" : "Tinta";
        txtIcono.SetResourceReference(TextBlock.ForegroundProperty, bFallo ? "Fallo" : strTinta);
        txtEstado.SetResourceReference(TextBlock.ForegroundProperty, bFallo ? "Fallo" : strTinta);
        foreach (TextBlock texto in new[] { txtDetalle, txtAyudaPalabras, txtAudio })
            texto.SetResourceReference(TextBlock.ForegroundProperty, bAviso ? "SobreMarca" : "TintaSuave");
        btnPausa.SetResourceReference(BackgroundProperty, strTinta);
        btnPausa.SetResourceReference(ForegroundProperty, bAviso ? "Marca" : "Papel");

        // La palabra: rellena de amarillo solo si se está vigilando; si no, queda el hueco a rayas
        txtPalabras.SetResourceReference(BackgroundProperty, bAtenta ? "Marca" : "Papel");
        if (bAtenta) txtPalabras.BorderBrush = Brushes.Transparent;
        else txtPalabras.SetResourceReference(BorderBrushProperty, bFallo ? "Fallo" : "TintaSuave");
        txtPalabras.SetResourceReference(ForegroundProperty, bAtenta ? "SobreMarca" : bFallo ? "Tinta" : "TintaSuave");
        txtPalabras.SetResourceReference(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, bAtenta ? "SobreMarca" : "Tinta");

        // Durante el aviso se lee la frase en grande, salvo que justo se esté escribiendo la palabra
        bool bFrase = bAviso && !relojGuardar.IsEnabled;
        if (bAviso) { txtLlamada.Palabras = avisoUltimo?.strPalabras ?? ""; txtLlamada.SetBinding(Controles.TextoSubrayado.FraseProperty, new System.Windows.Data.Binding(nameof(Aviso.strFrase)) { Source = avisoUltimo }); }
        txtLlamada.Visibility = bFrase ? Visibility.Visible : Visibility.Collapsed;
        txtPalabras.Visibility = bFrase ? Visibility.Hidden : Visibility.Visible;

        barNivel.Viva = bAtenta;
        barNivel.SetResourceReference(Controles.SenalSonido.TrazoProperty, bAviso ? "SobreMarca" : bFallo ? "Fallo" : "Senal");
        barNivel.SetResourceReference(Controles.SenalSonido.BordeMarcaProperty, strTinta);
        txtAyudaPalabras.Visibility = bFrase ? Visibility.Hidden : Visibility.Visible;   // hueco reservado: nada salta
        if (!bAtenta) barNivel.FuncionLimpiar();

        recAviso.Visibility = bAviso ? Visibility.Visible : Visibility.Collapsed;
        // La única animación: el rotulador pasa una vez por la cabecera. Se respeta "sin animaciones" de Windows
        escAviso.BeginAnimation(ScaleTransform.ScaleXProperty, bAviso && SystemParameters.ClientAreaAnimation && demo?.strCaptura is null or ""
            ? new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase() } : null);
        if (bAviso || bAntesAviso) FuncionPintarBarraTitulo();

        // Un lector de pantalla dice el estado nuevo sin tener que ir a buscarlo
        UIElementAutomationPeer.FromElement(txtEstado)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>La letra más grande que quepa en una línea (de 64 a 24). Si ni así cabe, sigue en otra línea.</summary>
    private void FuncionAjustarPalabra()
    {
        if (grdPalabra.ActualWidth < 50) return;
        double dHueco = grdPalabra.ActualWidth - 40;   // lo que ocupan los márgenes de la caja
        FormattedText medida = new(txtPalabras.Text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(txtPalabras.FontFamily, txtPalabras.FontStyle, txtPalabras.FontWeight, txtPalabras.FontStretch), 100, Brushes.Black, 1);
        double dLetra = Math.Clamp(dHueco / Math.Max(1, medida.WidthIncludingTrailingWhitespace) * 100, 24, 64);
        if (Math.Abs(txtPalabras.FontSize - dLetra) > 0.1) txtPalabras.FontSize = dLetra;
    }

    /// <summary>Carga los colores claros, oscuros o de alto contraste, según esté Windows.</summary>
    private void FuncionPonerColores()
    {
        const string strClave = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        bTemaOscuro = demo?.strTema switch
        {
            "claro" => false,
            "oscuro" => true,
            _ => Microsoft.Win32.Registry.GetValue(strClave, "AppsUseLightTheme", 1) is 0
        };
        string strTema = SystemParameters.HighContrast || demo?.strTema == "contraste" ? "AltoContraste" : bTemaOscuro ? "Oscuro" : "Claro";
        Uri uriTema = new($"pack://application:,,,/Temas/{strTema}.xaml");
        if (Resources.MergedDictionaries.FirstOrDefault()?.Source == uriTema) return;
        Resources.MergedDictionaries.Clear();
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = uriTema });
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr ptrVentana, int iAtributo, ref int iValor, int iTamano);

    /// <summary>La barra del título, del mismo color que la cabecera (Windows 11; en el 10 no hace nada).</summary>
    private void FuncionPintarBarraTitulo()
    {
        IntPtr ptrVentana = new WindowInteropHelper(this).Handle;
        if (ptrVentana == IntPtr.Zero) return;
        bool bAviso = estadoPintado == EstadoPanel.Aviso;
        int iFondo = FuncionColor(bAviso ? "Marca" : "Papel"), iTexto = FuncionColor(bAviso ? "SobreMarca" : "Tinta");
        _ = DwmSetWindowAttribute(ptrVentana, 35, ref iFondo, 4);   // fondo
        _ = DwmSetWindowAttribute(ptrVentana, 36, ref iTexto, 4);   // texto

        int FuncionColor(string strClave)
        {
            Color color = ((SolidColorBrush)FindResource(strClave)).Color;
            return color.R | color.G << 8 | color.B << 16;
        }
    }

    // ---------- Demostración (--demo) ----------

    private (float, bool, string) FuncionAudioDemo()
    {
        if (bPausada || !config.bEscucharAudio) return (0, false, "Audio desactivado");
        if (demo!.strEstado == "error") return (0, false, "Sin audio: el dispositivo se ha desconectado");
        if (demo.FuncionTocaAviso())
            Dispatcher.BeginInvoke(() => FuncionAvisar(ModoDemo.FuncionAvisoNuevo().strFrase, "Oído en el audio"));
        string strNombre = (cmbEscucha.SelectedItem as DispositivoAudio)?.strNombre ?? "";
        if (config.strIdEscucha == "") strNombre = "Altavoces";   // como la app de verdad, que dice el nombre del aparato
        return (demo.FuncionNivel(), true, "Escuchando " + strNombre);
    }

    private (bool, string) FuncionTextoDemo() =>
        bPausada || !config.bLeerTranscripcion ? (false, "Transcripción desactivada") : (false, "No la veo: activa los subtítulos o abre el panel Transcripción");

    /// <summary>Rellena el panel con datos inventados y, si se ha pedido, hace la captura y se cierra.</summary>
    private void FuncionPrepararDemo()
    {
        Title = "Aviso Teams (demo)";
        if (demo!.dAncho > 0) Width = demo.dAncho;
        if (demo.dAlto > 0) Height = demo.dAlto;
        expOpciones.IsExpanded = demo.bOpciones;
        if (demo.strEstado != "vacio") foreach (Aviso aviso in ModoDemo.FuncionAvisos().AsEnumerable().Reverse()) FuncionApuntarAviso(aviso);
        for (int i = 0; i < 400; i++)
        {
            if (i == 372 && demo.strEstado != "vacio") barNivel.FuncionMarcar();
            barNivel.FuncionAnotar(Math.Sqrt(demo.FuncionNivel()));
        }
        if (demo.strEstado == "sinsonido") dtUltimoSonido = DateTime.Now.AddMinutes(-4);
        if (demo.strEstado == "error") dtUltimaEscucha = DateTime.MinValue;
        if (demo.strEstado == "pausa") FuncionPausar();
        if (demo.strEstado == "aviso") Loaded += (_, _) => FuncionAvisar(ModoDemo.FuncionAvisoNuevo().strFrase, "Oído en el audio");
        if (demo.strCaptura == "") return;

        // Fuera de la pantalla y sin quitar el foco a nadie
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Top = -9000;
        ShowActivated = ShowInTaskbar = false;
        iconoBandeja.Visible = false;
        Loaded += async (_, _) =>
        {
            await Task.Delay(1500);
            demo.FuncionCapturar((FrameworkElement)Content);
            FuncionSalir();
        };
    }

    // Se recuerda la respuesta porque el panel lo pregunta varias veces por segundo
    private readonly Dictionary<string, bool> dicConocidas = [];
    private bool FuncionConocida(string strPalabra)
    {
        if (escucha is not { bFuncionando: true }) return true;   // motor aún sin cargar
        if (!dicConocidas.TryGetValue(strPalabra, out bool bConocida))
            dicConocidas[strPalabra] = bConocida = escucha.FuncionConocePalabra(strPalabra);
        return bConocida;
    }

    // ---------- Botones ----------

    private void btnPausa_Click(object sender, RoutedEventArgs e) => FuncionPausar();

    /// <summary>Pausa o reanuda. En pausa no se captura audio ni se lee Teams.</summary>
    private void FuncionPausar()
    {
        bPausada = !bPausada;
        btnPausa.Content = bPausada ? "Reanudar" : "Pausar";
        iconoBandeja.Text = bPausada ? "Aviso Teams: en pausa" : "Aviso Teams: escuchando";
        escucha?.FuncionAplicar(config.bEscucharAudio && !bPausada);
        lector?.FuncionAplicar(config.bLeerTranscripcion && !bPausada);
        if (!bPausada) dtUltimoSonido = dtUltimaEscucha = DateTime.Now;   // la pausa no cuenta como silencio
        FuncionAjustarRitmo();
    }

    private async void btnProbar_Click(object sender, RoutedEventArgs e)
    {
        FuncionAplicarCambios();
        btnProbar.IsEnabled = false;
        await FuncionPitar();
        btnProbar.IsEnabled = true;
    }

    private async void btnDiagnostico_Click(object sender, RoutedEventArgs e)
    {
        if (lector == null) { txtDiagnostico.Text = "En la demo no se lee ninguna ventana."; return; }
        btnDiagnostico.IsEnabled = false;
        try { txtDiagnostico.Text = "Guardado en " + await Task.Run(lector.FuncionGuardarDiagnostico); }
        catch (Exception ex) { txtDiagnostico.Text = "No se pudo guardar: " + ex.Message; }
        btnDiagnostico.IsEnabled = true;
    }

    /// <summary>Al desplegar, se baja lo justo para que se vea entero.</summary>
    private void expOpciones_Expanded(object sender, RoutedEventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => expOpciones.BringIntoView());

    private void btnSalir_Click(object sender, RoutedEventArgs e) => FuncionSalir();

    // ---------- Icono junto al reloj ----------

    private WinForms.NotifyIcon FuncionCrearIconoBandeja()
    {
        WinForms.ContextMenuStrip menu = new();
        menu.Items.Add("Abrir", null, (_, _) => FuncionMostrar());
        menu.Items.Add("Pausar o reanudar", null, (_, _) => FuncionPausar());
        menu.Items.Add("Salir del todo", null, (_, _) => FuncionSalir());
        WinForms.NotifyIcon icono = new()
        {
            Icon = new System.Drawing.Icon(Application.GetResourceStream(new Uri("pack://application:,,,/icono.ico")).Stream),
            Text = "Aviso Teams: escuchando",
            ContextMenuStrip = menu,
            Visible = true
        };
        icono.MouseClick += (_, clic) => { if (clic.Button == WinForms.MouseButtons.Left) FuncionMostrar(); };
        return icono;
    }

    public void FuncionMostrar()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>La X no apaga la app: la deja junto al reloj, que es donde interesa durante la jornada.</summary>
    private void FuncionAlCerrar(object? sender, CancelEventArgs e)
    {
        if (demo != null) { FuncionSalir(); return; }   // la demo sí se cierra con la X
        e.Cancel = true;
        Hide();
        if (bAvisadoBandeja) return;
        bAvisadoBandeja = true;
        iconoBandeja.ShowBalloonTip(4000, "Sigo escuchando", "Estoy junto al reloj. Para apagarme: clic derecho, Salir del todo.", WinForms.ToolTipIcon.Info);
    }

    /// <summary>Cierre de verdad: guarda lo pendiente y quita el icono.</summary>
    private void FuncionSalir()
    {
        if (relojGuardar.IsEnabled) FuncionAplicarCambios();
        iconoBandeja.Dispose();
        Application.Current.Shutdown();
    }
}
