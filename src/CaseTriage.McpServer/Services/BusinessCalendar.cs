using CaseTriage.McpServer.Configuration;
using Microsoft.Extensions.Options;

namespace CaseTriage.McpServer.Services;

/// <summary>
/// Computes elapsed minutes between two instants, either 24x7 or restricted to a
/// configured business-hours window (Mon-Fri 09:00-17:00 by default). Deterministic and
/// allocation-light; iterates day-by-day which is fine for realistic case ages.
/// All timestamps are treated as UTC; the business window is interpreted in UTC.
/// </summary>
public sealed class BusinessCalendar
{
    private readonly BusinessCalendarOptions _opts;
    private readonly HashSet<DayOfWeek> _businessDays;

    public BusinessCalendar(IOptions<BusinessCalendarOptions> opts)
    {
        _opts = opts.Value;
        _businessDays = new HashSet<DayOfWeek>(_opts.BusinessDays);
    }

    public int ElapsedMinutes(DateTimeOffset start, DateTimeOffset end, bool businessHoursOnly)
    {
        if (end <= start) return 0;
        if (!businessHoursOnly) return (int)Math.Round((end - start).TotalMinutes);

        double total = 0;
        DateTime cursorDay = start.UtcDateTime.Date;
        DateTime lastDay = end.UtcDateTime.Date;

        while (cursorDay <= lastDay)
        {
            if (_businessDays.Contains(cursorDay.DayOfWeek))
            {
                DateTime windowOpen = cursorDay.Add(_opts.DayStart.ToTimeSpan());
                DateTime windowClose = cursorDay.Add(_opts.DayEnd.ToTimeSpan());

                DateTime segStart = Max(windowOpen, start.UtcDateTime);
                DateTime segEnd = Min(windowClose, end.UtcDateTime);

                if (segEnd > segStart)
                    total += (segEnd - segStart).TotalMinutes;
            }
            cursorDay = cursorDay.AddDays(1);
        }

        return (int)Math.Round(total);
    }

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
}
