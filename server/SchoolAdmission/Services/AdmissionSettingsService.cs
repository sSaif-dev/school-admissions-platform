using System.Data;
using Microsoft.EntityFrameworkCore;
using SchoolAdmission.Data;
using SchoolAdmission.DTOs;
using SchoolAdmission.Models;

namespace SchoolAdmission.Services;

public class AdmissionSettingsService
{
    private const decimal PreparatoryCertificateMaximum = 280m;
    private const decimal InterviewScoreMaximum = 40m;
    private const int ExpectedInterviewers = 3;

    private readonly SchoolAdmissionDbContext _db;

    public AdmissionSettingsService(SchoolAdmissionDbContext db)
    {
        _db = db;
    }

    public async Task<AdmissionSettingsVersion> GetActiveAsync()
    {
        return await _db.AdmissionSettingsVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(settings => settings.IsActive)
            ?? throw new InvalidOperationException(
                "Admission settings are not initialized. Run the versioned admission settings SQL script first.");
    }

    public async Task<AdmissionSettingsVersion> GetOrAssignForStudentAsync(long accountId)
    {
        var assignment = await _db.StudentSettingsAssignments
            .AsNoTracking()
            .Include(item => item.SettingsVersion)
            .SingleOrDefaultAsync(item => item.AccountId == accountId);

        if (assignment != null)
            return assignment.SettingsVersion;

        var activeSettings = await GetActiveAsync();
        _db.StudentSettingsAssignments.Add(new StudentSettingsAssignment
        {
            AccountId = accountId,
            SettingsVersionId = activeSettings.Id,
            AssignedAtUtc = DateTime.UtcNow
        });

        try
        {
            await _db.SaveChangesAsync();
            return activeSettings;
        }
        catch (DbUpdateException)
        {
            _db.ChangeTracker.Clear();
            var existingAssignment = await _db.StudentSettingsAssignments
                .AsNoTracking()
                .Include(item => item.SettingsVersion)
                .SingleAsync(item => item.AccountId == accountId);
            return existingAssignment.SettingsVersion;
        }
    }

    public async Task<ExamTiming> StartOrResumeExamAsync(long accountId)
    {
        var assignment = await _db.StudentSettingsAssignments
            .Include(item => item.SettingsVersion)
            .SingleOrDefaultAsync(item => item.AccountId == accountId);

        if (assignment?.ExamStartedAtUtc.HasValue == true)
            return BuildExamTiming(assignment);

        // An unstarted assignment is not historical yet. Refresh it at the exact
        // start boundary so validation, repairs, or an older deployment cannot
        // leave a new attempt on stale settings.
        var activeSettings = await GetActiveAsync();
        var startedAtUtc = DateTime.UtcNow;
        var isNewAssignment = assignment == null;

        if (assignment == null)
        {
            assignment = new StudentSettingsAssignment
            {
                AccountId = accountId,
                SettingsVersionId = activeSettings.Id,
                AssignedAtUtc = startedAtUtc,
                ExamStartedAtUtc = startedAtUtc
            };
            _db.StudentSettingsAssignments.Add(assignment);
        }
        else
        {
            assignment.SettingsVersionId = activeSettings.Id;
            assignment.AssignedAtUtc = startedAtUtc;
            assignment.ExamStartedAtUtc = startedAtUtc;
            assignment.ExtensionMinutes = 0;
        }

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException) when (isNewAssignment)
        {
            // Two development-mode requests can start together (for example React
            // Strict Mode). The account primary key makes one request authoritative.
            _db.ChangeTracker.Clear();
        }

