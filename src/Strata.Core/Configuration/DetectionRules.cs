using CORE.Logic.Detectors.Rules;
using CORE.Plugins.Configuration;

namespace CORE.ConfigsAndPolicy.Detectors;

internal static class DetectionRules
{
    internal static RuleNodeBase HasBin 		    => (RuleNodeBase)PluginSettings.Current.LegacyRules["HasBin"];
    internal static RuleNodeBase HasBinary 		    => (RuleNodeBase)PluginSettings.Current.LegacyRules["HasBinary"];
    internal static RuleNodeBase HasLib 		    => (RuleNodeBase)PluginSettings.Current.LegacyRules["HasLib"];
    internal static RuleNodeBase HasInstall 		=> (RuleNodeBase)PluginSettings.Current.LegacyRules["HasInstall"];
    internal static RuleNodeBase HasUninstall 		=> (RuleNodeBase)PluginSettings.Current.LegacyRules["HasUninstall"];
    internal static RuleNodeBase HasUpdater 		=> (RuleNodeBase)PluginSettings.Current.LegacyRules["HasUpdater"];
    internal static RuleNodeBase HasExecution 		=> (RuleNodeBase)PluginSettings.Current.LegacyRules["HasExecution"];
    internal static RuleNodeBase HasLicence 		=> (RuleNodeBase)PluginSettings.Current.LegacyRules["HasLicence"];
    internal static RuleNodeBase HasData 		    => (RuleNodeBase)PluginSettings.Current.LegacyRules["HasData"];
    internal static RuleNodeBase HasJunk 		    => (RuleNodeBase)PluginSettings.Current.LegacyRules["HasJunk"];
    internal static RuleNodeBase HasConfig 		    => (RuleNodeBase)PluginSettings.Current.LegacyRules["HasConfig"];
    internal static RuleNodeBase HasSave 		    => (RuleNodeBase)PluginSettings.Current.LegacyRules["HasSave"];
    internal static RuleNodeBase HasModes 		    => (RuleNodeBase)PluginSettings.Current.LegacyRules["HasModes"];
    internal static RuleNodeBase HasLocalization 	=> (RuleNodeBase)PluginSettings.Current.LegacyRules["HasLocalization"];
    internal static EntityRules DetectorWindowsApp 	=> (EntityRules)PluginSettings.Current.LegacyRules["DetectorWindowsApp"];
    internal static EntityRules DetectorSteamGame 	=> (EntityRules)PluginSettings.Current.LegacyRules["DetectorSteamGame"];
    internal static EntityRules DetectorEGSGame 	=> (EntityRules)PluginSettings.Current.LegacyRules["DetectorEGSGame"];
    internal static EntityRules DetectorGame 		=> (EntityRules)PluginSettings.Current.LegacyRules["DetectorGame"];
    internal static EntityRules DetectorInstallDir 	=> (EntityRules)PluginSettings.Current.LegacyRules["DetectorInstallDir"];
    internal static EntityRules DetectorPortableApp => (EntityRules)PluginSettings.Current.LegacyRules["DetectorPortableApp"];
    internal static EntityRules DetectorSingleApp 	=> (EntityRules)PluginSettings.Current.LegacyRules["DetectorSingleApp"];
    internal static EntityRules DetectorSDK 		=> (EntityRules)PluginSettings.Current.LegacyRules["DetectorSDK"];
    internal static EntityRules DetectorUpdater 	=> (EntityRules)PluginSettings.Current.LegacyRules["DetectorUpdater"];
    internal static EntityRules DetectorInstaller 	=> (EntityRules)PluginSettings.Current.LegacyRules["DetectorInstaller"];
    internal static EntityRules DetectorUninstaller => (EntityRules)PluginSettings.Current.LegacyRules["DetectorUninstaller"];
    internal static EntityRules DetectorJunk 		=> (EntityRules)PluginSettings.Current.LegacyRules["DetectorJunk"];
    internal static EntityRules DetectorConfig 		=> (EntityRules)PluginSettings.Current.LegacyRules["DetectorConfig"];
    internal static EntityRules DetectorSaves 		=> (EntityRules)PluginSettings.Current.LegacyRules["DetectorSaves"];
    internal static EntityRules DetectorMods 		=> (EntityRules)PluginSettings.Current.LegacyRules["DetectorMods"];
    internal static EntityRules DetectorData 		=> (EntityRules)PluginSettings.Current.LegacyRules["DetectorData"];
    internal static EntityRules DetectorExecutables => (EntityRules)PluginSettings.Current.LegacyRules["DetectorExecutables"];
    internal static EntityRules DetectorBranch 		=> (EntityRules)PluginSettings.Current.LegacyRules["DetectorBranch"];
    internal static EntityRules DetectorArch 		=> (EntityRules)PluginSettings.Current.LegacyRules["DetectorArch"];
}
