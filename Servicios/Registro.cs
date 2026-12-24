using System.IO;

namespace AvisoTeams.Servicios;

/// <summary>
/// Apunta en registro.log errores y a qué hora hubo avisos.
/// NUNCA se escribe aquí lo que se dice en la llamada: es información del trabajo.
/// </summary>
public static class Registro
{
    private static readonly object objCandado = new();
    private static readonly string strRuta = Path.Combine(AppContext.BaseDirectory, "registro.log");

    public static void FuncionEscribir(string strTexto)
    {
        lock (objCandado)
        {
            try
            {
                // Si pasa de 1 MB se empieza de nuevo
                if (File.Exists(strRuta) && new FileInfo(strRuta).Length > 1_000_000) File.Delete(strRuta);
                File.AppendAllText(strRuta, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {strTexto}{Environment.NewLine}");
            }
            catch { /* el registro nunca debe parar la app */ }
        }
    }
}
