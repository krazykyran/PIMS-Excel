namespace Pims.Core.Models;

public enum LookupField
{
    Category = 0,
    Type = 1,
    Responsible = 2,
    Priority = 3,
    ToBeActionedBy = 4,
    WitnessedStatus = 5,
    Section = 6,
    Signatory = 7
}

public sealed class LookupOption
{
    public int Id { get; set; }
    public LookupField Field { get; set; }
    public string Value { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
    public bool IsFromRemote { get; set; }
    public bool IsEnabled { get; set; } = true;
}

public sealed class SignatoryPreset
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>
    /// Comma- or newline-delimited list of signatory initials (e.g., "JH, MM, AM, KM, OM, IR").
    /// </summary>
    public string Initials { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
}
