using System.IO;
using System.Text.Json;

namespace AvisoTeams.Servicios;

/// <summary>Opciones del panel. Se guardan en configuracion.json, junto al programa.</summary>
public class Configuracion
{
    /// <summary>Palabras clave separadas por comas. Con que se oiga una, avisa.</summary>
    public string strPalabras { get; set; } = "Víctor";

    /// <summary>Dispositivo que se escucha. Vacío = el predeterminado de Windows.</summary>
    public string strIdEscucha { get; set; } = "";

    /// <summary>Dispositivo por el que sale el pitido. Vacío = el predeterminado de Windows.</summary>
    public string strIdSalida { get; set; } = "";

    public bool bEscucharAudio { get; set; } = true;
    public bool bLeerTranscripcion { get; set; } = true;

    /// <summary>true = también mira las frases alternativas del motor: se escapa menos, puede fallar algo más.</summary>
    public bool bSensibilidadAlta { get; set; } = true;

    public string strSonido { get; set; } = "Pipipí";
    public int iVolumen { get; set; } = 70;
    public int iRepeticiones { get; set; } = 3;

    /// <summary>Segundos sin volver a avisar (el audio y la transcripción dicen lo mismo con retraso).</summary>
    public int iSegundosEspera { get; set; } = 8;

    /// <summary>Si el dispositivo está muy bajo o silenciado, lo sube mientras suena el pitido y luego lo deja igual.</summary>
    public bool bSubirVolumen { get; set; } = false;

    /// <summary>Procesos cuyas ventanas se leen para buscar la transcripción.</summary>
    public string[] arrProcesosTeams { get; set; } = ["ms-teams", "Teams"];

    private static readonly string strRuta = Path.Combine(AppContext.BaseDirectory, "configuracion.json");
    private static readonly JsonSerializerOptions opciones = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Lee la configuración. Si no existe o está rota, usa los valores por defecto.</summary>
    public static Configuracion FuncionCargar()
    {
        try
        {
            if (File.Exists(strRuta))
                return JsonSerializer.Deserialize<Configuracion>(File.ReadAllText(strRuta)) ?? new();
        }
        catch (Exception ex) { Registro.FuncionEscribir("No se pudo leer la configuración: " + ex.Message); }
        return new();
    }

    public void FuncionGuardar()
    {
        try { File.WriteAllText(strRuta, JsonSerializer.Serialize(this, opciones)); }
        catch (Exception ex) { Registro.FuncionEscribir("No se pudo guardar la configuración: " + ex.Message); }
    }
}
