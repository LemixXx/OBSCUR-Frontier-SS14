namespace Content.Client._LuaM.HoloComms;

/// <summary>
/// LuaM adaptation: the donor registers these style classes in its StyleNano (ConsoleStyles.GetRules).
/// That stylesheet is not ported to this fork, so the names stay unregistered and controls render with
/// their default styles. Kept as constants so the ported window code stays unchanged.
/// </summary>
public static class ConsoleStyles
{
    public const string HeaderLabel = "LuaMConsoleHeaderLabel";
    public const string Input = "LuaMConsoleInput";
    public const string Inset = "LuaMConsoleInset";
    public const string Section = "LuaMConsoleSection";
    public const string Button = "LuaMConsoleButton";
}
