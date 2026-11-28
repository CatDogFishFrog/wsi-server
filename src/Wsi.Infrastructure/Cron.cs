namespace Wsi.Infrastructure;

/// <summary>Five-field cron expression (minute hour day-of-month month day-of-week); supports *, lists, ranges and steps.</summary>
public sealed class CronExpression
{
    private readonly HashSet<int> _min, _hour, _dom, _month, _dow;
    private readonly bool _domAny, _dowAny;

    private CronExpression(HashSet<int> min, HashSet<int> hour, HashSet<int> dom, HashSet<int> month, HashSet<int> dow, bool domAny, bool dowAny)
    {
        _min = min; _hour = hour; _dom = dom; _month = month; _dow = dow; _domAny = domAny; _dowAny = dowAny;
    }

    public static CronExpression Parse(string text)
    {
        string[] f = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (f.Length != 5) throw new FormatException("Cron expression must have 5 fields");
        HashSet<int> dow = Field(f[4], 0, 7);
        if (dow.Remove(7)) dow.Add(0);
        return new CronExpression(Field(f[0], 0, 59), Field(f[1], 0, 23), Field(f[2], 1, 31), Field(f[3], 1, 12), dow,
            f[2].StartsWith('*'), f[4].StartsWith('*'));
    }

    public bool Matches(DateTime t)
    {
        if (!_min.Contains(t.Minute) || !_hour.Contains(t.Hour) || !_month.Contains(t.Month)) return false;
        bool domOk = _dom.Contains(t.Day);
        bool dowOk = _dow.Contains((int)t.DayOfWeek);
        if (_domAny && _dowAny) return true;
        if (_domAny) return dowOk;
        if (_dowAny) return domOk;
        return domOk || dowOk;
    }

    private static HashSet<int> Field(string spec, int min, int max)
    {
        HashSet<int> set = new();
        foreach (string part in spec.Split(','))
        {
            int step = 1;
            string range = part;
            int slash = part.IndexOf('/');
            if (slash >= 0)
            {
                step = int.Parse(part[(slash + 1)..]);
                range = part[..slash];
                if (step < 1) throw new FormatException("Invalid cron step");
            }
            int lo, hi;
            if (range == "*") { lo = min; hi = max; }
            else if (range.Contains('-'))
            {
                string[] p = range.Split('-');
                lo = int.Parse(p[0]);
                hi = int.Parse(p[1]);
            }
            else
            {
                lo = int.Parse(range);
                hi = slash >= 0 ? max : lo;
            }
            if (lo < min || hi > max || lo > hi) throw new FormatException($"Cron value out of range: {part}");
            for (int v = lo; v <= hi; v += step) set.Add(v);
        }
        return set;
    }
}
