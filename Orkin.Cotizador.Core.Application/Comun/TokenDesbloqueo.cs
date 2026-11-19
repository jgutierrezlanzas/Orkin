using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Orkin.Cotizador.Core.Application.Comun;

/// <summary>
/// Política compartida de los tokens de desbloqueo de plantillas y requisas: seis dígitos,
/// diez minutos de vigencia y cinco intentos como máximo. El texto claro se entrega una sola
/// vez al usuario; en la base solo queda su SHA-256.
/// </summary>
public static class TokenDesbloqueo
{
    public static readonly TimeSpan Vigencia = TimeSpan.FromMinutes(10);

    public const int MaxIntentos = 5;

    /// <summary>000000..999999, con ceros a la izquierda y sin el sesgo de <c>Random.Next</c>.</summary>
    public static string Generar() => RandomNumberGenerator.GetInt32(0, 1_000_000)
        .ToString("D6", CultureInfo.InvariantCulture);

    public static string Huella(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Comparación de tiempo constante sobre la huella del token escrito por el usuario.</summary>
    public static bool Coincide(string token, string huella)
        => CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(Huella(token.Trim())), Encoding.UTF8.GetBytes(huella));
}
