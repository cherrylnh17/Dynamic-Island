using System;

namespace DynamicIsland.Core;

/// <summary>
/// Priority levels ("prioritas bertingkat"). Higher value wins the island.
/// </summary>
public enum ActivityLevel
{
    /// <summary>Diam: nothing happening (clock).</summary>
    Idle = 0,
    /// <summary>Berlangsung: timer, music, microphone in use...</summary>
    Ongoing = 1,
    /// <summary>Sesaat: shows for a few seconds then disappears.</summary>
    Transient = 2,
    /// <summary>Darurat: takes over until dismissed or resolved.</summary>
    Emergency = 3,
}

/// <summary>Which compact layout the island uses for an activity.</summary>
public enum ActivityKind
{
    Generic,
    /// <summary>Shows a horizontal bar (volume, brightness, battery).</summary>
    Level,
    /// <summary>Album art + visualizer.</summary>
    Media,
    /// <summary>Big countdown text on the right.</summary>
    Timer,
    /// <summary>Notification from another app (two lines).</summary>
    Notification,
}

/// <summary>One thing the island can show. Display properties are observable so the UI updates live.</summary>
public sealed class Activity : ObservableObject
{
    public Activity(string id, ActivityLevel level)
    {
        Id = id;
        _level = level;
    }

    public string Id { get; }

    private ActivityLevel _level;
    public ActivityLevel Level { get => _level; internal set => SetProperty(ref _level, value); }

    /// <summary>Feature key (e.g. "battery", "ping") used for grouping/filtering.</summary>
    public string Source { get; set; } = "";

    private ActivityKind _kind;
    public ActivityKind Kind { get => _kind; set => SetProperty(ref _kind, value); }

    private string _glyph = Glyphs.Info;
    public string Glyph { get => _glyph; set => SetProperty(ref _glyph, value); }

    private string _title = "";
    public string Title { get => _title; set => SetProperty(ref _title, value); }

    private string? _subtitle;
    public string? Subtitle { get => _subtitle; set => SetProperty(ref _subtitle, value); }

    private string? _rightText;
    public string? RightText { get => _rightText; set => SetProperty(ref _rightText, value); }

    private double? _value;
    /// <summary>0..1 for Level/Timer kinds (bar or progress).</summary>
    public double? Value { get => _value; set => SetProperty(ref _value, value); }

    private string _accent = Palette.Accent;
    public string Accent { get => _accent; set => SetProperty(ref _accent, value); }

    private object? _image;
    /// <summary>Optional ImageSource (album art, app icon). Typed as object to keep Core UI-agnostic.</summary>
    public object? Image { get => _image; set => SetProperty(ref _image, value); }

    private bool _showVisualizer;
    public bool ShowVisualizer { get => _showVisualizer; set => SetProperty(ref _showVisualizer, value); }

    public bool Dismissable { get; set; } = true;

    /// <summary>Invoked when the user clicks the compact island for this activity (optional).</summary>
    public Action? Clicked { get; set; }

    /// <summary>Invoked after the user dismisses it (optional).</summary>
    public Action? OnDismissed { get; set; }

    public DateTime CreatedUtc { get; internal set; }

    /// <summary>Sort key inside the same level: newest first.</summary>
    public DateTime SortUtc { get; internal set; }

    public DateTime? ExpiresUtc { get; internal set; }

    private bool _dismissed;
    /// <summary>Emergency that the user closed: hidden from the pill but still "active" (shows a red dot).</summary>
    public bool Dismissed { get => _dismissed; internal set => SetProperty(ref _dismissed, value); }

    public bool IsEmergency => Level == ActivityLevel.Emergency;

    public override string ToString() => $"{Id} [{Level}] {Title}";
}
