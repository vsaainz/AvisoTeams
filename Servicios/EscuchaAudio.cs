using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Vosk;

namespace AvisoTeams.Servicios;

/// <summary>
/// Escucha lo que suena por un altavoz o casco (sin micrófono) y lo pasa a texto en este PC con Vosk.
/// No se graba ni se envía nada: cada trozo de audio se usa y se tira.
/// </summary>
public class EscuchaAudio
{
    /// <summary>Han dicho la palabra. El texto es la frase oída hasta ese momento.</summary>
    public event Action<string>? AlDetectar;
    /// <summary>La frase del último aviso ya ha terminado: aquí llega completa.</summary>
    public event Action<string>? AlCompletarFrase;
    /// <summary>Volumen que llega ahora, de 0 a 1 (para la barrita del panel).</summary>
    public float fNivel { get; private set; }
    /// <summary>Qué está pasando, para enseñarlo en el panel.</summary>
    public string strEstado { get; private set; } = "Preparando el motor de voz…";
    public bool bFuncionando { get; private set; }

    // Dos hilos: Windows deja el audio en esta cola y el bucle lo recoge y lo reconoce.
    // Así, si el reconocimiento se retrasa un momento, no se corta la captura.
    private readonly BlockingCollection<float[]> colaAudio = new(500);
    private volatile Configuracion config;
    // Las marcas "volatile" las cambia el panel (otro hilo) y las lee el bucle
    private volatile bool bReabrir = true;
    private volatile bool bActiva = true;
    private Model? modelo;
    private WasapiLoopbackCapture? captura;
    private string strIdAbierto = "";
    private volatile string? strErrorCaptura;

    public EscuchaAudio(Configuracion config)
    {
        this.config = config;
        // Los hilos de fondo de .NET son MTA, que es lo que necesita el audio de Windows
        new Thread(FuncionBucle) { IsBackground = true, Name = "Escucha", Priority = ThreadPriority.AboveNormal }.Start();
    }

    /// <summary>Aplica cambios del panel: se vuelve a abrir el dispositivo con lo nuevo.</summary>
    public void FuncionAplicar(bool bEscuchar)
    {
        bActiva = bEscuchar;
        bReabrir = true;
    }

    // ---------- Vocabulario ----------

    [DllImport("libvosk")] private static extern int vosk_model_find_word(IntPtr ptrModelo, byte[] arrPalabra);

