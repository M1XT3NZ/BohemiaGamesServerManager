namespace BohemiaServerManager.Infrastructure.Services;

public sealed class CronSchedule
{
    private readonly CronField _minutes;
    private readonly CronField _hours;
    private readonly CronField _daysOfMonth;
    private readonly CronField _months;
    private readonly CronField _daysOfWeek;

    private CronSchedule(
        CronField minutes,
        CronField hours,
        CronField daysOfMonth,
        CronField months,
        CronField daysOfWeek)
    {
        _minutes = minutes;
        _hours = hours;
        _daysOfMonth = daysOfMonth;
        _months = months;
        _daysOfWeek = daysOfWeek;
    }

    public static CronSchedule Parse(string expression)
    {
        var parts = expression.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 5)
        {
            throw new InvalidOperationException("Cron expression must have exactly five fields: minute hour day month weekday.");
        }

        return new CronSchedule(
            CronField.Parse(parts[0], 0, 59, allowSevenAsSunday: false),
            CronField.Parse(parts[1], 0, 23, allowSevenAsSunday: false),
            CronField.Parse(parts[2], 1, 31, allowSevenAsSunday: false),
            CronField.Parse(parts[3], 1, 12, allowSevenAsSunday: false),
            CronField.Parse(parts[4], 0, 7, allowSevenAsSunday: true));
    }

    public DateTimeOffset GetNextOccurrence(DateTimeOffset afterUtc, TimeZoneInfo timeZone)
    {
        var localOffset = TimeZoneInfo.ConvertTime(afterUtc, timeZone);
        var local = new DateTime(
            localOffset.Year,
            localOffset.Month,
            localOffset.Day,
            localOffset.Hour,
            localOffset.Minute,
            0,
            DateTimeKind.Unspecified).AddMinutes(1);

        var end = local.AddYears(2);
        while (local <= end)
        {
            if (Matches(local) && !timeZone.IsInvalidTime(local))
            {
                var utc = TimeZoneInfo.ConvertTimeToUtc(local, timeZone);
                if (utc > afterUtc.UtcDateTime)
                {
                    return new DateTimeOffset(utc, TimeSpan.Zero);
                }
            }

            local = local.AddMinutes(1);
        }

        throw new InvalidOperationException("Cron expression does not produce a run time in the next two years.");
    }

    private bool Matches(DateTime localTime)
    {
        var cronDayOfWeek = (int)localTime.DayOfWeek;
        return _minutes.Contains(localTime.Minute)
            && _hours.Contains(localTime.Hour)
            && _daysOfMonth.Contains(localTime.Day)
            && _months.Contains(localTime.Month)
            && _daysOfWeek.Contains(cronDayOfWeek);
    }

    private sealed class CronField
    {
        private readonly bool[] _allowed;

        private CronField(bool[] allowed)
        {
            _allowed = allowed;
        }

        public static CronField Parse(string value, int minimum, int maximum, bool allowSevenAsSunday)
        {
            var allowed = new bool[maximum + 1];
            foreach (var segment in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                ApplySegment(segment, minimum, maximum, allowSevenAsSunday, allowed);
            }

            if (!allowed.Any(x => x))
            {
                throw new InvalidOperationException($"Cron field '{value}' does not allow any values.");
            }

            return new CronField(allowed);
        }

        public bool Contains(int value) => value >= 0 && value < _allowed.Length && _allowed[value];

        private static void ApplySegment(
            string segment,
            int minimum,
            int maximum,
            bool allowSevenAsSunday,
            bool[] allowed)
        {
            var step = 1;
            var rangePart = segment;
            if (segment.Contains('/', StringComparison.Ordinal))
            {
                var stepParts = segment.Split('/', StringSplitOptions.TrimEntries);
                if (stepParts.Length != 2 || !int.TryParse(stepParts[1], out step) || step <= 0)
                {
                    throw new InvalidOperationException($"Invalid cron step segment '{segment}'.");
                }

                rangePart = stepParts[0];
            }

            var (start, end) = rangePart switch
            {
                "*" => (minimum, maximum),
                var range when range.Contains('-', StringComparison.Ordinal) => ParseRange(range, minimum, maximum, allowSevenAsSunday),
                _ => (ParseValue(rangePart, minimum, maximum, allowSevenAsSunday), ParseValue(rangePart, minimum, maximum, allowSevenAsSunday))
            };

            if (start > end)
            {
                throw new InvalidOperationException($"Invalid cron range '{segment}'.");
            }

            for (var value = start; value <= end; value += step)
            {
                var normalized = allowSevenAsSunday && value == 7 ? 0 : value;
                allowed[normalized] = true;
            }
        }

        private static (int Start, int End) ParseRange(string value, int minimum, int maximum, bool allowSevenAsSunday)
        {
            var parts = value.Split('-', StringSplitOptions.TrimEntries);
            if (parts.Length != 2)
            {
                throw new InvalidOperationException($"Invalid cron range '{value}'.");
            }

            return (
                ParseValue(parts[0], minimum, maximum, allowSevenAsSunday),
                ParseValue(parts[1], minimum, maximum, allowSevenAsSunday));
        }

        private static int ParseValue(string value, int minimum, int maximum, bool allowSevenAsSunday)
        {
            if (!int.TryParse(value, out var parsed))
            {
                throw new InvalidOperationException($"Invalid cron value '{value}'.");
            }

            if (allowSevenAsSunday && parsed == 7)
            {
                return parsed;
            }

            if (parsed < minimum || parsed > maximum)
            {
                throw new InvalidOperationException($"Cron value '{value}' must be between {minimum} and {maximum}.");
            }

            return parsed;
        }
    }
}
