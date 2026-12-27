namespace Balise.Web.Components.Shared;

public static class RelativeTime
{
    public static string Format(DateTime? utc) => utc is null
        ? "Never"
        : (DateTime.UtcNow - utc.Value) switch
        {
            { TotalMinutes: < 1 } => "Just now",
            { TotalHours: < 1 } elapsed => $"{(int)elapsed.TotalMinutes} min ago",
            { TotalDays: < 1 } elapsed => $"{(int)elapsed.TotalHours} h ago",
            _ => utc.Value.ToLocalTime().ToString("d MMM yyyy"),
        };
}
