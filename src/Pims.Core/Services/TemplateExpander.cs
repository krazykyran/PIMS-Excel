using System.Globalization;
using Pims.Core.Models;

namespace Pims.Core.Services;

/// <summary>
/// Expands quick-template wizard placeholders and merges the result into an NCR text field.
/// </summary>
public static class TemplateExpander
{
    public static string Expand(
        WizardTemplate template,
        NcrItem item,
        string userInitials,
        string dateFormat = "dd/MM/yyyy",
        DateOnly? todayOverride = null)
    {
        var today = todayOverride ?? DateOnly.FromDateTime(DateTime.Now);
        var formattedDate = today.ToString(string.IsNullOrWhiteSpace(dateFormat) ? "dd/MM/yyyy" : dateFormat, CultureInfo.InvariantCulture);
        var initials = string.IsNullOrWhiteSpace(userInitials) ? "TBD" : userInitials.Trim().ToUpperInvariant();
        var section = string.IsNullOrWhiteSpace(item.Section) ? "[Section]" : item.Section.Trim();

        return template.TemplateText
            .Replace("{Date}", formattedDate, StringComparison.OrdinalIgnoreCase)
            .Replace("{Initials}", initials, StringComparison.OrdinalIgnoreCase)
            .Replace("{Section}", section, StringComparison.OrdinalIgnoreCase)
            .Replace("{ItemNo}", item.ItemNo ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("{Type}", item.Type ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("{Category}", item.Category ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    public static string Apply(
        string? existingText,
        WizardTemplate template,
        NcrItem item,
        string userInitials,
        string dateFormat = "dd/MM/yyyy",
        DateOnly? todayOverride = null)
    {
        var expanded = Expand(template, item, userInitials, dateFormat, todayOverride);
        var current = (existingText ?? string.Empty).TrimEnd();

        if (string.IsNullOrWhiteSpace(current) || template.InsertMode == WizardInsertMode.Replace)
        {
            return expanded;
        }

        return template.InsertMode switch
        {
            WizardInsertMode.Prepend => $"{expanded}\n\n{current}",
            WizardInsertMode.Append => $"{current}\n\n{expanded}",
            _ => expanded
        };
    }
}
