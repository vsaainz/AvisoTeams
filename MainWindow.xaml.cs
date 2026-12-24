using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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
    private readonly Configuracion config = Configuracion.FuncionCargar();
    private readonly EscuchaAudio escucha;
    private readonly LectorTranscripcion lector;
    private readonly WinForms.NotifyIcon iconoBandeja;
    private readonly ObservableCollection<Aviso> listaAvisos = [];
    // relojPanel refresca el estado; relojGuardar espera a que se deje de tocar para guardar
    private readonly DispatcherTimer relojPanel = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly DispatcherTimer relojGuardar = new() { Interval = TimeSpan.FromMilliseconds(700) };

    private bool bCargando = true;      // mientras se rellena el panel no se guarda nada
    private bool bPausada;
    private bool bAvisadoBandeja;
    private DateTime dtUltimoAviso = DateTime.MinValue;
    private DateTime dtUltimoSonido = DateTime.Now;
    private Aviso? avisoAudio;          // último aviso por audio, para completar su frase

    private static readonly int[] arrEsperas = [3, 5, 8, 15, 30, 60];

    public MainWindow()
    {
        InitializeComponent();
        FuncionRellenarPanel();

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

        iconoBandeja = FuncionCrearIconoBandeja();
        relojPanel.Tick += (_, _) => FuncionPintarEstado();
        relojPanel.Start();
        relojGuardar.Tick += (_, _) => { relojGuardar.Stop(); FuncionAplicarCambios(); };
        Closing += FuncionAlCerrar;
        bCargando = false;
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
        Registro.FuncionEscribir("AVISO - " + strOrigen);   // sin la frase, a propósito

        Aviso aviso = new() { strHora = DateTime.Now.ToString("HH:mm"), strOrigen = strOrigen, strFrase = strFrase };
        if (strOrigen.Contains("audio")) avisoAudio = aviso;
        listaAvisos.Insert(0, aviso);
        while (listaAvisos.Count > 15) listaAvisos.RemoveAt(15);
        txtSinAvisos.Visibility = Visibility.Collapsed;
        await FuncionPitar();
    }

    /// <summary>Hace sonar el pitido y, si el dispositivo falla, lo dice en el panel.</summary>
    private async Task FuncionPitar()
    {
        try
        {
            await Pitido.FuncionSonar(config);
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
        lstAvisos.ItemsSource = listaAvisos;
        FuncionRellenarDispositivos();
    }

    /// <summary>Rellena los dos desplegables. Se repite al abrirlos, por si se han enchufado unos cascos.</summary>
    private void FuncionRellenarDispositivos()
    {
        bool bAntes = bCargando;
        bCargando = true;
        List<DispositivoAudio> listaDispositivos = Dispositivos.FuncionListar();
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
    private void txtPalabras_TextChanged(object sender, TextChangedEventArgs e) => FuncionProgramarGuardado();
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
        config.FuncionGuardar();
        // Solo se reinicia la escucha si ha cambiado algo suyo (mover el volumen del pitido no la corta)
        if (FuncionHuella() == strAntes) return;
        escucha.FuncionAplicar(config.bEscucharAudio && !bPausada);
        lector.FuncionAplicar(config.bLeerTranscripcion && !bPausada);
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

    /// <summary>Refresca estado, barrita de volumen y mensajes.</summary>
    private void FuncionPintarEstado()
    {
        if (escucha.fNivel > 0.0005f) dtUltimoSonido = DateTime.Now;
        // Raíz: así se ve moverse la barra aunque Teams esté muy bajito
        barNivel.Value = Math.Sqrt(escucha.fNivel);

        TimeSpan tsSilencio = DateTime.Now - dtUltimoSonido;
        txtAudio.Text = escucha.bFuncionando && tsSilencio.TotalSeconds > 30
            ? $"Sin sonido desde hace {(tsSilencio.TotalMinutes < 1 ? "medio minuto" : (int)tsSilencio.TotalMinutes + " min")}. Si estás en llamada, revisa que Teams suene por aquí y no esté a cero en el mezclador."
            : escucha.strEstado;
        txtTranscripcion.Text = lector.strEstado;

        string[] arrPalabras = new DetectorPalabra(config.strPalabras).arrPalabras;
        string? strDesconocida = arrPalabras.FirstOrDefault(strP => !FuncionConocida(strP));
        txtAyudaPalabras.Text = strDesconocida != null
            ? $"El motor de voz no conoce «{strDesconocida}»: en el audio no la oirá, solo en la transcripción. Añade cómo suena con palabras corrientes."
            : "Puedes poner varias separadas por comas: Víctor, soporte, incidencia.";

        bool bAlgo = escucha.bFuncionando || lector.bFuncionando;
        bool bFalta = arrPalabras.Length == 0;
        bool bAvisando = (DateTime.Now - dtUltimoAviso).TotalSeconds < 4;
        txtEstado.Text = bPausada ? "En pausa" : bFalta ? "Escribe una palabra" : bAvisando ? "¡Te han llamado!" :
            bAlgo ? "Atento a «" + string.Join("», «", arrPalabras) + "»" : "No estoy escuchando";
        txtDetalle.Text = bPausada ? "No sonará nada hasta que lo reanudes" : bAvisando ? listaAvisos.FirstOrDefault()?.strFrase ?? "" :
            escucha.bFuncionando && lector.bFuncionando ? "Audio y transcripción" :
            escucha.bFuncionando ? "Solo audio" : lector.bFuncionando ? "Solo transcripción" : escucha.strEstado;
        brdEstado.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(
            bPausada ? "#5F6B7A" : bAvisando ? "#C2410C" : bAlgo && !bFalta ? "#2E7D4F" : "#B3261E"));
    }

    // Se recuerda la respuesta porque el panel lo pregunta varias veces por segundo
    private readonly Dictionary<string, bool> dicConocidas = [];
    private bool FuncionConocida(string strPalabra)
    {
        if (!escucha.bFuncionando) return true;   // motor aún sin cargar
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
        escucha.FuncionAplicar(config.bEscucharAudio && !bPausada);
        lector.FuncionAplicar(config.bLeerTranscripcion && !bPausada);
        FuncionPintarEstado();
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
        btnDiagnostico.IsEnabled = false;
        try { txtDiagnostico.Text = "Guardado en " + await Task.Run(lector.FuncionGuardarDiagnostico); }
        catch (Exception ex) { txtDiagnostico.Text = "No se pudo guardar: " + ex.Message; }
        btnDiagnostico.IsEnabled = true;
    }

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
