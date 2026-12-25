using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AvisoTeams.Servicios;

namespace AvisoTeams;

/// <summary>
/// Modo de demostración: AvisoTeams.exe --demo
/// Enseña el panel con datos inventados. No captura audio, no lee ventanas de Teams y no guarda la configuración.
/// Opciones: --tema=claro|oscuro|contraste  --estado=atenta|sinsonido|error|pausa|aviso|vacio  --opciones (abre "Más opciones")
///           --ancho=440  --alto=900  --captura=ruta.png (hace la foto a doble tamaño, sin enseñar la ventana, y se cierra)
/// </summary>
public class ModoDemo
{
    public string strTema { get; private set; } = "";
    public string strEstado { get; private set; } = "atenta";
    public string strCaptura { get; private set; } = "";
    public bool bOpciones { get; private set; }
    public double dAncho { get; private set; }
    public double dAlto { get; private set; }

    private readonly Random azar = new(7);   // semilla fija: las capturas salen siempre iguales
    private double dFuerza;
    private int iSilaba, iPausa;
    private int iMedidas;

    /// <summary>Devuelve null si no se ha pedido la demo: entonces la app funciona normal.</summary>
    public static ModoDemo? FuncionLeer(string[] arrArgumentos)
    {
        if (!arrArgumentos.Contains("--demo")) return null;
        ModoDemo demo = new();
        foreach (string strArgumento in arrArgumentos)
        {
            string[] arrPartes = strArgumento.Split('=', 2);
            string strValor = arrPartes.Length > 1 ? arrPartes[1] : "";
            switch (arrPartes[0])
            {
                case "--tema": demo.strTema = strValor; break;
                case "--estado": demo.strEstado = strValor; break;
                case "--captura": demo.strCaptura = Path.GetFullPath(strValor); break;
                case "--opciones": demo.bOpciones = true; break;
                case "--ancho": demo.dAncho = double.TryParse(strValor, out double dAncho) ? dAncho : 0; break;
                case "--alto": demo.dAlto = double.TryParse(strValor, out double dAlto) ? dAlto : 0; break;
            }
        }
        return demo;
    }

    public static List<DispositivoAudio> FuncionDispositivos() =>
    [
        new("", "El de Windows (Altavoces)"),
        new("demo-altavoces", "Altavoces"),
        new("demo-auriculares", "Auriculares"),
        new("demo-largo", "Auriculares inalámbricos con micrófono (manos libres, segundo adaptador USB)")
    ];

    public static List<Aviso> FuncionAvisos() =>
    [
        new() { strHora = "12:06", strOrigen = "Oído en el audio", strFrase = "víctor puedes mirar esto un momento cuando acabes" },
        new() { strHora = "11:31", strOrigen = "Leído en la transcripción", strFrase = "Eso lo sabe Víctor, luego le preguntamos." },
        new() { strHora = "10:48", strOrigen = "Oído en el audio", strFrase = "vale víctor lo dejamos para mañana entonces" },
        new() { strHora = "09:15", strOrigen = "Oído en el audio", strFrase = "buenos días víctor se me oye bien" }
    ];

    public static Aviso FuncionAvisoNuevo() => new()
    {
        strHora = DateTime.Now.ToString("HH:mm"), strOrigen = "Oído en el audio", strFrase = "oye víctor te parece bien si empezamos por aquí"
    };

    /// <summary>Volumen inventado que se parece a gente hablando: sílabas y pausas.</summary>
    public float FuncionNivel()
    {
        iMedidas++;
        if (strEstado is "sinsonido" or "error") return 0;
        if (iPausa > 0) { iPausa--; return (float)(dFuerza *= 0.4); }
        if (iSilaba-- <= 0)
        {
            iSilaba = azar.Next(8, 26);
            iPausa = azar.Next(2, 9);
        }
        dFuerza = 0.05 + azar.NextDouble() * azar.NextDouble() * 0.75;
        return (float)dFuerza;
    }

    /// <summary>Un aviso de ejemplo cada 45 segundos, sin pitido, para ver cómo queda.</summary>
    public bool FuncionTocaAviso() => strEstado == "atenta" && strCaptura == "" && iMedidas % 300 == 0;

    /// <summary>Foto del contenido de la ventana a doble tamaño. Solo pinta esta ventana, nunca la pantalla.</summary>
    public void FuncionCapturar(FrameworkElement elemento)
    {
        RenderTargetBitmap imagen = new((int)(elemento.ActualWidth * 2), (int)(elemento.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        imagen.Render(elemento);
        PngBitmapEncoder codificador = new();
        codificador.Frames.Add(BitmapFrame.Create(imagen));
        Directory.CreateDirectory(Path.GetDirectoryName(strCaptura)!);
        using FileStream archivo = File.Create(strCaptura);
        codificador.Save(archivo);
    }
}
