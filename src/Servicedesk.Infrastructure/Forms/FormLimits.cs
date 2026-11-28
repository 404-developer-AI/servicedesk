namespace Servicedesk.Infrastructure.Forms;

/// Field limits shared by the template validator and the answer validator.
/// Admin-tunable caps live in <see cref="FormRuntimeSettings"/>; these are the
/// absolute ceilings those settings are clamped to.
public static class FormLimits
{
    public const int NameMax = 200;
    /// v0.1.61 — label of the optional button next to the ticket title.
    public const int HeaderButtonLabelMax = 40;
    public const int DescriptionMax = 2000;
    public const int LabelMax = 300;
    public const int HelpMax = 1000;
    public const int OptionLabelMax = 200;
    public const int OptionIdMax = 40;
    public const int OptionsMax = 100;
    public const int ShortTextMax = 500;
    /// Order references a short text answer may carry (`::` picks).
    public const int ShortTextOrdersMax = 10;
    public const int DeleteReasonMax = 1000;
    public const int BackofficeNoteMax = 4000;
    public const int DurationMaxMinutes = 100_000;
    public const decimal NumberAbsMax = 1_000_000_000_000m;
    public const int DecimalsMax = 6;

    public const int HardMaxFields = 200;
    public const int HardMaxArticleRows = 500;
    public const int HardMaxLongText = 20_000;
    public const int HardMaxPerTicket = 200;
    public const int TriggerKeyMax = 40;
    public const decimal HardMaxArticleQuantity = 10_000_000m;
    /// v0.1.61
    public const int AddressMax = 1000;
    public const int AgentsMax = 20;
    public const int InviteesMax = 100;
    public const int InviteeNameMax = 200;
    public const int EmailMax = 320;
    public const int AttachmentsMax = 20;
    /// Graph's upload-session ceiling for one appointment attachment.
    public const int HardMaxAttachmentTotalMb = 150;
    /// v0.1.69 — an "Extra days" field: further days of a multi-day Outlook
    /// appointment. The template sets how many (1–4), so an appointment
    /// spans at most 5 days; default 4.
    public const int AppointmentDaysMax = 4;
}
