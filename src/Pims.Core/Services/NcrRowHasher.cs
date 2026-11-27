using System.Security.Cryptography;
using System.Text;
using Pims.Core.Models;

namespace Pims.Core.Services;

/// <summary>
/// Produces a deterministic SHA-256 hash of columns A-M for optimistic concurrency and conflict detection.
/// </summary>
public static class NcrRowHasher
{
    public static string ComputeHash(NcrItem item)
    {
        var canonical = string.Join('\u001F',
            NormalizeText(item.ItemNo),
            item.Date?.ToString("yyyy-MM-dd") ?? string.Empty,
            NormalizeText(item.Category),
            NormalizeText(item.Type),
            NormalizeText(item.Responsible),
            NormalizeText(item.Priority),
            NormalizeText(item.Section),
            NormalizeMultiline(item.Details),
            NormalizeMultiline(item.ChangesMade),
            NormalizeText(item.ToBeActionedBy),
            NormalizeText(item.WitnessedStatus),
            item.CompletedDate?.ToString("yyyy-MM-dd") ?? string.Empty,
            SignedInitialsParser.Normalize(item.Signed));

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(bytes);
    }

    public static IReadOnlyList<string> GetDifferingFields(NcrItem a, NcrItem b)
    {
        var diffs = new List<string>();
        if (!Eq(a.ItemNo, b.ItemNo)) diffs.Add("Item No.");
        if (a.Date != b.Date) diffs.Add("Date");
        if (!Eq(a.Category, b.Category)) diffs.Add("Category");
        if (!Eq(a.Type, b.Type)) diffs.Add("Type");
        if (!Eq(a.Responsible, b.Responsible)) diffs.Add("Responsible");
        if (!Eq(a.Priority, b.Priority)) diffs.Add("Priority");
        if (!Eq(a.Section, b.Section)) diffs.Add("Section");
        if (!EqMulti(a.Details, b.Details)) diffs.Add("NC / CR Details");
        if (!EqMulti(a.ChangesMade, b.ChangesMade)) diffs.Add("Changes Made");
        if (!Eq(a.ToBeActionedBy, b.ToBeActionedBy)) diffs.Add("To be Actioned By");
        if (!Eq(a.WitnessedStatus, b.WitnessedStatus)) diffs.Add("Witnessed Status");
        if (a.CompletedDate != b.CompletedDate) diffs.Add("Completed Date");
        if (!string.Equals(SignedInitialsParser.Normalize(a.Signed), SignedInitialsParser.Normalize(b.Signed), StringComparison.Ordinal))
        {
            diffs.Add("Signed");
        }

        return diffs;
    }

    private static bool Eq(string? x, string? y) =>
        string.Equals(NormalizeText(x), NormalizeText(y), StringComparison.Ordinal);

    private static bool EqMulti(string? x, string? y) =>
        string.Equals(NormalizeMultiline(x), NormalizeMultiline(y), StringComparison.Ordinal);

    private static string NormalizeText(string? value) => (value ?? string.Empty).Trim();

    private static string NormalizeMultiline(string? value) =>
        (value ?? string.Empty)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal)
            .Trim();
}
