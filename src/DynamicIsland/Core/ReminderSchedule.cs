using System;
using System.Collections.Generic;

namespace DynamicIsland.Core;

/// <summary>Pure date math for reminders (local time).</summary>
public static class ReminderSchedule
{
    /// <summary>First occurrence strictly after <paramref name="after"/>, or null if none.</summary>
    public static DateTime? NextOccurrence(Reminder r, DateTime after)
    {
        var start = r.At;
        switch (r.Repeat)
        {
            case RepeatMode.None:
                return start > after ? start : null;

            case RepeatMode.Daily:
            {
                var c = Candidate(start, after);
                return c;
            }

            case RepeatMode.Weekdays:
            {
                var c = Candidate(start, after);
                for (int i = 0; i < 8 && (c.DayOfWeek == DayOfWeek.Saturday || c.DayOfWeek == DayOfWeek.Sunday); i++)
                    c = c.AddDays(1);
                return c;
            }

            case RepeatMode.Weekly:
            {
                var c = Candidate(start, after);
                int diff = ((int)start.DayOfWeek - (int)c.DayOfWeek + 7) % 7;
                return c.AddDays(diff);
            }
        }
        return null;
    }

    /// <summary>Same time of day as <paramref name="start"/>, strictly after <paramref name="after"/>, not before start.</summary>
    private static DateTime Candidate(DateTime start, DateTime after)
    {
        if (start > after) return start;
        var c = after.Date + start.TimeOfDay;
        if (c <= after) c = c.AddDays(1);
        return c;
    }

    /// <summary>
    /// Returns the occurrence that is due now (if any) and advances bookkeeping.
    /// Occurrences missed by more than <paramref name="grace"/> are skipped silently.
    /// </summary>
    public static DateTime? TakeDue(Reminder r, DateTime now, TimeSpan grace)
    {
        if (!r.Enabled) return null;
        var anchor = r.LastFired ?? r.CreatedAt.AddSeconds(-1);
        DateTime? due = null;
        var next = NextOccurrence(r, anchor);
        int guard = 0;
        while (next.HasValue && next.Value <= now && guard++ < 10000)
        {
            due = next;
            next = NextOccurrence(r, next.Value);
        }
        if (!due.HasValue) return null;
        r.LastFired = due.Value;
        return now - due.Value <= grace ? due : null;
    }

    /// <summary>Upcoming occurrences inside a window, for the agenda list.</summary>
    public static IEnumerable<(Reminder Reminder, DateTime When)> Upcoming(IEnumerable<Reminder> reminders, DateTime now, TimeSpan window, int max)
    {
        var list = new List<(Reminder, DateTime)>();
        var end = now + window;
        foreach (var r in reminders)
        {
            if (!r.Enabled) continue;
            var anchor = now;
            if (r.LastFired.HasValue && r.LastFired.Value > anchor) anchor = r.LastFired.Value;
            var next = NextOccurrence(r, anchor);
            int n = 0;
            while (next.HasValue && next.Value <= end && n++ < 20)
            {
                list.Add((r, next.Value));
                next = NextOccurrence(r, next.Value);
            }
        }
        list.Sort((a, b) => a.Item2.CompareTo(b.Item2));
        if (list.Count > max) list.RemoveRange(max, list.Count - max);
        return list;
    }

    public static string RepeatLabel(RepeatMode m) => m switch
    {
        RepeatMode.Daily => L.T("Setiap hari"),
        RepeatMode.Weekdays => L.T("Hari kerja"),
        RepeatMode.Weekly => L.T("Setiap minggu"),
        _ => L.T("Sekali"),
    };
}
