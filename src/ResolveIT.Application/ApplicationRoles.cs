namespace ResolveIT.Application;

/// <summary>Canonical Identity role names used throughout ResolveIT.</summary>
public static class ApplicationRoles
{
    public const string Admin = "Admin";
    public const string LegacyAdmin = "Administrator";
    public const string IncidentManager = "IncidentManager";
    public const string SupportEngineer = "SupportEngineer";
    public const string Requester = "Requester";

    public const string AdminOrManager = Admin + "," + LegacyAdmin + "," + IncidentManager;
    public const string Internal = Admin + "," + LegacyAdmin + "," + IncidentManager + "," + SupportEngineer;
}
