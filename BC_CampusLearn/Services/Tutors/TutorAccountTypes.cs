namespace BC_CampusLearn.Services.Tutors;

internal static class TutorAccountTypes
{
    public const string Current = "Current";
    public const string Savings = "Savings";
    public const string Transmission = "Transmission";

    public static string? Normalize(string? value) => value?.Trim().ToUpperInvariant() switch
    {
        "1" or "CURRENT" or "CURRENT ACCOUNT" or "CHEQUE" or "CHEQUE ACCOUNT" or "CURRENT / CHEQUE" => Current,
        "2" or "SAVING" or "SAVINGS" or "SAVING ACCOUNT" or "SAVINGS ACCOUNT" => Savings,
        "3" or "TRANSMISSION" or "TRANSMISSION ACCOUNT" => Transmission,
        _ => null
    };
}
