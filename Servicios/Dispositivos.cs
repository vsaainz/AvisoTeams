using NAudio.CoreAudioApi;

namespace AvisoTeams.Servicios;

/// <summary>Un altavoz o casco para los desplegables del panel.</summary>
public record DispositivoAudio(string strId, string strNombre)
{
    public override string ToString() => strNombre;
}

public static class Dispositivos
{
    /// <summary>Lista de salidas de audio conectadas, con la predeterminada de Windows la primera.</summary>
    public static List<DispositivoAudio> FuncionListar()
    {
        List<DispositivoAudio> listaDispositivos = [];
        using MMDeviceEnumerator enumerador = new();
        string strPredeterminado = "ninguno";
        try
        {
            using MMDevice dispositivo = enumerador.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            strPredeterminado = dispositivo.FriendlyName;
        }
        catch { /* sin ningún altavoz conectado */ }
        listaDispositivos.Add(new("", $"El de Windows ({strPredeterminado})"));

        foreach (MMDevice dispositivo in enumerador.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            using (dispositivo)
                listaDispositivos.Add(new(dispositivo.ID, dispositivo.FriendlyName));
        return listaDispositivos;
    }

    /// <summary>Abre un dispositivo por su Id. Con el Id vacío, el predeterminado de Windows.</summary>
    public static MMDevice FuncionAbrir(string strId)
    {
        using MMDeviceEnumerator enumerador = new();
        if (strId == "") return enumerador.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        MMDevice dispositivo = enumerador.GetDevice(strId);
        if (dispositivo.State != DeviceState.Active) throw new InvalidOperationException("el dispositivo elegido no está conectado");
        return dispositivo;
    }
}
