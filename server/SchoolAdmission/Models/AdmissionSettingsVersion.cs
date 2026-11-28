namespace SchoolAdmission.Models;

public class AdmissionSettingsVersion
{
    public long Id { get; set; }
    public int VersionNumber { get; set; }
    public string VersionName { get; set; } = string.Empty;
    public bool IsActive { get; set; }

    public bool SchoolExamEnabled { get; set; }
    public int SchoolExamWeight { get; set; }
    public bool InterviewEnabled { get; set; }
    public int InterviewWeight { get; set; }
    public bool PreparatoryCertificateEnabled { get; set; }
    public int PreparatoryCertificateWeight { get; set; }
    public bool MinistryExamEnabled { get; set; }
    public int MinistryExamWeight { get; set; }

    public int ArabicWeight { get; set; }
    public int EnglishWeight { get; set; }
    public int MathWeight { get; set; }
    public int SoftwareWeight { get; set; }
    public int IqWeight { get; set; }

    public int QuestionsPerSection { get; set; }
    public bool RequireFullQuestionSet { get; set; }
    public int ExamDurationMinutes { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public long? CreatedByAccountId { get; set; }

    public virtual ICollection<StudentSettingsAssignment> StudentAssignments { get; set; } = new List<StudentSettingsAssignment>();
}
