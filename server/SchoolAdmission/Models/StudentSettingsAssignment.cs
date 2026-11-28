namespace SchoolAdmission.Models;

public class StudentSettingsAssignment
{
    public long AccountId { get; set; }
    public long SettingsVersionId { get; set; }
    public DateTime AssignedAtUtc { get; set; }
    public DateTime? ExamStartedAtUtc { get; set; }
    public int ExtensionMinutes { get; set; }

    public virtual Account Account { get; set; } = null!;
    public virtual AdmissionSettingsVersion SettingsVersion { get; set; } = null!;
}