    /// <summary>
    /// ¿Conoce el motor esta palabra? Si no, nunca la va a oír. Se llama a la librería a mano porque
    /// el paquete de C# manda mal las tildes. Devuelve true también si aún no se ha cargado el modelo.
    /// </summary>
    public bool FuncionConocePalabra(string strFrase)
    {
        if (modelo == null) return true;
        IntPtr ptrModelo = ((HandleRef)typeof(Model).GetField("handle",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(modelo)!).Handle;
        bool FuncionExiste(string strP) => vosk_model_find_word(ptrModelo, Encoding.UTF8.GetBytes(strP + "\0")) >= 0;

        foreach (string strPalabra in strFrase.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string strSinTildes = DetectorPalabra.FuncionNormalizar(strPalabra);
            bool bExiste = FuncionExiste(strPalabra) || FuncionExiste(strSinTildes);
            // Si la han escrito sin tilde ("jose"), se prueba con tilde en cada vocal
            for (int i = 0; i < strSinTildes.Length && !bExiste; i++)
            {
                int iVocal = "aeiou".IndexOf(strSinTildes[i]);
                if (iVocal >= 0) bExiste = FuncionExiste(strSinTildes[..i] + "áéíóú"[iVocal] + strSinTildes[(i + 1)..]);
            }
            if (!bExiste) return false;
        }
        return true;
    }

    // ---------- Bucle principal ----------

    private void FuncionBucle()
    {
        try
        {
            Vosk.Vosk.SetLogLevel(-1);
            modelo = new Model(Path.Combine(AppContext.BaseDirectory, "modelo"));
        }
        catch (Exception ex)
        {
            strEstado = "No se pudo cargar el motor de voz";
            Registro.FuncionEscribir("Modelo de voz: " + ex);
            return;
        }

        while (true)
        {
            try { FuncionEscucharHastaCambio(); }
            catch (Exception ex)
            {
                // Casco desenchufado, dispositivo cambiado... se reintenta solo
                if (strEstado != "Sin audio: " + ex.Message) Registro.FuncionEscribir("Escucha: " + ex.Message);
                strEstado = "Sin audio: " + ex.Message;
            }
            FuncionCerrarCaptura();
            if (!bReabrir) Thread.Sleep(2000);
        }
    }

    /// <summary>Abre el dispositivo y procesa el audio hasta que cambie algo o falle.</summary>
    private void FuncionEscucharHastaCambio()
    {
        bReabrir = false;
        if (!bActiva)
        {
            strEstado = "Audio desactivado";
            while (!bReabrir) Thread.Sleep(100);
            return;
        }

        FuncionAbrirCaptura();
        DetectorPalabra detector = new(config.strPalabras);
        using VoskRecognizer reconocedor = new(modelo, 16000f);
        if (config.bSensibilidadAlta) reconocedor.SetMaxAlternatives(5);
        Remuestreador remuestreador = new(captura!.WaveFormat.SampleRate);

        int iAvisadas = 0;            // veces que ya se ha avisado dentro de la frase actual
        int iSilencio = 0;            // trozos seguidos sin voz
        float fPico = 0.05f;          // volumen reciente, para igualar cuando Teams está muy bajo
        DateTime dtRevision = DateTime.Now;

        while (!bReabrir)
        {
            if (strErrorCaptura != null) throw new InvalidOperationException(strErrorCaptura);

            // Si el usuario cambia los altavoces en Windows, se sigue al nuevo
            if (config.strIdEscucha == "" && (DateTime.Now - dtRevision).TotalSeconds > 3)
            {
                dtRevision = DateTime.Now;
                using MMDevice dispositivoActual = Dispositivos.FuncionAbrir("");
                if (dispositivoActual.ID != strIdAbierto) { bReabrir = true; return; }
            }

            // Cuando no suena nada Windows no manda audio: se mete silencio para que el motor cierre la frase
            float[] arrMuestras = colaAudio.TryTake(out float[]? arrTrozo, 200)
                ? remuestreador.FuncionConvertir(arrTrozo)
                : new float[3200];
            if (arrMuestras.Length == 0) continue;

            // El volumen baja poco a poco para que la barrita del panel no parpadee
            float fMaximo = arrMuestras.Max(Math.Abs);
            fNivel = Math.Max(fMaximo, fNivel * 0.8f);
            iSilencio = fMaximo < 0.0004f ? iSilencio + arrMuestras.Length : 0;
            if (iSilencio > 16000 * 3) continue;   // 3 s de silencio: no se gasta procesador

            // Igualar el volumen: sube lo que llega bajito (hasta 60 veces) y no toca lo que llega bien
            fPico = Math.Max(fMaximo, fPico * (1 - arrMuestras.Length / 16000f * 0.25f));
            float fGanancia = Math.Clamp(0.5f / Math.Max(fPico, 0.0001f), 1f, 60f);
            short[] arrPcm = new short[arrMuestras.Length];
            for (int i = 0; i < arrPcm.Length; i++)
                arrPcm[i] = (short)Math.Clamp(arrMuestras[i] * fGanancia * 32767f, -32767f, 32767f);

            // AcceptWaveform devuelve true cuando detecta una pausa: la frase ha terminado
            if (reconocedor.AcceptWaveform(arrPcm, arrPcm.Length))
            {
                // Frase terminada
                string strFrase = FuncionElegirFrase(reconocedor.Result(), detector);
                bool bEsta = detector.FuncionContar(strFrase) > 0;
                if (iAvisadas == 0 && bEsta) AlDetectar?.Invoke(strFrase);
                if (iAvisadas > 0 || bEsta) AlCompletarFrase?.Invoke(strFrase);
                iAvisadas = 0;
            }
            else
            {
                // Frase a medias: así se avisa al momento, sin esperar a que acaben de hablar
                string strParcial = FuncionLeerCampo(reconocedor.PartialResult(), "partial");
                int iVeces = detector.FuncionContar(strParcial);
                if (iVeces > iAvisadas)
                {
                    iAvisadas = iVeces;
                    AlDetectar?.Invoke(strParcial);
                }
            }
        }
    }

    /// <summary>De las frases posibles que da el motor, la primera que tiene la palabra; si no, la más probable.</summary>
    private static string FuncionElegirFrase(string strJson, DetectorPalabra detector)
    {
        using JsonDocument documento = JsonDocument.Parse(strJson);
        if (!documento.RootElement.TryGetProperty("alternatives", out JsonElement alternativas))
            return FuncionLeerCampo(strJson, "text");
        List<string> listaFrases = alternativas.EnumerateArray().Select(e => (e.GetProperty("text").GetString() ?? "").Trim()).ToList();
        return listaFrases.FirstOrDefault(strF => detector.FuncionContar(strF) > 0) ?? listaFrases.FirstOrDefault() ?? "";
    }

    private static string FuncionLeerCampo(string strJson, string strCampo)
    {
        using JsonDocument documento = JsonDocument.Parse(strJson);
        return documento.RootElement.TryGetProperty(strCampo, out JsonElement valor) ? (valor.GetString() ?? "").Trim() : "";
    }

    // ---------- Captura del altavoz ----------

    private void FuncionAbrirCaptura()
    {
        while (colaAudio.TryTake(out _)) { }
        strErrorCaptura = null;
        MMDevice dispositivo = Dispositivos.FuncionAbrir(config.strIdEscucha);
        strIdAbierto = dispositivo.ID;
        captura = new WasapiLoopbackCapture(dispositivo);
        int iCanales = captura.WaveFormat.Channels;
        if (captura.WaveFormat.BitsPerSample != 32) throw new NotSupportedException("formato de audio no compatible");

        captura.DataAvailable += (_, datos) =>
        {
            if (datos.BytesRecorded == 0) return;
            // Se juntan todos los canales en uno
            ReadOnlySpan<float> arrDatos = MemoryMarshal.Cast<byte, float>(datos.Buffer.AsSpan(0, datos.BytesRecorded));
            float[] arrMono = new float[arrDatos.Length / iCanales];
            for (int i = 0; i < arrMono.Length; i++)
            {
                float fSuma = 0;
                for (int iCanal = 0; iCanal < iCanales; iCanal++) fSuma += arrDatos[i * iCanales + iCanal];
                arrMono[i] = fSuma / Math.Min(iCanales, 2);
            }
            colaAudio.TryAdd(arrMono);   // si el PC va ahogado se pierde un trozo, pero nunca se acumula retraso
        };
        captura.RecordingStopped += (_, fin) => { if (fin.Exception != null) strErrorCaptura = "el dispositivo se ha desconectado"; };
        captura.StartRecording();
        bFuncionando = true;
        strEstado = "Escuchando " + dispositivo.FriendlyName;
        Registro.FuncionEscribir("Escuchando " + dispositivo.FriendlyName);
    }

    private void FuncionCerrarCaptura()
    {
        bFuncionando = false;
        fNivel = 0;
        try { captura?.Dispose(); } catch { /* ya estaba cerrado */ }
        captura = null;
    }
}
