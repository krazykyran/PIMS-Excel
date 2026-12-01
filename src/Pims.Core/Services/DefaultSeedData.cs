using Pims.Core.Models;

namespace Pims.Core.Services;

/// <summary>
/// Default lookup lists, signatory presets, and quick-template wizard buttons
/// tailored to the CWSS1 Software FAT NCR Register workflow.
/// </summary>
public static class DefaultSeedData
{
    public static IReadOnlyList<LookupOption> GetDefaultLookups()
    {
        var list = new List<LookupOption>();

        void AddGroup(LookupField field, params string[] values)
        {
            for (var i = 0; i < values.Length; i++)
            {
                list.Add(new LookupOption
                {
                    Field = field,
                    Value = values[i],
                    DisplayOrder = i + 1,
                    IsFromRemote = false,
                    IsEnabled = true
                });
            }
        }

        AddGroup(LookupField.Category, "PLC / SCADA", "FS", "PEFD", "Other");
        AddGroup(LookupField.Type, "NC", "CR", "Note", "SAT");
        AddGroup(LookupField.Responsible, "SGA", "CRC", "GHD/WTA", "JHG", "Other");
        AddGroup(LookupField.Priority, "High", "Medium", "Low", "TBD");
        AddGroup(LookupField.ToBeActionedBy, "SGA", "CRC", "GHD/WTA", "JHG", "Other");
        AddGroup(LookupField.WitnessedStatus, "Not Ready", "Ready", "Waiting", "Witnessed", "Witnessed / Doc Only", "Doc Only", "TBC @ SAT", "N/A", "RFIP", "Variation");
        AddGroup(LookupField.Signatory, "JH", "MM", "AM", "KM", "OM", "IR", "PS", "TD", "NB", "CJ", "LD", "JT", "JB", "ND");

        return list;
    }

    public static IReadOnlyList<SignatoryPreset> GetDefaultSignatoryPresets() =>
    [
        new()
        {
            Name = "SFAT Core Witness Group",
            Initials = "JH, MM, PS, KM, OM, IR",
            DisplayOrder = 1
        }
    ];

    public static IReadOnlyList<WizardTemplate> GetDefaultWizardTemplates() =>
    [
        // NC / CR Details templates
        new()
        {
            Name = "PEFD / FS Discrepancy",
            Description = "Prompt for PEFD/FS reference, observed behaviour, expected requirement, and action.",
            TargetField = WizardTargetField.Details,
            InsertMode = WizardInsertMode.Replace,
            TemplateText = "PEFD [x.x.x] / FS [x.x.x] - {Section}:\nObserved: [Describe what occurred during SFAT]\nExpected: [Requirement per PEFD/FS]\nAction Required: [Who needs to clarify or modify]",
            DisplayOrder = 1,
            IsBuiltIn = true
        },
        new()
        {
            Name = "SCADA Screen Issue",
            Description = "Prompt for HMI/SCADA display or faceplate defect.",
            TargetField = WizardTargetField.Details,
            InsertMode = WizardInsertMode.Replace,
            TemplateText = "{Section}: [Screen / Faceplate Name] -\nIssue: [Describe display, alarm, or control issue]\nReference: [Screenshot / NCR #]",
            DisplayOrder = 2,
            IsBuiltIn = true
        },
        new()
        {
            Name = "Clarification / Variation",
            Description = "Prompt for engineering clarification or control narrative request.",
            TargetField = WizardTargetField.Details,
            InsertMode = WizardInsertMode.Replace,
            TemplateText = "{Section} - Clarification / Variation:\nScenario: [Describe operating scenario]\nQuestion for GHD/WTA or CRC: [Control narrative or confirmation required before change]",
            DisplayOrder = 3,
            IsBuiltIn = true
        },

        // Changes Made templates
        new()
        {
            Name = "Fix Ready to Witness",
            Description = "Log PLC/SCADA fix completion and set status to Ready.",
            TargetField = WizardTargetField.ChangesMade,
            InsertMode = WizardInsertMode.Append,
            TemplateText = "{Date} {Initials}: PLC / SCADA modifications completed - [summarise change]. Ready to demonstrate.",
            AutoSetWitnessedStatus = "Ready",
            DisplayOrder = 1,
            IsBuiltIn = true
        },
        new()
        {
            Name = "Witnessed in Meeting",
            Description = "Log witness meeting close-out, set Witnessed status and today's completed date.",
            TargetField = WizardTargetField.ChangesMade,
            InsertMode = WizardInsertMode.Append,
            TemplateText = "{Date} {Initials}: Demonstrated during NCR Witness Meeting. [Outcome / confirmation].",
            AutoSetWitnessedStatus = "Witnessed",
            AutoSetCompletedDateToday = true,
            DisplayOrder = 2,
            IsBuiltIn = true
        },
        new()
        {
            Name = "Witnessed / Pending Doc",
            Description = "Log witness complete status and today's completed date with documentation still pending for CRC review.",
            TargetField = WizardTargetField.ChangesMade,
            InsertMode = WizardInsertMode.Append,
            TemplateText = "{Date} {Initials}: Demonstrated during NCR Witness Meeting. [Outcome / confirmation]. Documentation still pending for CRC review and sign-off.",
            AutoSetWitnessedStatus = "Witnessed / Doc Only",
            AutoSetCompletedDateToday = true,
            DisplayOrder = 3,
            IsBuiltIn = true
        },
        new()
        {
            Name = "Docs / Screenshots Uploaded",
            Description = "Log evidence uploaded to SharePoint for CRC review.",
            TargetField = WizardTargetField.ChangesMade,
            InsertMode = WizardInsertMode.Append,
            TemplateText = "{Date} {Initials}: Screenshots/documentation captured and uploaded to SharePoint for CRC review and sign-off.",
            AutoSetWitnessedStatus = "Ready",
            DisplayOrder = 4,
            IsBuiltIn = true
        },
        new()
        {
            Name = "Waiting on Response",
            Description = "Log that progress is blocked pending input and set status to Waiting.",
            TargetField = WizardTargetField.ChangesMade,
            InsertMode = WizardInsertMode.Append,
            TemplateText = "{Date} {Initials}: Waiting on [party / clarification] - [what is needed before progress can continue].",
            AutoSetWitnessedStatus = "Waiting",
            DisplayOrder = 5,
            IsBuiltIn = true
        },
        new()
        {
            Name = "Deferred to SAT",
            Description = "Log deferral to site acceptance testing and update status to TBC @ SAT.",
            TargetField = WizardTargetField.ChangesMade,
            InsertMode = WizardInsertMode.Append,
            TemplateText = "{Date} {Initials}: Deferred to SAT - [reason / site test prerequisite].",
            AutoSetWitnessedStatus = "TBC @ SAT",
            DisplayOrder = 6,
            IsBuiltIn = true
        },
        new()
        {
            Name = "No Change Needed",
            Description = "Log review confirming no change required; waiting on CRC close-out confirmation.",
            TargetField = WizardTargetField.ChangesMade,
            InsertMode = WizardInsertMode.Append,
            TemplateText = "{Date} {Initials}: Reviewed - no change required ([reason / Ref NCR-xxx]). CRC to confirm close-out.",
            AutoSetWitnessedStatus = "Waiting",
            DisplayOrder = 7,
            IsBuiltIn = true
        }
    ];
}
