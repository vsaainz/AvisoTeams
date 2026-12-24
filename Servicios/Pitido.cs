using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace AvisoTeams.Servicios;

/// <summary>Fabrica los pitidos y los hace sonar por el dispositivo elegido.</summary>
public static class Pitido
{
    private const int iFrecuencia = 48000;
    private static int iSonando;   // 1 mientras suena, para no pisar un aviso con otro

    /// <summary>Nombres que salen en el desplegable.</summary>
    public static readonly string[] arrSonidos = ["Pipipí", "Pitido grave", "Campana", "Alarma", "Dos tonos"];

    /// <summary>Hace sonar el aviso. Lanza excepción si el dispositivo no funciona.</summary>
    public static async Task FuncionSonar(Configuracion config)
    {
        if (Interlocked.Exchange(ref iSonando, 1) == 1) return;
        // Copia de los valores, por si se cambia el panel mientras suena
        string strId = config.strIdSalida, strSonido = config.strSonido;
        float fVolumen = config.iVolumen / 100f;
        int iVeces = config.iRepeticiones;
        bool bSubir = config.bSubirVolumen;
        try { await Task.Run(() => FuncionReproducir(strId, FuncionCrear(strSonido, iVeces, fVolumen), bSubir)); }
        finally { Interlocked.Exchange(ref iSonando, 0); }
    }

    private static void FuncionReproducir(string strId, float[] arrAudio, bool bSubir)
    {
        using MMDevice dispositivo = Dispositivos.FuncionAbrir(strId);
        AudioEndpointVolume volumen = dispositivo.AudioEndpointVolume;
        float fAntes = volumen.MasterVolumeLevelScalar;
        bool bSilencioAntes = volumen.Mute;
        bool bCambiado = bSubir && (bSilencioAntes || fAntes < 0.5f);
        try
        {
            if (bCambiado)
            {
                volumen.Mute = false;
                if (fAntes < 0.5f) volumen.MasterVolumeLevelScalar = 0.5f;
            }
            byte[] arrBytes = new byte[arrAudio.Length * 4];
            Buffer.BlockCopy(arrAudio, 0, arrBytes, 0, arrBytes.Length);
            using RawSourceWaveStream fuente = new(arrBytes, 0, arrBytes.Length, WaveFormat.CreateIeeeFloatWaveFormat(iFrecuencia, 1));
            using WasapiOut salida = new(dispositivo, AudioClientShareMode.Shared, true, 100);
            using ManualResetEventSlim eventoFin = new();
            Exception? error = null;
            salida.PlaybackStopped += (_, fin) => { error = fin.Exception; eventoFin.Set(); };
            salida.Init(new MonoToStereoSampleProvider(fuente.ToSampleProvider()));
            salida.Play();
            eventoFin.Wait(TimeSpan.FromSeconds(20));
            if (error != null) throw error;
        }
        finally
        {
            if (bCambiado)
            {
                volumen.MasterVolumeLevelScalar = fAntes;
                volumen.Mute = bSilencioAntes;
            }
        }
    }

    /// <summary>Crea el sonido completo: el pitido repetido con una pausa entre medias.</summary>
    private static float[] FuncionCrear(string strSonido, int iVeces, float fVolumen)
    {
        // Cada nota: frecuencia (0 = silencio), segundos y si se apaga poco a poco como una campana
        (double dHz, double dSegundos, bool bCampana)[] arrNotas = strSonido switch
        {
            "Pitido grave" => [(520, 0.28, false), (0, 0.22, false)],
            "Campana" => [(1175, 0.75, true)],
            "Alarma" => [(1900, 0.09, false), (1300, 0.09, false), (1900, 0.09, false), (1300, 0.09, false), (0, 0.2, false)],
            "Dos tonos" => [(880, 0.16, false), (1320, 0.22, false), (0, 0.25, false)],
            // Pipipí: tres pitidos cortos y una pausa
            _ => [(2000, 0.08, false), (0, 0.05, false), (2000, 0.08, false), (0, 0.05, false), (2000, 0.08, false), (0, 0.35, false)]
        };

        List<float> listaAudio = [];
        for (int iVez = 0; iVez < iVeces; iVez++)
            foreach ((double dHz, double dSegundos, bool bCampana) in arrNotas)
            {
                int iTotal = (int)(dSegundos * iFrecuencia);
                for (int i = 0; i < iTotal; i++)
                {
                    double dT = (double)i / iFrecuencia;
                    if (dHz == 0) { listaAudio.Add(0); continue; }
                    double dOnda = 0.8 * Math.Sin(2 * Math.PI * dHz * dT) + 0.2 * Math.Sin(2 * Math.PI * dHz * (bCampana ? 2.76 : 2) * dT);
                    // Entrada y salida suaves de 5 ms para que no haga "clic"
                    double dSuave = Math.Min(1, Math.Min(i, iTotal - i) / (0.005 * iFrecuencia));
                    if (bCampana) dSuave *= Math.Exp(-5 * dT);
                    listaAudio.Add((float)(dOnda * dSuave * fVolumen * 0.9));
                }
            }
        // Un poco de silencio al principio y al final: hay cascos inalámbricos que se comen el arranque
        return [.. new float[iFrecuencia / 10], .. listaAudio, .. new float[iFrecuencia / 5]];
    }
}
