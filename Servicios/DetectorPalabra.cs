using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AvisoTeams.Servicios;

/// <summary>Busca las palabras clave en un texto, sin importar tildes ni mayúsculas y solo como palabra entera.</summary>
public class DetectorPalabra
{
    private static readonly string[] arrSaludos =
        ["oye", "hola", "eh", "ey", "hey", "buenas", "buenos", "gracias", "perdona", "vale", "a", "y", "que", "pues", "bueno", "mira", "si", "no", "adios"];
    private readonly Regex? rxPalabras;
    public string[] arrPalabras { get; }

    public DetectorPalabra(string strPalabras)
    {
        arrPalabras = strPalabras.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string[] arrNormalizadas = arrPalabras.Select(FuncionNormalizar).Where(strP => strP != "").ToArray();
        if (arrNormalizadas.Length > 0)
            rxPalabras = new Regex(@"\b(" + string.Join("|", arrNormalizadas.Select(Regex.Escape)) + @")\b");
    }

    /// <summary>Cuántas veces salen las palabras clave en el texto.</summary>
    public int FuncionContar(string strTexto) =>
        rxPalabras == null || strTexto == "" ? 0 : rxPalabras.Matches(FuncionNormalizar(strTexto)).Count;

    /// <summary>
    /// ¿Es solo el nombre de una persona, como "Víctor García" o "GARCÍA, Víctor"?
    /// En la transcripción aparece el nombre de quien habla, y eso no es que te estén llamando.
    /// </summary>
    public static bool FuncionPareceNombrePersona(string strTexto)
    {
        if (strTexto.IndexOfAny(['.', '?', '!', '¿', '¡', ':']) >= 0) return false;
        string[] arrTrozos = strTexto.Split([' ', ',', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
        // "Oye Víctor" u "Hola Víctor" tienen dos mayúsculas, pero sí que te están llamando
        if (arrTrozos.Length > 0 && arrSaludos.Contains(FuncionNormalizar(arrTrozos[0]))) return false;
        return arrTrozos.Length is >= 2 and <= 6 && arrTrozos.All(strT => char.IsUpper(strT[0]) || strT is "de" or "del" or "la" or "y");
    }

    /// <summary>Minúsculas, sin tildes y con los espacios juntos.</summary>
    public static string FuncionNormalizar(string strTexto)
    {
        StringBuilder sbLimpio = new();
        foreach (char cLetra in strTexto.ToLowerInvariant().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(cLetra) != UnicodeCategory.NonSpacingMark)
                sbLimpio.Append(char.IsWhiteSpace(cLetra) ? ' ' : cLetra);
        return Regex.Replace(sbLimpio.ToString(), " +", " ").Trim();
    }
}
