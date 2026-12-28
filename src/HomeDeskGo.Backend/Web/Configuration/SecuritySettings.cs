namespace HomeDeskGo.Backend.Web.Configuration;

public class SecuritySettings
{
    public string? Provider { get; set; }
    public bool RequireConfirmedAccount { get; set; }
    public bool RequireTwoFactor { get; set; } = true;
}
