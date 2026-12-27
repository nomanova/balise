namespace Balise.Web.Components.Shared;

public static class Duration
{
    /// <summary>Formats a duration in the unit that suits its length, such as "3.5 h", or a dash when not known.</summary>
    public static string Format(TimeSpan? duration) => duration switch
    {
        null => "–",
        { TotalMinutes: < 1 } => "< 1 min",
        { TotalHours: < 1 } d => $"{(int)d.TotalMinutes} min",
        { TotalDays: < 1 } d => $"{d.TotalHours:N1} h",
        { } d => $"{d.TotalDays:N1} days",
    };
}
