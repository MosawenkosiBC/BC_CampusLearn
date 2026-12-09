namespace BC_CampusLearn.Models.Entities;

public enum BcUserRole
{
    Student = 1,
    Tutor = 2,
    HeadOfTutors = 3,
    Admin = 4,
    SuperAdmin = 5,
    SeniorTutor = 6,
    Dev = 7,
    Counsellor = 8
}

public static class BcUserRoleAccess
{
    public const string PlatformManagers = nameof(BcUserRole.Admin) + "," + nameof(BcUserRole.SuperAdmin);
    public const string ApplicationReviewers = nameof(BcUserRole.Counsellor) + "," + PlatformManagers;

    // Persisted enum values are identifiers, not the administrative hierarchy.
    public static int Rank(BcUserRole role) => role switch
    {
        BcUserRole.Student => 1,
        BcUserRole.Tutor or BcUserRole.SeniorTutor => 2,
        BcUserRole.HeadOfTutors => 3,
        BcUserRole.Counsellor => 4,
        BcUserRole.Admin => 5,
        BcUserRole.SuperAdmin => 6,
        BcUserRole.Dev => 7,
        _ => 0
    };
}
