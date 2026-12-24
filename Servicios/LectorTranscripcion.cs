using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace AvisoTeams.Servicios;

/// <summary>
/// Lee los subtítulos en directo o el panel de Transcripción de la ventana de Teams, igual que un lector
/// de pantalla para ciegos (UI Automation). No toca Teams ni usa la cuenta: solo mira lo que ya está en pantalla.
/// </summary>
public class LectorTranscripcion
{
    public event Action<string>? AlDetectar;
    public string strEstado { get; private set; } = "Buscando Teams…";
    public bool bFuncionando { get; private set; }

    private readonly Configuracion config;
    public volatile bool bActiva = true;
    private volatile DetectorPalabra detector;

    // Por cada texto de la pantalla, cuántas veces tenía la palabra la última vez que se miró
    private Dictionary<string, int> dicVistos = [];
    // Frases largas ya avisadas: si subes y bajas por la transcripción no vuelven a sonar
    private readonly HashSet<string> setFrases = [];
    // Zonas (subtítulos, transcripción) que ya se conocían: lo que hay al abrirlas es viejo y no avisa
    // Se guarda cuándo se vieron por última vez: los subtítulos desaparecen en los silencios y vuelven.
    private readonly Dictionary<string, DateTime> dicZonas = [];

    // Cómo se llaman esas zonas por dentro (id/clase) o de cara al usuario, en español e inglés
    private static readonly Regex rxIdZona = new(@"caption|transcript|^sub-entry", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex rxNombreZona = new(@"^(subt[ií]tulos|transcripci[oó]n|live captions|captions|(live )?transcript)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex rxAutor = new(@"author|displayname|speaker|timestamp", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public LectorTranscripcion(Configuracion config)
    {
        this.config = config;
        detector = new(config.strPalabras);
        new Thread(FuncionBucle) { IsBackground = true, Name = "Transcripcion" }.Start();
    }

    public void FuncionAplicar(bool bLeer)
    {
        detector = new(config.strPalabras);
        bActiva = bLeer;
    }

    private void FuncionBucle()
    {
        while (true)
        {
            try
            {
                if (!bActiva) { strEstado = "Transcripción desactivada"; bFuncionando = false; }
                else FuncionRevisar();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Normal si se cierra una ventana de Teams justo mientras se lee
                bFuncionando = false;
                strEstado = "No se pudo leer Teams, reintentando…";
                Debug.WriteLine(ex);
            }
            // Con la transcripción a la vista se mira cada segundo; si no, cada 4 para no gastar
            Thread.Sleep(bFuncionando ? 1000 : 4000);
        }
    }

    private void FuncionRevisar()
    {
        List<AutomationElement> listaVentanas = FuncionVentanasTeams();
        if (listaVentanas.Count == 0)
        {
            bFuncionando = false;
            strEstado = "Teams no está abierto";
            return;
        }

        Dictionary<string, int> dicNuevos = [];
        HashSet<string> setZonasNuevas = [];
        string? strAviso = null;
        foreach (AutomationElement ventana in listaVentanas)
        {
            try { FuncionRecorrer(ventana, FuncionIdInterno(ventana), null, dicNuevos, setZonasNuevas, ref strAviso); }
            catch (ElementNotAvailableException) { /* ventana cerrada mientras se leía */ }
        }
        dicVistos = dicNuevos;
        foreach (string strZona in setZonasNuevas) dicZonas[strZona] = DateTime.Now;
        foreach (string strZona in dicZonas.Where(z => (DateTime.Now - z.Value).TotalSeconds > 90).Select(z => z.Key).ToList())
            dicZonas.Remove(strZona);

        bFuncionando = dicZonas.Count > 0;
        strEstado = bFuncionando ? "Leyendo la transcripción de Teams" : "No la veo: activa los subtítulos o abre el panel Transcripción";
        if (strAviso != null) AlDetectar?.Invoke(strAviso);
    }

    /// <summary>Ventanas de Teams, con todo su contenido leído de una sola vez (mucho más rápido).</summary>
    private List<AutomationElement> FuncionVentanasTeams()
    {
        HashSet<int> setProcesos = [];
        foreach (string strNombre in config.arrProcesosTeams)
            foreach (Process proceso in Process.GetProcessesByName(strNombre))
                using (proceso) setProcesos.Add(proceso.Id);
        List<AutomationElement> listaVentanas = [];
        if (setProcesos.Count == 0) return listaVentanas;

        CacheRequest peticion = new() { TreeScope = TreeScope.Subtree, AutomationElementMode = AutomationElementMode.None };
        peticion.Add(AutomationElement.NameProperty);
        peticion.Add(AutomationElement.AutomationIdProperty);
        peticion.Add(AutomationElement.ClassNameProperty);
        peticion.Add(AutomationElement.ControlTypeProperty);
        peticion.Add(AutomationElement.RuntimeIdProperty);

        foreach (AutomationElement ventana in AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition))
        {
            try { if (setProcesos.Contains(ventana.Current.ProcessId)) listaVentanas.Add(ventana.GetUpdatedCache(peticion)); }
            catch (ElementNotAvailableException) { /* se cerró */ }
        }
        return listaVentanas;
    }

    private void FuncionRecorrer(AutomationElement elemento, string strVentana, string? strZona, Dictionary<string, int> dicNuevos,
        HashSet<string> setZonasNuevas, ref string? strAviso)
    {
        ControlType tipo = elemento.Cached.ControlType;
        string strNombre = elemento.Cached.Name ?? "";
        string strClase = elemento.Cached.ClassName ?? "";
        string strIdHtml = elemento.Cached.AutomationId ?? "";

        // ¿Empieza aquí una zona de subtítulos o transcripción? Los botones y menús no cuentan
        if (strZona == null && FuncionEsContenedor(tipo) &&
            (rxIdZona.IsMatch(strIdHtml) || rxIdZona.IsMatch(strClase) || rxNombreZona.IsMatch(strNombre)))
        {
            // La zona es "ventana + tipo", no el elemento: Teams puede crear un elemento nuevo por cada frase
            bool bSubtitulos = Regex.IsMatch(strIdHtml + " " + strClase + " " + strNombre, "caption|subt[ií]tulo", RegexOptions.IgnoreCase);
            strZona = strVentana + (bSubtitulos ? "|subtitulos" : "|transcripcion");
            setZonasNuevas.Add(strZona);
        }

        if (strZona != null && rxAutor.IsMatch(strIdHtml + " " + strClase)) return;   // nombre de quien habla u hora

        // El texto puede venir suelto o, si la entrada solo tiene una frase, en el nombre de la propia entrada sin hijos
        bool bEsTexto = tipo == ControlType.Text || (FuncionEsContenedor(tipo) && elemento.CachedChildren.Count == 0);
        if (strZona != null && bEsTexto && strNombre != "" && !DetectorPalabra.FuncionPareceNombrePersona(strNombre))
        {
            int iVeces = detector.FuncionContar(strNombre);
            if (iVeces > 0)
            {
                string strId = FuncionIdInterno(elemento);
                dicNuevos[strId] = iVeces;
                bool bFraseNueva = strNombre.Length <= 25 || setFrases.Add(DetectorPalabra.FuncionNormalizar(strNombre));
                if (setFrases.Count > 5000) setFrases.Clear();
                if (dicZonas.ContainsKey(strZona) && bFraseNueva && iVeces > dicVistos.GetValueOrDefault(strId))
                    strAviso = strNombre;
            }
        }

        foreach (AutomationElement hijo in elemento.CachedChildren)
            FuncionRecorrer(hijo, strVentana, strZona, dicNuevos, setZonasNuevas, ref strAviso);
    }

    private static bool FuncionEsContenedor(ControlType tipo) =>
        tipo == ControlType.Group || tipo == ControlType.List || tipo == ControlType.ListItem || tipo == ControlType.Pane ||
        tipo == ControlType.Document || tipo == ControlType.Custom || tipo == ControlType.DataGrid || tipo == ControlType.Table;

    private static string FuncionIdInterno(AutomationElement elemento) =>
        elemento.GetCachedPropertyValue(AutomationElement.RuntimeIdProperty) is int[] arrId ? string.Join(".", arrId) : "?";

    // ---------- Diagnóstico ----------

    /// <summary>
    /// Guarda cómo está hecha por dentro la ventana de Teams, SIN los textos (solo cuántas letras tienen).
    /// Sirve para ajustar el lector si Microsoft cambia Teams y deja de encontrar la transcripción.
    /// </summary>
    public string FuncionGuardarDiagnostico()
    {
        StringBuilder sbArbol = new();
        void FuncionPintar(AutomationElement elemento, int iNivel)
        {
            string strNombre = elemento.Cached.Name ?? "";
            string strZona = rxNombreZona.IsMatch(strNombre) ? " [nombre de zona]" : "";
            sbArbol.AppendLine($"{new string(' ', iNivel)}{elemento.Cached.ControlType.ProgrammaticName[12..]} id={elemento.Cached.AutomationId} clase={elemento.Cached.ClassName} letras={strNombre.Length}{strZona}");
            foreach (AutomationElement hijo in elemento.CachedChildren) FuncionPintar(hijo, iNivel + 1);
        }
        foreach (AutomationElement ventana in FuncionVentanasTeams()) FuncionPintar(ventana, 0);
        string strRuta = Path.Combine(AppContext.BaseDirectory, "diagnostico_teams.txt");
        File.WriteAllText(strRuta, sbArbol.ToString());
        return strRuta;
    }
}
