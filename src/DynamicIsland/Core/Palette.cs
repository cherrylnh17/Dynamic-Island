namespace DynamicIsland.Core;

/// <summary>Accent colors (hex) used across the island. Apple-like system palette.</summary>
public static class Palette
{
    public const string Blue = "#0A84FF";

    /// <summary>
    /// The user's accent color (Settings, Appearance), used for general information on the island.
    /// Status colors (green/orange/red) keep their meaning. Set by the theme; defaults to <see cref="Blue"/>.
    /// </summary>
    public static string Accent { get; set; } = Blue;
    public const string Green = "#30D158";
    public const string Orange = "#FF9F0A";
    public const string Red = "#FF453A";
    public const string Yellow = "#FFD60A";
    public const string Purple = "#BF5AF2";
    public const string Teal = "#64D2FF";
    public const string Pink = "#FF375F";
    public const string Indigo = "#5E5CE6";
    public const string Gray = "#98989D";
    public const string White = "#FFFFFF";
}

/// <summary>Glyphs from "Segoe Fluent Icons" (Win11) / "Segoe MDL2 Assets" (Win10).</summary>
public static class Glyphs
{
    public const string Clock = "\uE917";
    public const string Battery0 = "\uE850";
    public const string Battery10 = "\uE83F";
    public const string BatteryCharging = "\uE83E";
    public const string Volume = "\uE767";
    public const string Volume0 = "\uE992";
    public const string Volume1 = "\uE993";
    public const string Volume2 = "\uE994";
    public const string Volume3 = "\uE995";
    public const string Mute = "\uE74F";
    public const string Headphone = "\uE7F6";
    public const string Brightness = "\uE706";
    public const string Bluetooth = "\uE702";
    public const string Wifi = "\uE701";
    public const string Ethernet = "\uE839";
    public const string Globe = "\uE774";
    public const string Usb = "\uE88E";
    public const string Keyboard = "\uE765";
    public const string Music = "\uE8D6";
    public const string Play = "\uE768";
    public const string Pause = "\uE769";
    public const string Next = "\uE893";
    public const string Previous = "\uE892";
    public const string Stopwatch = "\uE916";
    public const string Calendar = "\uE787";
    public const string Paste = "\uE77F";
    public const string Copy = "\uE8C8";
    public const string Folder = "\uE8B7";
    public const string FolderOpen = "\uE838";
    public const string Document = "\uE8A5";
    public const string Photo = "\uE91B";
    public const string Apps = "\uE71D";
    public const string Download = "\uE896";
    public const string Upload = "\uE898";
    public const string Network = "\uE968";
    public const string Server = "\uE839";
    public const string Microphone = "\uE720";
    public const string Camera = "\uE722";
    public const string Warning = "\uE7BA";
    public const string Error = "\uE783";
    public const string Info = "\uE946";
    public const string Check = "\uE73E";
    public const string Home = "\uE80F";
    public const string Pin = "\uE718";
    public const string Unpin = "\uE77A";
    public const string Delete = "\uE74D";
    public const string Add = "\uE710";
    public const string Close = "\uE711";
    public const string Settings = "\uE713";
    public const string Refresh = "\uE72C";
    public const string Notification = "\uEA8F";
    public const string System = "\uE9D9";
    public const string HardDrive = "\uEDA2";
    public const string Lock = "\uE72E";
    public const string Timer = "\uE916";
    public const string Alarm = "\uEA8F";
    public const string Link = "\uE71B";
    public const string Shield = "\uEA18";
    public const string Temperature = "\uE9CA";
    public const string Processor = "\uE9F5";
    public const string Memory = "\uE9D9";
    public const string Lightbulb = "\uEA80";
    public const string Message = "\uE8BD";
    public const string MusicInfo = "\uE90B";
}
