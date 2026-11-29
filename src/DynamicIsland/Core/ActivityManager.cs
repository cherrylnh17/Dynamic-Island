using System;
using System.Collections.Generic;
using System.Linq;

namespace DynamicIsland.Core;

/// <summary>What the island is currently allowed to show (Do-Not-Disturb / fullscreen rules).</summary>
public enum DisplayFilter
{
    All,
    EmergencyOnly,
    Nothing,
}

/// <summary>
/// Holds every live activity and decides which one owns the island:
/// Darurat &gt; Sesaat &gt; Berlangsung &gt; Diam; inside the same level the newest wins.
/// Must be used from a single thread (the UI thread).
/// </summary>
public sealed class ActivityManager
{
    private readonly Dictionary<string, Activity> _items = new(StringComparer.Ordinal);
    private readonly Func<DateTime> _clock;

    public ActivityManager(Func<DateTime>? clockUtc = null)
    {
        _clock = clockUtc ?? (() => DateTime.UtcNow);
    }

    /// <summary>Default lifetime of a transient activity.</summary>
    public TimeSpan DefaultTransientDuration { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>Raised when the set of activities, their level, order or dismissal state changes.</summary>
    public event Action? Changed;

    /// <summary>Raised when an emergency is newly shown or re-raised (for sounds).</summary>
    public event Action<Activity>? EmergencyRaised;

    public IReadOnlyCollection<Activity> All => _items.Values;

    public int Count => _items.Count;

    public Activity? Find(string id) => _items.TryGetValue(id, out var a) ? a : null;

    public bool Contains(string id) => _items.ContainsKey(id);

    /// <summary>
    /// Creates or updates an activity.
    /// Transient: every call restarts its timer and brings it to the front.
    /// Emergency: <paramref name="raise"/> un-dismisses it and brings it to the front (new information).
    /// </summary>
    public Activity Show(string id, ActivityLevel level, Action<Activity> configure, TimeSpan? duration = null, bool raise = false)
    {
        var now = _clock();
        bool isNew = !_items.TryGetValue(id, out var a);
        if (a == null)
        {
            a = new Activity(id, level) { CreatedUtc = now, SortUtc = now };
            _items[id] = a;
        }

        bool levelChanged = a.Level != level;
        a.Level = level;
        configure(a);

        bool structural = isNew || levelChanged;
        switch (level)
        {
            case ActivityLevel.Transient:
                a.SortUtc = now;
                a.ExpiresUtc = now + (duration ?? DefaultTransientDuration);
                a.Dismissed = false;
                structural = true;
                break;
            case ActivityLevel.Emergency:
                a.ExpiresUtc = duration.HasValue ? now + duration.Value : null;
                if (levelChanged) a.SortUtc = now;
                if (raise || isNew || levelChanged)
                {
                    if (raise) a.SortUtc = now;
                    a.Dismissed = false;
                    structural = true;
                    EmergencyRaised?.Invoke(a);
                }
                break;
            default:
                a.ExpiresUtc = duration.HasValue ? now + duration.Value : null;
                if (levelChanged) a.SortUtc = now;
                a.Dismissed = false;
                break;
        }

        if (structural) Changed?.Invoke();
        return a;
    }

    public bool Remove(string id)
    {
        if (!_items.Remove(id)) return false;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Removes every activity whose id starts with the prefix.</summary>
    public int RemoveWhere(Func<Activity, bool> predicate)
    {
        var ids = _items.Values.Where(predicate).Select(a => a.Id).ToList();
        foreach (var id in ids) _items.Remove(id);
        if (ids.Count > 0) Changed?.Invoke();
        return ids.Count;
    }

    /// <summary>User closed it. Emergencies stay as a dot until resolved; others disappear.</summary>
    public void Dismiss(string id)
    {
        if (!_items.TryGetValue(id, out var a)) return;
        if (a.Level == ActivityLevel.Emergency && a.Dismissable)
        {
            if (a.Dismissed) return;
            a.Dismissed = true;
        }
        else
        {
            _items.Remove(id);
        }
        try { a.OnDismissed?.Invoke(); } catch (Exception ex) { Log.Warn("OnDismissed gagal", ex); }
        Changed?.Invoke();
    }

    /// <summary>Dismisses the visible emergencies at once.</summary>
    public void DismissAllEmergencies()
    {
        bool any = false;
        foreach (var a in _items.Values.Where(a => a.Level == ActivityLevel.Emergency && !a.Dismissed && a.Dismissable).ToList())
        {
            a.Dismissed = true;
            any = true;
            try { a.OnDismissed?.Invoke(); } catch { /* ignore */ }
        }
        if (any) Changed?.Invoke();
    }

    /// <summary>Expires transient activities. Call a few times per second.</summary>
    public void Tick()
    {
        var now = _clock();
        List<string>? expired = null;
        foreach (var a in _items.Values)
            if (a.ExpiresUtc.HasValue && a.ExpiresUtc.Value <= now)
                (expired ??= new List<string>()).Add(a.Id);
        if (expired == null) return;
        foreach (var id in expired) _items.Remove(id);
        Changed?.Invoke();
    }

    /// <summary>Picks the activity that owns the island, or null for idle (clock).</summary>
    public Activity? SelectCurrent(DisplayFilter filter = DisplayFilter.All)
    {
        if (filter == DisplayFilter.Nothing) return null;
        Activity? best = null;
        foreach (var a in _items.Values)
        {
            if (a.Level == ActivityLevel.Emergency && a.Dismissed) continue;
            if (filter == DisplayFilter.EmergencyOnly && a.Level != ActivityLevel.Emergency) continue;
            if (a.Level == ActivityLevel.Idle) continue;
            if (best == null || Compare(a, best) > 0) best = a;
        }
        return best;
    }

    /// <summary>Everything, highest priority first (for the expanded panel list).</summary>
    public List<Activity> Ordered()
    {
        var list = _items.Values.ToList();
        list.Sort((x, y) => Compare(y, x));
        return list;
    }

    public int DismissedEmergencyCount => _items.Values.Count(a => a.Level == ActivityLevel.Emergency && a.Dismissed);

    public int VisibleEmergencyCount => _items.Values.Count(a => a.Level == ActivityLevel.Emergency && !a.Dismissed);

    /// <summary>Other non-idle activities waiting behind the current one.</summary>
    public int WaitingCount(Activity? current)
        => _items.Values.Count(a => a != current && a.Level != ActivityLevel.Idle && !(a.Level == ActivityLevel.Emergency && a.Dismissed));

    private static int Compare(Activity a, Activity b)
    {
        int c = ((int)a.Level).CompareTo((int)b.Level);
        if (c != 0) return c;
        c = a.SortUtc.CompareTo(b.SortUtc);
        if (c != 0) return c;
        return string.CompareOrdinal(b.Id, a.Id);
    }
}
