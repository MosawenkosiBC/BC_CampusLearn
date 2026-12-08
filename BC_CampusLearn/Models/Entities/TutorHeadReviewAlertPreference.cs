using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace BC_CampusLearn.Models.Entities;

public enum ReviewAlertChannel
{
    Both,
    InApp,
    Email
}

public enum ReviewAlertFrequency
{
    PerSession,
    Daily
}

public sealed class TutorHeadReviewAlertPreference
{
    [Key]
    public int BcUserId { get; set; }
    [ForeignKey(nameof(BcUserId))]
    public BcUser User { get; set; } = null!;

    [ConcurrencyCheck]
    public ReviewAlertChannel Channel { get; set; }
    [ConcurrencyCheck]
    public ReviewAlertFrequency Frequency { get; set; }
    public DateTimeOffset? DailySince { get; set; }

    [ConcurrencyCheck]
    public DateOnly? NextDigestDate { get; set; }
}
