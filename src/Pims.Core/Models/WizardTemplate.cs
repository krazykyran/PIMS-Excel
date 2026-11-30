namespace Pims.Core.Models;

public enum WizardTargetField
{
    Details = 0,
    ChangesMade = 1
}

public enum WizardInsertMode
{
    Replace = 0,
    Append = 1,
    Prepend = 2
}

public sealed class WizardTemplate
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public WizardTargetField TargetField { get; set; }
    public WizardInsertMode InsertMode { get; set; } = WizardInsertMode.Append;

    /// <summary>
    /// Supports tokens: {Date}, {Initials}, {Section}, {ItemNo}, {Type}, {Category}.
    /// </summary>
    public string TemplateText { get; set; } = string.Empty;

    /// <summary>
    /// Optional companion field action when template is applied.
    /// </summary>
    public string? AutoSetWitnessedStatus { get; set; }

    public bool AutoSetCompletedDateToday { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsBuiltIn { get; set; }

    /// <summary>UI-only: draw a separator above this row (first item of a new target group).</summary>
    public bool ShowGroupSeparatorBefore { get; set; }
}