        var persistedAssignment = await _db.StudentSettingsAssignments
            .AsNoTracking()
            .Include(item => item.SettingsVersion)
            .SingleAsync(item => item.AccountId == accountId);
        return BuildExamTiming(persistedAssignment);
    }

    public async Task<ExamTiming> GrantExtensionAsync(long accountId, int extensionMinutes)
    {
        if (extensionMinutes < 1 || extensionMinutes > 60)
            throw new ArgumentException("Extension minutes must be between 1 and 60.");

        var assignment = await _db.StudentSettingsAssignments
            .Include(item => item.SettingsVersion)
            .SingleOrDefaultAsync(item => item.AccountId == accountId)
            ?? throw new InvalidOperationException("The student has not started an exam session.");

        assignment.ExamStartedAtUtc ??= DateTime.UtcNow;
        assignment.ExtensionMinutes += extensionMinutes;
        await _db.SaveChangesAsync();
        return BuildExamTiming(assignment);
    }

    public async Task<AdmissionSettingsVersion> GetForStudentAsync(
        long accountId,
        StudentExamResult? result = null)
    {
        var assignedSettings = await _db.StudentSettingsAssignments
            .AsNoTracking()
            .Where(item => item.AccountId == accountId)
            .Select(item => item.SettingsVersion)
            .SingleOrDefaultAsync();

        if (assignedSettings != null)
            return assignedSettings;

        if (result != null)
            return GetHistoricalBaseline(result);

        return await GetActiveAsync();
    }

    public async Task<AdmissionSettingsVersion> GetForExamValidationAsync(long accountId)
    {
        var startedAssignmentSettings = await _db.StudentSettingsAssignments
            .AsNoTracking()
            .Where(item => item.AccountId == accountId && item.ExamStartedAtUtc != null)
            .Select(item => item.SettingsVersion)
            .SingleOrDefaultAsync();

        return startedAssignmentSettings ?? await GetActiveAsync();
    }

    public async Task<ExamTiming?> GetCurrentExamTimingAsync(long accountId)
    {
        var assignment = await _db.StudentSettingsAssignments
            .AsNoTracking()
            .Include(item => item.SettingsVersion)
            .SingleOrDefaultAsync(item =>
                item.AccountId == accountId && item.ExamStartedAtUtc != null);

        return assignment == null ? null : BuildExamTiming(assignment);
    }

    public async Task<AdmissionSettingsVersion> CreateVersionAsync(
        UpdateAdmissionSettingsDTO request,
        long createdByAccountId)
    {
        Validate(request);

        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var currentVersions = await _db.AdmissionSettingsVersions.ToListAsync();
        foreach (var version in currentVersions.Where(version => version.IsActive))
            version.IsActive = false;

        // Flush deactivation first so the filtered unique index can never see two active rows.
        await _db.SaveChangesAsync();

        var nextVersionNumber = currentVersions.Count == 0
            ? 1
            : currentVersions.Max(version => version.VersionNumber) + 1;

        var settings = new AdmissionSettingsVersion
        {
            VersionNumber = nextVersionNumber,
            VersionName = $"SuperAdmin configuration v{nextVersionNumber}",
            IsActive = true,
            SchoolExamEnabled = request.SchoolExam.Enabled,
            SchoolExamWeight = request.SchoolExam.Weight,
            InterviewEnabled = request.Interview.Enabled,
            InterviewWeight = request.Interview.Weight,
            PreparatoryCertificateEnabled = request.PreparatoryCertificate.Enabled,
            PreparatoryCertificateWeight = request.PreparatoryCertificate.Weight,
            MinistryExamEnabled = request.MinistryExam.Enabled,
            MinistryExamWeight = request.MinistryExam.Weight,
            ArabicWeight = request.SubjectWeights.Arabic,
            EnglishWeight = request.SubjectWeights.English,
            MathWeight = request.SubjectWeights.Math,
            SoftwareWeight = request.SubjectWeights.Software,
            IqWeight = request.SubjectWeights.Iq,
            QuestionsPerSection = request.QuestionsPerSection,
            RequireFullQuestionSet = request.RequireFullQuestionSet,
            ExamDurationMinutes = request.ExamDurationMinutes,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedByAccountId = createdByAccountId
        };

        _db.AdmissionSettingsVersions.Add(settings);
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        return settings;
    }

    public static void Validate(UpdateAdmissionSettingsDTO request)
    {
        if (request.QuestionsPerSection < 1)
            throw new ArgumentException("Questions per section must be at least 1.");
        if (request.ExamDurationMinutes < 1)
            throw new ArgumentException("Exam duration must be at least 1 minute.");

        var factors = new[]
        {
            request.SchoolExam,
            request.Interview,
            request.PreparatoryCertificate,
            request.MinistryExam
        };
        if (factors.Any(factor => factor.Weight < 0))
            throw new ArgumentException("Factor weights cannot be negative.");
        if (factors.Any(factor => !factor.Enabled && factor.Weight != 0))
            throw new ArgumentException("A disabled factor must have a weight of 0.");
        if (factors.Where(factor => factor.Enabled).Sum(factor => factor.Weight) != 100)
            throw new ArgumentException("Enabled Total Percentage factor weights must add up to exactly 100%.");

        var subjectWeights = new[]
        {
            request.SubjectWeights.Arabic,
            request.SubjectWeights.English,
            request.SubjectWeights.Math,
            request.SubjectWeights.Software,
            request.SubjectWeights.Iq
        };
        if (subjectWeights.Any(weight => weight < 0))
            throw new ArgumentException("School exam subject weights cannot be negative.");
        if (subjectWeights.Sum() != 100)
            throw new ArgumentException("School exam subject weights must add up to exactly 100%.");
    }

    public static int GetExamMaximum(AdmissionSettingsVersion settings)
        => settings.ArabicWeight + settings.EnglishWeight + settings.MathWeight +
           settings.SoftwareWeight + settings.IqWeight;

    public static int GetExamTotal(StudentExamResult? result) => ExamScoring.GetTotal(result);

    public static double GetExamPercentage(
        StudentExamResult? result,
        AdmissionSettingsVersion settings)
    {
        var maximum = GetExamMaximum(settings);
        return result == null || maximum <= 0
            ? 0
            : Math.Round((double)GetExamTotal(result) * 100 / maximum, 2);
    }

    public static double GetTotalPercentage(
        StudentExamResult? result,
        AdmissionProfile? profile,
        IEnumerable<decimal> interviewScores,
        AdmissionSettingsVersion settings)
    {
        var total = 0d;

        if (settings.SchoolExamEnabled)
            total += GetExamPercentage(result, settings) * settings.SchoolExamWeight / 100d;

        if (settings.InterviewEnabled)
        {
            var interviewPercentage = (double)(interviewScores.Sum() * 100m /
                (InterviewScoreMaximum * ExpectedInterviewers));
            total += interviewPercentage * settings.InterviewWeight / 100d;
        }

        if (settings.PreparatoryCertificateEnabled)
        {
            var preparatoryPercentage = (double)((profile?.ThirdPrepScore ?? 0m) * 100m /
                PreparatoryCertificateMaximum);
            total += preparatoryPercentage * settings.PreparatoryCertificateWeight / 100d;
        }

        if (settings.MinistryExamEnabled)
        {
            var ministryPercentage = (double)(profile?.MinistryExamPercentage ?? 0m);
            total += ministryPercentage * settings.MinistryExamWeight / 100d;
        }

        return Math.Round(total, 2);
    }

    public static AdmissionSettingsDTO ToDto(AdmissionSettingsVersion settings) => new()
    {
        Id = settings.Id,
        VersionNumber = settings.VersionNumber,
        VersionName = settings.VersionName,
        CreatedAtUtc = settings.CreatedAtUtc,
        SchoolExam = new AdmissionFactorSettingDTO
        {
            Enabled = settings.SchoolExamEnabled,
            Weight = settings.SchoolExamWeight
        },
        Interview = new AdmissionFactorSettingDTO
        {
            Enabled = settings.InterviewEnabled,
            Weight = settings.InterviewWeight
        },
        PreparatoryCertificate = new AdmissionFactorSettingDTO
        {
            Enabled = settings.PreparatoryCertificateEnabled,
            Weight = settings.PreparatoryCertificateWeight
        },
        MinistryExam = new AdmissionFactorSettingDTO
        {
            Enabled = settings.MinistryExamEnabled,
            Weight = settings.MinistryExamWeight
        },
        SubjectWeights = new ExamSubjectWeightsDTO
        {
            Arabic = settings.ArabicWeight,
            English = settings.EnglishWeight,
            Math = settings.MathWeight,
            Software = settings.SoftwareWeight,
            Iq = settings.IqWeight
        },
        QuestionsPerSection = settings.QuestionsPerSection,
        RequireFullQuestionSet = settings.RequireFullQuestionSet,
        ExamDurationMinutes = settings.ExamDurationMinutes
    };

    public static AdmissionSettingsVersion GetHistoricalBaseline(StudentExamResult result)
        => result.ExamIqScore.HasValue ? CreateOriginalIqBaseline() : CreateLegacyBaseline();

    private static AdmissionSettingsVersion CreateLegacyBaseline() => new()
    {
        VersionName = "Legacy pre-IQ baseline",
        SchoolExamEnabled = true,
        SchoolExamWeight = 60,
        InterviewEnabled = true,
        InterviewWeight = 40,
        ArabicWeight = 15,
        EnglishWeight = 15,
        MathWeight = 15,
        SoftwareWeight = 15,
        IqWeight = 0,
        QuestionsPerSection = 10,
        ExamDurationMinutes = 60
    };

    private static AdmissionSettingsVersion CreateOriginalIqBaseline() => new()
    {
        VersionName = "Original IQ baseline",
        SchoolExamEnabled = true,
        SchoolExamWeight = 60,
        InterviewEnabled = true,
        InterviewWeight = 40,
        ArabicWeight = 15,
        EnglishWeight = 30,
        MathWeight = 30,
        SoftwareWeight = 15,
        IqWeight = 10,
        QuestionsPerSection = 10,
        ExamDurationMinutes = 60
    };

    private static ExamTiming BuildExamTiming(StudentSettingsAssignment assignment)
    {
        // SQL Server datetime2 does not preserve DateTime.Kind. Every value in this
        // column is UTC, so restore the kind before serializing it to the browser.
        var storedStart = assignment.ExamStartedAtUtc ?? DateTime.UtcNow;
        var startedAtUtc = new DateTimeOffset(
            DateTime.SpecifyKind(storedStart, DateTimeKind.Utc));
        return new ExamTiming(
            assignment.SettingsVersion,
            startedAtUtc,
            startedAtUtc
                .AddMinutes(assignment.SettingsVersion.ExamDurationMinutes)
                .AddMinutes(assignment.ExtensionMinutes));
    }
}

public sealed record ExamTiming(
    AdmissionSettingsVersion Settings,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset EndsAtUtc);
