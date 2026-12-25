using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AvisoTeams.Controles;

/// <summary>
/// La señal: una barrita por cada medida de volumen, la más nueva a la derecha. Donde te han llamado queda una marca.
/// Hereda de ProgressBar para que un lector de pantalla siga leyendo el volumen que llega.
/// Solo se dibuja cuando se le apunta una medida: no hay ninguna animación por debajo.
/// </summary>
public class SenalSonido : ProgressBar
{
    private const int iMaximo = 420;        // medidas que se recuerdan (de sobra para una ventana ancha)
    private const double dPaso = 6;         // distancia entre barras
    private const double dGrosor = 3;
    private const float fSinDatos = -1;     // hueco sin medir: no se dibuja, para no confundirlo con silencio
    private readonly float[] arrNiveles = new float[iMaximo];
    private readonly bool[] arrMarcas = new bool[iMaximo];
    private int iSiguiente;                 // se escribe en círculo: aquí va la próxima medida
    private bool bMarcarSiguiente;

    public static readonly DependencyProperty TrazoProperty = FuncionRegistrar(nameof(Trazo), typeof(Brush), null);
    public static readonly DependencyProperty MarcaProperty = FuncionRegistrar(nameof(Marca), typeof(Brush), null);
    public static readonly DependencyProperty BordeMarcaProperty = FuncionRegistrar(nameof(BordeMarca), typeof(Brush), null);
    public static readonly DependencyProperty VivaProperty = FuncionRegistrar(nameof(Viva), typeof(bool), true);

    /// <summary>Color de las barras.</summary>
    public Brush? Trazo { get => (Brush?)GetValue(TrazoProperty); set => SetValue(TrazoProperty, value); }
    /// <summary>Color de la señal de "aquí te han llamado".</summary>
    public Brush? Marca { get => (Brush?)GetValue(MarcaProperty); set => SetValue(MarcaProperty, value); }
    public Brush? BordeMarca { get => (Brush?)GetValue(BordeMarcaProperty); set => SetValue(BordeMarcaProperty, value); }
    /// <summary>false = no se está escuchando: en vez de barras sale una línea cortada.</summary>
    public bool Viva { get => (bool)GetValue(VivaProperty); set => SetValue(VivaProperty, value); }

    private static DependencyProperty FuncionRegistrar(string strNombre, Type tipo, object? objDefecto) =>
        DependencyProperty.Register(strNombre, tipo, typeof(SenalSonido),
            new FrameworkPropertyMetadata(objDefecto, FrameworkPropertyMetadataOptions.AffectsRender));

    public SenalSonido()
    {
        Template = null;   // se pinta entera en OnRender
        Array.Fill(arrNiveles, fSinDatos);
    }

    /// <summary>Añade una medida de 0 a 1 y vuelve a dibujar.</summary>
    public void FuncionAnotar(double dNivel)
    {
        Value = dNivel;
        arrNiveles[iSiguiente] = (float)Math.Clamp(dNivel, 0, 1);
        arrMarcas[iSiguiente] = bMarcarSiguiente;
        bMarcarSiguiente = false;
        iSiguiente = (iSiguiente + 1) % iMaximo;
        InvalidateVisual();
    }

    /// <summary>La próxima barra llevará la marca de aviso.</summary>
    public void FuncionMarcar() => bMarcarSiguiente = true;

    /// <summary>Borra lo dibujado (al pausar, para no enseñar sonido viejo como si fuera de ahora).</summary>
    public void FuncionLimpiar()
    {
        Array.Fill(arrNiveles, fSinDatos);
        Array.Clear(arrMarcas);
        Value = 0;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double dAncho = ActualWidth, dAlto = ActualHeight, dMedio = Math.Round(dAlto / 2);
        if (dAncho < dPaso || dAlto < 4 || Trazo == null) return;

        if (!Viva)
        {
            for (double dX = 0; dX < dAncho; dX += 16) dc.DrawRectangle(Trazo, null, new Rect(dX, dMedio - 1, 9, 2));
            return;
        }

        // Todas las barras van en un solo dibujo: gasta mucho menos que pintarlas de una en una
        StreamGeometry barras = new();
        List<double> listaMarcas = [];
        int iBarras = Math.Min(iMaximo, (int)(dAncho / dPaso) + 1);
        using (StreamGeometryContext trazo = barras.Open())
            for (int i = 0; i < iBarras; i++)
            {
                int iPos = (iSiguiente - 1 - i + iMaximo * 2) % iMaximo;
                if (arrNiveles[iPos] < 0) continue;
                double dX = dAncho - (i + 1) * dPaso + dGrosor / 2;
                if (arrMarcas[iPos]) { listaMarcas.Add(dX); continue; }
                // El lápiz tiene las puntas redondas: la línea se acorta para que el total sea el buscado
                double dMitad = Math.Max(0.05, (arrNiveles[iPos] * (dAlto - 4) - dGrosor) / 2);
                trazo.BeginFigure(new Point(dX, dMedio - dMitad), false, false);
                trazo.LineTo(new Point(dX, dMedio + dMitad), true, false);
            }
        barras.Freeze();
        dc.DrawGeometry(null, new Pen(Trazo, dGrosor) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, barras);
        foreach (double dX in listaMarcas)
            dc.DrawRoundedRectangle(Marca, new Pen(BordeMarca, 1.5), new Rect(dX - 4.5, 1, 9, dAlto - 2), 3, 3);
    }
}
