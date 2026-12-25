using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace AvisoTeams.Controles;

/// <summary>Una frase con tu palabra pasada con rotulador, para encontrarla sin leerla entera.</summary>
public class TextoSubrayado : TextBlock
{
    public static readonly DependencyProperty FraseProperty = DependencyProperty.Register(nameof(Frase), typeof(string),
        typeof(TextoSubrayado), new PropertyMetadata("", (objeto, _) => ((TextoSubrayado)objeto).FuncionMontar()));
    public static readonly DependencyProperty PalabrasProperty = DependencyProperty.Register(nameof(Palabras), typeof(string),
        typeof(TextoSubrayado), new PropertyMetadata("", (objeto, _) => ((TextoSubrayado)objeto).FuncionMontar()));

    public string Frase { get => (string)GetValue(FraseProperty); set => SetValue(FraseProperty, value); }
    /// <summary>Las palabras clave, separadas por comas, tal como se escriben en el panel.</summary>
    public string Palabras { get => (string)GetValue(PalabrasProperty); set => SetValue(PalabrasProperty, value); }
    /// <summary>Colores del rotulador. En la cabecera amarilla se usan al revés para que se siga viendo.</summary>
    public string ClaveFondo { get; set; } = "Marca";
    public string ClaveTexto { get; set; } = "SobreMarca";

    private void FuncionMontar()
    {
        Inlines.Clear();
        string strFrase = Frase ?? "";
        string[] arrPalabras = (Palabras ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        int iPos = 0;
        if (arrPalabras.Length > 0)
        {
            Regex rxPalabras = new(@"\b(" + string.Join("|", arrPalabras.Select(strP => Regex.Escape(FuncionSinTildes(strP)))) + @")\b");
            foreach (Match hallada in rxPalabras.Matches(FuncionSinTildes(strFrase)))
            {
                Inlines.Add(new Run(strFrase[iPos..hallada.Index]));
                Run marcada = new(strFrase.Substring(hallada.Index, hallada.Length)) { FontWeight = FontWeights.Bold };
                marcada.SetResourceReference(TextElement.BackgroundProperty, ClaveFondo);
                marcada.SetResourceReference(TextElement.ForegroundProperty, ClaveTexto);
                Inlines.Add(marcada);
                iPos = hallada.Index + hallada.Length;
            }
        }
        Inlines.Add(new Run(strFrase[iPos..]));
    }

    /// <summary>Minúsculas y sin tildes, letra por letra, para que las posiciones sigan valiendo en la frase original.</summary>
    private static string FuncionSinTildes(string strTexto)
    {
        StringBuilder sbLimpio = new(strTexto.Length);
        foreach (char cLetra in strTexto)
            sbLimpio.Append(char.IsSurrogate(cLetra) ? cLetra : char.ToLower(cLetra.ToString().Normalize(NormalizationForm.FormD)[0], CultureInfo.InvariantCulture));
        return sbLimpio.ToString();
    }
}
