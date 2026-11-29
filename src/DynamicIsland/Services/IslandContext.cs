using System;
using System.Collections.Generic;
using DynamicIsland.Core;

namespace DynamicIsland.Services;

/// <summary>Shared state handed to every feature.</summary>
public sealed class IslandContext
{
    public IslandContext(SettingsStore settings, ActivityManager activities, MessageWindow messages)
    {
        Settings = settings;
        Activities = activities;
        Messages = messages;
    }

    public SettingsStore Settings { get; }
    public ActivityManager Activities { get; }
    public MessageWindow Messages { get; }

    /// <summary>After sleep/resume the network needs a moment; network alerts wait until this time.</summary>
    public DateTime NetworkGraceUntilUtc { get; set; } = DateTime.UtcNow.AddSeconds(20);

    public bool InNetworkGrace => DateTime.UtcNow < NetworkGraceUntilUtc;

    /// <summary>Asks the island to open its panel on a tab (set by the window).</summary>
    public Action<string>? OpenPanel { get; set; }

    /// <summary>Asks the app to open the settings window on a tab (set by App).</summary>
    public Action<string>? OpenSettings { get; set; }

    public List<IslandService> Services { get; } = new();
}
