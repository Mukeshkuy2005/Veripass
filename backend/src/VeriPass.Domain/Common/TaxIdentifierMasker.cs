namespace VeriPass.Domain.Common;

/// <summary>
/// Shared helper to mask sensitive statutory tax identifiers (such as PAN and GSTIN)
/// for buyer-facing discovery responses while preserving safe handling across
/// null, empty, and non-standard input lengths.
/// </summary>
public static class TaxIdentifierMasker
{
    public static string? MaskPan(string? pan)
    {
        if (string.IsNullOrWhiteSpace(pan))
        {
            return pan;
        }

        var trimmed = pan.Trim();
        if (trimmed.Length <= 4)
        {
            return new string('*', trimmed.Length);
        }

        if (trimmed.Length <= 6)
        {
            return $"{trimmed[0]}{new string('*', trimmed.Length - 2)}{trimmed[^1]}";
        }

        return $"{trimmed[..2]}{new string('*', trimmed.Length - 4)}{trimmed[^2..]}";
    }

    public static string? MaskGstin(string? gstin)
    {
        if (string.IsNullOrWhiteSpace(gstin))
        {
            return gstin;
        }

        var trimmed = gstin.Trim();
        if (trimmed.Length < 6)
        {
            return MaskPan(trimmed);
        }

        return $"{trimmed[..3]}****{trimmed[^2..]}";
    }
}
