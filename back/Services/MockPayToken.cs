using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ERental.Services;

public static class MockPayToken
{
    private const string PayloadSeparator = "\n";

    public static string Sign(IConfiguration configuration, string orderNo, decimal amount, string payType)
    {
        var secret = configuration["Jwt:Key"];
        if (string.IsNullOrWhiteSpace(secret) || secret.Length < 16) return string.Empty;

        var payload = string.Concat(
            orderNo, PayloadSeparator,
            amount.ToString("0.00", CultureInfo.InvariantCulture), PayloadSeparator,
            payType);
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }

    public static bool Validate(IConfiguration configuration, string orderNo, decimal amount, string payType, string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return false;
        var expected = Sign(configuration, orderNo, amount, payType);
        if (expected.Length == 0 || token.Length != expected.Length) return false;

        try
        {
            return CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(token),
                Convert.FromHexString(expected));
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
