using CORE.Plugins.Configuration;

namespace CORE.ConfigsAndPolicy;

internal static class SystemNameEnvironment
{
    internal static string[] SystemDrive => PluginSettings.Current.Environment["systemDrive"].ToArray();
    internal static string[] SystemRoot => PluginSettings.Current.Environment["systemRoot"].ToArray();
    internal static string[] AppData => PluginSettings.Current.Environment["appData"].ToArray();
    internal static string[] User => PluginSettings.Current.Environment["user"].ToArray();
    internal static string[] Home => PluginSettings.Current.Environment["home"].ToArray();
    internal static string[] ProgramData => PluginSettings.Current.Environment["programData"].ToArray();
    internal static string[] ProgramFiles => PluginSettings.Current.Environment["programFiles"].ToArray();
    internal static string[] CommonFiles => PluginSettings.Current.Environment["commonFiles"].ToArray();
    internal static string[] Temp => PluginSettings.Current.Environment["temp"].ToArray();

    internal static IEnumerable<string> get_all() =>
        PluginSettings.Current.Environment.Values.SelectMany(names => names).Distinct(StringComparer.OrdinalIgnoreCase);
}
