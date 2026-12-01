using System.Globalization;
using System.Text;

namespace GraphOrleons.Api;

public static class GrainKeyCodec
{
    public static string Encode(string tenant, string child)
    {
        // Preserve existing Orleans component state when the legacy key is unambiguous.
        if (!tenant.Contains(':', StringComparison.Ordinal))
            return $"{tenant}:{child}";

        var encodedTenant = EncodePart(tenant);
        var encodedChild = EncodePart(child);
        return $"{encodedTenant.Length.ToString("X8", CultureInfo.InvariantCulture)}{encodedTenant}{encodedChild}";
    }

    public static (string Tenant, string Child) Decode(string key)
    {
        var separator = key.IndexOf(':', StringComparison.Ordinal);
        if (separator >= 0)
            return (key[..separator], key[(separator + 1)..]);

        var tenantLength = int.Parse(key.AsSpan(0, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var tenant = DecodePart(key.Substring(8, tenantLength));
        var child = DecodePart(key[(8 + tenantLength)..]);
        return (tenant, child);
    }

    private static string EncodePart(string value) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(value)).Replace('+', '-').Replace('/', '_');

    private static string DecodePart(string value) =>
        Encoding.UTF8.GetString(Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/')));
}
