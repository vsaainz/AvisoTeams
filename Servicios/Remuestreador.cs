namespace AvisoTeams.Servicios;

/// <summary>
/// Pasa el audio del altavoz (48.000 o 44.100 muestras/s) a las 16.000 que necesita el motor de voz.
/// Filtra los agudos antes de reducir, y guarda el final de cada trozo para que no haya saltos entre trozos.
/// </summary>
public class Remuestreador
{
    private const int iFases = 128;          // precisión entre muestra y muestra
    private readonly int iMitad;             // muestras que se miran a cada lado
    private readonly float[][] arrFiltro;    // filtro ya calculado para cada fase
    private readonly double dPaso;
    private readonly List<float> listaPendientes = [];
    private double dPosicion;                // por dónde va, dentro de listaPendientes (con decimales)

    public Remuestreador(int iFrecuenciaEntrada)
    {
        dPaso = iFrecuenciaEntrada / 16000.0;
        // Cuanto más hay que reducir, más muestras vecinas hacen falta
        iMitad = (int)Math.Ceiling(12 * Math.Max(1, dPaso));
        dPosicion = iMitad;
        // Se corta un poco antes del límite, para que los agudos no se cuelen como ruido
        double dCorte = Math.Min(1, 0.92 / dPaso);
        arrFiltro = new float[iFases + 1][];
        for (int iFase = 0; iFase <= iFases; iFase++)
        {
            float[] arrCoeficientes = new float[iMitad * 2];
            double dSuma = 0;
            for (int i = 0; i < arrCoeficientes.Length; i++)
            {
                double dX = i - iMitad + 1 - (double)iFase / iFases;
                // Filtro clásico "sinc con ventana de Hann"
                double dSinc = dX == 0 ? 1 : Math.Sin(Math.PI * dX * dCorte) / (Math.PI * dX * dCorte);
                double dVentana = 0.5 + 0.5 * Math.Cos(Math.PI * Math.Clamp(dX / iMitad, -1, 1));
                arrCoeficientes[i] = (float)(dSinc * dVentana);
                dSuma += arrCoeficientes[i];
            }
            // Que la suma sea 1: así no cambia el volumen
            for (int i = 0; i < arrCoeficientes.Length; i++) arrCoeficientes[i] /= (float)dSuma;
            arrFiltro[iFase] = arrCoeficientes;
        }
    }

    /// <summary>Convierte un trozo. Lo que falte por usar se queda guardado para el siguiente.</summary>
    public float[] FuncionConvertir(float[] arrEntrada)
    {
        listaPendientes.AddRange(arrEntrada);
        List<float> listaSalida = new((int)(arrEntrada.Length / dPaso) + 2);
        while ((int)dPosicion + iMitad < listaPendientes.Count)
        {
            int iBase = (int)dPosicion;
            float[] arrCoeficientes = arrFiltro[(int)Math.Round((dPosicion - iBase) * iFases)];
            float fSuma = 0;
            for (int i = 0; i < arrCoeficientes.Length; i++) fSuma += listaPendientes[iBase - iMitad + 1 + i] * arrCoeficientes[i];
            listaSalida.Add(fSuma);
            dPosicion += dPaso;
        }
        // Se tiran las muestras que ya no va a necesitar nadie
        int iSobran = Math.Max(0, (int)dPosicion - iMitad);
        listaPendientes.RemoveRange(0, Math.Min(iSobran, listaPendientes.Count));
        dPosicion -= iSobran;
        return listaSalida.ToArray();
    }
}
